using NUnit.Framework;
using UnityEngine;
namespace VirtualGeometry.World.Tests{
    public sealed class PlanetNoiseShadingTests{
        [Test]
        public void SeparatingNoiseShadingKeepsEveryGeometryHeightAndBoundUnchanged(){
            var a=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,1737400,64,0.5,0.8,1,71);
            var b=new PlanetAmplifiedHeightProvider(a,1737400,1,0.05,0.8,0.03125,92);
            var split=PlanetNoiseShadingSource.Create(b,16);
            Assert.That(split,Is.InstanceOf<IThreadSafePlanetHeightProvider>());
            Assert.That(split.MaximumAbsoluteHeightMeters,Is.EqualTo(b.MaximumAbsoluteHeightMeters));
            foreach(double spacing in new[]{0.0,0.01,0.25,1,4,32}){
                for(int i=0;i<30;i++){
                    Vector3 direction=new Vector3(0.13f+i*0.01f,1,0.27f).normalized;
                    Assert.That(split.SampleHeightMeters(direction.x,direction.y,direction.z,spacing),Is.EqualTo(b.SampleHeightMeters(direction.x,direction.y,direction.z,spacing)));
                    Assert.That(split.SampleShadingHeightMeters(direction.x,direction.y,direction.z,spacing),Is.Zero);
                }
            }
        }
        [Test]
        public void EveryOctaveHasItsOwnExactLatticeAnchorAndTheCacheCanBeEvicted(){
            var layer=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,1737400,64,0.5,0.8,1,71);
            var split=PlanetNoiseShadingSource.Create(layer,2);
            var block=new MaterialPropertyBlock();
            for(int x=0;x<8;x++){
                var key=new PlanetCellKey(0,3,new PlanetCellCoordinate((ulong)x,0),PlanetCellCoordinate.Zero);
                split.WriteProperties(in key,1,block);
                var info=block.GetVector("_VGNoiseShadingInfo");
                var b=block.GetVectorArray("_VGNoiseShadingB");var d=block.GetVectorArray("_VGNoiseShadingD");
                Assert.That(info.x,Is.EqualTo(layer.Octaves));
                for(int k=0;k<layer.Octaves;k++){
                    Assert.That(b[k].z,Is.EqualTo(k));Assert.That(b[k].w,Is.EqualTo(1));
                    Assert.That(d[k].x,Is.EqualTo((float)layer.OctaveWavelength(k)));
                    Assert.That(d[k].y,Is.EqualTo((float)layer.OctaveAmplitude(k)));
                }
            }
        }
    }
}
