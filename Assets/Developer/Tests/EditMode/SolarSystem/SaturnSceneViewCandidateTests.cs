using System;
using NUnit.Framework;
using Omni.SolarSystem.Editor;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.SolarSystem.Tests
{
    /// <summary>環Scene入力とGame依存の不在を公開された位置結果で確認する候補。実UI/GPU試験の代用ではない。</summary>
    public sealed class SaturnSceneViewCandidateTests
    {
        private Scene scene,previous;
        private bool opened;
        [SetUp]
        public void LoadCanonicalScene()
        {
            Assert.That(Application.isPlaying,Is.False);
            previous=SceneManager.GetActiveScene();scene=SceneManager.GetSceneByPath(SolarSystemSceneBuilder.ScenePath);
            if(!scene.IsValid()||!scene.isLoaded){scene=EditorSceneManager.OpenScene(SolarSystemSceneBuilder.ScenePath,OpenSceneMode.Additive);opened=true;}
            SceneManager.SetActiveScene(scene);
        }
        [TearDown]
        public void RestoreScene()
        {
            if(previous.IsValid()&&previous.isLoaded)SceneManager.SetActiveScene(previous);
            if(opened&&scene.IsValid())EditorSceneManager.CloseScene(scene,true);
        }
        private SolarSystemBody Body(SolarBody wanted)
        {
            foreach(var root in scene.GetRootGameObjects())foreach(var body in root.GetComponentsInChildren<SolarSystemBody>(true))
                if(body.Body==wanted)return body;
            throw new InvalidOperationException("Missing fixture body");
        }
        [Test]
        public void EditedLogicalCenterIsUsedWithoutStartingGameDirector()
        {
            var inputs=new SolarSceneViewRingInputs(scene);Assert.That(inputs.TryCapture(out var before),Is.True,inputs.LastFailure);
            var saturn=Body(SolarBody.Saturn);L.Vector3 saved=saturn.Pose.LocalPosition;
            try
            {
                saturn.Pose.LocalPosition=SolarSystemMath.Add(saved,SolarSystemMath.Vector(37,0,0));
                Assert.That(inputs.TryCapture(out var after),Is.True,inputs.LastFailure);
                Assert.That(SolarSystemMath.Difference(after.Position(SolarBody.Saturn),before.Position(SolarBody.Saturn)).Length,Is.EqualTo(37).Within(.00001));
                Assert.That(after.Position(SolarBody.Earth),Is.EqualTo(before.Position(SolarBody.Earth)));
                Assert.That(after.TtSeconds,Is.EqualTo(SolarTime.UtcToTtSeconds(SolarSystemShading.EditEpochUtc)));
            }
            finally{saturn.Pose.LocalPosition=saved;}
        }
        [Test]
        public void DuplicateDetailedBodyInvalidatesCapturedGeneration()
        {
            var inputs=new SolarSceneViewRingInputs(scene);Assert.That(inputs.TryCapture(out _),Is.True,inputs.LastFailure);
            var duplicate=new GameObject("Saturn Scene candidate duplicate");SceneManager.MoveGameObjectToScene(duplicate,scene);
            try{duplicate.AddComponent<SolarSystemBody>().Configure(SolarBody.Saturn);Assert.That(inputs.TryCapture(out _),Is.False);}
            finally{UnityEngine.Object.DestroyImmediate(duplicate);}
            Assert.That(inputs.TryCapture(out _),Is.True,inputs.LastFailure);
        }
        [Test]
        public void SceneFrameDrivesIndependentRingPathAt24Meters()
        {
            var inputs=new SolarSceneViewRingInputs(scene);Assert.That(inputs.TryCapture(out var input),Is.True,inputs.LastFailure);
            var controller=new SolarSystemCameraController{Frames=input};
            controller.Place(SolarSystemMath.Add(input.Position(SolarBody.Saturn),SolarSystemMath.Vector(new Double3(0,0,-2e8))),Quaternion.identity);
            controller.TravelViaSaturnRing(input.RingRadiusMeters,input);
            for(int i=0;i<9*60;i++)controller.Update(new SolarSystemInputSnapshot{DeltaTime=1f/60},input);
            Double3 local=input.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(controller.Position,input.Position(SolarBody.Saturn));
            Assert.That(local.Y,Is.EqualTo(24).Within(.0001));Assert.That(controller.SaturnRingTravelStage,Is.EqualTo("Orbit"));
            Assert.That(controller.SaturnRingProximityWeight,Is.EqualTo(1));
        }
        [Test]
        public void SceneRendererRejectsMissingOwnerBeforeAllocatingLease()
        {
            Assert.Throws<ArgumentException>(()=>SolarSaturnRingRenderer.ForSceneView(null,()=>true));
        }
    }
}
