using System.Collections.Generic;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>
    /// 平面の地形の Cell が共有する、単位の格子の page(メッシュ版 VG の形式、メモリ上で組む)。
    /// 頂点は <see cref="VirtualGeometryGridLayout"/> と同じ配置(grid (N+1)×(N+1) の後に 4 辺の skirt)で、grid は x・z が [−0.5, 0.5]、y=0、法線 +Y、uv は [0, 1]、skirt は同じ x・z で y=−1。
    /// Cell は instance として描き、描くときに頂点の位置へ (一辺, skirt の深さ, 一辺) を掛ける(<see cref="VirtualGeometryDrawPlacement.VertexScale"/>)ので、Cell の頂点は従来と同じ値になる。
    /// cluster は grid の 8×8 quad ごと(128 三角形)と、辺ごとの skirt(8 quad 分、両面)。階層は「leaf の group が 1 つずつ、それらを束ねる最粗の group が 1 つ」で、簡略化はしない
    /// (Radial の対数写像で曲がる面は、粗い三角形に置き換えられない。細かさは Cell の四分木が決める)。誤差は 0 なので、選択はどの距離でも最粗の group の出力(leaf の写し)を描き、cluster ごとの cull だけが効く。
    /// </summary>
    internal static class PlanarGridPage{
        public const int CellQuads=PlanetLayerSource.CellQuads;
        public const int ClusterQuads=PlanetLayerSource.ClusterQuads;
        /// <summary>page の形を変えたら上げる(共有資源の鍵に含める)。</summary>
        public const int Version=1;

        /// <summary>1 Cell の leaf の cluster の数(8×8 quad の cluster 64 個と、4 辺の skirt の cluster 32 個)。page の cluster の並び(<see cref="Create"/>)と同じ順。</summary>
        public const int ClusterCount=(CellQuads/ClusterQuads)*(CellQuads/ClusterQuads)+4*(CellQuads/ClusterQuads);

        /// <summary>
        /// 1 Cell を全部描くときの可視 index の数(<see cref="VirtualGeometryGpuPage.VisibleIndexCapacity"/> と同じ。簡略化が無いので、遠くの Cell でも同じ)。
        /// 格子 CellQuads² quad × 6 と、4 辺の skirt(CellQuads quad × 両面 12)。
        /// </summary>
        public const int IndicesPerCell=CellQuads*CellQuads*6+4*CellQuads*12;
        private static readonly VirtualGeometryGridLayout defaultLayout=new VirtualGeometryGridLayout(CellQuads,ClusterQuads);

        // cluster ごとの、使う頂点(重複なし)の番号。bounds の計算に使う。
        private static readonly Dictionary<int,int[][]> clusterVertices=new Dictionary<int,int[][]>();

        internal static int ClusterCountFor(VirtualGeometryGridLayout layout){
            if(layout==null||layout.ClusterQuads!=ClusterQuads||(layout.CellQuads!=8&&layout.CellQuads!=16&&layout.CellQuads!=64)){throw new System.ArgumentException("Grid must use 8, 16 or 64 quads, with 8-quad clusters.",nameof(layout));}
            int perSide=layout.CellQuads/ClusterQuads;
            return perSide*perSide+4*perSide;
        }

        private static int[][] ClusterVertices(VirtualGeometryGridLayout layout){
            int count=ClusterCountFor(layout);
            if(clusterVertices.TryGetValue(layout.CellQuads,out var cached)){return cached;}
            int perSide=layout.CellQuads/ClusterQuads;
            var result=new List<int[]>(count);
            for(int cy=0;cy<perSide;cy++){
                for(int cx=0;cx<perSide;cx++){
                    var list=new List<int>((ClusterQuads+1)*(ClusterQuads+1));
                    for(int y=cy*ClusterQuads;y<=(cy+1)*ClusterQuads;y++){
                        for(int x=cx*ClusterQuads;x<=(cx+1)*ClusterQuads;x++){list.Add((int)layout.Grid(x,y));}
                    }
                    result.Add(list.ToArray());
                }
            }
            for(int edge=0;edge<4;edge++){
                for(int segment=0;segment<perSide;segment++){
                    var list=new List<int>(2*(ClusterQuads+1));
                    for(int t=segment*ClusterQuads;t<=(segment+1)*ClusterQuads;t++){list.Add((int)layout.EdgeGrid(edge,t));list.Add((int)layout.Skirt(edge,t));}
                    result.Add(list.ToArray());
                }
            }
            int[][] built=result.ToArray();clusterVertices.Add(layout.CellQuads,built);
            return built;
        }

        /// <summary>
        /// 1 Cell の頂点(<see cref="VirtualGeometryGridLayout"/> の並び。vertices[offset..])から、leaf の cluster ごとの bounds の球(中心 xyz、半径 w。頂点と同じ空間)を求める。
        /// result は <see cref="ClusterCount"/> 個以上。球は cluster の頂点の箱の中心を中心とし、全頂点を含む。
        /// </summary>
        public static void ComputeClusterBounds(VirtualGeometryPackedVertex[] vertices,int offset,Vector4[] result){
            ComputeClusterBounds(vertices,offset,result,defaultLayout);
        }

        internal static void ComputeClusterBounds(VirtualGeometryPackedVertex[] vertices,int offset,Vector4[] result,VirtualGeometryGridLayout layout){
            int[][] clusters=ClusterVertices(layout);
            if(vertices==null||offset<0||offset>vertices.Length-layout.SlotVertexCount||result==null||result.Length<clusters.Length){throw new System.ArgumentException("Grid vertices or bounds capacity is insufficient.");}
            for(int c=0;c<clusters.Length;c++){
                int[] members=clusters[c];
                Vector3 min=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
                Vector3 max=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
                for(int i=0;i<members.Length;i++){
                    Vector3 position=vertices[offset+members[i]].Position;
                    min=Vector3.Min(min,position);max=Vector3.Max(max,position);
                }
                Vector3 center=(min+max)*0.5f;
                float radiusSquared=0f;
                for(int i=0;i<members.Length;i++){
                    float distance=(vertices[offset+members[i]].Position-center).sqrMagnitude;
                    if(distance>radiusSquared){radiusSquared=distance;}
                }
                result[c]=new Vector4(center.x,center.y,center.z,Mathf.Sqrt(radiusSquared));
            }
        }

        private static readonly VirtualGeometryReferenceCache<VirtualGeometryGpuPage> cache=new VirtualGeometryReferenceCache<VirtualGeometryGpuPage>();

        /// <summary>共有の GPU 資源を借りる。借りた数が 0 になると解放する。</summary>
        public static VirtualGeometryReferenceCache<VirtualGeometryGpuPage>.Lease Acquire(){
            return cache.Acquire("PlanarGrid|"+Version,()=>{
                VirtualGeometryGpuPage page=VirtualGeometryGpuPage.Load(Create());
                // 誤差の増え方の条件(親 ≥ 子 × 1.25)を満たす(どちらも 0)ので、group ごとの独立な判定を使える。
                page.AssetBuilderVersion=VirtualGeometryMeshAsset.IndependentCutBuilderVersion;
                return page;
            });
        }

        /// <summary>
        /// 頂点を Cell ごとに持つ Layer(球など)の GPU 資源。階層と index は共有の単位格子と同じで、頂点は pool の頂点 buffer、cluster の bounds は pool の表から読む
        /// (Layer ごとに 1 つ。pool の buffer は Layer が持ち、この page は解放しない)。
        /// </summary>
        public static VirtualGeometryGpuPage CreateDynamic(GraphicsBuffer poolVertices,GraphicsBuffer clusterBounds){
            return CreateDynamic(poolVertices,clusterBounds,defaultLayout);
        }

        internal static VirtualGeometryGpuPage CreateDynamic(GraphicsBuffer poolVertices,GraphicsBuffer clusterBounds,VirtualGeometryGridLayout layout){
            VirtualGeometryGpuPage page=VirtualGeometryGpuPage.LoadDynamic(Create(layout),poolVertices,clusterBounds,ClusterCountFor(layout));
            page.AssetBuilderVersion=VirtualGeometryMeshAsset.IndependentCutBuilderVersion;
            return page;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset(){cache.Reset();}

        /// <summary>単位格子の page を組む。</summary>
        public static VirtualGeometryPage Create(){
            return Create(defaultLayout);
        }

        internal static VirtualGeometryPage Create(VirtualGeometryGridLayout layout){
            ClusterCountFor(layout);
            int CellQuads=layout.CellQuads;
            int side=CellQuads+1;
            var vertices=new VirtualGeometryPackedVertex[layout.SlotVertexCount];
            for(int j=0;j<side;j++){
                for(int i=0;i<side;i++){
                    float u=(float)i/CellQuads,v=(float)j/CellQuads;
                    vertices[j*side+i]=new VirtualGeometryPackedVertex(new Vector3(u-0.5f,0f,v-0.5f),Vector3.up,new Vector2(u,v));
                }
            }
            int grid=layout.GridVertexCount;
            for(int edge=0;edge<4;edge++){
                for(int t=0;t<side;t++){
                    VirtualGeometryPackedVertex top=vertices[layout.EdgeGrid(edge,t)];
                    Vector3 position=top.Position;position.y=-1f;
                    vertices[grid+edge*side+t]=new VirtualGeometryPackedVertex(position,top.Normal,top.UV);
                }
            }
            // leaf の cluster ごとの三角形(頂点番号の列)。
            var leaves=new List<uint[]>();
            int clustersPerSide=CellQuads/ClusterQuads;
            for(int cy=0;cy<clustersPerSide;cy++){
                for(int cx=0;cx<clustersPerSide;cx++){
                    var indices=new List<uint>(ClusterQuads*ClusterQuads*6);
                    for(int y=cy*ClusterQuads;y<(cy+1)*ClusterQuads;y++){
                        for(int x=cx*ClusterQuads;x<(cx+1)*ClusterQuads;x++){
                            uint a=layout.Grid(x,y),b=layout.Grid(x+1,y),c=layout.Grid(x,y+1),d=layout.Grid(x+1,y+1);
                            indices.Add(a);indices.Add(c);indices.Add(b);
                            indices.Add(b);indices.Add(c);indices.Add(d);
                        }
                    }
                    leaves.Add(indices.ToArray());
                }
            }
            for(int edge=0;edge<4;edge++){
                for(int segment=0;segment<clustersPerSide;segment++){
                    var indices=new List<uint>(ClusterQuads*12);
                    for(int t=segment*ClusterQuads;t<(segment+1)*ClusterQuads;t++){
                        uint g0=layout.EdgeGrid(edge,t),g1=layout.EdgeGrid(edge,t+1),s0=layout.Skirt(edge,t),s1=layout.Skirt(edge,t+1);
                        // 視点が辺のどちら側にあっても隙間を塞ぐため、両面を出す(VirtualGeometryGridLayout と同じ)。
                        indices.Add(g0);indices.Add(s0);indices.Add(g1);
                        indices.Add(g1);indices.Add(s0);indices.Add(s1);
                        indices.Add(g0);indices.Add(g1);indices.Add(s0);
                        indices.Add(g1);indices.Add(s1);indices.Add(s0);
                    }
                    leaves.Add(indices.ToArray());
                }
            }
            int leafCount=leaves.Count;
            int rootNode=leafCount;
            var allIndices=new List<uint>();
            var clusters=new List<VirtualGeometryCluster>(leafCount*2);
            var nodes=new List<VirtualGeometryHierarchyNode>(leafCount+1);
            // leaf の cluster と node(leaf ごとに 1 つ)。
            for(int leaf=0;leaf<leafCount;leaf++){
                AddCluster(leaves[leaf],vertices,allIndices,clusters,leaf,-1);
                VirtualGeometryCluster cluster=clusters[leaf];
                cluster.Parent=rootNode;clusters[leaf]=cluster;
                nodes.Add(new VirtualGeometryHierarchyNode{
                    BoundsCenter=cluster.BoundsCenter,BoundsRadius=cluster.BoundsRadius,GeometricError=0f,
                    FirstCluster=(uint)leaf,ClusterCount=1,FirstChild=0,ChildCount=0,PageId=0,MaterialSlot=0,
                    Level=0,LeafStart=(uint)leaf,LeafCount=1
                });
            }
            // 最粗の group: leaf の cluster を簡略化せずに写したものを出力にする。
            for(int leaf=0;leaf<leafCount;leaf++){AddCluster(leaves[leaf],vertices,allIndices,clusters,rootNode,-1);}
            Vector3 min=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 max=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
            for(int leaf=0;leaf<leafCount;leaf++){
                VirtualGeometryHierarchyNode node=nodes[leaf];
                Vector3 extent=Vector3.one*node.BoundsRadius;
                min=Vector3.Min(min,node.BoundsCenter-extent);max=Vector3.Max(max,node.BoundsCenter+extent);
            }
            Vector3 center=(min+max)*0.5f;float radius=0f;
            var links=new uint[leafCount];
            for(int leaf=0;leaf<leafCount;leaf++){
                links[leaf]=(uint)leaf;
                VirtualGeometryHierarchyNode node=nodes[leaf];
                radius=Mathf.Max(radius,Vector3.Distance(center,node.BoundsCenter)+node.BoundsRadius);
            }
            nodes.Add(new VirtualGeometryHierarchyNode{
                BoundsCenter=center,BoundsRadius=radius,GeometricError=0f,
                FirstCluster=(uint)leafCount,ClusterCount=(uint)leafCount,FirstChild=0,ChildCount=(uint)leafCount,PageId=0,MaterialSlot=0,
                Level=1,LeafStart=0,LeafCount=1
            });
            var bounds=new Bounds(new Vector3(0f,-0.5f,0f),new Vector3(1f,1f,1f));
            return new VirtualGeometryPage(vertices,allIndices.ToArray(),clusters.ToArray(),nodes.ToArray(),links,new[]{(uint)rootNode},1,bounds);
        }

        private static void AddCluster(uint[] source,VirtualGeometryPackedVertex[] vertices,List<uint> indices,List<VirtualGeometryCluster> clusters,int node,int parent){
            uint firstIndex=(uint)indices.Count;
            Vector3 min=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 max=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
            for(int i=0;i<source.Length;i++){
                indices.Add(source[i]);
                Vector3 position=vertices[source[i]].Position;
                min=Vector3.Min(min,position);max=Vector3.Max(max,position);
            }
            Vector3 center=(min+max)*0.5f;float radius=0f;
            for(int i=0;i<source.Length;i++){radius=Mathf.Max(radius,Vector3.Distance(center,vertices[source[i]].Position));}
            clusters.Add(new VirtualGeometryCluster{
                BoundsCenter=center,BoundsRadius=radius,FirstIndex=firstIndex,IndexCount=(uint)source.Length,MaterialSlot=0,PageId=0,
                GeometricError=0f,Parent=parent,ChildStart=(uint)node,ChildCount=0
            });
        }
    }
}
