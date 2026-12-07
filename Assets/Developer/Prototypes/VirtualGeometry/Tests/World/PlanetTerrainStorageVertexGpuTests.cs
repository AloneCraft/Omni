using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>実際のindexed頂点関数がdense record・疎なpool slot・親morphを正しく引くか。オフラインでは実行しない。</summary>
    public sealed class PlanetTerrainStorageVertexGpuTests{
        [StructLayout(LayoutKind.Sequential)] private struct Answer{public uint Vertex;public Vector3 Position,Normal;public uint Reserved;}
        [TestCase(8,false)] [TestCase(8,true)] [TestCase(16,false)] [TestCase(16,true)]
        public void MixedStorageLoadsSparseSlotsAndMorphsUsingBothParentFormats(int n,bool morph){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; full indexed vertex unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetTerrainStorageVertexParity.compute");Assert.That(shader,Is.Not.Null);Assert.That(Marshal.SizeOf<Answer>(),Is.EqualTo(32));
            var topology=new PlanetClusterTopology(n);int stride=topology.SlotVertexCount,side=n+1,grid=side*side;uint[] slots={0,2,5};
            var pool=new VirtualGeometryPackedVertex[7*stride];for(int slot=0;slot<7;slot++){for(int v=0;v<stride;v++){pool[slot*stride+v]=new VirtualGeometryPackedVertex(new Vector3(v*.03125f,slot*2f,v*.0625f),Vector3.up,Vector2.zero);}}
            using(var mixed=new PlanetTerrainVertexPool(n,7,2,128L*1024*1024)){
            for(int slot=0;slot<7;slot++){
                var cell=new VirtualGeometryPackedVertex[stride];System.Array.Copy(pool,slot*stride,cell,0,stride);
                Assert.That(mixed.TryStore(slot,cell,slot==2||slot==6,Vector4.zero,1,out _,out string reason),Is.True,reason);
                System.Array.Copy(mixed.Readback(slot),0,pool,slot*stride,stride);
            }
            var records=new PlanetClusterRecord[3];
            for(int row=0;row<3;row++){
                records[row].OriginPadding=new Vector4(10+row,20+row*2,30+row*3,0);records[row].Morph=morph?Vector4.one:Vector4.zero;
                records[row].MorphInfo=new Vector4(6,n,stride,morph?row+1:0);records[row].MorphOffsetFace=new Vector4(.5f,-.25f,.125f,row);
            }
            var visible=new List<uint>();for(int p=0;p<7;p++){visible.Add(uint.MaxValue);}var queries=new List<uint2>();var expected=new List<Answer>();
            foreach(int row in new[]{2,0,1}){for(int cluster=topology.ClusterCount-1;cluster>=0;cluster--){
                uint instance=(uint)(visible.Count-7);visible.Add((uint)(row*topology.ClusterCount+cluster));int count=cluster<topology.GridClusterCount?81:18;
                for(uint local=0;local<count;local++){
                    queries.Add(new uint2(local,instance));uint cellVertex=topology.SlotVertex(cluster,local),index=slots[row]*(uint)stride+cellVertex;
                    Vector3 position=pool[index].Position;Vector3 normal=pool[index].Normal;
                    if(morph){
                        int gi,gj;if(cellVertex>=grid){int edge=((int)cellVertex-grid)/side,t=((int)cellVertex-grid)%side;gi=edge==1?n:edge==3?0:t;gj=edge==0?0:edge==2?n:t;}
                        else{gi=(int)cellVertex%side;gj=(int)cellVertex/side;}
                        PlanetCellMorph.ParentReference(n,row&1,(row>>1)&1,gi,gj,out int ax,out int ay,out int bx,out int by);
                        Vector3 target=(pool[6*stride+ay*side+ax].Position+pool[6*stride+by*side+bx].Position)*.5f+(Vector3)records[row].MorphOffsetFace;
                        normal=(pool[6*stride+ay*side+ax].Normal+pool[6*stride+by*side+bx].Normal).normalized;
                        Vector3 ownTop=pool[slots[row]*(uint)stride+(uint)(gj*side+gi)].Position;position+=target-ownTop;
                    }
                    position+=(Vector3)records[row].OriginPadding;expected.Add(new Answer{Vertex=index,Position=position,Normal=normal.normalized});
                }
            }}
            using(var vertices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,32))
            using(var slotBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,slots.Length,4))
            using(var recordBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,records.Length,64))
            using(var visibleBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,visible.Count,4))
            using(var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,8))
            using(var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,queries.Count,32)){
                vertices.SetData(new VirtualGeometryPackedVertex[1]);slotBuffer.SetData(slots);recordBuffer.SetData(records);visibleBuffer.SetData(visible.ToArray());input.SetData(queries.ToArray());int kernel=shader.FindKernel("VerifyVertex");
                shader.SetBuffer(kernel,"_VGTerrainWords",mixed.Words);shader.SetBuffer(kernel,"_VGTerrainStorage",mixed.Records);
                shader.SetInt("_VGTerrainStorageMode",1);shader.SetInt("_VGTerrainStorageQuads",n);
                shader.SetBuffer(kernel,"_VGVertices",vertices);shader.SetBuffer(kernel,"_VGTerrainSlots",slotBuffer);shader.SetBuffer(kernel,"_VGTerrainCells",recordBuffer);shader.SetBuffer(kernel,"_VGTerrainVisible",visibleBuffer);shader.SetBuffer(kernel,"_VertexQueries",input);shader.SetBuffer(kernel,"_VertexAnswers",output);
                shader.SetInt("_VGTerrainQuads",n);shader.SetInt("_VGTerrainVisibleBase",7);shader.SetInt("_VertexQueryCount",queries.Count);shader.Dispatch(kernel,(queries.Count+63)/64,1,1);
                var actual=new Answer[queries.Count];output.GetData(actual);for(int i=0;i<actual.Length;i++){Assert.That(actual[i].Vertex,Is.EqualTo(expected[i].Vertex),"vertex id "+i);Assert.That(Vector3.Distance(actual[i].Position,expected[i].Position),Is.LessThan(1e-5),"position "+i);Assert.That(Vector3.Distance(actual[i].Normal,expected[i].Normal),Is.LessThan(1e-6),"normal "+i);}
            }
            }
        }
    }
}
