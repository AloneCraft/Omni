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
        /// <summary>描いた結果です。<see cref="Pixels"/> は下の行から、sRGB の 8 bit(RGBA)です。</summary>
        public sealed class Image
        {
            public int Width, Height;
            public byte[] Pixels;
            public int HitPixels;
        }

        private struct Hit
        {
            public int Instance, Triangle;
            public double T, B1, B2;
        }

        /// <summary><paramref name="scene"/> を <paramref name="width"/>×<paramref name="height"/> の画素で描きます。</summary>
        public static Image Render(OmniReferenceScene scene, int width, int height, bool parallel = true)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            var image = new Image { Width = width, Height = height, Pixels = new byte[width * height * 4] };
            double tanHalf = Math.Tan(scene.Camera.VerticalFovDegrees * Math.PI / 360.0);
            double aspect = scene.Camera.Aspect > 0 ? scene.Camera.Aspect : width / (double)height;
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
                    D3 color = Shade(scene, scene.Camera.Position, direction, stepX, stepY, out bool hit);
                    if (hit) rowHits++;
                    int index = (y * width + x) * 4;
                    image.Pixels[index] = ToSrgbByte(color.X, scene.LinearColorSpace);
                    image.Pixels[index + 1] = ToSrgbByte(color.Y, scene.LinearColorSpace);
                    image.Pixels[index + 2] = ToSrgbByte(color.Z, scene.LinearColorSpace);
                    image.Pixels[index + 3] = 255;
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

        private static D3 Shade(OmniReferenceScene scene, D3 origin, D3 direction, D3 stepX, D3 stepY, out bool found)
        {
            found = Closest(scene, origin, direction, scene.Camera.Near, double.PositiveInfinity, out Hit hit);
            if (!found) return scene.Background;

            OmniReferenceScene.Instance instance = scene.Instances[hit.Instance];
            OmniReferenceScene.MeshData mesh = instance.Mesh;
            int i0 = mesh.Triangles[hit.Triangle * 3], i1 = mesh.Triangles[hit.Triangle * 3 + 1], i2 = mesh.Triangles[hit.Triangle * 3 + 2];
            double b0 = 1.0 - hit.B1 - hit.B2;
            OmniReferenceScene.Material material = instance.Materials[Math.Min(mesh.TriangleSubmesh[hit.Triangle], instance.Materials.Length - 1)];

            // 法線(Mesh の座標から根の座標へ。逆転置を下の段から順に当てる)。
            D3 v0 = mesh.Vertices[i0], v1 = mesh.Vertices[i1], v2 = mesh.Vertices[i2];
            D3 geometric = D3.Cross(v1 - v0, v2 - v0);
            if (instance.Flipped) geometric = -geometric;
            D3 shadingLocal = mesh.Normals != null
                ? mesh.Normals[i0] * b0 + mesh.Normals[i1] * hit.B1 + mesh.Normals[i2] * hit.B2
                : geometric;
            D3 normal = NormalToRoot(instance, shadingLocal).Normalized();
            D3 geometricRoot = NormalToRoot(instance, geometric).Normalized();

            D3 albedo = material.BaseColor;
            double alpha = material.Alpha;
            if (material.BaseMap != null && mesh.U != null)
            {
                double u = mesh.U[i0] * b0 + mesh.U[i1] * hit.B1 + mesh.U[i2] * hit.B2;
                double v = mesh.V[i0] * b0 + mesh.V[i1] * hit.B1 + mesh.V[i2] * hit.B2;
                double lod = TextureLod(scene, instance, mesh, material, hit, origin, direction, stepX, stepY, u, v);
                double[] texel = material.BaseMap.Sample(u * material.Tiling.X + material.Offset.X, v * material.Tiling.Y + material.Offset.Y, lod);
                albedo = D3.Mul(albedo, new D3(texel[0], texel[1], texel[2]));
                alpha *= texel[3];
            }
            if (material.Unlit) return albedo + material.Emission;

            D3 position = origin + direction * hit.T;
            D3 view = (-direction).Normalized();
            double metallic = material.Metallic, smoothness = material.Smoothness;
            double oneMinusReflectivity = 0.96 - metallic * 0.96;
            double reflectivity = 1.0 - oneMinusReflectivity;
            D3 diffuse = albedo * oneMinusReflectivity;
            D3 specular = new D3(0.04, 0.04, 0.04) * (1 - metallic) + albedo * metallic;
            double perceptualRoughness = 1.0 - smoothness;
            double roughness = Math.Max(perceptualRoughness * perceptualRoughness, 0.0078125);
            double roughness2 = Math.Max(roughness * roughness, 6.103515625e-5);
            double normalizationTerm = roughness * 4.0 + 2.0;
            double grazingTerm = Clamp01(smoothness + reflectivity);

            // 環境光(URP の SH と同じく、法線の向きで環境の色を引く)。鏡面の環境は環境光の色で近似する。
            D3 color = D3.Mul(scene.Ambient(normal), diffuse);
            if (scene.EnvironmentReflections)
            {
                double fresnel = Math.Pow(1.0 - Clamp01(D3.Dot(normal, view)), 4);
                double surfaceReduction = 1.0 / (roughness2 + 1.0);
                D3 reflected = (direction.Normalized() - 2.0 * D3.Dot(direction.Normalized(), normal) * normal).Normalized();
                D3 environment = new D3(
                    specular.X + (grazingTerm - specular.X) * fresnel,
                    specular.Y + (grazingTerm - specular.Y) * fresnel,
                    specular.Z + (grazingTerm - specular.Z) * fresnel) * surfaceReduction;
                color += D3.Mul(scene.Ambient(reflected), environment);
            }

            foreach (OmniReferenceScene.LightData light in scene.Lights)
            {
                if ((light.CullingMask & (1 << instance.Layer)) == 0) continue;
                D3 toLight;
                double attenuation, shadowDistance;
                if (light.Kind == OmniReferenceScene.LightKind.Directional)
                {
                    toLight = -light.Direction;
                    attenuation = 1.0;
                    shadowDistance = double.PositiveInfinity;
                }
                else
                {
                    D3 vector = light.Position - position;
                    double distanceSquared = Math.Max(D3.Dot(vector, vector), 6.103515625e-5);
                    shadowDistance = Math.Sqrt(distanceSquared);
                    toLight = vector * (1.0 / shadowDistance);
                    double factor = distanceSquared / (light.Range * light.Range);
                    double smooth = Clamp01(1.0 - factor * factor);
                    attenuation = smooth * smooth / distanceSquared;
                    if (light.Kind == OmniReferenceScene.LightKind.Spot)
                    {
                        double a = 1.0 / Math.Max(light.CosInner - light.CosOuter, 1e-4);
                        double spot = Clamp01(D3.Dot(-light.Direction, toLight) * a - light.CosOuter * a);
                        attenuation *= spot * spot;
                    }
                }
                double nDotL = Clamp01(D3.Dot(normal, toLight));
                if (nDotL <= 0 || attenuation <= 0) continue;
                if (light.Shadows && scene.Shadows && Occluded(scene, position, geometricRoot, toLight, shadowDistance)) continue;
                D3 half = (toLight + view).Normalized();
                double nDotH = Clamp01(D3.Dot(normal, half));
                double lDotH = Clamp01(D3.Dot(toLight, half));
                double d = nDotH * nDotH * (roughness2 - 1.0) + 1.00001;
                double specularTerm = roughness2 / (d * d * Math.Max(0.1, lDotH * lDotH) * normalizationTerm);
                D3 brdf = diffuse + specular * specularTerm;
                color += D3.Mul(brdf, light.Color) * (attenuation * nDotL);
            }
            return color + material.Emission;
        }

        private static D3 NormalToRoot(OmniReferenceScene.Instance instance, D3 normal)
        {
            for (int level = instance.Levels.Length - 1; level >= 0; level--)
                normal = instance.Levels[level].NormalToParent(normal);
            return normal;
        }

        private static double TextureLod(OmniReferenceScene scene, OmniReferenceScene.Instance instance, OmniReferenceScene.MeshData mesh,
            OmniReferenceScene.Material material, Hit hit, D3 origin, D3 direction, D3 stepX, D3 stepY, double u, double v)
        {
            if (material.BaseMap.Levels.Length <= 1) return 0;
            // 隣の画素の光線が同じ三角形の面と交わる点の UV から、画素あたりの UV の広がりを求める(GPU の mip の選び方と同じ考え)。
            ToLocal(instance, origin, direction, out D3 o, out D3 d);
            ToLocal(instance, origin, direction + stepX, out _, out D3 dx);
            ToLocal(instance, origin, direction + stepY, out _, out D3 dy);
            int i0 = mesh.Triangles[hit.Triangle * 3], i1 = mesh.Triangles[hit.Triangle * 3 + 1], i2 = mesh.Triangles[hit.Triangle * 3 + 2];
            D3 v0 = mesh.Vertices[i0], e1 = mesh.Vertices[i1] - v0, e2 = mesh.Vertices[i2] - v0;
            bool ok = PlaneBarycentric(o, dx, v0, e1, e2, out double x1, out double x2) &
                      PlaneBarycentric(o, dy, v0, e1, e2, out double y1, out double y2);
            if (!ok) return material.BaseMap.Levels.Length - 1;
            double UvAt(double[] channel, double c1, double c2) => channel[i0] * (1 - c1 - c2) + channel[i1] * c1 + channel[i2] * c2;
            double dux = (UvAt(mesh.U, x1, x2) - u) * material.Tiling.X * material.BaseMap.Width;
            double dvx = (UvAt(mesh.V, x1, x2) - v) * material.Tiling.Y * material.BaseMap.Height;
            double duy = (UvAt(mesh.U, y1, y2) - u) * material.Tiling.X * material.BaseMap.Width;
            double dvy = (UvAt(mesh.V, y1, y2) - v) * material.Tiling.Y * material.BaseMap.Height;
            double lengthX = Math.Sqrt(dux * dux + dvx * dvx), lengthY = Math.Sqrt(duy * duy + dvy * dvy);
            double major = Math.Max(lengthX, lengthY), minor = Math.Min(lengthX, lengthY);
            int aniso = Math.Max(1, material.BaseMap.AnisoLevel);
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

        private static bool Closest(OmniReferenceScene scene, D3 origin, D3 direction, double tMin, double tMax, out Hit best)
        {
            best = default;
            best.T = tMax;
            bool found = false;
            for (int i = 0; i < scene.Instances.Count; i++)
            {
                if (IntersectInstance(scene.Instances[i], origin, direction, tMin, best.T, false, out double t, out int triangle, out double b1, out double b2))
                {
                    found = true;
                    best = new Hit { Instance = i, Triangle = triangle, T = t, B1 = b1, B2 = b2 };
                }
            }
            return found;
        }

        private static bool IntersectInstance(OmniReferenceScene.Instance instance, D3 origin, D3 direction, double tMin, double tMax, bool any,
            out double t, out int triangle, out double b1, out double b2)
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
                    int cull = instance.Materials[Math.Min(mesh.TriangleSubmesh[tri], instance.Materials.Length - 1)].Cull;
                    if (IntersectTriangle(mesh, tri, o, d, cull, instance.Flipped, tMin, t, out double ht, out double hb1, out double hb2))
                    {
                        if (any && instance.Materials[Math.Min(mesh.TriangleSubmesh[tri], instance.Materials.Length - 1)].AlphaCutoff < 0)
                        {
                            t = ht;
                            return true;
                        }
                        found = true;
                        t = ht;
                        triangle = tri;
                        b1 = hb1;
                        b2 = hb2;
                    }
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
