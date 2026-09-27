using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Functions 以下の Depth / Isolation / Lighting 等を、既存の対数描画スイッチで比較します。
    /// Editor 専用の明示操作だけで動作し、Player用コンポーネントや毎フレーム処理を追加しません。
    /// </summary>
    internal sealed class FunctionsShaderComparisonWindow : EditorWindow
    {
        private const string SceneRoot = "Assets/Omni/Verification/Functions/";
        private FunctionsShaderComparisonSession session;
        private FunctionsSingleShaderComparisonSession shaderSession;
        // 閉窓時の復元失敗は次の窓へ引継ぐ。他ツールが所有するsessionは取得しません。
        private static FunctionsShaderComparisonSession recoverySession;
        private static FunctionsSingleShaderComparisonSession recoveryShaderSession;
        private DropdownField scopeChoice;
        private DropdownField shaderChoice;
        private HelpBox shaderDetails;
        private IReadOnlyList<FunctionsSingleShaderComparisonSession.ShaderChoice> shaders =
            Array.Empty<FunctionsSingleShaderComparisonSession.ShaderChoice>();
        private DropdownField sceneChoice;
        private Label state;
        private HelpBox feedback;
        private VisualElement comparisonControls;
        private VisualElement featureControls;
        private Toggle logarithmic;
        private Button start;
        private Button stop;
        private readonly Dictionary<RenderingRegressionFeature, Toggle> featureToggles = new();
        internal static event Action StateChanged;

        [MenuItem("Tools/Omni/Verification/Functions Shader Comparison")]
        private static void OpenWindow()
        {
            var window = GetWindow<FunctionsShaderComparisonWindow>();
            window.titleContent = new GUIContent("Functions Shader Comparison");
            window.minSize = new Vector2(480f, 430f);
            window.Show();
        }

        private void OnEnable()
        {
            if (recoverySession?.IsActive == true) session = recoverySession;
            if (recoveryShaderSession?.IsActive == true) shaderSession = recoveryShaderSession;
            recoverySession = null;
            recoveryShaderSession = null;
            EditorSceneManager.sceneClosing += SceneClosing;
            EditorSceneManager.activeSceneChangedInEditMode += SceneChanged;
            EditorSceneManager.sceneOpened += SceneOpened;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += EndComparison;
            EditorApplication.quitting += EndComparison;
        }

        private void OnDisable()
        {
            try { EndComparison(); }
            finally
            {
                if (session?.IsActive == true) recoverySession = session;
                if (shaderSession?.IsActive == true) recoveryShaderSession = shaderSession;
                EditorSceneManager.sceneClosing -= SceneClosing;
                EditorSceneManager.activeSceneChangedInEditMode -= SceneChanged;
                EditorSceneManager.sceneOpened -= SceneOpened;
                EditorApplication.playModeStateChanged -= PlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload -= EndComparison;
                EditorApplication.quitting -= EndComparison;
            }
        }

        private void OnFocus() => Refresh();

        private void SceneClosing(Scene scene, bool removingScene) => EndComparison();
        private void SceneChanged(Scene before, Scene after) { EndComparison(); Refresh(); }
        private void SceneOpened(Scene scene, OpenSceneMode mode) { EndComparison(); Refresh(); }
        private void PlayModeChanged(PlayModeStateChange change) { EndComparison(); Refresh(); }

        private void CreateGUI()
        {
            var root = new ScrollView();
            root.style.paddingLeft = root.style.paddingRight = 12;
            root.style.paddingTop = root.style.paddingBottom = 12;
            rootVisualElement.Clear();
            rootVisualElement.Add(root);
            root.Add(new HelpBox(
                "Functions の検証Sceneを1つ開き、Scene全体、または選択したShaderだけの対数対応を比較します。" +
                "単独ShaderのOFFは、対応する元Shaderへ一時的に差し替える負例です。",
                HelpBoxMessageType.Info));
            List<string> choices = AssetDatabase.FindAssets("t:Scene", new[] { SceneRoot.TrimEnd('/') })
                .Select(AssetDatabase.GUIDToAssetPath).Where(path => path.StartsWith(SceneRoot, StringComparison.Ordinal))
                .Select(path => path.Substring(SceneRoot.Length)).OrderBy(path => path).ToList();
            if (choices.Count == 0) choices.Add("(検証Sceneがありません)");
            sceneChoice = new DropdownField("検証Scene", choices, 0);
            root.Add(sceneChoice);
            root.Add(new Button(OpenSelectedScene) { text = "選択した検証Sceneを開く" });
            root.Add(new Button(Refresh) { text = "現在の状態を読み直す" });
            scopeChoice = new DropdownField("比較する範囲", new List<string> { "Scene全体", "選択Shaderのみ" }, shaderSession != null ? 1 : 0);
            scopeChoice.RegisterValueChangedCallback(_ => Refresh());
            root.Add(scopeChoice);
            shaderChoice = new DropdownField("対象Shader");
            shaderChoice.RegisterValueChangedCallback(_ => RefreshShaderDetails());
            root.Add(shaderChoice);
            shaderDetails = new HelpBox("", HelpBoxMessageType.Info);
            root.Add(shaderDetails);
            state = new Label();
            state.style.whiteSpace = WhiteSpace.Normal;
            state.style.marginTop = 8;
            root.Add(state);
            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            start = new Button(StartComparison) { text = "比較を開始" };
            stop = new Button(EndComparison) { text = "比較を終了・元に戻す" };
            start.style.flexGrow = stop.style.flexGrow = 1;
            actions.Add(start);
            actions.Add(stop);
            root.Add(actions);
            comparisonControls = new VisualElement();
            root.Add(comparisonControls);
            logarithmic = new Toggle("Scene全体の対数描画 ON") { value = true };
            logarithmic.RegisterValueChangedCallback(evt => Change(() =>
            {
                if (shaderSession != null) shaderSession.SetLogarithmic(evt.newValue);
                else session.SetLogarithmic(evt.newValue);
            }));
            comparisonControls.Add(logarithmic);
            featureControls = new VisualElement();
            comparisonControls.Add(featureControls);
            featureControls.Add(new Label("機能別の負例（全対応Shaderに作用）"));
            featureToggles.Clear();
            foreach (RenderingRegressionFeature feature in Enum.GetValues(typeof(RenderingRegressionFeature)))
            {
                int bit = (int)feature;
                if (bit <= 0 || (bit & (bit - 1)) != 0 ||
                    (FunctionsShaderComparisonSession.SupportedFeatures & feature) == 0) continue;
                RenderingRegressionFeature captured = feature;
                var toggle = new Toggle(FeatureLabel(feature)) { value = true };
                toggle.RegisterValueChangedCallback(evt => Change(() => session.SetFeature(captured, evt.newValue)));
                featureToggles.Add(feature, toggle);
                featureControls.Add(toggle);
            }
            root.Add(new HelpBox(
                "機能別OFFは意図的に一部の座標契約を外す負例です。正常なUnity標準描画や性能測定の代用ではありません。" +
                "Lightingの個別補正など未接続の診断bitは表示しません。Lighting Sceneも上の全体ON/OFFで比較できます。",
                HelpBoxMessageType.Warning));
            root.Add(new HelpBox(
                "このUIはEditor専用です。Runtime/HLSLや共有材質assetは変更しません。" +
                "単独OFF中のMeshRendererは既存のBRG除外機構で通常Rendererへ一時移行します（Renderer内の他slotも同じ描画経路）。" +
                "比較終了・Scene切替・Play移行・Reload・ウィンドウ終了で復元し、単独比較は保存前にも復元します。",
                HelpBoxMessageType.Info));
            feedback = new HelpBox("待機中。比較開始前の描画設定を保持します。", HelpBoxMessageType.Info);
            root.Add(feedback);
            Refresh();
        }

        private static string FeatureLabel(RenderingRegressionFeature feature) => feature switch
        {
            RenderingRegressionFeature.Geometry => "頂点の対数変換",
            RenderingRegressionFeature.DepthWrite => "対数深度の書込み",
            RenderingRegressionFeature.DecalProjector => "Decal Projector の深度復元",
            RenderingRegressionFeature.MotionVectors => "MotionVectors の対数補正",
            RenderingRegressionFeature.VfxMotionVectors => "VFX MotionVectors の対数補正",
            _ => feature.ToString()
        };

        private void OpenSelectedScene()
        {
            // 終了時のRefreshは現在Sceneを表示するため、ユーザーが選んだ行先を先に保持します。
            string selectedPath = SceneRoot + sceneChoice.value;
            if (!TryEndComparison()) return;
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                    throw new InvalidOperationException("Sceneを開くには安定したEdit Modeに戻してください。");
                string path = selectedPath;
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                    throw new InvalidOperationException("選択した検証Sceneがありません。");
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                Refresh();
            }
            catch (Exception exception) { ShowFailure(exception); }
        }

        private void StartComparison()
        {
            try
            {
                if (SingleShaderScope)
                {
                    var choice = SelectedShaderChoice;
                    if (choice == null || !choice.Supported)
                        throw new InvalidOperationException(choice?.Reason ?? "対象Shaderを選択してください。");
                    if (shaderSession == null) shaderSession = new FunctionsSingleShaderComparisonSession(choice.Shader);
                    feedback.text = "選択Shaderだけを比較中。OFFでは一時材質を使用します。画面から消える場合も対数空間との不整合を示す負例です。";
                }
                else
                {
                    if (session == null) session = new FunctionsShaderComparisonSession();
                    feedback.text = "Scene全体を比較中。全体ON/OFF、または機能別の負例を切り替えて確認してください。";
                }
                feedback.messageType = HelpBoxMessageType.Info;
                NotifyStateChanged();
                Refresh();
            }
            catch (Exception exception) { ShowFailure(exception); }
        }

        private void EndComparison() => TryEndComparison();

        private bool TryEndComparison()
        {
            FunctionsShaderComparisonSession previous = session;
            FunctionsSingleShaderComparisonSession previousShader = shaderSession;
            bool restored = true;
            try
            {
                previousShader?.Dispose();
                shaderSession = null;
            }
            catch (Exception exception)
            {
                shaderSession = previousShader != null && previousShader.IsActive ? previousShader : null;
                restored = false;
                ShowFailure(exception);
            }
            try
            {
                previous?.Dispose();
                session = null;
                if (restored && (previous != null || previousShader != null) && feedback != null)
                {
                    feedback.text = "比較開始前の描画設定へ戻しました。" + (previousShader?.LastRestoreNote ?? "");
                    feedback.messageType = HelpBoxMessageType.Info;
                }
            }
            catch (Exception exception)
            {
                // 復元 setter の失敗時は回復に必要な開始値を捨てず、明示終了を再度可能にします。
                session = previous != null && previous.IsActive ? previous : null;
                restored = false;
                ShowFailure(exception);
            }
            if (previous != null || previousShader != null)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                NotifyStateChanged();
            }
            Refresh();
            return restored;
        }

        private static void NotifyStateChanged()
        {
            if (StateChanged == null) return;
            foreach (Action listener in StateChanged.GetInvocationList())
            {
                try { listener(); }
                catch (Exception exception)
                {
                    Debug.LogWarning("[Functions Shader Comparison] 表示更新に失敗: " + exception.Message);
                }
            }
        }

        private void Change(Action action)
        {
            if (session == null && shaderSession == null) return;
            try
            {
                action();
                NotifyStateChanged();
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                Refresh();
            }
            catch (Exception exception) { EndComparison(); ShowFailure(exception); }
        }

        private void Refresh()
        {
            if (state == null) return;
            Scene scene = SceneManager.GetActiveScene();
            bool inFunctions = scene.IsValid() && scene.path.StartsWith(SceneRoot, StringComparison.Ordinal);
            if (shaderSession != null && !shaderSession.IsActive)
            {
                if (feedback != null)
                {
                    feedback.text = "単独Shaderの比較は終了しました。" + shaderSession.LastRestoreNote;
                    feedback.messageType = HelpBoxMessageType.Info;
                }
                shaderSession = null;
            }
            bool active = (session != null && session.IsActive) || (shaderSession != null && shaderSession.IsActive);
            bool valid = active;
            if (active)
            {
                try
                {
                    if (shaderSession != null) shaderSession.ValidateCurrentState();
                    else session.ValidateCurrentState();
                }
                catch (Exception exception) { valid = false; ShowFailure(exception); }
            }
            scopeChoice.SetEnabled(!active);
            shaderChoice.SetEnabled(!active);
            sceneChoice.SetEnabled(!active);
            shaderChoice.style.display = shaderDetails.style.display = SingleShaderScope ? DisplayStyle.Flex : DisplayStyle.None;
            if (active && shaderSession != null)
            {
                string label = shaderSession.SelectedShader != null ? shaderSession.SelectedShader.name : "対象Shaderが失われました";
                shaderChoice.choices = new List<string> { label };
                shaderChoice.SetValueWithoutNotify(label);
                shaderDetails.text = $"対象: {shaderSession.MaterialSlotCount}材質slot / {shaderSession.MeshRendererCount} MeshRenderer / {shaderSession.ProjectorCount} Projector。";
                shaderDetails.messageType = valid ? HelpBoxMessageType.Info : HelpBoxMessageType.Warning;
            }
            if (!active && SingleShaderScope)
            {
                string previousChoice = shaderChoice.value;
                try { shaders = inFunctions ? FunctionsSingleShaderComparisonSession.GetAvailableShaders() :
                        Array.Empty<FunctionsSingleShaderComparisonSession.ShaderChoice>(); }
                catch (Exception exception)
                {
                    shaders = Array.Empty<FunctionsSingleShaderComparisonSession.ShaderChoice>();
                    ShowFailure(exception);
                }
                shaderChoice.choices = shaders.Select(choice => choice.Label).ToList();
                shaderChoice.SetValueWithoutNotify(shaderChoice.choices.Contains(previousChoice) ? previousChoice :
                    shaderChoice.choices.FirstOrDefault() ?? "");
                RefreshShaderDetails();
            }
            start.SetEnabled(!active && inFunctions && SceneManager.sceneCount == 1 &&
                !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling &&
                (!SingleShaderScope || SelectedShaderChoice?.Supported == true));
            stop.SetEnabled(active);
            comparisonControls.SetEnabled(valid);
            state.text = "現在: " + (inFunctions ? scene.path.Substring(SceneRoot.Length) : scene.path) +
                (active ? (valid ? (shaderSession != null ? "\n選択Shaderを比較中: " + shaderSession.SelectedShader.name :
                    "\n比較中（Editor全体の描画スイッチを一時操作）") :
                    "\n比較を中断しています。状態の競合または復元失敗を確認し、比較を終了してください。") : "\n比較していません");
            if (inFunctions && sceneChoice.choices.Contains(scene.path.Substring(SceneRoot.Length)))
                sceneChoice.SetValueWithoutNotify(scene.path.Substring(SceneRoot.Length));
            if (!valid) return;
            bool logarithmicEnabled = shaderSession != null ? shaderSession.LogarithmicEnabled : session.LogarithmicEnabled;
            logarithmic.label = shaderSession != null ? "選択Shaderの対数対応 ON" : "Scene全体の対数描画 ON";
            logarithmic.SetValueWithoutNotify(logarithmicEnabled);
            featureControls.style.display = shaderSession != null ? DisplayStyle.None : DisplayStyle.Flex;
            featureControls.SetEnabled(logarithmicEnabled);
            if (shaderSession != null) return;
            foreach (var pair in featureToggles)
                pair.Value.SetValueWithoutNotify((session.EnabledFeatures & pair.Key) != 0);
        }

        private bool SingleShaderScope => scopeChoice != null && scopeChoice.index == 1;
        private FunctionsSingleShaderComparisonSession.ShaderChoice SelectedShaderChoice =>
            shaders.FirstOrDefault(choice => choice.Label == shaderChoice.value);

        private void RefreshShaderDetails()
        {
            var choice = SelectedShaderChoice;
            shaderDetails.text = choice == null ? "このSceneに比較できるShaderがありません。" :
                choice.Supported ? $"対象: {choice.MaterialSlotCount}材質slot / {choice.MeshRendererCount} MeshRenderer / {choice.ProjectorCount} Projector。" +
                    "OFFでは対象のslotだけ未変換版へ戻します。BRGのMeshRendererはRenderer単位で通常描画へ移行します。" :
                    "非対応: " + choice.Reason;
            shaderDetails.messageType = choice?.Supported == true ? HelpBoxMessageType.Info : HelpBoxMessageType.Warning;
            if (start != null && SingleShaderScope && session == null && shaderSession == null)
                start.SetEnabled(choice?.Supported == true && SceneManager.sceneCount == 1 &&
                    !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling);
        }

        private void ShowFailure(Exception exception)
        {
            if (feedback != null)
            {
                feedback.text = exception.Message;
                feedback.messageType = HelpBoxMessageType.Error;
            }
            Debug.LogWarning("[Functions Shader Comparison] " + exception.Message);
        }
    }
}
