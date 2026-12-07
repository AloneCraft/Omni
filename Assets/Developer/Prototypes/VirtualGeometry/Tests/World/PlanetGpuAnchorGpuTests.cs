using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>将来のGPU実行一致用。独立Logical参照との精度試験は別であり、このテストはその代わりにならない。</summary>
    public sealed class PlanetGpuAnchorGpuTests{
        [Test]
        public void SmallAnglesRetainRelativeDisplacementInsteadOfCollapsingToZero(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; small-angle GPU unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetGpuAnchorParity.compute");Assert.That(shader,Is.Not.Null);
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,52,16)){
                int kernel=shader.FindKernel("SmallAngleProbe");shader.SetBuffer(kernel,"_SmallAngleAnswers",output);shader.Dispatch(kernel,1,1,1);
                var values=new Vector4[52];output.GetData(values);
                for(int i=0;i<values.Length;i++){
                    double expected=Math.Tan(values[i].x);
                    Assert.That(expected,Is.Not.Zero);
                    Assert.That(Math.Abs(values[i].z-expected)/Math.Abs(expected),Is.LessThan(2e-7),"relative tan at "+values[i].x.ToString("R"));
                }
            }
        }
        [StructLayout(LayoutKind.Sequential)] private struct Query{public PlanetGpuAnchor Anchor;public PlanetGpuKey Child;}
        [StructLayout(LayoutKind.Sequential)] private struct Answer{public Vector4 Offset,Direction,FromCamera;}
        [Test]
        public void FloatAnchorFunctionAgreesWithCpuAcrossFacesAndDeepKeys(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; anchor GPU unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetGpuAnchorParity.compute");Assert.That(shader,Is.Not.Null);
            var queries=new List<Query>();LogicalScalar.TryFromFloat(1737400,out var radius);
            foreach(int level in new[]{0,26,64,84}){foreach(int depth in new[]{0,1,10}){for(int face=0;face<6;face++){
                var parent=new PlanetCellKey(face,level,PlanetCellCoordinate.Zero,PlanetCellCoordinate.Last(level));var child=parent;for(int i=0;i<depth;i++){child=child.Child(i%4);}
                Assert.That(PlanetCellFrame.TryCreate(in parent,in radius,out var frame),Is.True);var camera=frame.SphereOrigin;
                Assert.That(PlanetGpuAnchor.TryCreate(in frame,1737400,in camera,out var anchor),Is.True);queries.Add(new Query{Anchor=anchor,Child=PlanetGpuKey.FromKey(child)});
            }}}
            Assert.That(Marshal.SizeOf<Query>(),Is.EqualTo(96));Assert.That(Marshal.SizeOf<Answer>(),Is.EqualTo(48));
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,96))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,48)){
                input.SetData(queries.ToArray());int kernel=shader.FindKernel("AnchorParity");shader.SetInt("_AnchorQueryCount",queries.Count);shader.SetBuffer(kernel,"_AnchorQueries",input);shader.SetBuffer(kernel,"_AnchorAnswers",output);shader.Dispatch(kernel,(queries.Count+63)/64,1,1);
                var result=new Answer[queries.Count];output.GetData(result);
                for(int i=0;i<queries.Count;i++){
                    var query=queries[i];Assert.That(query.Anchor.TryCenter(query.Child,out var offset,out var direction,out var eye),Is.True);Assert.That(result[i].Offset.w,Is.EqualTo(1));
                    double quad=1737400*Math.PI*.5*Math.Pow(2,-query.Child.Level)/8,tolerance=quad*.01;
                    Assert.That(Vector3.Distance(result[i].Offset,offset),Is.LessThanOrEqualTo(tolerance),"offset "+i);Assert.That(Vector3.Distance(result[i].FromCamera,eye),Is.LessThanOrEqualTo(tolerance),"eye "+i);Assert.That(Vector3.Distance(result[i].Direction,direction),Is.LessThan(1e-5),"direction "+i);
                }
            }
        }
    }
}
