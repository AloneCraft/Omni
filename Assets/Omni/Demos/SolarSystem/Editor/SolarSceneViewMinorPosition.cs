using System;
using System.Collections.Generic;
using System.Linq;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor{
    /// <summary>SMB 表と詳細天体の Logical 位置から編集 Scene の小天体中心を解決する。</summary>
    internal sealed class SolarSceneViewMinorPosition{
        private readonly SolarExplorationCatalog catalog;private readonly Scene scene;
        private readonly SolarMinorBodySystem system;private readonly TextAsset asset;private readonly string assetPath;
        private readonly Hash128 dependency;private readonly SolarMinorBodyTable rendered,liveTable;
        private readonly Dictionary<SolarBody,SolarSystemBody> bodies=new Dictionary<SolarBody,SolarSystemBody>();
        private readonly Dictionary<SolarBody,UnityEngine.Transform> parents=new Dictionary<SolarBody,UnityEngine.Transform>();
        private readonly Dictionary<SolarBody,L.Transform> poses=new Dictionary<SolarBody,L.Transform>();
        private readonly Dictionary<SolarBody,bool> active=new Dictionary<SolarBody,bool>(),enabled=new Dictionary<SolarBody,bool>();
        private readonly UnityEngine.Transform systemParent;private readonly bool systemEnabled,systemActive,ready;
        private readonly double epoch;
        private readonly SolarSystemShading shading;private readonly UnityEngine.Transform shadingParent;
        internal SolarSceneViewMinorPosition(SolarExplorationCatalog catalog,Scene scene){
            this.catalog=catalog;this.scene=scene;
            if(catalog==null||!scene.IsValid()||!scene.isLoaded||scene.path!=SolarSystemSceneBuilder.ScenePath||SolarSystemShading.EditEpochUtc!=SolarSystemSceneBuilder.BuildEpochUtc)return;
            try{
                var systems=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarMinorBodySystem>(true)).ToArray();
                if(systems.Length!=1||systems[0]==null)return;
                system=systems[0];liveTable=system.Table;systemParent=system.transform.parent;systemEnabled=system.enabled;systemActive=system.gameObject.activeInHierarchy;
                using(var serialized=new SerializedObject(system)){asset=serialized.FindProperty("m_Table")?.objectReferenceValue as TextAsset;}
                if(asset==null)return;assetPath=AssetDatabase.GetAssetPath(asset);
                if(assetPath!=SolarSystemSceneBuilder.MinorBodiesPath||AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath)!=asset)return;
                dependency=AssetDatabase.GetAssetDependencyHash(assetPath);rendered=SolarMinorBodyTable.Read(asset.bytes);
                foreach(var body in scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarSystemBody>(true))){
                    if(body==null||!bodies.TryAdd(body.Body,body)||body.Pose==null)return;
                    parents.Add(body.Body,body.transform.parent);poses.Add(body.Body,body.Pose);active.Add(body.Body,body.gameObject.activeInHierarchy);enabled.Add(body.Body,body.enabled);
                }
                if(bodies.Count!=SolarBodies.Count)return;
                var shaders=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarSystemShading>(true)).ToArray();
                if(shaders.Length==1){shading=shaders[0];shadingParent=shading.transform.parent;}
                epoch=SolarTime.UtcToTtSeconds(SolarSystemShading.EditEpochUtc);ready=true;
            }catch(Exception){ready=false;}
        }
        private bool StateValid(){
            if(!ready||catalog==null||system==null||!scene.IsValid()||!scene.isLoaded||SceneManager.GetActiveScene()!=scene||
                system.gameObject.scene!=scene||system.transform.parent!=systemParent||system.Table!=liveTable||system.enabled!=systemEnabled||
                system.gameObject.activeInHierarchy!=systemActive||asset==null||SolarSystemShading.EditEpochUtc!=SolarSystemSceneBuilder.BuildEpochUtc)return false;
            using(var serialized=new SerializedObject(system)){
                if(serialized.FindProperty("m_Table")?.objectReferenceValue!=asset)return false;
            }
            return AssetDatabase.GetAssetPath(asset)==assetPath&&AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath)==asset&&AssetDatabase.GetAssetDependencyHash(assetPath)==dependency;
        }
        // GPU の親 slot は太陽・惑星・冥王星のみ。別の詳細衛星や minor 親では CPU と GPU が異なり得るため拒否する。
        private bool SupportedParent(ExplorationTarget target){
            if(target==null||target.MinorRow<0||target.MinorRow>=catalog.MinorTable.Count)return false;
            int parent=catalog.MinorTable[target.MinorRow].Parent;
            if(parent<0||parent<=9||parent==(int)SolarBody.Pluto)return true;
            if(parent<SolarMinorBodyTable.MinorParentBase)return false;
            int row=parent-SolarMinorBodyTable.MinorParentBase;
            return row>=0&&row<catalog.MinorTable.Count&&catalog.MinorId(row)==SolarExplorationCatalog.IdOf(SolarBody.Pluto);
        }
        private bool TryDetailed(SolarBody body,out L.Vector3 position){
            position=default;
            if(!bodies.TryGetValue(body,out var source)||source==null||source.Body!=body||source.gameObject.scene!=scene||
                source.transform.parent!=parents[body]||source.gameObject.activeInHierarchy!=active[body]||source.enabled!=enabled[body]||
                source.Pose!=poses[body]||!source.Pose.TryGetWorldAffine(out var world,out _))return false;
            position=world.Value;return true;
        }
        private bool ParentAvailable(ExplorationTarget target){
            int parent=catalog.MinorTable[target.MinorRow].Parent;
            var body=parent<0?SolarBody.Sun:parent>=SolarMinorBodyTable.MinorParentBase?SolarBody.Pluto:(SolarBody)parent;
            return TryDetailed(body,out _);
        }
        /// <summary>UI の可否判定は対象行と現在の表参照のみ照合する。</summary>
        internal bool CanBegin(ExplorationTarget target){
            try{return StateValid()&&SupportedParent(target)&&ParentAvailable(target)&&SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,rendered)&&(liveTable==null||SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,liveTable));}
            catch(Exception){return false;}
        }
        /// <summary>明示開始時だけ全詳細天体の差替え・追加を確認し、選択対象の中心を計算する。</summary>
        internal bool TryBegin(ExplorationTarget target,out L.Vector3 center){
            center=default;if(!CanBegin(target))return false;
            try{
                var current=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarSystemBody>(true)).ToArray();
                if(current.Length!=bodies.Count)return false;
                foreach(var body in current){if(body==null||body.gameObject.scene!=scene||!bodies.TryGetValue(body.Body,out var expected)||expected!=body)return false;}
                return TryPosition(target,out center);
            }catch(Exception){center=default;return false;}
        }
        /// <summary>同じ Scene の32天体をその場で読み、中心・反射率・照明を同一入力から解決する。</summary>
        internal bool TryRenderFrame(ExplorationTarget target,out L.Vector3 center,out double tt,out double albedo,out int layer,out SolarMinorLightingFrame frame){
            center=default;tt=epoch;albedo=0;layer=0;frame=default;
            try{
                if(!TryBegin(target,out _)||shading==null||shading.gameObject.scene!=scene||shading.transform.parent!=shadingParent||
                    !shading.TryGetEditLighting(out double intensity,out double compensation))return false;
                var shaders=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarSystemShading>(true)).ToArray();
                if(shaders.Length!=1||shaders[0]!=shading)return false;
                var systems=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarMinorBodySystem>(true)).ToArray();
                if(systems.Length!=1||systems[0]!=system||!system.isActiveAndEnabled)return false;
                var values=new L.Vector3[SolarBodies.Count];
                foreach(SolarBody body in SolarBodies.All){if(!bodies[body].isActiveAndEnabled||!TryDetailed(body,out values[(int)body]))return false;}
                if(!SolarMinorPositionResolver.TryPosition(catalog,target,epoch,body=>values[(int)body],out center)||
                    !SolarMinorLightingFrame.TryCreate(epoch,values,intensity,compensation,out frame))return false;
                albedo=rendered[target.MinorRow].Albedo;layer=system.gameObject.layer;
                return double.IsFinite(albedo)&&albedo>=0&&albedo<=1;
            }catch(Exception){center=default;frame=default;return false;}
        }
        /// <summary>毎 tick は位置を決める参照連鎖だけを読み直す。表は再 decode しない。</summary>
        internal bool TryPosition(ExplorationTarget target,out L.Vector3 center){
            center=default;
            try{
                if(!CanBegin(target))return false;
                bool missing=false;
                L.Vector3 Detailed(SolarBody body){
                    if(!TryDetailed(body,out var value)){missing=true;return default;}
                    return value;
                }
                bool success=SolarMinorPositionResolver.TryPosition(catalog,target,epoch,Detailed,out center);
                if(missing||!success){center=default;return false;}return true;
            }catch(Exception){center=default;return false;}
        }
    }
}
