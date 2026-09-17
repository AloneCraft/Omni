using NUnit.Framework;
using Omni.Core;

namespace Omni.Galaxy.Tests{
    public sealed class GalaxyPlayerInputAcceptanceContractTests{
        [Test]
        public void TryResolveTimeline_UsesOneChangingShotFromFarToNear(){
            Omni.Galaxy.GalaxyShowDefinition show=
                UnityEngine.ScriptableObject.CreateInstance<Omni.Galaxy.GalaxyShowDefinition>();
            try{
                Omni.Galaxy.GalaxyShot staticShot=
                    CreateShot("Static","Moon",2.0,4.0f,4.0f);
                Omni.Galaxy.GalaxyShot changingShot=
                    CreateShot("Pair_MoonEarth","Moon",10.0,8.0f,2.0f);
                show.Configure("Acceptance",new[]{staticShot,changingShot});

                bool resolved=GalaxyPlayerInputAcceptanceContract.TryResolveTimeline(
                    show,out GalaxyPlayerInputAcceptanceTimeline timeline,out string failure);

                Assert.That(resolved,Is.True,failure);
                Assert.That(timeline.TargetIsland,Is.EqualTo("Pair_MoonEarth"));
                Assert.That(timeline.TargetBody,Is.EqualTo("Moon"));
                Assert.That(timeline.BeforeTime,Is.EqualTo(3.2).Within(1e-9));
                Assert.That(timeline.WheelTime,Is.EqualTo(7.0).Within(1e-9));
                Assert.That(timeline.FocusTime,Is.EqualTo(10.8).Within(1e-9));
            }finally{
                UnityEngine.Object.DestroyImmediate(show);
            }
        }

        [Test]
        public void TryResolveTimeline_RejectsShowWithoutChangingDistance(){
            Omni.Galaxy.GalaxyShowDefinition show=
                UnityEngine.ScriptableObject.CreateInstance<Omni.Galaxy.GalaxyShowDefinition>();
            try{
                show.Configure("Static",new[]{CreateShot("Lineup","Earth",5.0,3.0f,3.0f)});

                bool resolved=GalaxyPlayerInputAcceptanceContract.TryResolveTimeline(
                    show,out GalaxyPlayerInputAcceptanceTimeline _,out string failure);

                Assert.That(resolved,Is.False);
                Assert.That(failure,Does.Contain("changing distance"));
            }finally{
                UnityEngine.Object.DestroyImmediate(show);
            }
        }

        private static Omni.Galaxy.GalaxyShot CreateShot(
            string island,string body,double duration,float startDistance,float endDistance){
            Assert.That(Omni.Logical.Scalar.TryFromFloat(startDistance,out Omni.Logical.Scalar start),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(endDistance,out Omni.Logical.Scalar end),Is.True);
            return new Omni.Galaxy.GalaxyShot{
                TargetIsland=island,
                TargetBody=body,
                DurationSeconds=duration,
                StartDistanceRadii=start,
                EndDistanceRadii=end,
            };
        }
    }
}
