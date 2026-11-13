using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 新方式(面と視線の交点)の精度の限界を、破綻する大きさまで並べて見せる Scene(<see cref="ScenePath"/>)を作ります。
    /// 設計: Docs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md(段階 C)
    /// <para>
    /// 画面を左右に分け、同じ配置を別の枠(横に <see cref="D05.FrameSpacing"/> m 離す)に置いて同じ位置の Camera で映します。
    /// 左は面までの距離を「視点に最も近い頂点の Logical の相対位置」から測る(段階 B の前の製品。固定の検証用シェーダー
    /// Hidden/OmniVerification/FacePlaneNearestVertexLit)。右は今の製品(物体座標で測る)。D05 と同じく、原点から約 32 万 km の
    /// Logical の枠に置き、すべて Scene BRG で描きます。
    /// </para>
    /// <para>
    /// 段 1: 小さな Mesh(±0.5 の立方体)を Logical の倍率で伸ばした、軸に沿った柱(10⁶〜10²⁷ m)。
    /// 段 2: Mesh の座標そのものが原点から遠い柱(頂点を 10⁴〜10¹⁰ m ずらした Mesh を、同じだけ戻して置く)。Mesh の float の刻みが限界。
    /// 段 3: 段 1 の柱を 30° 傾けたもの。面の向きに長さ方向の成分が入る。
    /// どの柱も、目の高さの点を Logical の枠(位置は正確)として置き、柱はその子として長さの 4 分の 1 だけ下に置きます
    /// (double で中心を計算すると、長い柱では軸が数十億 m ずれるため)。
    /// </para>
    /// </summary>
    public static class FacePlanePrecisionLimitSceneBuilder
    {
        public const string ScenePathRelative = RenderingRegressionSceneBuilder.ScenesRelative + "/Depth/D06_FacePlanePrecisionLimit.unity";
        public static readonly string ScenePath = OmniProductPaths.Combine(ScenePathRelative);
        public static readonly string GeneratedFolder = RenderingRegressionSceneBuilder.Generated + "/D06";
        public const string RootName = "D06 Face Plane Precision Limit";
        public const string FrameName = "Far Frame";
        public const string CameraName = "D06 Camera";

        /// <summary>段 1・段 3 の柱の長さ(m)。Logical の上限(約 4×10²⁸ m)の手前まで。</summary>
        public static readonly double[] PillarLengths = { 1e6, 1e9, 1e12, 1e15, 1e18, 1e21, 1e24, 1e27 };

        /// <summary>段 2 の Mesh の頂点をずらす量(m)。</summary>
        public static readonly double[] MeshOffsets = { 1e4, 1e6, 1e8, 1e10 };

        /// <summary>段 2 の柱の長さ(m)。Mesh の中に直接持つ(倍率 1)。</summary>
        public const float OffsetPillarLength = 1000f;

        /// <summary>柱の太さ(m)。</summary>
        public const float PillarWidth = 0.8f;

        /// <summary>段ごとの奥行き(m)と、柱の横の間隔(m)。</summary>
        public const float AxisRowDepth = 12f, OffsetRowDepth = 20f, TiltedRowDepth = 30f;
        public const float AxisSpacing = 1.5f, OffsetSpacing = 3f;

        /// <summary>
        /// 段 3 の傾き(度。x 軸まわり、上が奥(+Z)へ倒れる)。横へ倒すと、とても長い柱が隣の枠(横に 100 万 km)の画面まで横切る。
        /// </summary>
        public const float TiltDegrees = 30f;

        /// <summary>比べる方式(左の画面から)。Shader が null なら製品の URP Lit。</summary>
        public static readonly (string Key, string Japanese, string English, string ShaderName, Color Pillar)[] Methods =
        {
            ("NearestVertex", "段階 B の前: 最も近い頂点から", "Before stage B: nearest vertex",
                "Hidden/OmniVerification/FacePlaneNearestVertexLit", new Color(0.62f, 0.35f, 0.95f, 1f)),
            ("ObjectSpace", "最新: 物体座標で測る", "Newest: object space", null, new Color(0.2f, 0.5f, 1f, 1f)),
        };

        private static readonly (string Japanese, string English)[] MethodNotes =
        {
            ("面までの距離 = 面の向き・視点に最も近い頂点の相対位置(m)。向きの誤差が頂点までの距離の分だけ広がる",
                "Distance = face normal dot the nearest vertex's relative position (m); the normal's error grows with the distance to the vertex"),
            ("面までの距離を Mesh の座標で測る(視点の物体座標を float 2 つで渡す)。誤差は Mesh のデータの刻みまで",
                "Distance measured in mesh coordinates (the eye's object coordinates as two floats); error down to the mesh data's step"),
        };

        /// <summary>
        /// 段ごとの見え方と理由([方式, 段])。2026-11-13 に Edit Mode で撮った結果(Logs/OmniFacePlanePrecisionLimit)。
        /// 「推測」と書いた理由は、まだ実験で確かめていない。
        /// </summary>
        private static readonly (string Japanese, string English)[,] RowNotes =
        {
            {
                ("段 1: 10⁶〜10¹⁸ m は正しい。10²¹ m は黒く崩れる(面の向きの float の誤差が、頂点までの約 2.5×10²⁰ m の分だけ広がる)。" +
                    "10²⁴ m は細い線、10²⁷ m は描かれない(左右とも。頂点の段階の限界と推測)",
                    "Row 1: 10^6-10^18 m correct. 10^21 m turns black (the normal's float error grows with the ~2.5x10^20 m to the vertex). " +
                    "10^24 m is a thin line and 10^27 m is not drawn (both sides; presumably the vertex stage's limit)"),
                ("段 2: 頂点を 10⁴・10⁶ m ずらした Mesh は正しい。10⁸・10¹⁰ m は描かれない(左右とも。float の刻みが 8 m・1 km で、太さ 0.8 m が潰れる)",
                    "Row 2: meshes shifted by 10^4 and 10^6 m are correct. 10^8 and 10^10 m are not drawn (both sides; the float step of 8 m and 1 km " +
                    "collapses the 0.8 m width)"),
                ("段 3: 10⁶・10⁹ m は離れていれば描かれる。10¹² m 以上は既定の視点でも描かれない(右の正解の見本には出る)。" +
                    "10⁹ m に 4 m まで近づくと画面を覆う(頂点の float の誤差で被覆がはみ出す)",
                    "Row 3: 10^6 and 10^9 m are drawn from a distance. 10^12 m and longer are not drawn even from the default view " +
                    "(they appear in the reference on the right). Within 4 m of 10^9 m the pillar covers the screen (vertex float error spreads the coverage)"),
            },
            {
                ("段 1: 10²¹ m まで正しい(物体座標なら、長さ方向の値が面までの距離に入らない)。10²⁴ m は細い線、10²⁷ m は描かれない(左右とも)",
                    "Row 1: correct up to 10^21 m (in object space the length does not enter the distance to the face). " +
                    "10^24 m is a thin line and 10^27 m is not drawn (both sides)"),
                ("段 2: 左と同じ。Mesh のデータの刻みが限界で、物体座標で測っても直らない",
                    "Row 2: same as left. The mesh data's step is the limit; measuring in object space does not help"),
                ("段 3: 視点の近くを通る長い三角形に、Geometry Shader で画面全体を覆う三角形を足し、外の画素を捨てるので、" +
                    "10¹² m 以上の傾けた柱も描かれる(見本との差: 既定の視点 17% → 6.3%、4 m 先の 10⁹ m 38% → 8.8%)。視点の近くは OmniNearPatch が CPU で作り直す。" +
                    "Geometry Shader の無い環境(WebGPU・Metal)では今の方式で、近くの長い物が欠ける",
                    "Row 3: a geometry shader adds a screen-covering triangle for long triangles passing near the viewpoint and discards " +
                    "pixels outside them, so tilted pillars of 10^12 m and longer are drawn (difference to the reference at the default view: " +
                    "17% to 6.3%; 10^9 m at 4 m: 38% to 8.8%). Near the viewpoint, OmniNearPatch rebuilds them on the CPU. Without geometry shaders (WebGPU, Metal) the previous method is used"),
            },
        };

        private const float NoteWidth = 400f;

        private const string Description =
            "新方式(面と視線の交点)の精度の限界を、破綻する大きさまで並べて比べます。左: 段階 B の前(面までの距離を視点に最も近い頂点から測る)。" +
            "中: 今の製品(最新。Mesh の座標で測る)。右: 正解の見本(CPU が double で描いた本物の見え方)。3 つの画面は同じ配置を同じ位置から映します。" +
            "柱の名前は画面の上端に出します(2 行目が段 1 の長さ、3 行目が段 2 のずらした量。段 3 は段 1 と同じ並び)。" +
            "手前の段 1: 小さな Mesh を Logical の倍率で伸ばした、まっすぐな柱(左から 1,000 km 〜 10²⁷ m)。" +
            "中の段 2: Mesh の座標そのものが原点から遠い柱(頂点を左から 10⁴・10⁶・10⁸・10¹⁰ m ずらした Mesh)。" +
            "奥の段 3: 段 1 と同じ長さの柱を 30° 傾けたもの。" +
            "正しい見え方は、柱が地面との交わりから上だけ見え、近づいても面が飛ばないことです。マウスと WASD で近づいて比べてください。";

        private const string DescriptionEnglish =
            "Shows the precision limit of the face-plane method with sizes up to where it breaks. Left: before stage B (distance from the nearest vertex). " +
            "Middle: the product (newest; distance in mesh coordinates). Right: the reference drawn on the CPU in double precision. All three show the same layout from the same pose. " +
            "Pillar names are at the top edge (second line: row-1 lengths; third line: row-2 shifts; row 3 has the same order as row 1). " +
            "Front row 1: straight pillars made by stretching a small mesh with the Logical scale (from left: 1,000 km to 10^27 m). " +
            "Middle row 2: pillars whose mesh coordinates are far from the mesh origin (vertices shifted by 10^4, 10^6, 10^8, 10^10 m). " +
            "Back row 3: the row-1 pillars tilted by 30 degrees. Correct: only the part above the ground is visible and faces do not jump " +
            "when you come close. Fly with the mouse and WASD to compare.";

        private const string RadialOffNote =
            "この Scene は原点から約 32 万 km にあります。標準描画では描かれません(安全域の外)。対数描画を ON に戻してください。";

        private const string RadialOffNoteEnglish =
            "This scene is about 320,000 km from the origin and is not drawn by standard rendering (outside the safe range). " +
            "Turn logarithmic rendering back on.";

#if OMNI_DEVELOPMENT
        private static void BuildMenu() => Debug.Log(Build());
#endif

        [OmniVerificationSceneAction(ScenePathRelative, "Scene を作り直す", Order = 10,
            Tooltip = "Scene を生成器で作り直して保存します(未保存の変更がある Scene が開いていると止まります)。")]
        private static string RebuildAction() => Build();

        /// <summary>Scene を作り直して保存します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Play Mode を終えてから作り直してください。");
            }
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
            {
                throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));
            }
            Shader[] shaders = Methods.Select(method => Shader.Find(method.ShaderName ?? "Universal Render Pipeline/Lit")).ToArray();
            for (int i = 0; i < Methods.Length; i++)
            {
                if (shaders[i] == null)
                {
                    throw new InvalidOperationException("Shader が見つかりません: " + (Methods[i].ShaderName ?? "Universal Render Pipeline/Lit"));
                }
            }

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            string previousGuid = AssetDatabase.AssetPathToGUID(ScenePath);
            try
            {
                D05.EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\', '/'));
                D05.EnsureFolder(GeneratedFolder);
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Populate(shaders);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                {
                    throw new IOException("Scene を保存できませんでした: " + ScenePath);
                }
                if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(ScenePath) != previousGuid)
                {
                    throw new IOException("作り直しで Scene の GUID が変わりました: " + ScenePath);
                }
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            return "Built face plane precision limit verification: " + ScenePath;
        }

        /// <summary>
        /// D06 を開き、2 台の Camera を Edit Mode で描いて Logs/OmniFacePlanePrecisionLimit/&lt;名前&gt;.png に保存します。
        /// 「名前|x|y|z|pitch|yaw」なら、2 台を枠の中の同じ位置・向きへ一時的に置いて撮ります。
        /// </summary>
        public static System.Collections.IEnumerator CaptureRoutine(string name, Action<string> done) =>
            D05.CaptureSplitRoutine(ScenePath, CameraName, Methods.Length + 1, Path.Combine("Logs", "OmniFacePlanePrecisionLimit"), name, done);

        private static void Populate(Shader[] shaders)
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.18f, 0.19f, 0.22f, 1f);

            Mesh strip = D05.SaveMesh(GeneratedFolder, "D06_StripUnit", D05.StripUnitMesh());
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Mesh[] offsetMeshes = MeshOffsets.Select(offset => D05.SaveMesh(GeneratedFolder,
                "D06_OffsetPillar_" + offset.ToString("0e0", CultureInfo.InvariantCulture), OffsetPillarMesh(offset))).ToArray();
            Texture2D checker = D05.SaveChecker();

            var root = new GameObject(RootName);
            root.AddComponent<LogicalTransform>();
            var labels = new List<OmniVerificationSceneControls.ColumnLabel>();
            int main = Methods.Length - 1;
            var cameras = new Camera[Methods.Length];
            var frames = new Transform[Methods.Length];

            var sun = new GameObject("Directional Light");
            sun.transform.SetParent(root.transform, false);
            sun.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;

            for (int column = 0; column < Methods.Length; column++)
            {
                (string key, string japanese, string english, _, Color color) = Methods[column];
                Material pillar = D05.SaveMaterial(GeneratedFolder, "D06_Pillar_" + key, shaders[column], color, null, Vector2.one);
                Material ground = D05.SaveMaterial(GeneratedFolder, "D06_Ground_" + key, shaders[column], Color.white, checker,
                    new Vector2(D05.GroundWidth, 1e5f));

                LogicalTransform frame = D05.CreateLogical(root.transform, FrameName + " " + key);
                double distance = double.Parse(D05.FarFrameDistance, CultureInfo.InvariantCulture) + (column - main) * D05.FrameSpacing;
                frame.LocalPosition = new L.Vector3(Scalar(distance), L.Scalar.Zero, L.Scalar.Zero);
                frame.SyncUnityTransform();

                Camera camera = D05.CreateCamera(frame.transform, column == main ? CameraName : CameraName + " " + key,
                    ColumnRect(column), column == main);
                cameras[column] = camera;
                frames[column] = frame.transform;

                // 地面: チェッカーの板(奥へ 100 km、格子は 1 m)。
                LogicalTransform groundObject = CreateMeshObject(frame.transform, "Ground " + key, strip, ground,
                    V(0, 0, 1e5 * 0.5 + 2), V(D05.GroundWidth / 1.2, 1e5, 1));
                if (!L.Quaternion.TryFromFloat4(Mathf.Sin(Mathf.PI / 4f), 0f, 0f, Mathf.Cos(Mathf.PI / 4f), out L.Quaternion flat))
                    throw new InvalidOperationException("地面の向きを Logical へ変換できませんでした。");
                groundObject.LocalRotation = flat;
                groundObject.SyncUnityTransform();

                var notes = new System.Text.StringBuilder(MethodNotes[column].Japanese);
                var notesEnglish = new System.Text.StringBuilder(MethodNotes[column].English);
                for (int row = 0; row < RowNotes.GetLength(1); row++)
                {
                    notes.Append('\n').Append(RowNotes[column, row].Japanese);
                    notesEnglish.Append('\n').Append(RowNotes[column, row].English);
                }
                labels.Add(new OmniVerificationSceneControls.ColumnLabel(japanese, english,
                    D05.CreateAnchor(frame.transform, "Method label " + key, new Vector3(0f, -6f, AxisRowDepth)),
                    notes.ToString(), notesEnglish.ToString()) { camera = camera, width = NoteWidth, placement = OmniVerificationSceneControls.PlacementColumnTop });

                // 段 1(軸に沿った柱)と段 3(傾けた柱)。
                for (int i = 0; i < PillarLengths.Length; i++)
                {
                    double length = PillarLengths[i];
                    double x = (i - (PillarLengths.Length - 1) * 0.5) * AxisSpacing;
                    string text = PowerText(length);
                    // 最新の列は製品と同じく、長い柱に OmniNearPatch(視点の近くを CPU で作り直す)を付ける。
                    bool nearPatch = key == "ObjectSpace";
                    CreatePillar(frame.transform, $"Pillar {text} {key}", cube, pillar, V(x, D05.EyeHeight, AxisRowDepth), 0f, length, nearPatch);
                    CreatePillar(frame.transform, $"Tilted Pillar {text} {key}", cube, pillar, V(x, D05.EyeHeight, TiltedRowDepth), TiltDegrees, length, nearPatch);
                    labels.Add(new OmniVerificationSceneControls.ColumnLabel(text + " m", text + " m",
                        D05.CreateAnchor(frame.transform, $"Pillar label {text} {key}", new Vector3((float)x, 0.3f, AxisRowDepth - 0.6f)))
                        { camera = camera, width = 90f, placement = OmniVerificationSceneControls.PlacementTopAtAnchor });
                    // 段 3(傾けた柱)は段 1 と同じ長さが同じ横の並びなので、名前は出さない(重なって読めず、絵を隠すため)。
                }

                // 段 2(Mesh の座標そのものが原点から遠い柱)。物体の位置を同じだけ戻して、柱が x に立つようにする。
                for (int j = 0; j < MeshOffsets.Length; j++)
                {
                    double offset = MeshOffsets[j];
                    double x = (j - (MeshOffsets.Length - 1) * 0.5) * OffsetSpacing;
                    string text = PowerText(offset);
                    LogicalTransform anchor = D05.CreateLogical(frame.transform, $"Offset Pillar {text} {key}");
                    anchor.LocalPosition = new L.Vector3(Add(x, -offset), Scalar(D05.EyeHeight), Scalar(OffsetRowDepth));
                    anchor.SyncUnityTransform();
                    anchor.gameObject.AddComponent<MeshFilter>().sharedMesh = offsetMeshes[j];
                    MeshRenderer renderer = anchor.gameObject.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = pillar;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    labels.Add(new OmniVerificationSceneControls.ColumnLabel("+" + text + " m", "+" + text + " m",
                        D05.CreateAnchor(frame.transform, $"Offset label {text} {key}", new Vector3((float)x, 0.3f, OffsetRowDepth - 0.6f)))
                        { camera = camera, width = 90f, placement = OmniVerificationSceneControls.PlacementTopAtAnchor + 1 });
                }
            }

            for (int column = 0; column < Methods.Length; column++)
            {
                if (column == main) continue;
                cameras[column].gameObject.AddComponent<OmniVerificationMirrorCamera>().Source = cameras[main];
            }

            // 一番右: 正解の見本(最新の列と同じ視点から CPU の double で描く)。
            OmniReferenceColumn.Add(cameras[main], frames[main], CameraName, ColumnRect(Methods.Length), labels, NoteWidth);
            OmniReferenceColumn.ExcludeReferenceLayerFromOtherCameras();

            OmniVerificationSceneControls controls = cameras[main].GetComponent<OmniVerificationSceneControls>();
            controls.ConfigureLabels(Description, DescriptionEnglish, labels.ToArray());
            controls.ConfigureRadialOffNote(RadialOffNote, RadialOffNoteEnglish);
            controls.ConfigureFacePlaneCapabilityNote(true);
        }

        /// <summary>左から <paramref name="column"/> 番目の画面(方式の列と、一番右の正解の見本)。</summary>
        private static Rect ColumnRect(int column) => new Rect(column / (float)(Methods.Length + 1), 0f, 1f / (Methods.Length + 1), 1f);

        /// <summary>
        /// 目の高さの点 <paramref name="eyePoint"/> を通る柱を置きます。点を Logical の枠(x 軸まわりに傾ける)として置き、
        /// 柱(±0.5 の立方体)はその子として、長さの 4 分の 1 だけ下に置きます(軸が正確にその点を通る)。
        /// </summary>
        private static void CreatePillar(Transform frame, string name, Mesh mesh, Material material, L.Vector3 eyePoint, float tilt, double length, bool nearPatch)
        {
            LogicalTransform pivot = D05.CreateLogical(frame, name + " Pivot");
            pivot.LocalPosition = eyePoint;
            Quaternion rotation = Quaternion.Euler(tilt, 0f, 0f);
            if (!L.Quaternion.TryFromFloat4(rotation.x, rotation.y, rotation.z, rotation.w, out L.Quaternion logicalRotation))
                throw new InvalidOperationException("柱の向きを Logical へ変換できませんでした: " + name);
            pivot.LocalRotation = logicalRotation;
            pivot.SyncUnityTransform();
            LogicalTransform pillar = CreateMeshObject(pivot.transform, name, mesh, material, V(0, -length * 0.25, 0), V(PillarWidth, length, PillarWidth));
            if (nearPatch && length > 1.0e5)
            {
                OmniNearPatch patch = pillar.gameObject.AddComponent<OmniNearPatch>();
                patch.Bake();
            }
        }

        private static LogicalTransform CreateMeshObject(Transform parent, string name, Mesh mesh, Material material, L.Vector3 position, L.Vector3 scale)
        {
            LogicalTransform logical = D05.CreateLogical(parent, name);
            logical.LocalPosition = position;
            logical.LocalScale = scale;
            logical.SyncUnityTransform();
            logical.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = logical.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return logical;
        }

        /// <summary>
        /// 頂点を x へ <paramref name="offset"/> m ずらした柱(太さ <see cref="PillarWidth"/>、長さ <see cref="OffsetPillarLength"/>、
        /// 目の高さが下端から 4 分の 3)。頂点は float なので、ずらす量が大きいほど側面の位置が丸まる(10⁸ m で 8 m 刻み)。
        /// </summary>
        private static Mesh OffsetPillarMesh(double offset)
        {
            float half = PillarWidth * 0.5f;
            float x0 = (float)(offset - half), x1 = (float)(offset + half);
            float y0 = -0.75f * OffsetPillarLength, y1 = 0.25f * OffsetPillarLength;
            var corners = new[]
            {
                new Vector3(x0, y0, -half), new Vector3(x1, y0, -half), new Vector3(x1, y1, -half), new Vector3(x0, y1, -half),
                new Vector3(x0, y0, half), new Vector3(x1, y0, half), new Vector3(x1, y1, half), new Vector3(x0, y1, half),
            };
            int[][] faces =
            {
                new[] { 0, 3, 2, 1 }, new[] { 5, 6, 7, 4 }, new[] { 4, 7, 3, 0 },
                new[] { 1, 2, 6, 5 }, new[] { 3, 7, 6, 2 }, new[] { 4, 0, 1, 5 },
            };
            Vector3[] normals = { Vector3.back, Vector3.forward, Vector3.left, Vector3.right, Vector3.up, Vector3.down };
            var vertices = new List<Vector3>();
            var faceNormals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            for (int f = 0; f < faces.Length; f++)
            {
                int start = vertices.Count;
                foreach (int corner in faces[f])
                {
                    vertices.Add(corners[corner]);
                    faceNormals.Add(normals[f]);
                }
                uvs.AddRange(new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right });
                triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }
            var mesh = new Mesh { name = "D06_OffsetPillar" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(faceNormals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static string PowerText(double value) => "10^" + Math.Round(Math.Log10(value)).ToString(CultureInfo.InvariantCulture);

        private static L.Scalar Scalar(double value) => D05.ParseScalar(value.ToString("R", CultureInfo.InvariantCulture));

        private static L.Vector3 V(double x, double y, double z) => new L.Vector3(Scalar(x), Scalar(y), Scalar(z));

        /// <summary>a + b を Logical で足します(10¹⁰ m と数 m を double で足すと桁が落ちるため)。</summary>
        private static L.Scalar Add(double a, double b)
        {
            if (!L.Scalar.TryAdd(Scalar(a), Scalar(b), out L.Scalar sum))
                throw new InvalidOperationException("Logical の値を足せませんでした。");
            return sum;
        }
    }
}
