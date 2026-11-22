using System;
using System.IO;
using Omni.Earth.Demo;
using Omni.Earth.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.Earth2.Editor{
    /// <summary>
    /// Earth2 の場面(<see cref="ScenePath"/>)と材質を作る(生成物の正本。Docs/Plans/0.2.0/Earth2Design.md)。
    /// 場面の構成: Earth(Logical の Transform、地表 <see cref="Earth2Surface"/>、大気と雲 <see cref="Omni.Earth.EarthSkyRenderer"/>)、Sun(太陽の向き)、
    /// Main Camera(今の Earth の EarthOrbitCamera と、決まった飛行 <see cref="Earth2Flight"/>・自由飛行 <see cref="Earth2FreeFlight"/>)。
    /// 天体は原点で回転なし。地球の画像・雲・星空は今の Earth と同じ資産(Demos/Shared/Earth)を使う。今の Earth の資産は変えない。
    /// </summary>
    public static class Earth2SceneBuilder{
        public const string Folder="Assets/Omni/Demos/Earth2";
        public const string ScenePath=Folder+"/Earth2.unity";
        public const string ShaderPath=Folder+"/Shaders/Earth2Terrain.shader";
        public const string MaterialPath=Folder+"/Materials/Earth2Terrain.mat";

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
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            Material terrain=EnsureMaterial();

            var sunObject=new GameObject("Sun");
            var light=sunObject.AddComponent<Light>();
            // URP のライトの強さは、地表と空が使う太陽の放射照度 ÷ π(今の Earth と同じ)。
            light.type=LightType.Directional;light.intensity=Omni.Earth.EarthSkyRenderer.DefaultSunIrradiance/Mathf.PI;light.shadows=LightShadows.None;
            EarthSceneBuilder.SetSunDirection(light,10,30);

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.Skybox;camera.backgroundColor=Color.black;
            camera.orthographic=false;camera.fieldOfView=55;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            camera.allowHDR=true;camera.allowMSAA=false;
            var data=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            // Stop NaNs は切る(NaN を出す式が入ったとき、黒い 1 画素で隠さず、すぐ目に入るように。今の Earth と同じ)。
            data.stopNaN=false;
            cameraObject.AddComponent<L.Transform>();
            var radial=cameraObject.AddComponent<RadialCamera>();
            radial.nearClip=L.ScalarField.FromString("0.05");radial.farClip=L.Scalar.MaxValue;
            cameraObject.AddComponent<AudioListener>();
            var orbit=cameraObject.AddComponent<EarthOrbitCamera>();
            orbit.Configure(radial);
            orbit.SetPose(22,80,2.0e7,10,-90);
            // 決まった飛行(Play に入ると宇宙からカイラス山の近くの地上まで自動で飛ぶ。手で動かすと止まり、F で飛び直す)と自由飛行。
            cameraObject.AddComponent<Earth2Flight>();
            cameraObject.AddComponent<Earth2FreeFlight>();

            // 天体: 原点・回転なし。組み立ての間は無効にしておく(有効だと Edit Mode の描画の登録が途中の状態で走る)。
            var earth=new GameObject("Earth");
            earth.SetActive(false);
            earth.AddComponent<L.Transform>();
            var height=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthSceneBuilder.HeightPath);
            if(height==null){throw new InvalidOperationException("標高のデータがありません(Git LFS の取り込みを確かめる): "+EarthSceneBuilder.HeightPath);}
            earth.AddComponent<Earth2Surface>().Configure(terrain,height);
            var skyShader=AssetDatabase.LoadAssetAtPath<Shader>(EarthSceneBuilder.SkyShaderPath);
            var lutShader=AssetDatabase.LoadAssetAtPath<Shader>(EarthSceneBuilder.LutShaderPath);
            if(skyShader==null||lutShader==null){throw new InvalidOperationException("大気のシェーダーがありません: "+EarthSceneBuilder.SkyShaderPath+" / "+EarthSceneBuilder.LutShaderPath);}
            var sky=earth.AddComponent<Omni.Earth.EarthSkyRenderer>();
            sky.Configure(skyShader,lutShader,light);
            sky.ConfigureClouds(RequireTexture(EarthSceneBuilder.CloudPath),EarthCloudNoiseBuilder.EnsureAsset());
            sky.CloudMode=Omni.Earth.EarthCloudMode.Auto;
            // 天候(晴れ・薄曇り・曇り・霧・夕焼け・朝霧。既定は晴れ)。Inspector の Preset で切り替える。
            earth.AddComponent<Earth2Weather>().Configure(sky,light);
            earth.SetActive(true);

            RenderSettings.sun=light;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.skybox=EarthSceneBuilder.EnsureSky();RenderSettings.fog=false;
            Directory.CreateDirectory(Folder);
            if(!EditorSceneManager.SaveScene(scene,ScenePath)){throw new IOException("場面を保存できません: "+ScenePath);}
        }

        private static Material EnsureMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(shader==null){throw new InvalidOperationException("地表のシェーダーがありません: "+ShaderPath);}
            Directory.CreateDirectory(Folder+"/Materials");
            AssetDatabase.Refresh();
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                material=new Material(shader){name="Earth2Terrain"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.shader=shader;
            material.SetTexture("_BaseMap",RequireTexture(EarthSceneBuilder.DayPath));
            material.SetTexture("_NightMap",RequireTexture(EarthSceneBuilder.NightPath));
            material.SetTexture("_LandMask",RequireTexture(EarthSceneBuilder.LandMaskPath));
            material.SetColor("_BaseColor",Color.white);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static Texture2D RequireTexture(string path){
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(texture==null){throw new InvalidOperationException("地球の画像がありません: "+path);}
            return texture;
        }
    }
}
