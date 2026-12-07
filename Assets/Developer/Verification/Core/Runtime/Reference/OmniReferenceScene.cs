using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;

namespace Omni.Verification.Reference
{
    /// <summary>
    /// 正解の見本を描くために、Scene の一部(根の下)を double の値へ写し取ったものです。写し取りは main thread で行い、
    /// 描くこと(<see cref="OmniReferenceTracer"/>)は別のスレッドで行えます。
    /// 位置・向き・大きさは、Logical を持つ物は Logical の値を、持たない物は Unity の Transform の値を使い、根から測ります。
    /// </summary>
    public sealed class OmniReferenceScene
    {
        internal const string VertexColorTag = "OmniReferenceVertexColor";
        public enum LightKind { Directional, Point, Spot }

        public sealed class CameraData
        {
            public D3 Position;
            public DQuat Rotation = DQuat.Identity;
            public double VerticalFovDegrees = 60, Aspect, Near = 0.03;
        }

        public sealed class MeshData
        {
            public D3[] Vertices, Normals;
            internal D3[] VertexColors;
            public double[] U, V;
            internal double[] LightmapU, LightmapV;
            public int[] Triangles, TriangleSubmesh, TriangleOrder;
            public D3[] NodeMin, NodeMax;
            public int[] NodeFirst, NodeCount;
        }

        public sealed class TextureData
        {
            public int Width, Height, AnisoLevel;
            public bool Bilinear, RepeatU, RepeatV;
            /// <summary>mip ごとの線形 RGBA(下の行から)。</summary>
            public float[][] Levels;
            public int[] LevelWidth, LevelHeight;

            public double[] Sample(double u, double v, double lod)
            {
                if (Levels.Length == 1 || lod <= 0) return SampleLevel(0, u, v);
                lod = Math.Min(lod, Levels.Length - 1);
                int low = (int)Math.Floor(lod);
                double f = lod - low;
                double[] a = SampleLevel(low, u, v);
                if (f <= 0 || low + 1 >= Levels.Length) return a;
                double[] b = SampleLevel(low + 1, u, v);
                for (int i = 0; i < 4; i++) a[i] += (b[i] - a[i]) * f;
                return a;
            }

            private double[] SampleLevel(int level, double u, double v)
            {
                int w = LevelWidth[level], h = LevelHeight[level];
                float[] data = Levels[level];
                var result = new double[4];
                if (!Bilinear)
                {
                    int x = Wrap((int)Math.Floor(u * w), w, RepeatU), y = Wrap((int)Math.Floor(v * h), h, RepeatV);
                    for (int c = 0; c < 4; c++) result[c] = data[(y * w + x) * 4 + c];
                    return result;
                }
                double px = u * w - 0.5, py = v * h - 0.5;
                double fx0 = Math.Floor(px), fy0 = Math.Floor(py);
                double fx = px - fx0, fy = py - fy0;
                // とても大きな UV(地面の 10 万回のくり返しなど)でも、整数に直す前に周期で畳む。
                long ix = (long)(RepeatU ? fx0 - Math.Floor(fx0 / w) * w : fx0);
                long iy = (long)(RepeatV ? fy0 - Math.Floor(fy0 / h) * h : fy0);
                int x0 = Wrap(ix, w, RepeatU), x1 = Wrap(ix + 1, w, RepeatU), y0 = Wrap(iy, h, RepeatV), y1 = Wrap(iy + 1, h, RepeatV);
                for (int c = 0; c < 4; c++)
                {
                    double a = data[(y0 * w + x0) * 4 + c], b = data[(y0 * w + x1) * 4 + c];
                    double d = data[(y1 * w + x0) * 4 + c], e = data[(y1 * w + x1) * 4 + c];
                    result[c] = (a + (b - a) * fx) * (1 - fy) + (d + (e - d) * fx) * fy;
                }
                return result;
            }

            private static int Wrap(long i, int n, bool repeat)
            {
                if (repeat)
                {
                    long m = i % n;
                    return (int)(m < 0 ? m + n : m);
                }
                return (int)Math.Max(0, Math.Min(n - 1, i));
            }
        }

        public sealed class Material
        {
            internal (D3 Direction, double Intensity)? MoonKeyLight;
            internal OmniReferenceNebula Nebula;
            internal OmniReferenceStar Star;
            internal OmniReferenceBlackHole BlackHole;
            internal (TextureData RightTopBack, TextureData LeftBottomFront)? SixWay;
            public D3 BaseColor = new D3(1, 1, 1), Emission = D3.Zero;
            public double Alpha = 1, Smoothness = 0.5, Metallic, AlphaCutoff = -1;
            public TextureData BaseMap;
            public D3 Tiling = new D3(1, 1, 0), Offset = D3.Zero;
            public bool Unlit;
            internal bool DepthOnly;
            internal double? WireDistanceScale;
            internal bool BakedDiffuseOnly;
            internal bool CastsShadow = true;
            internal bool BlinnPhong;
            internal bool UseVertexColors;
            internal D3 BlinnSpecular;
            internal TextureData BlinnSpecularMap;
            internal bool GlossFromBaseAlpha;
            internal bool SkipEnvironmentReflection;
            /// <summary>0: 両面、1: 表を描かない、2: 裏を描かない(URP の _Cull と同じ)。</summary>
            public int Cull = 2;
        }

        public sealed class Instance
        {
            public string Name;
            public MeshData Mesh;
            public Material[] Materials;
            /// <summary>根から物体までの変換(根に近い順)。</summary>
            public DLevel[] Levels;
            public D3 RootMin, RootMax;
            public bool CastShadows, ShadowsOnly, Flipped;
            internal bool UseReflectionProbes;
            internal double SoftParticleFadeDistance;
            internal OmniReferenceTerrainLayers TerrainLayers;
            internal BakedLightmap Lightmap;
            internal D3[] ProbeIrradiance;
            internal bool UseApv;
            internal bool HasBakedLighting => Lightmap != null || ProbeIrradiance != null || UseApv;
            public int Layer;
            public uint RenderingLayerMask;
        }

        internal sealed class BakedLightmap
        {
            internal TextureData Color, Direction;
            internal Vector4 ScaleOffset;
        }

        internal sealed class DecalData
        {
            public DLevel Volume;
            public TextureData Texture;
            public D3 Tint = new D3(1, 1, 1);
            public bool SampleParticleTextureMips;
            public Vector2 UvScale, UvBias;
            public D3 Normal;
            public double NormalOpacity;
            public Vector4 Maos;
            public double Opacity;
            public uint RenderingLayerMask;
        }

        public sealed class LightData
        {
            public LightKind Kind;
            public D3 Color, Position, Direction;
            public double Range = 10, CosOuter, CosInner;
            public bool Shadows;
            internal bool BakedOnly;
            public int CullingMask = ~0;
        }

