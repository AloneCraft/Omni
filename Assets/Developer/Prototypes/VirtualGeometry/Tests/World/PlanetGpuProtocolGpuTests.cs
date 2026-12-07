using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    // 将来のUnity実行用。オフラインではコンパイルだけを行い、成功件数に含めない。
    public sealed class PlanetGpuProtocolGpuTests{
        [StructLayout(LayoutKind.Sequential)] private struct Query{public PlanetGpuKey Key,Other;public uint4 Operation;}
        [StructLayout(LayoutKind.Sequential)] private struct Answer{public PlanetGpuKey Child,Parent;public uint4 Flags;}
        [StructLayout(LayoutKind.Sequential)] private struct ChildrenAnswer{public uint4 Slots,Flags;}
        private static ComputeShader Load(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; GPU protocol unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetGpuKeyParity.compute");
            Assert.That(shader,Is.Not.Null);Assert.That(Marshal.SizeOf<Query>(),Is.EqualTo(80));Assert.That(Marshal.SizeOf<Answer>(),Is.EqualTo(80));return shader;
        }
        [Test]
        public void KeyOperationsAgreeWithCpuAtEveryWordBoundary(){
            var shader=Load();var queries=new List<Query>();
            foreach(int level in new[]{0,1,31,32,33,63,64,65,94,95,96}){
                for(int face=0;face<6;face++){for(uint child=0;child<4;child++){
                    var original=new PlanetCellKey(face,level,PlanetCellCoordinate.Last(level),PlanetCellCoordinate.Zero);var key=PlanetGpuKey.FromKey(original);
                    queries.Add(new Query{Key=key,Other=level<96?key.Child((int)child):key,Operation=new uint4(child,0,0,0)});
                }}
            }
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,80))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,80)){
                input.SetData(queries.ToArray());int kernel=shader.FindKernel("KeyParity");shader.SetInt("_QueryCount",queries.Count);
                shader.SetBuffer(kernel,"_Queries",input);shader.SetBuffer(kernel,"_Answers",output);shader.Dispatch(kernel,(queries.Count+63)/64,1,1);
                var actual=new Answer[queries.Count];output.GetData(actual);
                for(int i=0;i<queries.Count;i++){
                    var q=queries[i];bool child=q.Key.Level<96,parent=q.Key.Level>0;
                    Assert.That(actual[i].Child,Is.EqualTo(child?q.Key.Child((int)q.Operation.x):q.Key));Assert.That(actual[i].Parent,Is.EqualTo(parent?q.Key.Parent():q.Key));
                    uint flags=1u|(child?2u:0)|(parent?4u:0)|(q.Key.Contains(q.Other)?8u:0);
                    Assert.That(actual[i].Flags,Is.EqualTo(new uint4(flags,q.Key.Hash32(),(uint)q.Key.Face,(uint)q.Key.Level)));
                }
            }
        }
        [Test]
        public void LookupAgreesForCollisionsPendingEpochChangesAndOutOfRangeSlots(){
            var shader=Load();var residents=new List<PlanetGpuResidentEntry>();var queries=new List<Query>();var ready=new uint[320];
            for(int i=0;i<320;i++){
                var key=PlanetGpuKey.FromKey(new PlanetCellKey(i%6,9,new PlanetCellCoordinate((ulong)i,0),new PlanetCellCoordinate(71,0)));
                residents.Add(new PlanetGpuResidentEntry{Key=key,Slot=i==317?900u:(uint)i,Generation=(uint)i+1,Epoch=i==42?6u:7u,Occupied=1});
                ready[i]=(uint)i+1;queries.Add(new Query{Key=key});
            }
            ready[7]=0;ready[100]=999;queries.Add(new Query{Key=PlanetGpuKey.FromKey(PlanetCellKey.Root(0))});queries.Add(new Query{Key=new PlanetGpuKey(0,0,0,0,0,0,0,1)});
            var table=new PlanetGpuResidencyTable(residents,512);
            using(var entries=new GraphicsBuffer(GraphicsBuffer.Target.Structured,512,48))
            using(var generations=new GraphicsBuffer(GraphicsBuffer.Target.Structured,ready.Length,4))
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,80))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,16)){
                entries.SetData(table.Entries.ToArray());generations.SetData(ready);input.SetData(queries.ToArray());int kernel=shader.FindKernel("LookupParity");
                shader.SetBuffer(kernel,"_PlanetResidentTable",entries);shader.SetBuffer(kernel,"_PlanetReadyGenerations",generations);shader.SetBuffer(kernel,"_Queries",input);shader.SetBuffer(kernel,"_LookupAnswers",output);
                shader.SetInt("_PlanetTableCapacity",512);shader.SetInt("_PlanetMaximumProbe",table.MaximumProbeLength);shader.SetInt("_PlanetReadyCapacity",ready.Length);shader.SetInt("_PlanetPoolEpoch",7);shader.SetInt("_QueryCount",queries.Count);
                shader.Dispatch(kernel,(queries.Count+63)/64,1,1);var actual=new uint4[queries.Count];output.GetData(actual);
                for(int i=0;i<queries.Count;i++){
                    var status=table.Lookup(queries[i].Key,7,ready,out var entry,out int probes);
                    Assert.That(actual[i],Is.EqualTo(new uint4((uint)status,entry.Slot,entry.Generation,(uint)probes)),"query "+i);
                }
            }
        }
        [Test]
        public void SixteenReadinessPatternsNeverDrawAnIncompleteSiblingSet(){
            var shader=Load();var parent=PlanetGpuKey.FromKey(PlanetCellKey.Root(4));var residents=new List<PlanetGpuResidentEntry>();
            residents.Add(new PlanetGpuResidentEntry{Key=parent,Slot=0,Generation=1,Epoch=23,Occupied=1});
            for(int c=0;c<4;c++){residents.Add(new PlanetGpuResidentEntry{Key=parent.Child(c),Slot=(uint)c+1,Generation=(uint)c+10,Epoch=23,Occupied=1});}
            var table=new PlanetGpuResidencyTable(residents,16);
            using(var entries=new GraphicsBuffer(GraphicsBuffer.Target.Structured,16,48))
            using(var generations=new GraphicsBuffer(GraphicsBuffer.Target.Structured,5,4))
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,80))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,32)){
                entries.SetData(table.Entries.ToArray());input.SetData(new[]{new Query{Key=parent,Operation=new uint4(0,94,1,1)}});
                int kernel=shader.FindKernel("ChildrenParity");shader.SetBuffer(kernel,"_PlanetResidentTable",entries);shader.SetBuffer(kernel,"_PlanetReadyGenerations",generations);shader.SetBuffer(kernel,"_Queries",input);shader.SetBuffer(kernel,"_ChildrenAnswers",output);
                shader.SetInt("_PlanetTableCapacity",16);shader.SetInt("_PlanetMaximumProbe",table.MaximumProbeLength);shader.SetInt("_PlanetReadyCapacity",5);shader.SetInt("_PlanetPoolEpoch",23);shader.SetInt("_QueryCount",1);
                for(int mask=0;mask<16;mask++){
                    uint[] ready={1,0,0,0,0};for(int c=0;c<4;c++){if((mask&(1<<c))!=0){ready[c+1]=(uint)c+10;}}
                    generations.SetData(ready);shader.Dispatch(kernel,1,1,1);var actual=new ChildrenAnswer[1];output.GetData(actual);
                    var expected=PlanetGpuChildren.Inspect(table,parent,23,ready);
                    Assert.That(actual[0].Slots,Is.EqualTo(new uint4(expected.Slot0,expected.Slot1,expected.Slot2,expected.Slot3)));
                    Assert.That(actual[0].Flags,Is.EqualTo(new uint4(expected.MissingMask,expected.InvalidMask,expected.RequestMask,(uint)expected.Decide(PlanetGpuResidency.Ready,0,94,true,true))));
                }
            }
        }
    }
}
