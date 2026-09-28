using System;
using System.IO;
using System.Linq;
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
        private Label m_StatusLabel;

        [MenuItem("Window/Omni Development/Verification/Open Standard URP Shader Verification Hub")]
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
            m_StatusLabel=new Label();
            m_StatusLabel.style.whiteSpace=WhiteSpace.Normal;
            rootVisualElement.Add(m_StatusLabel);
            var buttons=new VisualElement { style={ flexDirection=FlexDirection.Row } };
            buttons.Add(CreateButton("Load Hub + Modules",LoadHubAndModules));
            buttons.Add(CreateButton("Unload Modules",UnloadModules));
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
            try
            {
                Debug.Log(LoadHubAndModulesForAutomation());
            }
            catch(Exception exception)
            {
                Debug.LogError(exception.Message);
                EditorUtility.DisplayDialog("Load Hub + Modulesを中止",exception.Message,"OK");
            }
            RebuildModuleList();
        }

        public static string LoadHubAndModulesForAutomation()
        {
            string[] dirty=Enumerable.Range(0,SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene=>scene.IsValid()&&scene.isLoaded&&scene.isDirty)
                .Select(scene=>string.IsNullOrEmpty(scene.path)?scene.name:scene.path)
                .ToArray();
            if(dirty.Length>0)
                throw new InvalidOperationException(
                    "未保存SceneがあるためLoad Hub + Modulesを中止しました: "+
                    string.Join(", ",dirty));

            EditorSceneManager.OpenScene(
                OmniStandardUrpShaderVerificationBuilder.ScenePath,OpenSceneMode.Single);
            string[] paths=OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths();
            foreach(string path in paths)
                EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
            return $"Loaded Hub + {paths.Length} Modules.";
        }

        private void UnloadModules()
        {
            if(!TryUnloadModules(out string message))
            {
                Debug.LogError(message);
                EditorUtility.DisplayDialog("Unload Modulesを中止",message,"OK");
            }
            else
            {
                Debug.Log(message);
            }
            RebuildModuleList();
        }

        public static bool TryUnloadModules(out string message)
        {
            string[] paths=OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths();
            Scene[] loaded=paths.Select(SceneManager.GetSceneByPath)
                .Where(scene=>scene.IsValid()&&scene.isLoaded)
                .ToArray();
            string[] dirty=loaded.Where(scene=>scene.isDirty)
                .Select(scene=>scene.path)
                .ToArray();
            if(dirty.Length>0)
            {
                message="Module Sceneに未保存変更があるためUnloadを中止しました: "+
                    string.Join(", ",dirty);
                return false;
            }

            foreach(Scene scene in loaded)
                EditorSceneManager.CloseScene(scene,true);
            message=$"Unloaded {loaded.Length} Modules; Hub remains loaded.";
            return true;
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
            string[] paths=OmniStandardUrpShaderVerificationBuilder.GetModuleScenePaths();
            int loadedCount=0;
            foreach(string path in paths)
            {
                string capturedPath=path;
                Scene scene=SceneManager.GetSceneByPath(path);
                bool loaded=scene.IsValid()&&scene.isLoaded;
                if(loaded)
                    loadedCount++;
                bool visible=loaded&&IsVisible(scene);
                var toggle=new Toggle(Path.GetFileNameWithoutExtension(path)) { value=visible };
                toggle.SetEnabled(loaded);
                toggle.tooltip=loaded?path:"Load Hub + Modulesで加算ロードしてください: "+path;
                toggle.RegisterValueChangedCallback(change=>
                    SetModuleVisible(capturedPath,change.newValue));
                m_ModuleList.Add(toggle);
            }
            if(m_StatusLabel!=null)
            {
                m_StatusLabel.text=$"ロード中Module: {loadedCount}/{paths.Length}"+
                    (loadedCount>0
                        ? " — Moduleを多数ロードした状態ではDomain Reloadが遅くなります。比較後はUnload Modulesを使用してください。"
                        : " — Hub、Camera、影確認用Planeはそのまま維持されます。");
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