        public readonly CameraData Camera = new CameraData();
        public readonly List<Instance> Instances = new List<Instance>();
        public readonly List<LightData> Lights = new List<LightData>();
        internal readonly List<DecalData> Decals = new List<DecalData>();
        internal readonly List<OmniReferenceScreenGeometry.Primitive> ScreenPrimitives = new();
        internal readonly List<OmniReferenceTerrainSand.Particle> TerrainSand = new();
        internal TextureData TerrainSandNoise;
        public D3 Background;
        internal bool HasHdrReference;
        internal OmniReferenceDepthMarch DepthMarch;
        public bool LinearColorSpace = true, Shadows = true, EnvironmentReflections;
        /// <summary>写し取れなかった物の説明(画面と撮影の結果に出す)。</summary>
        public readonly List<string> Notes = new List<string>();

        private const int AmbientWidth = 64, AmbientHeight = 32;
        private static readonly Vector3[] s_AmbientDirections = BuildAmbientDirections();
        private D3[] m_Ambient;

        /// <summary>向き <paramref name="direction"/>(根の座標)の環境光の色。</summary>
        public D3 Ambient(D3 direction) => SampleAmbient(m_Ambient, direction);

        private D3 SampleAmbient(D3[] samples, D3 direction)
        {
            direction = Rotate(m_RootToWorld, direction).Normalized();
            double longitude = Math.Atan2(direction.Z, direction.X), latitude = Math.Asin(Math.Max(-1, Math.Min(1, direction.Y)));
            double fx = (longitude / (2 * Math.PI) + 0.5) * AmbientWidth - 0.5, fy = (latitude / Math.PI + 0.5) * AmbientHeight - 0.5;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            double ax = fx - x0, ay = fy - y0;
            D3 At(int x, int y) => samples[Math.Max(0, Math.Min(AmbientHeight - 1, y)) * AmbientWidth + ((x % AmbientWidth) + AmbientWidth) % AmbientWidth];
            return (At(x0, y0) * (1 - ax) + At(x0 + 1, y0) * ax) * (1 - ay) + (At(x0, y0 + 1) * (1 - ax) + At(x0 + 1, y0 + 1) * ax) * ay;
        }

        private DQuat m_RootToWorld = DQuat.Identity;
        private D3 m_RootScale = new D3(1, 1, 1);
        private D3 m_RootOrigin;
        private OmniReferenceApv.Bake m_Apv;
        private readonly List<OmniReferenceReflectionProbe> m_ReflectionProbes = new List<OmniReferenceReflectionProbe>();
        private OmniReferenceReflectionProbe m_DefaultReflection;
        private double m_LightmapMultiplier = 1;
        private double m_LightmapAlphaExponent;
        private static D3 Rotate(DQuat q, D3 v) => q.Rotate(v);

        /// <summary>受け面が参照するベイク済みの拡散光を UV1 で読みます。ライトマップがなければ共通の環境光を使います。</summary>
        internal D3 DiffuseIrradiance(Instance instance, int i0, int i1, int i2, double b1, double b2,
            D3 normal, D3 position, D3 view)
        {
            BakedLightmap lightmap = instance.Lightmap;
            if (instance.UseApv)
            {
                D3 worldPosition = m_RootOrigin + m_RootToWorld.Rotate(D3.Mul(position, m_RootScale));
                D3 worldNormal = m_RootToWorld.Rotate(D3.Div(normal, m_RootScale)).Normalized();
                D3 worldView = m_RootToWorld.Rotate(D3.Mul(view, m_RootScale)).Normalized();
                if (m_Apv.TryEvaluate(worldPosition, worldNormal, worldView, out D3 irradiance))
                    return irradiance;
            }
            if (lightmap == null)
                return instance.ProbeIrradiance == null ? Ambient(normal) : SampleAmbient(instance.ProbeIrradiance, normal);

            MeshData mesh = instance.Mesh;
            double b0 = 1.0 - b1 - b2;
            double u = mesh.LightmapU[i0] * b0 + mesh.LightmapU[i1] * b1 + mesh.LightmapU[i2] * b2;
            double v = mesh.LightmapV[i0] * b0 + mesh.LightmapV[i1] * b1 + mesh.LightmapV[i2] * b2;
            u = u * lightmap.ScaleOffset.x + lightmap.ScaleOffset.z;
            v = v * lightmap.ScaleOffset.y + lightmap.ScaleOffset.w;
            double[] color = lightmap.Color.Sample(u, v, 0);
            double factor = m_LightmapMultiplier;
            if (m_LightmapAlphaExponent > 0) factor *= Math.Pow(Math.Max(0, color[3]), m_LightmapAlphaExponent);

            if (lightmap.Direction != null)
            {
                double[] encoded = lightmap.Direction.Sample(u, v, 0);
                D3 normalWorld = m_RootToWorld.Rotate(D3.Div(normal, m_RootScale)).Normalized();
                var dominantDirection = new D3(encoded[0] - 0.5, encoded[1] - 0.5, encoded[2] - 0.5);
                // URP の SampleDirectionalLightmap と同じ half-Lambert と再調整係数。
                factor *= (D3.Dot(normalWorld, dominantDirection) + 0.5) / Math.Max(0.0001, encoded[3]);
            }
            return new D3(color[0], color[1], color[2]) * factor;
        }

        internal bool HasReflectionProbes => m_ReflectionProbes.Count > 0;

        internal D3 SampleReflection(D3 position, D3 direction, double roughness, bool useLocalProbes)
        {
            D3 irradiance = D3.Zero;
            double totalWeight = 0;
            D3 worldDirection = m_RootToWorld.Rotate(direction);
            if (useLocalProbes)
            {
                D3 worldPosition = m_RootToWorld.Rotate(D3.Mul(position, m_RootScale));
                foreach (OmniReferenceReflectionProbe probe in m_ReflectionProbes)
                {
                    double weight = Math.Min(1 - totalWeight, probe.Weight(worldPosition));
                    if (weight <= 0) continue;
                    irradiance += probe.Sample(worldPosition, worldDirection, roughness) * weight;
                    totalWeight += weight;
                    if (totalWeight >= 0.99) break;
                }
            }
            if (totalWeight < 0.99)
            {
                if (m_DefaultReflection != null)
                    irradiance += m_DefaultReflection.SampleDirection(worldDirection, roughness) * (1 - totalWeight);
                else if (EnvironmentReflections)
                    irradiance += Ambient(direction) * (1 - totalWeight);
            }
            return irradiance;
        }

        // ---- 写し取り(main thread) -------------------------------------------------------------------------

