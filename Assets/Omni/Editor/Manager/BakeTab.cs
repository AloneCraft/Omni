using Omni.Bake;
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
        public string DisplayName => "ベイク";

        private EditorWindow m_HostWindow;
        private Vector2 m_LogScrollPos;
        private string m_Log = "";

        public void OnEnable() { }
        public void OnDisable() { }
        public void SetHostWindow(EditorWindow window) => m_HostWindow = window;
        public void Refresh() => m_HostWindow?.Repaint();

        public void OnGUI()
        {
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
                if (GUILayout.Button("現在のシーンをベイク", EditorStyles.toolbarButton, GUILayout.Width(140f)))
                    BakeActiveScene();

                if (GUILayout.Button("ロード済み全シーンをベイク", EditorStyles.toolbarButton, GUILayout.Width(170f)))
                    BakeAllLoadedScenes();

                GUILayout.FlexibleSpace();
            }
        }

        private void BakeActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            RadialBakeData data = RadialBaker.BakeScene(scene);
            AppendLog(data != null
                ? $"ベイク完了: {scene.name} → {AssetDatabase.GetAssetPath(data)}"
                : $"ベイク失敗: {scene.name}（有効な RadialCamera が見つかりません）");
            Refresh();
        }

        private void BakeAllLoadedScenes()
        {
            int count = RadialBaker.BakeAllLoadedScenes();
            AppendLog($"{count} シーンをベイクしました（ロード済みのみ。未ロードのシーンは対象外）。");
            Refresh();
        }

        private void DrawActiveSceneStatus()
        {
            EditorGUILayout.LabelField("現在のシーン", EditorStyles.boldLabel);

            Scene scene = SceneManager.GetActiveScene();
            RadialBakeBinding binding = FindBinding(scene);

            if (binding == null || binding.Data == null)
            {
                EditorGUILayout.HelpBox($"「{scene.name}」はまだベイクされていません。", MessageType.Info);
                return;
            }

            RadialBakeData data = binding.Data;
            int near = 0, mid = 0, far = 0, grouped = 0;
            float maxBoxProjectionError = 0f;
            foreach (RadialBakeEntry entry in data.Entries)
            {
                switch (entry.Tier)
                {
                    case RadialBakeTier.NearField: near++; break;
                    case RadialBakeTier.MidField: mid++; break;
                    case RadialBakeTier.FarField: far++; break;
                }
                if (entry.FarFieldGroup >= 0) grouped++;
                maxBoxProjectionError = Mathf.Max(maxBoxProjectionError, entry.BoxProjectionError);
            }

            EditorGUILayout.LabelField($"対象Renderer数: {data.Entries.Length}" +
                $"（NearField: {near} / MidField: {mid} / FarField: {far}）");
            EditorGUILayout.LabelField($"遠景グループ数: {data.Groups.Length}（グループ化済み: {grouped}件）");
            EditorGUILayout.LabelField(
                "反射プローブ誤差の最大見積り（診断用。ライティング自体は実positionWS化で解決済み）: " +
                $"{maxBoxProjectionError:G4}");
            EditorGUILayout.LabelField($"ベイク時のワープ設定: {data.BakedSettings}");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("アセット", AssetDatabase.GetAssetPath(data));
                if (GUILayout.Button("選択", GUILayout.Width(50f)))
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
            EditorGUILayout.LabelField("ログ", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_LogScrollPos = EditorGUILayout.BeginScrollView(
                    m_LogScrollPos, GUI.skin.box, GUILayout.Height(80f));
                EditorGUILayout.LabelField(m_Log, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();
                if (GUILayout.Button("クリア", GUILayout.Width(50f), GUILayout.Height(80f)))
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
