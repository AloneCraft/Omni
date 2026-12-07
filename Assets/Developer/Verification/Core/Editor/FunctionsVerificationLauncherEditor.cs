using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>入口Sceneの一覧Inspectorです。Edit Modeで各検証Sceneを開きます。</summary>
    [CustomEditor(typeof(FunctionsVerificationLauncher))]
    internal sealed class FunctionsVerificationLauncherEditor : UnityEditor.Editor
    {
        internal const string ListName = "omni-functions-verification-editor-list";

        public override VisualElement CreateInspectorGUI()
        {
            var launcher = (FunctionsVerificationLauncher)this.target;
            var root = new VisualElement();
            var refresh = new Button(() =>
            {
                Undo.RecordObject(launcher, "Refresh Functions Verification List");
                launcher.Configure(FunctionsVerificationLauncherBuilder.CollectEntries(), null);
                EditorUtility.SetDirty(launcher);
                EditorSceneManager.MarkSceneDirty(launcher.gameObject.scene);
            })
            {
                text = "Refresh List from Functions Folder"
            };
            root.Add(refresh);
            root.Add(BuildList(launcher, 0f));
            return root;
        }

        /// <summary>一覧のボタン群を作ります。<paramref name="maxHeight"/> が正ならその高さでスクロールします。</summary>
        internal static VisualElement BuildList(FunctionsVerificationLauncher launcher, float maxHeight)
        {
            var list = new ScrollView(ScrollViewMode.Vertical) { name = ListName };
            if (maxHeight > 0f)
            {
                list.style.maxHeight = maxHeight;
            }

            string group = null;
            foreach (FunctionsVerificationLauncher.Entry entry in launcher.Entries)
            {
                if (entry.Group != group)
                {
                    group = entry.Group;
                    var header = new Label(group);
                    header.style.unityFontStyleAndWeight = FontStyle.Bold;
                    header.style.marginTop = 6;
                    list.Add(header);
                }

                string path = entry.ScenePath;
                var button = new Button(() => OpenScene(path))
                {
                    text = entry.DisplayName,
                    tooltip = path
                };
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                list.Add(button);
            }

            return list;
        }

        /// <summary>入口Sceneを開きます。未保存の変更があれば保存するかを確認します。</summary>
        internal static void OpenEntryScene()
        {
            OpenScene(FunctionsVerificationLauncherBuilder.EntryScenePath);
        }

        private static void OpenScene(string path)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            if (!OmniVerificationSceneActions.ConfirmSceneSwitch())
            {
                return;
            }

            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        }
    }
}