        private static readonly Dictionary<EntityId, (int Version, MeshData Data)> s_Meshes = new Dictionary<EntityId, (int, MeshData)>();
        private static readonly Dictionary<EntityId, (int Version, TextureData Data)> s_Textures = new Dictionary<EntityId, (int, TextureData)>();

        /// <summary>
        /// <paramref name="source"/> の Camera から見た、<paramref name="root"/> の下の物を写し取ります。
        /// 根は Camera の祖先でなければなりません(Camera の位置も根から測るため)。
        /// </summary>
        public static OmniReferenceScene Capture(UnityEngine.Camera source, Transform root, float aspect,
            UnityEngine.Material referenceMaterial = null, bool projectDecalColor = false,
            ReflectionProbe[] reflectionProbes = null, bool displayPostProcessing = false,
            UnityEngine.Material fullscreenMaterial = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (root == null) throw new ArgumentNullException(nameof(root));
            var scene = new OmniReferenceScene();
            if (!TryLevels(source.transform, root, out DLevel[] cameraLevels))
                throw new InvalidOperationException("正解の見本の根が、Camera の祖先ではありません: " + root.name);
            (scene.Camera.Position, scene.Camera.Rotation) = PoseInRoot(cameraLevels);
            scene.Camera.VerticalFovDegrees = source.fieldOfView;
            scene.Camera.Aspect = aspect;
            foreach (OmniReferenceTerrainSand sand in root.GetComponentsInChildren<OmniReferenceTerrainSand>(false))
                if (sand.isActiveAndEnabled) sand.Capture(scene, root);
            scene.Camera.Near = source.TryGetComponent(out RadialCamera radial) && radial.enabled &&
                ((Omni.Logical.Scalar)radial.nearClip).TryToDouble(out double near) ? near : source.nearClipPlane;
            scene.LinearColorSpace = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Color background = source.backgroundColor;
            scene.Background = source.clearFlags == CameraClearFlags.SolidColor || source.clearFlags == CameraClearFlags.Color
                ? ToD3(scene.LinearColorSpace ? background.linear : background)
                : D3.Zero;
            if (source.clearFlags == CameraClearFlags.Skybox && RenderSettings.skybox != null)
                scene.Notes.Add("空(Skybox)は見本で描かない");
            UniversalAdditionalCameraData data = source.GetUniversalAdditionalCameraData();
            scene.Shadows = data == null || data.renderShadows;
            if (data != null && data.renderPostProcessing)
                scene.Notes.Add(displayPostProcessing ? "CPU 画像の表示には共通の URP 後処理を適用" : "後処理は見本で再現しない");
            if (RenderSettings.fog) scene.Notes.Add("霧は見本で再現しない");
            scene.EnvironmentReflections = RenderSettings.skybox != null || RenderSettings.defaultReflectionMode == DefaultReflectionMode.Custom;

            Quaternion rootRotation = root.rotation;
            scene.m_RootToWorld = new DQuat(rootRotation.x, rootRotation.y, rootRotation.z, rootRotation.w);
            Vector3 rootScale = root.lossyScale;
            scene.m_RootScale = new D3(rootScale.x, rootScale.y, rootScale.z);
            if (root.TryGetComponent(out OmniReferenceApv apv) && apv.isActiveAndEnabled)
            {
                Vector3 origin = root.position;
                scene.m_RootOrigin = new D3(origin.x, origin.y, origin.z);
                scene.m_Apv = apv.Capture();
            }
            if (fullscreenMaterial != null && fullscreenMaterial.shader != null &&
                fullscreenMaterial.shader.name == "Omni Samples/OmniGraphDepthMarch")
            {
                Vector4 sphere = fullscreenMaterial.GetVector("_Sphere");
                Vector4 torus = fullscreenMaterial.GetVector("_Torus");
                Vector4 look = fullscreenMaterial.GetVector("_Look");
                if (look.x == 0)
                {
                    Vector3 position = root.position;
                    scene.DepthMarch = new OmniReferenceDepthMarch
                    {
                        RootPosition = new D3(position.x, position.y, position.z),
                        RootRotation = scene.m_RootToWorld, RootScale = scene.m_RootScale,
                        SphereCenter = new D3(sphere.x, sphere.y, sphere.z), SphereRadius = sphere.w,
                        TorusCenter = new D3(torus.x, torus.y, torus.z), TorusRadius = torus.w,
                        Steps = Math.Clamp((int)look.y, 8, 256), MaxDistance = Math.Max(look.z, 1),
                    };
                }
            }
            if (reflectionProbes != null && reflectionProbes.Length > 0)
            {
                Vector3 position = root.position;
                var worldOrigin = new D3(position.x, position.y, position.z);
                foreach (ReflectionProbe sourceProbe in reflectionProbes)
                {
                    if (sourceProbe == null || sourceProbe.gameObject.scene != root.gameObject.scene)
                        throw new InvalidOperationException("見本用の反射プローブを比較シーンから参照してください。");
                    if (!sourceProbe.isActiveAndEnabled) continue;
                    OmniReferenceReflectionProbe captured = OmniReferenceReflectionProbe.Capture(sourceProbe, worldOrigin);
                    if (captured == null)
                        throw new InvalidOperationException("見本の反射には、回転なしの固定プローブと読み取り可能な線形 Cubemap が必要です。 " + sourceProbe.name);
                    scene.m_ReflectionProbes.Add(captured);
                }
                scene.m_ReflectionProbes.Sort((a, b) => a.Importance == b.Importance
                    ? a.VolumeSquared.CompareTo(b.VolumeSquared)
                    : b.Importance.CompareTo(a.Importance));
                Texture environment = ReflectionProbe.defaultTexture;
                if (environment != null)
                {
                    scene.m_DefaultReflection = OmniReferenceReflectionProbe.CaptureDefault(environment);
                    scene.EnvironmentReflections |= scene.m_DefaultReflection != null;
                    if (scene.m_DefaultReflection == null)
                        scene.Notes.Add("既定の反射 Cubemap を見本に読み出せません: " + environment.name);
                }
            }
            scene.m_Ambient = CaptureProbe(RenderSettings.ambientProbe);

            int mask = source.cullingMask;
            LightmapData[] lightmaps = LightmapSettings.lightmaps;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            bool legacyProbes = urp != null &&
                urp.lightProbeSystem == LightProbeSystem.LegacyLightProbes &&
                LightmapSettings.lightProbes != null && LightmapSettings.lightProbes.count > 0;
            bool directionalLightmaps = LightmapSettings.lightmapsMode == LightmapsMode.CombinedDirectional;
            // 色には TextureOf の線形サンプルを使い、現在のシェーダーと同じ符号化だけを解除します。
            if (GraphicsSettings.HasShaderDefine(BuiltinShaderDefine.UNITY_LIGHTMAP_RGBM_ENCODING))
            {
                scene.m_LightmapMultiplier = scene.LinearColorSpace ? 34.493242 : 5.0;
                scene.m_LightmapAlphaExponent = scene.LinearColorSpace ? 2.2 : 1.0;
            }
            else if (GraphicsSettings.HasShaderDefine(BuiltinShaderDefine.UNITY_LIGHTMAP_DLDR_ENCODING))
            {
                scene.m_LightmapMultiplier = scene.LinearColorSpace ? 4.59 : 2.0;
            }
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!renderer.enabled || (mask & (1 << renderer.gameObject.layer)) == 0) continue;
                // Terrain の GPU 用パッチと植生は、その場で生成された描画物です。CPU は元の地形を評価します。
                if ((renderer.gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0 &&
                    renderer.GetComponentInParent<Terrain>() != null) continue;
                if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                if (!TryLevels(renderer.transform, root, out DLevel[] levels))
                {
                    scene.Notes.Add("位置を double で表せない物: " + renderer.name);
                    continue;
                }
                Mesh sourceMesh = filter.sharedMesh;
                if (sourceMesh.subMeshCount == 1 &&
                    sourceMesh.GetTopology(0) is MeshTopology.Points or MeshTopology.Lines)
                {
                    var material = MaterialOf(referenceMaterial != null ? referenceMaterial : renderer.sharedMaterial, scene);
                    if (sourceMesh.isReadable && material.Unlit)
                        scene.CaptureScreenPrimitives(sourceMesh, levels, material.BaseColor + material.Emission);
                    else
                        scene.Notes.Add("見本に描けない線または点の Mesh: " + sourceMesh.name);
                    continue;
                }
                MeshData mesh = MeshOf(filter.sharedMesh);
                if (mesh == null)
                {
                    scene.Notes.Add("読めない Mesh: " + filter.sharedMesh.name);
                    continue;
                }
                var instance = new Instance
                {
                    Name = renderer.name,
                    Mesh = mesh,
                    Levels = levels,
                    Layer = renderer.gameObject.layer,
                    RenderingLayerMask = renderer.renderingLayerMask,
                    UseReflectionProbes = renderer.reflectionProbeUsage != ReflectionProbeUsage.Off,
                    CastShadows = renderer.shadowCastingMode != ShadowCastingMode.Off,
                    ShadowsOnly = renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly,
                    Materials = Array.ConvertAll(renderer.sharedMaterials, material => MaterialOf(referenceMaterial != null ? referenceMaterial : material, scene)),
                };
                if (renderer.TryGetComponent(out OmniReferenceSoftParticle softParticle))
                    instance.SoftParticleFadeDistance = softParticle.FadeDistance;
                if (renderer.TryGetComponent(out OmniReferenceTerrainSurface terrainSurface))
                {
                    Terrain terrain = terrainSurface.Source;
                    if (terrain != null && terrain.transform.IsChildOf(root))
                        instance.TerrainLayers = OmniReferenceTerrainLayers.Capture(terrain, TextureOf);
                    if (instance.TerrainLayers == null)
                        scene.Notes.Add("地表レイヤーを取得できない Terrain: " + renderer.name);
                }
                int lightmapIndex = renderer.lightmapIndex;
                if (lightmaps != null && (uint)lightmapIndex < (uint)lightmaps.Length &&
                    lightmaps[lightmapIndex] is LightmapData baked && baked.lightmapColor != null)
                {
                    if (mesh.LightmapU == null)
                        scene.Notes.Add("ライトマップ用の UV1 を読めない Mesh: " + filter.sharedMesh.name);
                    else
                        instance.Lightmap = new BakedLightmap
                        {
                            Color = TextureOf(baked.lightmapColor),
                            Direction = directionalLightmaps && baked.lightmapDir != null ? TextureOf(baked.lightmapDir) : null,
                            ScaleOffset = renderer.lightmapScaleOffset,
                        };
                }
                instance.UseApv = scene.m_Apv != null && instance.Lightmap == null &&
                    renderer.lightProbeUsage == LightProbeUsage.BlendProbes;
                if (legacyProbes && instance.Lightmap == null && renderer.lightProbeUsage == LightProbeUsage.BlendProbes)
                {
                    // カメラ用の保守 Bounds はベイクしたプローブの空間に属さない。
                    Vector3 anchor = renderer.probeAnchor != null ? renderer.probeAnchor.position :
                        RadialPhysicalBounds.Transform(renderer.transform.localToWorldMatrix, sourceMesh.bounds).center;
                    LightProbes.GetInterpolatedProbe(anchor, renderer, out SphericalHarmonicsL2 interpolated);
                    instance.ProbeIrradiance = CaptureProbe(interpolated);
                }
                double sign = 1;
                foreach (DLevel level in levels) sign *= Math.Sign(level.Scale.X) * Math.Sign(level.Scale.Y) * Math.Sign(level.Scale.Z);
                instance.Flipped = sign < 0;
                RootBounds(instance);
                scene.Instances.Add(instance);
            }
            foreach (SkinnedMeshRenderer skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                if (skinned.enabled) scene.Notes.Add("見本で描かない Skinned Mesh: " + skinned.name);
            if (projectDecalColor) scene.CaptureDecals(root, mask);

            foreach (Light light in Object.FindObjectsByType<Light>())
            {
                if (!light.enabled || light.gameObject.scene != root.gameObject.scene) continue;
                var data2 = new LightData
                {
                    CullingMask = light.cullingMask,
                    Shadows = light.shadows != LightShadows.None &&
                        (light.type == LightType.Directional || urp == null || urp.supportsAdditionalLightShadows),
#if UNITY_EDITOR
                    BakedOnly = light.lightmapBakeType == LightmapBakeType.Baked,
#else
                    // Light.lightmapBakeType は Editor でしか使えない(Player 向けのコンパイルが通らなかった。2026-11-22)。Player では焼いた光の区別をしない。
                    BakedOnly = false,
#endif
                };
                Color color = scene.LinearColorSpace ? light.color.linear : light.color;
                D3 finalColor = ToD3(color) * light.intensity;
                if (GraphicsSettings.lightsUseColorTemperature && light.useColorTemperature)
                    finalColor = D3.Mul(finalColor, ToD3(Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature)));
                data2.Color = finalColor;
                if (light.type == LightType.Directional)
                {
                    data2.Kind = LightKind.Directional;
                    // 向きは Unity の世界から根の座標へ直す。
                    Vector3 forward = light.transform.forward;
                    data2.Direction = scene.m_RootToWorld.Conjugate.Rotate(new D3(forward.x, forward.y, forward.z)).Normalized();
                    scene.Lights.Add(data2);
                    continue;
                }
                if (light.type != LightType.Point && light.type != LightType.Spot)
                {
                    scene.Notes.Add("見本で描かない光: " + light.name);
                    continue;
                }
                if (!TryLevels(light.transform, root, out DLevel[] lightLevels))
                {
                    if (light.transform.IsChildOf(root)) scene.Notes.Add("位置を double で表せない光: " + light.name);
                    continue;
                }
                D3 lightPosition = D3.Zero;
                D3 lightForward = new D3(0, 0, 1);
                for (int i = lightLevels.Length - 1; i >= 0; i--)
                {
                    lightPosition = lightLevels[i].PointToParent(lightPosition);
                    lightForward = lightLevels[i].Rotation.Rotate(lightForward);
                }
                data2.Kind = light.type == LightType.Point ? LightKind.Point : LightKind.Spot;
                data2.Position = lightPosition;
                data2.Direction = lightForward.Normalized();
                data2.Range = light.range;
                data2.CosOuter = Math.Cos(light.spotAngle * Math.PI / 360.0);
                data2.CosInner = Math.Cos(light.innerSpotAngle * Math.PI / 360.0);
                scene.Lights.Add(data2);
            }
            return scene;
        }

