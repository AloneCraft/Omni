using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni
{
    /// <summary>
    /// <see cref="OmniNearPatch"/> の物について、描く Camera ごとに視点の近くの長い三角形を切り出し、
    /// 視点を原点にした小さな Mesh(Patch)を作って描きます。RadialGlobalRenderSystem が Camera ごとの準備(culling の前)で呼びます。
    /// 設計: DevelopmentDocs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md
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
            public readonly List<Material> Materials = new();
            public bool SlotsBound;
        }

        private static readonly List<OmniNearPatch> s_Patches = new();
        private static readonly Dictionary<OmniNearPatch, Patch> s_Objects = new();
        private static readonly List<Renderer> s_Renderers = new();
        private static readonly HashSet<Renderer> s_PatchRenderers = new();
        private static readonly List<Material> s_SourceSlots = new();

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

        private static Shader PatchShader(Material source)
        {
            if (source == null || source.shader == null) return null;
            string name = source.shader.name;
            if (name.StartsWith("Omni/Radial/", StringComparison.Ordinal)) return source.shader;
            if (!s_RadialShaderNames.TryGetValue(name, out string radialName)) return null;
            return Shader.Find(radialName);
        }

        // 各スロットの複製だけを所有する。Shader・材質値・影の設定は描画前の元 Renderer が正本。
        private static void SyncSurface(Patch patch, MeshRenderer source)
        {
            if (patch.Owner.scene != source.gameObject.scene)
                SceneManager.MoveGameObjectToScene(patch.Owner, source.gameObject.scene);
            source.GetSharedMaterials(s_SourceSlots);
            List<Material> slots = patch.Materials;
            bool rebind = !patch.SlotsBound || slots.Count != s_SourceSlots.Count;
            bool compatibilityChanged = false;
            for (int i = slots.Count - 1; i >= s_SourceSlots.Count; i--)
            {
                if (slots[i] != null) DestroyObject(slots[i]);
                slots.RemoveAt(i);
            }
            for (int i = 0; i < s_SourceSlots.Count; i++)
            {
                if (i == slots.Count) slots.Add(null);
                Material current = s_SourceSlots[i];
                Material owned = slots[i];
                Shader shader = PatchShader(current);
                if (shader == null)
                {
                    if (owned == null) continue;
                    slots[i] = null;
                    DestroyObject(owned);
                    rebind = true;
                    continue;
                }
                if (owned == null)
                {
                    slots[i] = owned = new Material(shader)
                    {
                        name = current.name + " (Omni Near Patch)",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    rebind = true;
                }
                else if (owned.shader != shader)
                {
                    owned.shader = shader;
                    compatibilityChanged = true;
                }
                int previousQueue = owned.renderQueue;
                owned.CopyPropertiesFromMaterial(current);
                compatibilityChanged |= previousQueue != owned.renderQueue;
            }
            if (rebind)
            {
                patch.Renderer.SetSharedMaterials(slots);
                patch.SlotsBound = true;
            }
            if (rebind || compatibilityChanged)
                RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(patch.Renderer);
            patch.Renderer.shadowCastingMode = source.shadowCastingMode;
            patch.Renderer.receiveShadows = source.receiveShadows;
            patch.Owner.layer = source.gameObject.layer;
            s_SourceSlots.Clear();
        }

        internal static bool IsPatchRenderer(Renderer renderer) => renderer != null && s_PatchRenderers.Contains(renderer);

        /// <summary>Patch の Renderer から、元の物(<see cref="OmniNearPatch"/> の付いた物)を返します。</summary>
        internal static bool TryGetOwner(Renderer renderer, out GameObject owner)
        {
            owner = null;
            if (renderer == null || !s_PatchRenderers.Contains(renderer)) return false;
            foreach (KeyValuePair<OmniNearPatch, Patch> pair in s_Objects)
            {
                if (pair.Value.Renderer != renderer || pair.Key == null) continue;
                owner = pair.Key.gameObject;
                return true;
            }
            return false;
        }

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

        private static bool s_MissingReported;
        private static float s_NextMissingCheck;
        // 調べている途中の一覧と、そこまでの結果。物が多いシーンで1フレームに集中しないよう、描画のたびに少しずつ進めます。
        private static MeshFilter[] s_MissingScan;
        private static int s_MissingScanNext;
        private static int s_MissingCount;
        private static MeshFilter s_MissingFirst;
        private static readonly List<string> s_MissingNames = new();

        /// <summary>
        /// Editor と開発用ビルドで、長い三角形を持つのに <see cref="OmniNearPatch"/> の無い物(実行時に大きくした物など)を探し、
        /// 見つけた物をまとめた警告を、起動してから 1 回だけ出します(同じ名前の物が何千個もあるデモで、物ごとに出して Console を埋めないため)。
        /// 一度出したら探すのをやめます(以降に増えた物は警告しません)。
        /// 全部を一度に調べると 10 万個で約 0.4 秒止まるので、1 回の呼び出しは約 0.5 ms で切り上げ、一巡したら 2 秒空けます。
        /// </summary>
        private static void WarnMissing()
        {
            if (s_MissingReported || (!Debug.isDebugBuild && !Application.isEditor)) return;
            const int ListedNames = 5;
            if (s_MissingScan == null)
            {
                if (Time.realtimeSinceStartup < s_NextMissingCheck) return;
                s_MissingScan = UnityEngine.Object.FindObjectsByType<MeshFilter>();
                s_MissingScanNext = 0;
                s_MissingCount = 0;
                s_MissingFirst = null;
                s_MissingNames.Clear();
            }
            long deadline = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 2000;
            while (s_MissingScanNext < s_MissingScan.Length)
            {
                MeshFilter filter = s_MissingScan[s_MissingScanNext++];
                if (filter != null && filter.GetComponent<OmniNearPatch>() == null &&
                    filter.GetComponentInParent<Omni.Logical.Transform>() != null && NeedsPatch(filter))
                {
                    s_MissingCount++;
                    s_MissingFirst ??= filter;
                    if (s_MissingNames.Count < ListedNames && !s_MissingNames.Contains(filter.name)) s_MissingNames.Add(filter.name);
                }
                if ((s_MissingScanNext & 15) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline) return;
            }
            s_MissingScan = null;
            s_NextMissingCheck = Time.realtimeSinceStartup + 2f;
            MeshFilter first = s_MissingFirst;
            s_MissingFirst = null;
            if (s_MissingCount == 0) return;
            s_MissingReported = true;
            Debug.LogWarning(Omni.Localization.OmniL10n.Tr(
                "{0} objects have triangles longer than 100 km but no OmniNearPatch, so near the camera they can be partly missing (e.g. {1}). " +
                "Add the OmniNearPatch component (or tick \"Near cut-out of long triangles\" in its Logical Transform). This is reported once.",
                s_MissingCount, string.Join(", ", s_MissingNames)), first);
        }

        /// <summary>この Camera の視点で、すべての <see cref="OmniNearPatch"/> の Patch を作り直します。</summary>
        internal static void Prepare(Camera camera)
        {
            WarnMissing();
            if (camera == null || s_Patches.Count == 0) return;
            // Game の Camera は Logical の姿勢、Scene View は描く時と同じ Logical の視点を使う。
            // 視点を求められない Camera(選択用の描画・見本の列など)では、前の Camera で作った Patch をそのまま残す。
            // Patch は面そのものの正しい形なので、別の視点で作った物でも正しく重なる。以前はここで全部隠していたため、
            // Scene View の選択(別の Camera で描く)で Patch が候補から外れ、カメラの近くの長い物を選べなかった(D07 で実入力で確認)。
            bool hasEye = RadialGlobalRenderSystem.TryResolveNearPatchEye(camera, out Omni.Logical.Position3 eye);
            for (int i = 0; i < s_Patches.Count; i++)
            {
                OmniNearPatch patch = s_Patches[i];
                if (patch == null || !patch.isActiveAndEnabled) continue;
                // 元の Renderer を無効にした物は、切り出した部分も描かない(元を隠したのに Patch だけが残らない)。
                // 視点を求められない Camera でも隠す。
                MeshRenderer source = patch.GetComponent<MeshRenderer>();
                if (source == null || !source.enabled)
                {
                    if (s_Objects.TryGetValue(patch, out Patch hidden) && hidden.Renderer != null) hidden.Renderer.enabled = false;
                    continue;
                }
                if (!hasEye)
                {
                    if (s_Objects.TryGetValue(patch, out Patch visible)) SyncSurface(visible, source);
                    continue;
                }
                Patch made = Ensure(patch);
                SyncSurface(made, source);
                bool any = TryBuild(patch, eye, made);
                made.Renderer.enabled = any;
            }
        }

        internal static void ReleaseAll()
        {
            foreach (Patch made in s_Objects.Values) Destroy(made);
            s_Objects.Clear();
        }

        private static Patch Ensure(OmniNearPatch patch)
        {
            if (s_Objects.TryGetValue(patch, out Patch made) && made.Owner != null)
                return made;
            var owner = new GameObject("Omni Near Patch: " + patch.name)
            {
                hideFlags = HideFlags.HideAndDontSave,
                layer = patch.gameObject.layer,
            };
            // 比較カメラは元オブジェクトの所属シーンで描画範囲を絞る。
            if (owner.scene != patch.gameObject.scene)
                SceneManager.MoveGameObjectToScene(owner, patch.gameObject.scene);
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
            // Scene BRG は形の変わらない物を前提にするので、毎回作り直す Patch は通常の描画で描く
            // (RadialSceneBatchRendererExclusion.IsExcluded が IsPatchRenderer を見る)。
            s_Objects[patch] = made;
            s_PatchRenderers.Add(made.Renderer);
            return made;
        }

        private static void Destroy(Patch made)
        {
            if (made == null) return;
            if (made.Renderer != null) s_PatchRenderers.Remove(made.Renderer);
            if (made.Mesh != null) DestroyObject(made.Mesh);
            if (made.Owner != null) DestroyObject(made.Owner);
            foreach (Material material in made.Materials)
                if (material != null) DestroyObject(material);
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
                !Omni.Rendering.Radial.FacePlaneEyeObject.TryEncodeDouble(pose.Basis, objectMinusEye, out double[] eyeHigh, out double[] eyeLow))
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
                EyeObject = eyeHigh,
                EyeObjectLow = eyeLow,
                Reach = patch.Reach,
                LongEdge = patch.LongEdge,
            };
            int submeshCount = Mathf.Max(1, made.Materials.Count);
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
    /// 長い三角形を、視点を中心とした箱(一辺 2 × Reach)で切り出します(Unity に依らない計算。試験から呼ぶ)。
    /// 出力の頂点は「視点からの世界の相対位置」。法線は基底の逆転置、接線は基底で写す。
    /// <para>
    /// 位置は「Mesh の座標 − 視点の物体座標」(R)で持ち、R と世界の相対位置 X = 基底 × R、箱との交点の比を double 2 つ
    /// (double-double、約 106 ビット)で計算します。double 1 つでは、長さ L の物で交点が長さの方向へ L × 2⁻⁵² ずれ、
    /// 10¹⁸ m を超えると箱(既定 100 km)の外へ出ました。基底は double の値をそのまま「模型の形」として使います
    /// (視点の近くでは基底の丸め × R が小さいので、正しい形との差は小さい)。
    /// </para>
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
            /// <summary>視点の物体座標(Mesh の座標)の上位。Logical から求める(<c>FacePlaneEyeObject.TryEncodeDouble</c>)。</summary>
            public double[] EyeObject;
            /// <summary>視点の物体座標の下位(無ければ 0)。</summary>
            public double[] EyeObjectLow;
            public double Reach;
            public double LongEdge;
        }

        /// <summary>double-double(Hi + Lo)。</summary>
        internal readonly struct DD
        {
            public readonly double Hi, Lo;
            public DD(double hi, double lo = 0.0) { Hi = hi; Lo = lo; }
            public double Value => Hi + Lo;

            private static DD TwoSum(double a, double b)
            {
                double s = a + b;
                double v = s - a;
                return new DD(s, (a - (s - v)) + (b - v));
            }

            private static DD QuickTwoSum(double a, double b)
            {
                double s = a + b;
                return new DD(s, b - (s - a));
            }

            public static DD operator +(DD a, DD b)
            {
                DD s = TwoSum(a.Hi, b.Hi);
                return QuickTwoSum(s.Hi, s.Lo + a.Lo + b.Lo);
            }

            public static DD operator -(DD a) => new DD(-a.Hi, -a.Lo);
            public static DD operator -(DD a, DD b) => a + (-b);

            /// <summary>a × b の丸めの誤差(Dekker の分割。FMA の無い環境でも正確)。</summary>
            private static double ProductError(double a, double b, double p)
            {
                const double split = 134217729.0; // 2^27 + 1
                double ta = split * a, ah = ta - (ta - a), al = a - ah;
                double tb = split * b, bh = tb - (tb - b), bl = b - bh;
                return ((ah * bh - p) + ah * bl + al * bh) + al * bl;
            }

            public static DD operator *(DD a, double b)
            {
                double p = a.Hi * b;
                double e = ProductError(a.Hi, b, p);
                return QuickTwoSum(p, e + a.Lo * b);
            }

            public static DD operator *(DD a, DD b)
            {
                double p = a.Hi * b.Hi;
                double e = ProductError(a.Hi, b.Hi, p);
                return QuickTwoSum(p, e + a.Hi * b.Lo + a.Lo * b.Hi);
            }

            public static DD operator /(DD a, DD b)
            {
                double q1 = a.Hi / b.Hi;
                DD r = a - b * q1;
                double q2 = r.Hi / b.Hi;
                return QuickTwoSum(q1, q2);
            }
        }

        private struct V
        {
            public DD Rx, Ry, Rz;      // Mesh の座標 − 視点の物体座標
            public DD X, Y, Z;         // 視点からの世界の相対位置(= 基底 × R)
            public double B0, B1, B2;  // 元の三角形の重心座標
        }

        private static double[] s_Basis;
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
            if (!(Math.Abs(det) > 0.0) || double.IsNaN(det) || double.IsInfinity(det)) return false;
            // 法線用の逆転置(余因子 / det。向きだけ使うので det の符号だけ効く)。
            double[] cof =
            {
                b[4] * b[8] - b[5] * b[7], b[5] * b[6] - b[3] * b[8], b[3] * b[7] - b[4] * b[6],
                b[2] * b[7] - b[1] * b[8], b[0] * b[8] - b[2] * b[6], b[1] * b[6] - b[0] * b[7],
                b[1] * b[5] - b[2] * b[4], b[2] * b[3] - b[0] * b[5], b[0] * b[4] - b[1] * b[3],
            };
            bool mirrored = det < 0.0;
            bool hasNormals = input.Normals != null && input.Normals.Length == input.Positions.Length;
            bool hasTangents = input.Tangents != null && input.Tangents.Length == input.Positions.Length;
            bool hasUvs = input.Uvs != null && input.Uvs.Length == input.Positions.Length;
            double reach = input.Reach, longEdge2 = input.LongEdge * input.LongEdge;
            var e = new DD[3];
            for (int k = 0; k < 3; k++)
                e[k] = new DD(input.EyeObject[k]) + new DD(input.EyeObjectLow != null ? input.EyeObjectLow[k] : 0.0);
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
                // 面が箱に届かないものを先に落とす(面までの距離が箱の対角の半分より遠い)。距離は物体座標で求める:
                // 物体座標の面の向き n、世界の法線 = 余因子 × n / det なので、距離 = |n · R_a| × |det| / |余因子 × n|。
                // 世界の座標(とても大きい)と法線の丸めの積で求めると、10¹⁸ m の物で距離が数十 m ずれ、届く面まで落とした。
                double ux = (c1.Rx - a.Rx).Value, uy = (c1.Ry - a.Ry).Value, uz = (c1.Rz - a.Rz).Value;
                double vx = (c2.Rx - a.Rx).Value, vy = (c2.Ry - a.Ry).Value, vz = (c2.Rz - a.Rz).Value;
                double ox = uy * vz - uz * vy, oy = uz * vx - ux * vz, oz = ux * vy - uy * vx;
                double nx = cof[0] * ox + cof[1] * oy + cof[2] * oz;
                double ny = cof[3] * ox + cof[4] * oy + cof[5] * oz;
                double nz = cof[6] * ox + cof[7] * oy + cof[8] * oz;
                double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (!(nl > 0.0) || double.IsInfinity(nl)) continue;
                double planeDistance = Math.Abs((a.Rx * ox + a.Ry * oy + a.Rz * oz).Value) * Math.Abs(det) / nl;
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
                    positions.Add(new Vector3((float)v.X.Value, (float)v.Y.Value, (float)v.Z.Value));
                    if (hasNormals)
                    {
                        Vector3 n = Lerp(input.Normals[i0], input.Normals[i1], input.Normals[i2], v);
                        double wx = cof[0] * n.x + cof[1] * n.y + cof[2] * n.z;
                        double wy = cof[3] * n.x + cof[4] * n.y + cof[5] * n.z;
                        double wz = cof[6] * n.x + cof[7] * n.y + cof[8] * n.z;
                        if (mirrored) { wx = -wx; wy = -wy; wz = -wz; }
                        double l = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                        normals.Add(l > 0 && !double.IsInfinity(l) ? new Vector3((float)(wx / l), (float)(wy / l), (float)(wz / l)) : Vector3.up);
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
                        tangents.Add(l > 0 && !double.IsInfinity(l) ? new Vector4((float)(wx / l), (float)(wy / l), (float)(wz / l), w) : new Vector4(1, 0, 0, w));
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

        private static V Make(double[] b, DD[] e, Vector3 p, double b0, double b1, double b2) =>
            WithWorld(b, new V
            {
                Rx = new DD(p.x) - e[0], Ry = new DD(p.y) - e[1], Rz = new DD(p.z) - e[2],
                B0 = b0, B1 = b1, B2 = b2,
            });

        private static V WithWorld(double[] b, V v)
        {
            v.X = v.Rx * b[0] + v.Ry * b[1] + v.Rz * b[2];
            v.Y = v.Rx * b[3] + v.Ry * b[4] + v.Rz * b[5];
            v.Z = v.Rx * b[6] + v.Ry * b[7] + v.Rz * b[8];
            return v;
        }

        private static double Dist2(in V a, in V c)
        {
            double dx = (a.X - c.X).Value, dy = (a.Y - c.Y).Value, dz = (a.Z - c.Z).Value;
            return dx * dx + dy * dy + dz * dz;
        }

        private static Vector3 Lerp(Vector3 a, Vector3 b, Vector3 c, in V v) =>
            a * (float)v.B0 + b * (float)v.B1 + c * (float)v.B2;

        private static DD Coordinate(in V v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        /// <summary>sign × 座標 ≤ reach の側を残す(Sutherland–Hodgman)。</summary>
        private static void ClipPlane(int axis, double sign, double reach)
        {
            s_Next.Clear();
            int n = s_Poly.Count;
            var limit = new DD(reach);
            for (int i = 0; i < n; i++)
            {
                V cur = s_Poly[i], nxt = s_Poly[(i + 1) % n];
                DD dc = limit - Coordinate(cur, axis) * sign;
                DD dn = limit - Coordinate(nxt, axis) * sign;
                bool inC = dc.Value >= 0.0, inN = dn.Value >= 0.0;
                if (inC) s_Next.Add(cur);
                if (inC != inN)
                {
                    DD s = dc / (dc - dn);
                    double sd = s.Value;
                    s_Next.Add(WithWorld(s_Basis, new V
                    {
                        Rx = cur.Rx + (nxt.Rx - cur.Rx) * s,
                        Ry = cur.Ry + (nxt.Ry - cur.Ry) * s,
                        Rz = cur.Rz + (nxt.Rz - cur.Rz) * s,
                        B0 = cur.B0 + (nxt.B0 - cur.B0) * sd,
                        B1 = cur.B1 + (nxt.B1 - cur.B1) * sd,
                        B2 = cur.B2 + (nxt.B2 - cur.B2) * sd,
                    }));
                }
            }
            s_Poly.Clear();
            s_Poly.AddRange(s_Next);
        }
    }
}
