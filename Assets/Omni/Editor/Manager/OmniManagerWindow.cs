using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni プロジェクト全体を管理する統合 Editor ウィンドウです。
    /// <para>
    /// マテリアルの Radial 変換・シーン適用・復元・検証を一箇所で行えます。
    /// 従来の <c>Tools > Omni > Converter</c> メニュー群を統合した UI です。
    /// </para>
    /// </summary>
    public sealed class OmniManagerWindow : EditorWindow
    {
        private IOmniManagerTab[] m_Tabs;
        private int m_SelectedTabIndex;
        private Vector2 m_TabScrollPos;

        [MenuItem("Window/Omni/Omni Manager")]
        public static void Open()
        {
            OmniManagerWindow window = GetWindow<OmniManagerWindow>("Omni Manager");
            window.minSize = new Vector2(600f, 400f);
            window.Show();
        }

        private void OnEnable()
        {
            m_Tabs = new IOmniManagerTab[]
            {
                new ConverterTab(),
            };

            // 全タブを初期化
            for (int i = 0; i < m_Tabs.Length; i++)
            {
                m_Tabs[i].OnEnable();
            }
        }

        private void OnDisable()
        {
            for (int i = 0; i < m_Tabs.Length; i++)
            {
                m_Tabs[i].OnDisable();
            }
        }

        private void OnGUI()
        {
            DrawHeader();
            DrawTabBar();

            if (m_SelectedTabIndex >= 0 && m_SelectedTabIndex < m_Tabs.Length)
            {
                m_Tabs[m_SelectedTabIndex].OnGUI();
            }
        }

        private void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Omni Manager", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();

                // 再読込ボタン
                if (GUILayout.Button("⟳", EditorStyles.toolbarButton, GUILayout.Width(28f)))
                {
                    if (m_SelectedTabIndex >= 0 && m_SelectedTabIndex < m_Tabs.Length)
                    {
                        m_Tabs[m_SelectedTabIndex].Refresh();
                    }
                }
            }
        }

        private void DrawTabBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < m_Tabs.Length; i++)
                {
                    GUIStyle tabStyle = i == m_SelectedTabIndex
                        ? EditorStyles.toolbarButton
                        : EditorStyles.toolbarButton;

                    bool wasSelected = i == m_SelectedTabIndex;

                    // 選択中タブの色を強調
                    Color oldColor = GUI.backgroundColor;
                    if (wasSelected)
                    {
                        GUI.backgroundColor = new Color(0.4f, 0.6f, 0.9f);
                    }

                    if (GUILayout.Button(m_Tabs[i].DisplayName, tabStyle))
                    {
                        if (!wasSelected)
                        {
                            m_Tabs[m_SelectedTabIndex].OnDisable();
                            m_SelectedTabIndex = i;
                            m_Tabs[m_SelectedTabIndex].OnEnable();
                        }
                    }

                    GUI.backgroundColor = oldColor;
                }

                GUILayout.FlexibleSpace();
            }
        }
    }
}
