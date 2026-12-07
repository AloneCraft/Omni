using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>係数ABI・整数範囲・float評価を実GPUへ渡す。オフラインではコンパイルのみ。</summary>
    public sealed class PlanetGpuCubicHeightGpuTests{
        [TestCase(8)] [TestCase(16)]
        public void ShaderMatchesTheCenteredPolynomialAndPreservesTheOutputCanary(int n){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute GPU unavailable; parity unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/Shaders/PlanetGpuCubicParity.compute");Assert.That(shader,Is.Not.Null);
            var values=new short[67*67];var random=new System.Random(661);for(int i=0;i<values.Length;i++){values[i]=(short)random.Next(-20,21);}
            Assert.That(PlanetGpuCubicHeight.TryBuild(values,67,.25f,n,32,32,.02,1.000001,16,out var patches),Is.True);
            int count=(n+3)*(n+3);var queries=new int4[count];var expected=new float[count];int cursor=0;
            for(int j=-1;j<=n+1;j++){for(int i=-1;i<=n+1;i++){
                int index=Array.FindIndex(patches,p=>p.Contains(i,j));Assert.That(index,Is.GreaterThanOrEqualTo(0));
                queries[cursor]=new int4(index,i,j,n);expected[cursor]=patches[index].Evaluate(i-n*.5f,j-n*.5f);cursor++;
            }}
            using(var p=new GraphicsBuffer(GraphicsBuffer.Target.Structured,patches.Length,PlanetGpuCubicPatch.Stride))
            using(var q=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,16))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count+4,8)){
                p.SetData(patches);q.SetData(queries);var results=new Vector2[count+4];for(int i=0;i<results.Length;i++){results[i]=new Vector2(8123,9431);}output.SetData(results);
                int kernel=shader.FindKernel("Evaluate");shader.SetBuffer(kernel,"_Patches",p);shader.SetBuffer(kernel,"_Queries",q);shader.SetBuffer(kernel,"_Results",output);shader.SetInt("_Count",count);shader.Dispatch(kernel,(count+63)/64,1,1);output.GetData(results);
                for(int i=0;i<count;i++){Assert.That(results[i].x,Is.EqualTo(expected[i]).Within(.00003));Assert.That(results[i].y,Is.EqualTo(1));}
                for(int i=count;i<results.Length;i++){Assert.That(results[i],Is.EqualTo(new Vector2(8123,9431)));}
            }
        }
    }
}
