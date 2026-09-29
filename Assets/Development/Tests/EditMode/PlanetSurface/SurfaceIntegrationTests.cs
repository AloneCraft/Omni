using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>負標高の接地と、造成内の岩除外を検証します（デモの月面の実データ接続はEarthToMoonのテストが検証します）。</summary>
    public sealed class SurfaceIntegrationTests{
        [Test]
        public void GroundContact_UsesNegativeHeightAndPreservesAboveGroundPosition(){
            var type=typeof(ConstrainedSurfaceEvaluator).Assembly.GetType("Omni.PlanetSurface.SurfaceHeightContact");
            Assert.That(type,Is.Not.Null);
            var method=type.GetMethod("ClampRadius");
            var source=new LayeredSurfaceHeightSource(SurfaceHeightLayerTests.Natural(),
                (ISurfaceHeightOverride)SurfaceHeightLayerTests.Override((x,z)=>-718.5,"pad",55,45,20,true));
            const double radius=1737400;
            SurfaceVector Clamp(double altitude)=>(SurfaceVector)method.Invoke(null,new object[]{new SurfaceVector(0,radius+altitude,0),source,radius,1.7});
            Assert.That(Clamp(-720).Y,Is.EqualTo(radius-718.5+1.7).Within(1e-9));
            Assert.That(Clamp(-710).Y,Is.EqualTo(radius-710));
            Assert.That(SurfaceHeightContact.GetClearanceMeters(
                new SurfaceVector(0,radius-718.5+1.7,0),source,radius),Is.EqualTo(1.7).Within(1e-9));
            SurfaceVector projected=SurfaceHeightContact.SetClearanceMeters(
                new SurfaceVector(0,radius-710,0),source,radius,1.7);
            Assert.That(SurfaceHeightContact.GetClearanceMeters(projected,source,radius),
                Is.EqualTo(1.7).Within(1e-9));
        }

        [Test]
        public void RockExclusion_DoesNotChangeCandidatesOrDependOnQueryOrder(){
            var method=typeof(SurfaceRockField).GetMethod("IsAllowedBySurface",BindingFlags.Static|BindingFlags.Public);
            Assert.That(method,Is.Not.Null);
            var source=new LayeredSurfaceHeightSource(SurfaceHeightLayerTests.Natural(),
                (ISurfaceHeightOverride)SurfaceHeightLayerTests.Override((x,z)=>-718.5,"pad",55,45,20,true));
            bool Allowed(SurfaceRockCandidate rock)=>(bool)method.Invoke(null,new object[]{source,rock});
            int allowed=0;
            for(uint seed=1;seed<=200;seed++){
                var key=new SurfaceTileKey(0,20,(int)seed,0);
                Assert.That(Allowed(new SurfaceRockCandidate(key,new SurfaceVector(0,1,0),0.2,0,seed)),Is.False);
                Assert.That(Allowed(new SurfaceRockCandidate(key,SurfaceHeightLayerTests.Direction(80,0),0.2,0,seed)),Is.True);
                var feather=new SurfaceRockCandidate(key,SurfaceHeightLayerTests.Direction(45,0),0.2,0,seed);
                bool a=Allowed(feather);Allowed(new SurfaceRockCandidate(key,new SurfaceVector(0,1,0),0.2,0,seed));
                Assert.That(Allowed(feather),Is.EqualTo(a));
                if(a){allowed++;}
            }
            Assert.That(allowed,Is.InRange(60,140));
        }
    }
}
