using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Omni.Verification.Reference
{
    /// <summary>
    /// 正解の見本を CPU の double で描きます(Unity のオブジェクトに触らないので、別のスレッドで動きます)。
    /// 光線は物体ごとに Mesh の座標へ直してから交わりを求めます。とても長い物でも、Camera の近くの面は Mesh の座標で
    /// 小さな値になるので、double で正確に求まります(製品の物体座標の方式と同じ考え方を double で行う)。
    /// 陰影は URP Lit の式(拡散 + GGX の鏡面、環境光、Point・Spot の減衰)に合わせた近似です。
    /// </summary>
    public static class OmniReferenceTracer
    {
        // URP Spatial Mapping Wireframe のカメラからの距離（m）別の線色。
        private static readonly D3[] s_WireColors =
        {
            new D3(1, 1, 1), new D3(1, 0, 0), new D3(0, 1, 0), new D3(0, 0, 1),
            new D3(1, 1, 0), new D3(0, 1, 1), new D3(1, 0, 1), new D3(0.5, 0, 0),
            new D3(0, 0.5, 0.5), new D3(1, 0.65, 0), new D3(1, 1, 1),
        };

        /// <summary>描いた結果です。<see cref="Pixels"/> は下の行から、sRGB の 8 bit(RGBA)です。</summary>
        public sealed class Image
        {
            public int Width, Height;
            public byte[] Pixels;
            public int HitPixels;
            /// <summary>要求された場合のメッシュ深度。背景は正の無限大です。</summary>
            public double[] MeshDepth;
            internal float[] HdrPixels;
        }

        private struct Hit
        {
            public int Instance, Triangle;
            public double T, B1, B2;
        }

        /// <summary><paramref name="scene"/> を <paramref name="width"/>×<paramref name="height"/> の画素で描きます。</summary>
        public static Image Render(OmniReferenceScene scene, int width, int height, bool parallel = true,
            bool captureMeshDepth = false)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            var image = new Image { Width = width, Height = height, Pixels = new byte[width * height * 4] };
            if (captureMeshDepth) image.MeshDepth = new double[width * height];
            if (scene.HasHdrReference) image.HdrPixels = new float[image.Pixels.Length];
            double tanHalf = Math.Tan(scene.Camera.VerticalFovDegrees * Math.PI / 360.0);
            double aspect = scene.Camera.Aspect > 0 ? scene.Camera.Aspect : width / (double)height;
            var projectionScale = new D3(1 / (tanHalf * aspect), 1 / tanHalf, 1);
            var rasterized = scene.ScreenPrimitives.Count == 0 ? null :
                OmniReferenceScreenGeometry.Rasterize(scene, projectionScale, width, height);
            var sand = scene.TerrainSand.Count == 0 ? null :
                OmniReferenceTerrainSand.Rasterize(scene, projectionScale, width, height);
            int hits = 0;
            void Row(int y)
            {
                int rowHits = 0;
                double ny = (2.0 * (y + 0.5) / height - 1.0) * tanHalf;
                double pixelStep = 2.0 * tanHalf / height;
                for (int x = 0; x < width; x++)
                {
                    double nx = (2.0 * (x + 0.5) / width - 1.0) * tanHalf * aspect;
                    // Camera の座標の向き(z = 1)。光線の t がそのまま Camera からの奥行き(z)になる。
                    D3 local = new D3(nx, ny, 1.0);
                    D3 direction = scene.Camera.Rotation.Rotate(local);
                    D3 stepX = scene.Camera.Rotation.Rotate(new D3(pixelStep, 0, 0));
                    D3 stepY = scene.Camera.Rotation.Rotate(new D3(0, pixelStep, 0));
                    D3 color = Shade(scene, scene.Camera.Position, direction, stepX, stepY, projectionScale, x, y,
                        out bool hit, out double depth);
                    int pixel = y * width + x;
                    if (image.MeshDepth != null) image.MeshDepth[pixel] = hit ? depth : double.PositiveInfinity;
                    if (sand != null)
                        hit |= OmniReferenceTerrainSand.Composite(sand[pixel], depth, ref color);
                    if (rasterized != null && rasterized.TryGetValue(pixel, out var primitive) && primitive.Depth <= depth)
                    {
                        color = color * (1 - primitive.Coverage) + primitive.Color * primitive.Coverage;
                        hit = true;
                    }
                    if (hit) rowHits++;
                    int index = pixel * 4;
                    image.Pixels[index] = ToSrgbByte(color.X, scene.LinearColorSpace);
                    image.Pixels[index + 1] = ToSrgbByte(color.Y, scene.LinearColorSpace);
                    image.Pixels[index + 2] = ToSrgbByte(color.Z, scene.LinearColorSpace);
                    image.Pixels[index + 3] = 255;
                    if (image.HdrPixels != null)
                    {
                        image.HdrPixels[index] = (float)color.X;
                        image.HdrPixels[index + 1] = (float)color.Y;
                        image.HdrPixels[index + 2] = (float)color.Z;
                        image.HdrPixels[index + 3] = 1;
                    }
                }
                System.Threading.Interlocked.Add(ref hits, rowHits);
            }
            if (parallel) Parallel.For(0, height, Row);
            else for (int y = 0; y < height; y++) Row(y);
            image.HitPixels = hits;
            return image;
        }

        /// <summary>1 本の光線の最初の交わりまでの奥行き(Camera の向きの成分が 1 の向きで測った t)。当たらなければ false。</summary>
        public static bool TryTrace(OmniReferenceScene scene, D3 origin, D3 direction, out double t, out int instance)
        {
            bool found = Closest(scene, origin, direction, scene.Camera.Near, double.PositiveInfinity, out Hit hit);
            t = hit.T;
            instance = hit.Instance;
            return found;
        }

        private static D3 Shade(OmniReferenceScene scene, D3 origin, D3 direction, D3 stepX, D3 stepY,
            D3 projectionScale, int x, int y, out bool found, out double depth)
        {
            found = Closest(scene, origin, direction, scene.Camera.Near, double.PositiveInfinity, out Hit hit, stepX, stepY);
            depth = found ? hit.T : double.PositiveInfinity;
            if (scene.DepthMarch != null &&
                scene.DepthMarch.TryTrace(origin, direction, scene.Camera.Near, depth, out D3 marchedColor, out double marchedDepth))
            {
                found = true;
                depth = marchedDepth;
                return marchedColor;
            }
            if (!found) return scene.Background;

            OmniReferenceScene.Instance instance = scene.Instances[hit.Instance];
            var material = instance.Materials[Math.Min(instance.Mesh.TriangleSubmesh[hit.Triangle], instance.Materials.Length - 1)];
            if (scene.HasHdrReference)
            {
                if (material.Nebula != null || material.BlackHole != null)
                {
                    ToLocal(instance, origin, direction, out D3 localOrigin, out D3 localDirection);
                    ToLocal(instance, origin, direction + stepX, out _, out D3 dx);
                    ToLocal(instance, origin, direction + stepY, out _, out D3 dy);
                    return material.Nebula != null
                        ? scene.Background + material.Nebula.Integrate(localOrigin, localDirection, dx, dy, x, y)
                        : material.BlackHole.Integrate(instance, localOrigin, localDirection, dx, dy, x, y, scene.Background);
                }
            }
            if (material.SixWay is { } sixWay && instance.Mesh.U != null)
                return ShadeSixWay(scene, origin, direction, stepX, stepY, projectionScale, instance, material,
                    sixWay.RightTopBack, sixWay.LeftBottomFront, hit, out found, out depth);
            if (instance.SoftParticleFadeDistance > 0)
                return ShadeSoftParticle(scene, origin, direction, stepX, stepY, projectionScale, instance, hit);
            return ShadeSurface(scene, origin, direction, stepX, stepY, projectionScale, hit);
        }

        private static D3 ShadeSixWay(OmniReferenceScene scene, D3 origin, D3 direction, D3 stepX, D3 stepY,
            D3 projectionScale, OmniReferenceScene.Instance instance, OmniReferenceScene.Material material,
            OmniReferenceScene.TextureData rightTopBack, OmniReferenceScene.TextureData leftBottomFront,
            Hit hit, out bool found, out double depth)
        {
            bool behind = Closest(scene, origin, direction, hit.T, double.PositiveInfinity, out Hit receiver,
                stepX, stepY, opaqueOnly: true);
            D3 background = behind ? ShadeSurface(scene, origin, direction, stepX, stepY, projectionScale, receiver) : scene.Background;
            double[] positive = SampleMaterialMap(instance, material, rightTopBack, hit.Triangle, hit.B1, hit.B2,
                origin, direction, stepX, stepY);
            double alpha = Clamp01(positive[3] * material.Alpha);
            found = behind || alpha > 0;
            depth = behind ? receiver.T : double.PositiveInfinity;
            if (alpha <= 0) return background;

            double[] negative = SampleMaterialMap(instance, material, leftBottomFront, hit.Triangle, hit.B1, hit.B2,
                origin, direction, stepX, stepY);
            var mesh = instance.Mesh;
            int i0 = mesh.Triangles[hit.Triangle * 3], i1 = mesh.Triangles[hit.Triangle * 3 + 1], i2 = mesh.Triangles[hit.Triangle * 3 + 2];
            D3 e1 = mesh.Vertices[i1] - mesh.Vertices[i0], e2 = mesh.Vertices[i2] - mesh.Vertices[i0];
            double du1 = mesh.U[i1] - mesh.U[i0], du2 = mesh.U[i2] - mesh.U[i0];
            double dv1 = mesh.V[i1] - mesh.V[i0], dv2 = mesh.V[i2] - mesh.V[i0];
            double handedness = Math.Sign(du1 * dv2 - du2 * dv1);
            if (handedness == 0) return background;
            D3 tangent = (e1 * dv2 - e2 * dv1) * handedness;
            D3 bitangent = (e2 * du1 - e1 * du2) * handedness;
            for (int i = instance.Levels.Length - 1; i >= 0; i--)
            {
                DLevel level = instance.Levels[i];
                tangent = level.Rotation.Rotate(D3.Mul(level.Scale, tangent));
                bitangent = level.Rotation.Rotate(D3.Mul(level.Scale, bitangent));
            }
            tangent = tangent.Normalized();
            bitangent = bitangent.Normalized();
            D3 normal = NormalToRoot(instance, D3.Cross(e1, e2)).Normalized();
            D3 back = D3.Dot(normal, direction) <= 0 ? -normal : normal;

            // このシーンの環境光は一様です。6方向の透過率に URP のエネルギー係数 (4π/6) と
            // Surface の補正 (1/π) を掛け、通常の光源は各軸への投影の二乗で混ぜます。
            D3 AmbientPair(D3 axis, int channel) => scene.Ambient(axis) * positive[channel] + scene.Ambient(-axis) * negative[channel];
            D3 color = (AmbientPair(tangent, 0) + AmbientPair(bitangent, 1) + AmbientPair(back, 2)) * (2.0 / 3.0);
            D3 position = origin + direction * hit.T;
            foreach (OmniReferenceScene.LightData light in scene.Lights)
            {
                if ((light.CullingMask & (1 << instance.Layer)) == 0 || light.BakedOnly) continue;
                D3 toLight = LightAt(light, position, out double attenuation, out double shadowDistance);
                if (attenuation <= 0 || (light.Shadows && scene.Shadows && Occluded(scene, position, normal, toLight, shadowDistance))) continue;
                double x = D3.Dot(tangent, toLight), y = D3.Dot(bitangent, toLight), z = D3.Dot(back, toLight);
                double transmission = x * x * (x >= 0 ? positive[0] : negative[0]) +
                    y * y * (y >= 0 ? positive[1] : negative[1]) + z * z * (z >= 0 ? positive[2] : negative[2]);
                color += light.Color * (transmission * attenuation);
            }
            return D3.Mul(color, material.BaseColor) * alpha + background * (1 - alpha);
        }

        private static D3 ShadeSoftParticle(OmniReferenceScene scene, D3 origin, D3 direction, D3 stepX, D3 stepY,
            D3 projectionScale, OmniReferenceScene.Instance instance, Hit hit)
        {
            bool behind = Closest(scene, origin, direction, hit.T, double.PositiveInfinity, out Hit receiver,
                stepX, stepY, opaqueOnly: true);
            D3 background = behind ? ShadeSurface(scene, origin, direction, stepX, stepY, projectionScale, receiver) : scene.Background;
            double fade = behind ? Clamp01((receiver.T - hit.T) / instance.SoftParticleFadeDistance) : 1;
            fade *= fade * (3 - 2 * fade);
            OmniReferenceScene.Material material = instance.Materials[Math.Min(instance.Mesh.TriangleSubmesh[hit.Triangle], instance.Materials.Length - 1)];
            D3 tint = material.BaseColor;
            double alpha = material.Alpha * fade;
            if (material.BaseMap != null && instance.Mesh.U != null)
            {
                double[] texel = SampleMaterialMap(instance, material, material.BaseMap, hit.Triangle, hit.B1, hit.B2,
                    origin, direction, stepX, stepY);
                tint = D3.Mul(tint, new D3(texel[0], texel[1], texel[2]));
                alpha *= texel[3];
            }
            return tint * alpha + background * (1 - alpha);
        }

        private static D3 ShadeSurface(OmniReferenceScene scene, D3 origin, D3 direction, D3 stepX, D3 stepY,
            D3 projectionScale, Hit hit)
        {
            OmniReferenceScene.Instance instance = scene.Instances[hit.Instance];
            OmniReferenceScene.MeshData mesh = instance.Mesh;
            int i0 = mesh.Triangles[hit.Triangle * 3], i1 = mesh.Triangles[hit.Triangle * 3 + 1], i2 = mesh.Triangles[hit.Triangle * 3 + 2];
            double b0 = 1.0 - hit.B1 - hit.B2;
            OmniReferenceScene.Material material = instance.Materials[Math.Min(mesh.TriangleSubmesh[hit.Triangle], instance.Materials.Length - 1)];
            if (material.DepthOnly) return scene.Background;

            D3 v0 = mesh.Vertices[i0], v1 = mesh.Vertices[i1], v2 = mesh.Vertices[i2];
            if (material.WireDistanceScale is double wireScale)
                return ShadeWire(scene.Camera, instance, hit, v0, v1, v2, projectionScale, wireScale,
                    direction.Length * hit.T);

            // 法線(Mesh の座標から根の座標へ。逆転置を下の段から順に当てる)。
            D3 geometric = D3.Cross(v1 - v0, v2 - v0);
            if (instance.Flipped) geometric = -geometric;
            D3 shadingLocal = mesh.Normals != null
                ? mesh.Normals[i0] * b0 + mesh.Normals[i1] * hit.B1 + mesh.Normals[i2] * hit.B2
                : geometric;
            D3 normal = NormalToRoot(instance, shadingLocal).Normalized();
            D3 geometricRoot = NormalToRoot(instance, geometric).Normalized();

            if (material.Star is { } star)
            {
                var positionOnSphere = (v0 * b0 + v1 * hit.B1 + v2 * hit.B2).Normalized();
                double footprint = SurfaceFootprint(instance, v0, v1 - v0, v2 - v0,
                    positionOnSphere, origin, direction, stepX, stepY);
                return star.Shade(positionOnSphere, normal, -direction.Normalized(), footprint);
            }

            if (material.MoonKeyLight is { } key)
            {
                D3 moonAlbedo = new D3(1, 1, 1);
                if (material.BaseMap != null)
                {
                    double[] texel = SampleMaterialMap(instance, material, material.BaseMap, hit.Triangle, hit.B1, hit.B2,
                        origin, direction, stepX, stepY);
                    moonAlbedo = new D3(texel[0], texel[1], texel[2]);
                }
                // OmniGraphMoonLight と同じ Lommel-Seeliger と Lambert の混合です。
                double mu0 = D3.Dot(normal, key.Direction);
                double mu = Clamp01(D3.Dot(normal, -direction.Normalized()));
                double ls = mu0 > 0 ? mu0 / (mu0 + mu + 1e-4) : 0;
                double light = key.Intensity * (0.4 * Clamp01(mu0) + 0.6 * ls);
                return D3.Mul(moonAlbedo, new D3(light + 0.012, light + 0.013, light + 0.016)) * 1.35;
            }

            D3 albedo = material.BaseColor;
            double baseAlpha = material.Alpha;
            double metallic = material.Metallic, smoothness = material.Smoothness;
            if (instance.TerrainLayers != null)
                (albedo, metallic, smoothness) = instance.TerrainLayers.Sample(v0 * b0 + v1 * hit.B1 + v2 * hit.B2);
            else if (material.BaseMap != null && mesh.U != null)
            {
                double[] texel = SampleMaterialMap(instance, material, material.BaseMap, hit.Triangle, hit.B1, hit.B2,
                    origin, direction, stepX, stepY);
                albedo = D3.Mul(albedo, new D3(texel[0], texel[1], texel[2]));
                baseAlpha *= texel[3];
            }
            if (material.UseVertexColors && mesh.VertexColors is { } vertexColors)
                albedo = D3.Mul(albedo, vertexColors[i0] * b0 + vertexColors[i1] * hit.B1 + vertexColors[i2] * hit.B2);
            if (material.Unlit && instance.TerrainLayers == null) return albedo + material.Emission;
            D3 position = origin + direction * hit.T;
            double occlusion = 1;
            foreach (OmniReferenceScene.DecalData decal in scene.Decals)
            {
                if ((decal.RenderingLayerMask & instance.RenderingLayerMask) == 0) continue;
                D3 p = decal.Volume.PointToChild(position);
                if (Math.Abs(p.X) > 0.5 || Math.Abs(p.Y) > 0.5 || Math.Abs(p.Z) > 0.5) continue;
                double textureAlpha = 1;
                if (decal.Texture != null)
                {
                    double u = (p.X + 0.5) * decal.UvScale.x + decal.UvBias.x;
                    double v = (p.Y + 0.5) * decal.UvScale.y + decal.UvBias.y;
                    double lod = decal.SampleParticleTextureMips
                        ? DecalTextureLod(decal, origin, direction, stepX, stepY, position, geometricRoot, p) : 0;
                    double[] texel = decal.Texture.Sample(u, v, lod);
                    textureAlpha = texel[3];
                    double opacity = Clamp01(textureAlpha * decal.Opacity);
                    albedo = albedo * (1 - opacity) + D3.Mul(decal.Tint, new D3(texel[0], texel[1], texel[2])) * opacity;
                }
                double normalOpacity = Clamp01(decal.NormalOpacity * decal.Opacity);
                if (normalOpacity > 0) normal = (normal * (1 - normalOpacity) + decal.Normal * normalOpacity).Normalized();
                double maosOpacity = Clamp01(decal.Maos.w * decal.Opacity * (decal.SampleParticleTextureMips ? textureAlpha : 1));
                metallic += (decal.Maos.x - metallic) * maosOpacity;
                occlusion += (decal.Maos.y - occlusion) * maosOpacity;
                smoothness += (decal.Maos.z - smoothness) * maosOpacity;
            }

            D3 view = (-direction).Normalized();
            D3 irradiance = scene.DiffuseIrradiance(instance, i0, i1, i2, hit.B1, hit.B2, normal, position, view);
            if (material.BakedDiffuseOnly)
                return D3.Mul(irradiance, albedo) * occlusion;

            double oneMinusReflectivity = 0.96 - metallic * 0.96;
            double reflectivity = 1.0 - oneMinusReflectivity;
            D3 diffuse = material.BlinnPhong ? albedo : albedo * oneMinusReflectivity;
            D3 specular = new D3(0.04, 0.04, 0.04) * (1 - metallic) + albedo * metallic;
            D3 blinnSpecular = material.BlinnSpecular;
            if (material.BlinnSpecularMap != null && mesh.U != null)
            {
                double[] texel = SampleMaterialMap(instance, material, material.BlinnSpecularMap, hit.Triangle, hit.B1, hit.B2,
                    origin, direction, stepX, stepY);
                blinnSpecular = D3.Mul(blinnSpecular, new D3(texel[0], texel[1], texel[2]));
                smoothness *= texel[3];
            }
            if (material.GlossFromBaseAlpha) smoothness = baseAlpha;
            double perceptualRoughness = 1.0 - smoothness;
            double roughness = Math.Max(perceptualRoughness * perceptualRoughness, 0.0078125);
            double roughness2 = Math.Max(roughness * roughness, 6.103515625e-5);
            double normalizationTerm = roughness * 4.0 + 2.0;
            double grazingTerm = Clamp01(smoothness + reflectivity);

            D3 color = D3.Mul(irradiance, diffuse) * occlusion;
            if (!material.BlinnPhong && !material.SkipEnvironmentReflection &&
                (scene.EnvironmentReflections || instance.UseReflectionProbes && scene.HasReflectionProbes))
            {
                double fresnel = Math.Pow(1.0 - Clamp01(D3.Dot(normal, view)), 4);
                double surfaceReduction = 1.0 / (roughness2 + 1.0);
                D3 reflected = -view + 2.0 * D3.Dot(view, normal) * normal;
                D3 environment = new D3(
                    specular.X + (grazingTerm - specular.X) * fresnel,
                    specular.Y + (grazingTerm - specular.Y) * fresnel,
                    specular.Z + (grazingTerm - specular.Z) * fresnel) * surfaceReduction;
                color += D3.Mul(scene.SampleReflection(position, reflected, perceptualRoughness, instance.UseReflectionProbes), environment) * occlusion;
            }

            foreach (OmniReferenceScene.LightData light in scene.Lights)
            {
                if ((light.CullingMask & (1 << instance.Layer)) == 0) continue;
                if (light.BakedOnly && instance.HasBakedLighting) continue;
                D3 toLight = LightAt(light, position, out double attenuation, out double shadowDistance);
                double nDotL = Clamp01(D3.Dot(normal, toLight));
                if (nDotL <= 0 || attenuation <= 0) continue;
                if (light.Shadows && scene.Shadows && Occluded(scene, position, geometricRoot, toLight, shadowDistance)) continue;
                D3 half = (toLight + view).Normalized();
                double nDotH = Clamp01(D3.Dot(normal, half));
                if (material.BlinnPhong)
                {
                    double exponent = Math.Pow(2, 10 * smoothness + 1);
                    D3 lighting = diffuse * nDotL + blinnSpecular * Math.Pow(nDotH, exponent);
                    color += D3.Mul(lighting, light.Color) * attenuation;
                    continue;
                }
                double lDotH = Clamp01(D3.Dot(toLight, half));
                double d = nDotH * nDotH * (roughness2 - 1.0) + 1.00001;
                double specularTerm = roughness2 / (d * d * Math.Max(0.1, lDotH * lDotH) * normalizationTerm);
                D3 brdf = diffuse + specular * specularTerm;
                color += D3.Mul(brdf, light.Color) * (attenuation * nDotL);
            }
            return color + material.Emission;
        }

        private static D3 LightAt(OmniReferenceScene.LightData light, D3 position,
            out double attenuation, out double shadowDistance)
        {
            if (light.Kind == OmniReferenceScene.LightKind.Directional)
            {
                attenuation = 1;
                shadowDistance = double.PositiveInfinity;
                return -light.Direction;
            }
            D3 vector = light.Position - position;
            double distanceSquared = Math.Max(D3.Dot(vector, vector), 6.103515625e-5);
            shadowDistance = Math.Sqrt(distanceSquared);
            D3 toLight = vector * (1.0 / shadowDistance);
            double factor = distanceSquared / (light.Range * light.Range);
            double smooth = Clamp01(1 - factor * factor);
            attenuation = smooth * smooth / distanceSquared;
            if (light.Kind == OmniReferenceScene.LightKind.Spot)
            {
                double a = 1.0 / Math.Max(light.CosInner - light.CosOuter, 1e-4);
                double spot = Clamp01(D3.Dot(-light.Direction, toLight) * a - light.CosOuter * a);
                attenuation *= spot * spot;
            }
            return toLight;
        }

        private static D3 ShadeWire(OmniReferenceScene.CameraData camera, OmniReferenceScene.Instance instance,
            Hit hit, D3 v0, D3 v1, D3 v2, D3 projectionScale, double wireScale, double distanceFromCamera)
        {
            D3 FromCamera(D3 point)
            {
                for (int index = instance.Levels.Length - 1; index >= 0; index--)
                    point = instance.Levels[index].PointToParent(point);
                return camera.Rotation.Conjugate.Rotate(point - camera.Position);
            }

            D3 a = FromCamera(v0), b = FromCamera(v1), c = FromCamera(v2);
            if (Math.Abs(a.Z) < 1e-12 || Math.Abs(b.Z) < 1e-12 || Math.Abs(c.Z) < 1e-12) return D3.Zero;
            D3 Project(D3 point) => new D3(point.X * projectionScale.X / point.Z, point.Y * projectionScale.Y / point.Z, 0);
            D3 p0 = Project(a), p1 = Project(b), p2 = Project(c);
            D3 e0 = p2 - p1, e1 = p2 - p0, e2 = p1 - p0;
            double area = Math.Abs(e1.X * e2.Y - e1.Y * e2.X);
            if (area <= 1e-15) return D3.Zero;

            // 光線交差の重みは透視補正済みです。シェーダーと同じく、各頂点の
            // 高さ×clip.w と 1/clip.w を別々に補間してから掛け合わせます。
            double b0 = 1 - hit.B1 - hit.B2;
            double edgeDistance = Math.Min(b0 * a.Z / e0.Length,
                Math.Min(hit.B1 * b.Z / e1.Length, hit.B2 * c.Z / e2.Length));
            double distance = edgeDistance * area * wireScale * (b0 / a.Z + hit.B1 / b.Z + hit.B2 / c.Z);
            if (distance > 0.9) return D3.Zero;
            int color = (int)Math.Min(distanceFromCamera, s_WireColors.Length - 1);
            return s_WireColors[color] * Math.Pow(2, -2 * distance * distance);
        }

        private static D3 NormalToRoot(OmniReferenceScene.Instance instance, D3 normal)
        {
            for (int level = instance.Levels.Length - 1; level >= 0; level--)
                normal = instance.Levels[level].NormalToParent(normal);
            return normal;
        }

        private static double[] SampleMaterialMap(OmniReferenceScene.Instance instance, OmniReferenceScene.Material material,
            OmniReferenceScene.TextureData texture,
            int triangle, double b1, double b2, D3 origin, D3 direction, D3 stepX, D3 stepY)
        {
            OmniReferenceScene.MeshData mesh = instance.Mesh;
            int first = triangle * 3;
            int i0 = mesh.Triangles[first], i1 = mesh.Triangles[first + 1], i2 = mesh.Triangles[first + 2];
            D3 uv = TextureUv(mesh, material.MoonKeyLight.HasValue, i0, i1, i2, b1, b2);
            double lod = TextureLod(instance, material, texture, i0, i1, i2, origin, direction, stepX, stepY, uv);
            return texture.Sample(uv.X * material.Tiling.X + material.Offset.X,
                uv.Y * material.Tiling.Y + material.Offset.Y, lod);
        }

        private static D3 TextureUv(OmniReferenceScene.MeshData mesh, bool spherical, int i0, int i1, int i2, double b1, double b2)
        {
            double b0 = 1 - b1 - b2;
            if (spherical)
            {
                D3 p = (mesh.Vertices[i0] * b0 + mesh.Vertices[i1] * b1 + mesh.Vertices[i2] * b2).Normalized();
                return new D3(Math.Atan2(p.Z, p.X) / (2 * Math.PI) + 0.5,
                    Math.Asin(Math.Clamp(p.Y, -1, 1)) / Math.PI + 0.5, 0);
            }
            return new D3(mesh.U[i0] * b0 + mesh.U[i1] * b1 + mesh.U[i2] * b2,
                mesh.V[i0] * b0 + mesh.V[i1] * b1 + mesh.V[i2] * b2, 0);
        }

        private static double TextureLod(OmniReferenceScene.Instance instance, OmniReferenceScene.Material material,
            OmniReferenceScene.TextureData texture,
            int i0, int i1, int i2, D3 origin, D3 direction, D3 stepX, D3 stepY, D3 uv)
        {
            if (texture.Levels.Length <= 1) return 0;
            // 隣の画素の光線が同じ三角形の面と交わる点の UV から、画素あたりの UV の広がりを求める(GPU の mip の選び方と同じ考え)。
            OmniReferenceScene.MeshData mesh = instance.Mesh;
            ToLocal(instance, origin, direction, out D3 o, out _);
            ToLocal(instance, origin, direction + stepX, out _, out D3 dx);
            ToLocal(instance, origin, direction + stepY, out _, out D3 dy);
            D3 v0 = mesh.Vertices[i0], e1 = mesh.Vertices[i1] - v0, e2 = mesh.Vertices[i2] - v0;
            bool ok = PlaneBarycentric(o, dx, v0, e1, e2, out double x1, out double x2) &
                      PlaneBarycentric(o, dy, v0, e1, e2, out double y1, out double y2);
            if (!ok) return texture.Levels.Length - 1;
            bool spherical = material.MoonKeyLight.HasValue;
            D3 duvX = TextureUv(mesh, spherical, i0, i1, i2, x1, x2) - uv;
            D3 duvY = TextureUv(mesh, spherical, i0, i1, i2, y1, y2) - uv;
            // 経度の継ぎ目では、繰り返す方向での距離を mip の幅に使います。
            double UDelta(double delta) => spherical ? delta - Math.Round(delta) : delta;
            double dux = UDelta(duvX.X) * material.Tiling.X * texture.Width;
            double dvx = duvX.Y * material.Tiling.Y * texture.Height;
            double duy = UDelta(duvY.X) * material.Tiling.X * texture.Width;
            double dvy = duvY.Y * material.Tiling.Y * texture.Height;
            double lengthX = Math.Sqrt(dux * dux + dvx * dvx), lengthY = Math.Sqrt(duy * duy + dvy * dvy);
            double major = Math.Max(lengthX, lengthY), minor = Math.Min(lengthX, lengthY);
            if (major <= 1) return 0;
            int aniso = Math.Max(1, texture.AnisoLevel);
            double footprint = aniso > 1 ? major / Math.Min(aniso, major / Math.Max(minor, 1e-12)) : major;
            return footprint <= 1 ? 0 : Math.Log(footprint, 2);
        }

        private static bool PlaneBarycentric(D3 origin, D3 direction, D3 v0, D3 e1, D3 e2, out double b1, out double b2)
        {
            D3 p = D3.Cross(direction, e2);
            double det = D3.Dot(e1, p);
            b1 = b2 = 0;
            if (det == 0) return false;
            double inverse = 1.0 / det;
            D3 s = origin - v0;
            b1 = D3.Dot(s, p) * inverse;
            D3 q = D3.Cross(s, e1);
            b2 = D3.Dot(direction, q) * inverse;
            return !double.IsNaN(b1) && !double.IsNaN(b2);
        }

        private static double SurfaceFootprint(OmniReferenceScene.Instance instance, D3 v0, D3 e1, D3 e2,
            D3 spherePoint, D3 origin, D3 direction, D3 stepX, D3 stepY)
        {
            ToLocal(instance, origin, direction + stepX, out D3 o, out D3 dx);
            ToLocal(instance, origin, direction + stepY, out _, out D3 dy);
            double Difference(D3 ray) => PlaneBarycentric(o, ray, v0, e1, e2, out double b1, out double b2)
                ? ((v0 + e1 * b1 + e2 * b2).Normalized() - spherePoint).Length : 1;
            return Math.Max(1e-7, Math.Max(Difference(dx), Difference(dy)));
        }

        private static double DecalTextureLod(OmniReferenceScene.DecalData decal, D3 origin, D3 direction,
            D3 stepX, D3 stepY, D3 surfacePoint, D3 surfaceNormal, D3 volumePoint)
        {
            double plane = D3.Dot(surfaceNormal, surfacePoint - origin);
            double PixelSize(D3 ray)
            {
                double denominator = D3.Dot(surfaceNormal, ray);
                if (Math.Abs(denominator) <= 1e-10) return 0;
                D3 delta = decal.Volume.PointToChild(origin + ray * (plane / denominator)) - volumePoint;
                double u = delta.X * decal.Texture.Width, v = delta.Y * decal.Texture.Height;
                return Math.Sqrt(u * u + v * v);
            }
            return Math.Log(Math.Max(1, Math.Max(PixelSize(direction + stepX), PixelSize(direction + stepY))), 2);
        }

        private static void ToLocal(OmniReferenceScene.Instance instance, D3 origin, D3 direction, out D3 localOrigin, out D3 localDirection)
        {
            localOrigin = origin;
            localDirection = direction;
            foreach (DLevel level in instance.Levels)
            {
                localOrigin = level.PointToChild(localOrigin);
                localDirection = level.VectorToChild(localDirection);
            }
        }

        private static bool Occluded(OmniReferenceScene scene, D3 position, D3 geometricNormal, D3 toLight, double distance)
        {
            // 自分の面に当たらないよう、面の向きへ少しだけ離して光へ向かう光線を出す(距離に比べて十分小さい量)。
            double bias = 1e-5 * Math.Max(1.0, (position - scene.Camera.Position).Length);
            D3 start = position + geometricNormal * (D3.Dot(geometricNormal, toLight) >= 0 ? bias : -bias);
            for (int i = 0; i < scene.Instances.Count; i++)
            {
                OmniReferenceScene.Instance instance = scene.Instances[i];
                if (!instance.CastShadows) continue;
                if (IntersectInstance(instance, start, toLight, 0, distance, true, out _, out _, out _, out _)) return true;
            }
            return false;
        }

        private static bool Closest(OmniReferenceScene scene, D3 origin, D3 direction, double tMin, double tMax, out Hit best,
            D3 stepX = default, D3 stepY = default, bool opaqueOnly = false)
        {
            best = default;
            best.T = tMax;
            bool found = false;
            for (int i = 0; i < scene.Instances.Count; i++)
            {
                OmniReferenceScene.Instance instance = scene.Instances[i];
                if (instance.ShadowsOnly || (opaqueOnly && instance.SoftParticleFadeDistance > 0)) continue;
                if (IntersectInstance(instance, origin, direction, tMin, best.T, false,
                    out double t, out int triangle, out double b1, out double b2, stepX, stepY, opaqueOnly))
                {
                    found = true;
                    best = new Hit { Instance = i, Triangle = triangle, T = t, B1 = b1, B2 = b2 };
                }
            }
            return found;
        }

        private static bool IntersectInstance(OmniReferenceScene.Instance instance, D3 origin, D3 direction, double tMin, double tMax, bool any,
            out double t, out int triangle, out double b1, out double b2, D3 stepX = default, D3 stepY = default, bool opaqueOnly = false)
        {
            t = tMax;
            triangle = -1;
            b1 = b2 = 0;
            if (!SlabHit(instance.RootMin, instance.RootMax, origin, InverseOf(direction), tMin, tMax, slack: true)) return false;
            ToLocal(instance, origin, direction, out D3 o, out D3 d);
            OmniReferenceScene.MeshData mesh = instance.Mesh;
            D3 inverse = InverseOf(d);
            bool found = false;
            Stack<int> stack = StackPool;
            stack.Clear();
            stack.Push(0);
            while (stack.Count > 0)
            {
                int node = stack.Pop();
                if (!SlabHit(mesh.NodeMin[node], mesh.NodeMax[node], o, inverse, tMin, t, slack: true)) continue;
                int count = mesh.NodeCount[node];
                if (count == 0)
                {
                    stack.Push(mesh.NodeFirst[node]);
                    stack.Push(mesh.NodeFirst[node] + 1);
                    continue;
                }
                int first = mesh.NodeFirst[node];
                for (int k = first; k < first + count; k++)
                {
                    int tri = mesh.TriangleOrder[k];
                    OmniReferenceScene.Material material = instance.Materials[Math.Min(mesh.TriangleSubmesh[tri], instance.Materials.Length - 1)];
                    if (any && (material.DepthOnly || !material.CastsShadow)) continue;
                    if (opaqueOnly && material.SixWay != null) continue;
                    if (!IntersectTriangle(mesh, tri, o, d, material.Cull, instance.Flipped, tMin, t,
                        out double ht, out double hb1, out double hb2)) continue;
                    if (material.AlphaCutoff >= 0)
                    {
                        double alpha = material.Alpha;
                        if (material.BaseMap != null && mesh.U != null)
                            alpha *= SampleMaterialMap(instance, material, material.BaseMap, tri, hb1, hb2,
                                origin, direction, stepX, stepY)[3];
                        if (alpha < material.AlphaCutoff) continue;
                    }
                    t = ht;
                    if (any) return true;
                    found = true;
                    triangle = tri;
                    b1 = hb1;
                    b2 = hb2;
                }
            }
            return found;
        }

        [ThreadStatic] private static Stack<int> s_Stack;
        private static Stack<int> StackPool => s_Stack ??= new Stack<int>(64);

        private static bool IntersectTriangle(OmniReferenceScene.MeshData mesh, int tri, D3 o, D3 d, int cull, bool flipped,
            double tMin, double tMax, out double t, out double b1, out double b2)
        {
            t = b1 = b2 = 0;
            D3 v0 = mesh.Vertices[mesh.Triangles[tri * 3]];
            D3 e1 = mesh.Vertices[mesh.Triangles[tri * 3 + 1]] - v0;
            D3 e2 = mesh.Vertices[mesh.Triangles[tri * 3 + 2]] - v0;
            D3 p = D3.Cross(d, e2);
            double det = D3.Dot(e1, p);
            if (det == 0 || double.IsNaN(det)) return false;
            // det > 0: 表(Unity の時計回り)から当たった。倍率が負の段があれば裏返る。
            bool front = (det > 0) != flipped;
            if (cull == 2 && !front) return false;
            if (cull == 1 && front) return false;
            double inverse = 1.0 / det;
            D3 s = o - v0;
            b1 = D3.Dot(s, p) * inverse;
            if (b1 < 0 || b1 > 1) return false;
            D3 q = D3.Cross(s, e1);
            b2 = D3.Dot(d, q) * inverse;
            if (b2 < 0 || b1 + b2 > 1) return false;
            t = D3.Dot(e2, q) * inverse;
            return t >= tMin && t < tMax;
        }

        private static D3 InverseOf(D3 d) => new D3(1.0 / d.X, 1.0 / d.Y, 1.0 / d.Z);

        private static bool SlabHit(D3 min, D3 max, D3 origin, D3 inverse, double tMin, double tMax, bool slack)
        {
            double t0 = tMin, t1 = tMax;
            for (int axis = 0; axis < 3; axis++)
            {
                double inv = inverse[axis];
                double o = origin[axis];
                double lo = min[axis], hi = max[axis];
                if (slack)
                {
                    // 箱の判定の丸めで当たりを取りこぼさないよう、箱をわずかに広げる。
                    double pad = (Math.Abs(lo) + Math.Abs(hi)) * 1e-12 + 1e-300;
                    lo -= pad;
                    hi += pad;
                }
                if (double.IsInfinity(inv))
                {
                    if (o < lo || o > hi) return false;
                    continue;
                }
                double a = (lo - o) * inv, b = (hi - o) * inv;
                if (a > b) (a, b) = (b, a);
                if (a > t0) t0 = a;
                if (b < t1) t1 = b;
                if (t0 > t1) return false;
            }
            return true;
        }

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        private static byte ToSrgbByte(double linear, bool linearColorSpace)
        {
            double c = double.IsNaN(linear) ? 0 : Clamp01(linear);
            if (linearColorSpace) c = c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055;
            return (byte)Math.Round(c * 255.0);
        }
    }
}
