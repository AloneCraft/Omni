using System.Collections.Generic;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// 保存済みの CosmicScale の Scene の天体の位置が、実行時の配置（<see cref="CosmicLayout.Default"/>）と一致すること。
    /// カメラは実行時の配置から決めるので、Scene を作ったときと配置の計算が食い違うと、天体がカメラから外れて写りません
    /// （Logical を Q95.96 にしたとき、Q95.32 で丸めていた光年の小数の直径（キャッツアイ星雲）が変わり、天の川より左の天体が
    /// そろって約 1.1×10^6 m ずれ、原子からサッカーボールまでの段で主役が消えた。Scene を作り直して直した）。
    /// </summary>
    public sealed class CosmicSceneLayoutTests{
        [Test]
        public void SavedBodiesMatchTheRuntimeLayout(){
            Scene scene=EditorSceneManager.OpenScene(CosmicScaleSceneBuilder.ScenePath,OpenSceneMode.Additive);
            try{
                var byName=new Dictionary<string,L.Transform>();
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(L.Transform candidate in root.GetComponentsInChildren<L.Transform>(true)){byName.TryAdd(candidate.name,candidate);}
                }
                CosmicLayout layout=CosmicLayout.Default;
                // 月は、サッカーボールの段へ近づく区間（CosmicMoonApproach）では Director が動かす Transform なので、Scene に保存する位置は
                // 並びの位置ではなく、保存する開始位置（Director.StartU）の月の位置（CosmicShotState.MoonPosition）。ほかの天体は並びの位置。
                CosmicScaleDirector sceneDirector=null;
                foreach(GameObject root in scene.GetRootGameObjects()){sceneDirector??=root.GetComponentInChildren<CosmicScaleDirector>(true);}
                Assert.That(sceneDirector,Is.Not.Null);
                var startState=new CosmicShotState(CosmicCatalog.Count);
                CosmicShot.Evaluate(layout,sceneDirector.StartU,startState);
                var mismatches=new List<string>();
                int checkedCount=0;
                for(int k=0;k<CosmicCatalog.Count;k++){
                    CosmicEntry entry=CosmicCatalog.All[k];
                    if(!byName.TryGetValue(entry.Id,out L.Transform body)){continue;}
                    Assert.That(L.RenderPose.TryResolve(body.transform,out L.RenderPose pose),Is.True,entry.Id);
                    checkedCount++;
                    L.Vector3 expected=startState.CenterOf(layout,k);
                    if(!pose.Position.Value.Equals(expected)){
                        CosmicVector difference=CosmicMath.Difference(pose.Position.Value,expected);
                        mismatches.Add(entry.Id+" ("+difference.X.ToString("G4")+", "+difference.Y.ToString("G4")+", "+difference.Z.ToString("G4")+")");
                    }
                }
                Assert.That(checkedCount,Is.GreaterThan(CosmicCatalog.Count/2),"Scene の天体が見つかりません。");
                Assert.That(mismatches,Is.Empty,"Scene の位置と実行時の配置の差（CosmicScaleSceneBuilder で作り直す）");
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        /// <summary>
        /// 月は 1 つの GameObject（Moon、デモ共通の月の Prefab の写し）に、VG の地形（MoonSurface・CosmicMoonTerrain・PlanetHeightTerrainSource・OmniPlanetPlacement）を持たせます。
        /// 球のメッシュを描かないのに無効な MeshRenderer・MeshFilter が残ったもの、別の GameObject「Moon Terrain」、
        /// 倍率が月の直径の Moon（VG の配置は倍率を掛けるので地形が破綻する）が Scene にあってはいけません。
        /// Director が毎フレーム動かす月の Transform も、この 1 つであることを確かめます。
        /// </summary>
        [Test]
        public void MoonIsOneGameObjectThatCarriesTheVgTerrain(){
            Scene scene=EditorSceneManager.OpenScene(CosmicScaleSceneBuilder.ScenePath,OpenSceneMode.Additive);
            try{
                var moons=new List<GameObject>();
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(Transform candidate in root.GetComponentsInChildren<Transform>(true)){
                        if(candidate.name=="Moon"||candidate.name.StartsWith("Moon ",System.StringComparison.Ordinal)){moons.Add(candidate.gameObject);}
                    }
                }
                Assert.That(moons.Count,Is.EqualTo(1),"月の GameObject は 1 つだけ（"+string.Join(", ",moons.ConvertAll(m=>m.name))+"）");
                GameObject moon=moons[0];
                Assert.That(moon.name,Is.EqualTo("Moon"));
                Assert.That(moon.GetComponent<CosmicMoonTerrain>(),Is.Not.Null,"地形の Component");
                // 2026-11-19 から、月はデモ共通の月の Prefab（Demos/Shared/Moon/Moon.prefab）の写し。
                Assert.That(moon.GetComponent<Omni.Moon.MoonSurface>(),Is.Not.Null,"デモ共通の月の部品");
                Assert.That(UnityEditor.PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(moon),Is.EqualTo("Assets/Omni/Demos/Shared/Moon/Moon.prefab"),"デモ共通の月の Prefab の写し");
                // テスト assembly は VG assembly を参照しないので、型の完全名で引く。
                Assert.That(moon.GetComponent("VirtualGeometry.World.PlanetHeightTerrainSource"),Is.Not.Null,"VG の地形の供給元");
                Assert.That(moon.GetComponent("VirtualGeometry.Omni.OmniPlanetPlacement"),Is.Not.Null,"VG の配置");
                Assert.That(moon.GetComponent<MeshRenderer>(),Is.Null,"描かない MeshRenderer を残さない");
                Assert.That(moon.GetComponent<MeshFilter>(),Is.Null,"描かない MeshFilter を残さない");
                L.Transform pose=moon.GetComponent<L.Transform>();
                Assert.That(pose,Is.Not.Null);
                Assert.That(pose.LocalScale.X.Equals(L.Scalar.One)&&pose.LocalScale.Y.Equals(L.Scalar.One)&&pose.LocalScale.Z.Equals(L.Scalar.One),Is.True,
                    "VG の配置は Logical の倍率を掛けるので、月の Transform の倍率は 1");
                CosmicScaleDirector director=null;
                foreach(GameObject root in scene.GetRootGameObjects()){director??=root.GetComponentInChildren<CosmicScaleDirector>(true);}
                Assert.That(director,Is.Not.Null);
                var serialized=new UnityEditor.SerializedObject(director);
                Assert.That(serialized.FindProperty("m_MoonTerrain").objectReferenceValue,Is.SameAs(pose),"Director が動かす月の Transform は Moon 自身");
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        /// <summary>
        /// Edit Mode（Play していないとき）は、選んだ段の主カメラの姿勢・画角を写し（Inspector のスライダー）、保存の前には開始位置へ戻します
        /// （Scene に保存する値は Play の開始と同じ。2026-10-06 のユーザーの判断）。Scene は保存せずに閉じます。
        /// </summary>
        [Test]
        public void EditModePreviewShowsTheChosenStageAndRestoresTheStartBeforeSaving(){
            Scene scene=EditorSceneManager.OpenScene(CosmicScaleSceneBuilder.ScenePath,OpenSceneMode.Additive);
            try{
                CosmicScaleDirector director=null;
                foreach(GameObject root in scene.GetRootGameObjects()){director??=root.GetComponentInChildren<CosmicScaleDirector>(true);}
                Assert.That(director,Is.Not.Null);
                Assert.That(Application.isPlaying,Is.False);
                L.Transform pose=director.RenderCamera.GetComponent<L.Transform>();
                Assert.That(pose,Is.Not.Null,"主カメラの Logical Transform");
                double stage=CosmicCatalog.IndexOf("Sun");
                director.SetEditModeU(stage);
                var expected=new CosmicShotState(CosmicCatalog.Count);
                CosmicShot.Evaluate(CosmicLayout.Default,stage,expected);
                Assert.That(director.U,Is.EqualTo(stage));
                Assert.That(pose.LocalPosition.Equals(expected.CameraPosition),Is.True,"選んだ段の主カメラの位置");
                Assert.That(director.RenderCamera.fieldOfView,Is.EqualTo((float)expected.VerticalFovDegrees).Within(1e-4f));
                director.RestoreSavedPose();
                CosmicShot.Evaluate(CosmicLayout.Default,director.StartU,expected);
                Assert.That(director.U,Is.EqualTo(director.StartU));
                Assert.That(pose.LocalPosition.Equals(expected.CameraPosition),Is.True,"開始位置の主カメラの位置");
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        /// <summary>
        /// CosmicHierarchy も Edit Mode で選んだ場面の主カメラの姿勢を写し、保存の前には開始位置へ戻します。時刻は Scene を作ったときの時刻のままで、
        /// 太陽・地球・月の位置は Scene に保存した値から変えません（2026-10-06 のユーザーの指示）。Scene は保存せずに閉じます。
        /// </summary>
        [Test]
        public void HierarchyEditModePreviewShowsTheChosenSceneAndKeepsTheSavedBodies(){
            Scene scene=EditorSceneManager.OpenScene(CosmicHierarchySceneBuilder.ScenePath,OpenSceneMode.Additive);
            try{
                CosmicHierarchyDirector director=null;
                foreach(GameObject root in scene.GetRootGameObjects()){director??=root.GetComponentInChildren<CosmicHierarchyDirector>(true);}
                Assert.That(director,Is.Not.Null);
                Assert.That(Application.isPlaying,Is.False);
                L.Transform pose=director.RenderCamera.GetComponent<L.Transform>();
                Assert.That(pose,Is.Not.Null,"主カメラの Logical Transform");
                var bodies=new Dictionary<string,L.Vector3>();
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(L.Transform candidate in root.GetComponentsInChildren<L.Transform>(true)){
                        if(candidate.name=="Sun"||candidate.name=="Earth"||candidate.name=="Moon"){bodies.TryAdd(candidate.name,candidate.LocalPosition);}
                    }
                }
                Assert.That(bodies.Count,Is.EqualTo(3),"太陽・地球・月のノード");
                double stage=3;
                director.SetEditModeU(stage);
                var expected=new CosmicHierarchyState();
                CosmicHierarchyShot.Evaluate(director.Model,stage,director.SimulationTime,0,0,expected);
                Assert.That(director.U,Is.EqualTo(stage));
                Assert.That(pose.LocalPosition.Equals(expected.CameraPosition),Is.True,"選んだ場面の主カメラの位置");
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(L.Transform candidate in root.GetComponentsInChildren<L.Transform>(true)){
                        if(bodies.TryGetValue(candidate.name,out L.Vector3 saved)){Assert.That(candidate.LocalPosition.Equals(saved),Is.True,candidate.name+" は Scene の位置のまま");}
                    }
                }
                director.RestoreSavedPose();
                CosmicHierarchyShot.Evaluate(director.Model,director.StartU,director.SimulationTime,0,0,expected);
                Assert.That(director.U,Is.EqualTo(director.StartU));
                Assert.That(pose.LocalPosition.Equals(expected.CameraPosition),Is.True,"開始位置の主カメラの位置");
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
