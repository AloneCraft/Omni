using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Scalar=Omni.Logical.Scalar;
namespace VirtualGeometry.World.Tests{
    public sealed class PlanetNoiseShadingGpuTests{
        [TestCase(0.01f)]
        [TestCase(0.25f)]
        [TestCase(4f)]
        public void TheSameSurfacePointHasTheSameNoiseNormalAcrossCellsFacesAndLevels(float pixelMeters){
            Assert.That(SystemInfo.supportsComputeShaders,Is.True);
            const double radius=1737400;
            var layer=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,radius,64,0.5,0.8,0.25,71);
            var profile=PlanetNoiseShadingSource.Create(layer,2);
            Assert.That(Scalar.TryFromDouble(radius,out Scalar r),Is.True);
            var key=new PlanetCellKey(0,15,PlanetCellCoordinate.Last(15),new PlanetCellCoordinate(16000,0));
            Assert.That(PlanetCellFrame.TryCreate(in key,in r,out PlanetCellFrame sourceFrame),Is.True);
            PlanetCellMeshBuilder.SpherePoint(in sourceFrame,64,radius,64,32,out double _,out double _,out double _,out double dx,out double dy,out double dz);
            var direction=new Vector3((float)dx,(float)dy,(float)dz);
            Vector3 expected=Reference(layer,dx*radius,dy*radius,dz*radius,direction,pixelMeters);
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetNoiseShadingParity.compute");
            Assert.That(shader,Is.Not.Null);
            int kernel=shader.FindKernel("Verify");
            using var output=new ComputeBuffer(1,16);
            shader.SetBuffer(kernel,"_Result",output);
            Vector3 first=default;int index=0;
            foreach(var cell in new[]{key,key.Neighbor(1),key.Parent()}){
                var block=new MaterialPropertyBlock();profile.WriteProperties(in cell,1,block);
                shader.SetVector("_VGNoiseShadingInfo",block.GetVector("_VGNoiseShadingInfo"));
                foreach(string suffix in new[]{"A","B","C","D"}){string name="_VGNoiseShading"+suffix;shader.SetVectorArray(name,block.GetVectorArray(name));}
                Assert.That(PlanetCellFrame.TryCreate(in cell,in r,out PlanetCellFrame frame),Is.True);
                PlanetCellMeshBuilder.CenterDirection(in frame,out double ux,out double uy,out double uz);
                shader.SetVector("_TestPosition",new Vector4((float)((dx-ux)*radius),(float)((dy-uy)*radius),(float)((dz-uz)*radius),pixelMeters));
                shader.SetVector("_TestDirection",direction);
                shader.Dispatch(kernel,1,1,1);
                var result=new Vector4[1];output.GetData(result);Vector3 actual=result[0];
                Assert.That(Vector3.Distance(actual,expected),Is.LessThan(0.002f),"CPU の勾配と一致: "+cell);
                if(index++==0){first=actual;}else{Assert.That(Vector3.Distance(actual,first),Is.LessThan(0.002f),"同じ点なら Cell・面・階層で陰影を変えない: "+cell);}
            }
        }
        private static Vector3 Reference(PlanetAmplifiedHeightProvider layer,double x,double y,double z,Vector3 up,double pixel){
            double gx=0,gy=0,gz=0;
            const double e=0.0001;
            for(int k=0;k<layer.Octaves;k++){
                double wave=layer.OctaveWavelength(k),weight=PlanetAmplifiedHeightProvider.BandWeight(wave,pixel);
                double a=weight*layer.OctaveAmplitude(k)/wave;
                double px=x/wave,py=y/wave,pz=z/wave;uint seed=layer.OctaveSeed(k);
                gx+=a*(PlanetGradientNoise.Sample(px+e,py,pz,seed)-PlanetGradientNoise.Sample(px-e,py,pz,seed))/(2*e);
                gy+=a*(PlanetGradientNoise.Sample(px,py+e,pz,seed)-PlanetGradientNoise.Sample(px,py-e,pz,seed))/(2*e);
                gz+=a*(PlanetGradientNoise.Sample(px,py,pz+e,seed)-PlanetGradientNoise.Sample(px,py,pz-e,seed))/(2*e);
            }
            var g=new Vector3((float)gx,(float)gy,(float)gz);g-=up*Vector3.Dot(up,g);
            return (up/Mathf.Max(Vector3.Dot(up,up),0.05f)-g).normalized;
        }
    }
}
