using System.Collections.Generic;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>
    /// 1 つの Cell の境界(64 quad の外周 256 点)の、準備済みの正本頂点。局所の頂点番号(y*65+x)で引く。
    /// 以前は Dictionary&lt;int,頂点&gt; だった。Cell ごとに 256 件を足す間に、辞書は大きさを何度も倍にして配列を捨て、
    /// 1 Cell あたり数百 KB のごみを出した(実際の飛行 20 秒で約 140 MB)。外周の点の数は固定なので、配列で足りる。
    /// 配列は最初の <see cref="Add"/> まで作らない(境界を準備しない Cell は何も持たない)。main thread 専用。
    /// </summary>
    internal sealed class PlanetBoundaryVertices{
        private const int Quads=64,Side=Quads+1,SlotCount=Quads*4;
        // 頂点は共有の入れ物で持つ(接続の region と同じ物を指す。1 点 8 バイト。2026-11-22)。空きの印は null。
        private VirtualGeometrySharedVertexReference[] vertices;
        /// <summary>準備済みの点の数。</summary>
        internal int Count{get;private set;}
        /// <summary>局所の頂点番号が外周なら、その並びの番号(0〜255)。外周でなければ -1。上辺 0〜64、左右の辺は 1 行に 2 点、下辺 191〜255。</summary>
        internal static int SlotOf(int localIndex){
            if(localIndex<0||localIndex>=Side*Side){return -1;}
            int y=localIndex/Side,x=localIndex-y*Side;
            if(y==0){return x;}
            if(y==Quads){return Side+(Quads-1)*2+x;}
            if(x==0){return Side+(y-1)*2;}
            if(x==Quads){return Side+(y-1)*2+1;}
            return -1;
        }
        internal bool Contains(int localIndex){int slot=SlotOf(localIndex);return slot>=0&&vertices!=null&&vertices[slot]!=null;}
        internal bool TryGet(int localIndex,out VirtualGeometrySharedVertex vertex){
            if(TryGetShared(localIndex,out var shared)){vertex=shared.Value;return true;}
            vertex=default;return false;
        }
        /// <summary>準備済みの点の、共有の入れ物。</summary>
        internal bool TryGetShared(int localIndex,out VirtualGeometrySharedVertexReference vertex){
            int slot=SlotOf(localIndex);
            vertex=slot>=0&&vertices!=null?vertices[slot]:null;
            return vertex!=null;
        }
        /// <summary>外周の点を足す(すでにある点は置き換える)。外周でない番号は不正。頂点を渡すと、新しい入れ物を作る。</summary>
        internal void Add(int localIndex,in VirtualGeometrySharedVertex vertex){Add(localIndex,new VirtualGeometrySharedVertexReference(in vertex));}
        /// <summary>外周の点を、共有の入れ物で足す(すでにある点は置き換える)。</summary>
        internal void Add(int localIndex,VirtualGeometrySharedVertexReference vertex){
            if(vertex==null){throw new System.ArgumentNullException(nameof(vertex));}
            int slot=SlotOf(localIndex);
            if(slot<0){throw new System.ArgumentOutOfRangeException(nameof(localIndex));}
            if(vertices==null){vertices=new VirtualGeometrySharedVertexReference[SlotCount];}
            if(vertices[slot]==null){Count++;}
            vertices[slot]=vertex;
        }
        /// <summary>準備済みの点を、頂点 ID をキーにして辞書へ写す(隣の細かい Cell の境界を粗い側から参照するため)。</summary>
        internal void CopyInto(Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertex> destination){
            if(vertices==null){return;}
            for(int slot=0;slot<SlotCount;slot++){var value=vertices[slot];if(value!=null){destination[value.Value.Id]=value.Value;}}
        }
        /// <summary>準備済みの点の共有の入れ物を、頂点 ID をキーにして辞書へ写す。</summary>
        internal void CopyInto(Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexReference> destination){
            if(vertices==null){return;}
            for(int slot=0;slot<SlotCount;slot++){var value=vertices[slot];if(value!=null){destination[value.Value.Id]=value;}}
        }
    }
}
