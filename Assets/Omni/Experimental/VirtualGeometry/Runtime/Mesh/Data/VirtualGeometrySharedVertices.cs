using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using L=Omni.Logical;

namespace VirtualizedGeometry{
    /// <summary>Sourceに依存しない正本位置の識別。隣接sourceは同じdomainと番号を合意して供給する。</summary>
    public readonly struct VirtualGeometrySharedVertexId:IEquatable<VirtualGeometrySharedVertexId>{
        public readonly Guid Domain;
        public readonly ulong Value;
        public VirtualGeometrySharedVertexId(Guid domain,ulong value){if(domain==Guid.Empty){throw new ArgumentException("A vertex domain is required.");}Domain=domain;Value=value;}
        public bool Equals(VirtualGeometrySharedVertexId other)=>Domain==other.Domain&&Value==other.Value;
        public override bool Equals(object obj)=>obj is VirtualGeometrySharedVertexId other&&Equals(other);
        public override int GetHashCode()=>HashCode.Combine(Domain,Value);
    }
    public readonly struct VirtualGeometrySharedVertex{
        public readonly VirtualGeometrySharedVertexId Id;
        public readonly ulong Revision;
        public readonly L.Vector3 Position;
        public VirtualGeometrySharedVertex(VirtualGeometrySharedVertexId id,ulong revision,in L.Vector3 position){Id=id;Revision=revision;Position=position;}
    }
    /// <summary>一つのpage/LODの明示index。配列を複製して、公開後の供給側による書換えを防ぐ。</summary>
    public sealed class VirtualGeometrySharedRegion{
        public string PageId{get;}
        public int Lod{get;}
        public bool Ready{get;}
        public bool Cancelled{get;}
        internal readonly VirtualGeometrySharedVertex[] Vertices;
        internal readonly uint[] Indices;
        public int VertexCount=>Vertices.Length;
        public int IndexCount=>Indices.Length;
        public VirtualGeometrySharedRegion(string pageId,int lod,bool ready,bool cancelled,VirtualGeometrySharedVertex[] vertices,uint[] indices){
            if(string.IsNullOrWhiteSpace(pageId)||lod<0||vertices==null||vertices.Length==0||indices==null||indices.Length==0||indices.Length%3!=0){throw new ArgumentException("Invalid indexed region.");}
            PageId=pageId;Lod=lod;Ready=ready;Cancelled=cancelled;Vertices=(VirtualGeometrySharedVertex[])vertices.Clone();Indices=(uint[])indices.Clone();
            foreach(uint index in indices){if(index>=vertices.Length){throw new ArgumentException("Region index is outside its vertex table.");}}
        }
    }
    /// <summary>接地にも描画にも返す、同じ公開世代の正本三角形。</summary>
    public readonly struct VirtualGeometrySharedTriangle{
        public readonly long Generation;
        public readonly int Lod;
        public readonly uint A,B,C;
        public readonly L.Vector3 PositionA,PositionB,PositionC;
        internal VirtualGeometrySharedTriangle(long generation,int lod,uint a,uint b,uint c,in L.Vector3 pa,in L.Vector3 pb,in L.Vector3 pc){
            Generation=generation;Lod=lod;A=a;B=b;C=c;PositionA=pa;PositionB=pb;PositionC=pc;
        }
    }
    /// <summary>
    /// 明示indexを共有位置slotへ結ぶCPU publication host。GPU backendはBeginDraw/Completeのreceiptを実描画完了に結ぶ。
    /// このhost単独ではGPUロードを有効化しない。全てmain threadで使用する。
    /// </summary>
    public sealed class VirtualGeometrySharedVertexPool{
        internal sealed class Entry{
            public readonly VirtualGeometrySharedVertex Vertex;
            public readonly uint Slot;
            public int Owners;
            public Entry(VirtualGeometrySharedVertex vertex,uint slot){Vertex=vertex;Slot=slot;}
        }
        private readonly Dictionary<(VirtualGeometrySharedVertexId,ulong),Entry> entries=new Dictionary<(VirtualGeometrySharedVertexId,ulong),Entry>();
        private readonly Entry[] slots;
        private readonly Stack<uint> free=new Stack<uint>();
        private long generation;
        public int Capacity=>slots.Length;
        public int ResidentVertexCount=>entries.Count;
        public VirtualGeometrySharedVertexPool(int capacity){
            if(capacity<1){throw new ArgumentOutOfRangeException(nameof(capacity));}slots=new Entry[capacity];
            for(int i=capacity-1;i>=0;i--){free.Push((uint)i);}
        }
        /// <summary>未準備/取消/予算不足はfalse。現在のsnapshotは呼出し側が保持し、新公開成功時だけ置き換える。</summary>
        public bool TryPublish(IReadOnlyList<VirtualGeometrySharedRegion> regions,IReadOnlyList<VirtualGeometrySharedVertexId[]> seams,out VirtualGeometrySharedSnapshot snapshot){
            snapshot=null;if(regions==null||regions.Count==0){throw new ArgumentException("A complete component is required.");}
            foreach(var region in regions){if(region==null){throw new ArgumentException("Null region.");}if(!region.Ready||region.Cancelled){return false;}}
            var vertices=new Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertex>();
            var pageIds=new HashSet<string>(StringComparer.Ordinal);
            var triangles=new List<VirtualGeometrySharedVertexId>();
            foreach(var region in regions){
                if(!pageIds.Add(region.PageId)){throw new InvalidDataException("Duplicate component page.");}
                foreach(uint index in region.Indices){
                    var vertex=region.Vertices[index];
                    if(vertex.Id.Domain==Guid.Empty){throw new InvalidDataException("Vertex identity is missing.");}
                    if(vertices.TryGetValue(vertex.Id,out var prior)&&(prior.Revision!=vertex.Revision||!Same(prior.Position,vertex.Position))){throw new InvalidDataException("Conflicting canonical vertex revision or Logical position.");}
                    vertices[vertex.Id]=vertex;triangles.Add(vertex.Id);
                }
            }
            for(int i=0;i<triangles.Count;i+=3){
                var a=vertices[triangles[i]].Position;var b=vertices[triangles[i+1]].Position;var c=vertices[triangles[i+2]].Position;
                if(!L.Vector3.TrySubtract(in b,in a,out var ab)||!L.Vector3.TrySubtract(in c,in a,out var ac)||
                    !ab.X.TryToDouble(out double bx)||!ab.Y.TryToDouble(out double by)||!ab.Z.TryToDouble(out double bz)||
                    !ac.X.TryToDouble(out double cx)||!ac.Y.TryToDouble(out double cy)||!ac.Z.TryToDouble(out double cz)){
                    throw new InvalidDataException("Triangle differences exceed Logical bounds.");
                }
                double scale=Math.Max(Math.Max(Math.Abs(bx),Math.Abs(by)),Math.Max(Math.Abs(bz),Math.Max(Math.Abs(cx),Math.Max(Math.Abs(cy),Math.Abs(cz)))));
                if(!(scale>0)){throw new InvalidDataException("Degenerate shared triangle.");}
                bx/=scale;by/=scale;bz/=scale;cx/=scale;cy/=scale;cz/=scale;
                if(by*cz-bz*cy==0&&bz*cx-bx*cz==0&&bx*cy-by*cx==0){throw new InvalidDataException("Collinear shared triangle.");}
            }
            ValidateTopology(triangles,seams);
            int needed=0;
            foreach(var vertex in vertices.Values){
                if(entries.TryGetValue((vertex.Id,vertex.Revision),out var entry)){
                    if(!Same(entry.Vertex.Position,vertex.Position)){throw new InvalidDataException("A live canonical revision cannot be overwritten.");}
                }else{needed++;}
            }
            if(needed>free.Count){return false;}
            var owned=new List<Entry>(vertices.Count);var map=new Dictionary<VirtualGeometrySharedVertexId,uint>();
            foreach(var vertex in vertices.Values){
                var key=(vertex.Id,vertex.Revision);
                if(!entries.TryGetValue(key,out Entry entry)){uint slot=free.Pop();entry=new Entry(vertex,slot);entries.Add(key,entry);slots[slot]=entry;}
                entry.Owners++;owned.Add(entry);map.Add(vertex.Id,entry.Slot);
            }
            var indices=new uint[triangles.Count];for(int i=0;i<indices.Length;i++){indices[i]=map[triangles[i]];}
            snapshot=new VirtualGeometrySharedSnapshot(this,++generation,owned.ToArray(),indices,regions);return true;
        }
        internal static bool Same(in L.Vector3 a,in L.Vector3 b)=>a.X.Equals(b.X)&&a.Y.Equals(b.Y)&&a.Z.Equals(b.Z);
        private static void ValidateTopology(List<VirtualGeometrySharedVertexId> triangles,IReadOnlyList<VirtualGeometrySharedVertexId[]> seams){
            var directed=new Dictionary<(VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexId),int>();
            var faces=new HashSet<(VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexId)>();
            for(int i=0;i<triangles.Count;i+=3){
                var a=triangles[i];var b=triangles[i+1];var c=triangles[i+2];
                if(a.Equals(b)||b.Equals(c)||c.Equals(a)){throw new InvalidDataException("A triangle repeats a shared vertex.");}
                if(faces.Contains((a,b,c))||faces.Contains((b,c,a))||faces.Contains((c,a,b))||faces.Contains((a,c,b))||faces.Contains((c,b,a))||faces.Contains((b,a,c))){throw new InvalidDataException("Duplicate triangle in connected component.");}
                faces.Add((a,b,c));
                for(int e=0;e<3;e++){
                    var edge=(triangles[i+e],triangles[i+(e+1)%3]);
                    if(directed.ContainsKey(edge)){throw new InvalidDataException("Duplicate directed edge or non-manifold winding.");}directed.Add(edge,1);
                }
            }
            if(seams==null){return;}
            var declared=new HashSet<(VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexId)>();
            foreach(var chain in seams){
                if(chain==null||chain.Length<2){throw new InvalidDataException("A shared seam must contain an oriented chain.");}
                for(int i=1;i<chain.Length;i++){
                    var edge=(chain[i-1],chain[i]);var reverse=(chain[i],chain[i-1]);
                    if(!declared.Add(edge)||declared.Contains(reverse)){throw new InvalidDataException("A seam edge is declared more than once.");}
                    if(!directed.ContainsKey(edge)||!directed.ContainsKey(reverse)){throw new InvalidDataException("Both sides must use every shared boundary edge in opposite directions.");}
                }
            }
        }
        internal L.Vector3 Position(uint slot)=>slots[slot].Vertex.Position;
        /// <summary>共有slotを一つのLogical描画原点から局所化する。領域ごとのfloat行列を位置へ再適用しない。</summary>
        public bool TryRelativePosition(uint slot,in L.Vector3 viewOrigin,out Vector3 position){
            position=default;
            if(slot>=slots.Length||slots[slot]==null||!L.Vector3.TrySubtract(slots[slot].Vertex.Position,in viewOrigin,out var difference)||!difference.TryToFloat3(out Unity.Mathematics.float3 value)){return false;}
            position=value;return true;
        }
        internal void Release(Entry[] owned){
            foreach(var entry in owned){
                if(--entry.Owners!=0){continue;}entries.Remove((entry.Vertex.Id,entry.Vertex.Revision));slots[entry.Slot]=null;free.Push(entry.Slot);
            }
        }
    }
    /// <summary>Immutableなindexと共有slotの所有。retire後も、全Cameraのreceipt完了まで位置を保持する。</summary>
    public sealed class VirtualGeometrySharedSnapshot:IDisposable{
        private readonly VirtualGeometrySharedVertexPool pool;
        private readonly VirtualGeometrySharedVertexPool.Entry[] owned;
        private readonly uint[] indices;
        private readonly Dictionary<string,(int start,int count,int lod)> pages=new Dictionary<string,(int,int,int)>(StringComparer.Ordinal);
        private int draws;
        private bool retired,released,failed;
        public long Generation{get;}
        public int VertexCount=>owned.Length;
        public int IndexCount=>indices.Length;
        public bool Retired=>retired;
        public bool Released=>released;
        public bool Quarantined=>failed;
        public ReadOnlySpan<uint> Indices=>indices;
        internal VirtualGeometrySharedSnapshot(VirtualGeometrySharedVertexPool pool,long generation,VirtualGeometrySharedVertexPool.Entry[] owned,uint[] indices,IReadOnlyList<VirtualGeometrySharedRegion> regions){
            this.pool=pool;Generation=generation;this.owned=owned;this.indices=indices;
            int start=0;foreach(var region in regions){pages.Add(region.PageId,(start,region.IndexCount,region.Lod));start+=region.IndexCount;}
        }
        public bool TryGetTriangle(string pageId,int triangle,out VirtualGeometrySharedTriangle value){
            value=default;if(retired||!pages.TryGetValue(pageId,out var page)||triangle<0||triangle>=page.count/3){return false;}
            int first=page.start+triangle*3;uint a=indices[first],b=indices[first+1],c=indices[first+2];
            value=new VirtualGeometrySharedTriangle(Generation,page.lod,a,b,c,pool.Position(a),pool.Position(b),pool.Position(c));return true;
        }
        public int Lod(string pageId)=>pages[pageId].lod;
        internal bool TryPageRange(string pageId,out int start,out int count){
            start=count=0;if(!pages.TryGetValue(pageId,out var page)){return false;}start=page.start;count=page.count;return true;
        }
        public VirtualGeometrySharedDrawReceipt BeginDraw(object cameraEntityId,long submission){
            if(retired||cameraEntityId==null||submission<1){throw new InvalidOperationException("A retired snapshot cannot enter a new draw, and the exact camera identity is required.");}
            draws++;return new VirtualGeometrySharedDrawReceipt(this,cameraEntityId,submission);
        }
        internal void CompleteDraw(bool success){if(!success){failed=true;}draws--;TryRelease();}
        public void Dispose(){retired=true;TryRelease();}
        private void TryRelease(){if(!retired||released||failed||draws!=0){return;}released=true;pool.Release(owned);}
    }
    public sealed class VirtualGeometrySharedDrawReceipt{
        private VirtualGeometrySharedSnapshot snapshot;
        public object CameraEntityId{get;}
        public long Submission{get;}
        internal VirtualGeometrySharedDrawReceipt(VirtualGeometrySharedSnapshot snapshot,object camera,long submission){this.snapshot=snapshot;CameraEntityId=camera;Submission=submission;}
        public void Complete(bool success){var current=snapshot;snapshot=null;current?.CompleteDraw(success);}
    }
    /// <summary>粗い辺の隣接三角形を置き換える。細境界の同じindexを使い、元の面を重ねて残さない。</summary>
    public static class VirtualGeometrySharedEdgeSplit{
        public static uint[] Replace(uint[] indices,uint[] boundary){
            if(indices==null||indices.Length%3!=0||boundary==null||boundary.Length<3){throw new ArgumentException("An indexed mesh and a split boundary are required.");}
            var unique=new HashSet<uint>(boundary);if(unique.Count!=boundary.Length){throw new InvalidDataException("Boundary repeats a vertex.");}
            uint a=boundary[0],b=boundary[boundary.Length-1];int match=-1,edgeAt=-1;
            for(int i=0;i<indices.Length;i+=3){for(int e=0;e<3;e++){
                if(indices[i+e]==b&&indices[i+(e+1)%3]==a){throw new InvalidDataException("An internal edge is not an exterior connection boundary.");}
                if(indices[i+e]!=a||indices[i+(e+1)%3]!=b){continue;}
                if(match>=0){throw new InvalidDataException("A coarse boundary must have exactly one owning triangle.");}match=i;edgeAt=e;
            }}
            if(match<0){throw new InvalidDataException("The oriented coarse edge does not exist.");}
            uint third=indices[match+(edgeAt+2)%3];if(unique.Contains(third)){throw new InvalidDataException("The split chain includes the opposite vertex.");}
            for(int i=1;i<boundary.Length-1;i++){foreach(uint index in indices){if(index==boundary[i]){throw new InvalidDataException("New boundary vertices already occur in this region; explicit retriangulation is required.");}}}
            var result=new uint[checked(indices.Length+3*(boundary.Length-2))];int at=0;
            for(int i=0;i<indices.Length;i+=3){
                if(i!=match){result[at++]=indices[i];result[at++]=indices[i+1];result[at++]=indices[i+2];continue;}
                for(int k=1;k<boundary.Length;k++){result[at++]=boundary[k-1];result[at++]=boundary[k];result[at++]=third;}
            }
            return result;
        }
    }
}
