using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Verification
{
    /// <summary>
    /// Functions検証の入口Sceneに置く一覧です。Play中は一覧から1つのSceneを開き（Single）、
    /// 開いたSceneの <see cref="OmniVerificationSceneControls"/> から一覧へ戻れます。
    /// Edit ModeではInspectorの一覧から各Sceneを開きます。一覧は生成器がFunctionsとFixturesを走査して設定します。
    /// </summary>
    [AddComponentMenu("Omni/Verification/Functions Verification Launcher")]
    [DisallowMultipleComponent]
    public sealed class FunctionsVerificationLauncher : MonoBehaviour
    {
        internal const string ListName = "omni-functions-verification-list";

        /// <summary>一覧の1項目です。</summary>
        [Serializable]
        public sealed class Entry
        {
            [SerializeField]
            private string m_Group;

            [SerializeField]
            private string m_ScenePath;

            public Entry()
            {
            }

            public Entry(string group, string scenePath)
            {
                this.m_Group = group;
                this.m_ScenePath = scenePath;
            }

            /// <summary>Functions直下のフォルダ名などの分類です。</summary>
            public string Group => this.m_Group;

            /// <summary>Assetsから始まるScene pathです。保存値が開発プロジェクトの配置（<c>Assets/Omni/</c>）なら、現在の配置へ読み替えます。</summary>
            public string ScenePath => OmniProductPaths.FromDevelopmentPath(this.m_ScenePath);

            /// <summary>表示名（Scene file名）です。</summary>
            public string DisplayName => System.IO.Path.GetFileNameWithoutExtension(this.m_ScenePath);
        }

        [SerializeField]
        private List<Entry> m_Entries = new List<Entry>();

        [Tooltip("一覧のUI Toolkitテーマです。")]
        [SerializeField]
        private ThemeStyleSheet m_Theme;

        private GameObject m_UiObject;
        private PanelSettings m_PanelSettings;

        /// <summary>一覧の項目です。</summary>
        public IReadOnlyList<Entry> Entries => this.m_Entries;

        /// <summary>生成器が一覧を設定します。</summary>
        public void Configure(IEnumerable<Entry> entries, ThemeStyleSheet theme)
        {
            this.m_Entries.Clear();
            if (entries != null)
            {
                this.m_Entries.AddRange(entries);
            }

            if (theme != null)
            {
                this.m_Theme = theme;
            }
        }

        /// <summary>
        /// Play中にSceneをSingleで読み込みます。EditorではBuild Settingsに無いSceneも読み込めるよう
        /// <c>EditorSceneManager.LoadSceneInPlayMode</c> を使い、PlayerではBuild Settingsに含まれるSceneだけを読み込みます。
        /// </summary>
        public static void LoadScene(string scenePath)
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(scenePath, LoadSceneMode.Single);
#endif
        }

        /// <summary>一覧からSceneを開き、そのSceneの共通操作に戻り先を知らせます。</summary>
        public void Open(Entry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.ScenePath))
            {
                return;
            }

            OmniVerificationSceneControls.ReturnScenePath = this.gameObject.scene.path;
            LoadScene(entry.ScenePath);
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                this.CreateList();
            }
        }

        private void OnDisable()
        {
            if (this.m_UiObject != null)
            {
                Destroy(this.m_UiObject);
                this.m_UiObject = null;
            }

            if (this.m_PanelSettings != null)
            {
                Destroy(this.m_PanelSettings);
                this.m_PanelSettings = null;
            }
        }

        private void CreateList()
        {
            this.m_PanelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            this.m_PanelSettings.name = "Omni Functions Verification Launcher Panel";
            this.m_PanelSettings.hideFlags = HideFlags.DontSave;
            this.m_PanelSettings.themeStyleSheet = this.m_Theme;
            this.m_PanelSettings.scaleMode = PanelScaleMode.ConstantPixelSize;

            this.m_UiObject = new GameObject("Omni Functions Verification Launcher UI")
            {
                hideFlags = HideFlags.DontSave
            };
            this.m_UiObject.transform.SetParent(this.transform, false);
            UIDocument document = this.m_UiObject.AddComponent<UIDocument>();
            document.panelSettings = this.m_PanelSettings;
            VisualElement root = document.rootVisualElement;

            ScrollView list = new ScrollView(ScrollViewMode.Vertical)
            {
                name = ListName
            };
            list.style.position = Position.Absolute;
            list.style.left = 12;
            list.style.top = 12;
            list.style.bottom = 12;
            list.style.width = 420;
            list.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.85f);
            list.style.paddingLeft = 8;
            list.style.paddingRight = 8;
            list.style.paddingTop = 8;
            list.style.paddingBottom = 8;
            root.Add(list);

            Label title = new Label("Omni Functions Verification");
            title.style.color = Color.white;
            title.style.fontSize = 18;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 8;
            list.Add(title);

            string group = null;
            for (int index = 0; index < this.m_Entries.Count; index++)
            {
                Entry entry = this.m_Entries[index];
                if (entry.Group != group)
                {
                    group = entry.Group;
                    Label header = new Label(group);
                    header.style.color = new Color(0.75f, 0.85f, 1f, 1f);
                    header.style.fontSize = 14;
                    header.style.marginTop = 8;
                    list.Add(header);
                }

                Button button = new Button(() => this.Open(entry))
                {
                    text = entry.DisplayName,
                    focusable = false,
                    tabIndex = -1
                };
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                button.style.color = Color.white;
                button.style.backgroundColor = new Color(0.2f, 0.2f, 0.2f, 1f);
                button.style.marginLeft = 0;
                button.style.marginRight = 0;
                button.style.marginTop = 2;
                button.style.paddingTop = 4;
                button.style.paddingBottom = 4;
                list.Add(button);
            }
        }
    }
}
