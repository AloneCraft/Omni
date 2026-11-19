using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>単独で開ける軸シーンを、共有 Prefab から作ります。</summary>
    public static class ComparisonAxisAuthoring
    {
        private static readonly string s_Definitions = OmniProductPaths.Combine("Verification/Generated/AxisTests");
        private static readonly string s_Examples = OmniProductPaths.Combine("Verification/Examples");

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Build Comparison Axis Scenes")]
#endif
        private static void BuildMenu() => Debug.Log(Build());

        /// <summary>既定の軸を生成します。存在する軸資産・シーンは編集対象として保持します。</summary>
        public static string Build()
        {
            DistanceComparisonSceneBuilder.RequireCleanEditMode();
            if (OmniProductPaths.IsPackage) throw new InvalidOperationException("Omni の開発プロジェクトで軸シーンを生成してください。");
            Scene previous = SceneManager.GetActiveScene();
            ComparisonAxisFixture.EnsureAssets();
            try
            {
                var camera = EnsureDefinition("cameras", "比較カメラ", 0, "", "all",
                    new ComparisonAxisValue("all", "標準・対数・CPU", ""));
                var distance = EnsureDefinition("distance", "距離", 1, "distance", "middle",
                    Levels("0.001", "0.1", "10", "1000", "100000", "超近", "極近", "中", "極遠", "超遠"));
                var size = EnsureDefinition("size", "サイズ", 2, "size", "middle",
                    Levels("0.00025", "0.025", "1", "250", "25000", "超小", "極小", "中", "極大", "超大"));
                var length = EnsureDefinition("length", "長さ", 3, "length", "middle",
                    Levels("0.00025", "0.025", "1", "250", "25000", "超短", "極短", "中", "極長", "超長"));
                var feature = EnsureDefinition("feature", "描画機能", 4, "feature", "normal",
                    new ComparisonAxisValue("normal", "通常", "normal"),
                    new ComparisonAxisValue("shadow", "ShadowCaster", "shadow"),
                    new ComparisonAxisValue("decal", "Decal", "decal"),
                    new ComparisonAxisValue("apv", "APV（ベイク済みの固定条件）", "apv"));
                var shadow = EnsureDefinition("shadow-method", "シャドウ方式", 5, "shadow-method", "default",
                    new ComparisonAxisValue("default", "描画機能の既定", "default"),
                    new ComparisonAxisValue("cascade", "URP カスケード", "cascade"),
                    new ComparisonAxisValue("virtual", "仮想シャドウマップ", "virtual"));
                var shadowApplicator = ComparisonAxisShadowApplicator.EnsureAsset(s_Definitions);
                if (shadow.Applicator != shadowApplicator)
                {
                    shadow.SetApplicator(shadowApplicator);
                    EditorUtility.SetDirty(shadow);
                    AssetDatabase.SaveAssetIfDirty(shadow);
                }
                var motion = EnsureDefinition("motion", "動き", 6, "motion", "static",
                    new ComparisonAxisValue("static", "静止", "static"),
                    new ComparisonAxisValue("translate", "横に往復", "translate"));
                var motionApplicator = ComparisonAxisMotionApplicator.EnsureAsset(s_Definitions);
                if (motion.Applicator != motionApplicator)
                {
                    motion.SetApplicator(motionApplicator);
                    EditorUtility.SetDirty(motion);
                    AssetDatabase.SaveAssetIfDirty(motion);
                }
                var placement = EnsureDefinition("placement", "横方向の配置", 7, "placement", "center",
                    new ComparisonAxisValue("center", "中央", "0"),
                    new ComparisonAxisValue("left", "左へ（距離の1.5%）", "-0.015"),
                    new ComparisonAxisValue("right", "右へ（距離の1.5%）", "0.015"));
                var placementApplicator = ComparisonAxisPlacementApplicator.EnsureAsset(s_Definitions);
                if (placement.Applicator != placementApplicator)
                {
                    placement.SetApplicator(placementApplicator);
                    EditorUtility.SetDirty(placement);
                    AssetDatabase.SaveAssetIfDirty(placement);
                }
                EnsureScene(camera, "Axes_Cameras", Single(distance, "middle"));
                EnsureScene(distance, "Axes_Distance", Single(distance, "high"));
                EnsureScene(size, "Axes_Size", Single(size, "low"));
                EnsureScene(length, "Axes_Length", Single(length, "middle"));
                EnsureScene(feature, "Axes_RenderingFeature", Single(feature, "shadow"));
                EnsureScene(shadow, "Axes_ShadowMethod", Single(shadow, "virtual"));
                EnsureScene(motion, "Axes_Motion", Single(motion, "translate"));
                EnsureScene(placement, "Axes_Placement", Single(placement, "right"));
                return string.Join("\n", new[] { camera, distance, size, length, feature, shadow, motion, placement }
                    .Select(axis => AssetDatabase.GetAssetPath(axis.DemoScene)));
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            }
        }

        private static ComparisonAxisDefinition EnsureDefinition(string id, string title, int order, string parameter,
            string defaultValue, params ComparisonAxisValue[] values)
        {
            string path = s_Definitions + "/" + id + ".asset";
            var axis = AssetDatabase.LoadAssetAtPath<ComparisonAxisDefinition>(path);
            if (axis != null) return axis;
            axis = ScriptableObject.CreateInstance<ComparisonAxisDefinition>();
            axis.SetDefinition(id, title, order, parameter, defaultValue, values);
            AssetDatabase.CreateAsset(axis, path);
            return axis;
        }

        private static ComparisonAxisValue[] Levels(string first, string second, string third, string fourth, string fifth, params string[] labels)
        {
            string[] ids = { "lowest", "low", "middle", "high", "highest" };
            string[] raw = { first, second, third, fourth, fifth };
            return ids.Select((id, index) => new ComparisonAxisValue(id, $"{labels[index]}（{raw[index]} m）",
                raw[index], index == 0 || index == 4)).ToArray();
        }

        private static ComparisonAxisCase Single(ComparisonAxisDefinition axis, string value) =>
            ComparisonAxisPlan.Create(new Dictionary<string, string[]> { [axis.Id] = new[] { value } },
                ComparisonGenerationMode.Single, 0, 1).Cases.Single();

        private static void EnsureScene(ComparisonAxisDefinition axis, string name, ComparisonAxisCase example)
        {
            string path = s_Examples + "/" + name + ".unity";
            if (axis.DemoScene != null)
            {
                if (AssetDatabase.GetAssetPath(axis.DemoScene) == path) EnsureSavedViewpoint(path);
                return;
            }
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
            {
                example.Description = axis.Title + "  " + example.Description;
                SaveAxisScene(path, example);
            }
            else EnsureSavedViewpoint(path);
            axis.SetDemo(AssetDatabase.LoadAssetAtPath<SceneAsset>(path));
            EditorUtility.SetDirty(axis);
            AssetDatabase.SaveAssetIfDirty(axis);
        }

        private static void SaveAxisScene(string path, ComparisonAxisCase example)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                OmniComparisonSample sample = ComparisonAxisRunner.Populate(scene, example);
                if (sample.InitialViewpoint == null)
                    throw new InvalidOperationException("初期視点を作成できませんでした。 " + path);
                if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("軸シーンを保存できません: " + path);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Build APV Comparison Axis Scene")]
#endif
        private static void BuildApvMenu() => Debug.Log(BuildApv());

        /// <summary>焼成済みの元シーンを依存として使う APV 軸シーンを生成します。</summary>
        public static string BuildApv()
        {
            DistanceComparisonSceneBuilder.RequireCleanEditMode();
            if (!ComparisonAxisApvFixture.IsAvailable)
                throw new InvalidOperationException("APV の焼成済み開発シーンが見つかりません。");
            ComparisonAxisApvFixture.EnsureAssets();
            Scene previous = SceneManager.GetActiveScene();
            try
            {
                string path = ComparisonAxisApvFixture.DemoScenePath;
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                {
                    LongTriangleDepthVerificationSceneBuilder.EnsureFolder(OmniComparisonSceneLoader.DevelopmentExamplesDirectory);
                    SaveAxisScene(path, ApvCase());
                }
                else EnsureSavedViewpoint(path, upgradeApv: true);
                return path;
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            }
        }

        /// <summary>APV の固定条件と実際の描画データを測定します。</summary>
        public static void RunApv(Action<string> completed, Action<Exception> failed) =>
            ComparisonAxisRunner.Run(new[] { ApvCase() }, null, completed, failed);

        public static void RunApvPlacement(Action<string> completed, Action<Exception> failed)
        {
            var plan = ComparisonAxisPlan.Create(new Dictionary<string, string[]>
            {
                ["feature"] = new[] { "normal", "apv" },
                ["placement"] = new[] { "left", "center", "right" }
            }, ComparisonGenerationMode.Pairwise, 0, 1);
            if (plan.Required != 6 || plan.Covered != 6)
                throw new InvalidOperationException("通常と APV の配置を3条件ずつ生成できませんでした。");
            ComparisonAxisRunner.Run(plan.Cases, null, completed, failed, plan);
        }

        private static ComparisonAxisCase ApvCase()
        {
            ComparisonAxisDefinition feature = ComparisonAxisDefinition.Discover().Single(axis => axis.Parameter == "feature");
            return Single(feature, "apv");
        }

        private static void EnsureSavedViewpoint(string path, bool upgradeApv = false)
        {
            Scene scene = SceneManager.GetSceneByPath(path);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var sample = scene.GetRootGameObjects().Select(root => root.GetComponent<OmniComparisonSample>())
                    .SingleOrDefault(component => component != null);
                if (sample == null) throw new InvalidOperationException("比較設定のルートが見つかりません。 " + path);
                bool needsViewpoint = sample.InitialViewpoint == null;
                if ((needsViewpoint || upgradeApv) && scene.isDirty)
                    throw new InvalidOperationException("未保存の変更がある比較シーンは更新できません。 " + path);
                if (needsViewpoint)
                {
                    // 初回生成の確認をキャンセルした場合に残った視点だけを補います。
                    Transform viewpoint = sample.transform.Find("Initial Viewpoint");
                    if (viewpoint == null) throw new InvalidOperationException("軸の初期視点が見つかりません。 " + path);
                    if (!sample.TryGetComponent<Omni.Logical.Transform>(out _))
                        sample.gameObject.AddComponent<Omni.Logical.Transform>();
                    if (!viewpoint.TryGetComponent(out Omni.Logical.Transform logical))
                        logical = viewpoint.gameObject.AddComponent<Omni.Logical.Transform>();
                    sample.SetInitialViewpoint(logical);
                }
                bool upgraded = upgradeApv && ComparisonAxisApvFixture.UpgradeSavedReference(sample);
                if (!needsViewpoint && !upgraded) return;
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("APV 比較シーンを保存できません。 " + path);
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
            }
        }

        /// <summary>実カメラを使い、通常・標準範囲外・影・デカールの代表ケースを実行します。</summary>
        public static void RunSmoke(Action<string> completed, Action<Exception> failed)
        {
            ComparisonAxisDefinition[] axes = ComparisonAxisDefinition.Discover();
            ComparisonAxisDefinition distance = axes.Single(axis => axis.Parameter == "distance");
            ComparisonAxisDefinition feature = axes.Single(axis => axis.Parameter == "feature");
            ComparisonAxisCase[] cases =
            {
                Single(distance, "middle"), Single(distance, "lowest"), Single(distance, "highest"),
                Single(feature, "shadow"), Single(feature, "decal")
            };
            ComparisonAxisRunner.Run(cases, null, completed, failed);
        }

        /// <summary>組み合わせと実描画の双方を同じ初期軸で確認します。</summary>
        public static void RunPairwise(Action<string> completed, Action<Exception> failed)
        {
            var values = ComparisonAxisDefinition.Discover().Where(axis => !axis.IsObserver)
                .ToDictionary(axis => axis.Id, axis => axis.Values.Select(value => value.Id).ToArray());
            ComparisonAxisPlan plan = ComparisonAxisPlan.Create(values, ComparisonGenerationMode.Pairwise, 0, 1);
            ComparisonAxisRunner.Run(plan.Cases, null, completed, failed, plan);
        }

        /// <summary>同じ対象に5軸を適用し、有効な3因子または4因子の組を実描画で検査します。</summary>
        public static void RunHigherOrder(bool fourWay, Action<string> completed, Action<Exception> failed)
        {
            var values = new Dictionary<string, string[]>
            {
                ["distance"] = new[] { "low", "middle" },
                ["feature"] = new[] { "normal", "shadow" },
                ["shadow-method"] = new[] { "default", "cascade" },
                ["motion"] = new[] { "static", "translate" },
                ["placement"] = new[] { "center", "right" }
            };
            var mode = fourWay ? ComparisonGenerationMode.FourWay : ComparisonGenerationMode.ThreeWay;
            ComparisonAxisPlan plan = ComparisonAxisPlan.Create(values, mode, 0, 1);
            ComparisonAxisRunner.Run(plan.Cases, null, completed, failed, plan);
        }

        /// <summary>影方式を距離と長さに組み合わせ、1ケースずつ同じ3列で撮影します。</summary>
        public static void RunShadowMethod(Action<string> completed, Action<Exception> failed)
        {
            var values = new Dictionary<string, string[]>
            {
                ["shadow-method"] = new[] { "cascade", "virtual" },
                ["distance"] = new[] { "middle" },
                ["length"] = new[] { "middle" }
            };
            ComparisonAxisPlan plan = ComparisonAxisPlan.Create(values, ComparisonGenerationMode.Pairwise, 0, 1);
            ComparisonAxisRunner.Run(plan.Cases, null, completed, failed, plan);
        }

        public static void RunMotion(Action<string> completed, Action<Exception> failed)
        {
            var values = new Dictionary<string, string[]>
            {
                ["motion"] = new[] { "translate" },
                ["distance"] = new[] { "lowest", "middle", "highest" }
            };
            ComparisonAxisPlan plan = ComparisonAxisPlan.Create(values, ComparisonGenerationMode.Pairwise, 0, 1);
            ComparisonAxisRunner.Run(plan.Cases, null, completed, failed, plan);
        }

        public static void RunFeatureMotion(string feature, Action<string> completed, Action<Exception> failed)
        {
            var values = new Dictionary<string, string[]>
            {
                ["feature"] = new[] { feature },
                ["motion"] = new[] { "translate" }
            };
            if (feature == "shadow")
                values["shadow-method"] = new[] { "cascade", "virtual" };
            ComparisonAxisPlan plan = ComparisonAxisPlan.Create(values, ComparisonGenerationMode.Pairwise, 0, 1);
            ComparisonAxisRunner.Run(plan.Cases, null, completed, failed, plan);
        }

        /// <summary>結果 JSON に保存した値で失敗ケースだけを再現します。</summary>
        public static void RunFailures(string resultsPath, Action<string> completed, Action<Exception> failed)
            => ComparisonAxisRunner.RunRecorded(resultsPath, true, null, completed, failed);

        /// <summary>結果 JSON の全ケースを記録順に実行します。</summary>
        public static void RunReplay(string resultsPath, Action<string> completed, Action<Exception> failed)
            => ComparisonAxisRunner.RunRecorded(resultsPath, false, null, completed, failed);

        /// <summary>保存済みの比較ケース全体の結果を、外部ランナー用に読みます。</summary>
        public static OmniObservationOutcome ReadOutcome(string path) => ComparisonAxisRunner.ReadOutcome(path);

        /// <summary>GPU が有効な Unity の -executeMethod から、保存済みのケースまたは代表ケースを実行します。</summary>
        public static void RunBatch()
        {
            try
            {
                void Completed(string path)
                {
                    Debug.Log(path);
                    EditorApplication.Exit((int)ReadOutcome(path));
                }
                void Failed(Exception error)
                {
                    Debug.LogException(error);
                    EditorApplication.Exit(1);
                }
                string[] args = Environment.GetCommandLineArgs();
                int option = Array.IndexOf(args, "-omniComparisonResults");
                int replay = Array.IndexOf(args, "-omniComparisonReplay");
                if (option >= 0 && replay >= 0)
                    throw new ArgumentException("失敗ケースの再実行と全ケースの再実行は同時に指定できません。");
                if (option < 0 && replay < 0) RunSmoke(Completed, Failed);
                else
                {
                    int index = Math.Max(option, replay);
                    if (index + 1 >= args.Length) throw new ArgumentException(args[index] + " に結果 JSON を指定してください。");
                    if (replay >= 0) RunReplay(args[index + 1], Completed, Failed);
                    else RunFailures(args[index + 1], Completed, Failed);
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