        private static Vector3[] BuildAmbientDirections()
        {
            var directions = new Vector3[AmbientWidth * AmbientHeight];
            for (int y = 0; y < AmbientHeight; y++)
            for (int x = 0; x < AmbientWidth; x++)
            {
                double longitude = ((x + 0.5) / AmbientWidth - 0.5) * 2 * Math.PI;
                double latitude = ((y + 0.5) / AmbientHeight - 0.5) * Math.PI;
                directions[y * AmbientWidth + x] = new Vector3((float)(Math.Cos(latitude) * Math.Cos(longitude)),
                    (float)Math.Sin(latitude), (float)(Math.Cos(latitude) * Math.Sin(longitude)));
            }
            return directions;
        }

        private static D3[] CaptureProbe(SphericalHarmonicsL2 probe)
        {
            var colors = new Color[s_AmbientDirections.Length];
            probe.Evaluate(s_AmbientDirections, colors);
            return Array.ConvertAll(colors, ToD3);
        }

        private void CaptureDecals(Transform root, int cameraMask)
        {
            foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(false))
            {
                if (!projector.enabled || (cameraMask & (1 << projector.gameObject.layer)) == 0) continue;
                Vector3 size = projector.size;
                var material = projector.material;
                bool hasConstants = projector.TryGetComponent(out OmniReferenceDecalSurface constants);
                Texture2D texture = material != null && material.HasProperty("Base_Map")
                    ? material.GetTexture("Base_Map") as Texture2D : null;
                if (projector.scaleMode != DecalScaleMode.ScaleInvariant || projector.startAngleFade < 180 ||
                    size.x <= 0 || size.y <= 0 || size.z <= 0 || material == null ||
                    (!hasConstants && (texture == null || !texture.isReadable)) ||
                    !TryLevels(projector.transform, root, out DLevel[] levels))
                {
                    Notes.Add("見本で投影できない Decal: " + projector.name);
                    continue;
                }

                (D3 position, DQuat rotation) = PoseInRoot(levels);
                Vector3 pivot = projector.pivot;
                // URP の Scale Invariant 投影体は Transform の拡縮を無視し、ローカル X/Y を UV にします。
                D3 center = position + rotation.Rotate(new D3(pivot.x, pivot.y, pivot.z));
                var extent = new D3(size.x, size.y, size.z);
                double range = projector.drawDistance + extent.Length * 0.5;
                double distance = (Camera.Position - center).Length;
                if (distance >= range) continue;
                double fadeWidth = range * (1 - projector.fadeScale);
                double fade = fadeWidth > 0 ? Math.Min(1, (range - distance) / fadeWidth) : 1;
                Vector4 tangentNormal = hasConstants ? constants.NormalAndOpacity : Vector4.zero;
                Decals.Add(new DecalData
                {
                    Volume = new DLevel(center, rotation, extent),
                    Texture = hasConstants ? null : TextureOf(texture),
                    UvScale = projector.uvScale,
                    UvBias = projector.uvBias,
                    // 投影体から見て手前を向く -Z が、Decal の tangent-space normal の +Z にあたります。
                    Normal = rotation.Rotate(new D3(tangentNormal.x, tangentNormal.y, -tangentNormal.z)).Normalized(),
                    NormalOpacity = tangentNormal.w,
                    Maos = hasConstants ? constants.Maos : Vector4.zero,
                    Opacity = projector.fadeFactor * fade,
                    RenderingLayerMask = projector.renderingLayerMask,
                });
            }

