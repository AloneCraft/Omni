using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>差分packetをGPUで検査してから反映する実行用テスト。オフラインではコンパイルのみ。</summary>
    public sealed class PlanetGpuResidencyApplyGpuTests{
        private static PlanetGpuKey Key(int i)=>PlanetGpuKey.FromKey(new PlanetCellKey(i%6,10,new PlanetCellCoordinate((ulong)i,0),PlanetCellCoordinate.Zero));
        private static PlanetGpuResidentEntry Entry(int i,uint slot,uint generation)=>new PlanetGpuResidentEntry{Key=Key(i),Slot=slot,Generation=generation,Epoch=17,Occupied=1};
        private static ComputeShader Load(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; resident delta GPU unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Resources/VirtualGeometryCompute/VirtualGeometryResidencyApply.compute");Assert.That(shader,Is.Not.Null);return shader;
        }
        private static uint Dispatch(ComputeShader shader,GraphicsBuffer table,PlanetGpuResidentPatchEntry[] packets){
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,packets.Length),52))
            using(var status=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,4)){
                if(packets.Length>0){input.SetData(packets);}shader.SetInt("_PlanetPatchCount",packets.Length);shader.SetInt("_PlanetMutableCapacity",table.count);shader.SetInt("_PlanetPatchEpoch",17);shader.SetInt("_PlanetPatchSlotCapacity",64);
                int reset=shader.FindKernel("ResetPatch"),validate=shader.FindKernel("ValidatePatch"),apply=shader.FindKernel("ApplyPatch");
                shader.SetBuffer(reset,"_PlanetResidentPatch",input);shader.SetBuffer(reset,"_PlanetMutableTable",table);shader.SetBuffer(reset,"_PlanetPatchStatus",status);shader.Dispatch(reset,1,1,1);
                shader.SetBuffer(validate,"_PlanetResidentPatch",input);shader.SetBuffer(validate,"_PlanetPatchStatus",status);shader.Dispatch(validate,Math.Max(1,(packets.Length+63)/64),1,1);
                shader.SetBuffer(apply,"_PlanetResidentPatch",input);shader.SetBuffer(apply,"_PlanetMutableTable",table);shader.SetBuffer(apply,"_PlanetPatchStatus",status);shader.Dispatch(apply,Math.Max(1,(packets.Length+63)/64),1,1);
                var result=new uint[1];status.GetData(result);return result[0];
            }
        }
        [Test]
        public void FullInitializationAndSparseReuseProduceTheExactCpuSnapshot(){
            var shader=Load();var builder=new PlanetGpuResidencyBuilder(128,64,17);for(int i=0;i<48;i++){builder.Upsert(Entry(i,(uint)i,1));}
            using(var table=new GraphicsBuffer(GraphicsBuffer.Target.Structured,128,48)){
                var expected=new PlanetGpuResidentEntry[128];var first=builder.BuildPatch();Assert.That(first.FullUpload,Is.True);Assert.That(Dispatch(shader,table,first.CreateScatterEntries()),Is.Zero);
                for(int i=0;i<first.Indices.Length;i++){expected[first.Indices[i]]=first.Entries[i];}Assert.That(builder.Acknowledge(first),Is.True);
                for(int i=0;i<16;i++){builder.Remove(Key(i));builder.Upsert(Entry(i+100,(uint)i,2));}
                var second=builder.BuildPatch();Assert.That(second.FullUpload,Is.False);Assert.That(Dispatch(shader,table,second.CreateScatterEntries()),Is.Zero);
                for(int i=0;i<second.Indices.Length;i++){expected[second.Indices[i]]=second.Entries[i];}
                var actual=new PlanetGpuResidentEntry[128];table.GetData(actual);Assert.That(actual,Is.EqualTo(expected));Assert.That(builder.Acknowledge(second),Is.True);
                Assert.That(Dispatch(shader,table,Array.Empty<PlanetGpuResidentPatchEntry>()),Is.Zero);table.GetData(actual);Assert.That(actual,Is.EqualTo(expected));
            }
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)]
        public void InvalidPacketsDoNotPartiallyOverwriteTheOldTable(int fault){
            var shader=Load();var initial=new PlanetGpuResidentEntry[128];initial[3]=Entry(0,0,1);
            var packets=new[]{new PlanetGpuResidentPatchEntry{Index=3,Entry=Entry(1,1,1)},new PlanetGpuResidentPatchEntry{Index=7,Entry=Entry(2,2,1)}};
            if(fault==0){packets[1].Index=128;}else if(fault==1){packets[1].Index=3;}else{packets[1].Entry.Epoch=18;}
            using(var table=new GraphicsBuffer(GraphicsBuffer.Target.Structured,128,48)){
                table.SetData(initial);Assert.That(Dispatch(shader,table,packets),Is.Not.Zero);var actual=new PlanetGpuResidentEntry[128];table.GetData(actual);Assert.That(actual,Is.EqualTo(initial));
            }
        }
    }
}
