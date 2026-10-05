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
                var mismatches=new List<string>();
                int checkedCount=0;
                for(int k=0;k<CosmicCatalog.Count;k++){
                    CosmicEntry entry=CosmicCatalog.All[k];
                    if(!byName.TryGetValue(entry.Id,out L.Transform body)){continue;}
                    Assert.That(L.RenderPose.TryResolve(body.transform,out L.RenderPose pose),Is.True,entry.Id);
                    checkedCount++;
                    if(!pose.Position.Value.Equals(layout[k].Center)){
                        CosmicVector difference=CosmicMath.Difference(pose.Position.Value,layout[k].Center);
                        mismatches.Add(entry.Id+" ("+difference.X.ToString("G4")+", "+difference.Y.ToString("G4")+", "+difference.Z.ToString("G4")+")");
                    }
                }
                Assert.That(checkedCount,Is.GreaterThan(CosmicCatalog.Count/2),"Scene の天体が見つかりません。");
                Assert.That(mismatches,Is.Empty,"Scene の位置と実行時の配置の差（CosmicScaleSceneBuilder で作り直す）");
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
