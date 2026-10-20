using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using LogicalTransform=Omni.Logical.Transform;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>精度シーン（月の接触、平面）の生成器が共有する部品。</summary>
    public static class PrecisionSceneKit{
        public const string Root=ScaleComparisonSceneBuilder.Root;
        public const string MaterialsFolder=Root+"/Materials";
        public const string ShaderFolder="Assets/Omni/Development/VirtualGeometry/Shaders";
        public const string PlainShaderPath=ShaderFolder+"/RadialScaledPlane.shader";
        public const string VgShaderPath=ShaderFolder+"/RadialMoonGrid.vgshader";
        public const string BallShaderPath=ScaleComparisonSceneBuilder.BallShaderPath;
        public const string BallMeshPath="Assets/Omni/Demos/CosmicScale/Meshes/CosmicSphere.asset";
        public const string ThemePath="Assets/Omni/Core/Runtime/UI/UnityDefaultRuntimeTheme.tss";
        public const int VgPool=4096;
        public const int VgBudget=64;

        public static Material EnsureMaterial(string path,string shaderPath,Action<Material> configure){
            Directory.CreateDirectory(MaterialsFolder);
            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if(shader==null){throw new InvalidOperationException("Shader not found: "+shaderPath);}
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){
                material=new Material(shader);
                AssetDatabase.CreateAsset(material,path);
            }
            material.shader=shader;
            configure(material);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        /// <summary>サッカーボール（ScaleComparison と同じ材質）。</summary>
        public static Material EnsureBallMaterial(){
            return AssetDatabase.LoadAssetAtPath<Material>(ScaleComparisonSceneBuilder.BallMaterialPath)
                ??EnsureMaterial(ScaleComparisonSceneBuilder.BallMaterialPath,BallShaderPath,material=>{
                    material.SetColor("_BaseColor",Color.white);
                    material.SetVector("_CosmicBody",new Vector4(7,2,5,0));
                    material.SetVector("_CosmicP0",new Vector4(0.41f,0.67f,0.29f,0.11f));
                    material.SetVector("_CosmicP1",new Vector4(0,-1,0,0.4f));
                    material.SetVector("_CosmicP2",new Vector4(0.0035f,1f,0.08f,0.08f));
                    material.SetVector("_CosmicP3",Vector4.zero);
                });
        }

        public static Mesh LoadSphereMesh(){
            Mesh mesh=AssetDatabase.LoadAssetAtPath<Mesh>(BallMeshPath);
            if(mesh==null){throw new InvalidOperationException("単位球のメッシュがありません: "+BallMeshPath);}
            return mesh;
        }

        public static ThemeStyleSheet LoadTheme(){
            ThemeStyleSheet theme=AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if(theme==null){throw new InvalidOperationException("UI Toolkit のテーマがありません: "+ThemePath);}
            return theme;
        }

        public static GameObject AddMeshObject(string name,Mesh mesh,Material material){
            var owner=new GameObject(name);
            owner.AddComponent<LogicalTransform>();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            MeshRenderer renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            return owner;
        }

        /// <summary>camera（Logical.Transform、RadialCamera、PrecisionHud つき）。操作の component は呼び出し側が足す。</summary>
        public static Camera AddCamera(string name){
            var cameraObject=new GameObject(name){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.fieldOfView=50;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(0.005f,0.005f,0.012f,1);
            camera.allowHDR=false;camera.allowMSAA=false;
            cameraObject.AddComponent<LogicalTransform>();
            global::Omni.RadialCamera radial=cameraObject.AddComponent<global::Omni.RadialCamera>();
            radial.SetViewScale(10f);
            radial.farClip=global::Omni.Logical.Scalar.MaxValue;
            var hud=cameraObject.AddComponent<PrecisionHud>();
            hud.Theme=LoadTheme();
            return camera;
        }

        public static GameObject AddSun(){
            var sunObject=new GameObject("太陽(URP の平行光。VG の面を照らす。他の面とボールは _CosmicKeyLight)");
            Light sun=sunObject.AddComponent<Light>();
            sun.type=LightType.Directional;sun.intensity=1.3f;sun.color=new Color(1f,0.96f,0.9f);sun.shadows=LightShadows.None;
            sunObject.transform.rotation=Quaternion.LookRotation(new Vector3(-0.7f,-0.55f,-0.25f).normalized,Vector3.up);
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(0.08f,0.08f,0.1f);
            RenderSettings.skybox=null;
            return sunObject;
        }

        /// <summary>VG の層（PlanarTerrainSource / PlanetHeightTerrainSource）の共通の設定を SerializedObject で書く。</summary>
        public static void ConfigureLayer(Component source,int maximumLevel,float targetPixels){
            var serialized=new SerializedObject(source);
            serialized.FindProperty("maximumLevel").intValue=maximumLevel;
            serialized.FindProperty("targetPixels").floatValue=targetPixels;
            serialized.FindProperty("poolCapacity").intValue=VgPool;
            // 平面の層(PlanarTerrainSource)は頂点を Cell ごとに作らないので、描画 slot と生成の予算を持たない。
            SerializedProperty drawSlots=serialized.FindProperty("maximumDrawSlots");
            if(drawSlots!=null){drawSlots.intValue=VgPool;}
            SerializedProperty generationBudget=serialized.FindProperty("generationBudget");
            if(generationBudget!=null){generationBudget.intValue=VgBudget;}
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
