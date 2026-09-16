using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>EarthToMoonの実データ接続、負標高の接地、造成内の岩除外を検証します。</summary>
    public sealed class SurfaceIntegrationTests{
        [Test]
        public void EarthToMoonSource_UsesSharedNasaDataAndExplicitOverrides(){
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.EarthToMoon.EarthToMoonLunarSurface"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null);
            var method=type.GetMethod("CreateHeightSource",BindingFlags.Static|BindingFlags.Public);
            Assert.That(method,Is.Not.Null,"本体も共通評価器を構築する必要があります。");
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>("Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface/MoonProcedural.asset");
            var regional=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Data/sldem-0n-0e-344x344-meters.bytes");
            object[] arguments={definition,regional,"b0626f4be0f50ed008fa3ec2ba89b03093f35b89c434625cdde105cda79e8e06"};
            var source=(IProceduralSurfaceHeightSource)method.Invoke(null,arguments);
            long before=GC.GetAllocatedBytesForCurrentThread();
            var second=(IProceduralSurfaceHeightSource)method.Invoke(null,arguments);
            long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
            Assert.That(bytes,Is.LessThan(2*1024*1024),"66MBの全球標高をToArrayで複製しません。");
            Assert.That(source.HasHeightOverrides,Is.True);
            Assert.That(source.SampleHeightMeters(0,1,0),Is.EqualTo(-718.4874420166016).Within(1e-9));
            var direction=SurfaceHeightLayerTests.Direction(400,300);
            Assert.That(source.SampleHeightMeters(direction,0.5),Is.EqualTo(source.NaturalSource.SampleHeightMeters(direction,0.5)));
            Assert.That(source.CreateDerivedKey(definition.BaseDataHash,new SurfaceTileKey(0,18,131072,131072),128),
                Is.EqualTo(second.CreateDerivedKey(definition.BaseDataHash,new SurfaceTileKey(0,18,131072,131072),128)));
        }

        [Test]
        public void EarthToMoonRegionalData_PreservesNaturalDetailOutsideFacility(){
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.EarthToMoon.EarthToMoonLunarSurface"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null);
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>("Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface/MoonProcedural.asset");
            var regional=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Data/sldem-0n-0e-344x344-meters.bytes");
            var source=(IProceduralSurfaceHeightSource)type.GetMethod("CreateHeightSource").Invoke(null,
                new object[]{definition,regional,"b0626f4be0f50ed008fa3ec2ba89b03093f35b89c434625cdde105cda79e8e06"});
            double maxDetail=0;
            for(int x=60;x<=180;x+=5){
                var direction=SurfaceHeightLayerTests.Direction(x,30);
                double coarse=source.SampleHeightMeters(direction,128);
                foreach(double spacing in new[]{0.25,0.5}){
                    double expected=source.NaturalSource.SampleHeightMeters(direction,spacing)-source.NaturalSource.SampleBaseHeightMeters(direction);
                    maxDetail=Math.Max(maxDetail,Math.Abs(expected));
                    Assert.That(source.SampleHeightMeters(direction,spacing)-coarse,Is.EqualTo(expected).Within(1e-8),
                        "地域の実測標高を適用しても、小クレーターを消してはいけません。");
                }
            }
            Assert.That(maxDetail,Is.GreaterThan(0.01));
        }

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
