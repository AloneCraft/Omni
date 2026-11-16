using System;
using System.IO;
using Omni.Earth.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.Earth.Editor{
    /// <summary>
    /// Assets/Omni/Development/Earth/Earth.unity を作る。構成: Earth(汎用の VG の地表と、大気の描画)、Sun(太陽の向き)、Main Camera(地球を見るカメラ)。
    /// 地球は球のメッシュを持たず、VG の地形で描く。標高と画像は EarthToMoon のデモの資産を、場所を動かさずに参照する。
    /// 背景の星空は SolarSystem・Moon と同じ部品(SolarSky の Shader と、実在の恒星の表)。
    /// </summary>
    public static class EarthSceneBuilder{
        public const string Folder="Assets/Omni/Development/Earth";
        public const string ScenePath=Folder+"/Earth.unity";
        public const string ShaderPath=Folder+"/Shaders/EarthTerrain.vgshader";
        public const string MaterialPath=Folder+"/Materials/EarthTerrain.mat";
        public const string SkyMaterialPath=Folder+"/Materials/EarthSky.mat";
        public const string SkyShaderPath=Folder+"/Shaders/EarthSky.shader";
        public const string LutShaderPath=Folder+"/Shaders/EarthAtmosphereLut.shader";
        public const string RockShaderPath=Folder+"/Shaders/EarthRock.shader";
        public const string RockMaterialPath=Folder+"/Materials/EarthRock.mat";
        /// <summary>標高と画像の元(EarthToMoon のデモ。移植までは場所を動かさない)。</summary>
        public const string SharedFolder="Assets/Omni/Demos/EarthToMoon";
        public const string HeightPath=SharedFolder+"/Data/earth-gebco08-2880x1440-meters.bytes";
        public const string DayPath=SharedFolder+"/Textures/Earth/EarthDay8k.jpg";
        public const string NightPath=SharedFolder+"/Textures/Earth/EarthNight8k.jpg";
        public const string LandMaskPath=SharedFolder+"/Textures/Earth/EarthLandMask8k.png";
        public const string CloudPath=SharedFolder+"/Textures/Earth/EarthClouds8k.png";
        /// <summary>星空の部品(Shader・星の表・升目の設定)の元。SolarSystem の材質から写す。</summary>
        public const string SharedSkyMaterialPath="Assets/Omni/Demos/SolarSystem/Materials/SolarSky.mat";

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
            Directory.CreateDirectory(Folder+"/Materials");
            AssetDatabase.Refresh();
            Material material=EnsureMaterial();
            var height=AssetDatabase.LoadAssetAtPath<TextAsset>(HeightPath);
            if(height==null){throw new InvalidOperationException("標高のデータがありません: "+HeightPath);}
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);

            var earth=new GameObject("Earth");
            earth.SetActive(false);
            earth.AddComponent<L.Transform>();
            earth.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
            earth.AddComponent<VirtualizedGeometry.VirtualGeometryGeometryRenderer>();
            var setup=earth.AddComponent<EarthSurfaceSetup>();
            setup.Configure(height,EarthDefinition.HeightWidth,EarthDefinition.HeightRows,material);
            earth.SetActive(true);

            var sunObject=new GameObject("Sun");
            var light=sunObject.AddComponent<Light>();
            // URP のライトの強さは、地表と空が使う太陽の放射照度 ÷ π に揃える(URP で照らす物が、地表と同じ明るさになる)。
            light.type=LightType.Directional;light.intensity=EarthSkyRenderer.DefaultSunIrradiance/Mathf.PI;light.shadows=LightShadows.None;
            SetSunDirection(light,10,30);
            var skyShader=AssetDatabase.LoadAssetAtPath<Shader>(SkyShaderPath);
            var lutShader=AssetDatabase.LoadAssetAtPath<Shader>(LutShaderPath);
            if(skyShader==null||lutShader==null){throw new InvalidOperationException("大気のシェーダーがありません: "+SkyShaderPath+" / "+LutShaderPath);}
            var sky=earth.AddComponent<EarthSkyRenderer>();
            sky.Configure(skyShader,lutShader,light);
            sky.ConfigureClouds(RequireTexture(CloudPath),EarthCloudNoiseBuilder.EnsureAsset());
            sky.CloudMode=EarthCloudMode.Auto;

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.Skybox;camera.backgroundColor=Color.black;
            camera.orthographic=false;camera.fieldOfView=55;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            camera.allowHDR=true;camera.allowMSAA=false;
            var data=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraObject.AddComponent<L.Transform>();
            var radial=cameraObject.AddComponent<RadialCamera>();
            radial.nearClip=L.ScalarField.FromString("0.05");radial.farClip=L.Scalar.MaxValue;
            cameraObject.AddComponent<AudioListener>();
            var orbit=cameraObject.AddComponent<EarthOrbitCamera>();
            orbit.Configure(radial);
            orbit.SetPose(20,0,2.0e7,0,-90);

            // 地表の岩(カメラの近くの区画だけ実行時に作る)。地球の Root の子で、回転なし・原点は地球の中心。
            var scatterObject=new GameObject("GroundScatter");
            scatterObject.AddComponent<L.Transform>();
            scatterObject.transform.SetParent(earth.transform,false);
            scatterObject.AddComponent<EarthGroundScatter>().Configure(EnsureRockMaterial(),camera,setup);

            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.skybox=EnsureSky();RenderSettings.fog=false;
            if(!EditorSceneManager.SaveScene(scene,ScenePath)){throw new IOException("Could not save scene: "+ScenePath);}
            AssetDatabase.SaveAssetIfDirty(material);
        }

        /// <summary>太陽の向きを、太陽が真上に来る地点の緯度・経度(度)で決める。</summary>
        public static void SetSunDirection(Light light,double latitudeDegrees,double longitudeDegrees){
            EarthDefinition.Direction(latitudeDegrees,longitudeDegrees,out double x,out double y,out double z);
            var toSun=new Vector3((float)x,(float)y,(float)z);
            Vector3 up=Mathf.Abs(toSun.y)>0.99f?Vector3.right:Vector3.up;
            light.transform.rotation=Quaternion.LookRotation(-toSun,up);
        }

        private static Material EnsureMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(shader==null){throw new InvalidOperationException("地表のシェーダーがありません: "+ShaderPath);}
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                material=new Material(shader){name="EarthTerrain"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.shader=shader;
            material.SetTexture("_BaseMap",RequireTexture(DayPath));
            material.SetTexture("_NightMap",RequireTexture(NightPath));
            material.SetTexture("_LandMask",RequireTexture(LandMaskPath));
            material.SetTexture("_CloudMap",RequireTexture(CloudPath));
            material.SetColor("_BaseColor",Color.white);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material EnsureRockMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(RockShaderPath);
            if(shader==null){throw new InvalidOperationException("岩のシェーダーがありません: "+RockShaderPath);}
            var rock=AssetDatabase.LoadAssetAtPath<Material>(RockMaterialPath);
            if(rock==null){
                rock=new Material(shader){name="EarthRock"};
                AssetDatabase.CreateAsset(rock,RockMaterialPath);
            }
            rock.shader=shader;
            rock.SetTexture("_BaseMap",RequireTexture(DayPath));
            // 石の反射率(リニア)。0.10〜0.30 では、暗い草地の中で岩だけが白く浮いた。
            rock.SetVector("_EarthRockDark",new Vector4(0.07f,0.066f,0.06f,1));
            rock.SetVector("_EarthRockLight",new Vector4(0.22f,0.205f,0.185f,1));
            rock.SetFloat("_EarthRockTint",0.35f);
            EditorUtility.SetDirty(rock);
            AssetDatabase.SaveAssetIfDirty(rock);
            return rock;
        }

        private static Texture2D RequireTexture(string path){
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(texture==null){throw new InvalidOperationException("地球の画像がありません: "+path);}
            return texture;
        }

        /// <summary>
        /// 星空の材質。Shader・星の表・升目の設定は SolarSystem の材質と同じにし、向きは回転なしにする(表は黄道座標。地軸の傾きは入れていない)。
        /// </summary>
        public static Material EnsureSky(){
            var shared=AssetDatabase.LoadAssetAtPath<Material>(SharedSkyMaterialPath);
            if(shared==null||shared.shader==null){throw new InvalidOperationException("星空の元の材質がありません: "+SharedSkyMaterialPath);}
            var sky=AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
            if(sky==null){
                sky=new Material(shared.shader){name="EarthSky"};
                AssetDatabase.CreateAsset(sky,SkyMaterialPath);
            }
            sky.shader=shared.shader;
            sky.SetTexture("_SolarSkyCells",shared.GetTexture("_SolarSkyCells"));
            sky.SetTexture("_SolarSkyStars",shared.GetTexture("_SolarSkyStars"));
            sky.SetVector("_SolarSkyGrid",shared.GetVector("_SolarSkyGrid"));
            sky.SetFloat("_Exposure",shared.GetFloat("_Exposure"));
            sky.SetVector("_SolarSkyRow0",new Vector4(1,0,0,0));
            sky.SetVector("_SolarSkyRow1",new Vector4(0,1,0,0));
            sky.SetVector("_SolarSkyRow2",new Vector4(0,0,1,0));
            EditorUtility.SetDirty(sky);
            AssetDatabase.SaveAssetIfDirty(sky);
            return sky;
        }
    }
}
