using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager
{
    /// <summary>単体Shader Sceneを加算ロードし、UI Toolkitから表示状態を切り替えます。</summary>
    public sealed class OmniStandardUrpShaderVerificationWindow:EditorWindow
    {
        private VisualElement m_ModuleList;

        [MenuItem("Tools/Omni Development/Open Standard URP Shader Verification Hub")]
        public static void Open()
        {
            GetWindow<OmniStandardUrpShaderVerificationWindow>(
                "Standard URP Shader Verification");
        }

        public void CreateGUI()
        {
            rootVisualElement.style.paddingLeft=8;
            rootVisualElement.style.paddingRight=8;
            rootVisualElement.style.paddingTop=8;
            rootVisualElement.Add(new Label(
                "各Shaderは独立Sceneです。Hubへ加算ロードし、表示を個別に切り替えます。"));
            var buttons=new VisualElement { style={ flexDirection=FlexDirection.Row } };
            buttons.Add(CreateButton("Load Hub + Modules",LoadHubAndModules));
            buttons.Add(CreateButton("Show All",()=>SetAll(true)));
            buttons.Add(CreateButton("Hide All",()=>SetAll(false)));
            buttons.Add(CreateButton("Rebuild",Rebuild));
            rootVisualElement.Add(buttons);
            m_ModuleList=new ScrollView();
            m_ModuleList.style.flexGrow=1;
            rootVisualElement.Add(m_ModuleList);
            RebuildModuleList();
        }

        private static Button CreateButton(string text,Action action)
        {
            var button=new Button(action) { text=text };
            button.style.marginRight=4;
            return button;
        }

        private void Rebuild()
        {
            OmniStandardUrpShaderVerificationBuilder.Build();
            RebuildModuleList();
        }

        private void LoadHubAndModules()
        {
            EditorSceneManager.OpenScene(
                OmniStandardUrpShaderVerificationBuilder.ScenePath,OpenSceneMode.Single);
            foreach(string path in OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths())
            {
                EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
            }
            RebuildModuleList();
        }

        private void SetAll(bool visible)
        {
            foreach(string path in OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths())
            {
                SetModuleVisible(path,visible);
            }
            RebuildModuleList();
        }

        private void RebuildModuleList()
        {
            if(m_ModuleList==null)
            {
                return;
            }
            m_ModuleList.Clear();
            foreach(string path in OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths())
            {
                string capturedPath=path;
                Scene scene=SceneManager.GetSceneByPath(path);
                bool loaded=scene.IsValid()&&scene.isLoaded;
                bool visible=loaded&&IsVisible(scene);
                var toggle=new Toggle(Path.GetFileNameWithoutExtension(path)) { value=visible };
                toggle.SetEnabled(loaded);
                toggle.tooltip=loaded?path:"Load Hub + Modulesで加算ロードしてください: "+path;
                toggle.RegisterValueChangedCallback(change=>
                    SetModuleVisible(capturedPath,change.newValue));
                m_ModuleList.Add(toggle);
            }
        }

        private static bool IsVisible(Scene scene)
        {
            GameObject[] roots=scene.GetRootGameObjects();
            return roots.Length>0&&roots[0].activeSelf;
        }

        private static void SetModuleVisible(string path,bool visible)
        {
            Scene scene=SceneManager.GetSceneByPath(path);
            if(!scene.IsValid()||!scene.isLoaded)
            {
                return;
            }
            foreach(GameObject root in scene.GetRootGameObjects())
            {
                if(root.activeSelf!=visible)
                {
                    Undo.RecordObject(root,"Toggle shader verification module");
                    root.SetActive(visible);
                }
            }
            SceneView.RepaintAll();
        }
    }
}
