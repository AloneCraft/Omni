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
                new MaterialsTab(),
                new ShadersTab(),
                new BakeTab(),
            };

            // 全タブを初期化
            for (int i = 0; i < m_Tabs.Length; i++)
            {
                m_Tabs[i].SetHostWindow(this);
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
            DrawTabBar();

            if (m_SelectedTabIndex >= 0 && m_SelectedTabIndex < m_Tabs.Length)
            {
                m_Tabs[m_SelectedTabIndex].OnGUI();
            }
        }

        private void DrawTabBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                string[] tabNames = new string[m_Tabs.Length];
                for (int i = 0; i < m_Tabs.Length; i++)
                    tabNames[i] = m_Tabs[i].DisplayName;

                int newIndex = GUILayout.Toolbar(m_SelectedTabIndex, tabNames, EditorStyles.toolbarButton);
                if (newIndex != m_SelectedTabIndex)
                {
                    m_Tabs[m_SelectedTabIndex].OnDisable();
                    m_SelectedTabIndex = newIndex;
                    m_Tabs[m_SelectedTabIndex].OnEnable();
                }

                GUILayout.FlexibleSpace();

                if (GUILayout.Button("⟳", EditorStyles.toolbarButton, GUILayout.Width(28f)))
                {
                    m_Tabs[m_SelectedTabIndex].Refresh();
                }
            }
        }
    }
}
