using System;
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

        /// <summary>groupの段(Level)の最大値。GPUの階層選択は、この段から0へ向かって1段ずつ細分化の可否を決める。</summary>
        public static int MaximumLevel(VirtualGeometryHierarchyNode[] nodes){
            uint maximum=0;
            for(int i=0;i<nodes.Length;i++){maximum=Math.Max(maximum,nodes[i].Level);}
            return (int)maximum;
        }
    }

    /// <summary>検証済みページのCPU表現。ランタイムは必要ページだけをこの単位で読み込む。</summary>
    public sealed class VirtualGeometryPage{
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

        public VirtualGeometryPage(VirtualGeometryPackedVertex[] vertices,uint[] indices,VirtualGeometryCluster[] clusters,VirtualGeometryHierarchyNode[] nodes,uint[] groupLinks,uint[] rootNodeIndices,int materialCount,Bounds bounds){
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
