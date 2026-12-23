using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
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
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Omni の基礎を、標準の Unity と並べて見せる Scene(Fixtures/Basics/B01〜B05)を作ります。
    /// 設計: DevelopmentDocs/refactoring-designs/20261114-0100-omni-basics-comparison-scenes.md
    /// <para>
    /// 画面を 3 つに分けます。左は標準の Unity(Logical を持たない普通の Transform と、RadialCamera の無い普通の Camera。Layer 30)、
    /// 中は Omni(Logical と RadialCamera。Layer 31)、右は正解の見本(中と同じ視点から CPU の double で描いた絵。<see cref="OmniReferenceColumn"/>)。
    /// 主 Camera(中)を動かすと、左も同じに動きます(<see cref="OmniVerificationMirrorCamera"/>)。
    /// 左右の枠は同じ位置に重ねて置き、Camera の Culling Mask で自分の列の物だけを映します。
    /// </para>
    /// </summary>
    public static class BasicsComparisonSceneBuilder
    {
        public const string FolderRelative = "Verification/Fixtures/Basics";
        public static readonly string GeneratedFolder = RenderingRegressionSceneBuilder.Generated + "/Basics";
        private static readonly string ExampleMaterials = RenderingRegressionSceneBuilder.Generated + "/BasicExamples";
        public const int StandardLayer = 30, OmniLayer = 31;
        public const string CameraName = "Basics Camera";
        internal const string PrecisionExampleName = "Precision_FarFromOrigin";
        internal const string DepthExampleName = "Depth_DistantOverlappingSurfaces";
        internal const string NearLitExampleName = "Rendering_NearLitParity";
        internal const string NearAndFarExampleName = "Distance_NearFrameToSun";
        internal const string FarPickingExampleName = "Precision_SmallTargetsFarFromOrigin";
        internal const string FarLightingExampleName = "Lighting_PointLightFarFromOrigin";
        internal const string FarRealtimeLightsExampleName = "Lighting_DistantPointAndSpot";
        internal const string DistantStarlightExampleName = "Lighting_DistantStarlight";
        internal const string BakedLightsExampleName = "Lighting_BakedRoom";
        private const string ReflectionsExampleName = "Lighting_SpecularAndProbeReflections";
        internal static bool IsBuildingExamples { get; private set; }

        private static readonly (string Example, string Source, Action<Context> Build)[] s_ExampleScenes =
        {
            (PrecisionExampleName, "B02_FarFromOrigin", FarFromOrigin),
            (DepthExampleName, "B03_DepthFighting", DepthFighting),
            (NearLitExampleName, "B02_FarFromOrigin", context => Room(context, 0)),
            (NearAndFarExampleName, "B01_NearAndFar", NearAndFar),
            (FarPickingExampleName, "B04_FarPicking", FarPicking),
            (FarLightingExampleName, "B05_FarLighting", FarLighting),
            (FarRealtimeLightsExampleName, "L01_FarRealtimeLights", context => FarRealtimeLights(context, localLights: true, starlight: false)),
            (DistantStarlightExampleName, "L01_FarRealtimeLights", context => FarRealtimeLights(context, localLights: false, starlight: true)),
            (BakedLightsExampleName, "L02_BakedLights", BakedLights),
            (ReflectionsExampleName, "L03_SpecularReflections", SpecularReflections),
        };

        /// <summary>Scene の一覧(名前、見出し、説明)。</summary>
        public static readonly string[] SceneNames =
        {
            "B01_NearAndFar", "B02_FarFromOrigin", "B03_DepthFighting", "B04_FarPicking", "B05_FarLighting",
            "L01_FarRealtimeLights", "L02_BakedLights", "L03_SpecularReflections",
        };

        public static string ScenePath(string name) => OmniProductPaths.Combine(FolderRelative + "/" + name + ".unity");

        /// <summary>全部の Scene を作り直します。</summary>
        public static string BuildAll() => string.Join("\n", SceneNames.Select(Build));

        /// <summary>基礎検証の対象と近距離の対照を、共通の3列表示で生成します。</summary>
        public static IEnumerator BuildExamples(Action<string> completed, bool bakeLighting = false, string sourceName = null,
            bool isolatedBake = false)
        {
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            if (IsBuildingExamples || Lightmapping.isRunning || EditorApplication.isPlayingOrWillChangePlaymode ||
                previous.Any(setup => string.IsNullOrEmpty(setup.path)) ||
                Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Any(scene => scene.isDirty))
                throw new InvalidOperationException("保存済みのシーンを Edit Mode で開いてから実行してください。");

            SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new InvalidOperationException("共通シーン 3Cameras.unity が見つかりません。");
            D05.EnsureFolder(ExampleMaterials);
            string trialFolder = null;
            if (isolatedBake)
            {
                if (!bakeLighting || sourceName != "L02_BakedLights")
                    throw new ArgumentException("一時ベイクでは部屋の照明サンプルを指定してください。", nameof(sourceName));
                trialFolder = AssetDatabase.GenerateUniqueAssetPath(ExampleMaterials + "/BakedRoomBakeTrial");
                D05.EnsureFolder(trialFolder);
            }
            var outputs = new List<string>();
            IsBuildingExamples = true;
            try
            {
                foreach (var (example, source, build) in s_ExampleScenes)
                {
                    bool baked = example == BakedLightsExampleName || example == ReflectionsExampleName;
                    if (baked != bakeLighting || (sourceName != null && source != sourceName)) continue;
                    string path = trialFolder == null ? OmniProductPaths.Combine("Verification/Examples/" + example + ".unity") :
                        trialFolder + "/" + example + ".unity";
                    string guid = AssetDatabase.AssetPathToGUID(path);
                    Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    // Single で Scene を開き直した後に、保存するシーンのパイプラインを取得します。
                    string pipelineName = source == "L01_FarRealtimeLights" ? "RealtimeLightingExamples" :
                        example == ReflectionsExampleName ? "SpecularReflectionExamples" : "BasicExamples";
                    var pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(
                        ExampleMaterials, pipelineName, RenderingMode.ForwardPlus);
                    var context = new Context(source, forExample: true,
                        exampleShaderName: example switch
                        {
                            DepthExampleName => "Universal Render Pipeline/Unlit",
                            PrecisionExampleName or NearLitExampleName => "Universal Render Pipeline/Lit",
                            _ => null,
                        });
                    build(context);
                    context.FinishExample(cameras, pipeline, example);

                    if (!EditorSceneManager.SaveScene(scene, path) ||
                        (!string.IsNullOrEmpty(guid) && AssetDatabase.AssetPathToGUID(path) != guid))
                        throw new IOException("シーンを同じ GUID で保存できませんでした: " + path);
                    if (context.BakedLighting) yield return BakeExampleLighting(scene, path, isolatedBake ? null : ExampleMaterials);
                    outputs.Add(path);
                }
                AssetDatabase.SaveAssets();
            }
            finally
            {
                IsBuildingExamples = false;
                if (previous.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            completed(string.Join("\n", outputs));
        }

        private static IEnumerator BakeExampleLighting(Scene scene, string scenePath, string generated)
        {
            string unityBakeFolder = scenePath.Substring(0, scenePath.Length - ".unity".Length);
            string output = generated == null ? null : $"{generated}/{Path.GetFileNameWithoutExtension(scenePath)}";
            if (output != null && AssetDatabase.IsValidFolder(output)) MoveBakeFolder(output, unityBakeFolder);
            bool baked = false;
            void OnBakeCompleted() => baked = true;
            Lightmapping.bakeCompleted += OnBakeCompleted;
            try
            {
                // シーンを保存した更新を終えてから、照明の入力を取り込みます。
                yield return null;
                if (!scene.isLoaded || scene != SceneManager.GetActiveScene() || Lightmapping.isRunning || !Lightmapping.BakeAsync())
                    throw new IOException("照明のベイクを開始できませんでした: " + scenePath);
                do { yield return null; } while (Lightmapping.isRunning);
                if (!baked || !scene.isLoaded || Lightmapping.GetLightingDataAssetForScene(scene) == null ||
                    !EditorSceneManager.SaveScene(scene, scenePath))
                    throw new IOException("照明をベイクして保存できませんでした: " + scenePath);
            }
            finally
            {
                Lightmapping.bakeCompleted -= OnBakeCompleted;
                if (output != null && AssetDatabase.IsValidFolder(unityBakeFolder)) MoveBakeFolder(unityBakeFolder, output);
            }
        }

        /// <summary>比較シーンの照明をベイクし、生成した資産を Examples の外へ移します。</summary>
        internal static void BakeComparisonLighting(Scene scene, string scenePath, string generated)
        {
            string unityBakeFolder = scenePath.Substring(0, scenePath.Length - ".unity".Length);
            string output = $"{generated}/{Path.GetFileNameWithoutExtension(scenePath)}";
            if (AssetDatabase.IsValidFolder(output)) MoveBakeFolder(output, unityBakeFolder);
            try
            {
                if (!Lightmapping.Bake() || !EditorSceneManager.SaveScene(scene, scenePath))
                    throw new IOException("照明をベイクして保存できませんでした: " + scenePath);
            }
            finally
            {
                // Unity はシーンと同名のフォルダにベイクします。GUID を保って生成物用フォルダに戻します。
                if (AssetDatabase.IsValidFolder(unityBakeFolder)) MoveBakeFolder(unityBakeFolder, output);
            }
        }

        private static void MoveBakeFolder(string source, string destination)
        {
            string error = AssetDatabase.MoveAsset(source, destination);
            if (!string.IsNullOrEmpty(error)) throw new IOException(error);
        }

        /// <summary>1 つの Scene を作り直して保存します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build(string name)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play Mode を終えてから作り直してください。");
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty).Select(scene => scene.path).ToArray();
            if (dirty.Length > 0) throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));
            string path = ScenePath(name);
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previous.Length > 0 && previous.All(setup => !string.IsNullOrEmpty(setup.path));
            string previousGuid = AssetDatabase.AssetPathToGUID(path);
            try
            {
                D05.EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
                D05.EnsureFolder(GeneratedFolder);
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var context = new Context(name);
                switch (name)
                {
                    case "B01_NearAndFar": NearAndFar(context); break;
                    case "B02_FarFromOrigin": FarFromOrigin(context); break;
                    case "B03_DepthFighting": DepthFighting(context); break;
                    case "B04_FarPicking": FarPicking(context); break;
                    case "B05_FarLighting": FarLighting(context); break;
                    case "L01_FarRealtimeLights": FarRealtimeLights(context); break;
                    case "L02_BakedLights": BakedLights(context); break;
                    case "L03_SpecularReflections": SpecularReflections(context); break;
                    default: throw new ArgumentException("知らない Scene: " + name);
                }
                context.Finish();
                if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("Scene を保存できませんでした: " + path);
                if (context.BakedLighting)
                {
                    // Lightmap・Light Probe・Reflection Probe を焼いてから保存し直す(原点の近くで焼く決まり)。
                    if (!Lightmapping.Bake()) throw new InvalidOperationException("ベイクに失敗しました: " + path);
                    if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("Scene を保存できませんでした: " + path);
                }
                if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(path) != previousGuid)
                    throw new IOException("作り直しで Scene の GUID が変わりました: " + path);
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return "Built basics comparison: " + path;
        }

        /// <summary>撮影(「名前|x|y|z|pitch|yaw」も可)。保存先: Logs/OmniBasics/&lt;Scene&gt;-&lt;名前&gt;.png</summary>
        public static System.Collections.IEnumerator CaptureRoutine(string spec, Action<string> done)
        {
            int bar = spec.IndexOf('|');
            string scene = bar < 0 ? spec : spec.Substring(0, bar);
            string rest = bar < 0 ? "default" : spec.Substring(bar + 1);
            return D05.CaptureSplitRoutine(ScenePath(scene), CameraName, 3, Path.Combine("Logs", "OmniBasics"), scene + "-" + rest, done);
        }

        // --- Scene ごとの中身 -------------------------------------------------------------

        private static void NearAndFar(Context c)
        {
            c.Frame(0, 0, 0);
            c.StandardNear = 0.01f; c.StandardFar = 1e12f; c.OmniNear = "0.01";
            Material glass = c.Material("Frame", new Color(0.3f, 0.32f, 0.36f, 1f));
            Material desk = c.Material("Desk", new Color(0.55f, 0.4f, 0.25f, 1f));
            Material paper = c.Material("Paper", new Color(0.95f, 0.95f, 0.9f, 1f));
            Material moon = c.Material("Moon", new Color(0.75f, 0.74f, 0.72f, 1f));
            Material sun = c.Material("Sun", new Color(1f, 0.85f, 0.4f, 1f), emissive: true);
            // 2 cm 先の窓枠(画面の縁の 4 本の棒)。
            foreach ((double x, double y, Vector3 s) in new[] { (0.0, 1.7 + 0.011, new Vector3(0.05f, 0.002f, 0.002f)), (0.0, 1.7 - 0.011, new Vector3(0.05f, 0.002f, 0.002f)),
                         (0.019, 1.7, new Vector3(0.002f, 0.024f, 0.002f)), (-0.019, 1.7, new Vector3(0.002f, 0.024f, 0.002f)) })
                c.Box("Window frame", glass, x, y, 0.02, s);
            // 1.5 m 先の机と、机の上 1 mm の紙。
            c.Box("Desk", desk, 0, 1.2, 1.5, new Vector3(1.2f, 0.05f, 0.6f));
            c.Box("Paper", paper, 0.1, 1.2 + 0.025 + 0.0005, 1.5, new Vector3(0.21f, 0.001f, 0.297f));
            // 実寸・実距離の月(半径 1,737 km、38.4 万 km 先)と太陽(半径 69.6 万 km、1.496 億 km 先)。視線の少し上と右。
            c.Sphere("Moon", moon, 3.84e8 * Math.Sin(-0.12), 3.84e8 * Math.Sin(0.08), 3.84e8, 1.7374e6);
            c.Sphere("Sun", sun, 1.496e11 * Math.Sin(0.15), 1.496e11 * Math.Sin(0.1), 1.496e11, 6.957e8);
            c.Notes(
                ("標準の Unity: near 1 cm・far 10¹² m の 1 つの Camera で、2 cm 先の窓枠・机の上 1 mm の紙・月・太陽を描く。DX12 の標準の深度(逆 Z の float)は精度が高く、原点の近くなら崩れない(2026-11-14 の撮影)。崩れるのは、原点から遠い場所(B02・B04・B05)",
                 "Standard Unity: one camera with near 1 cm and far 10^12 m draws the 2 cm window frame, the paper 1 mm above the desk, the Moon and the Sun. DX12's standard reversed-Z float depth is precise enough near the origin (captured 2026-11-14); breakage appears far from the origin (B02, B04, B05)"),
                ("Omni: near 1 cm、far は無限。Logical の位置と対数の奥行きで、2 cm 先の窓枠から 1.5 億 km 先の太陽まで同じ画面に描く",
                 "Omni: near 1 cm and unlimited far. Logical positions and logarithmic depth draw everything from the 2 cm window frame to the Sun 150 million km away"));
        }

        private static void FarFromOrigin(Context c)
        {
            Room(c, 1e7);
            c.Notes(
                ("標準の Unity: 原点から 1,000 万 m の部屋。float の位置の刻みは約 1 m なので、机・コップ・本の頂点が 1 m 刻みに丸まる",
                 "Standard Unity: a room 10 million m from the origin. Float positions step by about 1 m, so the desk, cup and book snap to 1 m"),
                ("Omni: 同じ部屋を Logical の位置で描く。原点から遠くても、原点の近くと同じ形",
                 "Omni: the same room with Logical positions. It looks the same as near the origin"));
        }

        private static void Room(Context c, double originX)
        {
            c.Frame(originX, 0, 0);
            Material desk = c.Material("Desk", new Color(0.55f, 0.4f, 0.25f, 1f));
            Material cup = c.Material("Cup", new Color(0.2f, 0.45f, 0.85f, 1f));
            Material book = c.Material("Book", new Color(0.8f, 0.2f, 0.2f, 1f));
            Material floor = c.Material("Floor", new Color(0.6f, 0.6f, 0.62f, 1f));
            c.Box("Floor", floor, 0, 0, 2, new Vector3(6f, 0.02f, 6f));
            c.Box("Desk", desk, 0, 0.75, 2, new Vector3(1.2f, 0.05f, 0.6f));
            c.Box("Cup", cup, -0.3, 0.83, 1.9, new Vector3(0.08f, 0.1f, 0.08f));
            c.Box("Book", book, 0.25, 0.79, 2.05, new Vector3(0.2f, 0.03f, 0.28f));
        }

        private static void DepthFighting(Context c)
        {
            c.Frame(0, 0, 0);
            c.StandardNear = 0.01f; c.StandardFar = 2e5f; c.OmniNear = "0.01";
            Material red = c.Material("Red", new Color(0.85f, 0.2f, 0.2f, 1f));
            Material blue = c.Material("Blue", new Color(0.2f, 0.4f, 0.9f, 1f));
            // 1 km 先に 20 cm 離した 2 枚、100 km 先に 20 m 離した 2 枚(手前が赤)。
            c.Box("Near red", red, -150, 1.7, 1000, new Vector3(200f, 200f, 0.01f));
            c.Box("Near blue", blue, -150, 1.7, 1000.2, new Vector3(200f, 200f, 0.01f));
            c.Box("Far red", red, 15000, 1.7, 1e5, new Vector3(20000f, 20000f, 1f));
            c.Box("Far blue", blue, 15000, 1.7, 1e5 + 20, new Vector3(20000f, 20000f, 1f));
            c.Notes(
                ("標準の Unity では 1 km 先に 20 cm 差、100 km 先に 20 m 差の板を置きます。手前が赤、奥が青です。",
                 "Standard Unity starts with a 20 cm gap at 1 km and a 20 m gap at 100 km. Red is in front of blue."),
                c.IsExample
                    ? ("手前の赤い板に奥の青が混じる位置を調べます。", "Look for blue pixels on the front red plate.")
                    : ("Omni では手前の赤い板に青が混じる位置を調べます。B03 の再生中はルートの Depth Fighting Demo で間隔比を変更できます。",
                       "Look for blue pixels on the front red plate. In B03 Play mode, change Gap on the root Depth Fighting Demo component."));
        }

        private static void FarPicking(Context c)
        {
            c.Frame(1e9, 0, 0);
            Material target = c.Material("Target", new Color(0.95f, 0.75f, 0.2f, 1f));
            Material floor = c.Material("Floor", new Color(0.6f, 0.6f, 0.62f, 1f));
            c.Box("Floor", floor, 0, 0, 3, new Vector3(6f, 0.02f, 6f));
            c.Box("Small target", target, -0.4, 1.4, 3, new Vector3(0.1f, 0.1f, 0.1f));
            c.Box("Large target", target, 0.5, 1.2, 3, new Vector3(0.4f, 0.4f, 0.4f));
            c.Notes(
                ("標準の Unity: 原点から 10⁹ m。float の刻みは約 64 m で、箱は形を保てない。Scene ビューでクリックしても、描いた位置で選べない",
                 "Standard Unity: 10^9 m from the origin. Float positions step by about 64 m, so the boxes lose their shape and cannot be picked where drawn"),
                ("Omni: 箱が正しい形で描け、Scene ビューで箱をクリックすると描いた位置で選べる(2026-11-14 に実際のクリックで確認。空をクリックすると選択が外れる)",
                 "Omni: the boxes keep their shape and clicking a box in the Scene view picks it where drawn (verified with real clicks on 2026-11-14; clicking empty sky clears the selection)"));
        }

        private static void FarLighting(Context c)
        {
            c.Frame(3.2e8, 0, 0);
            Material floor = c.Material("Floor", new Color(0.8f, 0.8f, 0.82f, 1f));
            Material box = c.Material("Box", new Color(0.3f, 0.6f, 0.9f, 1f));
            c.Box("Floor", floor, 0, 0, 4, new Vector3(8f, 0.02f, 8f));
            c.Box("Box", box, 0, 0.5, 4, new Vector3(1f, 1f, 1f));
            c.PointLight("Point Light", 0, 1.5, 2.5, 6f, 6f, new Color(1f, 0.8f, 0.5f, 1f));
            c.SunShadows = true;
            c.Notes(
                ("標準の Unity: 原点から 3.2×10⁸ m(地球と月の間)。float の刻みは約 32 m で、床・箱・点光源の位置が丸まり、照明と影が正しく出ない",
                 "Standard Unity: 3.2x10^8 m from the origin (between the Earth and the Moon). Float positions step by about 32 m, so the floor, box and point light are misplaced and lighting and shadows break"),
                ("Omni: 点光源を描く Camera の近くへ置き直すので、原点の近くと同じ照明と影。far より遠い点光源は今は照らさない(LIGHT-FAR-001)",
                 "Omni: point lights are moved next to the rendering camera, so lighting and shadows match the origin. Point lights beyond the far plane do not light yet (LIGHT-FAR-001)"));
        }

        /// <summary>
        /// L01: とても大きく、とても遠いリアルタイムの光(Point・Spot・Directional)。3 km 先の壁を照らす点光源、20 km 先の壁を照らす
        /// スポット、1.5×10¹¹ m 先(太陽と地球の距離)の「恒星」の点光源。Directional は弱くして、遠い光の効き目を見やすくする。
        /// </summary>
        private static void FarRealtimeLights(Context c) => FarRealtimeLights(c, localLights: true, starlight: true);

        private static void FarRealtimeLights(Context c, bool localLights, bool starlight)
        {
            c.Frame(0, 0, 0);
            c.SunIntensity = 0.12f;
            c.CameraHeight = 300;
            Material ground = c.Material("Ground", new Color(0.55f, 0.55f, 0.57f, 1f));
            Material wall = c.Material("Wall", new Color(0.85f, 0.85f, 0.85f, 1f));
            // 両面材質の薄い箱では遠方で表裏の深度が近づき、標準列の床に裏面の照明が混ざります。
            if (c.IsExample) c.Plane("Ground", ground, 0, 0, 15000, 40000f, 32000f);
            else c.Box("Ground", ground, 0, -0.01, 15000, new Vector3(40000f, 0.02f, 32000f));
            c.Box("Wall 3 km", wall, -450, 400, 3000, new Vector3(800f, 800f, 1f));
            c.Box("Wall 20 km", wall, 2500, 2500, 20000, new Vector3(4800f, 5000f, 1f));
            if (localLights)
            {
                c.AddLight("Point 3 km", LightType.Point, -450, 150, 2700, Vector3.zero, 1200f, 3e5f, new Color(1f, 0.55f, 0.25f, 1f));
                c.AddLight("Spot 20 km", LightType.Spot, 2500, 2500, 17000, Vector3.zero, 4500f, 2.7e7f, new Color(0.3f, 0.7f, 1f, 1f), spotAngle: 70f);
            }
            if (starlight)
                c.AddLight("Star 1.5e11 m", LightType.Point, 2e10, 8e10, -1.2e11, Vector3.zero, 3e11f, 3.2e22f, new Color(1f, 0.95f, 0.8f, 1f));
            c.Notes(
                ("標準の Unity: far 1000 m より遠い壁は描かれず、far より遠い光も捨てられる",
                 "Standard Unity: walls beyond the 1000 m far plane are not drawn, and lights beyond it are dropped"),
                ("Omni: 3 km の点光源(橙)と 20 km のスポット(青)が壁を照らす。1.5×10¹¹ m の「恒星」は、far を広げられる上限(光のためには約 126 km)より遠いので、描く間だけ平行光として見せて照らす(この距離では誤差はほぼ 0)",
                 "Omni: the 3 km point light (orange) and the 20 km spot light (blue) light the walls. The 1.5x10^11 m 'star' is beyond the reachable far (about 126 km for lights), so it is shown as a directional light while rendering (almost no error at this distance)"));
        }

        /// <summary>
        /// L02: ベイクした光(Point・Spot・Directional・Area)。部屋の床と壁に Lightmap で焼き、動く球は Light Probe で照らす。
        /// 原点の近くで焼く(Omni の列は焼くときに重ならないよう 1000 m 横へずらす。見え方は同じ)。
        /// </summary>
        private static void BakedLights(Context c)
        {
            c.ShareBakedLighting = c.IsExample;
            c.OmniOffsetX = c.IsExample ? 0 : 1000;
            // URP の方向光の影はカメラの投影とワールド位置を揃えて比較します。
            if (c.IsExample) c.StandardFar = DistanceComparisonPresentation.LogarithmicCameraFar;
            c.Frame(0, 0, 0);
            c.StaticObjects = true;
            c.BakedLighting = true;
            c.CameraZ = -4;
            c.CameraHeight = 2.4;
            c.CameraPitch = 10f;
            c.SunIntensity = 0.6f;
            // Point・Spot・Directional は Mixed(間接光と Static の物の影を焼き、動く物の影はシャドウマップで描く)。
            // Baked だけだと、動く物(Static でない球)は影を落とさない(Unity の決まり)。Area は焼くだけ。
            c.SunMode = LightmapBakeType.Mixed;
            c.SunShadows = true;
            c.MixedMode = MixedLightingMode.Shadowmask;
            c.ReferenceDetail = ("見本は直接光だけ(間接光・Area の光・Lightmap は再現しない)。光の直接の当たり方と影の形の比較に使う",
                "The reference has direct light only (no indirect light, area light or lightmaps). Use it for direct lighting and shadow shapes");
            Material floor = c.Material("Floor", new Color(0.75f, 0.75f, 0.75f, 1f));
            Material wall = c.Material("Wall", new Color(0.8f, 0.78f, 0.72f, 1f));
            Material red = c.Material("Red", new Color(0.85f, 0.2f, 0.15f, 1f));
            Material ball = c.Material("Ball", new Color(0.9f, 0.9f, 0.9f, 1f));
            Room(c, floor, wall);
            c.Box("Red box", red, -1.8, 0.6, 6.5, new Vector3(1.2f, 1.2f, 1.2f));
            c.Sphere("Static sphere", ball, 1.8, 0.6, 6.5, 0.6);
            c.StaticObjects = false;
            c.Sphere("Moving sphere (Light Probes)", ball, 0, 0.4, 4, 0.4, shareProbeAnchor: c.IsExample);
            c.StaticObjects = true;
            c.LightProbes(new Vector3(-4.5f, 0.3f, 1f), new Vector3(4.5f, 3.5f, 10f), new Vector3Int(4, 3, 5));
            c.AddLight("Baked Point", LightType.Point, -3, 2.2, 8.5, Vector3.zero, 6f, 4f, new Color(1f, 0.6f, 0.3f, 1f), LightmapBakeType.Mixed);
            c.AddLight("Baked Spot", LightType.Spot, 3, 3.5, 3, new Vector3(55f, -15f, 0f), 9f, 12f, new Color(0.35f, 0.65f, 1f, 1f), LightmapBakeType.Mixed, 50f);
            c.AddLight("Baked Area", LightType.Rectangle, 0, 3.9, 7.5, new Vector3(90f, 0f, 0f), 8f, 3f, Color.white, LightmapBakeType.Baked, areaSize: new Vector2(2.5f, 1f));
            c.Notes(
                ("標準の Unity: Point(橙)・Spot(青)・Directional は Mixed(Shadowmask)、Area(天井の白)は Baked。間接光と Static の物の影は Lightmap と Shadowmask に焼き、動く球は Light Probe で照らしてシャドウマップで影を落とす",
                 "Standard Unity: point (orange), spot (blue) and directional lights are Mixed (Shadowmask); the area light (white on the ceiling) is Baked. Bounced light and static shadows are baked into lightmaps and the shadowmask; the moving sphere uses light probes and casts shadow-map shadows"),
                ("Omni: 同じ Lightmap と Light Probe を使い、標準と同じ見え方になるのが正しい",
                 "Omni: uses the same lightmaps and light probes; it is correct when it looks the same as standard Unity"));
        }

        /// <summary>
        /// L03: 鏡面の照り返しと反射プローブ。なめらかさの違う金属・非金属の球を並べ、リアルタイムの点光源と Directional の
        /// ハイライト、焼いた反射プローブ(箱の投影)の映り込みを見る。
        /// </summary>
        private static void SpecularReflections(Context c)
        {
            c.OmniOffsetX = c.IsExample ? 0 : 1000;
            c.Frame(0, 0, 0);
            c.StaticObjects = !c.IsExample;
            c.BakedLighting = !c.IsExample;
            c.CameraZ = -4;
            c.CameraHeight = 2.4;
            c.CameraPitch = 10f;
            c.SunIntensity = 0.8f;
            c.SunShadows = true;
            c.ReferenceDetail = ("見本は鏡面のハイライトを URP Lit の式で描くが、反射プローブの映り込みは再現しない(環境光の色で近似する)",
                "The reference draws specular highlights with the URP Lit formula, but not reflection-probe reflections (approximated with the ambient color)");
            Material floor = c.Material("Floor", new Color(0.35f, 0.35f, 0.38f, 1f), smoothness: 0.6f);
            Material wall = c.Material("Wall", new Color(0.8f, 0.78f, 0.72f, 1f));
            Room(c, floor, wall);
            c.Box("Red box", c.Material("Red", new Color(0.85f, 0.2f, 0.15f, 1f)), -3.5, 0.75, 8.5, new Vector3(1.5f, 1.5f, 1.5f));
            c.Box("Green box", c.Material("Green", new Color(0.2f, 0.7f, 0.25f, 1f)), 3.5, 0.75, 8.5, new Vector3(1.5f, 1.5f, 1.5f));
            float[] smoothness = { 0.2f, 0.5f, 0.8f, 0.95f };
            for (int i = 0; i < smoothness.Length; i++)
            {
                double x = -2.4 + i * 1.6;
                c.Sphere($"Metal {smoothness[i]:0.00}", c.Material($"Metal{i}", new Color(0.95f, 0.95f, 0.95f, 1f), smoothness[i], 1f), x, 1.6, 5.5, 0.55);
                c.Sphere($"Plastic {smoothness[i]:0.00}", c.Material($"Plastic{i}", new Color(0.2f, 0.35f, 0.8f, 1f), smoothness[i], 0f), x, 0.5, 5.5, 0.45);
            }
            c.AddLight("Realtime Point", LightType.Point, 0, 2.8, 3.5, Vector3.zero, 10f, 6f, new Color(1f, 0.9f, 0.8f, 1f));
            c.ReflectionProbe(new Vector3(0f, 2f, 5f), new Vector3(10f, 4.2f, 12f));
            c.Notes(
                ("標準の Unity: 球の上の点光源と太陽のハイライトは、なめらかなほど小さく強い。金属の球には、反射プローブ(箱の投影)に焼いた部屋(赤と緑の箱)が映る",
                 "Standard Unity: highlights from the point light and the sun get smaller and stronger with smoothness. The metal spheres reflect the room (red and green boxes) baked into the box-projected reflection probe"),
                ("Omni: 同じハイライトと映り込みになるのが正しい",
                 "Omni: correct when the highlights and reflections match standard Unity"));
        }

        /// <summary>床と 3 方の壁(手前は開けておく)。</summary>
        private static void Room(Context c, Material floor, Material wall)
        {
            c.Box("Floor", floor, 0, -0.05, 5, new Vector3(10f, 0.1f, 12f));
            c.Box("Back wall", wall, 0, 2, 11, new Vector3(10f, 4f, 0.1f));
            c.Box("Left wall", wall, -5, 2, 5, new Vector3(0.1f, 4f, 12f));
            c.Box("Right wall", wall, 5, 2, 5, new Vector3(0.1f, 4f, 12f));
            c.Box("Ceiling", wall, 0, 4.05, 7, new Vector3(10f, 0.1f, 8f));
        }

        // --- 共通の組み立て ---------------------------------------------------------------

        private sealed class Context
        {
            private readonly string m_Name;
            private readonly string m_ExampleShaderName;
            private readonly List<OmniComparisonSample.BakedLightingPair> m_SharedBakedLighting = new();
            private readonly bool m_ForExample;
            private GameObject m_Root;
            private Transform m_Standard;
            private LogicalTransform m_Omni;
            private (string Japanese, string English) m_StandardNote, m_OmniNote;
            public float StandardNear = 0.03f, StandardFar = 1000f;
            public string OmniNear = "0.03";
            public bool SunShadows;
            public float SunIntensity = 1.1f;
            public LightmapBakeType SunMode = LightmapBakeType.Realtime;
            public double CameraHeight = D05.EyeHeight;
            public float CameraPitch;
            public double CameraZ;
            /// <summary>Omni の枠を標準の枠から横へずらす量(m)。ベイクで 2 つの列の物が重ならないようにする。</summary>
            public double OmniOffsetX;
            /// <summary>作る物を Static(GI・反射プローブに入れる)にするか。</summary>
            public bool StaticObjects;
            /// <summary>保存の前に Lightmap・Light Probe・Reflection Probe を焼くか。</summary>
            public bool BakedLighting;
            public bool ShareBakedLighting;
            public MixedLightingMode MixedMode = MixedLightingMode.IndirectOnly;
            public bool IsExample => m_ForExample;
            /// <summary>正解の見本の列に足す説明(日本語・英語)。</summary>
            public (string Japanese, string English) ReferenceDetail;

            public Context(string name, bool forExample = false, string exampleShaderName = null)
            {
                m_Name = name;
                m_ForExample = forExample;
                m_ExampleShaderName = exampleShaderName;
            }

            public void Frame(double x, double y, double z)
            {
                RenderSettings.skybox = null;
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.2f, 0.21f, 0.24f, 1f);
                m_Root = new GameObject(m_Name + " Root");
                LogicalTransform.AddTo(m_Root);
                // 標準の列は Logical の祖先を持たない別の根にする(Logical の子にすると Omni が Logical の物として扱う)。
                m_Standard = new GameObject(m_Name + " Standard Unity Frame").transform;
                m_Standard.position = new Vector3((float)x, (float)y, (float)z);
                m_Omni = D05.CreateLogical(m_Root.transform, "Omni Frame");
                if (!m_ForExample && m_Name == "B03_DepthFighting")
                    m_Root.AddComponent<DepthFightingDemo>().Configure(m_Standard, m_Omni.transform);
                m_Omni.LocalPosition = V(x + OmniOffsetX, y, z);
                m_Omni.SyncUnityTransform();
            }

            public Material Material(string name, Color color, float smoothness = 0.5f, float metallic = 0f, bool emissive = false)
            {
                string assetName = m_Name + "_" + name;
                string path = GeneratedFolder + "/" + assetName + ".mat";
                if (m_ForExample && m_ExampleShaderName == null)
                    return AssetDatabase.LoadAssetAtPath<Material>(path) ??
                        throw new IOException("基礎比較の材質が見つかりません: " + path);

                if (m_ExampleShaderName != null)
                {
                    // 比較用材質は元の色を引き継ぎ、開発用シーンの材質とは別に保存します。
                    Material source = AssetDatabase.LoadAssetAtPath<Material>(path) ??
                        throw new IOException("基礎比較の材質が見つかりません: " + path);
                    Shader shader = Shader.Find(m_ExampleShaderName);
                    if (shader == null) throw new InvalidOperationException("比較用シェーダーが見つかりません: " + m_ExampleShaderName);
                    Material example = D05.SaveMaterial(ExampleMaterials, assetName, shader, source.GetColor("_BaseColor"), null, Vector2.one);
                    if (example.HasProperty("_EnvironmentReflections"))
                    {
                        // 現在の CPU 見本は反射プローブを再現しないため、この比較では直接光と環境光を比較します。
                        example.SetFloat("_EnvironmentReflections", 0f);
                        example.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    }
                    return example;
                }
                Material material = D05.SaveMaterial(GeneratedFolder, m_Name + "_" + name, Shader.Find("Universal Render Pipeline/Lit"), color, null, Vector2.one);
                material.SetFloat("_Smoothness", smoothness);
                material.SetFloat("_Metallic", metallic);
                EditorUtility.SetDirty(material);
                if (emissive)
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", color * 4f);
                    EditorUtility.SetDirty(material);
                }
                return material;
            }

            public void Box(string name, Material material, double x, double y, double z, Vector3 scale) =>
                Pair(name, Resources.GetBuiltinResource<Mesh>("Cube.fbx"), material, x, y, z, scale);

            public void Plane(string name, Material material, double x, double y, double z, float width, float length)
            {
                GameObject template = GameObject.CreatePrimitive(PrimitiveType.Plane);
                try
                {
                    Mesh mesh = template.GetComponent<MeshFilter>().sharedMesh;
                    Vector3 size = mesh.bounds.size;
                    Pair(name, mesh, material, x, y, z, new Vector3(width / size.x, 1f, length / size.z));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(template);
                }
            }

            public void Sphere(string name, Material material, double x, double y, double z, double radius, bool shareProbeAnchor = false) =>
                Pair(name, Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx"), material, x, y, z,
                    Vector3.one * (float)(radius * 2), shareProbeAnchor);

            private void Pair(string name, Mesh mesh, Material material, double x, double y, double z, Vector3 scale,
                bool shareProbeAnchor = false)
            {
                var standard = new GameObject(name + " (Standard)");
                standard.layer = StandardLayer;
                standard.transform.SetParent(m_Standard, false);
                standard.transform.localPosition = new Vector3((float)x, (float)y, (float)z);
                standard.transform.localScale = scale;
                standard.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer standardRenderer = standard.AddComponent<MeshRenderer>();
                standardRenderer.sharedMaterial = material;
                if (StaticObjects) GameObjectUtility.SetStaticEditorFlags(standard, StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);

                LogicalTransform omni = D05.CreateLogical(m_Omni.transform, name + " (Omni)");
                omni.gameObject.layer = OmniLayer;
                omni.LocalPosition = V(x, y, z);
                omni.LocalScale = V(scale.x, scale.y, scale.z);
                omni.SyncUnityTransform();
                omni.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer logarithmicRenderer = omni.gameObject.AddComponent<MeshRenderer>();
                logarithmicRenderer.sharedMaterial = material;
                // 2列の球が、同じベイク位置の間接光を補間するようにします。
                if (shareProbeAnchor) logarithmicRenderer.probeAnchor = standard.transform;
                if (m_ForExample)
                {
                    // 距離サンプルと同じ経路で、両 GPU 列の MeshRenderer の描画を比較します。
                    standard.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
                    omni.gameObject.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
                }
                if (StaticObjects)
                {
                    if (ShareBakedLighting)
                        m_SharedBakedLighting.Add(new OmniComparisonSample.BakedLightingPair(standardRenderer, logarithmicRenderer));
                    else
                        GameObjectUtility.SetStaticEditorFlags(omni.gameObject, StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
                }
            }

            public void PointLight(string name, double x, double y, double z, float range, float intensity, Color color)
            {
                foreach (Transform parent in new[] { m_Standard, m_Omni.transform })
                {
                    var owner = new GameObject(name);
                    owner.transform.SetParent(parent, false);
                    owner.transform.localPosition = new Vector3((float)x, (float)y, (float)z);
                    Light light = owner.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.range = range;
                    light.intensity = intensity;
                    light.color = color;
                    light.cullingMask = 1 << (parent == m_Standard ? StandardLayer : OmniLayer);
                }
            }

            /// <summary>標準と Omni の両方の枠に、同じ光を置きます(Culling Mask で自分の列の物だけを照らす)。</summary>
            public void AddLight(string name, LightType type, double x, double y, double z, Vector3 euler, float range, float intensity, Color color,
                LightmapBakeType mode = LightmapBakeType.Realtime, float spotAngle = 60f, Vector2 areaSize = default,
                LightShadows shadows = LightShadows.Soft)
            {
                // 共通のライトは CPU も位置を読めるように対数側のルートに置きます。
                foreach (Transform parent in ShareBakedLighting ? new[] { m_Omni.transform } : new[] { m_Standard, m_Omni.transform })
                {
                    var owner = new GameObject(name);
                    owner.transform.SetParent(parent, false);
                    owner.transform.localPosition = new Vector3((float)x, (float)y, (float)z);
                    owner.transform.localRotation = Quaternion.Euler(euler);
                    Light light = owner.AddComponent<Light>();
                    light.type = type;
                    light.range = range;
                    light.intensity = intensity;
                    light.color = color;
                    light.spotAngle = spotAngle;
                    light.innerSpotAngle = spotAngle * 0.7f;
                    light.lightmapBakeType = mode;
                    // 影を出す(焼く光は Lightmap に影を焼き、リアルタイムの光はシャドウマップで描く)。
                    light.shadows = shadows;
                    if (m_ForExample && (type == LightType.Point || type == LightType.Spot))
                    {
                        // 2 列の点光源とスポットのシャドウマップが同じアトラスに収まる解像度を設定します。
                        var additional = owner.AddComponent<UniversalAdditionalLightData>();
                        using var settings = new SerializedObject(additional);
                        settings.FindProperty("m_AdditionalLightsShadowResolutionTier").intValue =
                            UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierMedium;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                    if (type == LightType.Rectangle) light.areaSize = areaSize == default ? Vector2.one : areaSize;
                    light.cullingMask = ShareBakedLighting ? (1 << StandardLayer) | (1 << OmniLayer) :
                        1 << (parent == m_Standard ? StandardLayer : OmniLayer);
                }
            }

            /// <summary>両方の枠に、格子に並べた Light Probe を置きます。</summary>
            public void LightProbes(Vector3 min, Vector3 max, Vector3Int count)
            {
                var positions = new List<Vector3>();
                for (int ix = 0; ix < count.x; ix++)
                for (int iy = 0; iy < count.y; iy++)
                for (int iz = 0; iz < count.z; iz++)
                {
                    Vector3 t = new Vector3(count.x > 1 ? ix / (count.x - 1f) : 0.5f, count.y > 1 ? iy / (count.y - 1f) : 0.5f, count.z > 1 ? iz / (count.z - 1f) : 0.5f);
                    positions.Add(Vector3.Scale(max - min, t) + min);
                }
                foreach (Transform parent in ShareBakedLighting ? new[] { m_Standard } : new[] { m_Standard, m_Omni.transform })
                {
                    var owner = new GameObject("Light Probes");
                    owner.transform.SetParent(parent, false);
                    owner.AddComponent<LightProbeGroup>().probePositions = positions.ToArray();
                }
            }

            /// <summary>両方の枠に、焼く反射プローブ(箱の投影)を置きます。</summary>
            public void ReflectionProbe(Vector3 center, Vector3 size)
            {
                foreach (Transform parent in new[] { m_Standard, m_Omni.transform })
                {
                    var owner = new GameObject("Reflection Probe");
                    owner.transform.SetParent(parent, false);
                    owner.transform.localPosition = center;
                    UnityEngine.ReflectionProbe probe = owner.AddComponent<UnityEngine.ReflectionProbe>();
                    probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Baked;
                    probe.size = size;
                    probe.boxProjection = true;
                    probe.resolution = 256;
                    probe.cullingMask = 1 << (parent == m_Standard ? StandardLayer : OmniLayer);
                    if (m_ForExample) owner.layer = parent == m_Standard ? StandardLayer : OmniLayer;
                }
            }

            public void Notes((string, string) standard, (string, string) omni)
            {
                m_StandardNote = standard;
                m_OmniNote = omni;
            }

            public void FinishExample(SceneAsset cameras, RenderPipelineAsset pipeline, string example)
            {
                bool room = example == PrecisionExampleName || example == NearLitExampleName;
                bool closeUp = example == NearLitExampleName;
                bool depth = example == DepthExampleName;
                if (BakedLighting)
                {
                    // この部屋の従来のベイクは Progressive GPU で生成しています。
                    var lightmapper = example == BakedLightsExampleName ? LightingSettings.Lightmapper.ProgressiveGPU :
                        LightingSettings.Lightmapper.UnityComputeGPU;
                    SetupLightingBake(ExampleMaterials, lightmapper);
                }
                if (!depth) AddSun();
                RenderSettings.reflectionIntensity = example == ReflectionsExampleName ? 1 : 0;
                m_Standard.gameObject.AddComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.Urp);
                m_Omni.gameObject.AddComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.RadialLog);
                var owner = new GameObject("Comparison Sample", typeof(LogicalTransform));
                LogicalTransform viewpoint = D05.CreateLogical(owner.transform, "Initial Viewpoint");
                viewpoint.LocalPosition = closeUp ? V(-0.5, 1.2, 0.85) : V(0, CameraHeight, CameraZ);
                // 近距離では机の上面と、斜めの光で暗くなる小物の側面を見せます。
                Quaternion orientation = closeUp ? Quaternion.LookRotation(new Vector3(0.5f, -0.43f, 1.15f)) :
                    Quaternion.Euler(room ? 25f : CameraPitch, 0f, 0f);
                if (!L.Quaternion.TryFromFloat4(orientation.x, orientation.y, orientation.z, orientation.w, out L.Quaternion rotation))
                    throw new InvalidOperationException("初期視点の向きを Logical に変換できません。");
                viewpoint.LocalRotation = rotation;
                viewpoint.SyncUnityTransform();

                var sample = owner.AddComponent<OmniComparisonSample>();
                (string English, string Japanese) title = example switch
                {
                    NearLitExampleName => ("Does logarithmic rendering look the same at ordinary distances?", "近くの物は、対数でも同じ形と色に見える？"),
                    PrecisionExampleName => ("Do small objects keep their shape far from the origin?", "原点から遠くても、小物の形は保たれる？"),
                    DepthExampleName => ("Which of two distant surfaces is in front?", "遠くで重なった面は、どちらが手前に見える？"),
                    NearAndFarExampleName => ("A window frame, the Moon and the Sun", "窓枠、月、太陽を同じカメラで見る"),
                    FarPickingExampleName => ("Small targets far from the origin", "原点から遠い場所にある小さな箱"),
                    FarLightingExampleName => ("A point light far from the origin", "原点から遠い場所の点光源"),
                    DistantStarlightExampleName => ("Can a distant star light the walls?", "遠方の恒星の光は壁に届く？"),
                    BakedLightsExampleName => ("Baked lighting", "ベイクした光と影"),
                    ReflectionsExampleName => ("Highlights and probe reflections", "ハイライトと反射プローブ"),
                    _ => ("Point and spot lights at distance", "数 km 先の点光源とスポットライト"),
                };
                (string English, string Japanese) detail = example switch
                {
                    NearLitExampleName => ("Desk about 1.3 m away. The GPU views share the same materials and light.", "机は約1.3 m先。標準と対数は同じ材質と光源を使用。"),
                    PrecisionExampleName => ("The room is 10,000,000 m from the origin.", "部屋は原点から1,000万 m。"),
                    DepthExampleName => ("Left: 1 km, 20 cm apart. Right: 100 km, 20 m apart.", "左の板は1 km先・間隔20 cm。右の板は100 km先・間隔20 m。"),
                    NearAndFarExampleName => ("Window frame: 2 cm. Sun: 149.6 million km.", "窓枠は2 cm先、太陽は1億4,960万 km先。"),
                    FarPickingExampleName => ("The boxes are 10 cm and 40 cm across, at an origin offset of one billion metres.", "原点から10億 m。箱の一辺は10 cmと40 cm。"),
                    FarLightingExampleName => ("The viewpoint is 320 million metres from the origin. CPU shows the reference geometry.", "原点から3億2,000万 m。CPUは形状の見本。"),
                    DistantStarlightExampleName => ("The star is about 146 million km away, beyond the 100 km camera range.", "恒星は約1億4,600万 km先。カメラの Far は100 km。"),
                    BakedLightsExampleName => ("Both GPU views use the same lightmaps and probes. The CPU uses these data with its own shadow calculation.",
                        "標準と対数は同じライトマップとプローブを使用。CPU はベイク済み照明を読み、影を別に計算。"),
                    ReflectionsExampleName => ("All three columns use the same baked reflection cubemap.", "3列とも同じベイク済みキューブマップから反射色を計算。"),
                    _ => ("Walls at 3 km and 20 km. The two lights are inside the camera range.", "壁は3 km・20 km先。2灯はカメラの描画範囲内。"),
                };
                (string English, string Japanese) guide = example switch
                {
                    PrecisionExampleName or NearLitExampleName => ("Compare the shapes and shading of the desk, cup and book.", "机・コップ・本の形と光の当たり方を見比べてください。"),
                    DepthExampleName => ("Check whether blue shows through the front red surfaces.", "手前の赤い面に奥の青が出るか見てください。"),
                    NearAndFarExampleName => ("Look for the window frame, the paper, and both bodies in the sky.", "窓枠と机の紙、空の月と太陽が同時に見えるか確かめてください。"),
                    FarPickingExampleName => ("Look for both boxes. In Scene View, click a box to select it.", "大小の箱の輪郭を見比べ、Scene Viewで箱を選んでください。"),
                    FarLightingExampleName => ("Compare the shape of the blue box and the pool of light on the floor.", "青い箱の輪郭と、床に落ちる点光源の明かりを見比べてください。"),
                    DistantStarlightExampleName => ("Check which columns show the warm starlight on the walls and ground.", "壁と地面に届く暖色の恒星光が、どの列で見えるか確かめてください。"),
                    BakedLightsExampleName => ("Compare the shadows and the lighting on the spheres and room surfaces.", "球と部屋の面に焼き込まれた光や影を見比べてください。"),
                    ReflectionsExampleName => ("Compare the sharp reflections on the metal spheres and their change with smoothness.", "金属球の映り込みと、なめらかさによる違いを見比べてください。"),
                    _ => ("Compare the warm light on the left wall and the blue light on the right wall.", "左の壁に当たる暖色の点光源と、右の壁に当たる青いスポットライトを見比べてください。"),
                };
                sample.Configure(m_Standard, m_Omni.transform, viewpoint,
                    new[] { new OmniComparisonSample.SharedScene(cameras) },
                    title.English, title.Japanese,
                    guide.English, guide.Japanese,
                    detail.English, detail.Japanese);
                if (m_SharedBakedLighting.Count > 0) sample.ConfigureBakedLighting(m_SharedBakedLighting.ToArray());
                bool distantLighting = example == FarRealtimeLightsExampleName || example == DistantStarlightExampleName;
                float far = distantLighting ? 100000f : StandardFar;
                // この視点から見える床や壁は数百 m 以上離れています。Near を被写体に合わせ、
                // 24 ビットでも遠方の床の表裏を区別できる深度精度を確保します。
                L.ScalarField near = distantLighting ? S(100f) : L.ScalarField.FromString(OmniNear);
                sample.ConfigureRendering(closeUp ? 52f : 60f, near, S(far),
                    pipeline, SunShadows || distantLighting);
                if (example == BakedLightsExampleName) sample.RequireMatchingGpuImages();
                if (example == ReflectionsExampleName)
                {
                    LightingComparisonExampleBuilder.EnableReflectionProbeOptions((UniversalRenderPipelineAsset)pipeline);
                    var template = m_Standard.GetComponentInChildren<ReflectionProbe>();
                    var duplicate = m_Omni.GetComponentInChildren<ReflectionProbe>();
                    UnityEngine.Object.DestroyImmediate(duplicate.gameObject);
                    ReflectionProbe shared = LightingComparisonExampleBuilder.BakeSharedReflection(template, pipeline,
                        $"{ExampleMaterials}/{ReflectionsExampleName}_Shared.exr");
                    UnityEngine.Object.DestroyImmediate(template.gameObject);
                    sample.ConfigureReferenceProbes(new[] { shared });
                    sample.RequireMatchingGpuImages();
                }
                if (depth)
                {
                    // 1 km 以上離れた被写体の比較なので、対数列の倍率を下げて 24 bit の深度で 20 m の差を分離します。
                    sample.ConfigureRadialRange(S(30f), RadialCamera.DefaultFarClip);
                }
            }

            private void AddSun()
            {
                var sun = new GameObject("Directional Light");
                sun.transform.SetParent(m_Root.transform, false);
                sun.transform.rotation = Quaternion.Euler(40f, -35f, 0f);
                Light light = sun.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = SunIntensity;
                light.lightmapBakeType = SunMode;
                light.shadows = SunShadows ? LightShadows.Hard : LightShadows.None;
            }

            public void Finish()
            {
                if (BakedLighting) SetupLightingBake(GeneratedFolder, LightingSettings.Lightmapper.UnityComputeGPU);
                AddSun();

                Camera omni = D05.CreateCamera(m_Omni.transform, CameraName, new Rect(1f / 3f, 0f, 1f / 3f, 1f), true);
                omni.cullingMask = 1 << OmniLayer;
                omni.nearClipPlane = Mathf.Max(0.01f, float.Parse(OmniNear, CultureInfo.InvariantCulture));
                omni.GetComponent<RadialCamera>().nearClip = L.ScalarField.FromString(OmniNear);
                // 基礎・照明の Scene はリアルタイムの影(シャドウマップ)も比べる。
                omni.GetUniversalAdditionalCameraData().renderShadows = true;
                LogicalTransform omniPose = omni.GetComponent<LogicalTransform>();
                omniPose.LocalPosition = V(0, CameraHeight, CameraZ);
                Quaternion pitch = Quaternion.Euler(CameraPitch, 0f, 0f);
                if (L.Quaternion.TryFromFloat4(pitch.x, pitch.y, pitch.z, pitch.w, out L.Quaternion logicalPitch)) omniPose.LocalRotation = logicalPitch;
                omniPose.SyncUnityTransform();

                var standardOwner = new GameObject(CameraName + " Standard");
                standardOwner.transform.SetParent(m_Standard, false);
                standardOwner.transform.localPosition = new Vector3(0f, (float)CameraHeight, (float)CameraZ);
                standardOwner.transform.localRotation = Quaternion.Euler(CameraPitch, 0f, 0f);
                Camera standard = standardOwner.AddComponent<Camera>();
                standard.clearFlags = CameraClearFlags.SolidColor;
                standard.backgroundColor = omni.backgroundColor;
                standard.fieldOfView = omni.fieldOfView;
                standard.rect = new Rect(0f, 0f, 1f / 3f, 1f);
                standard.nearClipPlane = StandardNear;
                standard.farClipPlane = StandardFar;
                standard.cullingMask = 1 << StandardLayer;
                standard.allowMSAA = false;
                UniversalAdditionalCameraData data = standard.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = false;
                data.antialiasing = AntialiasingMode.None;
                data.renderShadows = true;
                RenderingRegressionSceneBuilder.InstallVerificationPipeline(standard);
                standardOwner.AddComponent<OmniVerificationMirrorCamera>().Source = omni;
                // 対数への切り替えで RadialCamera を付けさせない(左は標準の Unity のまま)。
                standardOwner.AddComponent<RadialSwitchExcludedCamera>();

                var labels = new List<OmniVerificationSceneControls.ColumnLabel>
                {
                    new OmniVerificationSceneControls.ColumnLabel("左: 標準の Unity", "Left: standard Unity",
                        StandardAnchor(new Vector3(0f, -3f, 6f)), m_StandardNote.Japanese, m_StandardNote.English)
                        { camera = standard, width = 400f, placement = OmniVerificationSceneControls.PlacementColumnTop },
                    new OmniVerificationSceneControls.ColumnLabel("中: Omni(最新)", "Middle: Omni (newest)",
                        D05.CreateAnchor(m_Omni.transform, "Omni label", new Vector3(0f, -3f, 6f)), m_OmniNote.Japanese, m_OmniNote.English)
                        { camera = omni, width = 400f, placement = OmniVerificationSceneControls.PlacementColumnTop },
                };
                OmniReferenceColumn.Add(omni, m_Omni.transform, CameraName, new Rect(2f / 3f, 0f, 1f / 3f, 1f), labels, 400f,
                    ReferenceDetail.Japanese, ReferenceDetail.English);
                OmniReferenceColumn.ExcludeReferenceLayerFromOtherCameras();
                OmniVerificationSceneControls controls = omni.GetComponent<OmniVerificationSceneControls>();
                controls.ConfigureLabels(
                    "Omni の基礎を、標準の Unity と並べて見せます。左は標準の Unity(普通の Transform と Camera)、中は Omni(Logical と対数の描画)、右は正解の見本(CPU が double で描いた本物の見え方)。3 つの画面は同じ配置を同じ位置から映します。",
                    "Shows an Omni basic next to standard Unity. Left: standard Unity (plain Transforms and Camera). Middle: Omni (Logical and logarithmic rendering). Right: the reference drawn on the CPU in double precision. All three show the same layout from the same pose.",
                    labels.ToArray());
                controls.ConfigureRadialOffNote(
                    "中の列は、対数描画を OFF にすると、原点から遠い物(安全域 1 万 m の外)を描きません。対数描画を ON に戻してください。",
                    "With logarithmic rendering off, the middle column does not draw objects beyond the 10,000 m safe range. Turn logarithmic rendering back on.");
            }

            private void SetupLightingBake(string folder, LightingSettings.Lightmapper lightmapper)
            {
                string path = folder + "/" + m_Name + "_LightingSettings.lighting";
                LightingSettings settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(path);
                if (settings == null)
                {
                    settings = new LightingSettings { name = m_Name + " Lighting Settings" };
                    AssetDatabase.CreateAsset(settings, path);
                }
                settings.bakedGI = true;
                settings.realtimeGI = false;
                settings.lightmapper = lightmapper;
                settings.lightmapResolution = 16f;
                settings.lightmapPadding = 4;
                settings.directSampleCount = 32;
                settings.indirectSampleCount = 128;
                settings.environmentSampleCount = 64;
                settings.maxBounces = 2;
                settings.mixedBakeMode = MixedMode;
                EditorUtility.SetDirty(settings);
                Lightmapping.lightingSettings = settings;
            }

            private Transform StandardAnchor(Vector3 local)
            {
                var anchor = new GameObject("Standard label").transform;
                anchor.SetParent(m_Standard, false);
                anchor.localPosition = local;
                return anchor;
            }

            private static L.Vector3 V(double x, double y, double z) => new L.Vector3(S(x), S(y), S(z));

            private static L.Scalar S(double value) => D05.ParseScalar(value.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
