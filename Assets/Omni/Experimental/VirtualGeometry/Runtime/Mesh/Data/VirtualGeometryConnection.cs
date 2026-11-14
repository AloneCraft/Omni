using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>独立archiveが共有する有向の開いた接続鎖。頂点番号はbuild入力、位置は共通local frameの正本。</summary>
    public sealed class VirtualGeometryConnectionBoundary{
        public string Id{get;}
        private readonly int[] vertices;
        private readonly Vector3[] positions;
        public int Count=>this.vertices.Length;
        public int Vertex(int index)=>this.vertices[index];
        public Vector3 Position(int index)=>this.positions[index];
        public VirtualGeometryConnectionBoundary(string id,int[] vertices,Vector3[] positions){
            if(string.IsNullOrWhiteSpace(id)||id.Length>1024){throw new ArgumentException("Boundary ID is required.",nameof(id));}
            if(vertices==null||positions==null||vertices.Length<2||vertices.Length!=positions.Length){throw new ArgumentException("A boundary requires at least two matching samples.");}
            this.Id=id;this.vertices=(int[])vertices.Clone();this.positions=(Vector3[])positions.Clone();
            var used=new HashSet<int>();var points=new HashSet<Vector3>();
            for(int i=0;i<this.Count;i++){
                if(vertices[i]<0||!used.Add(vertices[i])||!VirtualGeometryConnection.Finite(positions[i])||!points.Add(positions[i])){throw new ArgumentException("Boundary must be a finite simple open chain.");}
            }
        }
    }

    /// <summary>汎用meshの共通局所格子と、全生成LODで保持する明示境界。Logical原点はFrameIdの外側で保持する。</summary>
    public sealed class VirtualGeometryConnection{
        public string FrameId{get;}
        public Vector3 Minimum{get;}
        public Vector3 Extent{get;}
        public int BuilderBits{get;}
        public float MaximumStep{get;}
        public int MaximumRootTriangles{get;}
        private readonly VirtualGeometryConnectionBoundary[] boundaries;
        public int BoundaryCount=>this.boundaries.Length;
        public VirtualGeometryConnectionBoundary Boundary(int index)=>this.boundaries[index];
        public VirtualGeometryConnection(string frameId,Vector3 minimum,Vector3 extent,int builderBits,float maximumStep,int maximumRootTriangles,params VirtualGeometryConnectionBoundary[] boundaries){
            if(string.IsNullOrWhiteSpace(frameId)||frameId.Length>1024){throw new ArgumentException("A common local frame ID is required.");}
            if(!Finite(minimum)||!Finite(extent)||extent.x<=0||extent.y<=0||extent.z<=0||!Finite(minimum+extent)){throw new ArgumentException("Invalid explicit position grid.");}
            if(builderBits<8||builderBits>24||!float.IsFinite(maximumStep)||maximumStep<=0||maximumRootTriangles<=0){throw new ArgumentOutOfRangeException(nameof(builderBits));}
            float step=Mathf.Max(extent.x,Mathf.Max(extent.y,extent.z))/Mathf.Min((1<<builderBits)-1,2097151);
            if(step>maximumStep){throw new ArgumentException("Shared grid exceeds the permitted local precision step.");}
            // 格子を広げてもfloat演算で動かせない領域は受け付けない。巨大な絶対原点を渡す入口ではない。
            if(minimum.x+step==minimum.x||minimum.y+step==minimum.y||minimum.z+step==minimum.z){throw new ArgumentException("Grid requires a smaller local origin.");}
            if(boundaries==null||boundaries.Length==0||boundaries.Length>65536){throw new ArgumentException("Explicit boundaries are required.");}
            this.FrameId=frameId;this.Minimum=minimum;this.Extent=extent;this.BuilderBits=builderBits;this.MaximumStep=maximumStep;this.MaximumRootTriangles=maximumRootTriangles;
            this.boundaries=(VirtualGeometryConnectionBoundary[])boundaries.Clone();
            var ids=new HashSet<string>(StringComparer.Ordinal);var canonical=new Dictionary<int,Vector3>();
            foreach(var boundary in this.boundaries){
                if(boundary==null||!ids.Add(boundary.Id)){throw new ArgumentException("Duplicate or null boundary.");}
                for(int i=0;i<boundary.Count;i++){
                    int vertex=boundary.Vertex(i);Vector3 position=boundary.Position(i);
                    if(!this.Contains(position)){throw new ArgumentException("Canonical boundary is outside the shared grid.");}
                    if(canonical.TryGetValue(vertex,out var previous)&&!Same(previous,position)){throw new ArgumentException("Conflicting corner coordinates.");}
                    canonical[vertex]=position;
                }
            }
        }
        public bool Contains(Vector3 point){Vector3 high=this.Minimum+this.Extent;return Finite(point)&&point.x>=this.Minimum.x&&point.y>=this.Minimum.y&&point.z>=this.Minimum.z&&point.x<=high.x&&point.y<=high.y&&point.z<=high.z;}
        internal static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
        /// <summary>Vector3の近似演算子を使わず、保存するfloatのbitを比較する。</summary>
        public static bool Same(Vector3 a,Vector3 b)=>BitConverter.SingleToInt32Bits(a.x)==BitConverter.SingleToInt32Bits(b.x)&&BitConverter.SingleToInt32Bits(a.y)==BitConverter.SingleToInt32Bits(b.y)&&BitConverter.SingleToInt32Bits(a.z)==BitConverter.SingleToInt32Bits(b.z);
        public bool SameFrame(VirtualGeometryConnection other)=>other!=null&&this.FrameId==other.FrameId&&this.BuilderBits==other.BuilderBits&&Same(this.Minimum,other.Minimum)&&Same(this.Extent,other.Extent);

        /// <summary>canonical入力と実在する外周有向辺を検査する。UVなどで分かれた同位置頂点は幾何的に数える。</summary>
        public void ValidateInput(Vector3[] positions,int[][] submeshes){
            foreach(Vector3 point in positions){if(!this.Contains(point)){throw new ArgumentException("Mesh lies outside the explicit connection grid.");}}
            var edges=new Dictionary<(Vector3,Vector3),int>();
            foreach(var indices in submeshes){
                if(indices==null||indices.Length%3!=0){throw new ArgumentException("Invalid triangle input.");}
                for(int i=0;i<indices.Length;i+=3){for(int e=0;e<3;e++){
                    int a=indices[i+e],b=indices[i+(e+1)%3];if(a<0||b<0||a>=positions.Length||b>=positions.Length){throw new ArgumentException("Invalid triangle vertex.");}
                    Add(edges,(positions[a],positions[b]));
                }}
            }
            var declared=new HashSet<(Vector3,Vector3)>();
            foreach(var boundary in this.boundaries){
                for(int i=0;i<boundary.Count;i++){
                    int vertex=boundary.Vertex(i);if(vertex>=positions.Length||!Same(positions[vertex],boundary.Position(i))){throw new ArgumentException("Boundary source differs from its canonical local position.");}
                    if(i==0){continue;}var edge=(boundary.Position(i-1),boundary.Position(i));
                    if(!edges.TryGetValue(edge,out int count)||count!=1||edges.ContainsKey((edge.Item2,edge.Item1))||!declared.Add(edge)){throw new ArgumentException("Boundary must follow an unambiguous oriented exterior edge exactly once.");}
                }
            }
        }
        private static void Add(Dictionary<(Vector3,Vector3),int> edges,(Vector3,Vector3) edge){edges.TryGetValue(edge,out int count);edges[edge]=count+1;}

        /// <summary>固定頂点だけでなく、接続辺の向きと出現数を検査する。nullのbeforeは完全表現の外周検査。</summary>
        public void ValidateRepresentation(VirtualGeometryPackedVertex[] vertices,uint[] before,uint[] after){
            var expected=new Dictionary<(Vector3,Vector3),int>();
            foreach(var boundary in this.boundaries){for(int i=1;i<boundary.Count;i++){
                var edge=(vertices[boundary.Vertex(i-1)].Position,vertices[boundary.Vertex(i)].Position);
                if(Same(edge.Item1,edge.Item2)||expected.ContainsKey(edge)||expected.ContainsKey((edge.Item2,edge.Item1))){throw new InvalidDataException("Quantized connection edges collapse or overlap.");}
                expected.Add(edge,before==null?1:0);
            }}
            Dictionary<(Vector3,Vector3),int> Counts(uint[] indices){
                var counts=new Dictionary<(Vector3,Vector3),int>();foreach(var edge in expected.Keys){counts.Add(edge,0);}
                for(int i=0;i<indices.Length;i+=3){for(int e=0;e<3;e++){
                    var edge=(vertices[indices[i+e]].Position,vertices[indices[i+(e+1)%3]].Position);
                    if(counts.ContainsKey(edge)){counts[edge]++;}
                    if(expected.ContainsKey((edge.Item2,edge.Item1))){throw new InvalidDataException("Connection edge orientation changed.");}
                }}return counts;
            }
            if(before!=null){expected=Counts(before);}
            var actual=Counts(after);foreach(var pair in expected){if(actual[pair.Key]!=pair.Value){throw new InvalidDataException("LOD removed or duplicated a declared connection edge.");}}
        }

        /// <summary>独立page形式は契約を失うので使用せず、v7 metadataのCRC対象blockへ保存する。</summary>
        internal byte[] Serialize(){
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)){
                writer.Write(this.FrameId);WriteVector(writer,this.Minimum);WriteVector(writer,this.Extent);writer.Write(this.BuilderBits);writer.Write(this.MaximumStep);writer.Write(this.MaximumRootTriangles);writer.Write(this.BoundaryCount);
                foreach(var boundary in this.boundaries){writer.Write(boundary.Id);writer.Write(boundary.Count);for(int i=0;i<boundary.Count;i++){writer.Write(boundary.Vertex(i));WriteVector(writer,boundary.Position(i));}}
                return stream.ToArray();
            }
        }
        internal static VirtualGeometryConnection Deserialize(byte[] bytes){
            try{using(var reader=new BinaryReader(new MemoryStream(bytes,false))){
                string frame=reader.ReadString();Vector3 min=ReadVector(reader),extent=ReadVector(reader);int bits=reader.ReadInt32();float step=reader.ReadSingle();int budget=reader.ReadInt32(),count=reader.ReadInt32();
                if(count<=0||count>65536||count>bytes.Length/8){throw new InvalidDataException("Invalid connection boundary count.");}
                var boundaries=new VirtualGeometryConnectionBoundary[count];
                for(int b=0;b<count;b++){
                    string id=reader.ReadString();int samples=reader.ReadInt32();if(samples<2||samples>(reader.BaseStream.Length-reader.BaseStream.Position)/16){throw new InvalidDataException("Invalid connection sample count.");}
                    var vertices=new int[samples];var positions=new Vector3[samples];for(int i=0;i<samples;i++){vertices[i]=reader.ReadInt32();positions[i]=ReadVector(reader);}boundaries[b]=new VirtualGeometryConnectionBoundary(id,vertices,positions);
                }
                if(reader.BaseStream.Position!=bytes.Length){throw new InvalidDataException("Trailing connection data.");}
                return new VirtualGeometryConnection(frame,min,extent,bits,step,budget,boundaries);
            }}catch(ArgumentException error){throw new InvalidDataException("Invalid connection contract.",error);}
        }
        private static void WriteVector(BinaryWriter writer,Vector3 p){writer.Write(p.x);writer.Write(p.y);writer.Write(p.z);}
        private static Vector3 ReadVector(BinaryReader reader)=>new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
    }

    /// <summary>接続集合のCPU公開判定。snapshot使用中のpage寿命は呼出し側が保持する。既存Rendererへ自動接続はしない。</summary>
    public sealed class VirtualGeometryConnectedPublication{
        private readonly VirtualGeometryStreamMetadata[] archives;
        public VirtualGeometryConnectedPublication(params VirtualGeometryStreamMetadata[] archives){
            if(archives==null||archives.Length<2){throw new ArgumentException("A complete connected component is required.");}
            this.archives=(VirtualGeometryStreamMetadata[])archives.Clone();
            var owners=new Dictionary<string,List<(int,VirtualGeometryConnectionBoundary)>>(StringComparer.Ordinal);
            VirtualGeometryConnection frame=archives[0]?.Connection;if(frame==null){throw new ArgumentException("Connected metadata required.");}
            for(int a=0;a<archives.Length;a++){
                var connection=archives[a]?.Connection;if(!frame.SameFrame(connection)){throw new ArgumentException("Connection frames do not match.");}
                for(int b=0;b<connection.BoundaryCount;b++){
                    var boundary=connection.Boundary(b);if(!owners.TryGetValue(boundary.Id,out var list)){list=new List<(int,VirtualGeometryConnectionBoundary)>();owners.Add(boundary.Id,list);}list.Add((a,boundary));
                }
            }
            foreach(var pair in owners){
                var list=pair.Value;if(list.Count!=2||list[0].Item1==list[1].Item1){throw new ArgumentException("Every declared boundary needs exactly two archive owners.");}
                var left=list[0].Item2;var right=list[1].Item2;if(left.Count!=right.Count){throw new ArgumentException("Boundary sampling differs.");}
                for(int i=0;i<left.Count;i++){if(!VirtualGeometryConnection.Same(left.Position(i),right.Position(right.Count-1-i))){throw new ArgumentException("Boundary geometry or orientation differs.");}}
            }
        }
        /// <summary>leaf/rootの完全表現を集合として返す。詳細不足はrootへ戻し、root不足なら空集合を返す。</summary>
        public bool TryPublish(bool[] preferLeaves,Func<int,int,bool> pageReady,out uint[][] nodes){
            if(preferLeaves==null||preferLeaves.Length!=this.archives.Length||pageReady==null){throw new ArgumentException("Invalid publication request.");}
            nodes=Array.Empty<uint[]>();
            for(int a=0;a<this.archives.Length;a++){if(!pageReady(a,0)){return false;}}
            var result=new uint[this.archives.Length][];
            for(int a=0;a<this.archives.Length;a++){
                var metadata=this.archives[a];var selected=new List<uint>();bool ready=preferLeaves[a];
                if(ready){for(int n=0;n<metadata.Nodes.Length;n++){if(metadata.Nodes[n].ChildCount==0){if(!pageReady(a,(int)metadata.Nodes[n].PageId)){ready=false;break;}selected.Add((uint)n);}}}
                if(!ready){selected.Clear();foreach(uint root in metadata.Roots){if(root!=uint.MaxValue){selected.Add(root);}}}
                result[a]=selected.ToArray();
            }
            nodes=result;return true;
        }
        /// <summary>既存CPU selectorの完全cutを接続集合として公開する。部分的なgroup出力はSelectedClustersを正本にする。</summary>
        public bool TrySelect(VirtualGeometryLodSelectionContext[] contexts,Func<int,int,bool> pageReady,out VirtualGeometryLodSelectionResult[] cuts){
            if(contexts==null||contexts.Length!=this.archives.Length||pageReady==null){throw new ArgumentException("Invalid connected selection request.");}
            cuts=Array.Empty<VirtualGeometryLodSelectionResult>();
            for(int a=0;a<this.archives.Length;a++){
                if(!contexts[0].ObjectToWorld.Equals(contexts[a].ObjectToWorld)){throw new ArgumentException("A common local connection frame requires identical placement transforms.");}
                if(!pageReady(a,0)){return false;}
            }
            var result=new VirtualGeometryLodSelectionResult[this.archives.Length];
            for(int a=0;a<this.archives.Length;a++){
                var m=this.archives[a];int archive=a;
                var page=new VirtualGeometryPage(Array.Empty<VirtualGeometryPackedVertex>(),Array.Empty<uint>(),m.Clusters,m.Nodes,m.GroupLinks,m.Roots,m.Roots.Length,m.Bounds,m.Connection);
                result[a]=VirtualGeometryCpuReferenceSelector.Select(page,contexts[a],p=>pageReady(archive,(int)p),null);
            }
            cuts=result;return true;
        }
    }
}
