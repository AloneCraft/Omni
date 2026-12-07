using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry.Editor;

namespace VirtualizedGeometry.Tests{
    /// <summary>独立archiveの入出力と有向境界を検査する。Unity native MeshやGPUを使わない。</summary>
    public sealed class VirtualGeometryConnectionTests{
        public static VirtualGeometryMeshInput Input(int patch,int n){
            var positions=new Vector3[(n+1)*(n+1)];var uv=new Vector2[positions.Length];var indices=new List<int>();
            for(int y=0;y<=n;y++){for(int x=0;x<=n;x++){
                float px=((patch%2)*n+x)/(float)n,py=((patch/2)*n+y)/(float)n;
                positions[y*(n+1)+x]=new Vector3(px,py,(float)(0.17*Math.Sin(px*2.7)*Math.Cos(py*1.3)+0.03*Math.Sin(px*py*11)));
                uv[y*(n+1)+x]=new Vector2(x/(float)n,y/(float)n);
                if(x<n&&y<n){int a=y*(n+1)+x,b=a+1,c=a+n+1,d=c+1;indices.AddRange(new[]{a,b,c,b,d,c});}
            }}
            return new VirtualGeometryMeshInput(positions,Array.Empty<Vector3>(),uv,new[]{indices.ToArray()});
        }
        public static VirtualGeometryConnection Contract(int patch,int n,VirtualGeometryMeshInput input,int budget=4096){
            var boundaries=new List<VirtualGeometryConnectionBoundary>();
            void Edge(string id,IEnumerable<int> indices){var ids=indices.ToArray();boundaries.Add(new VirtualGeometryConnectionBoundary(id,ids,ids.Select(v=>input.Positions[v]).ToArray()));}
            if(patch%2==0){Edge("vertical-"+(patch/2),Enumerable.Range(0,n+1).Select(y=>y*(n+1)+n));}
            else{Edge("vertical-"+(patch/2),Enumerable.Range(0,n+1).Select(y=>(n-y)*(n+1)));}
            if(patch/2==0){Edge("horizontal-"+(patch%2),Enumerable.Range(0,n+1).Select(x=>n*(n+1)+n-x));}
            else{Edge("horizontal-"+(patch%2),Enumerable.Range(0,n+1));}
            return new VirtualGeometryConnection("fixture/local-v1",new Vector3(-0.1f,-0.1f,-1),new Vector3(2.2f,2.2f,2),16,0.00004f,budget,boundaries.ToArray());
        }
        public static VirtualGeometryBuildSettings Settings(VirtualGeometryConnection connection=null)=>new VirtualGeometryBuildSettings{MaxTrianglesPerCluster=32,HierarchyFanout=4,PositionQuantizationBits=16,Connection=connection};
        public static VirtualGeometryStreamMetadata Metadata(byte[] bytes)=>VirtualGeometryStreamCodec.ReadMetadata(new MemoryStream(bytes,false));
        public static VirtualGeometryPagePayload Payload(byte[] archive,VirtualGeometryStreamMetadata metadata,int page){var d=metadata.Pages[page];var bytes=new byte[d.ByteCount];Buffer.BlockCopy(archive,(int)d.Offset,bytes,0,bytes.Length);return VirtualGeometryStreamCodec.DecodePayload(bytes,d,metadata);}
        public static uint[] LeafNodes(VirtualGeometryStreamMetadata metadata)=>Enumerable.Range(0,metadata.Nodes.Length).Where(n=>metadata.Nodes[n].ChildCount==0).Select(n=>(uint)n).ToArray();
        /// <summary>頂点の存在だけでなく、三角形の有向外周辺をbit位置で比較する。</summary>
        public static Dictionary<string,int> Exterior(VirtualGeometryStreamMetadata metadata,uint[] selected,Func<int,VirtualGeometryPagePayload> payload){
            return ExteriorClusters(metadata,selected.SelectMany(n=>Enumerable.Range((int)metadata.Nodes[n].FirstCluster,(int)metadata.Nodes[n].ClusterCount)).ToArray(),payload);
        }
        public static Dictionary<string,int> ExteriorClusters(VirtualGeometryStreamMetadata metadata,int[] selected,Func<int,VirtualGeometryPagePayload> payload){
            var pages=new Dictionary<int,VirtualGeometryPagePayload>();var edges=new Dictionary<string,int>();
            foreach(int clusterId in selected){var cluster=metadata.Clusters[clusterId];int page=(int)cluster.PageId;if(!pages.TryGetValue(page,out var p)){p=payload(page);pages.Add(page,p);}
                for(uint i=0;i<cluster.IndexCount;i+=3){for(uint e=0;e<3;e++){
                    Vector3 a=p.Vertices[p.Indices[cluster.FirstIndex+i+e]].Position,b=p.Vertices[p.Indices[cluster.FirstIndex+i+(e+1)%3]].Position;
                    string edge=Bits(a)+">"+Bits(b);edges.TryGetValue(edge,out int count);edges[edge]=count+1;
                }}
            }
            return edges.Where(e=>!edges.ContainsKey(Reverse(e.Key))).ToDictionary(e=>e.Key,e=>e.Value);
        }
        public static string Bits(Vector3 p)=>BitConverter.SingleToInt32Bits(p.x).ToString("X8")+BitConverter.SingleToInt32Bits(p.y).ToString("X8")+BitConverter.SingleToInt32Bits(p.z).ToString("X8");
        public static string Reverse(string edge)=>edge.Substring(25)+">"+edge.Substring(0,24);
        public static Vector3 DecodedCanonical(VirtualGeometryConnection connection,Vector3 position){
            float levels=(1<<connection.BuilderBits)-1;Vector3 min=connection.Minimum,size=connection.Extent;
            var built=new Vector3(min.x+Mathf.Round(Mathf.Clamp01((position.x-min.x)/size.x)*levels)/levels*size.x,min.y+Mathf.Round(Mathf.Clamp01((position.y-min.y)/size.y)*levels)/levels*size.y,min.z+Mathf.Round(Mathf.Clamp01((position.z-min.z)/size.z)*levels)/levels*size.z);
            VirtualGeometryVertexCompression.QuantizePosition(built,min,size,out uint x,out uint y,out uint z);return VirtualGeometryVertexCompression.DequantizePosition(x,y,z,min,size);
        }
        public static void AssertBoundary(VirtualGeometryStreamMetadata metadata,uint[] nodes,Func<int,VirtualGeometryPagePayload> payload){
            AssertBoundaryEdges(metadata,Exterior(metadata,nodes,payload));
        }
        public static void AssertBoundaryEdges(VirtualGeometryStreamMetadata metadata,Dictionary<string,int> actual){
            var contract=metadata.Connection;
            for(int b=0;b<contract.BoundaryCount;b++){var boundary=contract.Boundary(b);for(int i=1;i<boundary.Count;i++){
                string edge=Bits(DecodedCanonical(contract,boundary.Position(i-1)))+">"+Bits(DecodedCanonical(contract,boundary.Position(i)));
                Assert.That(actual.TryGetValue(edge,out int count)&&count==1,Is.True,"Missing/duplicated exterior segment "+boundary.Id+"/"+i);
                Assert.That(actual.ContainsKey(Reverse(edge)),Is.False);
            }}
        }
        [Test]
        public void IndependentBuildAndCodec_PreserveBoundaryEdgesAtLeafAndRoot(){
            const int n=20;var metadata=new VirtualGeometryStreamMetadata[4];
            for(int patch=0;patch<4;patch++){
                var input=Input(patch,n);var output=VirtualGeometryBuilder.Build(input,Settings(Contract(patch,n,input)));var bytes=VirtualGeometryStreamCodec.Write(output.Page);var m=Metadata(bytes);metadata[patch]=m;
                Assert.That(m.FormatVersion,Is.EqualTo(7));Assert.That(m.Bounds.size.x,Is.LessThan(m.Connection.Extent.x));
                AssertBoundary(m,m.Roots,p=>Payload(bytes,m,p));AssertBoundary(m,LeafNodes(m),p=>Payload(bytes,m,p));
                // 復号後に固定幅GPU形式へ再符号化しても、共通rangeで同じ座標を使う。実GPUではない。
                m.GetPositionRange(out var min,out var extent);var root=Payload(bytes,m,0);
                foreach(var vertex in root.Vertices){var packed=VirtualGeometryVertexCompression.Encode(vertex,min,extent);Assert.That(VirtualGeometryConnection.Same(vertex.Position,VirtualGeometryVertexCompression.DecodePosition(packed,min,extent)),Is.True);}
            }
            var publication=new VirtualGeometryConnectedPublication(metadata);
            for(int mask=0;mask<16;mask++){
                Assert.That(publication.TryPublish(Enumerable.Range(0,4).Select(i=>(mask&(1<<i))!=0).ToArray(),(a,p)=>true,out var nodes),Is.True);
                Assert.That(nodes.Length,Is.EqualTo(4));
            }
        }
        [Test]
        public void Publication_MissingRootSuppressesComponentAndMissingDetailFallsBack(){
            var metadata=Enumerable.Range(0,4).Select(p=>{var input=Input(p,10);return Metadata(VirtualGeometryStreamCodec.Write(VirtualGeometryBuilder.Build(input,Settings(Contract(p,10,input))).Page));}).ToArray();
            var publication=new VirtualGeometryConnectedPublication(metadata);var prefer=new[]{true,true,true,true};
            Assert.That(publication.TryPublish(prefer,(a,p)=>a!=2,out var absent),Is.False);Assert.That(absent,Is.Empty);
            Assert.That(publication.TryPublish(prefer,(a,p)=>a!=2||p==0,out var fallback),Is.True);Assert.That(fallback[2],Is.EqualTo(metadata[2].Roots));
            Assert.That(publication.TryPublish(prefer,(a,p)=>true,out var reloaded),Is.True);Assert.That(reloaded[2].Length,Is.GreaterThan(1));
            Assert.That(publication.TryPublish(prefer,(a,p)=>a!=2,out var evicted),Is.False);Assert.That(evicted,Is.Empty);
            Assert.Throws<ArgumentException>(()=>new VirtualGeometryConnectedPublication(metadata.Take(3).ToArray()));
        }
        [Test]
        public void InvalidContractsAndOverBudgetRoots_AreRejected(){
            var input=Input(0,12);var contract=Contract(0,12,input);
            Assert.Throws<InvalidOperationException>(()=>VirtualGeometryBuilder.Build(input,Settings(Contract(0,12,input,1))));
            var wrong=Input(0,12);wrong.Positions[contract.Boundary(0).Vertex(1)]+=new Vector3(0.001f,0,0);Assert.Throws<ArgumentException>(()=>VirtualGeometryBuilder.Build(wrong,Settings(contract)));
            var interior=new VirtualGeometryConnectionBoundary("invalid",new[]{14,15},new[]{input.Positions[14],input.Positions[15]});
            var invalid=new VirtualGeometryConnection(contract.FrameId,contract.Minimum,contract.Extent,16,contract.MaximumStep,4096,interior);Assert.Throws<ArgumentException>(()=>VirtualGeometryBuilder.Build(input,Settings(invalid)));
            Assert.Throws<ArgumentException>(()=>new VirtualGeometryConnection("too-wide",Vector3.zero,new Vector3(1000000,1000000,1000000),16,0.001f,4096,contract.Boundary(0)));
            var output=VirtualGeometryBuilder.Build(input,Settings(contract));Assert.Throws<InvalidDataException>(()=>VirtualGeometryPageCodec.Write(output.Page));
            byte[] bytes=VirtualGeometryStreamCodec.Write(output.Page);var metadata=Metadata(bytes);bytes[metadata.MetadataBytes-1]^=1;Assert.Throws<InvalidDataException>(()=>Metadata(bytes));
        }
        [Test]
        public void OrdinaryMeshes_KeepVersion6AndTheirCoarseReduction(){
            var output=VirtualGeometryBuilder.Build(Input(0,24),Settings());var bytes=VirtualGeometryStreamCodec.Write(output.Page);var m=Metadata(bytes);
            Assert.That(m.FormatVersion,Is.EqualTo(6));Assert.That(m.Connection,Is.Null);
            int triangles=m.Roots.Where(r=>r!=uint.MaxValue).Sum(r=>(int)m.Nodes[r].ClusterCount==0?0:Enumerable.Range((int)m.Nodes[r].FirstCluster,(int)m.Nodes[r].ClusterCount).Sum(c=>(int)m.Clusters[c].IndexCount/3));
            Assert.That(triangles,Is.LessThan(output.InputTriangleCount/4));
        }
        [Test]
        public void ConnectedGeometry_CannotBypassPublicationThroughIndividualGpuLoad(){
            var input=Input(0,8);var output=VirtualGeometryBuilder.Build(input,Settings(Contract(0,8,input)));
            Assert.Throws<NotSupportedException>(()=>VirtualGeometryGpuPage.Load(output.Page));
            var metadata=Metadata(VirtualGeometryStreamCodec.Write(output.Page));
            var create=typeof(VirtualGeometryGpuPage).GetMethod("CreateStreaming",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
            var error=Assert.Throws<System.Reflection.TargetInvocationException>(()=>create.Invoke(null,new object[]{metadata,null,null}));
            Assert.That(error.InnerException,Is.TypeOf<NotSupportedException>());
        }
    }
}
