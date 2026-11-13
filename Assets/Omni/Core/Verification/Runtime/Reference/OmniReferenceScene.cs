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
            public double[] U, V;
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
            public D3 BaseColor = new D3(1, 1, 1), Emission = D3.Zero;
            public double Alpha = 1, Smoothness = 0.5, Metallic, AlphaCutoff = -1;
            public TextureData BaseMap;
            public D3 Tiling = new D3(1, 1, 0), Offset = D3.Zero;
            public bool Unlit;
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
            public bool CastShadows, Flipped;
            public int Layer;
        }

        public sealed class LightData
        {
            public LightKind Kind;
            public D3 Color, Position, Direction;
            public double Range = 10, CosOuter, CosInner;
            public bool Shadows;
            public int CullingMask = ~0;
        }

        public readonly CameraData Camera = new CameraData();
        public readonly List<Instance> Instances = new List<Instance>();
        public readonly List<LightData> Lights = new List<LightData>();
        public D3 Background;
        public bool LinearColorSpace = true, Shadows = true, EnvironmentReflections;
        /// <summary>写し取れなかった物の説明(画面と撮影の結果に出す)。</summary>
        public readonly List<string> Notes = new List<string>();

        private const int AmbientWidth = 64, AmbientHeight = 32;
        private D3[] m_Ambient = new D3[AmbientWidth * AmbientHeight];

        /// <summary>向き <paramref name="direction"/>(根の座標)の環境光の色。</summary>
        public D3 Ambient(D3 direction)
        {
            direction = Rotate(m_RootToWorld, direction).Normalized();
            double longitude = Math.Atan2(direction.Z, direction.X), latitude = Math.Asin(Math.Max(-1, Math.Min(1, direction.Y)));
            double fx = (longitude / (2 * Math.PI) + 0.5) * AmbientWidth - 0.5, fy = (latitude / Math.PI + 0.5) * AmbientHeight - 0.5;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            double ax = fx - x0, ay = fy - y0;
            D3 At(int x, int y) => m_Ambient[Math.Max(0, Math.Min(AmbientHeight - 1, y)) * AmbientWidth + ((x % AmbientWidth) + AmbientWidth) % AmbientWidth];
            return (At(x0, y0) * (1 - ax) + At(x0 + 1, y0) * ax) * (1 - ay) + (At(x0, y0 + 1) * (1 - ax) + At(x0 + 1, y0 + 1) * ax) * ay;
        }

        private DQuat m_RootToWorld = DQuat.Identity;
        private static D3 Rotate(DQuat q, D3 v) => q.Rotate(v);

        // ---- 写し取り(main thread) -------------------------------------------------------------------------

        private static readonly Dictionary<EntityId, (int Version, MeshData Data)> s_Meshes = new Dictionary<EntityId, (int, MeshData)>();
        private static readonly Dictionary<EntityId, (int Version, TextureData Data)> s_Textures = new Dictionary<EntityId, (int, TextureData)>();

        /// <summary>
        /// <paramref name="source"/> の Camera から見た、<paramref name="root"/> の下の物を写し取ります。
        /// 根は Camera の祖先でなければなりません(Camera の位置も根から測るため)。
        /// </summary>
        public static OmniReferenceScene Capture(UnityEngine.Camera source, Transform root, float aspect)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (root == null) throw new ArgumentNullException(nameof(root));
            var scene = new OmniReferenceScene();
            if (!TryLevels(source.transform, root, out DLevel[] cameraLevels))
                throw new InvalidOperationException("正解の見本の根が、Camera の祖先ではありません: " + root.name);
            D3 position = D3.Zero;
            DQuat rotation = DQuat.Identity;
            for (int i = cameraLevels.Length - 1; i >= 0; i--)
            {
                position = cameraLevels[i].PointToParent(position);
                rotation = cameraLevels[i].Rotation * rotation;
            }
            scene.Camera.Position = position;
            scene.Camera.Rotation = rotation.Normalized();
            scene.Camera.VerticalFovDegrees = source.fieldOfView;
            scene.Camera.Aspect = aspect;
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
            if (data != null && data.renderPostProcessing) scene.Notes.Add("後処理は見本で再現しない");
            if (RenderSettings.fog) scene.Notes.Add("霧は見本で再現しない");
            scene.EnvironmentReflections = RenderSettings.skybox != null || RenderSettings.defaultReflectionMode == DefaultReflectionMode.Custom;

            Quaternion rootRotation = root.rotation;
            scene.m_RootToWorld = new DQuat(rootRotation.x, rootRotation.y, rootRotation.z, rootRotation.w);
            SphericalHarmonicsL2 probe = RenderSettings.ambientProbe;
            var directions = new Vector3[AmbientWidth * AmbientHeight];
            for (int y = 0; y < AmbientHeight; y++)
            for (int x = 0; x < AmbientWidth; x++)
            {
                double longitude = ((x + 0.5) / AmbientWidth - 0.5) * 2 * Math.PI, latitude = ((y + 0.5) / AmbientHeight - 0.5) * Math.PI;
                directions[y * AmbientWidth + x] = new Vector3((float)(Math.Cos(latitude) * Math.Cos(longitude)), (float)Math.Sin(latitude),
                    (float)(Math.Cos(latitude) * Math.Sin(longitude)));
            }
            var colors = new Color[directions.Length];
            probe.Evaluate(directions, colors);
            for (int i = 0; i < colors.Length; i++) scene.m_Ambient[i] = ToD3(colors[i]);

            int mask = source.cullingMask;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!renderer.enabled || (mask & (1 << renderer.gameObject.layer)) == 0) continue;
                if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                if (!TryLevels(renderer.transform, root, out DLevel[] levels))
                {
                    scene.Notes.Add("位置を double で表せない物: " + renderer.name);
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
                    CastShadows = renderer.shadowCastingMode != ShadowCastingMode.Off,
                    Materials = Array.ConvertAll(renderer.sharedMaterials, m => MaterialOf(m, scene)),
                };
                double sign = 1;
                foreach (DLevel level in levels) sign *= Math.Sign(level.Scale.X) * Math.Sign(level.Scale.Y) * Math.Sign(level.Scale.Z);
                instance.Flipped = sign < 0;
                RootBounds(instance);
                scene.Instances.Add(instance);
            }
            foreach (SkinnedMeshRenderer skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                if (skinned.enabled) scene.Notes.Add("見本で描かない Skinned Mesh: " + skinned.name);

            foreach (Light light in Object.FindObjectsByType<Light>())
            {
                if (!light.enabled || light.gameObject.scene != root.gameObject.scene) continue;
                var data2 = new LightData { CullingMask = light.cullingMask, Shadows = light.shadows != LightShadows.None };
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
            material.Unlit = shader.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0;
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
            if (source.HasProperty("_Smoothness")) material.Smoothness = source.GetFloat("_Smoothness");
            if (source.HasProperty("_Metallic")) material.Metallic = source.GetFloat("_Metallic");
            if (source.HasProperty("_Cull")) material.Cull = Mathf.RoundToInt(source.GetFloat("_Cull"));
            if (source.IsKeywordEnabled("_EMISSION") && source.HasProperty("_EmissionColor"))
                material.Emission = ToD3(Linear(source.GetColor("_EmissionColor")));
            if (source.IsKeywordEnabled("_ALPHATEST_ON") && source.HasProperty("_Cutoff")) material.AlphaCutoff = source.GetFloat("_Cutoff");
            if (source.IsKeywordEnabled("_NORMALMAP")) scene.Notes.Add("法線の Texture は見本で使わない: " + source.name);
            return material;
        }

        private static TextureData TextureOf(Texture2D texture)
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
            Vector2[] uvs = mesh.uv;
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
                U = uvs != null && uvs.Length == vertices.Length ? Array.ConvertAll(uvs, uv => (double)uv.x) : null,
                V = uvs != null && uvs.Length == vertices.Length ? Array.ConvertAll(uvs, uv => (double)uv.y) : null,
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
