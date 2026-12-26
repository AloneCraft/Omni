using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 長い三角形の奥行きを、対数の描画の奥行きの作り方の歴史(奥行き線形補間・奥行き対数補間・交点方式)で並べて比べる Scene(<see cref="ScenePath"/>)を作ります。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-1500-radial-face-plane-depth.md
    /// <para>
    /// 崩れは Scene BRG(まとめ描き)の経路で、原点から遠い Logical の位置にある物体で起きる(EarthToMoon の 250〜257 秒、ケーブル)。
    /// そこで、原点から <see cref="FarFrameDistance"/> m の Logical の枠の中にカメラと見本を置き、すべて Scene BRG で描きます。
    /// </para>
    /// <para>
    /// 画面を横に 3 つに分け、方式ごとに同じ配置の見本を別の枠(横に <see cref="FrameSpacing"/> m 離す)に置いて、
    /// 同じ位置・向きの Camera で映します。主 Camera(中央)を動かすと、ほかの 2 台(<see cref="OmniVerificationMirrorCamera"/>)も同じに動きます。
    /// </para>
    /// <para>
    /// 列は左から <see cref="Methods"/> の順。奥行き線形補間と奥行き対数補間の 2 つは、変換器を通さない固定の検証用シェーダー
    /// (Assets/Developer/Verification/Core/Shaders/DepthHistoryBrg、Tools/Make-DepthHistoryVerificationShaders.py)で、不具合が出るまま残します。
    /// 右の列は製品の URP Lit の材質(Radial 版と BRG 版が自動で作られ、DX12 では交点方式の SubShader で描かれる)。
    /// </para>
    /// </summary>
    public static class LongTriangleDepthVerificationSceneBuilder
    {
        public const string ScenePathRelative = DepthVerificationSceneBuilder.SceneFolderRelative + "/D05_LongTriangleBrg.unity";
        public static readonly string ScenePath = OmniVerificationPaths.Combine(ScenePathRelative);
        public static readonly string GeneratedFolder = RenderingRegressionSceneBuilder.Generated + "/D05";
        public const string RootName = "D05 Long Triangle Depth";
        public const string FrameName = "Far Frame";
        public const string CameraName = "D05 Camera";

        /// <summary>枠の原点からの距離(m、+X)。EarthToMoon の月側の駅と同じ桁(約 32 万 km)で、Unity の座標(float)では精度が足りない。</summary>
        public const string FarFrameDistance = "3.2e8";

        /// <summary>カメラの目の高さ(m)。</summary>
        public const float EyeHeight = 1.7f;

        /// <summary>帯の長さ(m)。1 km から 100 万 km。</summary>
        public static readonly double[] StripLengths = { 1e3, 1e5, 1e7, 1e9 };

        /// <summary>方式ごとの枠の横の間隔(m)。地面(奥へ 100 km)より十分広く、隣の枠の見本が画面に入らない。</summary>
        public const double FrameSpacing = 1e6;

        /// <summary>地面の幅(m)。</summary>
        public const float GroundWidth = 12f;

        /// <summary>柱を並べる奥行き(m)と、横位置(m)。左右対称に、左から短い順。</summary>
        public const float PillarDepth = 16f;
        public static readonly float[] PillarOffsets = { -3f, -1f, 1f, 3f };

        /// <summary>柱の太さ(m)。</summary>
        public const float PillarWidth = 1f;

        /// <summary>柱の中心からカメラの高さまでの距離(柱の長さに対する割合)。</summary>
        public const double StripCameraOffset = 0.25;

        /// <summary>比べる奥行きの作り方(左の画面から)。Shader が null なら製品の URP Lit。柱の色で方式を見分ける。</summary>
        public static readonly (string Key, string Japanese, string English, string ShaderName, Color Pillar)[] Methods =
        {
            ("Raster", "奥行き線形補間: ラスタの Z", "Linear depth interpolation: raster Z", "Hidden/OmniVerification/DepthHistoryRasterLit",
                new Color(1f, 0.5f, 0.12f, 1f)),
            ("Interpolated", "奥行き対数補間: 補間した位置", "Logarithmic depth interpolation: interpolated position",
                "Hidden/OmniVerification/DepthHistoryInterpolatedLit", new Color(0.25f, 0.8f, 0.3f, 1f)),
            ("Product", "交点方式: 面と視線の交点", "Face plane: face plane and view ray", null, new Color(0.2f, 0.5f, 1f, 1f)),
        };

        /// <summary>方式の見出しの下に出す短い説明(<see cref="Methods"/> の順)。</summary>
        private static readonly (string Japanese, string English)[] MethodNotes =
        {
            ("頂点だけを対数で縮め、三角形の中の奥行きは直線でつなぐ(SV_Depth なし)",
                "Only vertices are warped; depth inside a triangle is a straight line (no SV_Depth)"),
            ("位置を補間し、画素で縮め直して SV_Depth に書く(段階 2 の前の製品)",
                "Interpolated position warped again per pixel into SV_Depth (product before stage 2)"),
            ("3 頂点の面と画素の視線の交点から奥行きを作る(補間しない)",
                "Depth from the face plane of 3 vertices and the pixel's view ray (no interpolation)"),
        };

        /// <summary>
        /// 柱ごとの見え方と理由([方式, 柱])。カメラは柱から 16 m、目の高さは柱の下端から 4 分の 3。
        /// 奥行き線形補間の数値は写像の式(写像後の距離 = log2(1 + 距離))で計算した値。奥行き対数補間の誤差は float の補間の目安(長さの約 1000 万分の 1)。
        /// </summary>
        private static readonly (string Japanese, string English)[,] PillarNotes =
        {
            {
                ("崩れ。地面を突き抜ける。縮めた両端は奥行き 0.2〜0.5 m で、間を直線でつなぐと地面(16 m)より手前になる",
                    "Broken: below the ground. Warped ends are 0.2-0.5 m deep; the straight line between is nearer than the ground (16 m)"),
                ("表示されない。両端が遠く、縮めると奥行き 1 cm 未満で手前の面(Game の Camera は 3 cm)より手前になり、柱ごと切られる" +
                    "(Scene ビューの手前の面は 1 cm なので、見える柱の本数が変わる)",
                    "Not drawn: warped ends are under 1 cm deep, nearer than the near plane (3 cm for the Game camera), so the pillar is clipped " +
                    "(the Scene view's near plane is 1 cm, so a different number of pillars shows there)"),
                ("表示されない。同じ理由(縮めた両端が手前の面より手前)",
                    "Not drawn: same reason (warped ends nearer than the near plane)"),
                ("表示されない。同じ理由(縮めた両端が手前の面より手前)",
                    "Not drawn: same reason (warped ends nearer than the near plane)"),
            },
            {
                ("正しい。補間の誤差 約 0.06 mm は柱までの 16 m より小さい",
                    "Correct: interpolation error about 0.06 mm, below the 16 m to the pillar"),
                ("正しい。補間の誤差 約 6 mm", "Correct: interpolation error about 6 mm"),
                ("正しい。補間の誤差 約 0.6 m(見る角度によっては崩れる)",
                    "Correct: interpolation error about 0.6 m (can break at other angles)"),
                ("崩れ。補間の誤差 約 60 m が柱までの 16 m を超え、地面を突き抜ける",
                    "Broken: interpolation error about 60 m exceeds the 16 m to the pillar; it shows below the ground"),
            },
            {
                ("正しい", "Correct"),
                ("正しい", "Correct"),
                ("正しい(Scene BRG では面までの距離を Mesh の座標で測る。限界は D06)",
                    "Correct (Scene BRG measures the distance to the face in mesh coordinates; limits in D06)"),
                ("正しい(同上)", "Correct (same)"),
            },
        };

        /// <summary>方式ごとの説明の塊(見出しの下)の最大の幅(1280x720 基準)。画面の 4 分の 1(320)に収める(方式 3 列と正解の見本)。</summary>
        private const float NoteWidth = 300f;

        private const string RadialOffNote =
            "この Scene は原点から約 32 万 km にあります。Omni は、原点から 1 万 m(安全域)を超えた物を標準描画では描かず、" +
            "対数描画だけで描きます(float の座標では 32 m 刻みになり、正しく描けないため)。柱も地面も表示されないのは、この決まりのとおりです。" +
            "対数描画を ON に戻してください。";

        private const string RadialOffNoteEnglish =
            "This scene is about 320,000 km from the origin. Omni does not draw objects beyond 10,000 m from the origin (the safe range) " +
            "with standard rendering; only logarithmic rendering draws them (float coordinates there step by 32 m). " +
            "That is why neither the pillars nor the ground appear. Turn logarithmic rendering back on.";

        private const string Description =
            "対数の描画で、長い三角形の奥行きをどう作るかの歴史を、画面を 3 つに分けて左から順に並べて比べます。3 つの画面は同じ配置を同じ位置から映し、柱の色だけで方式を見分けます。すべて Scene BRG で、" +
            "原点から約 32 万 km の Logical の位置に置いています(EarthToMoon のケーブルの崩れと同じ条件)。" +
            "左: 奥行き線形補間。頂点を写像した後の Z をラスタが補間したまま使う(SV_Depth を書かない)。三角形の中は写像した曲がり方に乗らないので、前後が崩れる。" +
            "中: 奥行き対数補間。頂点の位置を補間して画素で写像し直し、SV_Depth に書く。とても長い三角形では補間の桁が足りず崩れる。" +
            "右: 交点方式(製品)。3 頂点から面を作り、画素の視線との交点から奥行き・照明の位置・模様を作る(DX12。ほかの環境では奥行き対数補間)。" +
            "チェッカーの地面に、長さの違う四角い柱(左から 1 km・100 km・1 万 km・100 万 km)が地面を貫いて立っています。" +
            "正しい見え方は、柱が地面との交わりから上だけ見え、手前の柱が奥の柱を隠すことです。柱が地面や手前の物の上に描かれたら崩れです。" +
            "奥には丸い形(球・円柱)、地面の上には点光源があり、模様と照明も比べられます。";

        private const string DescriptionEnglish =
            "Compares, from left to right in three split views, the history of how logarithmic rendering makes the depth of long triangles. " +
            "The three views show the same layout from the same pose; only the pillar color tells the method. All are drawn by " +
            "Scene BRG at a Logical position about 320,000 km from the origin (the same condition as the EarthToMoon cable). " +
            "Left: linear depth interpolation, the raster Z interpolated from the warped vertices (no SV_Depth); the inside of a triangle does not follow " +
            "the warp, so the order breaks. Center: logarithmic depth interpolation, the vertex position is interpolated and warped again per pixel into " +
            "SV_Depth; very long triangles break because the interpolation runs out of precision. Right: face plane method (the product), which builds the " +
            "face plane from the three vertices and takes depth, lighting position and pattern from its intersection with the pixel's view " +
            "ray (DX12; other platforms use logarithmic depth interpolation). Square pillars (from left: 1 km, 100 km, 10,000 km, 1,000,000 km) pierce the " +
            "checker ground. Correct: only the part above the ground is visible and nearer pillars hide farther ones. Broken: a pillar is " +
            "drawn over the ground or nearer objects. Round shapes and point lights compare pattern and lighting.";

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する(配布のパッケージには出さない。DevelopmentDocs/Verification.md)。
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
                EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\', '/'));
                EnsureFolder(GeneratedFolder);
                var assets = new Assets(shaders);
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Populate(assets);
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
            return "Built long triangle depth verification: " + ScenePath;
        }

        /// <summary>
        /// D05 を開き、4 台の Camera(方式 3 列と正解の見本) を Edit Mode で描いて PNG に保存します(Scene BRG で描く。見出しの文字は Play 中の UI なので写りません)。
        /// 保存先: Logs/OmniLongTriangleDepth/&lt;名前&gt;.png
        /// </summary>
        /// <param name="name">
        /// 保存する名前。「名前|x|y|z|pitch|yaw」の形なら、方式の Camera を枠の中の同じ位置(m)・向き(度)へ一時的に置いて撮り、
        /// 撮った後に元へ戻します(長い柱の側面に近づいた視点の比較用)。
        /// </param>
        public static System.Collections.IEnumerator CaptureRoutine(string name, Action<string> done) =>
            CaptureSplitRoutine(ScenePath, CameraName, Methods.Length + 1, Path.Combine("Logs", "OmniLongTriangleDepth"), name, done);

        /// <summary>
        /// 画面を分けた検証 Scene(D05・D06)を開き、名前が <paramref name="cameraName"/> で始まる Camera をすべて Edit Mode で描いて
        /// <paramref name="directory"/>/&lt;名前&gt;.png に保存します。名前の書き方は <see cref="CaptureRoutine"/> と同じです。
        /// </summary>
        internal static System.Collections.IEnumerator CaptureSplitRoutine(string scenePath, string cameraName, int cameraCount,
            string directory, string name, Action<string> done)
        {
            string[] parts = name.Split('|');
            name = parts[0];
            // 既に開いている Scene は開き直さない(Scene ビューの視点を戻さない)。
            Scene active = SceneManager.GetActiveScene();
            Scene scene = active.path == scenePath ? active : EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Camera[] cameras = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Where(candidate => candidate.name.StartsWith(cameraName, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.rect.x).ToArray();
            if (cameras.Length != cameraCount)
                throw new InvalidOperationException($"{scenePath} の Camera が {cameraCount} 台ありません({cameras.Length} 台)。作り直してください。");
            LogicalTransform[] poses = cameras.Select(camera => camera.GetComponent<LogicalTransform>()).ToArray();
            L.Vector3[] savedPositions = poses.Select(pose => pose != null ? pose.LocalPosition : default).ToArray();
            L.Quaternion[] savedRotations = poses.Select(pose => pose != null ? pose.LocalRotation : default).ToArray();
            // Logical を持たない普通の Camera(標準の Unity と並べる列)は、Unity の Transform を一時的に動かす。
            Vector3[] savedPlainPositions = cameras.Select(camera => camera.transform.localPosition).ToArray();
            Quaternion[] savedPlainRotations = cameras.Select(camera => camera.transform.localRotation).ToArray();
            if (parts.Length == 6)
            {
                float Part(int index) => float.Parse(parts[index], System.Globalization.CultureInfo.InvariantCulture);
                Quaternion rotation = Quaternion.Euler(Part(4), Part(5), 0f);
                if (!L.Quaternion.TryFromFloat4(rotation.x, rotation.y, rotation.z, rotation.w, out L.Quaternion logicalRotation))
                    throw new InvalidOperationException("撮影の向きを Logical へ変換できませんでした。");
                for (int i = 0; i < cameras.Length; i++)
                {
                    // 正解の見本の列は、最新の列の Camera の視点で描くので動かさない。
                    if (cameras[i].GetComponent<Reference.OmniReferenceView>() != null) continue;
                    if (poses[i] == null)
                    {
                        cameras[i].transform.localPosition = new Vector3(Part(1), Part(2), Part(3));
                        cameras[i].transform.localRotation = rotation;
                        continue;
                    }
                    poses[i].LocalPosition = FromFloat3(new Vector3(Part(1), Part(2), Part(3)));
                    poses[i].LocalRotation = logicalRotation;
                    poses[i].SyncUnityTransform();
                }
            }
            else if (parts.Length != 1)
            {
                throw new ArgumentException("撮影の指定は「名前」か「名前|x|y|z|pitch|yaw」です: " + name);
            }
            const int width = 1920, height = 1080;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var readback = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
                {
                    // Scene BRG の準備(BRG 版の Shader・材質の生成)と、最初の数枚の描画を待つ。
                    yield return OmniVerificationEditorRoutine.Frames(20);
                    // 正解の見本は、撮る画素数で描き終えてから撮る。
                    int referenceIndex = Array.FindIndex(cameras, candidate => candidate.GetComponent<Reference.OmniReferenceView>() != null);
                    Reference.OmniReferenceView reference = referenceIndex >= 0 ? cameras[referenceIndex].GetComponent<Reference.OmniReferenceView>() : null;
                    if (reference != null)
                    {
                        Rect area = cameras[referenceIndex].rect;
                        reference.RenderNow(Mathf.RoundToInt(area.width * width), Mathf.RoundToInt(area.height * height));
                    }
                    RenderTexture previousActive = RenderTexture.active;
                    try
                    {
                        foreach (Camera camera in cameras)
                        {
                            camera.targetTexture = target;
                            camera.Render();
                            camera.Render();
                        }
                        RenderTexture.active = target;
                        readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                        readback.Apply(false, false);
                    }
                    finally
                    {
                        foreach (Camera camera in cameras) camera.targetTexture = null;
                        RenderTexture.active = previousActive;
                    }
                    Directory.CreateDirectory(directory);
                    string path = Path.Combine(directory, name + ".png");
                    File.WriteAllBytes(path, readback.EncodeToPNG());
                    string message = "captured " + Path.GetFullPath(path);
                    if (reference != null && referenceIndex > 0)
                    {
                        Rect Pixels(Rect r) => new Rect(Mathf.Round(r.x * width), Mathf.Round(r.y * height), Mathf.Round(r.width * width), Mathf.Round(r.height * height));
                        message += "\n" + OmniReferenceColumn.CompareColumns(readback, Pixels(cameras[referenceIndex - 1].rect),
                            Pixels(cameras[referenceIndex].rect), Path.Combine(directory, name + "-diff.png"));
                        message += $"\nreference-hit-pixels={reference.LastImage.HitPixels}";
                        if (!string.IsNullOrEmpty(reference.LastNotes)) message += "\nreference-notes: " + reference.LastNotes.Replace('\n', ';');
                    }
                    done?.Invoke(message);
                }
            }
            finally
            {
                for (int i = 0; i < poses.Length; i++)
                {
                    if (poses[i] == null)
                    {
                        if (cameras[i] != null)
                        {
                            cameras[i].transform.localPosition = savedPlainPositions[i];
                            cameras[i].transform.localRotation = savedPlainRotations[i];
                        }
                        continue;
                    }
                    poses[i].LocalPosition = savedPositions[i];
                    poses[i].LocalRotation = savedRotations[i];
                    poses[i].SyncUnityTransform();
                }
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
            }
        }

        private sealed class Assets
        {
            public readonly Mesh Strip;
            public readonly Mesh Pillar;
            public readonly Material[] PillarMaterial, Ground, Round;

            public Assets(Shader[] shaders)
            {
                this.Strip = SaveMesh("D05_StripUnit", StripUnitMesh());
                Texture2D checker = SaveChecker();
                // 柱は Unity の立方体(面ごとの法線)。太陽の向きで面ごとに明るさが変わり、立体に見える。
                this.Pillar = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                this.PillarMaterial = Methods.Select((method, i) => SaveMaterial("D05_Pillar_" + method.Key, shaders[i], method.Pillar, null, Vector2.one)).ToArray();
                this.Ground = Set("Ground", Color.white, shaders, checker);
                this.Round = Set("Round", new Color(0.92f, 0.92f, 0.88f, 1f), shaders, null);
                // 以前の 2 列(奥行き対数補間・交点方式)の材質は使わないので消す。
                foreach (string stale in new[] { "Pillar", "Ground", "Round" })
                foreach (string suffix in new[] { "_Current", "_FacePlane" })
                    AssetDatabase.DeleteAsset(GeneratedFolder + "/D05_" + stale + suffix + ".mat");
            }
        }

        private static void Populate(Assets assets)
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.18f, 0.19f, 0.22f, 1f);

            var root = new GameObject(RootName);
            root.AddComponent<LogicalTransform>();
            var labels = new System.Collections.Generic.List<OmniVerificationSceneControls.ColumnLabel>();
            int main = Methods.Length / 2;
            var cameras = new Camera[Methods.Length];
            var frames = new Transform[Methods.Length];

            // 方式ごとに別の枠へ同じ配置を置き、画面の 4 分の 1 ずつへ映す(左から Methods の順。一番右は正解の見本)。
            for (int column = 0; column < Methods.Length; column++)
            {
                (string key, string japanese, string english, _, _) = Methods[column];
                LogicalTransform frame = CreateLogical(root.transform, FrameName + " " + key);
                // 枠は基準の位置の前後に並べる(中央が基準)。遠い枠の点光源は、描く Camera ごとに Camera の近くへ置かれる
                // (RadialLightPresentation)。以前は 3.19e8 m の枠で点光源が照らさず、照らす枠も横の帯になっていた。
                double distance = double.Parse(FarFrameDistance, System.Globalization.CultureInfo.InvariantCulture) + (column - main) * FrameSpacing;
                frame.LocalPosition = new L.Vector3(ParseScalar(distance.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
                    L.Scalar.Zero, L.Scalar.Zero);
                frame.SyncUnityTransform();

                if (column == main)
                {
                    var sun = new GameObject("Directional Light");
                    sun.transform.SetParent(frame.transform, false);
                    sun.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                    Light light = sun.AddComponent<Light>();
                    light.type = LightType.Directional;
                    light.intensity = 1.2f;
                }

                Camera camera = CreateCamera(frame.transform, column == main ? CameraName : CameraName + " " + key,
                    ColumnRect(column), column == main);
                frames[column] = frame.transform;
                cameras[column] = camera;

                // 地面: チェッカーの板(奥へ 100 km、格子は 1 m)。長い三角形の模様と、ほぼ真横から見る面の見本も兼ねる。
                const double groundLength = 1e5;
                CreateMeshObject(frame.transform, "Ground " + key,
                    assets.Strip, assets.Ground[column], new Vector3(0f, 0f, (float)(groundLength * 0.5) + 2f),
                    new Vector3(GroundWidth / 1.2f, (float)groundLength, 1f), Quaternion.Euler(90f, 0f, 0f));
                // 格子は 1 m ごと(奥行きの方向に 10 万回くり返す)。
                assets.Ground[column].SetTextureScale("_BaseMap", new Vector2(GroundWidth, (float)groundLength));
                // 方式の見出しと、柱ごとの見え方・理由を 1 つの塊にして、画面の下(地平線より下)に出す。
                // 画面の左上の操作パネルや、柱どうしの説明と重ならない。
                var notes = new System.Text.StringBuilder(MethodNotes[column].Japanese);
                var notesEnglish = new System.Text.StringBuilder(MethodNotes[column].English);
                for (int i = 0; i < StripLengths.Length; i++)
                {
                    notes.Append('\n').Append(LengthText(StripLengths[i], true)).Append(": ").Append(PillarNotes[column, i].Japanese);
                    notesEnglish.Append('\n').Append(LengthText(StripLengths[i], false)).Append(": ").Append(PillarNotes[column, i].English);
                }
                labels.Add(new OmniVerificationSceneControls.ColumnLabel(japanese, english,
                    CreateAnchor(frame.transform, "Method label " + key, new Vector3(0f, -8.6f, PillarDepth)),
                    notes.ToString(), notesEnglish.ToString())
                    { camera = camera, width = NoteWidth, placement = OmniVerificationSceneControls.PlacementColumnTop });

                // 柱: 長さの違う四角い柱(1 km〜100 万 km)を、地面を貫くように左右対称に並べる。陰影の付いた立体なので、距離と前後が分かる。
                // 正しい見え方: 柱は地面との交わりから上だけが見え、地面より下は地面に隠れる。
                // 崩れた見え方: 柱が地面の上に描かれる(地面の下まで見える)、柱が消える。
                // カメラは柱の真ん中ではなく、下端から 4 分の 3 の高さにいる(EarthToMoon の 250 秒と同じ。真ん中だと崩れが出にくい)。
                for (int i = 0; i < StripLengths.Length; i++)
                {
                    double length = StripLengths[i];
                    float x = PillarOffsets[i];
                    CreateMeshObject(frame.transform, $"Pillar {LengthText(length, false)} {key}",
                        assets.Pillar, assets.PillarMaterial[column], new Vector3(x, EyeHeight - (float)(length * StripCameraOffset), PillarDepth),
                        new Vector3(PillarWidth, (float)length, PillarWidth));
                    // 柱の上には長さだけを出す(見え方と理由は画面の下の塊)。
                    labels.Add(new OmniVerificationSceneControls.ColumnLabel(LengthText(length, true), LengthText(length, false),
                        CreateAnchor(frame.transform, $"Pillar label {LengthText(length, false)} {key}", new Vector3(x, 0.6f, PillarDepth)))
                        { camera = camera, placement = OmniVerificationSceneControls.PlacementTopAtAnchor });
                }

                // 奥: 丸い形(球・円柱、滑らかな法線)。手前の柱に一部が隠れる。面の境目に段差やちらつきが出ないか。
                CreateRound(frame.transform, PrimitiveType.Sphere, "Sphere " + key, assets.Round[column], new Vector3(-1.6f, 1.2f, 40f));
                CreateRound(frame.transform, PrimitiveType.Cylinder, "Cylinder " + key, assets.Round[column], new Vector3(1.6f, 1.2f, 40f));

                var point = new GameObject("Point Light " + key);
                point.transform.SetParent(frame.transform, false);
                point.transform.localPosition = new Vector3(0f, 0.8f, 8f);
                Light pointLight = point.AddComponent<Light>();
                pointLight.type = LightType.Point;
                pointLight.range = 6f;
                pointLight.intensity = 6f;
                pointLight.color = new Color(1f, 0.85f, 0.6f, 1f);
            }

            for (int column = 0; column < Methods.Length; column++)
            {
                if (column == main) continue;
                cameras[column].gameObject.AddComponent<OmniVerificationMirrorCamera>().Source = cameras[main];
            }

            // 一番右: 正解の見本(最新の列と同じ視点から CPU の double で描く)。
            OmniReferenceColumn.Add(cameras[Methods.Length - 1], frames[Methods.Length - 1], CameraName, ColumnRect(Methods.Length), labels, NoteWidth);
            OmniReferenceColumn.ExcludeReferenceLayerFromOtherCameras();

            OmniVerificationSceneControls controls = cameras[main].GetComponent<OmniVerificationSceneControls>();
            controls.ConfigureLabels(Description, DescriptionEnglish, labels.ToArray());
            controls.ConfigureRadialOffNote(RadialOffNote, RadialOffNoteEnglish);
            controls.ConfigureFacePlaneCapabilityNote(true);
        }

        /// <summary>左から <paramref name="column"/> 番目の画面(方式の列と、一番右の正解の見本)。</summary>
        private static Rect ColumnRect(int column) => new Rect(column / (float)(Methods.Length + 1), 0f, 1f / (Methods.Length + 1), 1f);

        private static void CreateRound(Transform frame, PrimitiveType type, string name, Material material, Vector3 center)
        {
            GameObject shape = GameObject.CreatePrimitive(type);
            shape.name = name;
            Object.DestroyImmediate(shape.GetComponent<Collider>());
            shape.transform.SetParent(frame, false);
            LogicalTransform logical = shape.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(center);
            logical.LocalScale = FromFloat3(Vector3.one * 2.4f);
            logical.SyncUnityTransform();
            shape.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        internal static Transform CreateAnchor(Transform frame, string name, Vector3 position)
        {
            LogicalTransform anchor = CreateLogical(frame, name);
            anchor.LocalPosition = FromFloat3(position);
            anchor.SyncUnityTransform();
            return anchor.transform;
        }

        private static GameObject CreateMeshObject(Transform frame, string name, Mesh mesh, Material material, Vector3 position, Vector3 scale,
            Quaternion? rotation = null)
        {
            LogicalTransform logical = CreateLogical(frame, name);
            logical.LocalPosition = FromFloat3(position);
            logical.LocalScale = FromFloat3(scale);
            if (rotation.HasValue)
            {
                Quaternion q = rotation.Value;
                if (!L.Quaternion.TryFromFloat4(q.x, q.y, q.z, q.w, out L.Quaternion value))
                {
                    throw new InvalidOperationException("向きを Logical へ変換できませんでした: " + name);
                }
                logical.LocalRotation = value;
            }
            logical.SyncUnityTransform();
            logical.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = logical.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return logical.gameObject;
        }

        internal static Camera CreateCamera(Transform frame, string name, Rect rect, bool main)
        {
            var owner = new GameObject(name);
            if (main) owner.tag = "MainCamera";
            owner.transform.SetParent(frame, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(new Vector3(0f, EyeHeight, 0f));
            logical.SyncUnityTransform();

            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.03f, 0.04f, 0.07f, 1f);
            camera.fieldOfView = 60f;
            camera.rect = rect;
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 1000f;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.antialiasing = AntialiasingMode.None;
            RadialCamera radial = owner.AddComponent<RadialCamera>();
            radial.nearClip = L.ScalarField.FromString("0.03");
            radial.farClip = L.Scalar.MaxValue;
            // 操作のパネル・自由飛行・見出しは主 Camera にだけ付ける(ほかは主 Camera の動きを写す)。
            if (main) OmniVerificationSceneControlsEditorUtility.Install(camera);
            RenderingRegressionSceneBuilder.InstallVerificationPipeline(camera);
            return camera;
        }

        internal static string LengthText(double meters, bool japanese)
        {
            if (japanese && meters >= 1e7) return (meters / 1e7).ToString("#,0.##") + " 万 km";
            if (meters >= 1e3) return (meters / 1e3).ToString("#,0") + " km";
            return meters.ToString("0") + " m";
        }

        /// <summary>幅 1.2 m・長さ 1 m の板(長さ方向が +Y、表が -Z)。Logical の倍率で長さを伸ばします。</summary>
        internal static Mesh StripUnitMesh()
        {
            var mesh = new Mesh { name = "D05_StripUnit" };
            mesh.vertices = new[]
            {
                new Vector3(-0.6f, -0.5f, 0f), new Vector3(0.6f, -0.5f, 0f),
                new Vector3(-0.6f, 0.5f, 0f), new Vector3(0.6f, 0.5f, 0f),
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh SaveMesh(string name, Mesh generated) => SaveMesh(GeneratedFolder, name, generated);

        internal static Mesh SaveMesh(string folder, string name, Mesh generated)
        {
            string path = folder + "/" + name + ".asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            existing.Clear();
            existing.vertices = generated.vertices;
            existing.normals = generated.normals;
            existing.tangents = generated.tangents;
            existing.uv = generated.uv;
            existing.triangles = generated.triangles;
            existing.RecalculateBounds();
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        internal static Texture2D SaveChecker()
        {
            string path = GeneratedFolder + "/D05_Checker.png";
            if (!File.Exists(path))
            {
                var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
                for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    bool dark = (x < 32) != (y < 32);
                    bool line = x == 0 || y == 0;
                    texture.SetPixel(x, y, line ? new Color(0.9f, 0.2f, 0.1f, 1f) : dark ? new Color(0.25f, 0.25f, 0.28f, 1f) : new Color(0.85f, 0.85f, 0.85f, 1f));
                }
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>列ごと(<see cref="Methods"/> の順)に、同じ値で Shader だけが違う材質を作ります。</summary>
        private static Material[] Set(string name, Color color, Shader[] shaders, Texture2D texture)
        {
            return Methods.Select((method, i) => SaveMaterial("D05_" + name + "_" + method.Key, shaders[i], color, texture, Vector2.one)).ToArray();
        }

        private static Material SaveMaterial(string name, Shader shader, Color color, Texture2D texture, Vector2 tiling) =>
            SaveMaterial(GeneratedFolder, name, shader, color, texture, tiling);

        internal static Material SaveMaterial(string folder, string name, Shader shader, Color color, Texture2D texture, Vector2 tiling)
        {
            string path = folder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name, enableInstancing = true };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.3f);
            material.SetTexture("_BaseMap", texture);
            material.SetTextureScale("_BaseMap", tiling);
            material.SetFloat("_Cull", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        internal static LogicalTransform CreateLogical(Transform parent, string name)
        {
            // 生成器では手動アタッチ用の確認を出さず、不完全な親階層を作成前に返します。
            for (Transform ancestor = parent; ancestor != null; ancestor = ancestor.parent)
                if (!ancestor.TryGetComponent<LogicalTransform>(out _))
                    throw new InvalidOperationException($"{name} の親「{ancestor.name}」に LogicalTransform がありません。生成順を確認してください。");
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            return owner.AddComponent<LogicalTransform>();
        }

        internal static L.Scalar ParseScalar(string text)
        {
            if (!L.Scalar.TryParse(text, out L.Scalar value))
            {
                throw new InvalidOperationException("Logical の値にできません: " + text);
            }
            return value;
        }

        internal static L.Vector3 FromFloat3(Vector3 value)
        {
            if (!L.Vector3.TryFromFloat3(value, out L.Vector3 result))
            {
                throw new InvalidOperationException("Logical の値にできません: " + value);
            }
            return result;
        }

        internal static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
