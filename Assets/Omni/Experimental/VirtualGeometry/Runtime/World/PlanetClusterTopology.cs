using System;

namespace VirtualGeometry.World{
    /// <summary>8×8格子と8 quadの両面skirtを、共有indexからCellの頂点配置へ写すCPU参照。</summary>
    public sealed class PlanetClusterTopology{
        public const int ClusterQuads=8;
        public const int GridVertices=81;
        public const int SkirtVertices=18;
        public const int GridIndexCount=384;
        public const int SkirtIndexCount=96;
        public int CellQuads{get;}
        public int ClustersPerSide{get;}
        public int GridClusterCount{get;}
        public int ClusterCount{get;}
        public int SlotVertexCount{get;}

        public PlanetClusterTopology(int cellQuads){
            if(cellQuads<ClusterQuads||cellQuads%ClusterQuads!=0){throw new ArgumentOutOfRangeException(nameof(cellQuads));}
            // slot内番号と候補数は既存のintサイズの配列・bufferに収まらなければならない。
            long side=(long)cellQuads+1,clusters=cellQuads/ClusterQuads;
            long vertices=side*side+4*side,totalClusters=clusters*clusters+4*clusters;
            if(vertices>int.MaxValue||totalClusters>int.MaxValue){throw new ArgumentOutOfRangeException(nameof(cellQuads));}
            CellQuads=cellQuads;ClustersPerSide=(int)clusters;GridClusterCount=(int)(clusters*clusters);
            ClusterCount=(int)totalClusters;SlotVertexCount=(int)vertices;
        }

        /// <summary>PlanarGridPageと同じ並び。格子が先、続いて辺0〜3のskirt。</summary>
        public uint SlotVertex(int cluster,uint localVertex){
            if((uint)cluster>=(uint)ClusterCount){throw new ArgumentOutOfRangeException(nameof(cluster));}
            int side=CellQuads+1;
            if(cluster<GridClusterCount){
                if(localVertex>=GridVertices){throw new ArgumentOutOfRangeException(nameof(localVertex));}
                int x=cluster%ClustersPerSide*ClusterQuads+(int)localVertex%9;
                int y=cluster/ClustersPerSide*ClusterQuads+(int)localVertex/9;
                return (uint)(y*side+x);
            }
            if(localVertex>=SkirtVertices){throw new ArgumentOutOfRangeException(nameof(localVertex));}
            int skirtCluster=cluster-GridClusterCount,edge=skirtCluster/ClustersPerSide;
            int t=skirtCluster%ClustersPerSide*ClusterQuads+(int)localVertex%9;
            if(localVertex>=9){return (uint)(side*side+edge*side+t);}
            switch(edge){
                case 0:return (uint)t;
                case 1:return (uint)(t*side+CellQuads);
                case 2:return (uint)(CellQuads*side+t);
                default:return (uint)(t*side);
            }
        }

        public static ushort[] CreateGridIndices(){
            var indices=new ushort[GridIndexCount];int i=0;
            for(int y=0;y<ClusterQuads;y++){
                for(int x=0;x<ClusterQuads;x++){
                    int a=y*9+x,b=a+1,c=a+9,d=c+1;
                    indices[i++]=(ushort)a;indices[i++]=(ushort)c;indices[i++]=(ushort)b;
                    indices[i++]=(ushort)b;indices[i++]=(ushort)c;indices[i++]=(ushort)d;
                }
            }
            return indices;
        }

        public static ushort[] CreateSkirtIndices(){
            var indices=new ushort[SkirtIndexCount];int i=0;
            for(int t=0;t<ClusterQuads;t++){
                int g0=t,g1=t+1,s0=t+9,s1=t+10;
                indices[i++]=(ushort)g0;indices[i++]=(ushort)s0;indices[i++]=(ushort)g1;
                indices[i++]=(ushort)g1;indices[i++]=(ushort)s0;indices[i++]=(ushort)s1;
                indices[i++]=(ushort)g0;indices[i++]=(ushort)g1;indices[i++]=(ushort)s0;
                indices[i++]=(ushort)g1;indices[i++]=(ushort)s1;indices[i++]=(ushort)s0;
            }
            return indices;
        }
    }
}
