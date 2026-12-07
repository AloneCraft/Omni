using NUnit.Framework;
using Omni.Earth;
using Omni.SolarSystem.Surface;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.Earth.Tests{
    /// <summary>SolarSystem の地球の地面の高さを、デモ共通の地球(Demos/Shared/Earth)の高さにする供給元(SolarSharedEarthHeights)。</summary>
    public sealed class EarthSolarSystemHeightTests{
        [Test]
        public void CaptureReturnsNullWhenTheHeightGridDoesNotMatch(){
            var wrong=new TextAsset("not a height grid");
            Assert.That(SolarSharedEarthHeights.Capture(wrong,null,null,null,null),Is.Null);
            Assert.That(SolarSharedEarthHeights.Capture(null,null,null,null,null),Is.Null);
            Object.DestroyImmediate(wrong);
        }

        [Test]
        public void FactoryReadsTheSharedEarthData(){
            // 実際の資産(Git LFS)で、工場がアルプスの実在の標高を返すこと(粗い GEBCO の約 14 km の格子より細かい起伏が出る)
            var heightAsset=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(Omni.Earth.Editor.EarthSceneBuilder.HeightPath);
            var coarse=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(Omni.Earth.Editor.EarthSceneBuilder.AlpsCoarsePath);
            Assert.That(heightAsset,Is.Not.Null);
            Assert.That(coarse,Is.Not.Null);
            SolarSharedEarthHeights factory=SolarSharedEarthHeights.Capture(heightAsset,coarse,
                UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(Omni.Earth.Editor.EarthSceneBuilder.AlpsFinePath),
                UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(Omni.Earth.Editor.EarthSceneBuilder.AlpsLakesPath),
                UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(Omni.Earth.Editor.EarthSceneBuilder.AlpsRiversPath));
            Assert.That(factory,Is.Not.Null);
            IThreadSafePlanetHeightProvider heights=factory.Create(EarthDefinition.RadiusMeters,()=>false);
            Assert.That(heights,Is.Not.Null);
            // ベルニナ(46.4°N 9.9°E)の近くは、実在の標高で 3,000 m を超える峰がある
            EarthDefinition.Direction(46.38,9.88,out double x,out double y,out double z);
            Assert.That(heights.SampleHeightMeters(x,y,z,0),Is.GreaterThan(2000));
            // 同じ引数には同じ値(複数のスレッドから読める供給元)
            Assert.That(heights.SampleHeightMeters(x,y,z,0),Is.EqualTo(heights.SampleHeightMeters(x,y,z,0)));
            // 半径が違えば作らない(高さと形の半径がずれる)
            Assert.That(factory.Create(EarthDefinition.RadiusMeters*2,()=>false),Is.Null);
            // 取り消されたら作らない
            Assert.That(factory.Create(EarthDefinition.RadiusMeters,()=>true),Is.Null);
        }
    }
}
