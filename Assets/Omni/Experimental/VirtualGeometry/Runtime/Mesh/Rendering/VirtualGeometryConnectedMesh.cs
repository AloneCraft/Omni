using System;
using System.Collections.Generic;
using UnityEngine;
using L=Omni.Logical;

namespace VirtualizedGeometry{
    /// <summary>
    /// 正本頂点を 1 回だけ持つ入れ物。同じ頂点を使う接続(隣の region・Cell の境目の頂点の置き場)で共有する。作った後は変えない。
    /// 接続 1 点ごとに頂点(約 104 バイト)を写すと、新しい region ごとに 30〜70 KB を確保し、GC の大半になった(2026-11-22)。
    /// </summary>
    public sealed class VirtualGeometrySharedVertexReference{
        public readonly VirtualGeometrySharedVertex Value;
        public VirtualGeometrySharedVertexReference(in VirtualGeometrySharedVertex value){Value=value;}
    }
    /// <summary>局所meshの頂点を、共有Logical正本へ結ぶ供給側の明示参照。追加の接続頂点も同じ契約を使う。</summary>
    public readonly struct VirtualGeometryVertexConnection{
        public readonly int LocalIndex;
        private readonly VirtualGeometrySharedVertexReference shared;
        /// <summary>結ぶ正本頂点(共有の入れ物の中身を参照で返す。写さない)。</summary>
        public ref readonly VirtualGeometrySharedVertex Vertex=>ref shared.Value;
        /// <summary>正本頂点の共有の入れ物(同じ頂点を使う接続どうしで同じ物)。</summary>
        public VirtualGeometrySharedVertexReference SharedVertex=>shared;
        public readonly Vector3 Normal;
        public readonly Vector2 Uv;
        /// <summary>頂点を渡すと、この接続だけの入れ物を作る。多くの接続で同じ頂点を使うなら、共有の入れ物を渡す版を使う。</summary>
        public VirtualGeometryVertexConnection(int localIndex,in VirtualGeometrySharedVertex vertex,Vector3 normal,Vector2 uv):this(localIndex,new VirtualGeometrySharedVertexReference(in vertex),normal,uv){}
        public VirtualGeometryVertexConnection(int localIndex,VirtualGeometrySharedVertexReference vertex,Vector3 normal,Vector2 uv){
            LocalIndex=localIndex;shared=vertex??throw new ArgumentNullException(nameof(vertex));Normal=normal;Uv=uv;
        }
    }
    /// <summary>同じpageと境界パターンの準備済み三角形。LODは公開cutが決める。配列は供給元が所有し、公開後は変更しない。</summary>
    public sealed class VirtualGeometryConnectedRegion{
        public readonly int Group;
        public readonly object Pattern;
        public readonly VirtualGeometryPage Topology;
        public readonly VirtualGeometryVertexConnection[] Connections;
        public readonly uint[] TriangleIndices;
        public readonly float BoundsPadding;
        public readonly int DetailLevel;
        [ThreadStatic] private static bool[] seenScratch;
        public VirtualGeometryConnectedRegion(int group,object pattern,VirtualGeometryPage topology,VirtualGeometryVertexConnection[] connections,uint[] triangleIndices,float boundsPadding,int detailLevel=0){
            if(pattern==null||topology==null||connections==null||triangleIndices==null||!float.IsFinite(boundsPadding)||boundsPadding<0){throw new ArgumentException("Invalid connected page description.");}
            if(group<0||detailLevel<0||triangleIndices.Length==0||triangleIndices.Length%3!=0){throw new ArgumentException("Invalid connected region or triangle count.");}
            // 重複の判定は、region を作るたびに集合を作らず、スレッドごとの印の配列で行う(終わったら印を消す)。
            var seen=seenScratch;if(seen==null||seen.Length<topology.Vertices.Length){seen=seenScratch=new bool[topology.Vertices.Length];}
            try{
                foreach(var connection in connections){
                    if(connection.LocalIndex<0||connection.LocalIndex>=topology.Vertices.Length||seen[connection.LocalIndex]||
                        !float.IsFinite(connection.Normal.x)||!float.IsFinite(connection.Normal.y)||!float.IsFinite(connection.Normal.z)||!float.IsFinite(connection.Uv.x)||!float.IsFinite(connection.Uv.y)){throw new ArgumentException("Invalid or duplicate connected vertex reference.");}
                    seen[connection.LocalIndex]=true;
                }
            }finally{
                foreach(var connection in connections){if(connection.LocalIndex>=0&&connection.LocalIndex<seen.Length){seen[connection.LocalIndex]=false;}}
            }
            foreach(uint index in triangleIndices){if(index>=topology.Vertices.Length){throw new ArgumentException("Connected triangle index is outside the local vertex range.");}}
            // 公開済みの三角形と独立してGPUが別のLODを選ぶpageは、この接続契約では受け付けない。
            foreach(var node in topology.Nodes){if(node.GeometricError!=0){throw new ArgumentException("Connected page LOD must be resolved by the published group cut.");}}
            int next=0;
            foreach(uint root in topology.RootNodeIndices){var node=topology.Nodes[root];for(uint cluster=0;cluster<node.ClusterCount;cluster++){
                var part=topology.Clusters[node.FirstCluster+cluster];for(uint index=part.FirstIndex;index<part.FirstIndex+part.IndexCount;index++){
                    if(next>=triangleIndices.Length||triangleIndices[next++]!=topology.Indices[index]){throw new ArgumentException("Contact triangles differ from the connected draw frontier.");}
                }
            }}
            if(next!=triangleIndices.Length){throw new ArgumentException("Contact triangles contain geometry outside the connected draw frontier.");}
            Group=group;Pattern=pattern;Topology=topology;Connections=connections;TriangleIndices=triangleIndices;BoundsPadding=boundsPadding;DetailLevel=detailLevel;
        }
    }
    /// <summary>完全な置換cutを一つの公開単位にする。準備前には旧cutを保持する。</summary>
    public sealed class VirtualGeometryConnectedCut{
        public readonly int Epoch;
        public readonly int[] Groups;
        public readonly VirtualGeometryConnectedRegion[] Regions;
        // 一意かどうかの確認用の入れ物(公開 cut を作るたびに集合を作らない)。
        [ThreadStatic] private static HashSet<int> uniqueScratch;
        public VirtualGeometryConnectedCut(int epoch,int[] groups,VirtualGeometryConnectedRegion[] regions){
            if(groups==null||regions==null||groups.Length==0||groups.Length!=regions.Length){throw new ArgumentException("Invalid connected publication cut.");}
            var unique=uniqueScratch??(uniqueScratch=new HashSet<int>());unique.Clear();for(int i=0;i<groups.Length;i++){if(regions[i]==null||groups[i]!=regions[i].Group||!unique.Add(groups[i])){throw new ArgumentException("Connected cut groups must be unique and match their region descriptions.");}}
            Epoch=epoch;Groups=groups;Regions=regions;
        }
        public bool Matches(int epoch,IReadOnlyList<int> groups){
            if(Epoch!=epoch||groups==null||Groups.Length!=groups.Count){return false;}
            for(int i=0;i<Groups.Length;i++){if(Groups[i]!=groups[i]){return false;}}return true;
        }
        /// <summary>sourceのepoch内で不変なregionを再包装しても、進行中のGPU準備を破棄しない。</summary>
        internal bool SamePublication(VirtualGeometryConnectedCut other){
            if(ReferenceEquals(this,other)){return true;}
            if(other==null||!Matches(other.Epoch,other.Groups)){return false;}
            for(int i=0;i<Regions.Length;i++){if(!ReferenceEquals(Regions[i],other.Regions[i])){return false;}}
            return true;
        }
    }
    /// <summary>任意meshの接続、局所配置と共通描画原点を供給する口。惑星のface/XY/格子はこの実装側だけが扱う。</summary>
    public interface IVirtualGeometryConnectedMeshSource{
        bool TryPrepareCut(IReadOnlyList<int> groups,IVirtualGeometryGeometryResidency residency,Func<int,VirtualGeometryPackedVertex[]> vertices,VirtualGeometryConnectedCut previous,out VirtualGeometryConnectedCut cut);
        bool TrySharedFrame(in VirtualGeometryGeometryView frame,object previous,out object state,out L.Vector3 origin);
        bool TrySharedPlacement(int group,in VirtualGeometryGeometryView frame,object sharedFrame,MaterialPropertyBlock properties,out Matrix4x4 objectToWorld);
    }
}
