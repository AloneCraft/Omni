using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.Moon.Editor{
    /// <summary>
    /// Assets/Omni/Demos/Moon/Moon.unity を作る。構成: Moon(月の VG 地形 + ストリーミングの接続)、Sun(太陽の向き)、Main Camera(周回の台本)、Moon HUD。
    /// 月は球のメッシュを持たず、VG の地形(PlanetHeightTerrainSource)で描く。画像は Moon デモの LROC 画像(静的。EarthToMoon・CosmicScale と共有)。
    /// 高さは pack(MoonPackBuilder が作る)からストリーミングで届く。
    /// </summary>
    public static class MoonSceneBuilder{
        public const string Folder="Assets/Omni/Demos/Moon";
        public const string ScenePath=Folder+"/Moon.unity";
        public const string ShaderPath=Folder+"/Shaders/MoonTerrain.vgshader";
        public const string MaterialPath=Folder+"/Materials/MoonTerrain.mat";
        public const string SettingsPath=Folder+"/Configuration/MoonStreamingSettings.asset";
        public const string PanelPath=Folder+"/Configuration/MoonPanel.asset";
        public const string ThemePath="Assets/Omni/Core/Runtime/UI/UnityDefaultRuntimeTheme.tss";
        public const string LrocPath="Assets/Omni/Demos/Moon/Textures/LrocGlobal4k.png";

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
            Directory.CreateDirectory(Folder+"/Materials");Directory.CreateDirectory(Folder+"/Configuration");
            AssetDatabase.Refresh();
            MoonStreamingSettings settings=EnsureSettings();
            Material material=EnsureMaterial();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);

            GameObject moon=new GameObject("Moon");
            moon.SetActive(false);
            moon.AddComponent<L.Transform>();
            var terrain=moon.AddComponent<PlanetHeightTerrainSource>();
            moon.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
            var so=new SerializedObject(terrain);
            so.FindProperty("maximumLevel").intValue=MoonDefinition.MaximumLevel;
            so.FindProperty("targetPixels").floatValue=MoonDefinition.TargetPixels;
            so.FindProperty("poolCapacity").intValue=MoonDefinition.PoolCapacity;
            so.FindProperty("maximumDrawSlots").intValue=MoonDefinition.DrawSlots;
            so.ApplyModifiedPropertiesWithoutUndo();
            terrain.Material=material;
            var setup=moon.AddComponent<MoonStreamingSetup>();
            setup.Configure(settings,material);
            moon.SetActive(true);

            var sunObject=new GameObject("Sun");
            var light=sunObject.AddComponent<Light>();
            light.type=LightType.Directional;light.intensity=1f;light.shadows=LightShadows.None;
            sunObject.transform.rotation=Quaternion.LookRotation(new Vector3(-0.78f,-0.28f,-0.56f).normalized,Vector3.up);
            var sun=sunObject.AddComponent<MoonSun>();
            sun.Sun=light;sun.Intensity=0.7f;

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
            camera.orthographic=false;camera.fieldOfView=55;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            camera.allowHDR=false;camera.allowMSAA=false;
            var data=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraObject.AddComponent<L.Transform>();
            var radial=cameraObject.AddComponent<RadialCamera>();
            radial.nearClip=L.ScalarField.FromString("0.05");radial.farClip=L.Scalar.MaxValue;
            cameraObject.AddComponent<AudioListener>();
            var tour=cameraObject.AddComponent<MoonOrbitTour>();
            tour.Configure(setup,radial,camera);

            var hudObject=new GameObject("Moon HUD");
            var document=hudObject.AddComponent<UIDocument>();
            PanelSettings panel=EnsurePanel();
            document.panelSettings=panel;
            var hud=hudObject.AddComponent<MoonHud>();
            hud.Configure(setup,tour);

            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.skybox=null;RenderSettings.fog=false;
            if(!EditorSceneManager.SaveScene(scene,ScenePath)){throw new IOException("Could not save scene: "+ScenePath);}
            AssetDatabase.SaveAssetIfDirty(material);
            AssetDatabase.SaveAssetIfDirty(panel);
        }

        private static MoonStreamingSettings EnsureSettings(){
            var settings=AssetDatabase.LoadAssetAtPath<MoonStreamingSettings>(SettingsPath);
            if(settings==null){
                settings=ScriptableObject.CreateInstance<MoonStreamingSettings>();
                AssetDatabase.CreateAsset(settings,SettingsPath);
            }
            return settings;
        }

        private static Material EnsureMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(shader==null){throw new InvalidOperationException("The Moon terrain shader was not found: "+ShaderPath);}
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                material=new Material(shader){name="MoonTerrain"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.shader=shader;
            // 色は Cell ごとのタイルがストリーミングで届く(静的な画像は使わない)。
            material.SetTexture("_BaseMap",null);
            material.SetColor("_BaseColor",Color.white);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static PanelSettings EnsurePanel(){
            var panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();
                panel.name="MoonPanel";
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
