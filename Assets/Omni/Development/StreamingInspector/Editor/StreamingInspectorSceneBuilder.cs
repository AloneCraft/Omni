using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UIElements;

namespace Omni.StreamingInspector.Editor{
    /// <summary>
    /// StreamingInspector.unity(ストリーミングの試験台)を作り、実ファイルの取得元用の合成 pack を StreamingAssets へ書き出す。
    /// Assets/Omni/Development 配下なので製品には入らない。pack は生成物(.gitignore)。
    /// </summary>
    public static class StreamingInspectorSceneBuilder{
        public const string Folder="Assets/Omni/Development/StreamingInspector";
        public const string ScenePath=Folder+"/StreamingInspector.unity";
        public const string PanelPath=Folder+"/Configuration/StreamingInspectorPanel.asset";
        public const string ThemePath="Assets/Omni/Core/Runtime/UI/UnityDefaultRuntimeTheme.tss";
        public const string PackOutput="Assets/StreamingAssets/"+InspectorSetup.PackFolder;

        [MenuItem("Window/Omni Development/Streaming Inspector/Build Scene and Packs")]
        private static void BuildFromMenu(){
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){return;}
            Build();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
        }

        /// <summary>batchmode の入口(-executeMethod)。</summary>
        public static void BuildCommandLine(){
            try{
                Build();
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        public static void Build(){
            WritePacks();
            Directory.CreateDirectory(Folder+"/Configuration");
            AssetDatabase.Refresh();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(0.01f,0.02f,0.02f,1f);
            camera.orthographic=true;camera.cullingMask=0;

            var root=new GameObject("Streaming Inspector");
            root.SetActive(false);
            var setup=root.AddComponent<InspectorSetup>();
            var driver=root.AddComponent<InterestDriver>();
            var monitor=root.AddComponent<InvariantMonitor>();
            var scenario=root.AddComponent<InspectorScenario>();
            driver.Configure(setup);
            monitor.Configure(setup,driver);
            scenario.Configure(setup,driver,monitor);
            root.SetActive(true);

            var hudObject=new GameObject("Inspector HUD");
            var document=hudObject.AddComponent<UIDocument>();
            document.panelSettings=EnsurePanel();
            var hud=hudObject.AddComponent<InspectorHud>();
            hud.Configure(setup,driver,monitor,scenario);

            // UI Toolkit のポインタ入力(ボタン・スライダー・格子のドラッグ)に、新しい Input System 用の EventSystem を置く。
            var eventSystem=new GameObject("EventSystem");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<InputSystemUIInputModule>();

            if(!EditorSceneManager.SaveScene(scene,ScenePath)){throw new IOException("Could not save scene: "+ScenePath);}
            AssetDatabase.SaveAssets();
        }

        /// <summary>実ファイルの取得元用: 版 1・版 2 の合成 pack(既に同じ最大階層で書いてあれば作り直さない)。</summary>
        public static void WritePacks(){
            int maximumLevel=7;
            Directory.CreateDirectory(PackOutput);
            string one=Path.Combine(PackOutput,InspectorSetup.PackName),two=Path.Combine(PackOutput,InspectorSetup.PackNameV2);
            File.WriteAllBytes(one,new SyntheticWorld(maximumLevel,1).AddDefaultHoles().BuildPack(SyntheticWorld.NormalLayer));
            File.WriteAllBytes(two,new SyntheticWorld(maximumLevel,2).AddDefaultHoles().BuildPack(SyntheticWorld.NormalLayer));
            Debug.Log("[StreamingInspector] packs written: "+one+" ("+new FileInfo(one).Length+" bytes), "+two+" ("+new FileInfo(two).Length+" bytes)");
        }

        private static PanelSettings EnsurePanel(){
            var panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();
                panel.name="StreamingInspectorPanel";
                AssetDatabase.CreateAsset(panel,PanelPath);
            }
            panel.scaleMode=PanelScaleMode.ScaleWithScreenSize;panel.referenceResolution=new Vector2Int(1920,1080);
            panel.screenMatchMode=PanelScreenMatchMode.MatchWidthOrHeight;panel.match=1;
            var theme=AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if(theme!=null){panel.themeStyleSheet=theme;}
            EditorUtility.SetDirty(panel);
            return panel;
        }
    }
}
