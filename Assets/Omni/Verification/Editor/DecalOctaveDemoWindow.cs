using System;
using System.Collections.Generic;
using System.Linq;
using Omni.BatchRendering;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// DecalDemoの投影比較と、別FloorUvDemoの床UV比較を分離するEditor専用UIです。
    /// 通常操作は既知の永続材質参照とSだけを変更し、製品Shader・材質・描画ループは変更しません。
    /// </summary>
    internal sealed class DecalOctaveDemoWindow : EditorWindow
    {
        private const string TerminalChoice = "Terminal と同じ Graph — 橙／青 16×16";
        private const string GenericChoice = "URP 標準 Graph — シアン／マゼンタ 64×64";
        private DropdownField palette;
        private Toggle logarithmic;
        private Label status;
        private Label materialInfo;
        private HelpBox comparisonHelp;
        private VisualElement controls;
        private RadialCamera radial;
        private DecalProjector projector;
        private const string CurrentFloorChoice = "現在の床 UV 補正";
        private const string HistoricalFloorChoice = "実旧式の床 UV 補間";
        private VisualElement floorControls;
        private DropdownField floorFormula;
        private Label floorStatus;
        private MeshRenderer floorTarget;

        [MenuItem("Window/Omni Development/Verification/Decal Octave Demo")]
        internal static void OpenWindow()
        {
            var window = GetWindow<DecalOctaveDemoWindow>();
            window.titleContent = new GUIContent("Decal Octave Demo");
            window.minSize = new Vector2(430f, 390f);
            window.Show();
        }

        private void OnEnable()
        {
            EditorSceneManager.sceneOpened += SceneOpened;
            EditorSceneManager.activeSceneChangedInEditMode += SceneChanged;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            Undo.undoRedoPerformed += Refresh;
            FunctionsShaderComparisonWindow.StateChanged += Refresh;
        }

        private void OnDisable()
        {
            EditorSceneManager.sceneOpened -= SceneOpened;
            EditorSceneManager.activeSceneChangedInEditMode -= SceneChanged;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            Undo.undoRedoPerformed -= Refresh;
            FunctionsShaderComparisonWindow.StateChanged -= Refresh;
        }

        private void OnFocus() => Refresh();

        private void SceneOpened(Scene scene, OpenSceneMode mode) => Refresh();
        private void SceneChanged(Scene before, Scene after) => Refresh();
        private void PlayModeChanged(PlayModeStateChange state) => Refresh();

        private void CreateGUI()
        {
            var root = new ScrollView();
            rootVisualElement.Clear();
            rootVisualElement.Add(root);
            root.style.paddingLeft = root.style.paddingRight = 12;
            root.style.paddingTop = root.style.paddingBottom = 12;
            root.Add(new HelpBox(
                "床は赤／緑、投影デカールは橙／青です。固定の枠を位置の目印にしてください。" +
                "OctaveStep を往復し、投影模様が枠や床に対して滑らないことを確認します。",
                HelpBoxMessageType.Info));
            root.Add(new Button(OpenDemo) { text = "検証シーンを開く（Terminal チェッカー）" });
            root.Add(new Button(Refresh) { text = "現在の設定を読み直す" });
            root.Add(new Button(() =>
            {
                try { ApplyMaterial(projector, true, true); Refresh(); }
                catch (Exception exception) { ShowFailure(exception); }
            }) { text = "投影模様を既定の Terminal 対応版へ戻す" });
            status = new Label();
            status.style.whiteSpace = WhiteSpace.Normal;
            root.Add(status);
            controls = new VisualElement();
            controls.style.marginTop = 10;
            root.Add(controls);
            palette = new DropdownField("投影模様", new List<string> { TerminalChoice, GenericChoice }, 0);
            palette.RegisterValueChangedCallback(_ => ChangeMaterial());
            controls.Add(palette);
            logarithmic = new Toggle("選択デカールの対数対応") { value = true };
            logarithmic.RegisterValueChangedCallback(_ => ChangeMaterial());
            controls.Add(logarithmic);
            var steps = new VisualElement();
            steps.style.flexDirection = FlexDirection.Row;
            foreach (float value in new[] { 1f, .1f, .01f })
            {
                float step = value;
                var button = new Button(() => ChangeStep(step)) { text = "S = " + step.ToString("0.##") };
                button.style.flexGrow = 1;
                steps.Add(button);
            }
            controls.Add(steps);
            comparisonHelp = new HelpBox(string.Empty, HelpBoxMessageType.Info);
            controls.Add(comparisonHelp);
            materialInfo = new Label();
            materialInfo.style.whiteSpace = WhiteSpace.Normal;
            controls.Add(materialInfo);
            root.Add(new HelpBox(
                "Edit Mode 専用。目視用DecalDemoの参照とOctaveStepだけを変更します（Undo可）。閉じてもScene設定は戻りません。" +
                "通常の切替は材質assetや自動テスト用Sceneを変更しません。未生成時の初回Openでは両検証Scene・生成材質を作成します。" +
                "Terminal本体・元Graphは変更しません。",
                HelpBoxMessageType.Info));
            AddFloorDemoControls(root);
            Refresh();
        }

        private void AddFloorDemoControls(VisualElement root)
        {
            var section = new VisualElement();
            section.style.marginTop = 18;
            root.Add(section);
            section.Add(new Label("別の診断：床 UV の実旧式と現在式"));
            section.Add(new HelpBox("投影デカールのON/OFFとは別の比較です。ProjectorはOFF、対数描画はONのまま。" +
                "同じ橙青の2三角形床で、実旧式の補間誤差を拡大して観察します。元Terminalメッシュそのものの再現ではありません。",
                HelpBoxMessageType.Info));
            section.Add(new Button(() =>
            {
                try { string message = LegacyFloorUvDemoBuilder.BuildScene(); Refresh(); floorStatus.text = message; }
                catch (Exception exception) { ShowFailure(exception); }
            }) { text = "床 UV デモを明示生成／再生成（開いている床デモは対象外）" });
            section.Add(new Button(OpenFloorDemo) { text = "床 UV デモを開く" });
            floorStatus = new Label { style = { whiteSpace = WhiteSpace.Normal } };
            section.Add(floorStatus);
            floorControls = new VisualElement();
            section.Add(floorControls);
            floorFormula = new DropdownField("床 UV の式", new List<string> { CurrentFloorChoice, HistoricalFloorChoice }, 0);
            floorFormula.RegisterValueChangedCallback(change =>
            {
                try { ApplyFloorMaterial(floorTarget, change.newValue == HistoricalFloorChoice); Refresh(); }
                catch (Exception exception) { Refresh(); ShowFailure(exception); }
            });
            floorControls.Add(floorFormula);
            var steps = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            foreach (float value in new[] { .01f, .1f, 1f })
            {
                float step = value;
                steps.Add(new Button(() => ChangeFloorStep(step)) { text = "S = " + step.ToString("0.##") });
            }
            floorControls.Add(steps);
            section.Add(new HelpBox("床は既存のBRG除外指定でNative/Legacyに固定します。全体のBRG設定は変更しません。" +
                "材質とmeshは永続assetなので、そのままScene保存できます。閉窓でも選択は戻りません。" +
                "現在式は枠に対して固定、旧式はS=.01→1→.01で移動と復帰を比較してください。", HelpBoxMessageType.Info));
        }

        private void OpenFloorDemo()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                    FunctionsShaderComparisonSession.HasActiveSession || FunctionsSingleShaderComparisonSession.HasActiveSession)
                    throw new InvalidOperationException("比較sessionを終了し、Edit Modeで開いてください。");
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(LegacyFloorUvDemoBuilder.ScenePath) == null)
                    throw new InvalidOperationException("先に『床UVデモを明示生成』を実行してください。");
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(LegacyFloorUvDemoBuilder.ScenePath, OpenSceneMode.Single);
                Refresh();
            }
            catch (Exception exception) { ShowFailure(exception); }
        }

        /// <summary>専用床Sceneの永続材質参照だけを切り替えます。Shader/Material assetの内容は変更しません。</summary>
        internal static void ApplyFloorMaterial(MeshRenderer target, bool historical)
        {
            ValidateFloorTarget(target);
            string path = historical ? LegacyFloorUvDemoBuilder.HistoricalMaterialPath : LegacyFloorUvDemoBuilder.CurrentMaterialPath;
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            string shaderPath = historical ? LegacyFloorUvDemoBuilder.ShaderPath : LegacyFloorUvDemoBuilder.SourceShaderPath;
            if (material == null || !EditorUtility.IsPersistent(material) || material.hideFlags != HideFlags.None ||
                AssetDatabase.GetAssetPath(material.shader) != shaderPath || ShaderUtil.ShaderHasError(material.shader))
                throw new InvalidOperationException("床デモの永続材質またはShaderが一致しません: " + path);
            if (target.sharedMaterial == material) return;
            Undo.RecordObject(target, "Floor UV demo: change interpolation formula");
            target.sharedMaterial = material;
            RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(target);
            EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        private static RadialCamera ValidateFloorTarget(MeshRenderer target)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                FunctionsShaderComparisonSession.HasActiveSession || FunctionsSingleShaderComparisonSession.HasActiveSession || target == null ||
                SceneManager.sceneCount != 1 || target.gameObject.scene != SceneManager.GetActiveScene() ||
                target.gameObject.scene.path != LegacyFloorUvDemoBuilder.ScenePath || target.name != DecalVerificationSceneBuilder.ReceiverName)
                throw new InvalidOperationException("安定したEdit ModeのFloorUvDemo単独Sceneだけが対象です。");
            var exclusion = target.GetComponent<RadialSceneBatchRendererExclusion>();
            if (exclusion == null || !exclusion.enabled || target.forceRenderingOff ||
                !target.TryGetComponent(out MeshFilter filter) || AssetDatabase.GetAssetPath(filter.sharedMesh) != LegacyFloorUvDemoBuilder.MeshPath)
                throw new InvalidOperationException("床のNative/Legacy固定または永続quad契約が一致しません。");
            if (target.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)).Any(item => item.enabled))
                throw new InvalidOperationException("床UV比較ではProjectorをすべてOFFにしてください。");
            RadialCamera camera = LegacyFloorUvDemoBuilder.FindDemoComponent<RadialCamera>(target.gameObject.scene, DecalVerificationSceneBuilder.CameraName);
            if (!HasComparisonPrerequisites(camera)) throw new InvalidOperationException("床UV比較はSmoothLinearLog・全体対数ONが必要です。");
            return camera;
        }

        private void ChangeFloorStep(float step)
        {
            try
            {
                RadialCamera camera = ValidateFloorTarget(floorTarget);
                Undo.RecordObject(camera, "Floor UV demo: change OctaveStep");
                camera.octaveStep = step;
                EditorSceneManager.MarkSceneDirty(camera.gameObject.scene);
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                Refresh();
            }
            catch (Exception exception) { ShowFailure(exception); }
        }

        private void RefreshFloorDemo()
        {
            if (floorControls == null) return;
            floorControls.SetEnabled(false);
            floorTarget = null;
            Scene scene = SceneManager.GetSceneByPath(LegacyFloorUvDemoBuilder.ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                floorStatus.text = "FloorUvDemoを開いてください。既存の投影デモにはこの操作を適用しません。";
                return;
            }
            try
            {
                floorTarget = LegacyFloorUvDemoBuilder.FindDemoComponent<MeshRenderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                RadialCamera camera = ValidateFloorTarget(floorTarget);
                string path = AssetDatabase.GetAssetPath(floorTarget.sharedMaterial);
                bool old = path == LegacyFloorUvDemoBuilder.HistoricalMaterialPath;
                if (!old && path != LegacyFloorUvDemoBuilder.CurrentMaterialPath)
                    throw new InvalidOperationException("未知の床材質です。現在式/旧式として判定しません。");
                string shaderPath = old ? LegacyFloorUvDemoBuilder.ShaderPath : LegacyFloorUvDemoBuilder.SourceShaderPath;
                if (!EditorUtility.IsPersistent(floorTarget.sharedMaterial) || floorTarget.sharedMaterial.hideFlags != HideFlags.None ||
                    AssetDatabase.GetAssetPath(floorTarget.sharedMaterial.shader) != shaderPath || ShaderUtil.ShaderHasError(floorTarget.sharedMaterial.shader))
                    throw new InvalidOperationException("材質のShaderが検証契約と異なります。現在式/旧式として判定しません。");
                floorFormula.SetValueWithoutNotify(old ? HistoricalFloorChoice : CurrentFloorChoice);
                floorControls.SetEnabled(true);
                floorStatus.text = (old ? HistoricalFloorChoice : CurrentFloorChoice) + " / S=" + camera.octaveStep.ToString("G6") +
                    "\n床: Native/Legacy固定、Projector OFF、全体対数ON\nMaterial: " + path;
            }
            catch (Exception exception) { floorStatus.text = exception.Message; }
        }

        private void OpenDemo()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                    throw new InvalidOperationException("Play中・コンパイル中は開けません。");
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DecalVerificationSceneBuilder.DemoScenePath) == null ||
                    AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.TerminalCheckerRadialMaterialPath) == null)
                    DecalVerificationSceneBuilder.Build();
                EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.DemoScenePath, OpenSceneMode.Single);
                Refresh();
                ApplyMaterial(projector, terminal: true, useLogarithmic: true);
                Refresh();
            }
            catch (Exception exception) { ShowFailure(exception); }
        }

        private void ChangeMaterial()
        {
            try
            {
                ApplyMaterial(projector, palette.value == TerminalChoice, logarithmic.value);
                Refresh();
            }
            catch (Exception exception) { Refresh(); ShowFailure(exception); }
        }

        /// <summary>目視demoのProjectorだけを明示選択された既知材質へ変更します。材質assetは書き換えません。</summary>
        internal static void ApplyMaterial(DecalProjector target, bool terminal, bool useLogarithmic)
        {
            ValidateTarget(target);
            string sourcePath = terminal ? DecalVerificationSceneBuilder.TerminalCheckerMaterialPath
                : DecalVerificationSceneBuilder.CheckerMaterialPath;
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            if (source == null) throw new InvalidOperationException("検証元材質がありません。Build Decal Verification を実行してください。");
            string path = useLogarithmic ? RadialMaterialConverter.GetOmniMaterialOutputPath(source) : sourcePath;
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null || material.shader == null || ShaderUtil.ShaderHasError(material.shader))
                throw new InvalidOperationException("検証材質の未生成またはShaderエラー: " + path);
            if (useLogarithmic && material.shader == source.shader)
                throw new InvalidOperationException("対数対応版と元Shaderが同じため比較を中止しました。");
            if (target.material == material) return;
            Undo.RecordObject(target, "Decal demo: change projection shader");
            target.material = material;
            EditorUtility.SetDirty(target);
            EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
            SceneView.RepaintAll();
            EditorApplication.QueuePlayerLoopUpdate();
        }

        private static void ValidateTarget(DecalProjector target)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                target == null || target.gameObject.scene.path != DecalVerificationSceneBuilder.DemoScenePath ||
                target.name != DecalVerificationSceneBuilder.ProjectorName)
                throw new InvalidOperationException("安定したEdit ModeのFunctions/DecalDemo検証Projectorだけが対象です。");
            RadialCamera[] cameras = target.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<RadialCamera>(true))
                .Where(item => item.name == DecalVerificationSceneBuilder.CameraName).ToArray();
            if (cameras.Length != 1 || !HasComparisonPrerequisites(cameras[0]))
                throw new InvalidOperationException("比較には有効なSmoothLinearLog Cameraと全機能ONが必要です。共通Functions比較を終了するか全体・個別をONへ戻してください。");
        }

        private static bool HasComparisonPrerequisites(RadialCamera camera) => camera != null && camera.isActiveAndEnabled &&
            camera.mode == RadialMode.SmoothLinearLog && RadialGlobalRenderSystem.WarpEnabled &&
            (Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled") == 0 ||
             (Shader.GetGlobalInteger("_OmniRadialDiagnosticMask") & (int)RenderingRegressionFeature.All) == (int)RenderingRegressionFeature.All);

        private void ChangeStep(float step)
        {
            try
            {
                ValidateTarget(projector);
                if (radial == null || radial.gameObject.scene != projector.gameObject.scene)
                    throw new InvalidOperationException("同じ検証SceneのRadialCameraがありません。");
                Undo.RecordObject(radial, "Decal demo: change OctaveStep");
                radial.octaveStep = step;
                EditorUtility.SetDirty(radial);
                EditorSceneManager.MarkSceneDirty(radial.gameObject.scene);
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                Refresh();
            }
            catch (Exception exception) { ShowFailure(exception); }
        }

        private void Refresh()
        {
            if (controls == null) return;
            RefreshFloorDemo();
            Scene scene = SceneManager.GetSceneByPath(DecalVerificationSceneBuilder.DemoScenePath);
            bool ready = scene.IsValid() && scene.isLoaded && !EditorApplication.isPlayingOrWillChangePlaymode &&
                !EditorApplication.isCompiling;
            DecalProjector[] projectors = ready ? scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true))
                .Where(item => item.name == DecalVerificationSceneBuilder.ProjectorName).ToArray() : Array.Empty<DecalProjector>();
            RadialCamera[] cameras = ready ? scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RadialCamera>(true))
                .Where(item => item.name == DecalVerificationSceneBuilder.CameraName).ToArray() : Array.Empty<RadialCamera>();
            projector = projectors.Length == 1 ? projectors[0] : null;
            radial = cameras.Length == 1 ? cameras[0] : null;
            ready &= projector != null && radial != null;
            controls.SetEnabled(ready);
            status.text = ready ? "現在の OctaveStep: " + radial.octaveStep.ToString("G6")
                : "Functions/DecalDemo の目視シーンをEdit Modeで開いてください。";
            if (!ready) return;
            bool prerequisites = HasComparisonPrerequisites(radial);
            status.text += "\n全体の対数描画: " + (RadialGlobalRenderSystem.WarpEnabled ? "ON" : "OFF") +
                " / 診断mask: " + (Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled") == 0 ? "未使用" :
                    Shader.GetGlobalInteger("_OmniRadialDiagnosticMask").ToString());
            if (!prerequisites)
            {
                controls.SetEnabled(false);
                status.text += "\n前提外: カメラ/全体/機能別設定が通常状態ではありません。共通比較を終了してから確認してください。";
                comparisonHelp.text = "現在は『デカールだけの対応ON/OFF』比較として判定できません。";
                comparisonHelp.messageType = HelpBoxMessageType.Warning;
                return;
            }
            string path = AssetDatabase.GetAssetPath(projector.material);
            Material generic = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.CheckerMaterialPath);
            string genericRadialPath = generic != null ? RadialMaterialConverter.GetOmniMaterialOutputPath(generic) : null;
            bool known = path == DecalVerificationSceneBuilder.TerminalCheckerMaterialPath ||
                path == DecalVerificationSceneBuilder.TerminalCheckerRadialMaterialPath ||
                path == DecalVerificationSceneBuilder.CheckerMaterialPath ||
                (!string.IsNullOrEmpty(genericRadialPath) && path == genericRadialPath);
            if (!known)
            {
                controls.SetEnabled(false);
                status.text += "\n未知または欠損した材質です。既定のTerminal対応版へ戻すボタンで初期化できます。";
                comparisonHelp.text = "対応状態は不明です。対数ON/OFFの合否を判定しません。";
                materialInfo.text = "Material: " + path;
                return;
            }
            bool terminal = path == DecalVerificationSceneBuilder.TerminalCheckerMaterialPath ||
                path == DecalVerificationSceneBuilder.TerminalCheckerRadialMaterialPath;
            palette.SetValueWithoutNotify(terminal ? TerminalChoice : GenericChoice);
            bool original = path == DecalVerificationSceneBuilder.TerminalCheckerMaterialPath ||
                path == DecalVerificationSceneBuilder.CheckerMaterialPath;
            logarithmic.SetValueWithoutNotify(!original);
            comparisonHelp.text = original
                ? "対数対応OFF: 未変換の元Shaderによる意図的な負例です。対数深度を通常深度として扱うため、模様の滑り・大きさや表示範囲の変化が起こり得ます。旧バグの完全復元とは異なります。"
                : "対数対応ON: 通常の変換器から生成したShaderです。固定枠に対して模様が滑らないことを比較します。";
            comparisonHelp.messageType = original ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info;
            materialInfo.text = "Material: " + path + "\nShader: " +
                (projector.material != null ? AssetDatabase.GetAssetPath(projector.material.shader) : "(missing)");
        }

        private void ShowFailure(Exception exception)
        {
            if (status != null) status.text = exception.Message;
            Debug.LogWarning("[Decal Octave Demo] " + exception.Message);
        }
    }
}
