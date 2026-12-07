using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;
using Vector3=UnityEngine.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>生成kernelのfloat計算を、既存のdoubleメッシュ生成と比較する。GPU実行とは区別する。</summary>
    public sealed class PlanetGpuGenerationTests{
        private static float Dot(Vector3 a,Vector3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        private static Vector3 Normalize(Vector3 p)=>p/MathF.Sqrt(Dot(p,p));
        private static void Point(PlanetGpuGenerationTask task,int i,int j,out Vector3 offset,out Vector3 direction,out Vector3 center){
            int face=(int)task.Identity.w,n=(int)task.Identity.z;var normal=(Vector3)CubeSphere.Normal(face);var u=(Vector3)CubeSphere.U(face);var v=(Vector3)CubeSphere.V(face);
            float a=MathF.Tan((i-n*.5f)*task.Sphere.w),b=MathF.Tan((j-n*.5f)*task.Sphere.w);
            float du=a*(1+task.Sphere.x*task.Sphere.x)/(1-task.Sphere.x*a),dv=b*(1+task.Sphere.y*task.Sphere.y)/(1-task.Sphere.y*b);
            Vector3 p=normal+u*task.Sphere.x+v*task.Sphere.y,d=u*du+v*dv,q=p+d;
            float l0=MathF.Sqrt(Dot(p,p)),l=MathF.Sqrt(Dot(q,q)),c=(2*Dot(p,d)+Dot(d,d))/(l*l0*(l+l0));
            offset=(d/l-p*c)*task.Sphere.z;direction=q/l;center=p/l0;
        }
        private static long Integer(uint low,uint high)=>unchecked((long)(((ulong)high<<32)|low));
        private static VirtualGeometryPackedVertex[] FloatModel(PlanetGpuGenerationTask task,PlanetGpuGenerationOctave[] octaves){
            int n=(int)task.Identity.z,ring=n+3,side=n+1;var geometry=new Vector3[ring*ring];var shading=new Vector3[ring*ring];var shadingDelta=new float[ring*ring];
            for(int j=-1;j<=n+1;j++){for(int i=-1;i<=n+1;i++){
                Point(task,i,j,out var offset,out var direction,out var center);float gh=0,sh=0;
                foreach(var o in octaves){
                    var fraction=new Vector3(o.FractionAmplitude.x,o.FractionAmplitude.y,o.FractionAmplitude.z);
                    Assert.That(PlanetGpuNoiseDelta.TryEvaluate(Integer(o.XY.x,o.XY.y),Integer(o.XY.z,o.XY.w),Integer(o.ZSeedFlags.x,o.ZSeedFlags.y),o.ZSeedFlags.z,fraction,offset*o.Parameters.x,out float delta),Is.True);
                    delta*=o.FractionAmplitude.w;if((o.ZSeedFlags.w&1)!=0){gh+=delta;}if((o.ZSeedFlags.w&2)!=0){sh+=delta;}
                }
                int k=(j+1)*ring+i+1;geometry[k]=offset*(1+(task.Height.x+task.Height.y+gh)/task.Sphere.z)+center*gh;shading[k]=offset*(1+(task.Height.x+task.Height.z+sh)/task.Sphere.z);shadingDelta[k]=sh;
            }}
            var result=new VirtualGeometryPackedVertex[side*(n+5)];int grid=side*side;
            for(int vertex=0;vertex<result.Length;vertex++){
                int i,j;if(vertex<grid){i=vertex%side;j=vertex/side;}else{int edge=(vertex-grid)/side,t=(vertex-grid)%side;i=edge==1?n:edge==3?0:t;j=edge==0?0:edge==2?n:t;}
                int k=(j+1)*ring+i+1;float spacing=task.Sphere.z*task.Sphere.w;
                Vector3 du=(shading[k+1]-shading[k-1])/spacing,dv=(shading[k+ring]-shading[k-ring])/spacing;
                float hu=(shadingDelta[k+1]-shadingDelta[k-1])/spacing,hv=(shadingDelta[k+ring]-shadingDelta[k-ring])/spacing;
                Point(task,i,j,out _,out var direction,out var center);Vector3 normal=Normalize(Vector3.Cross(dv,du)+hv*Vector3.Cross(center,du)+hu*Vector3.Cross(dv,center));
                Vector3 position=geometry[k]+center*task.Height.y;if(vertex>=grid){position-=direction*task.Height.w;}
                result[vertex]=new VirtualGeometryPackedVertex(position,normal,new Vector2(task.FaceRange.x+i*task.FaceRange.z/n,task.FaceRange.y+j*task.FaceRange.z/n));
            }
            return result;
        }
        [TestCase(8,128f,0)] [TestCase(8,128f,8)] [TestCase(16,128f,26)]
        [TestCase(8,1737400f,20)] [TestCase(16,1737400f,26)] [TestCase(16,1737400f,8)]
        public void FloatGenerationMatchesCpuPositionsNormalsAndSkirts(int n,float radius,int level){
            var layer=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,radius,7600,30,.87,.001,381);
            LogicalScalar.TryFromFloat(radius,out var r);double maximumPositionQuads=0,maximumAngle=0;
            for(int face=0;face<6;face++){
                ulong extent=1UL<<level,x=(extent-1)/3,y=(extent-1)*2/3;var key=new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));
                Assert.That(PlanetCellFrame.TryCreate(in key,in r,out var sphere),Is.True);float spacing=(float)(radius*Math.PI*.5*Math.Pow(2,-level)/n);
                double h=PlanetCellMeshBuilder.CenterHeight(in sphere,layer,spacing);Assert.That(sphere.TryWithHeightShift((float)h,out var frame),Is.True);
                PlanetCellMeshBuilder.CenterDirection(in frame,out double ux,out double uy,out double uz);var octaves=new List<PlanetGpuGenerationOctave>();double center=0;
                for(int octave=0;octave<layer.Octaves;octave++){
                    if(PlanetAmplifiedHeightProvider.BandWeight(layer.OctaveWavelength(octave),spacing)<=0){continue;}
                    Assert.That(PlanetGpuGenerationOctave.TryCreate(layer,octave,ux,uy,uz,spacing,3,out var o,out double value),Is.True);octaves.Add(o);center+=value;
                }
                float residual=(float)(center-frame.HeightShift),skirt=spacing*2;
                var task=PlanetGpuGenerationTask.Create(in frame,radius,n,0,1,skirt,residual,residual,0,0,0,0,0,octaves.Count);
                var actual=FloatModel(task,octaves.ToArray());var builder=new PlanetCellMeshBuilder(n);var expected=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                Assert.That(builder.Build(in frame,radius,layer,spacing,skirt,task.FaceRange,expected,0,out _,out _,out _),Is.True);
                for(int i=0;i<expected.Length;i++){
                    double dx=actual[i].Position.x-expected[i].Position.x,dy=actual[i].Position.y-expected[i].Position.y,dz=actual[i].Position.z-expected[i].Position.z;
                    maximumPositionQuads=Math.Max(maximumPositionQuads,Math.Sqrt(dx*dx+dy*dy+dz*dz)/spacing);
                    Vector3 a=actual[i].Normal,b=expected[i].Normal;double dot=(double)a.x*b.x+(double)a.y*b.y+(double)a.z*b.z;
                    double aa=(double)a.x*a.x+(double)a.y*a.y+(double)a.z*a.z,bb=(double)b.x*b.x+(double)b.y*b.y+(double)b.z*b.z;
                    maximumAngle=Math.Max(maximumAngle,Math.Acos(Math.Clamp(dot/Math.Sqrt(aa*bb),-1,1))*180/Math.PI);
                }
            }
            Console.WriteLine("generation float n="+n+" radius="+radius+" level="+level+" maxPositionErrorQuads="+maximumPositionQuads.ToString("R")+" maxNormalErrorDegrees="+maximumAngle.ToString("R"));
            Assert.That(maximumPositionQuads,Is.LessThan(n*1e-5));Assert.That(maximumAngle,Is.LessThan(.05));
        }
        [Test]
        public void GenerationRecordsMatchTheirShaderStride(){
            Assert.That(Marshal.SizeOf<PlanetGpuGenerationOctave>(),Is.EqualTo(64));Assert.That(Marshal.SizeOf<PlanetGpuGenerationTask>(),Is.EqualTo(96));Assert.That(Marshal.SizeOf<PlanetGpuGenerationResult>(),Is.EqualTo(48));
            Assert.That(Marshal.OffsetOf<PlanetGpuGenerationTask>(nameof(PlanetGpuGenerationTask.Sphere)).ToInt32(),Is.EqualTo(48));
        }
        [Test]
        public void NoiseOriginKeepsSignedHighBitsAndTheCpuCenterValue(){
            var layer=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,1e12,.001,.03,.8,.001,19);
            Assert.That(PlanetGpuGenerationOctave.TryCreate(layer,0,.3,-.4,.8,.0001,3,out var octave,out double center),Is.True);
            Assert.That(Integer(octave.XY.x,octave.XY.y),Is.EqualTo((long)Math.Floor((.3*1e12)/.001)));
            Assert.That(Integer(octave.XY.z,octave.XY.w),Is.EqualTo((long)Math.Floor((-.4*1e12)/.001)));
            double expected=.03*PlanetGradientNoise.Sample((.3*1e12)/.001,(-.4*1e12)/.001,(.8*1e12)/.001,layer.OctaveSeed(0));Assert.That(center,Is.EqualTo(expected).Within(1e-15));
            Assert.That(PlanetGpuGenerationOctave.TryCreate(layer,0,.3,-.4,.8,1,3,out _,out _),Is.False);
        }
        [Test]
        public void TaskRejectsTheUnsupportedGridBeforeDispatch(){
            LogicalScalar.TryFromFloat(128,out var radius);var key=PlanetCellKey.Root(4);PlanetCellFrame.TryCreate(in key,in radius,out var frame);
            Assert.Throws<ArgumentOutOfRangeException>(()=>PlanetGpuGenerationTask.Create(in frame,128,64,0,1,1,0,0,0,0,0,0,0,0));
        }
    }
}
