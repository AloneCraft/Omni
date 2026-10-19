using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ParallaxMeasure.Editor;

namespace ParallaxMeasure.Tests{
    /// <summary>
    /// 測定 Scene(ParallaxMeasure.unity)の構成と、Edit Mode での「測定」ボタン相当(<see cref="ParallaxMeasureRig.Measure"/>)を確かめる。
    /// 開いている Scene は閉じない(追加で開いて、確認したら閉じる)。
    /// </summary>
    public sealed class ParallaxSceneTests{
        Scene scene;

        [SetUp]
        public void SetUp(){
            // 生成済みの Scene を確かめる。無いときだけ作る(未保存の Scene が開いていると追加で作れない。その場合は先に保存するか閉じる)。
            if(AssetDatabase.LoadAssetAtPath<SceneAsset>(ParallaxMeasureSceneBuilder.ScenePath)==null){ParallaxMeasureSceneBuilder.BuildScene();}
            scene=EditorSceneManager.OpenScene(ParallaxMeasureSceneBuilder.ScenePath,OpenSceneMode.Additive);
        }

        [TearDown]
        public void TearDown(){
            if(scene.IsValid()){EditorSceneManager.CloseScene(scene,true);}
        }

        static ParallaxMeasureRig FindRig(Scene s){
            foreach(GameObject root in s.GetRootGameObjects()){
                var rig=root.GetComponent<ParallaxMeasureRig>();
                if(rig!=null){return rig;}
            }
            return null;
        }

        [Test]
        public void SceneHasGroundCameraAndRigWired(){
            ParallaxMeasureRig rig=FindRig(scene);
            Assert.That(rig,Is.Not.Null);
            Assert.That(rig.Camera,Is.Not.Null);
            Assert.That(rig.Ground,Is.Not.Null);
            Material material=rig.Ground.sharedMaterial;
            Assert.That(material,Is.Not.Null,"地面の材質が保存されている(実行時の複製ではない)");
            Assert.That(AssetDatabase.Contains(material),Is.True);
            Assert.That(material.shader.name,Is.EqualTo(ParallaxBench.ShaderName));
            Assert.That(rig.Ground.GetComponent<MeshFilter>().sharedMesh,Is.Not.Null);
            Assert.That(rig.Camera.CompareTag("MainCamera"),Is.True);
        }

        [Test]
        public void EyeHeightsCoverTheRequestedRange(){
            Assert.That(ParallaxMeasureRig.EyeHeights[0],Is.EqualTo(0.1f));
            Assert.That(ParallaxMeasureRig.EyeHeights[ParallaxMeasureRig.EyeHeights.Length-1],Is.EqualTo(2f));
            ParallaxMeasureRig rig=FindRig(scene);
            float previous=-1f;
            for(int i=0;i<ParallaxMeasureRig.EyeHeights.Length;i++){
                rig.EyeIndex=i;rig.Apply();
                Assert.That(rig.Camera.transform.position.y,Is.EqualTo(ParallaxMeasureRig.EyeHeights[i]).Within(1e-5f));
                Assert.That(rig.Camera.transform.position.y,Is.GreaterThan(previous));
                previous=rig.Camera.transform.position.y;
            }
        }

        [Test]
        public void MeasureInEditModeReportsWithoutChangingTheMaterialAsset(){
            ParallaxMeasureRig rig=FindRig(scene);
            Material asset=rig.Ground.sharedMaterial;
            float modeBefore=asset.GetFloat("_PGMode");
            rig.Mode=ParallaxMode.Pom;
            rig.EyeIndex=0;
            string report=rig.Measure();
            StringAssert.Contains("経路の一致",report);
            StringAssert.Contains("Single",report);
            StringAssert.Contains("Pom",report);
            StringAssert.DoesNotContain("測定に失敗",report);
            Assert.That(asset.GetFloat("_PGMode"),Is.EqualTo(modeBefore),"Edit Mode の測定が材質の資産を書き換えない");
            Assert.That(rig.Ground.sharedMaterial,Is.SameAs(asset),"地面の材質を実行時の複製へ差し替えない");
        }
    }
}
