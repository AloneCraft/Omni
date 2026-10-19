using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// ビルド済み mesh(Virtual Geometry の階層・streaming・影・遮蔽)を Player で確かめる Scene を作る。
    /// 起伏のある球(手続き)を OBJ に書き出し、Virtual Geometry を有効にして取り込み、その prefab を置く。外部の資産は使わない。
    /// Player の受入は <c>-precision-acceptance mesh</c>(Windows)、<c>?precision-acceptance=mesh</c>(WebGPU)。
    /// </summary>
    public static class MeshPlayerSceneBuilder{
        public const string Folder=PrecisionSceneKit.Root+"/MeshPlayer";
        public const string ScenePath=PrecisionSceneKit.Root+"/MeshPlayer.unity";
        public const string ModelPath=Folder+"/MeshPlayerSphere.obj";
        public const string MaterialPath=Folder+"/MeshPlayer.mat";
        public const int Triangles=300000;

        public static string Build(){
            Directory.CreateDirectory(Folder);
            Mesh mesh=MeshBenchGeometry.Create(Triangles,1,true);
            mesh.name="MeshPlayerSphere";
            VirtualGeometryObjWriter.Write(mesh,ModelPath);
            Object.DestroyImmediate(mesh);
            AssetDatabase.ImportAsset(ModelPath,ImportAssetOptions.ForceUpdate);
            var importer=(ModelImporter)AssetImporter.GetAtPath(ModelPath);
            var settings=new VirtualGeometryModelSettings{Enabled=true};
            importer.userData=settings.Write();
            importer.SaveAndReimport();

            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                material=new Material(Shader.Find("Universal Render Pipeline/Lit")){name="MeshPlayer"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.SetColor("_BaseColor",new Color(0.72f,0.7f,0.66f,1));material.SetFloat("_Smoothness",0.15f);material.SetFloat("_Cull",0);
            EditorUtility.SetDirty(material);AssetDatabase.SaveAssets();

            ScaleComparisonPipeline.Ensure();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var cameraObject=new GameObject("Mesh Player Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.fieldOfView=50;camera.nearClipPlane=0.01f;camera.farClipPlane=100;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(0.005f,0.005f,0.012f,1);
            camera.allowHDR=false;camera.allowMSAA=false;
            cameraObject.transform.position=new Vector3(0,0,-3.2f);
            GameObject sun=PrecisionSceneKit.AddSun();
            // 光はカメラの側から物体へ向かう(カメラが向く半球を照らす)。
            sun.transform.rotation=Quaternion.LookRotation(new Vector3(0.3f,-0.35f,0.88f).normalized,Vector3.up);
            RenderSettings.ambientLight=new Color(0.2f,0.2f,0.24f);

            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if(prefab==null){throw new FileNotFoundException("取り込んだモデルを読めません: "+ModelPath);}
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name="Mesh Player Sphere";
            foreach(MeshRenderer renderer in instance.GetComponentsInChildren<MeshRenderer>(true)){renderer.sharedMaterial=material;}
            if(instance.GetComponentInChildren<VirtualGeometryRenderer>(true)==null){throw new System.InvalidOperationException("取り込んだモデルに VirtualGeometryRenderer がありません(Virtual Geometry の変換に失敗)。");}
            if(!EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),ScenePath)){throw new IOException("Could not save scene: "+ScenePath);}
            return "built "+ScenePath;
        }
    }
}
