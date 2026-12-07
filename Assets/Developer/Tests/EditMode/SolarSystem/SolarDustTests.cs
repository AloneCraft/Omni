using NUnit.Framework;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.SolarSystem.Tests{
    /// <summary>砂塵の相対座標は原点移動・巨大化後も同じ。製品の座標変換口を通して検証する。</summary>
    public sealed class SolarDustTests{
        [TestCase("0","500")][TestCase("1e20","500")]
        [TestCase("0","500000")][TestCase("1e20","500000")]
        [TestCase("0","500000000")][TestCase("1e20","500000000")]
        public void LocalObserverSurvivesTranslationAndScale(string origin,string metres){
            Assert.That(L.Scalar.TryParse(origin,out L.Scalar x),Is.True);Assert.That(L.Scalar.TryParse(metres,out L.Scalar scale),Is.True);
            var frame=new L.Position3(new L.Vector3(x,L.Scalar.Zero,L.Scalar.Zero));
            var rotation=SolarSystemMath.Rotation(Quaternion.Euler(12,37,8));
            Assert.That(L.Vector3.TryScale(SolarSystemMath.Vector(3,.08,-2),scale,out L.Vector3 offset),Is.True);
            Assert.That(L.Quaternion.TryRotate(rotation,offset,out L.Vector3 rotated),Is.True);
            Assert.That(L.Position3.TryAdd(frame,rotated,out L.Position3 observer),Is.True);
            Assert.That(SolarDustParticles.TryLocalObserver(frame,rotation,new L.Vector3(scale,scale,scale),observer,out Vector3 local),Is.True);
            Assert.That(Vector3.Distance(local,new Vector3(3,.08f,-2)),Is.LessThan(0.00001f));
        }
        [TestCase(0)][TestCase(-1)]
        public void InvalidScaleFailsClosed(float value){
            var scale=SolarSystemMath.Vector(value,value,value);
            Assert.That(SolarDustParticles.TryLocalObserver(L.Position3.Zero,SolarSystemMath.Rotation(Quaternion.identity),scale,L.Position3.Zero,out _),Is.False);
        }
        [Test]public void MissingAssetDoesNotReportReady(){
            var go=new GameObject("dust contract test");var camera=new GameObject("dust camera test");
            try{
                camera.AddComponent<L.Transform>();var observer=camera.AddComponent<Camera>();
                go.AddComponent<L.Transform>();go.AddComponent<UnityEngine.VFX.VisualEffect>();var dust=go.AddComponent<SolarDustParticles>();
                dust.Configure(observer,.035f,new Vector3(.006f,0,.001f));Assert.That(dust.Apply(),Is.False);Assert.That(dust.Ready,Is.False);
            }finally{Object.DestroyImmediate(go);Object.DestroyImmediate(camera);}
        }
    }
}
