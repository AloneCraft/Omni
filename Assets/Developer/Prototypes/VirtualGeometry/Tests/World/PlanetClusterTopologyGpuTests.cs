using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetClusterTopologyGpuTests{
        [TestCase(8,false)] [TestCase(16,false)] [TestCase(64,false)]
        [TestCase(8,true)] [TestCase(16,true)] [TestCase(64,true)]
        public void EveryGridAndSkirtVertexMatchesTheCpuAcrossSparseResidentSlots(int n,bool selectedEncoding){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; GPU mapping not verified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetClusterTopologyParity.compute");
            Assert.That(shader,Is.Not.Null);
            var topology=new PlanetClusterTopology(n);
            var queries=new List<uint4>();var expected=new List<uint>();
            int row=0;
            foreach(int slot in new[]{4095,0,42}){
                for(int cluster=0;cluster<topology.ClusterCount;cluster++){
                    int count=cluster<topology.GridClusterCount?81:18;
                    for(uint local=0;local<count;local++){
                        queries.Add(new uint4((uint)n,(uint)((selectedEncoding?row:slot)*topology.ClusterCount+cluster),local,(uint)slot));
                        expected.Add((uint)(slot*topology.SlotVertexCount)+topology.SlotVertex(cluster,local));
                    }
                }
                row++;
            }
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,16))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,4)){
                input.SetData(queries.ToArray());int kernel=shader.FindKernel(selectedEncoding?"VerifySelected":"Verify");
                shader.SetInt("_Count",queries.Count);shader.SetBuffer(kernel,"_Queries",input);shader.SetBuffer(kernel,"_Results",output);
                shader.Dispatch(kernel,(queries.Count+63)/64,1,1);
                var actual=new uint[queries.Count];output.GetData(actual);
                CollectionAssert.AreEqual(expected,actual);
            }
        }
    }
}
