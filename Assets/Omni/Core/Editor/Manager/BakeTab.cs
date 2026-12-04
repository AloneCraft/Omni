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
        public string DisplayName => OmniL10n.Tr("Precompute (Bake)");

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
                    "An optional preparation that makes logarithmic rendering lighter. For objects that do not move, it calculates in advance how near or far they are from the camera, and saves the result. Rendering works and looks the same without it."),
                MessageType.Info);
            DrawToolbar();
            // 押せない理由は常に 1 行ぶん確保します。出入りすると、下の状態とログの位置が動くためです。
            string reason = BakeUnavailableReason(out _, out _);
            EditorGUILayout.LabelField(reason, EditorStyles.miniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.Space();
            DrawActiveSceneStatus();
            EditorGUILayout.Space();
            DrawLog();
        }

        private void DrawToolbar()
        {
            BakeUnavailableReason(out bool activeReady, out bool anyReady);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                string bakeActiveLabel = OmniL10n.Tr("Bake Active Scene");
                using (new EditorGUI.DisabledScope(!activeReady))
                {
                    if (GUILayout.Button(bakeActiveLabel, EditorStyles.toolbarButton,
                            GUILayout.Width(ToolbarButtonWidth(bakeActiveLabel))))
                        BakeActiveScene();
                }

                string bakeAllLabel = OmniL10n.Tr("Bake All Loaded Scenes");
                using (new EditorGUI.DisabledScope(!anyReady))
                {
                    if (GUILayout.Button(bakeAllLabel, EditorStyles.toolbarButton,
                            GUILayout.Width(ToolbarButtonWidth(bakeAllLabel))))
                        BakeAllLoadedScenes();
                }

                GUILayout.FlexibleSpace();
            }
        }

        /// <summary>
        /// ベイクには有効な RadialCamera が要ります。無いシーンでは押しても失敗するだけなので、先に理由を出します。
        /// </summary>
        private static string BakeUnavailableReason(out bool activeReady, out bool anyReady)
        {
            activeReady = !Application.isPlaying && RadialBaker.HasActiveRadialCamera(SceneManager.GetActiveScene());
            anyReady = activeReady;
            for (int index = 0; !anyReady && index < SceneManager.sceneCount; index++)
                anyReady = RadialBaker.HasActiveRadialCamera(SceneManager.GetSceneAt(index));
            anyReady &= !Application.isPlaying;
            if (Application.isPlaying) return OmniL10n.Tr("Cannot bake during Play Mode.");
            if (!anyReady)
                return OmniL10n.Tr("Bake needs an active RadialCamera. Switch the Scene to logarithmic rendering first.");
            if (!activeReady)
                return OmniL10n.Tr("The active Scene has no active RadialCamera. Only the other open Scenes can be baked.");
            return string.Empty;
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

        /// <summary>
        /// 状態枠の高さを行数で示します。ベイク済みの詳細（ラベル4行＋ボタン付きの1行）は、行間と
        /// ボタンの高さを含めて5行分を少し超えるため、余裕をもって6行分にします。枠より中身が大きいと
        /// 枠が伸びて、下のLogの位置が動きます。未ベイクの案内もこの高さに収めます。
        /// </summary>
        private const int ActiveSceneStatusRows = 6;

        private static GUIStyle s_StatusFrameStyle;

        private void DrawActiveSceneStatus()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Active Scene"), EditorStyles.boldLabel);

            // 未ベイク（案内1つ）とベイク済み（詳細5行）で高さが違うと、下のLogの位置が動きます。
            // どちらも同じ高さの枠に入れます。
            float height = ActiveSceneStatusRows *
                (EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing);
            // スタイルを持たない枠（GUIStyle.noneを含む）は、外側の余白を最後の子（HelpBoxかボタン行）の
            // 余白から取るため、状態でLogの位置が1pxずれます。余白0の実体のスタイルで固定します。
            s_StatusFrameStyle ??= new GUIStyle
            {
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
            };
            using (new EditorGUILayout.VerticalScope(s_StatusFrameStyle, GUILayout.Height(height)))
            {
                DrawActiveSceneStatusBody();
            }
        }

        private void DrawActiveSceneStatusBody()
        {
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
            if (Event.current.type == EventType.Repaint)
                LogRectForTesting = GUILayoutUtility.GetLastRect();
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

        /// <summary>直近のRepaintで描いたLog見出しの矩形です。状態枠の高さで動かないことの検証に使います。</summary>
        internal Rect LogRectForTesting { get; private set; }

        internal void SetStatusForTesting(Scene scene, RadialBakeBinding binding)
        {
            m_StatusScene = scene;
            m_StatusBinding = binding;
            m_HostWindow?.Repaint();
        }

        internal void AppendLogForTesting(string message)
        {
            AppendLog(message);
            m_HostWindow?.Repaint();
        }

        private void AppendLog(string msg)
        {
            m_Log = $"[{System.DateTime.Now:HH:mm:ss}] {msg}\n{m_Log}";
            string[] lines = m_Log.Split('\n');
            if (lines.Length > 100) m_Log = string.Join("\n", lines, 0, 100);
        }
    }
}
