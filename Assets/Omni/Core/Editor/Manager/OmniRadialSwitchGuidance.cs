using System.Collections.Generic;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// RadialCameraが有効なのにLogical Transformの下の物体が標準Materialのままのとき、対数への切替が必要だと案内します。
    /// </summary>
    /// <remarks>
    /// 配布するデモは標準状態で保存し、利用者が対数へ切り替えます（RadialCameraは有効のまま保存）。
    /// 標準Materialの物体はRadialCameraの画面で安全側に非表示になるため、案内が無いと開いた直後に何も見えません。
    /// Sceneを開いたときと起動後（起動時のScene復元は<see cref="EditorSceneManager.sceneOpened"/>を通らない）に判定し、
    /// Consoleへ対象を出します。Scene Viewの左下には案内を出し続け、「場所を示す」でOmni Managerの対数レンダリングの
    /// ラジオを枠で示します。Omni Manager上部も<see cref="Describe"/>で同じ案内を表示します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniRadialSwitchGuidance
    {
        static OmniRadialSwitchGuidance()
        {
            EditorSceneManager.sceneOpened += (_, _) => Schedule();
            SceneView.duringSceneGui -= OnSceneGui;
            SceneView.duringSceneGui += OnSceneGui;
            Schedule();
        }

        private static string s_DismissedScenes = string.Empty;

        /// <summary>
        /// 案内が必要な間、Scene Viewの左下に案内を出し続けます。「場所を示す」でOmni Managerを開き、
        /// 選ぶラジオを枠で示します（チュートリアルの案内）。閉じると、読み込むSceneの組が変わるまで出しません。
        /// </summary>
        private static void OnSceneGui(SceneView view)
        {
            Event current = Event.current;
            if (OmniSceneTutorial.Update(view))
                return;

            // IMGUIはLayoutイベントで作ったControlの並びを、同じフレームのRepaint・入力イベントで読み直す。
            // 案内を出すかどうかをイベントごとに判定し直すと、LayoutとRepaintの間（再計算・非表示の操作・Play開始）で
            // 並びが食い違い「Getting control 0's position in a group with only 0 controls」の例外になる。
            // そのため、出すかどうかと文面はLayoutで決め、同じフレームの他のイベントでは決めた結果を使う。
            if (current.type == EventType.Layout)
            {
                s_ShowMessage = string.Empty;
                s_ShowScenes = string.Empty;
                if (!Application.isPlaying)
                {
                    string message = DescribeCached();
                    string scenes = LoadedSceneKey();
                    if (!string.IsNullOrEmpty(message) && scenes != s_DismissedScenes)
                    {
                        s_ShowMessage = message;
                        s_ShowScenes = scenes;
                    }
                }
            }

            if (string.IsNullOrEmpty(s_ShowMessage))
                return;
            string shownMessage = s_ShowMessage;
            string shownScenes = s_ShowScenes;

            Handles.BeginGUI();
            float width = Mathf.Min(380f, view.position.width - 20f);
            var style = new GUIStyle(EditorStyles.wordWrappedLabel);
            float textHeight = style.CalcHeight(new GUIContent(shownMessage), width - 16f);
            float height = textHeight + 52f;
            var area = new Rect(10f, view.position.height - height - 32f, width, height);
            GUILayout.BeginArea(area, EditorStyles.helpBox);
            GUILayout.Label(shownMessage, style);
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(OmniL10n.Tr("Show me where in Omni Manager")))
                    OmniManagerWindow.OpenAndHighlight(OmniManagerWindow.GuideLogarithmicRendering);
                if (GUILayout.Button(OmniL10n.Tr("Dismiss"), GUILayout.Width(80f)))
                    s_DismissedScenes = shownScenes;
            }
            GUILayout.EndArea();
            Handles.EndGUI();
        }

        // Layoutイベントで決めた、このフレームの案内の文面と読み込み中のSceneの組（空なら出さない）。
        private static string s_ShowMessage = string.Empty;
        private static string s_ShowScenes = string.Empty;

        private static string LoadedSceneKey()
        {
            var paths = new List<string>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
                paths.Add(SceneManager.GetSceneAt(index).path);
            return string.Join("|", paths);
        }

        private static void Schedule()
        {
            EditorApplication.delayCall -= NotifyIfNeeded;
            EditorApplication.delayCall += NotifyIfNeeded;
        }

        private static void NotifyIfNeeded()
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            string message = Describe();
            if (string.IsNullOrEmpty(message))
                return;
            Debug.Log("[Omni] " + message + "\n" + string.Join("\n", s_Examples));
            SceneView.RepaintAll();
        }

        /// <summary>
        /// 案内が必要なら文面を、不要なら空文字を返します。対象はロード済みSceneで、有効なRadialCameraがあり、
        /// Logical Transformの下に対数版でない（2Dなど変換対象外を除く）Materialを使うRendererがある場合です。
        /// </summary>
        internal static string Describe() => Describe(out _);

        private static string Describe(out bool radialReady)
        {
            radialReady = false;
            if (!HasEnabledRadialCamera())
                return string.Empty;
            // DOTSのコンテンツを読み込んでいる間は対数への切替を拒否するため、Omni Managerへは案内しません。
            if (!Omni.Editor.Build.OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(out _))
                return string.Empty;
            int count = CountStandardRenderersUnderLogicalTransforms();
            // DOTSの所有者・SubSceneのMaterial（開発環境の許可がある間だけ）。Rendererを持たないので別に数える。
            foreach (Material material in OmniExternalMaterialSources.Enumerate())
            {
                if (material.shader != null && !RadialMaterialContract.DeclaresRadialTransform(material) &&
                    !OmniRadialExemptShaders.IsExempt(material.shader))
                    count++;
            }
            radialReady = count == 0;
            if (radialReady)
                return string.Empty;
            return OmniL10n.Tr(
                "This scene uses a RadialCamera, but {0} Renderers under a LogicalTransform still use standard " +
                "materials and are hidden in the Radial view. Select \"Logarithmic Rendering\" at the top of " +
                "Omni Manager (opened from the Omni overlay in the Scene View) to convert them.", count);
        }

        private static string s_CachedDescription = string.Empty;
        private static bool s_CachedRadialReady;
        private static Scene s_CachedActiveScene;
        private static double s_CachedAt = double.NegativeInfinity;

        /// <summary>OnGUIから毎回全Rendererを走査しないよう、2秒だけ結果を使い回します。</summary>
        internal static string DescribeCached()
        {
            RefreshCached();
            return s_CachedDescription;
        }

        /// <summary>有効な RadialCamera と描画対象の実測結果から、案内を進められるか判断します。</summary>
        internal static bool IsRadialReadyCached()
        {
            RefreshCached();
            return s_CachedRadialReady;
        }

        private static void RefreshCached()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            double now = EditorApplication.timeSinceStartup;
            if (activeScene != s_CachedActiveScene || now - s_CachedAt > 2.0)
            {
                s_CachedDescription = Describe(out s_CachedRadialReady);
                s_CachedActiveScene = activeScene;
                s_CachedAt = now;
            }
        }

        private static bool HasEnabledRadialCamera()
        {
            foreach (Camera camera in OmniCameraScanner.EnumerateCameras())
            {
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                if (radial != null && radial.enabled && camera.isActiveAndEnabled)
                    return true;
            }
            return false;
        }

        private static readonly List<string> s_Examples = new List<string>();

        private static string GetHierarchyPath(UnityEngine.Transform transform)
        {
            string path = transform.name;
            for (UnityEngine.Transform parent = transform.parent; parent != null; parent = parent.parent)
                path = parent.name + "/" + path;
            return path;
        }

        private static int CountStandardRenderersUnderLogicalTransforms()
        {
            int count = 0;
            s_Examples.Clear();
            var materials = new List<Material>();
            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.isLoaded)
                    continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (renderer.GetComponentInParent<Omni.Logical.Transform>(true) == null)
                            continue;
                        renderer.GetSharedMaterials(materials);
                        for (int index = 0; index < materials.Count; index++)
                        {
                            Material material = materials[index];
                            if (material == null || material.shader == null ||
                                RadialMaterialContract.DeclaresRadialTransform(material) ||
                                OmniRadialExemptShaders.IsExempt(material.shader))
                                continue;
                            count++;
                            if (s_Examples.Count < 10)
                                s_Examples.Add(scene.name + ": " + GetHierarchyPath(renderer.transform) + " (" + material.name + ")");
                            break;
                        }
                    }
                }
            }

            // DecalProjectorはRendererではないため別に数えます。標準のDecal Graphは写像後の深度を物理深度として
            // 扱い、Radialの画面で正しく描かれません（Rendererだけが対数版でもProjectorは標準のまま残り得る）。
            foreach (DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors())
            {
                Material material = projector.material;
                if (projector.GetComponentInParent<Omni.Logical.Transform>(true) == null ||
                    material == null || material.shader == null ||
                    RadialMaterialContract.DeclaresRadialTransform(material) ||
                    OmniRadialExemptShaders.IsExempt(material.shader))
                    continue;
                count++;
                if (s_Examples.Count < 10)
                    s_Examples.Add(projector.gameObject.scene.name + ": " + GetHierarchyPath(projector.transform) +
                        " (" + material.name + ", DecalProjector)");
            }
            return count;
        }
    }
}
