using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ParallaxMeasure.Editor{
    /// <summary>
    /// 視差の測定 Scene <c>ParallaxMeasure.unity</c> を作る。水平な地面(ParallaxGround 材質)・camera・<see cref="ParallaxMeasureRig"/>(HUD つき)だけの Scene。
    /// 材質とメッシュも同じフォルダーに作る(作ってあるものは作り直さず、値だけそろえる)。
    /// </summary>
    public static class ParallaxMeasureSceneBuilder{
        public const string Root="Assets/Omni/Development/ParallaxMeasure";
        public const string ScenePath=Root+"/ParallaxMeasure.unity";
        public const string MaterialPath=Root+"/Materials/ParallaxGround.mat";
        public const string MeshPath=Root+"/Meshes/ParallaxGround.asset";
        public const string ShaderPath=Root+"/Shaders/ParallaxGround.shader";

        [MenuItem("Window/Omni Development/Parallax Measure/Build Scene")]
        static void BuildFromMenu(){
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){return;}
            BuildScene();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
        }

        public static void Run(){
            try{
                BuildScene();
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Scene を作って保存する。開いている Scene は閉じず(共有 Editor の他の作業を壊さない)、空の Scene を追加で開いて作り、保存したら閉じる。
        /// </summary>
        public static void BuildScene(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene loaded=SceneManager.GetSceneAt(i);
                if(string.IsNullOrEmpty(loaded.path)){
                    throw new InvalidOperationException("An untitled scene is open ('"+loaded.name+"'). Save or close it first: a new scene cannot be added next to it, and replacing it would discard it.");
                }
            }
            Material material=EnsureMaterial();
            Mesh mesh=EnsureMesh();
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            try{
                var ground=new GameObject("地面(水平な四角。400 m 四方、材質 ParallaxGround)");
                ground.AddComponent<MeshFilter>().sharedMesh=mesh;
                ground.AddComponent<MeshRenderer>().sharedMaterial=material;
                SceneManager.MoveGameObjectToScene(ground,scene);

                var cameraObject=new GameObject("メインカメラ(位置と向きは ParallaxMeasureRig が決める)"){tag="MainCamera"};
                Camera camera=cameraObject.AddComponent<Camera>();
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(0.04f,0.05f,0.07f,1f);
                camera.allowHDR=false;
                camera.allowMSAA=false;
                camera.nearClipPlane=0.02f;
                camera.farClipPlane=1000f;
                SceneManager.MoveGameObjectToScene(cameraObject,scene);

                var rigObject=new GameObject("ParallaxMeasureRig(操作と HUD)");
                var rig=rigObject.AddComponent<ParallaxMeasureRig>();
                rig.Camera=camera;
                rig.Ground=ground.GetComponent<Renderer>();
                SceneManager.MoveGameObjectToScene(rigObject,scene);

                Directory.CreateDirectory(Root);
                if(!EditorSceneManager.SaveScene(scene,ScenePath)){
                    throw new IOException("Could not save scene: "+ScenePath);
                }
            }finally{
                EditorSceneManager.CloseScene(scene,true);
            }
            AssetDatabase.SaveAssets();
        }

        static Material EnsureMaterial(){
            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(shader==null){throw new InvalidOperationException("Shader not found: "+ShaderPath+" (import it first)");}
            Material material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
                material=new Material(shader);
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.shader=shader;
            ParallaxSettings s=ParallaxSettings.Default;
            material.SetFloat("_PGMode",(float)s.mode);
            material.SetFloat("_PGHeightScale",s.heightScale);
            material.SetFloat("_PGRefLevel",s.refLevel);
            material.SetFloat("_PGMinEyeUp",s.minEyeUp);
            material.SetFloat("_PGMaxSteps",s.maxSteps);
            material.SetFloat("_PGShading",1f);
            EditorUtility.SetDirty(material);
            return material;
        }

        static Mesh EnsureMesh(){
            Mesh mesh=AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if(mesh!=null){return mesh;}
            Directory.CreateDirectory(Path.GetDirectoryName(MeshPath));
            Mesh created=ParallaxBench.CreateGroundMesh();
            created.hideFlags=HideFlags.None;
            AssetDatabase.CreateAsset(created,MeshPath);
            return created;
        }
    }
}
