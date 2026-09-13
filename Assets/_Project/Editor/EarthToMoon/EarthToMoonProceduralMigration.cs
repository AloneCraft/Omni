using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Omni.PlanetSurface;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Editor{
    /// <summary>EarthToMoonの配置・GUIDを維持し、低容量の共通月面資産へ参照だけを移行します。</summary>
    public static class EarthToMoonProceduralMigration{
        private const string DefinitionPath="Assets/_Project/ScriptableObjects/PlanetSurface/MoonProcedural.asset";
        private const string MaterialPath="Assets/_Project/Materials/PlanetSurface/MoonProcedural.mat";
        private const string RegionalPath="Assets/Scenes/Demo/Earth to Moon/SurfaceTrial/Data/sldem-0n-0e-344x344-meters.bytes";
        private const string RegionalHash="b0626f4be0f50ed008fa3ec2ba89b03093f35b89c434625cdde105cda79e8e06";
        private const string ShaderPath="Assets/_Project/Scripts/PlanetSurface/SurfaceDetail.compute";

        [MenuItem("Tools/Omni/Earth to Moon/Migrate Procedural Lunar Surface")]
        public static void Apply(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Playとコンパイルの終了が必要です。");}
            Scene previous=SceneManager.GetActiveScene();
            Scene scene=SceneManager.GetSceneByPath(EarthToMoonBuilder.ScenePath);
            bool opened=!scene.IsValid();
            if(opened){scene=EditorSceneManager.OpenScene(EarthToMoonBuilder.ScenePath,OpenSceneMode.Additive);}
            try{
                if(scene.isDirty){throw new InvalidOperationException("未保存のEarthToMoonは移行しません。");}
                var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(DefinitionPath);
                var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
                var regional=AssetDatabase.LoadAssetAtPath<TextAsset>(RegionalPath);
                var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ShaderPath);
                Require(definition!=null&&material!=null&&regional!=null&&shader!=null,"共有資産が不足しています。");
                Require(Hash(RegionalPath)==RegionalHash,"局所実測データのhashが一致しません。");
                Require(Hash(AssetDatabase.GetAssetPath(definition.BaseHeight))==definition.BaseDataHash,"全球標高のhashが一致しません。");
                var lunar=Find<EarthToMoonLunarSurface>(scene);var director=Find<EarthToMoonDirector>(scene);
                Require(lunar!=null&&director!=null,"本体コンポーネントがありません。");
                Require(lunar.transform.parent==director.CameraPose.transform.parent,"接地には月とカメラの共通親空間が必要です。");
                var surface=new SerializedObject(lunar);var legacy=surface.FindProperty("m_LegacyRenderers");
                Require(legacy!=null&&legacy.arraySize>0,"旧月面Rendererの明示リストがありません。");
                var renderers=new MeshRenderer[legacy.arraySize];
                for(int i=0;i<renderers.Length;i++){
                    renderers[i]=legacy.GetArrayElementAtIndex(i).objectReferenceValue as MeshRenderer;
                    Require(renderers[i]!=null&&renderers[i].gameObject.scene==scene,"別シーンまたは無効な旧Rendererです。");
                }
                var poses=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<L.Transform>(true))
                    .Select(p=>(Pose:p,Position:p.LocalPosition,Rotation:p.LocalRotation,Scale:p.LocalScale)).ToArray();
                string backup="Logs/EarthToMoon/Backups/Procedural-"+DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("yyyyMMdd-HHmmss-fff")+".unity";
                Directory.CreateDirectory(Path.GetDirectoryName(backup));File.Copy(scene.path,backup,false);
                Set(surface,"m_Definition",definition);Set(surface,"m_Material",material);
                Set(surface,"m_GlobalHeight",definition.BaseHeight);Set(surface,"m_RegionalHeight",regional);
                Set(surface,"m_DetailShader",shader);surface.FindProperty("m_RegionalDataHash").stringValue=RegionalHash;
                surface.ApplyModifiedPropertiesWithoutUndo();
                foreach(var renderer in renderers){renderer.sharedMaterial=material;EditorUtility.SetDirty(renderer);}
                var control=new SerializedObject(director);Set(control,"m_LunarSurface",lunar);control.ApplyModifiedPropertiesWithoutUndo();
                var detail=director.GetComponent<EarthToMoonSurfaceDetail>();
                if(detail!=null){
                    var serialized=new SerializedObject(detail);Set(serialized,"m_Surface",null);Set(serialized,"m_Sidecar",null);
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach(var root in scene.GetRootGameObjects()){
                    foreach(var transform in root.GetComponentsInChildren<Transform>(true)){
                        if(transform.name=="MoonRocks"){transform.gameObject.SetActive(false);}
                    }
                }
                foreach(var saved in poses){
                    Require(saved.Pose.LocalPosition.Equals(saved.Position)&&saved.Pose.LocalRotation.Equals(saved.Rotation)&&
                        saved.Pose.LocalScale.Equals(saved.Scale),"移行中にLogical配置が変化しました: "+saved.Pose.name);
                }
                Validate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                Require(EditorSceneManager.SaveScene(scene),"EarthToMoonの保存に失敗しました。");
                ValidateDependencies();
                string report=SurfaceVerificationLog.Format($"[EarthToMoonSurfaceMigration] success; legacyRenderers={renderers.Length}; preservedLogicalPoses={poses.Length}; backup={backup}; old files retained.",DateTimeOffset.UtcNow);
                Directory.CreateDirectory("Logs/PlanetSurface");File.WriteAllText("Logs/PlanetSurface/EarthToMoon.Migration.txt",report);
                Debug.Log(report);
            }finally{
                // 自身で開いたSceneだけ閉じます。失敗してdirtyなら残して、変更を黙って破棄しません。
                if(opened&&!scene.isDirty){EditorSceneManager.CloseScene(scene,true);}
                if(previous.IsValid()&&previous.isLoaded){SceneManager.SetActiveScene(previous);}
            }
        }

        /// <summary>保存済み本体の配線と旧配列依存を、テストから読み取り専用で検査します。</summary>
        public static string ValidateStoredScene(){
            Scene scene=SceneManager.GetSceneByPath(EarthToMoonBuilder.ScenePath);bool opened=!scene.IsValid();
            if(opened){scene=EditorSceneManager.OpenScene(EarthToMoonBuilder.ScenePath,OpenSceneMode.Additive);}
            try{
                Require(!scene.isDirty,"保存済みSceneの検証が必要です。");Validate(scene);ValidateDependencies();return "PASS";
            }finally{if(opened){EditorSceneManager.CloseScene(scene,true);}}
        }
        /// <summary>Play内だけで地表1.7mの画面検証位置へ移動します。入力回帰の代替にはしません。</summary>
        public static string PlaceGroundProbe(){
            Require(EditorApplication.isPlaying,"地上プローブはPlay中だけ実行できます。");
            var scene=SceneManager.GetSceneByPath(EarthToMoonBuilder.ScenePath);
            var lunar=Find<EarthToMoonLunarSurface>(scene);var director=Find<EarthToMoonDirector>(scene);
            director.SelectSequence(false);director.Seek(359);director.EnterFree();
            var pose=lunar.GetComponent<L.Transform>();
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(DefinitionPath);
            double radius=definition.RadiusMeters;
            var direction=new SurfaceVector(80,Math.Sqrt(radius*radius-80*80),0).Normalized;
            double height=lunar.HeightSource.SampleHeightMeters(direction.X,direction.Y,direction.Z);
            var local=direction*(radius+height+1.7);
            Require(L.Quaternion.TryRotate(pose.LocalRotation,EarthToMoonMath.Local(local.X,local.Y,local.Z),out var offset),"回転変換に失敗しました。");
            director.CameraPose.LocalPosition=EarthToMoonMath.Add(pose.LocalPosition,offset);
            director.CameraPose.LocalRotation=EarthToMoonMath.Rotation(EarthToMoonMath.UnityRotation(pose.LocalRotation)*Quaternion.Euler(15,90,0));
            director.CameraPose.SyncUnityTransform();
            return RuntimeState();
        }
        /// <summary>本体Playの生成状態を時刻付きで保存します。描画の画像確認とは別の観測です。</summary>
        public static string RuntimeState(){
            Require(EditorApplication.isPlaying,"Play中の状態が必要です。");
            var scene=SceneManager.GetSceneByPath(EarthToMoonBuilder.ScenePath);
            var lunar=Find<EarthToMoonLunarSurface>(scene);var lod=lunar.GetComponent<PlanetSurfaceLod>();
            Require(lod!=null,"LODが初期化されていません。");var state=lod.Diagnostics;
            string result=SurfaceVerificationLog.Format(FormattableString.Invariant(
                $"[EarthToMoonSurfaceState] leaves={state.LeafCount}; level={state.DeepestLevel}; altitude={state.ViewerAltitudeMeters:R}; normals={lod.DetailReadyRegionCount}; bound={lod.DetailBoundPatchCount}; rocks={lod.VisibleRockCount}; updateMs={lod.LastUpdateMilliseconds:R}; API={SystemInfo.graphicsDeviceType}; BRG={Omni.BatchRendering.RadialSceneBatchRendererService.BackendState}; brgGeneration={Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration}; rebuildAttempts={Omni.BatchRendering.RadialSceneBatchRendererService.RebuildAttemptCount}; lastRebuild={Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildReasons}; rebuildDetail={Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildDetail}"),DateTimeOffset.UtcNow);
            Directory.CreateDirectory("Logs/PlanetSurface");File.AppendAllText("Logs/PlanetSurface/EarthToMoon.Runtime.log",result+Environment.NewLine);
            return result;
        }

        private static void Validate(Scene scene){
            var lunar=Find<EarthToMoonLunarSurface>(scene);var director=Find<EarthToMoonDirector>(scene);
            Require(lunar!=null&&director!=null,"本体がありません。");var surface=new SerializedObject(lunar);
            Require(AssetDatabase.GetAssetPath(surface.FindProperty("m_Definition").objectReferenceValue)==DefinitionPath,"共有定義が未接続です。");
            var material=surface.FindProperty("m_Material").objectReferenceValue as Material;
            Require(AssetDatabase.GetAssetPath(material)==MaterialPath&&material.HasProperty("_SurfaceNormalAtlas"),"共通材質が未接続です。");
            Require(surface.FindProperty("m_DetailShader").objectReferenceValue!=null&&surface.FindProperty("m_RegionalDataHash").stringValue==RegionalHash,"GPU詳細または局所hashが未接続です。");
            Require(!material.IsKeywordEnabled("_PLANET_ALBEDO_ARRAY")&&material.GetTexture("_PlanetAlbedoTiles")==null,"旧配列が描画に残っています。");
            var control=new SerializedObject(director);Require(control.FindProperty("m_LunarSurface").objectReferenceValue==lunar,"接地が旧地形のままです。");
            var legacy=surface.FindProperty("m_LegacyRenderers");
            for(int i=0;i<legacy.arraySize;i++){
                var renderer=legacy.GetArrayElementAtIndex(i).objectReferenceValue as MeshRenderer;
                Require(renderer!=null&&renderer.sharedMaterial==material,"旧Rendererに高解像度材質が残っています。");
            }
            var detail=director.GetComponent<EarthToMoonSurfaceDetail>();
            if(detail!=null){var value=new SerializedObject(detail);Require(value.FindProperty("m_Surface").objectReferenceValue==null&&value.FindProperty("m_Sidecar").objectReferenceValue==null,"旧法線制御が残っています。");}
            var source=EarthToMoonLunarSurface.CreateHeightSource(AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(DefinitionPath),
                AssetDatabase.LoadAssetAtPath<TextAsset>(RegionalPath),RegionalHash);
            Require(Math.Abs(source.SampleHeightMeters(0,1,0)-EarthToMoonRideModel.MoonAnchorElevation)<1e-9,"施設標高が変化しています。");
        }
        private static void ValidateDependencies(){
            var old=AssetDatabase.GetDependencies(EarthToMoonBuilder.ScenePath,true)
                .Where(p=>p.IndexOf("Moon16kTiles",StringComparison.OrdinalIgnoreCase)>=0||p.EndsWith("LandingSyntheticNormal.png",StringComparison.OrdinalIgnoreCase)).ToArray();
            Require(old.Length==0,"旧高解像度カラー/法線が本体依存に残っています: "+string.Join(", ",old));
        }
        private static T Find<T>(Scene scene) where T:Component=>scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<T>(true)).SingleOrDefault();
        private static void Set(SerializedObject value,string name,UnityEngine.Object reference){value.FindProperty(name).objectReferenceValue=reference;}
        private static void Require(bool value,string message){if(!value){throw new InvalidOperationException(message);}}
        private static string Hash(string path){using(var stream=File.OpenRead(path))using(var sha=SHA256.Create()){
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }}
    }
}
