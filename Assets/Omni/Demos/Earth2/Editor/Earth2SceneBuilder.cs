using System;
using System.Collections.Generic;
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
    /// Earth2 の場面(<see cref="ScenePath"/>)と材質を作る(生成物の正本。DevelopmentDocs/Plans/0.2.0/Earth2Design.md)。
    /// 場面の構成: Earth(Logical の Transform、地表 <see cref="Earth2Surface"/>、大気と雲 <see cref="Omni.Earth.EarthSkyRenderer"/>)、Sun(太陽の向き)、
    /// Main Camera(今の Earth の EarthOrbitCamera と、決まった飛行 <see cref="Earth2Flight"/>・自由飛行 <see cref="Earth2FreeFlight"/>)。
    /// 天体は原点で回転なし。地球の画像・雲・星空は今の Earth と同じ資産(Demos/Shared/Earth)を使う。今の Earth の資産は変えない。
    /// </summary>
    public static class Earth2SceneBuilder{
        // 天候の VFX の置き場所(作る道具は開発用の Earth2VfxAuthoring)。
        public const string VfxFolder="Assets/Omni/Demos/Earth2/VFX";
        public const string RainVfxPath=VfxFolder+"/Earth2Rain.vfx";
        public const string BeamVfxPath=VfxFolder+"/Earth2GiantBeam.vfx";
        public const string LightningVfxPath=VfxFolder+"/Earth2LightningBolt.vfx";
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
            cameraObject.AddComponent<Earth2Cinematic>();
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

            // 降水(雨)の VFX。カメラの足元に追従する(Earth2Precipitation)。VFX の資産が無い場合(author-earth2-vfx の前)は置かない。
            var rainAsset=AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(RainVfxPath);
            if(rainAsset!=null){
                var rain=new GameObject("Rain");
                rain.AddComponent<L.Transform>();
                var effect=rain.AddComponent<UnityEngine.VFX.VisualEffect>();
                effect.visualEffectAsset=rainAsset;
                rain.AddComponent<Earth2Precipitation>().Configure(effect,orbit);
            }
            // 嵐の全画面の後処理(暗さと閃光)。
            var stormShader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demos/Earth2/Shaders/Earth2Storm.shader");
            if(stormShader!=null){
                var storm=new GameObject("Storm");
                storm.AddComponent<Earth2Storm>().Configure(stormShader);
            }
            // 稲妻の VFX(同じく、カメラの足元に追従する局所の枠)。
            var boltAsset=AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(LightningVfxPath);
            if(boltAsset!=null){
                var bolt=new GameObject("Lightning");
                bolt.AddComponent<L.Transform>();
                var boltEffect=bolt.AddComponent<UnityEngine.VFX.VisualEffect>();
                boltEffect.visualEffectAsset=boltAsset;
                bolt.AddComponent<Earth2Lightning>().Configure(boltEffect,orbit);
            }

            // 巨大なビームと連なる爆発(脚本の二〜三幕で 4 発。規模 1,000 km・100 km・10 km・1 km)。VFX の資産が無ければ置かない。
            var beamAsset=AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(BeamVfxPath);
            if(beamAsset!=null){
                for(int i=0;i<Earth2Cinematic.Shots.Length;i++){
                    var beam=new GameObject("GiantBeam"+(i+1));
                    beam.AddComponent<L.Transform>();
                    var beamEffect=beam.AddComponent<UnityEngine.VFX.VisualEffect>();
                    beamEffect.visualEffectAsset=beamAsset;
                    beam.AddComponent<Earth2GiantBeam>().Configure(beamEffect,Earth2Cinematic.Shots[i][1],7f+i*13f,i);
                }
            }

            // 効果音(CC0 の素材。出典は Audio/CREDITS.md)。無ければ置かない。
            AudioClip Clip(string path)=>AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Omni/Demos/Earth2/Audio/"+path+".ogg");
            AudioClip[] Clips(string folder,string name,int count){var list=new List<AudioClip>();for(int i=0;i<count;i++){var c=Clip(folder+"/"+name+"_00"+i);if(c!=null){list.Add(c);}}return list.ToArray();}
            AudioClip rainThunderClip=Clip("OpenGameArt/rain-thunder");
            if(rainThunderClip!=null){
                cameraObject.AddComponent<Earth2Audio>().Configure(rainThunderClip,Clip("OpenGameArt/wind-woosh-loop"),Clip("Kenney/spaceEngineLow_000"),
                    Clips("Kenney","explosionCrunch",5),Clips("Kenney","lowFrequency_explosion",2),Clips("Kenney","laserLarge",3),Clips("Kenney","forceField",5),Clips("Kenney","computerNoise",4));
            }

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
