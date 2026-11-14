using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualizedGeometry{
    // VirtualGeometryPackedVertex は Rendering/VirtualGeometryPackedVertex.cs（Omni 側。実行時生成の cluster と共有）にある。

    /// <summary>
    /// 1クラスタの描画範囲。階層の置換単位はVirtualGeometryHierarchyNode(group)が保持する。
    /// <see cref="Parent"/> はこのclusterを入力に取るgroup(消費者。最粗のgroupのclusterは -1)、<see cref="ChildStart"/> はこのclusterを出力するgroup(生産者)のnode index。
    /// </summary>
    [Serializable,StructLayout(LayoutKind.Sequential,Pack=4)]
    public struct VirtualGeometryCluster{
        public const int Stride=48;
        public Vector3 BoundsCenter;
        public float BoundsRadius;
        public uint FirstIndex;
        public uint IndexCount;
        public uint MaterialSlot;
        public uint PageId;
        public float GeometricError;
        public int Parent;
        public uint ChildStart;
        public uint ChildCount;
    }

    [Serializable,StructLayout(LayoutKind.Sequential,Pack=4)]
    public struct VirtualGeometryMaterialRange{
        public const int Stride=16;
        public uint OutputStart;
        public uint OutputCapacity;
        public uint RootNode;
        public uint Reserved;
    }
    /// <summary>
    /// 階層のgroup。入力clusterを束ねて外周を固定して簡略化し、出力cluster(<see cref="FirstCluster"/>、<see cref="ClusterCount"/>)を作る。
    /// 出力clusterは次の段で別のgroupへ振り分けられるので、groupの関係は木ではなくDAGになる。
    /// <see cref="GeometricError"/> と bounds は出力(簡略化後)のもので、入力のgroupより単調に大きく、入力のgroupの球を含む。
    /// <see cref="FirstChild"/>、<see cref="ChildCount"/> は、入力clusterを出力しているgroup(生産者)のindexが並ぶ <see cref="VirtualGeometryPage.GroupLinks"/> の範囲。
    /// 段0のgroupは入力を持たず(ChildCount=0)、leaf cluster 1つを出力する。<see cref="LeafStart"/>、<see cref="LeafCount"/> は使わない。
    /// </summary>
    [Serializable,StructLayout(LayoutKind.Sequential,Pack=4)]
    public struct VirtualGeometryHierarchyNode{
        public const int Stride=64;
        public Vector3 BoundsCenter;
        public float BoundsRadius;
        public float GeometricError;
        public uint FirstCluster;
        public uint ClusterCount;
        public uint FirstChild;
        public uint ChildCount;
        public uint PageId;
        public uint MaterialSlot;
        public uint Level;
        public uint LeafStart;
        public uint LeafCount;
        public uint Reserved0;
        public uint Reserved1;
    }

    /// <summary>階層から導く共通規則。変換時のProxy生成と、streamingの常駐page決定で同じ段を使う。</summary>
    public static class VirtualGeometryHierarchy{
        /// <summary>低密度Proxy(影・fallback)に使うgroup。最粗のgroup(root)の出力。</summary>
        public static uint ProxyNode(VirtualGeometryHierarchyNode[] nodes,uint root){
            return root;
        }

        /// <summary>
        /// groupのindexを、段(Level)の昇順(同じ段ではindexの昇順)に並べた配列と、各段の先頭の位置(長さ MaximumLevel+2。段 L は starts[L] から starts[L+1] の手前まで)。
        /// GPUの階層選択は、段ごとに、その段のgroupだけを並列に処理する。
        /// </summary>
        public static uint[] SortByLevel(VirtualGeometryHierarchyNode[] nodes,out int[] starts){
            int maximum=MaximumLevel(nodes);
            starts=new int[maximum+2];
            for(int i=0;i<nodes.Length;i++){starts[nodes[i].Level+1]++;}
            for(int level=0;level<=maximum;level++){starts[level+1]+=starts[level];}
            var cursor=new int[maximum+1];
            for(int level=0;level<=maximum;level++){cursor[level]=starts[level];}
            var sorted=new uint[nodes.Length];
            for(int i=0;i<nodes.Length;i++){sorted[cursor[nodes[i].Level]++]=(uint)i;}
            return sorted;
        }

        /// <summary>1 つの chunk(GPU の 1 thread group)が受け持つ group の数。</summary>
        public const int ChunkSize=64;

        /// <summary>
        /// 階層(BVH)の中間の段。段 1 以上の group(<see cref="SortByLevel"/> の starts[1] 以降)を、段の中で Morton 順(中心の空間の並び)に並べ替え、<see cref="ChunkSize"/> 個ずつの chunk にして、
        /// chunk ごとに「members の境界の球を含む球」と「members の誤差の最大」を作る(float4 を 2 つずつ: 中心 xyz・半径、誤差の最大・0・0・0)。
        /// GPU は chunk の誤差の最大を、球の手前の端までの距離で割った値(members の画面上の誤差の上限)が閾値以下なら、chunk の group を 1 つずつ判定せずに戻る。
        /// 同じ段の group の判定は互いに独立なので、並べ替えても結果は変わらない。root(material の階層の根)を含む chunk は、誤差の最大を float.MaxValue にして、必ず判定させる。
        /// </summary>
        public static Vector4[] BuildGroupChunks(VirtualGeometryHierarchyNode[] nodes,uint[] sorted,int[] starts,uint[] roots){
            int maximum=starts.Length-2;
            if(maximum<1){return Array.Empty<Vector4>();}
            Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),high=new Vector3(float.MinValue,float.MinValue,float.MinValue);
            for(int i=0;i<nodes.Length;i++){low=Vector3.Min(low,nodes[i].BoundsCenter);high=Vector3.Max(high,nodes[i].BoundsCenter);}
            Vector3 size=high-low;
            for(int level=1;level<=maximum;level++){
                int begin=starts[level],count=starts[level+1]-begin;
                if(count<=1){continue;}
                var keys=new uint[count];var items=new uint[count];
                for(int i=0;i<count;i++){
                    items[i]=sorted[begin+i];
                    Vector3 p=nodes[items[i]].BoundsCenter-low;
                    keys[i]=Morton(Quantize10(p.x,size.x),Quantize10(p.y,size.y),Quantize10(p.z,size.z));
                }
                Array.Sort(keys,items);
                Array.Copy(items,0,sorted,begin,count);
            }
            var isRoot=new HashSet<uint>();
            if(roots!=null){foreach(uint root in roots){if(root!=uint.MaxValue){isRoot.Add(root);}}}
            int first=starts[1],total=starts[maximum+1]-first;
            int chunkCount=(total+ChunkSize-1)/ChunkSize;
            var chunks=new Vector4[chunkCount*2];
            for(int c=0;c<chunkCount;c++){
                int begin=first+c*ChunkSize,end=Math.Min(begin+ChunkSize,first+total);
                Vector3 boxLow=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),boxHigh=new Vector3(float.MinValue,float.MinValue,float.MinValue);
                float maximumError=0f;bool containsRoot=false;
                for(int i=begin;i<end;i++){
                    VirtualGeometryHierarchyNode node=nodes[sorted[i]];
                    Vector3 extent=new Vector3(node.BoundsRadius,node.BoundsRadius,node.BoundsRadius);
                    boxLow=Vector3.Min(boxLow,node.BoundsCenter-extent);boxHigh=Vector3.Max(boxHigh,node.BoundsCenter+extent);
                    maximumError=Mathf.Max(maximumError,node.GeometricError);
                    if(isRoot.Contains(sorted[i])){containsRoot=true;}
                }
                Vector3 center=(boxLow+boxHigh)*0.5f;float radius=0f;
                for(int i=begin;i<end;i++){
                    VirtualGeometryHierarchyNode node=nodes[sorted[i]];
                    radius=Mathf.Max(radius,Vector3.Distance(center,node.BoundsCenter)+node.BoundsRadius);
                }
                // 浮動小数の丸めで球が members を含まなくならないよう、少しだけ広げる。
                radius=radius*(1f+1e-5f)+1e-6f;
                chunks[c*2]=new Vector4(center.x,center.y,center.z,radius);
                chunks[c*2+1]=new Vector4(containsRoot?float.MaxValue:maximumError,0f,0f,0f);
            }
            return chunks;
        }

        private static uint Quantize10(float value,float extent){
            if(!(extent>0f)){return 0;}
            float normalized=value/extent;
            return (uint)Mathf.Clamp(Mathf.FloorToInt(normalized*1023f),0,1023);
        }

        private static uint Spread(uint v){
            v=(v|(v<<16))&0x030000FFu;v=(v|(v<<8))&0x0300F00Fu;v=(v|(v<<4))&0x030C30C3u;v=(v|(v<<2))&0x09249249u;return v;
        }
        private static uint Morton(uint x,uint y,uint z)=>Spread(x)|(Spread(y)<<1)|(Spread(z)<<2);

        /// <summary>groupの段(Level)の最大値。GPUの階層選択は、この段から0へ向かって1段ずつ細分化の可否を決める。</summary>
        public static int MaximumLevel(VirtualGeometryHierarchyNode[] nodes){
            uint maximum=0;
            for(int i=0;i<nodes.Length;i++){maximum=Math.Max(maximum,nodes[i].Level);}
            return (int)maximum;
        }
    }

    /// <summary>検証済みページのCPU表現。ランタイムは必要ページだけをこの単位で読み込む。</summary>
    public sealed class VirtualGeometryPage{
        /// <summary>独立archive接続の正本。存在するときはstream codec v7で保存する。</summary>
        public VirtualGeometryConnection Connection{get;}
        public VirtualGeometryPackedVertex[] Vertices{get;}
        public uint[] Indices{get;}
        public VirtualGeometryCluster[] Clusters{get;}
        public VirtualGeometryHierarchyNode[] Nodes{get;}
        public uint[] RootNodeIndices{get;}
        /// <summary>各groupの入力を出力しているgroup(生産者)のindex。nodeの <c>FirstChild</c>、<c>ChildCount</c> がこの配列の範囲を指す。</summary>
        public uint[] GroupLinks{get;}
        public int MaterialCount{get;}
        public Bounds Bounds{get;}

        public VirtualGeometryPage(VirtualGeometryPackedVertex[] vertices,uint[] indices,VirtualGeometryCluster[] clusters,int materialCount,Bounds bounds){
            this.Vertices=vertices??throw new ArgumentNullException(nameof(vertices));
            this.Indices=indices??throw new ArgumentNullException(nameof(indices));
            this.Clusters=clusters??throw new ArgumentNullException(nameof(clusters));
            this.Nodes=Array.Empty<VirtualGeometryHierarchyNode>();
            this.GroupLinks=Array.Empty<uint>();
            this.RootNodeIndices=CreateEmptyRoots(materialCount);
            this.MaterialCount=materialCount;
            this.Bounds=bounds;
        }

        public VirtualGeometryPage(VirtualGeometryPackedVertex[] vertices,uint[] indices,VirtualGeometryCluster[] clusters,VirtualGeometryHierarchyNode[] nodes,uint[] groupLinks,uint[] rootNodeIndices,int materialCount,Bounds bounds,VirtualGeometryConnection connection=null){
            this.Connection=connection;
            this.Vertices=vertices??throw new ArgumentNullException(nameof(vertices));
            this.Indices=indices??throw new ArgumentNullException(nameof(indices));
            this.Clusters=clusters??throw new ArgumentNullException(nameof(clusters));
            this.Nodes=nodes??throw new ArgumentNullException(nameof(nodes));
            this.GroupLinks=groupLinks??throw new ArgumentNullException(nameof(groupLinks));
            this.RootNodeIndices=rootNodeIndices??throw new ArgumentNullException(nameof(rootNodeIndices));
            this.MaterialCount=materialCount;
            this.Bounds=bounds;
        }

        private static uint[] CreateEmptyRoots(int materialCount){
            if(materialCount<0){throw new ArgumentOutOfRangeException(nameof(materialCount));}
            uint[] roots=new uint[materialCount];
            for(int i=0;i<roots.Length;i++){roots[i]=uint.MaxValue;}
            return roots;
        }
    }
}
