using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using LogicalTransform = Omni.Logical.Transform;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// 冒頭の月の分割した地面（CosmicPlanetSurface、COSMIC-PRECISION-001）: 保存済みの Scene で、月と同じ位置・向きの倍率 1 の
    /// Logical Transform に付き、パッチ用のシェーダーの材質・視点（主カメラ）・隠す球（月の Renderer）・月の半径が設定されていること。
    /// </summary>
    public sealed class CosmicPlanetSurfaceTests{
        [Test]
        public void MoonSurfaceIsConfiguredOnTheMoonPose(){
            Scene scene=EditorSceneManager.OpenScene(CosmicScaleSceneBuilder.ScenePath,OpenSceneMode.Additive);
            try{
                CosmicPlanetSurface surface=null;int count=0;
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(CosmicPlanetSurface candidate in root.GetComponentsInChildren<CosmicPlanetSurface>(true)){surface=candidate;count++;}
                }
                Assert.That(count,Is.EqualTo(1),"分割した地面で描くのは冒頭の月だけです。");
                CosmicEntry moon=CosmicCatalog.Find("Moon");
                Assert.That(surface.RadiusMeters,Is.EqualTo(moon.RadiusMeters));
                Assert.That(surface.Material,Is.Not.Null);
                Assert.That(surface.Material.shader.name,Is.EqualTo("Omni/CosmicScale/CosmicPlanetPatch"));
                Assert.That(surface.Viewer,Is.Not.Null);
                Assert.That(surface.Viewer.GetComponent<Camera>(),Is.Not.Null,"視点は主カメラです。");

                Assert.That(surface.LegacyRenderers.Count,Is.EqualTo(1));
                MeshRenderer sphere=surface.LegacyRenderers[0];
                Assert.That(sphere,Is.Not.Null);
                Assert.That(sphere.sharedMaterial.shader.name,Is.EqualTo("Omni/CosmicScale/CosmicPlanetLit").Or.EqualTo("Omni/CosmicScale/Graph/CosmicMoon"),"Play 中に隠すのは月の球です。");
                // パッチの材質は、月の球の材質と同じ値（段の番号・種類・画像）を持ちます（見た目を変えない）。
                Assert.That(surface.Material.GetVector("_CosmicBody"),Is.EqualTo(sphere.sharedMaterial.GetVector("_CosmicBody")));
                Assert.That(surface.Material.GetTexture("_BaseMap"),Is.SameAs(sphere.sharedMaterial.GetTexture("_BaseMap")));

                // 月の球（倍率 = 直径）と同じ位置・向きで、倍率は 1（パッチの頂点はメートル）。
                var surfacePose=surface.GetComponent<LogicalTransform>();
                var moonPose=sphere.GetComponent<LogicalTransform>();
                Assert.That(surfacePose,Is.Not.Null);Assert.That(moonPose,Is.Not.Null);
                Assert.That(surfacePose.LocalPosition,Is.EqualTo(moonPose.LocalPosition));
                Assert.That(surfacePose.LocalRotation,Is.EqualTo(moonPose.LocalRotation));
                Assert.That(surfacePose.LocalScale,Is.EqualTo(Omni.Logical.Vector3.One));
                Assert.That(surface.transform.parent,Is.SameAs(sphere.transform.parent));

                // 最初の視点の真下へ事前に分割するための向きが求まります（Logical の差のまま）。
                Assert.That(CosmicPlanetSurface.TryGetViewerDirection(surface.Viewer,surfacePose,out Vector3 direction),Is.True);
                Assert.That(direction.magnitude,Is.EqualTo(1f).Within(1e-4f));
                Assert.That(scene.isDirty,Is.False);
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
