using Omni.Bake;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Radial ベイク（<see cref="RadialBaker"/>）を実行し、現在のシーンのベイク状態を表示するタブです。
    /// </summary>
    public sealed class BakeTab : IOmniManagerTab
    {
        public string DisplayName => OmniL10n.Tr("Bake Optimization");

        private EditorWindow m_HostWindow;
        private Vector2 m_LogScrollPos;
        private string m_Log = "";
        private Scene m_StatusScene;
        private RadialBakeBinding m_StatusBinding;

        public void OnEnable() => Refresh();
        public void OnDisable() { }
        public void SetHostWindow(EditorWindow window) => m_HostWindow = window;
        public void Refresh()
        {
            m_StatusScene=SceneManager.GetActiveScene();
            m_StatusBinding=m_StatusScene.IsValid()?FindBinding(m_StatusScene):null;
            m_HostWindow?.Repaint();
        }

        public void OnGUI()
        {
            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Bake is an optional performance optimization. Standard/Logarithmic rendering works without it; a bake failure does not undo a successful rendering switch."),
                MessageType.Info);
            DrawToolbar();
            EditorGUILayout.Space();
            DrawActiveSceneStatus();
            EditorGUILayout.Space();
            DrawLog();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                string bakeActiveLabel = OmniL10n.Tr("Bake Active Scene");
                if (GUILayout.Button(bakeActiveLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(bakeActiveLabel))))
                    BakeActiveScene();

                string bakeAllLabel = OmniL10n.Tr("Bake All Loaded Scenes");
                if (GUILayout.Button(bakeAllLabel, EditorStyles.toolbarButton,
                        GUILayout.Width(ToolbarButtonWidth(bakeAllLabel))))
                    BakeAllLoadedScenes();

                GUILayout.FlexibleSpace();
            }
        }

        private static float ToolbarButtonWidth(string label)
        {
            float width = EditorStyles.toolbarButton.CalcSize(new GUIContent(label)).x;
            return Mathf.Max(40f, width + 8f);
        }

        private void BakeActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            Omni.Rendering.Radial.BakeData data = RadialBaker.BakeScene(scene);
            AppendLog(data != null
                ? OmniL10n.Tr("Bake complete: {0} → {1}", scene.name, AssetDatabase.GetAssetPath(data))
                : OmniL10n.Tr("Bake failed: {0} (no valid RadialCamera found)", scene.name));
            Refresh();
        }

        private void BakeAllLoadedScenes()
        {
            int count = RadialBaker.BakeAllLoadedScenes();
            AppendLog(OmniL10n.Tr(
                "Baked {0} scene(s) (loaded scenes only; unloaded scenes are excluded).", count));
            Refresh();
        }

        private void DrawActiveSceneStatus()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Active Scene"), EditorStyles.boldLabel);

            Scene scene=m_StatusScene;
            RadialBakeBinding binding=m_StatusBinding;

            if (binding == null || binding.Data == null)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr("\"{0}\" has not been baked yet.", scene.name), MessageType.Info);
                return;
            }

            Omni.Rendering.Radial.BakeData data = binding.Data;
            int near = 0, mid = 0, far = 0, grouped = 0;
            float maxBoxProjectionError = 0f;
            foreach (Omni.Rendering.Radial.BakeEntry entry in data.Entries)
            {
                switch (entry.Tier)
                {
                    case Omni.Rendering.Radial.BakeTier.NearField: near++; break;
                    case Omni.Rendering.Radial.BakeTier.MidField: mid++; break;
                    case Omni.Rendering.Radial.BakeTier.FarField: far++; break;
                }
                if (entry.FarFieldGroup >= 0) grouped++;
                maxBoxProjectionError = Mathf.Max(maxBoxProjectionError, entry.BoxProjectionError);
            }

            EditorGUILayout.LabelField(OmniL10n.Tr(
                "Target Renderer count: {0} (NearField: {1} / MidField: {2} / FarField: {3})",
                data.Entries.Length, near, mid, far));
            EditorGUILayout.LabelField(OmniL10n.Tr(
                "Far-field group count: {0} (grouped: {1})", data.Groups.Length, grouped));
            EditorGUILayout.LabelField(
                OmniL10n.Tr(
                    "Max estimated reflection probe error (diagnostic; independent of PBR lighting): {0:G4}",
                    maxBoxProjectionError));
            EditorGUILayout.LabelField(OmniL10n.Tr("Warp settings at bake time: {0}", data.BakedSettings));

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Asset"), AssetDatabase.GetAssetPath(data));
                string selectLabel = OmniL10n.Tr("Select");
                if (GUILayout.Button(selectLabel, GUILayout.Width(ToolbarButtonWidth(selectLabel))))
                    EditorGUIUtility.PingObject(data);
            }
        }

        private static RadialBakeBinding FindBinding(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                RadialBakeBinding binding = root.GetComponentInChildren<RadialBakeBinding>(true);
                if (binding != null)
                    return binding;
            }
            return null;
        }

        private void DrawLog()
        {
            if (string.IsNullOrEmpty(m_Log)) return;
            EditorGUILayout.LabelField(OmniL10n.Tr("Log"), EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_LogScrollPos = EditorGUILayout.BeginScrollView(
                    m_LogScrollPos, GUI.skin.box, GUILayout.Height(80f));
                EditorGUILayout.LabelField(m_Log, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();
                string clearLabel = OmniL10n.Tr("Clear");
                if (GUILayout.Button(clearLabel,
                        GUILayout.Width(ToolbarButtonWidth(clearLabel)), GUILayout.Height(80f)))
                    m_Log = "";
            }
        }

        private void AppendLog(string msg)
        {
            m_Log = $"[{System.DateTime.Now:HH:mm:ss}] {msg}\n{m_Log}";
            string[] lines = m_Log.Split('\n');
            if (lines.Length > 100) m_Log = string.Join("\n", lines, 0, 100);
        }
    }
}