            foreach (OmniReferenceDecalParticle particle in root.GetComponentsInChildren<OmniReferenceDecalParticle>(false))
            {
                if (!particle.isActiveAndEnabled || (cameraMask & (1 << particle.gameObject.layer)) == 0) continue;
                if (particle.Size <= 0 || particle.Texture == null || !TryLevels(particle.transform, root, out DLevel[] levels))
                {
                    Notes.Add("見本で投影できない Decal 粒子: " + particle.name);
                    continue;
                }
                (D3 position, DQuat rotation) = PoseInRoot(levels);
                Vector3 tint = particle.LinearTint;
                double size = particle.Size;
                Decals.Add(new DecalData
                {
                    Volume = new DLevel(position, rotation, new D3(size, size, size)),
                    Texture = TextureOf(particle.Texture),
                    Tint = new D3(tint.x, tint.y, tint.z),
                    SampleParticleTextureMips = true,
                    UvScale = Vector2.one,
                    Maos = new Vector4(0, 1, particle.Smoothness, 1),
                    Opacity = 1,
                    RenderingLayerMask = uint.MaxValue,
                });
            }
        }

        private static (D3 Position, DQuat Rotation) PoseInRoot(DLevel[] levels)
        {
            D3 position = D3.Zero;
            DQuat rotation = DQuat.Identity;
            for (int i = levels.Length - 1; i >= 0; i--)
            {
                position = levels[i].PointToParent(position);
                rotation = levels[i].Rotation * rotation;
            }
            return (position, rotation.Normalized());
        }

        private void CaptureScreenPrimitives(Mesh mesh, DLevel[] levels, D3 color)
        {
            Vector3[] vertices = mesh.vertices;
            int[] indices = mesh.GetIndices(0);
            bool isPoint = mesh.GetTopology(0) == MeshTopology.Points;
            int stride = isPoint ? 1 : 2;
            D3 ToRoot(int index)
            {
                Vector3 vertex = vertices[index];
                var position = new D3(vertex.x, vertex.y, vertex.z);
                for (int i = levels.Length - 1; i >= 0; i--) position = levels[i].PointToParent(position);
                return position;
            }
            for (int i = 0; i < indices.Length; i += stride)
            {
                D3 first = ToRoot(indices[i]);
                D3 last = isPoint ? first : ToRoot(indices[i + 1]);
                ScreenPrimitives.Add(new OmniReferenceScreenGeometry.Primitive(first, last, color, isPoint));
            }
        }

        /// <summary>根から <paramref name="target"/> までの変換を、根に近い順に求めます。根の下でなければ false。</summary>
        public static bool TryLevels(Transform target, Transform root, out DLevel[] levels)
        {
            var path = new List<Transform>();
            for (Transform node = target; node != root; node = node.parent)
            {
                if (node == null)
                {
                    levels = null;
                    return false;
                }
                path.Add(node);
            }
            path.Reverse();
            levels = new DLevel[path.Count];
            for (int i = 0; i < path.Count; i++)
            {
                if (!TryLevel(path[i], out levels[i])) return false;
            }
            return true;
        }

        private static bool TryLevel(Transform node, out DLevel level)
        {
            if (node.TryGetComponent(out LogicalTransform logical))
            {
                Omni.Logical.Vector3 p = logical.LocalPosition, s = logical.LocalScale;
                Omni.Logical.Quaternion q = logical.LocalRotation;
                if (p.X.TryToDouble(out double px) && p.Y.TryToDouble(out double py) && p.Z.TryToDouble(out double pz) &&
                    s.X.TryToDouble(out double sx) && s.Y.TryToDouble(out double sy) && s.Z.TryToDouble(out double sz) &&
                    q.X.TryToDouble(out double qx) && q.Y.TryToDouble(out double qy) && q.Z.TryToDouble(out double qz) &&
                    q.W.TryToDouble(out double qw))
                {
                    level = new DLevel(new D3(px, py, pz), new DQuat(qx, qy, qz, qw).Normalized(), new D3(sx, sy, sz));
                    return true;
                }
                level = default;
                return false;
            }
            Vector3 lp = node.localPosition, ls = node.localScale;
            Quaternion lq = node.localRotation;
            level = new DLevel(new D3(lp.x, lp.y, lp.z), new DQuat(lq.x, lq.y, lq.z, lq.w).Normalized(), new D3(ls.x, ls.y, ls.z));
            return true;
        }

        private static void RootBounds(Instance instance)
        {
            D3 min = new D3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            D3 max = -min;
            D3 lo = instance.Mesh.NodeMin[0], hi = instance.Mesh.NodeMax[0];
            for (int corner = 0; corner < 8; corner++)
            {
                D3 p = new D3((corner & 1) != 0 ? hi.X : lo.X, (corner & 2) != 0 ? hi.Y : lo.Y, (corner & 4) != 0 ? hi.Z : lo.Z);
                for (int i = instance.Levels.Length - 1; i >= 0; i--) p = instance.Levels[i].PointToParent(p);
                min = D3.Min(min, p);
                max = D3.Max(max, p);
            }
            instance.RootMin = min;
            instance.RootMax = max;
        }

        private static D3 ToD3(Color c) => new D3(c.r, c.g, c.b);

        private static Material MaterialOf(UnityEngine.Material source, OmniReferenceScene scene)
        {
            var material = new Material();
            if (source == null) return material;
            Color Linear(Color c) => scene.LinearColorSpace ? c.linear : c;
            string shader = source.shader != null ? source.shader.name : string.Empty;
            material.UseVertexColors = string.Equals(source.GetTag(VertexColorTag, false), "true", StringComparison.OrdinalIgnoreCase);
            material.Unlit = shader.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0;
            material.BakedDiffuseOnly = source.FindPass("BakedLit") >= 0;
            if (material.BakedDiffuseOnly)
                material.CastsShadow = source.FindPass("ShadowCaster") >= 0 && source.GetShaderPassEnabled("ShadowCaster");
            if (source.HasProperty("_OmniCoverageRTB") && source.HasProperty("_OmniCoverageLBF") &&
                source.GetTexture("_OmniCoverageRTB") is Texture2D rtb && source.GetTexture("_OmniCoverageLBF") is Texture2D lbf &&
                TextureOf(rtb) is { } positive && TextureOf(lbf) is { } negative)
            {
                material.SixWay = (positive, negative);
                material.Cull = 0;
                material.CastsShadow = false;
            }
            bool billboard = shader == "Universal Render Pipeline/Nature/SpeedTree7 Billboard" ||
                shader == "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Billboard";
            material.BlinnPhong = billboard || shader == "Universal Render Pipeline/Simple Lit" ||
                shader == "Universal Render Pipeline/Particles/Simple Lit" ||
                shader == "Omni/Radial/com.unity.render-pipelines.universal/Shaders/SimpleLit" ||
                shader == "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesSimpleLit";
            // URP Spatial Mapping Occlusion は深度だけを書き、両面で遮蔽します。
            material.DepthOnly = source.FindPass("Spatial Mapping Occlusion") >= 0;
            if (source.FindPass("Spatial Mapping Wireframe") >= 0 && source.HasProperty("_WireThickness"))
            {
                // Geometry を使う色パスだけを持ち、ShadowCaster は持ちません。
                material.WireDistanceScale = 800.0 - source.GetFloat("_WireThickness");
                material.CastsShadow = false;
            }
            if (source.HasProperty("_BaseColor"))
            {
                Color c = source.GetColor("_BaseColor");
                material.BaseColor = ToD3(Linear(c));
                material.Alpha = c.a;
            }
            else if (source.HasProperty("_Color"))
            {
                Color c = source.GetColor("_Color");
                material.BaseColor = ToD3(Linear(c));
                material.Alpha = c.a;
            }
            string map = source.HasProperty("_BaseMap") ? "_BaseMap" : source.HasProperty("_MainTex") ? "_MainTex" : null;
            if (map != null && source.GetTexture(map) is Texture2D texture)
            {
                material.BaseMap = TextureOf(texture);
                Vector2 scale = source.GetTextureScale(map), offset = source.GetTextureOffset(map);
                material.Tiling = new D3(scale.x, scale.y, 0);
                material.Offset = new D3(offset.x, offset.y, 0);
            }
            if (shader == "Omni Samples/OmniGraphPlanet" && source.HasProperty("_KeyLight"))
            {
                Vector4 key = source.GetVector("_KeyLight");
                D3 toLight = scene.m_RootToWorld.Conjugate.Rotate(new D3(key.x, key.y, key.z)).Normalized();
                material.MoonKeyLight = (toLight, key.w);
            }
            if (shader == "Omni Samples/OmniGraphNebula" && source.HasProperty("_Ring"))
            {
                Vector4 ring = source.GetVector("_Ring"), look = source.GetVector("_Look");
                Vector4 outer = source.GetVector("_Color0"), inner = source.GetVector("_Color1");
                material.Nebula = new OmniReferenceNebula
                {
                    OuterColor = new D3(outer.x, outer.y, outer.z),
                    InnerColor = new D3(inner.x, inner.y, inner.z),
                    Brightness = outer.w, Density = inner.w,
                    Radius = ring.x, Width = ring.y, Thickness = ring.z,
                    Knots = look.x, Seed = look.y, Steps = Math.Clamp((int)look.z, 8, 256),
                };
                scene.HasHdrReference = true;
            }
            if (shader == "Omni Samples/OmniGraphStar" && source.HasProperty("_Surface0"))
            {
                Vector4 color = source.GetVector("_Surface0"), surface = source.GetVector("_Surface1");
                Vector4 rotation = source.GetVector("_Surface2"), variation = source.GetVector("_Surface3");
                material.Star = new OmniReferenceStar
                {
                    BaseColor = new D3(color.x, color.y, color.z), Brightness = color.w,
                    Granules = surface.x, Contrast = surface.y, LimbCoefficient = surface.z, Activity = surface.w,
                    NetworkCells = rotation.x, Differential = rotation.z, RotationPeriod = rotation.w,
                    ColorVariation = variation.x, Seed = (int)variation.y,
                };
                scene.HasHdrReference = true;
            }
            if (shader == "Omni Samples/OmniGraphBlackHole" && source.HasProperty("_FixedTime") &&
                source.GetFloat("_FixedTime") >= 0)
            {
                Vector4 shape = source.GetVector("_Shape"), disk = source.GetVector("_Disk");
                Vector4 ring = source.GetVector("_Ring"), look = source.GetVector("_Look");
                double boundary = Math.Max(shape.x, 1);
                material.BlackHole = new OmniReferenceBlackHole
                {
                    Boundary = boundary, CoreRadius = ring.w > 0 ? ring.w : boundary,
                    InnerRadius = shape.y, OuterRadius = shape.z, PhotonRing = shape.w >= 0.5f,
                    Temperature = disk.x, Brightness = disk.y, Seed = disk.z,
                    InnerPeriod = Math.Max(disk.w, 0.1), Time = source.GetFloat("_FixedTime"),
                    RingRadius = ring.x, RingWidth = ring.y, RingTurbulence = ring.z,
                    StarBrightness = look.x, DiskGain = look.y, OpticalDepth = look.z, Steps = Math.Clamp((int)look.w, 16, 512),
                };
                scene.HasHdrReference = true;
            }
            if (source.HasProperty("_Smoothness")) material.Smoothness = LightingFloat("_Smoothness");
            if (source.HasProperty("_Metallic")) material.Metallic = LightingFloat("_Metallic");
            if (shader is "Universal Render Pipeline/Nature/SpeedTree7" or
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7")
            {
                // SpeedTree7 の色パスは SurfaceData に固定の粗さと非金属を渡します。
                material.Smoothness = 0;
                material.Metallic = 0;
            }
            if (material.BlinnPhong && (source.IsKeywordEnabled("_SPECULAR_COLOR") || source.IsKeywordEnabled("_SPECGLOSSMAP")))
            {
                Color specular = source.GetColor("_SpecColor");
                material.BlinnSpecular = ToD3(Linear(specular));
                material.Smoothness = specular.a;
                material.GlossFromBaseAlpha = source.IsKeywordEnabled("_GLOSSINESS_FROM_BASE_ALPHA");
                if (source.IsKeywordEnabled("_SPECGLOSSMAP") && source.GetTexture("_SpecGlossMap") is Texture2D specularMap)
                    material.BlinnSpecularMap = TextureOf(specularMap);
            }
            material.SkipEnvironmentReflection = source.IsKeywordEnabled("_ENVIRONMENTREFLECTIONS_OFF");
            if (material.DepthOnly) material.Cull = 0;
            else if (source.HasProperty("_Cull")) material.Cull = Mathf.RoundToInt(source.GetFloat("_Cull"));
            if (source.IsKeywordEnabled("_EMISSION") && source.HasProperty("_EmissionColor"))
            {
                int index = source.shader.FindPropertyIndex("_EmissionColor");
                Color emission = source.GetColor("_EmissionColor");
                // HDR/Gamma 指定の色は、線形プロジェクトでは Material に線形値が格納されます。
                ShaderPropertyFlags storedLinear = ShaderPropertyFlags.HDR | ShaderPropertyFlags.Gamma;
                bool convertedOnWrite = index >= 0 && (source.shader.GetPropertyFlags(index) & storedLinear) != 0;
                material.Emission = ToD3(convertedOnWrite ? emission : Linear(emission));
            }
            // SpeedTree7 Billboard はキーワードに関係なく常にアルファを判定します。
            if ((billboard || source.IsKeywordEnabled("_ALPHATEST_ON")) && source.HasProperty("_Cutoff"))
                material.AlphaCutoff = source.GetFloat("_Cutoff");
            if (source.IsKeywordEnabled("_NORMALMAP")) scene.Notes.Add("法線の Texture は見本で使わない: " + source.name);
            return material;

            float LightingFloat(string property)
            {
                float value = source.GetFloat(property);
                int index = source.shader != null ? source.shader.FindPropertyIndex(property) : -1;
                // Particles Lit の Metallic など、[Gamma] と宣言されたスカラーは GPU への転送時に線形化されます。
                return scene.LinearColorSpace && index >= 0 &&
                    (source.shader.GetPropertyFlags(index) & ShaderPropertyFlags.Gamma) != 0
                    ? Mathf.GammaToLinearSpace(value) : value;
            }
        }

        internal static TextureData TextureOf(Texture2D texture)
        {
            EntityId key = texture.GetEntityId();
            int version = (int)texture.updateCount;
            if (s_Textures.TryGetValue(key, out var cached) && cached.Version == version) return cached.Data;
            int w = texture.width, h = texture.height;
            RenderTexture target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            RenderTexture previous = RenderTexture.active;
            var read = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
            try
            {
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                read.Apply(false, false);
                Color[] pixels = read.GetPixels();
                var levels = new List<float[]>();
                var widths = new List<int>();
                var heights = new List<int>();
                var level0 = new float[w * h * 4];
                for (int i = 0; i < pixels.Length; i++)
                {
                    level0[i * 4] = pixels[i].r;
                    level0[i * 4 + 1] = pixels[i].g;
                    level0[i * 4 + 2] = pixels[i].b;
                    level0[i * 4 + 3] = pixels[i].a;
                }
                levels.Add(level0);
                widths.Add(w);
                heights.Add(h);
                int mips = texture.mipmapCount;
                while (levels.Count < mips && (widths[^1] > 1 || heights[^1] > 1))
                {
                    int pw = widths[^1], ph = heights[^1];
                    int nw = Math.Max(1, pw / 2), nh = Math.Max(1, ph / 2);
                    float[] prev = levels[^1];
                    var next = new float[nw * nh * 4];
                    for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int x0 = Math.Min(pw - 1, x * 2), x1 = Math.Min(pw - 1, x * 2 + 1), y0 = Math.Min(ph - 1, y * 2), y1 = Math.Min(ph - 1, y * 2 + 1);
                        next[(y * nw + x) * 4 + c] = 0.25f * (prev[(y0 * pw + x0) * 4 + c] + prev[(y0 * pw + x1) * 4 + c] +
                                                             prev[(y1 * pw + x0) * 4 + c] + prev[(y1 * pw + x1) * 4 + c]);
                    }
                    levels.Add(next);
                    widths.Add(nw);
                    heights.Add(nh);
                }
                var data = new TextureData
                {
                    Width = w,
                    Height = h,
                    AnisoLevel = texture.anisoLevel,
                    Bilinear = texture.filterMode != FilterMode.Point,
                    RepeatU = texture.wrapModeU == TextureWrapMode.Repeat,
                    RepeatV = texture.wrapModeV == TextureWrapMode.Repeat,
                    Levels = levels.ToArray(),
                    LevelWidth = widths.ToArray(),
                    LevelHeight = heights.ToArray(),
                };
                if (texture.filterMode == FilterMode.Point || texture.mipmapCount <= 1)
                {
                    // mip を使わない Texture は GPU でも 1 段だけ。
                    data.Levels = new[] { level0 };
                    data.LevelWidth = new[] { w };
                    data.LevelHeight = new[] { h };
                }
                s_Textures[key] = (version, data);
                return data;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(read);
            }
        }

        private static MeshData MeshOf(Mesh mesh)
        {
            EntityId key = mesh.GetEntityId();
            int version = mesh.vertexCount ^ (mesh.subMeshCount << 24) ^ (int)mesh.GetIndexCount(0);
            if (s_Meshes.TryGetValue(key, out var cached) && cached.Version == version) return cached.Data;
            Vector3[] vertices;
            try
            {
                vertices = mesh.vertices;
            }
            catch (Exception)
            {
                return null;
            }
            if (vertices == null || vertices.Length == 0) return null;
            Vector3[] normals = mesh.normals;
            Color[] colors = mesh.HasVertexAttribute(VertexAttribute.Color) ? mesh.colors : null;
            Vector2[] uvs = mesh.uv;
            Vector2[] lightmapUvs = mesh.uv2;
            var triangles = new List<int>();
            var submeshOf = new List<int>();
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] indices = mesh.GetTriangles(sub);
                triangles.AddRange(indices);
                for (int i = 0; i < indices.Length / 3; i++) submeshOf.Add(sub);
            }
            var data = new MeshData
            {
                Vertices = Array.ConvertAll(vertices, v => new D3(v.x, v.y, v.z)),
                Normals = normals != null && normals.Length == vertices.Length ? Array.ConvertAll(normals, n => new D3(n.x, n.y, n.z)) : null,
                VertexColors = colors != null && colors.Length == vertices.Length ? Array.ConvertAll(colors, ToD3) : null,
                U = uvs != null && uvs.Length == vertices.Length ? Array.ConvertAll(uvs, uv => (double)uv.x) : null,
                V = uvs != null && uvs.Length == vertices.Length ? Array.ConvertAll(uvs, uv => (double)uv.y) : null,
                LightmapU = lightmapUvs != null && lightmapUvs.Length == vertices.Length ? Array.ConvertAll(lightmapUvs, uv => (double)uv.x) : null,
                LightmapV = lightmapUvs != null && lightmapUvs.Length == vertices.Length ? Array.ConvertAll(lightmapUvs, uv => (double)uv.y) : null,
                Triangles = triangles.ToArray(),
                TriangleSubmesh = submeshOf.ToArray(),
            };
            BuildBvh(data);
            s_Meshes[key] = (version, data);
            return data;
        }

        /// <summary>Mesh の座標で BVH を作ります(葉は 4 つまでの三角形。子は NodeFirst と NodeFirst + 1)。</summary>
        public static void BuildBvh(MeshData data)
        {
            int count = data.Triangles.Length / 3;
            data.TriangleOrder = new int[count];
            var centers = new D3[count];
            var boxMin = new D3[count];
            var boxMax = new D3[count];
            for (int i = 0; i < count; i++)
            {
                data.TriangleOrder[i] = i;
                D3 a = data.Vertices[data.Triangles[i * 3]], b = data.Vertices[data.Triangles[i * 3 + 1]], c = data.Vertices[data.Triangles[i * 3 + 2]];
                boxMin[i] = D3.Min(a, D3.Min(b, c));
                boxMax[i] = D3.Max(a, D3.Max(b, c));
                centers[i] = (a + b + c) * (1.0 / 3.0);
            }
            var nodeMin = new List<D3>();
            var nodeMax = new List<D3>();
            var nodeFirst = new List<int>();
            var nodeCount = new List<int>();
            int Build(int start, int length)
            {
                int index = nodeMin.Count;
                D3 min = new D3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity), max = -min;
                for (int i = start; i < start + length; i++)
                {
                    min = D3.Min(min, boxMin[data.TriangleOrder[i]]);
                    max = D3.Max(max, boxMax[data.TriangleOrder[i]]);
                }
                if (length == 0) min = max = D3.Zero;
                nodeMin.Add(min);
                nodeMax.Add(max);
                nodeFirst.Add(start);
                nodeCount.Add(length);
                if (length <= 4) return index;
                D3 extent = max - min;
                int axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
                Array.Sort(data.TriangleOrder, start, length, Comparer<int>.Create((p, q) => centers[p][axis].CompareTo(centers[q][axis])));
                int half = length / 2;
                // 子の 2 つを続けて置く(NodeFirst = 左の子)。
                int left = nodeMin.Count;
                nodeMin.Add(default);
                nodeMax.Add(default);
                nodeFirst.Add(0);
                nodeCount.Add(0);
                nodeMin.Add(default);
                nodeMax.Add(default);
                nodeFirst.Add(0);
                nodeCount.Add(0);
                CopyInto(left, Build(start, half));
                CopyInto(left + 1, Build(start + half, length - half));
                nodeFirst[index] = left;
                nodeCount[index] = 0;
                return index;
            }
            void CopyInto(int slot, int from)
            {
                nodeMin[slot] = nodeMin[from];
                nodeMax[slot] = nodeMax[from];
                nodeFirst[slot] = nodeFirst[from];
                nodeCount[slot] = nodeCount[from];
            }
            Build(0, count);
            data.NodeMin = nodeMin.ToArray();
            data.NodeMax = nodeMax.ToArray();
            data.NodeFirst = nodeFirst.ToArray();
            data.NodeCount = nodeCount.ToArray();
        }
    }
}
