using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni
{
    /// <summary>
    /// <see cref="OmniNearPatch"/> の物について、描く Camera ごとに視点の近くの長い三角形を切り出し、
    /// 視点を原点にした小さな Mesh(Patch)を作って描きます。RadialGlobalRenderSystem が Camera ごとの準備(culling の前)で呼びます。
    /// 設計: Docs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md
    /// </summary>
    internal static class OmniNearPatchSystem
    {
        private sealed class Patch
        {
            public GameObject Owner;
            public Omni.Logical.Transform Logical;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public Mesh Mesh;
        }

        private static readonly List<OmniNearPatch> s_Patches = new();
        private static readonly Dictionary<OmniNearPatch, Patch> s_Objects = new();
        private static readonly List<Renderer> s_Renderers = new();
        private static readonly HashSet<Renderer> s_PatchRenderers = new();
        private static readonly Dictionary<Material, Material> s_PatchMaterials = new();

        /// <summary>
        /// URP のシェーダーから、変換済みの対数描画用のシェーダー(Omni/Radial/...)への対応。Patch は Scene BRG に載せず通常の描画で
        /// 描くので、BRG 専用の写し(Omni/Generated/BRG)ではなく、この変換済みのシェーダーを使う(プロパティは同じ元から作られている)。
        /// </summary>
        private static readonly Dictionary<string, string> s_RadialShaderNames = new()
        {
            { "Universal Render Pipeline/Lit", "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit" },
            { "Universal Render Pipeline/Simple Lit", "Omni/Radial/com.unity.render-pipelines.universal/Shaders/SimpleLit" },
            { "Universal Render Pipeline/Unlit", "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit" },
            { "Universal Render Pipeline/Baked Lit", "Omni/Radial/com.unity.render-pipelines.universal/Shaders/BakedLit" },
            { "Universal Render Pipeline/Complex Lit", "Omni/Radial/com.unity.render-pipelines.universal/Shaders/ComplexLit" },
        };

        /// <summary>Patch で使う材質(変換済みのシェーダーへ差し替えた写し)。作れない材質は null。</summary>
        private static Material PatchMaterial(Material source)
        {
            if (source == null || source.shader == null) return null;
            if (source.shader.name.StartsWith("Omni/Radial/", StringComparison.Ordinal)) return source;
            if (s_PatchMaterials.TryGetValue(source, out Material made) && made != null) return made;
            if (!s_RadialShaderNames.TryGetValue(source.shader.name, out string radialName)) return null;
            Shader radial = Shader.Find(radialName);
            if (radial == null) return null;
            made = new Material(source) { name = source.name + " (Omni Near Patch)", hideFlags = HideFlags.HideAndDontSave, shader = radial };
            s_PatchMaterials[source] = made;
            return made;
        }

        private static Material[] PatchMaterials(Material[] sources)
        {
            var result = new Material[sources.Length];
            for (int i = 0; i < sources.Length; i++) result[i] = PatchMaterial(sources[i]);
            return result;
        }

        internal static bool IsPatchRenderer(Renderer renderer) => renderer != null && s_PatchRenderers.Contains(renderer);

        // 作業用(切り出し)。
        private static readonly List<Vector3> s_OutPositions = new();
        private static readonly List<Vector3> s_OutNormals = new();
        private static readonly List<Vector4> s_OutTangents = new();
        private static readonly List<Vector2> s_OutUvs = new();
        private static readonly List<List<int>> s_OutIndices = new();

        internal static int Count => s_Patches.Count;

        internal static void Register(OmniNearPatch patch)
        {
            if (patch == null || s_Patches.Contains(patch)) return;
            s_Patches.Add(patch);
            RadialGlobalRenderSystem.MarkDirty();
        }

        internal static void Unregister(OmniNearPatch patch)
        {
            if (patch == null) return;
            s_Patches.Remove(patch);
            if (s_Objects.TryGetValue(patch, out Patch made))
            {
                s_Objects.Remove(patch);
                Destroy(made);
            }
            RadialGlobalRenderSystem.MarkDirty();
        }

        /// <summary>Omni が描く対象を集める時に足す、Patch の Renderer(隠れた物は FindObjectsByType で集まらないため)。</summary>
        internal static IReadOnlyList<Renderer> Renderers
        {
            get
            {
                s_Renderers.Clear();
                foreach (Patch made in s_Objects.Values)
                    if (made.Renderer != null) s_Renderers.Add(made.Renderer);
                return s_Renderers;
            }
        }

        /// <summary>
        /// この物が、世界の辺が <paramref name="longEdge"/> を超える三角形を持ちうるか(<see cref="OmniNearPatch"/> が要るか)。
        /// Mesh の境界の大きさ × 基底の列の長さで見る(Mesh の頂点は読まない)。Logical の姿勢を持たない物は false。
        /// </summary>
        internal static bool NeedsPatch(MeshFilter filter, double longEdge = 1.0e5)
        {
            if (filter == null || filter.sharedMesh == null || filter.GetComponent<MeshRenderer>() == null) return false;
            if (!Omni.Logical.RenderPose.TryResolve(filter.transform, out Omni.Logical.RenderPose pose) || !pose.PrecisionGuaranteed)
                return false;
            Omni.Logical.Matrix3x3 m = pose.Basis;
            Vector3 size = filter.sharedMesh.bounds.size;
            double Column(in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, in Omni.Logical.Scalar c)
            {
                if (!a.TryToDouble(out double x) || !b.TryToDouble(out double y) || !c.TryToDouble(out double z)) return double.PositiveInfinity;
                return Math.Sqrt(x * x + y * y + z * z);
            }
            double longest = Math.Max(Column(m.M00, m.M10, m.M20) * size.x,
                Math.Max(Column(m.M01, m.M11, m.M21) * size.y, Column(m.M02, m.M12, m.M22) * size.z));
            return longest > longEdge;
        }

        private static readonly HashSet<ulong> s_Warned = new();
        private static float s_NextMissingCheck;

        /// <summary>
        /// Editor と開発用ビルドで、長い三角形を持つのに <see cref="OmniNearPatch"/> の無い物(実行時に大きくした物など)を探し、
        /// 1 つにつき 1 回だけ警告します。重いので 2 秒に 1 回。
        /// </summary>
        private static void WarnMissing()
        {
            if (!Debug.isDebugBuild && !Application.isEditor) return;
            float now = Time.realtimeSinceStartup;
            if (now < s_NextMissingCheck) return;
            s_NextMissingCheck = now + 2f;
            foreach (MeshFilter filter in UnityEngine.Object.FindObjectsByType<MeshFilter>())
            {
                if (filter == null || filter.GetComponent<OmniNearPatch>() != null || filter.GetComponentInParent<Omni.Logical.Transform>() == null) continue;
                if (!NeedsPatch(filter) || !s_Warned.Add(EntityId.ToULong(filter.GetEntityId()))) continue;
                Debug.LogWarning(Omni.Localization.OmniL10n.Tr(
                    "{0} has triangles longer than 100 km but no OmniNearPatch, so near the camera they can be partly missing. " +
                    "Add the OmniNearPatch component (or tick \"Rebuild long triangles near the camera\" in its Logical Transform).",
                    filter.name), filter);
            }
        }

        /// <summary>この Camera の視点で、すべての <see cref="OmniNearPatch"/> の Patch を作り直します。</summary>
        internal static void Prepare(Camera camera)
        {
            WarnMissing();
            if (camera == null || s_Patches.Count == 0) return;
            if (!Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose eyePose) ||
                !eyePose.PrecisionGuaranteed || !eyePose.TryGetPosition(out Omni.Logical.Position3 eye))
            {
                HideAll();
                return;
            }
            for (int i = 0; i < s_Patches.Count; i++)
            {
                OmniNearPatch patch = s_Patches[i];
                if (patch == null || !patch.isActiveAndEnabled) continue;
                Patch made = Ensure(patch);
                if (made == null) continue;
                bool any = TryBuild(patch, eye, made);
                made.Renderer.enabled = any;
            }
        }

        private static void HideAll()
        {
            foreach (Patch made in s_Objects.Values)
                if (made.Renderer != null) made.Renderer.enabled = false;
        }

        internal static void ReleaseAll()
        {
            foreach (Patch made in s_Objects.Values) Destroy(made);
            s_Objects.Clear();
            foreach (Material material in s_PatchMaterials.Values) if (material != null) DestroyObject(material);
            s_PatchMaterials.Clear();
        }

        private static Patch Ensure(OmniNearPatch patch)
        {
            MeshRenderer source = patch.GetComponent<MeshRenderer>();
            if (source == null) return null;
            if (s_Objects.TryGetValue(patch, out Patch made) && made.Owner != null)
            {
                if (made.Renderer.sharedMaterials.Length != source.sharedMaterials.Length ||
                    !ReferenceEquals(made.Renderer.sharedMaterial, PatchMaterial(source.sharedMaterial)))
                    made.Renderer.sharedMaterials = PatchMaterials(source.sharedMaterials);
                made.Owner.layer = patch.gameObject.layer;
                return made;
            }
            var owner = new GameObject("Omni Near Patch: " + patch.name)
            {
                hideFlags = HideFlags.HideAndDontSave,
                layer = patch.gameObject.layer,
            };
            made = new Patch
            {
                Owner = owner,
                Logical = owner.AddComponent<Omni.Logical.Transform>(),
                Filter = owner.AddComponent<MeshFilter>(),
                Renderer = owner.AddComponent<MeshRenderer>(),
                Mesh = new Mesh { name = "Omni Near Patch", hideFlags = HideFlags.HideAndDontSave },
            };
            made.Mesh.MarkDynamic();
            made.Filter.sharedMesh = made.Mesh;
            made.Renderer.sharedMaterials = PatchMaterials(source.sharedMaterials);
            made.Renderer.shadowCastingMode = source.shadowCastingMode;
            made.Renderer.receiveShadows = source.receiveShadows;
            // Scene BRG は形の変わらない物を前提にするので、毎回作り直す Patch は通常の描画で描く
            // (RadialSceneBatchRendererExclusion.IsExcluded が IsPatchRenderer を見る)。
            s_Objects[patch] = made;
            s_PatchRenderers.Add(made.Renderer);
            RadialGlobalRenderSystem.MarkDirty();
            return made;
        }

        private static void Destroy(Patch made)
        {
            if (made == null) return;
            if (made.Renderer != null) s_PatchRenderers.Remove(made.Renderer);
            if (made.Mesh != null) DestroyObject(made.Mesh);
            if (made.Owner != null) DestroyObject(made.Owner);
        }

        private static void DestroyObject(UnityEngine.Object value)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }

        /// <summary>
        /// 視点 <paramref name="eye"/> の近くの部分を切り出して <paramref name="made"/> の Mesh に詰めます。
        /// 切り出す部分が無ければ false。
        /// </summary>
        private static bool TryBuild(OmniNearPatch patch, in Omni.Logical.Position3 eye, Patch made)
        {
            if (!Omni.Logical.RenderPose.TryResolve(patch.transform, out Omni.Logical.RenderPose pose) ||
                !pose.TryGetRelative(eye, out Omni.Logical.Vector3 objectMinusEye) ||
                !TryToDouble(pose.Basis, out double[] basis) ||
                !Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(pose.Basis, objectMinusEye, out Vector4 eyeHigh, out Vector4 eyeLow))
                return false;

            var input = new NearPatchClipper.Input
            {
                Positions = patch.Positions,
                Normals = patch.Normals,
                Tangents = patch.Tangents,
                Uvs = patch.Uvs,
                Triangles = patch.Triangles,
                TriangleSubmesh = patch.TriangleSubmesh,
                Basis = basis,
                EyeObject = new[] { (double)eyeHigh.x + eyeLow.x, (double)eyeHigh.y + eyeLow.y, (double)eyeHigh.z + eyeLow.z },
                Reach = patch.Reach,
                LongEdge = patch.LongEdge,
            };
            MeshRenderer source = patch.GetComponent<MeshRenderer>();
            int submeshCount = source != null ? Mathf.Max(1, source.sharedMaterials.Length) : 1;
            if (!NearPatchClipper.Clip(input, submeshCount, s_OutPositions, s_OutNormals, s_OutTangents, s_OutUvs, s_OutIndices))
                return false;

            Mesh mesh = made.Mesh;
            mesh.Clear();
            mesh.SetVertices(s_OutPositions);
            if (s_OutNormals.Count == s_OutPositions.Count) mesh.SetNormals(s_OutNormals);
            if (s_OutTangents.Count == s_OutPositions.Count) mesh.SetTangents(s_OutTangents);
            if (s_OutUvs.Count == s_OutPositions.Count) mesh.SetUVs(0, s_OutUvs);
            mesh.subMeshCount = submeshCount;
            for (int s = 0; s < submeshCount; s++) mesh.SetTriangles(s_OutIndices[s], s, false);
            mesh.RecalculateBounds();

            // Patch の原点は視点(Logical の世界の位置)。向き・倍率は単位。
            made.Logical.LocalPosition = eye.Value;
            made.Logical.LocalRotation = Omni.Logical.Quaternion.Identity;
            made.Logical.LocalScale = Omni.Logical.Vector3.One;
            made.Logical.SyncUnityTransform();
            return true;
        }

        private static bool TryToDouble(in Omni.Logical.Matrix3x3 m, out double[] basis)
        {
            basis = new double[9];
            return m.M00.TryToDouble(out basis[0]) & m.M01.TryToDouble(out basis[1]) & m.M02.TryToDouble(out basis[2]) &
                   m.M10.TryToDouble(out basis[3]) & m.M11.TryToDouble(out basis[4]) & m.M12.TryToDouble(out basis[5]) &
                   m.M20.TryToDouble(out basis[6]) & m.M21.TryToDouble(out basis[7]) & m.M22.TryToDouble(out basis[8]);
        }
    }

    /// <summary>
    /// 長い三角形を、視点を中心とした箱(一辺 2 × Reach)で double のまま切り出します(Unity に依らない計算。試験から呼ぶ)。
    /// 出力の頂点は「視点からの世界の相対位置」。法線は基底の逆転置、接線は基底で写す。
    /// </summary>
    internal static class NearPatchClipper
    {
        internal struct Input
        {
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] Uvs;
            public int[] Triangles;
            public int[] TriangleSubmesh;
            /// <summary>行優先の基底(物体座標 → 世界)。</summary>
            public double[] Basis;
            /// <summary>視点の物体座標(Mesh の座標)。Logical から高い精度で求めた値(<c>FacePlaneEyeObject</c>)。</summary>
            public double[] EyeObject;
            public double Reach;
            public double LongEdge;
        }

        /// <summary>
        /// 頂点。位置は「Mesh の座標 − 視点の物体座標」で持つ(とても長い物でも、丸めは長さの方向にだけ入り、面の上を滑るだけ)。
        /// 世界の相対位置(箱で切る値)は、基底を掛けて求める。
        /// </summary>
        private struct V
        {
            public double Rx, Ry, Rz;  // Mesh の座標 − 視点の物体座標
            public double X, Y, Z;     // 視点からの世界の相対位置(= 基底 × R)
            public double B0, B1, B2;  // 元の三角形の重心座標
        }

        private static double[] s_Basis;

        /// <summary>double の相対の丸め(2⁻⁵²)。</summary>
        internal const double MaxDoubleRounding = 2.220446049250313e-16;

        internal static double MaxColumnLength(double[] b)
        {
            double c0 = b[0] * b[0] + b[3] * b[3] + b[6] * b[6];
            double c1 = b[1] * b[1] + b[4] * b[4] + b[7] * b[7];
            double c2 = b[2] * b[2] + b[5] * b[5] + b[8] * b[8];
            return Math.Sqrt(Math.Max(c0, Math.Max(c1, c2)));
        }

        private static readonly List<V> s_Poly = new();
        private static readonly List<V> s_Next = new();

        internal static bool Clip(in Input input, int submeshCount, List<Vector3> positions, List<Vector3> normals,
            List<Vector4> tangents, List<Vector2> uvs, List<List<int>> indices)
        {
            positions.Clear(); normals.Clear(); tangents.Clear(); uvs.Clear();
            while (indices.Count < submeshCount) indices.Add(new List<int>());
            for (int s = 0; s < indices.Count; s++) indices[s].Clear();
            double[] b = input.Basis;
            double det = b[0] * (b[4] * b[8] - b[5] * b[7]) - b[1] * (b[3] * b[8] - b[5] * b[6]) + b[2] * (b[3] * b[7] - b[4] * b[6]);
            if (!(Math.Abs(det) > 0.0) || double.IsNaN(det)) return false;
            // 法線用の逆転置(余因子 / det。向きだけ使うので det の符号だけ効く)。
            double[] cof =
            {
                b[4] * b[8] - b[5] * b[7], b[5] * b[6] - b[3] * b[8], b[3] * b[7] - b[4] * b[6],
                b[2] * b[7] - b[1] * b[8], b[0] * b[8] - b[2] * b[6], b[1] * b[6] - b[0] * b[7],
                b[1] * b[5] - b[2] * b[4], b[2] * b[3] - b[0] * b[5], b[0] * b[4] - b[1] * b[3],
            };
            bool mirrored = det < 0.0;
            // double の丸め(列の長さ × 2⁻⁵²)が 1 m を超える物(長さ約 4.5×10¹⁵ m 超)は、切り出すと長さの方向へ大きくずれるので作らない
            // (その長さは Geometry Shader の覆いで描く。Logical の精度で切る形は未実装)。
            if (MaxColumnLength(b) * MaxDoubleRounding > 1.0) return false;
            bool hasNormals = input.Normals != null && input.Normals.Length == input.Positions.Length;
            bool hasTangents = input.Tangents != null && input.Tangents.Length == input.Positions.Length;
            bool hasUvs = input.Uvs != null && input.Uvs.Length == input.Positions.Length;
            double reach = input.Reach, longEdge2 = input.LongEdge * input.LongEdge;
            double[] e = input.EyeObject;
            s_Basis = b;
            int[] tri = input.Triangles;
            for (int t = 0; t + 2 < tri.Length; t += 3)
            {
                int i0 = tri[t], i1 = tri[t + 1], i2 = tri[t + 2];
                V a = Make(b, e, input.Positions[i0], 1, 0, 0);
                V c1 = Make(b, e, input.Positions[i1], 0, 1, 0);
                V c2 = Make(b, e, input.Positions[i2], 0, 0, 1);
                // 長い三角形だけ(短い三角形は元の描画で正しい)。
                if (Dist2(a, c1) <= longEdge2 && Dist2(c1, c2) <= longEdge2 && Dist2(c2, a) <= longEdge2) continue;
                // 面が箱に届かないものを先に落とす(面までの距離が箱の対角の半分より遠い)。
                double nx = (c1.Y - a.Y) * (c2.Z - a.Z) - (c1.Z - a.Z) * (c2.Y - a.Y);
                double ny = (c1.Z - a.Z) * (c2.X - a.X) - (c1.X - a.X) * (c2.Z - a.Z);
                double nz = (c1.X - a.X) * (c2.Y - a.Y) - (c1.Y - a.Y) * (c2.X - a.X);
                double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (!(nl > 0.0)) continue;
                double planeDistance = Math.Abs(nx * a.X + ny * a.Y + nz * a.Z) / nl;
                if (planeDistance > reach * 1.7320508075688772) continue;

                s_Poly.Clear();
                s_Poly.Add(a); s_Poly.Add(c1); s_Poly.Add(c2);
                for (int axis = 0; axis < 3 && s_Poly.Count >= 3; axis++)
                {
                    ClipPlane(axis, +1.0, reach);
                    if (s_Poly.Count >= 3) ClipPlane(axis, -1.0, reach);
                }
                if (s_Poly.Count < 3) continue;

                int submesh = input.TriangleSubmesh != null && t / 3 < input.TriangleSubmesh.Length ? input.TriangleSubmesh[t / 3] : 0;
                if (submesh < 0 || submesh >= submeshCount) submesh = 0;
                int baseIndex = positions.Count;
                foreach (V v in s_Poly)
                {
                    positions.Add(new Vector3((float)v.X, (float)v.Y, (float)v.Z));
                    if (hasNormals)
                    {
                        Vector3 n = Lerp(input.Normals[i0], input.Normals[i1], input.Normals[i2], v);
                        double wx = cof[0] * n.x + cof[1] * n.y + cof[2] * n.z;
                        double wy = cof[3] * n.x + cof[4] * n.y + cof[5] * n.z;
                        double wz = cof[6] * n.x + cof[7] * n.y + cof[8] * n.z;
                        if (mirrored) { wx = -wx; wy = -wy; wz = -wz; }
                        double l = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                        normals.Add(l > 0 ? new Vector3((float)(wx / l), (float)(wy / l), (float)(wz / l)) : Vector3.up);
                    }
                    if (hasTangents)
                    {
                        Vector4 t4 = input.Tangents[i0] * (float)v.B0 + input.Tangents[i1] * (float)v.B1 + input.Tangents[i2] * (float)v.B2;
                        double wx = b[0] * t4.x + b[1] * t4.y + b[2] * t4.z;
                        double wy = b[3] * t4.x + b[4] * t4.y + b[5] * t4.z;
                        double wz = b[6] * t4.x + b[7] * t4.y + b[8] * t4.z;
                        double l = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                        float w = input.Tangents[i0].w < 0f ? -1f : 1f;
                        if (mirrored) w = -w;
                        tangents.Add(l > 0 ? new Vector4((float)(wx / l), (float)(wy / l), (float)(wz / l), w) : new Vector4(1, 0, 0, w));
                    }
                    if (hasUvs)
                    {
                        uvs.Add(input.Uvs[i0] * (float)v.B0 + input.Uvs[i1] * (float)v.B1 + input.Uvs[i2] * (float)v.B2);
                    }
                }
                // 扇で三角形へ。鏡写しの基底では、表の向き(巻き)を世界で保つため逆にする。
                List<int> list = indices[submesh];
                for (int k = 1; k + 1 < s_Poly.Count; k++)
                {
                    list.Add(baseIndex);
                    if (mirrored) { list.Add(baseIndex + k + 1); list.Add(baseIndex + k); }
                    else { list.Add(baseIndex + k); list.Add(baseIndex + k + 1); }
                }
            }
            return positions.Count > 0;
        }

        private static V Make(double[] b, double[] e, Vector3 p, double b0, double b1, double b2) =>
            WithWorld(b, new V { Rx = p.x - e[0], Ry = p.y - e[1], Rz = p.z - e[2], B0 = b0, B1 = b1, B2 = b2 });

        private static V WithWorld(double[] b, V v)
        {
            v.X = b[0] * v.Rx + b[1] * v.Ry + b[2] * v.Rz;
            v.Y = b[3] * v.Rx + b[4] * v.Ry + b[5] * v.Rz;
            v.Z = b[6] * v.Rx + b[7] * v.Ry + b[8] * v.Rz;
            return v;
        }

        private static double Dist2(in V a, in V c)
        {
            double dx = a.X - c.X, dy = a.Y - c.Y, dz = a.Z - c.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        private static Vector3 Lerp(Vector3 a, Vector3 b, Vector3 c, in V v) =>
            a * (float)v.B0 + b * (float)v.B1 + c * (float)v.B2;

        private static double Coordinate(in V v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        /// <summary>sign × 座標 ≤ reach の側を残す(Sutherland–Hodgman)。</summary>
        private static void ClipPlane(int axis, double sign, double reach)
        {
            s_Next.Clear();
            int n = s_Poly.Count;
            for (int i = 0; i < n; i++)
            {
                V cur = s_Poly[i], nxt = s_Poly[(i + 1) % n];
                double dc = reach - sign * Coordinate(cur, axis);
                double dn = reach - sign * Coordinate(nxt, axis);
                bool inC = dc >= 0.0, inN = dn >= 0.0;
                if (inC) s_Next.Add(cur);
                if (inC != inN)
                {
                    double s = dc / (dc - dn);
                    s_Next.Add(WithWorld(s_Basis, new V
                    {
                        Rx = cur.Rx + (nxt.Rx - cur.Rx) * s,
                        Ry = cur.Ry + (nxt.Ry - cur.Ry) * s,
                        Rz = cur.Rz + (nxt.Rz - cur.Rz) * s,
                        B0 = cur.B0 + (nxt.B0 - cur.B0) * s,
                        B1 = cur.B1 + (nxt.B1 - cur.B1) * s,
                        B2 = cur.B2 + (nxt.B2 - cur.B2) * s,
                    }));
                }
            }
            s_Poly.Clear();
            s_Poly.AddRange(s_Next);
        }
    }
}
