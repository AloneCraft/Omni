using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>実GPUのencode/decode用。Editor外ではコンパイルだけを行う。</summary>
    public sealed class PlanetPackedTerrainGpuTests{
        [StructLayout(LayoutKind.Sequential)] private struct Query{public Vector3 Position;public uint Flags;public Vector4 Normal;public PlanetPackedTerrainBounds Bounds;}
        [StructLayout(LayoutKind.Sequential)] private struct Answer{public PlanetPackedTerrainVertex Packed;public uint Valid;public Vector4 Position,Normal;}
        [Test]
        public void GpuEncodeAndDecodeRespectTheWordFormatAndQuantizationError(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; packed GPU unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetPackedTerrainParity.compute");Assert.That(shader,Is.Not.Null);Assert.That(Marshal.SizeOf<Query>(),Is.EqualTo(64));Assert.That(Marshal.SizeOf<Answer>(),Is.EqualTo(48));
            var bounds=new PlanetPackedTerrainBounds{Minimum=new Vector4(-1,-2,-3,0),Extent=new Vector4(2,4,6,0)};var queries=new List<Query>();var random=new System.Random(59723);
            for(int i=0;i<4096;i++){
                queries.Add(new Query{Position=new Vector3((float)(random.NextDouble()*2-1),(float)(random.NextDouble()*4-2),(float)(random.NextDouble()*6-3)),Normal=new Vector4((float)(random.NextDouble()*2-1),(float)(random.NextDouble()*2-1),(float)(random.NextDouble()*2-1),0),Flags=(uint)i,Bounds=bounds});
            }
            queries.Add(new Query{Position=new Vector3(.5f,0,1),Normal=new Vector4(0,0,1,0),Flags=0x5a3c,Bounds=new PlanetPackedTerrainBounds{Extent=new Vector4(1,1,1,0)}});
            queries.Add(new Query{Position=new Vector3(2,0,0),Normal=new Vector4(0,1,0,0),Bounds=bounds});
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,64))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,48)){
                input.SetData(queries.ToArray());int kernel=shader.FindKernel("PackedParity");shader.SetInt("_PackedQueryCount",queries.Count);shader.SetBuffer(kernel,"_PackedQueries",input);shader.SetBuffer(kernel,"_PackedAnswers",output);shader.Dispatch(kernel,(queries.Count+63)/64,1,1);var actual=new Answer[queries.Count];output.GetData(actual);
                for(int i=0;i<queries.Count;i++){
                    var query=queries[i];bool valid=PlanetPackedTerrainCodec.TryPack(query.Position,query.Normal,in query.Bounds,(ushort)query.Flags,out var expected);Assert.That(actual[i].Valid,Is.EqualTo(valid?1:0));if(!valid){continue;}
                    Assert.That(actual[i].Packed.Flags,Is.EqualTo(query.Flags));Assert.That(PlanetPackedTerrainCodec.TryUnpack(in actual[i].Packed,in query.Bounds,out var cpuPosition,out var cpuNormal),Is.True);
                    Assert.That(PlanetPackedTerrainTests.Distance(actual[i].Position,cpuPosition),Is.LessThan(2e-6));Assert.That(PlanetPackedTerrainTests.Angle(actual[i].Normal,cpuNormal),Is.LessThan(.01));
                    double errorLimit=((Vector3)query.Bounds.Extent).magnitude/(2*65535)+2e-6;Assert.That(PlanetPackedTerrainTests.Distance(actual[i].Position,query.Position),Is.LessThanOrEqualTo(errorLimit));Assert.That(PlanetPackedTerrainTests.Angle(actual[i].Normal,query.Normal),Is.LessThan(.1));
                    if(i==4096){Assert.That(actual[i].Packed.A,Is.EqualTo(expected.A));Assert.That(actual[i].Packed.B,Is.EqualTo(expected.B));Assert.That(actual[i].Packed.C,Is.EqualTo(expected.C));}
                }
            }
        }
    }
}
