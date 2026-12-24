#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Diagnostics
{
    /// <summary>専用の追加SceneとViewで、実OS入力後の表示・視点を記録する調査用入口です。</summary>
    [InitializeOnLoad]
    public static class OmniSmallScaleLiveProbe
    {
        private const string RootName = "__OmniSmallScaleLiveProbe";
        private const string ViewTitle = "Omni Live QA";
        private static readonly string Output = Path.GetFullPath("Logs/SmallScaleLive");
        private static Action<bool, string> completion;
        private static double due;
        private static string label;
        private static bool waiting;
        private static SceneView View => Resources.FindObjectsOfTypeAll<SceneView>().FirstOrDefault(v =>
            v.GetEntityId().ToString() == SessionState.GetString(RootName + ".view", "") || v.titleContent.text == ViewTitle) ??
            (Target != null ? Resources.FindObjectsOfTypeAll<SceneView>().SingleOrDefault(v => v.maximized) : null);
        private static GameObject Target => GameObject.Find(RootName);
        static OmniSmallScaleLiveProbe() { EditorApplication.update += Tick; }

        /// <summary>キーとクリックは既存の外部入力プロセスへ依頼し、製品の操作関数は直接呼びません。</summary>
        public static void Begin(string command, Action<bool, string> callback)
        {
            if (completion != null) throw new InvalidOperationException("Live probe is busy.");
            Directory.CreateDirectory(Output); completion = callback;
            label = command.Substring("smallscale-live:".Length);
            try
            {
                if (label == "start")
                {
                    if (View != null || Target != null) throw new InvalidOperationException("End the current probe first.");
                    SessionState.SetString(RootName + ".scene", SceneManager.GetActiveScene().path);
                    SessionState.SetString(RootName + ".selection", string.Join(";", Selection.objects.Select(o => GlobalObjectId.GetGlobalObjectIdSlow(o).ToString())));
                    var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                    scene.name = RootName; SceneManager.SetActiveScene(scene);
                    var target = GameObject.CreatePrimitive(PrimitiveType.Cube); target.name = RootName; target.layer = 31;
                    var material = new Material(Shader.Find("Omni/RadialGlobalLit")) { hideFlags = HideFlags.DontSave };
                    material.EnableKeyword("_EMISSION"); material.SetColor("_BaseColor", new Color(0.1f, 0.5f, 0.8f));
                    material.SetColor("_EmissionColor", new Color(0.1f, 0.5f, 0.8f));
                    target.GetComponent<Renderer>().sharedMaterial = material;
                    var scale = (Omni.Logical.Scalar)Omni.Logical.ScalarField.FromString("1e-9");
                    target.AddComponent<Omni.Logical.Transform>().LocalScale = new Omni.Logical.Vector3(scale, scale, scale);
                    var sourceObject = new GameObject(RootName + ".RadialCamera");
                    Camera sourceCamera = sourceObject.AddComponent<Camera>();
                    sourceCamera.enabled = false;
                    sourceObject.AddComponent<RadialCamera>();
                    var view = EditorWindow.CreateWindow<SceneView>(ViewTitle, typeof(SceneView));
                    SessionState.SetString(RootName + ".view", view.GetEntityId().ToString());
                    view.Show(); view.maximized = true; view.LookAt(Vector3.zero, Quaternion.identity, 5, false, true);
                    view.camera.cullingMask = 1 << 31;
                    var state = OmniViewStateRegistry.GetOrCreate(view);
                    state.SceneViewMode = SceneViewWarpMode.Radial;
                    state.WarpCameraOverride = sourceCamera;
                    state.ExploreFromSceneView = true;
                    state.NearClip = Omni.Logical.ScalarField.FromString("0.3");
                    state.AutomaticNear = false; Selection.activeGameObject = target;
                    AttachPanel(view); view.Focus(); Settle(); return;
                }
                if (label == "end") { End(); Finish(true, "Existing scene restored."); return; }
                var current = View;
                if (current == null) throw new InvalidOperationException("Start a live probe first.");
                SessionState.SetString(RootName + ".view", current.GetEntityId().ToString());
                AttachPanel(current);
                if (label == "expression:setup") { AttachExpressionInspector(current); Settle(); return; }
                if (label == "expression:hide")
                { current.rootVisualElement.Q("OmniExpressionInspector").style.display = DisplayStyle.None; Settle(); return; }
                if (label == "expression:reload")
                {
                    // 元のシーンは保存せず、検証用追加シーンのコピーだけを再読込します。
                    const string path = "Temp/OmniExpressionProbe.unity";
                    if (!EditorSceneManager.SaveScene(Target.scene, path, true)) throw new IOException("Probe save failed.");
                    var saved = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                    try
                    {
                        var root = saved.GetRootGameObjects().Single(o => o.name == "__OmniExpressionRoot");
                        var component = root.GetComponent(Type.GetType("Omni.Logical.CreateSphere, Assembly-CSharp"));
                        using (var so = new SerializedObject(component))
                            File.AppendAllText(Path.Combine(Output, "expression-history.txt"), "Reload=" + Omni.Logical.ScalarFieldDrawer.ReadValue(so.FindProperty("InitialDiameter.m_Limbs")) + "\n");
                    }
                    finally { EditorSceneManager.CloseScene(saved, true); }
                    Settle(); return;
                }
                if (label == "panel:hide" || label == "panel:show")
                { current.rootVisualElement.Q("OmniLiveSettings").style.display = label == "panel:hide" ? DisplayStyle.None : DisplayStyle.Flex; Settle(); return; }
                if (label == "capture") { Settle(); return; }
                if (label == "bounds")
                { Target.GetComponent<Renderer>().bounds = new Bounds(current.camera.transform.position, Vector3.one * 10000f); Settle(); return; }
                if (label == "bounds:reset")
                { Target.GetComponent<Renderer>().ResetBounds(); Settle(); return; }
                if (label == "isolate")
                {
                    if (SceneVisibilityManager.instance.IsCurrentStageIsolated())
                        throw new InvalidOperationException("Existing isolation is active.");
                    SceneVisibilityManager.instance.Isolate(Target, true);
                    SessionState.SetBool(RootName + ".isolation", true); Settle(); return;
                }
                if (label.StartsWith("scale:", StringComparison.Ordinal))
                {
                    var scale = (Omni.Logical.Scalar)Omni.Logical.ScalarField.FromString(label.Substring(6));
                    Target.GetComponent<Omni.Logical.Transform>().LocalScale = new Omni.Logical.Vector3(scale, scale, scale);
                    Selection.activeGameObject = Target; Settle(); return;
                }
                if (label == "huge")
                {
                    var p = (Omni.Logical.Scalar)Omni.Logical.ScalarField.FromString("1e30");
                    Target.GetComponent<Omni.Logical.Transform>().LocalPosition = new Omni.Logical.Vector3(p, p, p);
                    Selection.activeGameObject = Target; Settle(); return;
                }
                if (label == "select") { Selection.activeGameObject = Target; current.Focus(); Settle(); return; }
                Vector2 point = new Vector2(current.camera.pixelWidth * 0.7f, current.camera.pixelHeight * 0.5f);
                if (label.StartsWith("click:", StringComparison.Ordinal))
                {
                    var e = current.rootVisualElement.Q(label.Substring(6));
                    if (e == null || !e.enabledInHierarchy || e.resolvedStyle.display == DisplayStyle.None)
                        throw new InvalidOperationException("UI element unavailable: " + label);
                    var cameraRect = current.rootVisualElement.Q<IMGUIContainer>("unity-scene-view-camera-rect");
                    Send(current, e.worldBound.center - cameraRect.worldBound.position, OmniExternalInputKind.MouseClick, 0, 0); return;
                }
                if (label.StartsWith("point:", StringComparison.Ordinal))
                {
                    var xy = label.Substring(6).Split(',');
                    point = new Vector2(float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture));
                    Send(current, point, OmniExternalInputKind.MouseClick, 0, 0); return;
                }
                if (label.StartsWith("wheel:", StringComparison.Ordinal))
                { Send(current, point, OmniExternalInputKind.MouseWheel, 0, int.Parse(label.Substring(6))); return; }
                if (label.StartsWith("key:", StringComparison.Ordinal))
                {
                    string key = label.Substring(4);
                    int vk = key == "Escape" ? 0x1b : key == "Tab" ? 9 : key == "Enter" ? 13 : char.ToUpperInvariant(key[0]);
                    OmniExternalInputBridge.Request(current, point, OmniExternalInputKind.KeyDown, vk, 0, (ok, message) =>
                    {
                        if (!ok) { Finish(false, message); return; }
                        OmniExternalInputBridge.Request(current, point, OmniExternalInputKind.KeyUp, vk, 0, AfterInput);
                    }); return;
                }
                throw new ArgumentException("Unknown live operation: " + label);
            }
            catch (Exception ex) { Finish(false, ex.ToString()); }
        }

        private static void AttachPanel(SceneView view)
        {
            if (view.rootVisualElement.Q("OmniLiveSettings") != null) return;
            var scroll = new ScrollView { name = "OmniLiveSettings" };
            scroll.style.position = Position.Absolute; scroll.style.left = 220; scroll.style.top = 50;
            scroll.style.width = 300; scroll.style.bottom = 20;
            scroll.style.backgroundColor = new Color(0.16f, 0.16f, 0.16f, 0.98f);
            scroll.Add(OmniSettingsOverlay.CreateContent(view, view.Repaint)); view.rootVisualElement.Add(scroll);
        }
        private static void AttachExpressionInspector(SceneView view)
        {
            if (view.rootVisualElement.Q("OmniExpressionInspector") != null) return;
            view.rootVisualElement.Q("OmniLiveSettings").style.display = DisplayStyle.None;
            var root = new GameObject("__OmniExpressionRoot");
            root.AddComponent<Omni.Logical.Transform>();
            var type = Type.GetType("Omni.Logical.CreateSphere, Assembly-CSharp", true);
            var component = root.AddComponent(type);
            var serialized = new SerializedObject(component);
            serialized.FindProperty("Count").intValue = 2;
            string prefabPath = AssetDatabase.GUIDToAssetPath("5b72d00e1db4dbe4bbfc8246d53ed1e5");
            serialized.FindProperty("Prefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            serialized.FindProperty("Material").objectReferenceValue = Target.GetComponent<Renderer>().sharedMaterial;
            serialized.ApplyModifiedProperties();
            var editor = UnityEditor.Editor.CreateEditor(component);
            var panel = new IMGUIContainer(() =>
            {
                EditorGUILayout.LabelField("Omni.Logical.CreateSphere — actual Inspector", EditorStyles.boldLabel);
                editor.OnInspectorGUI();
                serialized.Update();
                var diameter = Omni.Logical.ScalarFieldDrawer.ReadValue(serialized.FindProperty("InitialDiameter.m_Limbs"));
                EditorGUILayout.LabelField("Saved diameter", diameter.ToString());
                foreach (Transform child in root.transform)
                    if (child.TryGetComponent<Omni.Logical.Transform>(out var logical))
                        EditorGUILayout.LabelField("Generated scale", logical.LocalScale.X.ToString());
                if (Event.current.type == EventType.Repaint)
                    File.WriteAllText(Path.Combine(Output, "expression-state.txt"), "Diameter=" + diameter + "\nChildren=" + root.transform.childCount + "\n" +
                        string.Join("\n", root.GetComponentsInChildren<Omni.Logical.Transform>().Select(l => l.name + ": " + l.LocalScale)));
            }) { name = "OmniExpressionInspector" };
            panel.style.position = Position.Absolute; panel.style.left = 300; panel.style.top = 100;
            panel.style.width = 600; panel.style.minHeight = 300;
            panel.style.backgroundColor = new Color(.18f,.18f,.18f,1);
            panel.RegisterCallback<DetachFromPanelEvent>(_ => { UnityEngine.Object.DestroyImmediate(editor); serialized.Dispose(); });
            view.rootVisualElement.Add(panel);
        }
        private static void Send(SceneView v, Vector2 p, OmniExternalInputKind k, int key, int wheel) =>
            OmniExternalInputBridge.Request(v, p, k, key, wheel, AfterInput);
        private static void AfterInput(bool ok, string message)
        {
            File.AppendAllText(Path.Combine(Output, "input.log"), label + ": " + ok + " " + message + Environment.NewLine);
            if (!ok) { Finish(false, message); return; } Settle();
        }
        private static void Settle() { due = EditorApplication.timeSinceStartup + 0.8; waiting = true; View?.Repaint(); }
        private static void Tick()
        {
            if (!waiting || completion == null || EditorApplication.timeSinceStartup < due) return;
            waiting = false;
            try
            {
                var view = View; WriteSnapshot(view);
                string path = Path.Combine(Output, DateTime.UtcNow.ToString("HHmmssfff") + "-" + label.Replace(':', '-') + ".png");
                OmniExternalInputBridge.RequestSceneViewCapture(view, path, (ok, message) =>
                    Finish(ok, message + "\n" + File.ReadAllText(Path.Combine(Output, "state.txt"))));
            }
            catch (Exception ex) { Finish(false, ex.ToString()); }
        }
        private static void WriteSnapshot(SceneView view)
        {
            var state = OmniViewStateRegistry.GetOrCreate(view);
            Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out var eye);
            Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(view, out var snapshot);
            Omni.Logical.Position3.TryDifference(eye, snapshot.FocusPivot, out var delta);
            Omni.Logical.Vector3.TryLength(delta, out var distance);
            var text = new StringBuilder();
            text.AppendLine(DateTime.UtcNow.ToString("O") + " " + label);
            text.AppendLine($"view={view.position}, ortho={view.orthographic}/{view.camera.orthographic}, size={view.size:R}, cameraDistance={view.cameraDistance:R}");
            text.AppendLine($"eye={eye.Value}, focus={snapshot.FocusPivot.Value}, distance={distance}");
            text.AppendLine($"near={state.NearClip}, auto={state.AutomaticNear}, orthoPreview={state.OrthoLogGridEnabled}, depthOffset={state.OrthoWarpDepthOffset:R}");
            text.AppendLine($"rotation={view.rotation.eulerAngles}, selected={Selection.activeGameObject?.name}, focusKey={(Omni.Logical.SceneViewViewportController.LastFocusKeyDiagnostic)}");
            text.AppendLine($"cameraRotation={view.camera.transform.rotation.eulerAngles}, cameraNear={view.camera.nearClipPlane:R}, cameraFar={view.camera.farClipPlane:R}, matrix={view.camera.projectionMatrix}");
            var focused = view.rootVisualElement.focusController?.focusedElement;
            text.AppendLine("focusedElement=" + (focused as VisualElement)?.name + " " + focused?.GetType().Name);
            var rendered = Omni.Logical.SceneViewViewportController.GetLastRenderedContext(view.camera);
            rendered.TryGetCameraPosition(view.camera.transform, out var renderedEye);
            text.AppendLine($"renderContextActive={rendered.IsActive}, renderedEye={renderedEye.Value}");
            if (RadialViewRegistry.TryGetLatest(view.camera.GetEntityId(), out var frame))
                text.AppendLine($"gpuActive={frame.IsRadialActive}, gpuEye={frame.Eye.Value}, gpuCenter={frame.WarpCenter.Value}, gpuM={frame.GpuFrame.Log2ViewScale:R}, gpuRows={frame.GpuFrame.ViewRow0}/{frame.GpuFrame.ViewRow2}");
            text.AppendLine($"targetHidden={SceneVisibilityManager.instance.IsHidden(Target)}, targetScale={Target.transform.localScale.ToString("G9")}, targetEnabled={Target.GetComponent<Renderer>().enabled}");
            var renderer = Target.GetComponent<Renderer>();
            var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
            text.AppendLine($"targetForceOff={renderer.forceRenderingOff}, bounds={renderer.bounds}, shader={renderer.sharedMaterial.shader.name}");
            foreach (string key in new[] { "UseRadialTransform", "Mode", "Log2ViewScale" })
                text.AppendLine("block " + key + "=" + block.GetFloat("_RadialGlobal_" + key));
            foreach (string key in new[] { "ViewRow0", "ViewRow2", "RadialTransformRelative", "RadialTransformExponents", "RadialTransformBasisRow0" })
                text.AppendLine("block " + key + "=" + block.GetVector("_RadialGlobal_" + key).ToString("G9"));
            view.rootVisualElement.Query<VisualElement>().ForEach(e =>
            {
                if (e is Button || e is Toggle)
                    text.AppendLine($"UI {e.GetType().Name} {e.name} {e.worldBound} enabled={e.enabledInHierarchy} display={e.resolvedStyle.display}");
            });
            File.WriteAllText(Path.Combine(Output, "state.txt"), text.ToString());
            File.AppendAllText(Path.Combine(Output, "history.txt"), text + "\n");
        }
        private static void End()
        {
            var target = Target; var scene = target != null ? target.scene : default;
            if (SessionState.GetBool(RootName + ".isolation", false))
            { SceneVisibilityManager.instance.ExitIsolation(); SessionState.EraseBool(RootName + ".isolation"); }
            if (View != null) { View.maximized = false; View.Close(); }
            if (target != null)
            {
                var material = target.GetComponent<Renderer>().sharedMaterial;
                if (material != null && (material.hideFlags & HideFlags.DontSave) != 0) UnityEngine.Object.DestroyImmediate(material);
            }
            if (scene.IsValid() && scene.name == RootName) EditorSceneManager.CloseScene(scene, true);
            var original = SceneManager.GetSceneByPath(SessionState.GetString(RootName + ".scene", ""));
            if (original.IsValid()) SceneManager.SetActiveScene(original);
            Selection.objects = SessionState.GetString(RootName + ".selection", "").Split(';')
                .Select(s => GlobalObjectId.TryParse(s, out var id) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) : null)
                .Where(o => o != null).ToArray();
        }
        private static void Finish(bool ok, string message)
        { var callback = completion; completion = null; waiting = false; callback?.Invoke(ok, message); }
    }
}
#endif
