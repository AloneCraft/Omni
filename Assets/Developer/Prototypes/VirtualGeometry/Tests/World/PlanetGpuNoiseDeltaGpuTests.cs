using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>微小差・複数lattice境界・64 bitの符号とcarryを実GPUで検査する。オフラインではコンパイルのみ。</summary>
    public sealed class PlanetGpuNoiseDeltaGpuTests{
        [StructLayout(LayoutKind.Sequential)] private struct Query{public uint4 XY,ZSeed;public Vector4 Fraction,Delta;}
        [TestCase(1e-12f)] [TestCase(16f)]
        public void ShaderRetainsTheValueDifferenceAndRejectsAnInvalidQuery(float scale){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute GPU unavailable; delta parity unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/Shaders/PlanetGpuNoiseDeltaParity.compute");Assert.That(shader,Is.Not.Null);
            const int count=65;var queries=new Query[count];var expected=new float[count];var random=new System.Random(1123);
            for(int i=0;i<count-1;i++){
                long ix=-1,iy=(1L<<32)-1,iz=-(1L<<48);var f=i==0?Vector3.zero:new Vector3((float)random.NextDouble(),(float)random.NextDouble(),(float)random.NextDouble());
                var d=new Vector3(scale,(float)(random.NextDouble()*2-1)*scale,-scale);
                Assert.That(PlanetGpuNoiseDelta.TryEvaluate(ix,iy,iz,(uint)i,f,d,out expected[i]),Is.True);
                queries[i]=new Query{XY=new uint4((uint)ix,(uint)(ix>>32),(uint)iy,(uint)(iy>>32)),ZSeed=new uint4((uint)iz,(uint)(iz>>32),(uint)i,0),Fraction=new Vector4(f.x,f.y,f.z,0),Delta=new Vector4(d.x,d.y,d.z,0)};
            }
            queries[count-1].Delta=new Vector4(17,0,0,0);
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,64))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count+1,8)){
                input.SetData(queries);var result=new Vector2[count+1];for(int i=0;i<result.Length;i++){result[i]=new Vector2(8123,9431);}output.SetData(result);
                int kernel=shader.FindKernel("Evaluate");shader.SetBuffer(kernel,"_Queries",input);shader.SetBuffer(kernel,"_Results",output);shader.SetInt("_Count",count);shader.Dispatch(kernel,(count+63)/64,1,1);output.GetData(result);
                for(int i=0;i<count-1;i++){Assert.That(result[i].y,Is.EqualTo(1));Assert.That(result[i].x,Is.EqualTo(expected[i]).Within(scale*2e-5));}
                Assert.That(result[count-1],Is.EqualTo(Vector2.zero));Assert.That(result[count],Is.EqualTo(new Vector2(8123,9431)));
            }
        }
    }
}
