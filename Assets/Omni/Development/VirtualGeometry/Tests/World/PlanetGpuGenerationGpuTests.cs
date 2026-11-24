using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World.Tests{
    /// <summary>生成kernelの位置・別の陰影高さ・bounds・slot境界を実GPUで検査する。オフラインでは実行しない。</summary>
    public sealed class PlanetGpuGenerationGpuTests{
        private static readonly VirtualGeometryPackedVertex Canary=new VirtualGeometryPackedVertex(new Vector3(8123,9431,-317),Vector3.up,new Vector2(91,87));
        private static ComputeShader Shader(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute GPU unavailable; generation unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");Assert.That(shader,Is.Not.Null);return shader;
        }
        private static void Dispatch(ComputeShader shader,int n,int pool,PlanetGpuGenerationTask[] tasks,PlanetGpuCubicPatch[] patches,int patchCount,
            VirtualGeometryPackedVertex[] vertices,Vector4[] bounds,PlanetGpuGenerationResult[] results){
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,tasks.Length,96))
            using(var basis=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,patches.Length),80))
            using(var octave=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,64))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,vertices.Length,32))
            using(var cluster=new GraphicsBuffer(GraphicsBuffer.Target.Structured,bounds.Length,16))
            using(var status=new GraphicsBuffer(GraphicsBuffer.Target.Structured,results.Length,48)){
                input.SetData(tasks);basis.SetData(patches);octave.SetData(new PlanetGpuGenerationOctave[1]);output.SetData(vertices);cluster.SetData(bounds);status.SetData(results);
                int kernel=shader.FindKernel("Generate");shader.SetBuffer(kernel,"_Tasks",input);shader.SetBuffer(kernel,"_Patches",basis);shader.SetBuffer(kernel,"_Octaves",octave);shader.SetBuffer(kernel,"_Vertices",output);shader.SetBuffer(kernel,"_ClusterBounds",cluster);shader.SetBuffer(kernel,"_Results",status);
                shader.SetInt("_TaskCount",tasks.Length);shader.SetInt("_PatchCount",patchCount);shader.SetInt("_OctaveCount",0);shader.SetInt("_PoolSlots",pool);shader.SetInt("_GridQuads",n);shader.SetInt("_CompactOutput",0);shader.SetInt("_OutputVertexSlots",pool);
                shader.Dispatch(kernel,tasks.Length,1,1);output.GetData(vertices);cluster.GetData(bounds);status.GetData(results);
            }
        }
        [TestCase(8)] [TestCase(16)]
        public void SixFacesUseSparseSlotsAndMatchCpuGeometryShadingAndClusterBounds(int n){
            const float radius=1737400;const int level=26,pool=12;var shader=Shader();LogicalScalar.TryFromFloat(radius,out var r);
            var tasks=new PlanetGpuGenerationTask[6];var frames=new PlanetCellFrame[6];
            for(int face=0;face<6;face++){
                var key=new PlanetCellKey(face,level,new PlanetCellCoordinate((1UL<<level)/3,0),new PlanetCellCoordinate((1UL<<level)/2,0));
                Assert.That(PlanetCellFrame.TryCreate(in key,in r,out var sphere),Is.True);Assert.That(sphere.TryWithHeightShift(9.75f,out frames[face]),Is.True);
                float spacing=(float)(radius*Math.PI*.5*Math.Pow(2,-level)/n);tasks[face]=PlanetGpuGenerationTask.Create(in frames[face],radius,n,face*2+1,123,spacing*2,.25f,.5f,0,1,1,1,0,0,poolEpoch:1,dispatchSerial:0x9abcffffu+(uint)face*1001u);
            }
            var geometry=new PlanetGpuCubicPatch{MinI=-1,MinJ=-1,MaxIExclusive=n+2,MaxJExclusive=n+2,C0=new Vector4(0,.04f,0,0),C1=new Vector4(.03f,0,0,0)};
            var shading=geometry;shading.C0=new Vector4(0,.01f,0,0);shading.C1=new Vector4(.02f,0,0,0);
            int stride=(n+1)*(n+5),clusters=(n/8)*(n/8)+4*(n/8);var vertices=new VirtualGeometryPackedVertex[pool*stride];for(int i=0;i<vertices.Length;i++){vertices[i]=Canary;}
            var bounds=new Vector4[pool*clusters];for(int i=0;i<bounds.Length;i++){bounds[i]=new Vector4(8123,9431,-317,0);}var results=new PlanetGpuGenerationResult[6];
            Dispatch(shader,n,pool,tasks,new[]{geometry,shading},2,vertices,bounds,results);
            var layout=new VirtualGeometryGridLayout(n,8);var builder=new PlanetCellMeshBuilder(n);int ring=n+3;var heights=new double[ring*ring];var shades=new double[ring*ring];
            for(int j=-1;j<=n+1;j++){for(int i=-1;i<=n+1;i++){heights[(j+1)*ring+i+1]=10+.03*(i-n*.5)+.04*(j-n*.5);shades[(j+1)*ring+i+1]=10.25+.02*(i-n*.5)+.01*(j-n*.5);}}
            for(int face=0;face<6;face++){
                Assert.That(results[face].Identity.x,Is.EqualTo((uint)(face*2+1)));Assert.That(results[face].Identity.y,Is.EqualTo(123));Assert.That(results[face].Identity.z,Is.Zero);Assert.That(results[face].Identity.w,Is.EqualTo(tasks[face].NoiseRange.z));
                Assert.That(results[face].TryGetDispatchSerial(out uint serial),Is.True);Assert.That(serial,Is.EqualTo(tasks[face].NoiseRange.w));
                var expected=new VirtualGeometryPackedVertex[stride];Assert.That(builder.BuildFromHeights(in frames[face],radius,heights,shades,tasks[face].Height.w,tasks[face].FaceRange,expected,0,out var whole,out _,out _),Is.True);
                float tolerance=radius*Mathf.PI*.5f*MathF.Pow(2,-level)*1e-5f;int start=(face*2+1)*stride;
                for(int i=0;i<stride;i++){Assert.That(Vector3.Distance(vertices[start+i].Position,expected[i].Position),Is.LessThan(tolerance));Assert.That(Vector3.Angle(vertices[start+i].Normal,expected[i].Normal),Is.LessThan(.05f));Assert.That(vertices[start+i].UV,Is.EqualTo(expected[i].UV));}
                var expectedBounds=new Vector4[clusters];PlanarGridPage.ComputeClusterBounds(expected,0,expectedBounds,layout);
                for(int c=0;c<clusters;c++){Vector4 actual=bounds[(face*2+1)*clusters+c];Assert.That(Vector4.Distance(actual,expectedBounds[c]),Is.LessThan(tolerance*2));}
                Assert.That(Vector4.Distance(results[face].Bounds,whole),Is.LessThan(tolerance*2));
            }
            for(int slot=0;slot<pool;slot+=2){for(int v=0;v<stride;v++){Assert.That(vertices[slot*stride+v].Position,Is.EqualTo(Canary.Position));}}
        }
        [TestCase(8,0)] [TestCase(8,1)] [TestCase(8,2)] [TestCase(8,3)] [TestCase(8,4)]
        [TestCase(16,0)] [TestCase(16,1)] [TestCase(16,2)] [TestCase(16,3)] [TestCase(16,4)]
        public void NonFiniteHeightOrArithmeticOverflowCannotPublishReadyGeometry(int n,int invalid){
            var shader=Shader();const int pool=2;LogicalScalar.TryFromFloat(128,out var r);
            var key=new PlanetCellKey(4,5,new PlanetCellCoordinate(10,0),new PlanetCellCoordinate(10,0));
            Assert.That(PlanetCellFrame.TryCreate(in key,in r,out var frame),Is.True);
            var task=PlanetGpuGenerationTask.Create(in frame,128,n,0,1,1,0,0,0,1,0,0,0,0,poolEpoch:1,dispatchSerial:73);
            var patch=new PlanetGpuCubicPatch{MinI=-1,MinJ=-1,MaxIExclusive=n+2,MaxJExclusive=n+2};
            // 最初の3つは不正な係数、残りは有限入力どうしの演算で生じるoverflow。
            if(invalid==0){patch.C0.x=float.NaN;}
            else if(invalid==1){patch.C0.x=float.PositiveInfinity;}
            else if(invalid==2){patch.C0.x=float.NegativeInfinity;}
            else if(invalid==3){patch.C1.x=float.MaxValue;}
            else{task.Height.x=float.MaxValue;task.Height.y=float.MaxValue;}
            int stride=(n+1)*(n+5),clusters=n/8*(n/8)+4*(n/8);
            var vertices=new VirtualGeometryPackedVertex[pool*stride];for(int i=0;i<vertices.Length;i++){vertices[i]=Canary;}
            var bounds=new Vector4[pool*clusters];var result=new PlanetGpuGenerationResult[1];
            Dispatch(shader,n,pool,new[]{task},new[]{patch},1,vertices,bounds,result);
            Console.WriteLine("non-finite generation n="+n+" input="+invalid+" status="+result[0].Identity.z+" bounds="+result[0].Bounds);
            Assert.That(result[0].Identity.z,Is.Not.Zero,"Non-finite generation must fail before ready publication.");
            Assert.That(result[0].TryGetDispatchSerial(out uint serial),Is.True);Assert.That(serial,Is.EqualTo(73));
            // 失敗した書込み先は未公開のままにし、隣のslotには一切書かない。
            for(int i=stride;i<vertices.Length;i++){Assert.That(vertices[i].Position,Is.EqualTo(Canary.Position));}
        }
        [TestCase(false)] [TestCase(true)]
        public void InvalidTaskReturnsFailureWithoutWritingAnyPoolSlot(bool badSlot){
            var shader=Shader();const int n=8,pool=2;LogicalScalar.TryFromFloat(128,out var r);var key=PlanetCellKey.Root(4);PlanetCellFrame.TryCreate(in key,in r,out var frame);
            var task=PlanetGpuGenerationTask.Create(in frame,128,n,0,1,1,0,0,0,0,0,0,0,0,poolEpoch:1,dispatchSerial:uint.MaxValue);if(badSlot){task.Identity.x=99;}else{task.Height.x=float.NaN;}
            var vertices=new VirtualGeometryPackedVertex[pool*117];for(int i=0;i<vertices.Length;i++){vertices[i]=Canary;}
            var bounds=new Vector4[pool*5];var result=new PlanetGpuGenerationResult[1];Dispatch(shader,n,pool,new[]{task},new PlanetGpuCubicPatch[1],0,vertices,bounds,result);
            Assert.That(result[0].Identity.z,Is.Not.Zero);foreach(var vertex in vertices){Assert.That(vertex.Position,Is.EqualTo(Canary.Position));}
            Assert.That(result[0].TryGetDispatchSerial(out uint serial),Is.True);Assert.That(serial,Is.EqualTo(uint.MaxValue));
        }
    }
}
