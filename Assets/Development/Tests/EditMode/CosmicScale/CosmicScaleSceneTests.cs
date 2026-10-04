using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// 保存済みの CosmicScale の Scene を描いたときの性質: 降着円盤の粒子（ブラックホールの子）は製品の原点から遠い VFX の
    /// 精密な経路に載り（代理の Transform が原点の近くの印になる）、描いただけでは Scene が未保存にならないこと。
    /// </summary>
    public sealed class CosmicScaleSceneTests{
        [Test]
        public void AccretionParticlesTakeThePreciseVfxPathWithoutDirtyingTheScene(){
            Scene scene=EditorSceneManager.OpenScene(CosmicScaleSceneBuilder.ScenePath,OpenSceneMode.Additive);
            Camera camera=null;
            try{
                Assert.That(scene.isDirty,Is.False);
                CosmicScaleDirector director=null;
                foreach(GameObject root in scene.GetRootGameObjects()){
                    if(director==null){director=root.GetComponentInChildren<CosmicScaleDirector>(true);}
                }
                Assert.That(director,Is.Not.Null);
                camera=director.RenderCamera;
                Assert.That(camera,Is.Not.Null);

                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.ApplyForCamera(camera);

                int disks=0;
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(CosmicAccretionParticles particles in root.GetComponentsInChildren<CosmicAccretionParticles>(true)){
                        disks++;
                        Assert.That(particles.transform.parent.GetComponent<Omni.Logical.Transform>(),Is.Not.Null,
                            particles.name+" はブラックホールの Logical Transform の子です。");
                        // 印は ((番号 + 1)/64, −3/256, 7/1024) m（製品の RadialVfxAnchorTable）。通常の代理（原点）とは区別します。
                        Vector3 tag=particles.transform.position;
                        Assert.That(tag.x,Is.GreaterThan(0.01f).And.LessThan(0.6f),particles.name+" の代理は、精密な経路の印です。");
                        Assert.That(tag.y,Is.EqualTo(-3f/256f).Within(0.002f),particles.name);
                        Assert.That(tag.z,Is.EqualTo(7f/1024f).Within(0.002f),particles.name);
                    }
                }
                Assert.That(disks,Is.EqualTo(3),"はくちょう座A、OJ 287、TON 618。");
                Assert.That(scene.isDirty,Is.False,"描いただけで Scene を未保存にしてはいけません。");
            }finally{
                if(camera!=null){RadialGlobalRenderSystem.RestoreCameraOverrides(camera);}
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
                RadialGlobalRenderSystem.MarkDirty();
            }
        }
    }
}
