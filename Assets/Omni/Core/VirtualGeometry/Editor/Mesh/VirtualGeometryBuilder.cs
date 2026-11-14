using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualizedGeometry.Editor{
    /// <summary>Meshから抽出した、Unityオブジェクト寿命に依存しない変換入力。</summary>
    public sealed class VirtualGeometryMeshInput{
        public Vector3[] Positions{get;}
        public Vector3[] Normals{get;}
        public Vector2[] UV{get;}
        public int[][] SubmeshIndices{get;}

        public VirtualGeometryMeshInput(Vector3[] positions,Vector3[] normals,Vector2[] uv,int[][] submeshIndices){
            this.Positions=positions??throw new ArgumentNullException(nameof(positions));
            this.Normals=normals??throw new ArgumentNullException(nameof(normals));
            this.UV=uv??throw new ArgumentNullException(nameof(uv));
            this.SubmeshIndices=submeshIndices??throw new ArgumentNullException(nameof(submeshIndices));
        }

        public static VirtualGeometryMeshInput FromMesh(Mesh mesh){
            if(mesh==null){throw new ArgumentNullException(nameof(mesh));}
            if(!mesh.isReadable){return FromMeshData(mesh);}
            int[][] submeshes=new int[mesh.subMeshCount][];
            for(int i=0;i<submeshes.Length;i++){
                if(mesh.GetTopology(i)!=MeshTopology.Triangles){throw new ArgumentException("Only triangle submeshes can be converted.",nameof(mesh));}
                submeshes[i]=mesh.GetIndices(i,true);
            }
            return new VirtualGeometryMeshInput(mesh.vertices,mesh.normals,mesh.uv,submeshes);
        }

        // モデルのインポート中や読み書き無効のMeshは、通常の配列取得が拒否される。Editorではread-only snapshotから読める。
        private static VirtualGeometryMeshInput FromMeshData(Mesh mesh){
            using(Mesh.MeshDataArray array=Mesh.AcquireReadOnlyMeshData(mesh)){
                Mesh.MeshData data=array[0];
                int count=data.vertexCount;
                Vector3[] positions=new Vector3[count];Vector3[] normals=new Vector3[0];Vector2[] uv=new Vector2[0];
                using(var buffer=new Unity.Collections.NativeArray<Vector3>(count,Unity.Collections.Allocator.Temp)){
                    data.GetVertices(buffer);buffer.CopyTo(positions);
                    if(data.HasVertexAttribute(VertexAttribute.Normal)){normals=new Vector3[count];data.GetNormals(buffer);buffer.CopyTo(normals);}
                }
                if(data.HasVertexAttribute(VertexAttribute.TexCoord0)){
                    uv=new Vector2[count];
                    using(var buffer=new Unity.Collections.NativeArray<Vector2>(count,Unity.Collections.Allocator.Temp)){data.GetUVs(0,buffer);buffer.CopyTo(uv);}
                }
                int[][] submeshes=new int[data.subMeshCount][];
                for(int i=0;i<submeshes.Length;i++){
                    SubMeshDescriptor descriptor=data.GetSubMesh(i);
                    if(descriptor.topology!=MeshTopology.Triangles){throw new ArgumentException("Only triangle submeshes can be converted.",nameof(mesh));}
                    using(var buffer=new Unity.Collections.NativeArray<int>(descriptor.indexCount,Unity.Collections.Allocator.Temp)){
                        data.GetIndices(buffer,i,true);submeshes[i]=buffer.ToArray();
                    }
                }
                return new VirtualGeometryMeshInput(positions,normals,uv,submeshes);
            }
        }
    }

    /// <summary>クラスタ化、共通位置量子化、境界保持階層を制御する変換設定。</summary>
    [Serializable]
    public sealed class VirtualGeometryBuildSettings{
        [SerializeField,Range(1,128)] private int maxTrianglesPerCluster=128;
        [SerializeField] private bool generateHierarchy=true;
        [SerializeField,Range(2,8)] private int hierarchyFanout=8;
        [SerializeField,Range(0.1f,0.9f)] private float simplificationRatio=0.5f;
        [SerializeField,Range(0,24)] private int positionQuantizationBits=16;

        public VirtualGeometryBuildSettings Clone(){return (VirtualGeometryBuildSettings)this.MemberwiseClone();}
        public bool GenerateStreamingPages=true;
        /// <summary>任意指定。共通local格子と全生成LODで維持する外部archive接続鎖。</summary>
        public VirtualGeometryConnection Connection{get;set;}
        public int MaxTrianglesPerCluster{get=>this.maxTrianglesPerCluster;set=>this.maxTrianglesPerCluster=value;}
        public bool GenerateHierarchy{get=>this.generateHierarchy;set=>this.generateHierarchy=value;}
        public int HierarchyFanout{get=>this.hierarchyFanout;set=>this.hierarchyFanout=value;}
        public float SimplificationRatio{get=>this.simplificationRatio;set=>this.simplificationRatio=value;}
        public int PositionQuantizationBits{get=>this.positionQuantizationBits;set=>this.positionQuantizationBits=value;}
    }

    public enum VirtualGeometryDiagnosticSeverity{
        Info,
        Warning
    }

    public readonly struct VirtualGeometryBuildDiagnostic{
        public string Code{get;}
        public VirtualGeometryDiagnosticSeverity Severity{get;}
        public string Message{get;}

        public VirtualGeometryBuildDiagnostic(string code,VirtualGeometryDiagnosticSeverity severity,string message){
            this.Code=code;this.Severity=severity;this.Message=message;
        }
    }

    public sealed class VirtualGeometryBuildOutput{
        public VirtualGeometryPackedVertex[] Vertices{get;}
        public uint[] Indices{get;}
        public VirtualGeometryCluster[] Clusters{get;}
        public VirtualGeometryHierarchyNode[] Nodes{get;}
        public uint[] RootNodeIndices{get;}
        public VirtualGeometryBuildDiagnostic[] Diagnostics{get;}
        public Bounds Bounds{get;}
        public int InputTriangleCount{get;}
        public int LeafTriangleCount{get;}
        /// <summary>変換結果のgeometryと階層。streaming archiveはここから直接書き出す。</summary>
        public VirtualGeometryPage Page{get;}
        private byte[] pageBytes;private string contentHash;
        /// <summary>単一page形式のbyte列。大きなmeshでは書き出しが重いため、参照されたときに初めて作る。</summary>
        public byte[] PageBytes{
            get{if(this.pageBytes==null){this.pageBytes=VirtualGeometryPageCodec.Write(this.Page);}return this.pageBytes;}
        }
        public string ContentHash{
            get{if(this.contentHash==null){this.contentHash=VirtualGeometryBuilder.ComputeSha256(this.PageBytes);}return this.contentHash;}
        }

        public VirtualGeometryBuildOutput(VirtualGeometryPage page,VirtualGeometryBuildDiagnostic[] diagnostics,int inputTriangleCount,int leafTriangleCount){
            this.Page=page;this.Vertices=page.Vertices;this.Indices=page.Indices;this.Clusters=page.Clusters;this.Nodes=page.Nodes;
            this.RootNodeIndices=page.RootNodeIndices;this.Diagnostics=diagnostics;this.Bounds=page.Bounds;
            this.InputTriangleCount=inputTriangleCount;this.LeafTriangleCount=leafTriangleCount;
        }
    }

    /// <summary>入力を検査し、共有頂点を維持したクラスタと原子的な境界保持LOD階層へ変換する。</summary>
    public static class VirtualGeometryBuilder{
        private readonly struct Triangle{
            public readonly int A;public readonly int B;public readonly int C;public readonly int Material;public readonly int Order;public readonly uint Morton;
            public Triangle(int a,int b,int c,int material,int order,uint morton){
                this.A=a;this.B=b;this.C=c;this.Material=material;this.Order=order;this.Morton=morton;
            }
        }

        private readonly struct OrderedTriangle{
            public readonly uint A;public readonly uint B;public readonly uint C;public readonly int Order;public readonly uint Morton;
            public OrderedTriangle(uint a,uint b,uint c,int order,uint morton){this.A=a;this.B=b;this.C=c;this.Order=order;this.Morton=morton;}
        }

        private readonly struct TriangleKey:IEquatable<TriangleKey>{
            private readonly int a;private readonly int b;private readonly int c;private readonly int material;
            public TriangleKey(int a,int b,int c,int material){
                if(a>b){(a,b)=(b,a);}if(b>c){(b,c)=(c,b);}if(a>b){(a,b)=(b,a);}
                this.a=a;this.b=b;this.c=c;this.material=material;
            }
            public bool Equals(TriangleKey other){return this.a==other.a&&this.b==other.b&&this.c==other.c&&this.material==other.material;}
            public override bool Equals(object obj){return obj is TriangleKey other&&this.Equals(other);}
            public override int GetHashCode(){unchecked{return (((this.a*397)^this.b)*397^this.c)*397^this.material;}}
        }

        private readonly struct EdgeKey:IEquatable<EdgeKey>{
            public int A{get;}public int B{get;}
            public EdgeKey(int a,int b){if(a<b){this.A=a;this.B=b;}else{this.A=b;this.B=a;}}
            public bool Equals(EdgeKey other){return this.A==other.A&&this.B==other.B;}
            public override bool Equals(object obj){return obj is EdgeKey other&&this.Equals(other);}
            public override int GetHashCode(){unchecked{return this.A*397^this.B;}}
        }

        public static VirtualGeometryBuildOutput Build(Mesh mesh,VirtualGeometryBuildSettings settings){
            return Build(VirtualGeometryMeshInput.FromMesh(mesh),settings);
        }

        [ThreadStatic] private static CancellationToken buildCancellation;
        [ThreadStatic] private static Action<float> buildProgress;
        public static VirtualGeometryBuildOutput Build(VirtualGeometryMeshInput input,VirtualGeometryBuildSettings settings){
            return Build(input,settings,CancellationToken.None,null);
        }
        public static VirtualGeometryBuildOutput Build(VirtualGeometryMeshInput input,VirtualGeometryBuildSettings settings,CancellationToken cancellation,Action<float> progress=null){
            CancellationToken previous=buildCancellation;Action<float> previousProgress=buildProgress;
            buildCancellation=cancellation;buildProgress=progress;
            try{cancellation.ThrowIfCancellationRequested();progress?.Invoke(0);var output=BuildCore(input,settings);cancellation.ThrowIfCancellationRequested();progress?.Invoke(1);return output;}
            finally{buildCancellation=previous;buildProgress=previousProgress;}
        }
        private static VirtualGeometryBuildOutput BuildCore(VirtualGeometryMeshInput input,VirtualGeometryBuildSettings settings){
            if(input==null){throw new ArgumentNullException(nameof(input));}
            if(settings==null){throw new ArgumentNullException(nameof(settings));}
            ValidateSettings(settings);
            ValidateAttributes(input);buildCancellation.ThrowIfCancellationRequested();buildProgress?.Invoke(0.1f);
            if(settings.Connection!=null){
                if(!settings.GenerateHierarchy||settings.PositionQuantizationBits!=settings.Connection.BuilderBits){throw new ArgumentException("Connection requires a hierarchy and its declared builder grid bits.");}
                settings.Connection.ValidateInput(input.Positions,input.SubmeshIndices);
            }
            Vector3[] positions=QuantizePositions(input.Positions,settings.PositionQuantizationBits,out float quantizationError,settings.Connection);
            VirtualGeometryMeshInput working=new VirtualGeometryMeshInput(positions,input.Normals,input.UV,input.SubmeshIndices);
            Bounds bounds=CalculateBounds(positions);
            List<VirtualGeometryBuildDiagnostic> diagnostics=new List<VirtualGeometryBuildDiagnostic>();
            List<Triangle> triangles=CollectTriangles(working,bounds,diagnostics,out int inputTriangleCount);
            DiagnoseTopology(triangles,diagnostics);buildCancellation.ThrowIfCancellationRequested();buildProgress?.Invoke(0.25f);
            triangles.Sort((left,right)=>{
                int comparison=left.Material.CompareTo(right.Material);
                if(comparison==0){comparison=left.Morton.CompareTo(right.Morton);}
                if(comparison==0){comparison=left.Order.CompareTo(right.Order);}
                return comparison;
            });
            Vector3[] normals=PrepareNormals(working,triangles);
            VirtualGeometryPackedVertex[] vertices=new VirtualGeometryPackedVertex[positions.Length];
            for(int i=0;i<vertices.Length;i++){
                Vector2 uv=input.UV.Length==0?Vector2.zero:input.UV[i];
                vertices[i]=new VirtualGeometryPackedVertex(positions[i],normals[i],uv);
            }
            if(settings.PositionQuantizationBits>0){
                diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG2003",VirtualGeometryDiagnosticSeverity.Info,
                    "Quantized positions on a mesh-wide "+settings.PositionQuantizationBits+"-bit grid; maximum displacement="+
                    quantizationError.ToString("R",CultureInfo.InvariantCulture)+" units."));
            }

            List<uint> indices=new List<uint>(triangles.Count*4);
            List<VirtualGeometryCluster> clusters=new List<VirtualGeometryCluster>();
            List<VirtualGeometryHierarchyNode> nodes=new List<VirtualGeometryHierarchyNode>();
            List<uint> links=new List<uint>();
            uint[] roots=new uint[input.SubmeshIndices.Length];
            for(int i=0;i<roots.Length;i++){roots[i]=uint.MaxValue;}
            uint leafOrdinal=0;
            int triangleCursor=0;
            int nonProgressCount=0;
            int stalledChainCount=0;
            int maximumLevel=0;
            HashSet<Vector3> materialSeams=CollectMaterialSeams(triangles,positions);
            if(settings.Connection!=null){for(int b=0;b<settings.Connection.BoundaryCount;b++){
                var boundary=settings.Connection.Boundary(b);for(int i=0;i<boundary.Count;i++){materialSeams.Add(positions[boundary.Vertex(i)]);}
            }}
            for(int material=0;material<input.SubmeshIndices.Length;material++){
                buildCancellation.ThrowIfCancellationRequested();buildProgress?.Invoke(0.35f+0.5f*material/input.SubmeshIndices.Length);
                List<int> currentNodes=new List<int>();
                while(triangleCursor<triangles.Count&&triangles[triangleCursor].Material<material){triangleCursor++;}
                int materialEnd=triangleCursor;
                while(materialEnd<triangles.Count&&triangles[materialEnd].Material==material){materialEnd++;}
                List<int[]> chunks=BisectClusters(triangles,triangleCursor,materialEnd,positions,settings.MaxTrianglesPerCluster);
                foreach(int[] chunk in chunks){
                    uint[] leafIndices=new uint[chunk.Length*3];
                    int offset=0;
                    for(int i=0;i<chunk.Length;i++){
                        Triangle triangle=triangles[chunk[i]];
                        leafIndices[offset++]=(uint)triangle.A;leafIndices[offset++]=(uint)triangle.B;leafIndices[offset++]=(uint)triangle.C;
                    }
                    int firstCluster=AppendClusters(leafIndices,null,material,quantizationError,settings.MaxTrianglesPerCluster,vertices,indices,clusters);
                    if(settings.GenerateHierarchy){
                        VirtualGeometryCluster cluster=clusters[firstCluster];
                        int nodeIndex=nodes.Count;
                        cluster.ChildStart=(uint)nodeIndex;clusters[firstCluster]=cluster;
                        nodes.Add(new VirtualGeometryHierarchyNode{
                            BoundsCenter=cluster.BoundsCenter,BoundsRadius=cluster.BoundsRadius,GeometricError=quantizationError,
                            FirstCluster=(uint)firstCluster,ClusterCount=1,FirstChild=0,ChildCount=0,PageId=0,MaterialSlot=(uint)material,
                            Level=0,LeafStart=leafOrdinal++,LeafCount=1
                        });
                        currentNodes.Add(nodeIndex);
                    }
                }
                triangleCursor=materialEnd;
                if(settings.GenerateHierarchy&&currentNodes.Count>0){
                    uint root=BuildHierarchyForMaterial(material,currentNodes,settings,vertices,bounds,materialSeams,indices,clusters,nodes,links,ref nonProgressCount,ref stalledChainCount,out int level);
                    roots[material]=root;
                    maximumLevel=Math.Max(maximumLevel,level);
                }
            }
            if(LevelStatsSink!=null&&leafOrdinal>0){LevelStatsSink("level 0: leafClusters="+leafOrdinal+" meanTriangles="+(triangles.Count/(int)Math.Max(1u,leafOrdinal)));}
            if(settings.GenerateHierarchy&&nodes.Count>0){
                diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG2001",VirtualGeometryDiagnosticSeverity.Info,
                    "Built "+nodes.Count+" hierarchy groups through level "+maximumLevel+" as a DAG with staggered group boundaries."));
                if(nonProgressCount>0){
                    diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG2002",VirtualGeometryDiagnosticSeverity.Warning,
                        nonProgressCount+" hierarchy groups could not be simplified and retain their child representation."));
                }
                if(stalledChainCount>0){
                    diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG2004",VirtualGeometryDiagnosticSeverity.Warning,
                        stalledChainCount+" material roots stopped above one cluster because simplification made no progress."));
                }
            }
            if(settings.Connection!=null){
                var rootIndices=new List<uint>();foreach(uint root in roots){if(root==uint.MaxValue){continue;}var node=nodes[(int)root];
                    for(uint c=0;c<node.ClusterCount;c++){var cluster=clusters[(int)(node.FirstCluster+c)];for(uint i=0;i<cluster.IndexCount;i++){rootIndices.Add(indices[(int)(cluster.FirstIndex+i)]);}}
                }
                settings.Connection.ValidateRepresentation(vertices,null,rootIndices.ToArray());
                if(rootIndices.Count/3>settings.Connection.MaximumRootTriangles){throw new InvalidOperationException("Connected root exceeds the explicit triangle budget.");}
            }
            VirtualGeometryPage page=new VirtualGeometryPage(vertices,indices.ToArray(),clusters.ToArray(),nodes.ToArray(),links.ToArray(),roots,input.SubmeshIndices.Length,bounds,settings.Connection);
            buildCancellation.ThrowIfCancellationRequested();buildProgress?.Invoke(0.9f);
            return new VirtualGeometryBuildOutput(page,diagnostics.ToArray(),inputTriangleCount,triangles.Count);
        }

        // 最粗のgroup(root)の node index を返す。
        // group は「入力 cluster を束ねて、外周を固定して簡略化し、出力 cluster を作る」単位で、段ごとに束ね直す(隣り合うclusterを、頂点の共有が多い順に)。
        // 前の段の外周が次の段では group の内側になり、簡略化できる(束ね方が同じだと外周が最後まで固定されて粗い段でも三角形が減らない)。
        // 出力 cluster は次の段で別々の group に入るので、group の関係は DAG になる。
        // 段の出力の三角形数が入力のこの割合(%)を超えたら、そこで段を打ち切る(残りは簡略化せず、1 つの root の group にする)。
        // 計測の比較用に変えられる(100 なら打ち切らない = 従来の動作)。既定は 92。
        public static int MinimumLevelReductionPercent=92;
        /// <summary>計測用。設定すると、段ごとの統計(group の数、入出力の三角形数、固定した頂点の割合)を 1 行ずつ渡す(変換は複数 thread なので、呼び出しは 1 段に 1 回、変換の thread から)。</summary>
        public static Action<string> LevelStatsSink;
        // 親の group の誤差が、子の誤差に対して最低限増える倍率(ヒステリシス h=0.1 までの独立な判定の整合に要る 1.223 より大きく取る)。
        public const float MinimumErrorGrowth=1.25f;

        private static uint BuildHierarchyForMaterial(int material,List<int> leaves,VirtualGeometryBuildSettings settings,VirtualGeometryPackedVertex[] vertices,
            Bounds meshBounds,HashSet<Vector3> materialSeams,List<uint> indices,List<VirtualGeometryCluster> clusters,List<VirtualGeometryHierarchyNode> nodes,List<uint> links,
            ref int nonProgressCount,ref int stalledChainCount,out int highestLevel){
            // 今の段で処理する cluster(index)。段 0 は leaf node の cluster。
            List<int> play=new List<int>(leaves.Count);
            foreach(int leaf in leaves){play.Add(checked((int)nodes[leaf].FirstCluster));}
            uint level=1;
            int fanout=settings.HierarchyFanout;
            while(play.Count>1){
                if(level>64){throw new InvalidOperationException("Hierarchy did not converge within 64 levels.");}
                buildCancellation.ThrowIfCancellationRequested();
                // 空間の近い順(Morton)に並べ、隣り合うclusterを束ねる。束ねる相手は段ごとに新しく決まるので、前の段の外周は次の段で group の内側になる。
                int[] order=OrderClusters(play,clusters,meshBounds);
                List<int[]> groups=PartitionByAdjacency(order,fanout,clusters,indices);
                var results=new SimplifiedGroup[groups.Count];
                List<int> inputPlay=play;
                // 通常meshの最後のgroupは開いた縁を解放する。material境界と明示したarchive接続鎖は維持する。
                bool onlyGroup=groups.Count==1;
                RunParallel(groups.Count,group=>{
                    results[group]=SimplifyGroup(groups[group],settings,vertices,meshBounds,indices,clusters,materialSeams,onlyGroup);
                });
                List<int> next=new List<int>();
                bool anyProgress=false;
                long trianglesIn=0,trianglesOut=0;
                foreach(int c in inputPlay){trianglesIn+=clusters[c].IndexCount/3;}
                for(int group=0;group<groups.Count;group++){
                    SimplifiedGroup result=results[group];
                    if(result.NoProgress){nonProgressCount++;}else{anyProgress=true;}
                    int nodeIndex=AppendGroupNode(material,level,groups[group],result,settings,vertices,indices,clusters,nodes,links);
                    VirtualGeometryHierarchyNode created=nodes[nodeIndex];
                    for(uint c=0;c<created.ClusterCount;c++){next.Add(checked((int)(created.FirstCluster+c)));}
                }
                foreach(int c in next){trianglesOut+=clusters[c].IndexCount/3;}
                if(LevelStatsSink!=null){
                    long locked=0,used=0;int stalled=0;
                    for(int group=0;group<groups.Count;group++){locked+=results[group].LockedVertices;used+=results[group].UsedVertices;if(results[group].NoProgress){stalled++;}}
                    LevelStatsSink("level "+level+": clustersIn="+inputPlay.Count+" groups="+groups.Count+" trianglesIn="+trianglesIn+" trianglesOut="+trianglesOut+" ("+(trianglesIn>0?100*trianglesOut/trianglesIn:0)+"%) lockedVertices="+locked+"/"+used+" ("+(used>0?100*locked/used:0)+"%) noProgressGroups="+stalled);
                }
                // 1 段の削減が小さい(出力が入力の 92% を超える)段は、これ以上積んでも粗くならない。外周が固定されたまま、わずかに減るだけの段を続けると、
                // 選択の段ごとの dispatch が無駄に増える(300 万三角形で 23 段のうち、段 14 以降は 3562 から 2976 まで 9 段かけて 16% しか減らなかった)。
                if(!anyProgress||trianglesOut*100>trianglesIn*MinimumLevelReductionPercent){
                    // どの group も簡略化できなかった、または削減が小さい(これ以上粗くならない)。残りの cluster を束ねる最後の group を、簡略化せずに作って root にする。
                    stalledChainCount++;
                    var all=new int[next.Count];
                    for(int i=0;i<all.Length;i++){all[i]=next[i];}
                    SimplifiedGroup top=SimplifyGroup(all,settings,vertices,meshBounds,indices,clusters,materialSeams,true,noSimplify:true);
                    int topIndex=AppendGroupNode(material,level+1,all,top,settings,vertices,indices,clusters,nodes,links);
                    highestLevel=(int)level+1;
                    return (uint)topIndex;
                }
                play=next;
                level++;
            }
            highestLevel=(int)level-1;
            return clusters[play[0]].ChildStart;
        }

        // 三角形の重心を、最も広い軸の中央値で再帰的に二分割して cluster にする。cluster の数は ceil(三角形数 / maxTriangles) で、各 cluster はほぼ同じ数(maxTriangles 以下)になる。
        // 空間の箱で区切るので、Morton の区間より境が直線的で外周が短く、種から広げる方式のような取り残しの断片が出ない。
        private static List<int[]> BisectClusters(List<Triangle> triangles,int start,int end,Vector3[] positions,int maxTriangles){
            int count=end-start;
            var result=new List<int[]>(count/Math.Max(1,maxTriangles)+8);
            if(count<=0){return result;}
            var order=new int[count];var centroids=new Vector3[count];
            for(int t=0;t<count;t++){
                Triangle triangle=triangles[start+t];order[t]=t;
                centroids[t]=(positions[triangle.A]+positions[triangle.B]+positions[triangle.C])/3f;
            }
            int leaves=(count+maxTriangles-1)/maxTriangles;
            BisectRange(order,0,count,leaves,centroids,start,result);
            return result;
        }

        private static void BisectRange(int[] order,int first,int count,int leaves,Vector3[] centroids,int start,List<int[]> output){
            if(leaves<=1||count<=1){
                var chunk=new int[count];
                for(int i=0;i<count;i++){chunk[i]=start+order[first+i];}
                output.Add(chunk);
                return;
            }
            Vector3 min=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 max=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
            for(int i=0;i<count;i++){Vector3 c=centroids[order[first+i]];min=Vector3.Min(min,c);max=Vector3.Max(max,c);}
            Vector3 extent=max-min;
            int axis=extent.x>=extent.y&&extent.x>=extent.z?0:(extent.y>=extent.z?1:2);
            Array.Sort(order,first,count,Comparer<int>.Create((a,b)=>{
                int comparison=centroids[a][axis].CompareTo(centroids[b][axis]);
                return comparison!=0?comparison:a.CompareTo(b);
            }));
            int leftLeaves=leaves/2;
            int leftCount=(int)Math.Round((double)count*leftLeaves/leaves);
            leftCount=Math.Max(1,Math.Min(count-1,leftCount));
            BisectRange(order,first,leftCount,leftLeaves,centroids,start,output);
            BisectRange(order,first+leftCount,count-leftCount,leaves-leftLeaves,centroids,start,output);
        }

        private static int[] OrderClusters(List<int> play,List<VirtualGeometryCluster> clusters,Bounds bounds){
            var keyed=new (uint Morton,int Cluster)[play.Count];
            for(int i=0;i<keyed.Length;i++){keyed[i]=(CalculateMorton(clusters[play[i]].BoundsCenter,bounds),play[i]);}
            Array.Sort(keyed,(left,right)=>{
                int comparison=left.Morton.CompareTo(right.Morton);
                return comparison!=0?comparison:left.Cluster.CompareTo(right.Cluster);
            });
            var result=new int[keyed.Length];
            for(int i=0;i<result.Length;i++){result[i]=keyed[i].Cluster;}
            return result;
        }

        // 頂点を共有する(隣り合う)clusterを、共有する頂点の数が多い順に fanout 個まで束ねる。
        // group の外周は簡略化で固定されるので、外周が短い(丸くまとまった)group ほど、目標の三角形数まで減らせる。
        // 隣り合うclusterがない(離れた部品どうし)ときは、Morton順で近いclusterで埋める。
        // 種の選び方・同点の決め方はMorton順位とcluster番号だけで決まり、結果は決定的。
        private static List<int[]> PartitionByAdjacency(int[] order,int fanout,List<VirtualGeometryCluster> clusters,List<uint> indices){
            int count=order.Length;
            if(count<=fanout){return new List<int[]>{(int[])order.Clone()};}
            var pairs=new List<(uint Vertex,int Rank)>();
            for(int rank=0;rank<count;rank++){
                VirtualGeometryCluster cluster=clusters[order[rank]];
                var seen=new HashSet<uint>();
                for(uint k=0;k<cluster.IndexCount;k++){
                    uint vertex=indices[checked((int)(cluster.FirstIndex+k))];
                    if(seen.Add(vertex)){pairs.Add((vertex,rank));}
                }
            }
            pairs.Sort((left,right)=>{
                int comparison=left.Vertex.CompareTo(right.Vertex);
                return comparison!=0?comparison:left.Rank.CompareTo(right.Rank);
            });
            var neighbors=new Dictionary<int,int>[count];
            for(int i=0;i<count;i++){neighbors[i]=new Dictionary<int,int>();}
            int start=0;
            while(start<pairs.Count){
                int end=start+1;
                while(end<pairs.Count&&pairs[end].Vertex==pairs[start].Vertex){end++;}
                for(int first=start;first<end;first++){
                    for(int second=first+1;second<end;second++){
                        int rankA=pairs[first].Rank;int rankB=pairs[second].Rank;
                        neighbors[rankA].TryGetValue(rankB,out int weight);
                        neighbors[rankA][rankB]=weight+1;neighbors[rankB][rankA]=weight+1;
                    }
                }
                start=end;
            }
            bool[] taken=new bool[count];
            int nextSeed=0;
            var candidates=new Dictionary<int,int>();
            var rankGroups=new List<List<int>>();
            while(true){
                while(nextSeed<count&&taken[nextSeed]){nextSeed++;}
                if(nextSeed>=count){break;}
                var members=new List<int>(fanout){nextSeed};
                taken[nextSeed]=true;candidates.Clear();
                // 離れた部品どうし(隣り合うclusterを持たない種)だけ、Morton順で近いclusterで埋める。つながった面の端では、遠い相手で埋めずに小さな group で終える(あとで隣へ併合する)。
                bool isolatedSeed=neighbors[nextSeed].Count==0;
                AbsorbNeighbors(neighbors[nextSeed],taken,candidates);
                int fillCursor=nextSeed+1;
                while(members.Count<fanout){
                    int best=-1;int bestWeight=0;
                    foreach(KeyValuePair<int,int> pair in candidates){
                        if(taken[pair.Key]){continue;}
                        if(pair.Value>bestWeight||(pair.Value==bestWeight&&best>=0&&pair.Key<best)){best=pair.Key;bestWeight=pair.Value;}
                    }
                    if(best<0){
                        if(!isolatedSeed){break;}
                        while(fillCursor<count&&taken[fillCursor]){fillCursor++;}
                        if(fillCursor>=count){break;}
                        best=fillCursor;
                    }
                    members.Add(best);taken[best]=true;candidates.Remove(best);
                    AbsorbNeighbors(neighbors[best],taken,candidates);
                }
                rankGroups.Add(members);
            }
            // 小さな group(fanout の半分未満)は、共有する頂点が最も多い隣の group へ併合する(併合後は fanout の 2 倍まで)。
            // 隣り合う相手がないときは、そのまま残す(離れた小さな部品)。
            int minimum=Math.Max(2,fanout/2);
            var groupOfRank=new int[count];
            for(int g=0;g<rankGroups.Count;g++){foreach(int rank in rankGroups[g]){groupOfRank[rank]=g;}}
            var order2=new List<int>();
            for(int g=0;g<rankGroups.Count;g++){order2.Add(g);}
            order2.Sort((left,right)=>{
                int comparison=rankGroups[left].Count.CompareTo(rankGroups[right].Count);
                return comparison!=0?comparison:left.CompareTo(right);
            });
            foreach(int g in order2){
                if(rankGroups[g].Count==0||rankGroups[g].Count>=minimum){continue;}
                var weightToGroup=new Dictionary<int,int>();
                foreach(int rank in rankGroups[g]){
                    foreach(KeyValuePair<int,int> pair in neighbors[rank]){
                        int other=groupOfRank[pair.Key];
                        if(other==g||rankGroups[other].Count==0){continue;}
                        weightToGroup.TryGetValue(other,out int weight);weightToGroup[other]=weight+pair.Value;
                    }
                }
                int target=-1;int targetWeight=0;
                foreach(KeyValuePair<int,int> pair in weightToGroup){
                    if(rankGroups[pair.Key].Count+rankGroups[g].Count>fanout*2){continue;}
                    if(pair.Value>targetWeight||(pair.Value==targetWeight&&pair.Key<target)){target=pair.Key;targetWeight=pair.Value;}
                }
                if(target<0){continue;}
                foreach(int rank in rankGroups[g]){groupOfRank[rank]=target;rankGroups[target].Add(rank);}
                rankGroups[g].Clear();
            }
            var groups=new List<int[]>();
            foreach(List<int> members in rankGroups){
                if(members.Count==0){continue;}
                members.Sort();
                var group=new int[members.Count];
                for(int i=0;i<group.Length;i++){group[i]=order[members[i]];}
                groups.Add(group);
            }
            return groups;
        }

        private static void AbsorbNeighbors(Dictionary<int,int> neighborWeights,bool[] taken,Dictionary<int,int> candidates){
            foreach(KeyValuePair<int,int> pair in neighborWeights){
                if(taken[pair.Key]){continue;}
                candidates.TryGetValue(pair.Key,out int weight);candidates[pair.Key]=weight+pair.Value;
            }
        }

        private static int[] Slice(int[] source,int start,int count){var result=new int[count];Array.Copy(source,start,result,0,count);return result;}

        private readonly struct SimplifiedGroup{
            public readonly uint[] Representation;public readonly float Error;public readonly bool NoProgress;
            // 出力の cluster ごとの三角形の数(Representation の先頭から順に区切る)。null なら、maxTriangles ずつ順に区切る。
            public readonly int[] ClusterSizes;
            // 計測用: 入力の三角形数・固定した頂点の数・入力が使う頂点の数(固定した頂点は簡略化できない外周)。
            public readonly int InputTriangles;public readonly int LockedVertices;public readonly int UsedVertices;
            public SimplifiedGroup(uint[] representation,float error,bool noProgress,int inputTriangles=0,int lockedVertices=0,int usedVertices=0,int[] clusterSizes=null){
                this.ClusterSizes=clusterSizes;this.Representation=representation;this.Error=error;this.NoProgress=noProgress;this.InputTriangles=inputTriangles;this.LockedVertices=lockedVertices;this.UsedVertices=usedVertices;
            }
        }

        // 入力 cluster を束ね、group の外周を固定して簡略化する。入力(clusters・indices)を読むだけなので、同じ段の group を並列に呼べる。
        private static SimplifiedGroup SimplifyGroup(int[] inputClusters,VirtualGeometryBuildSettings settings,VirtualGeometryPackedVertex[] vertices,
            Bounds meshBounds,List<uint> indices,List<VirtualGeometryCluster> clusters,HashSet<Vector3> materialSeams,bool onlyGroup,bool noSimplify=false){
            List<uint> combined=new List<uint>();
            float childError=0;
            foreach(int clusterIndex in inputClusters){
                VirtualGeometryCluster cluster=clusters[clusterIndex];
                childError=Mathf.Max(childError,cluster.GeometricError);
                for(uint indexOffset=0;indexOffset<cluster.IndexCount;indexOffset++){combined.Add(indices[checked((int)(cluster.FirstIndex+indexOffset))]);}
            }
            uint[] representation=combined.ToArray();
            float parentError=childError;
            bool noProgress=false;
            int[] clusterSizes=null;
            int lockedCount=0,usedCount=0;
            int inputTriangleCount=representation.Length/3;
            if(noSimplify||representation.Length<=3){
                noProgress=true;
                // 簡略化しない group の出力は、入力の cluster をそのまま写したもの。
                clusterSizes=new int[inputClusters.Length];
                for(int i=0;i<inputClusters.Length;i++){clusterSizes[i]=(int)(clusters[inputClusters[i]].IndexCount/3);}
            }else{
                HashSet<uint> locks;
                if(onlyGroup){
                    locks=new HashSet<uint>();
                    foreach(uint index in representation){if(materialSeams.Contains(vertices[index].Position)){locks.Add(index);}}
                }else{
                    locks=CreateBoundaryLocks(vertices,representation);
                }
                if(settings.Connection!=null){foreach(uint index in representation){if(materialSeams.Contains(vertices[index].Position)){locks.Add(index);}}}
                if(LevelStatsSink!=null){lockedCount=locks.Count;usedCount=new HashSet<uint>(representation).Count;}
                int sourceTriangles=representation.Length/3;
                int targetTriangles=Math.Max(1,Mathf.FloorToInt(sourceTriangles*settings.SimplificationRatio));
                if(targetTriangles>=sourceTriangles){targetTriangles=sourceTriangles-1;}
                MeshOptimizerSimplifyResult simplified=SimplifyWithPruning(vertices,representation,locks,targetTriangles);
                settings.Connection?.ValidateRepresentation(vertices,representation,simplified.Indices);
                if(simplified.Indices.Length<representation.Length&&simplified.Indices.Length>0){
                    representation=SortByBisection(simplified.Indices,vertices,settings.MaxTrianglesPerCluster,out clusterSizes);
                    parentError=childError+simplified.Error;
                }else{
                    noProgress=true;
                }
            }
            // 親の誤差は、子の誤差の MinimumErrorGrowth 倍以上にする。細分化の判定を group ごとに独立に行い、ヒステリシス(閾値を ±h 動かす)を併用しても、
            // 「子は細分化、親は細分化しない」の矛盾(穴や重なり)が起きない条件は、親の誤差 ≥ 子の誤差 × (1+h)/(1−h)(h=0.1 で 1.223)。
            parentError=Mathf.Max(parentError,childError*MinimumErrorGrowth);
            return new SimplifiedGroup(representation,parentError,noProgress,inputTriangleCount,lockedCount,usedCount,clusterSizes);
        }

        // group の node を作り、出力 cluster と入力の関係(生産者・消費者・入力 link)を記録する。順序は呼び出し側の逐次処理で決まる。
        private static int AppendGroupNode(int material,uint level,int[] inputClusters,SimplifiedGroup result,VirtualGeometryBuildSettings settings,
            VirtualGeometryPackedVertex[] vertices,List<uint> indices,List<VirtualGeometryCluster> clusters,List<VirtualGeometryHierarchyNode> nodes,List<uint> links){
            int nodeIndex=nodes.Count;
            // 入力 cluster を出力している group(生産者)。重複を除いて昇順。
            var producers=new SortedSet<uint>();
            foreach(int clusterIndex in inputClusters){producers.Add(clusters[clusterIndex].ChildStart);}
            int firstCluster=AppendClusters(result.Representation,result.ClusterSizes,material,result.Error,settings.MaxTrianglesPerCluster,vertices,indices,clusters);
            EnclosingSphere(nodes,producers,out Vector3 center,out float radius);
            uint firstLink=(uint)links.Count;
            foreach(uint producer in producers){links.Add(producer);}
            for(int c=firstCluster;c<clusters.Count;c++){
                VirtualGeometryCluster output=clusters[c];output.ChildStart=(uint)nodeIndex;clusters[c]=output;
            }
            foreach(int clusterIndex in inputClusters){
                VirtualGeometryCluster input=clusters[clusterIndex];input.Parent=nodeIndex;clusters[clusterIndex]=input;
            }
            nodes.Add(new VirtualGeometryHierarchyNode{
                BoundsCenter=center,BoundsRadius=radius,GeometricError=result.Error,
                FirstCluster=(uint)firstCluster,ClusterCount=(uint)(clusters.Count-firstCluster),FirstChild=firstLink,ChildCount=(uint)producers.Count,
                PageId=0,MaterialSlot=(uint)material,Level=level,LeafStart=0,LeafCount=1
            });
            return nodeIndex;
        }

        // 呼び出し元threadのcancelを各workerへ伝え、worker内の例外は元の型のまま投げ直す。
        private static void RunParallel(int count,Action<int> body){
            CancellationToken token=buildCancellation;
            try{
                System.Threading.Tasks.Parallel.For(0,count,new System.Threading.Tasks.ParallelOptions{CancellationToken=token},index=>{token.ThrowIfCancellationRequested();body(index);});
            }catch(AggregateException error){
                if(error.InnerExceptions.Count==1){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerExceptions[0]).Throw();}
                throw;
            }
        }

        private static HashSet<Vector3> CollectMaterialSeams(List<Triangle> triangles,Vector3[] positions){
            Dictionary<Vector3,int> owner=new Dictionary<Vector3,int>();
            HashSet<Vector3> seams=new HashSet<Vector3>();
            foreach(Triangle triangle in triangles){
                foreach(int vertex in new[]{triangle.A,triangle.B,triangle.C}){
                    Vector3 position=positions[vertex];
                    if(owner.TryGetValue(position,out int material)){
                        if(material!=triangle.Material){seams.Add(position);}
                    }else{
                        owner.Add(position,triangle.Material);
                    }
                }
            }
            return seams;
        }

        // sizes があれば、source を sizes の三角形数ずつ順に cluster にする。無ければ maxTriangles ずつ。
        private static int AppendClusters(uint[] source,int[] sizes,int material,float error,int maxTriangles,VirtualGeometryPackedVertex[] vertices,
            List<uint> outputIndices,List<VirtualGeometryCluster> outputClusters){
            if(source.Length==0||source.Length%3!=0){throw new InvalidOperationException("Cluster source must contain complete triangles.");}
            int firstCluster=outputClusters.Count;
            int maxIndices=maxTriangles*3;
            int start=0;int sizeIndex=0;
            while(start<source.Length){
                int count=sizes!=null&&sizeIndex<sizes.Length?sizes[sizeIndex++]*3:Math.Min(maxIndices,source.Length-start);
                count=Math.Min(count,source.Length-start);
                if(count<=0){break;}
                uint firstIndex=(uint)outputIndices.Count;
                Vector3 min=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
                Vector3 max=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
                for(int i=0;i<count;i++){
                    uint vertexIndex=source[start+i];
                    if(vertexIndex>=vertices.Length){throw new InvalidOperationException("Simplified cluster contains an out-of-range vertex.");}
                    outputIndices.Add(vertexIndex);
                    Encapsulate(ref min,ref max,vertices[vertexIndex].Position);
                }
                Vector3 center=(min+max)*0.5f;
                float radius=0;
                for(int i=0;i<count;i++){radius=Mathf.Max(radius,Vector3.Distance(center,vertices[source[start+i]].Position));}
                outputClusters.Add(new VirtualGeometryCluster{
                    BoundsCenter=center,BoundsRadius=radius,FirstIndex=firstIndex,IndexCount=(uint)count,MaterialSlot=(uint)material,PageId=0,
                    GeometricError=error,Parent=-1,ChildStart=0,ChildCount=0
                });
                start+=count;
            }
            return firstCluster;
        }

        private readonly struct MeshComponent{
            public readonly int Triangles;public readonly float Radius;public readonly bool Removable;public readonly int Order;
            public MeshComponent(int triangles,float radius,bool removable,int order){this.Triangles=triangles;this.Radius=radius;this.Removable=removable;this.Order=order;}
        }

        // 小さな閉じた部品が集まったmesh(ボルトや板の集合)は、形を保つ縮約では部品を消せず、部品数より三角形を減らせない。
        // 目標数に届かないときは、固定頂点を持たない部品(groupの内側で完結する部品)を小さい順に取り除き、その大きさ(半径)を誤差に含める。
        // 縮約と除去が同じ誤差の範囲で釣り合うよう、除去だけで目標に届く誤差を縮約の上限にする。
        // meshoptimizerのPruneは固定頂点を守らず、group境界にcrackを作るため使わない。
        private static MeshOptimizerSimplifyResult SimplifyWithPruning(VirtualGeometryPackedVertex[] vertices,uint[] representation,HashSet<uint> locks,int targetTriangles){
            float limit=PruneLimit(Components(vertices,representation,locks,out _),representation.Length/3,targetTriangles);
            MeshOptimizerSimplifyResult simplified=MeshOptimizerSimplifier.SimplifyLockedVertices(vertices,representation,locks,targetTriangles*3,limit);
            if(simplified.Indices.Length<=targetTriangles*3){return simplified;}
            List<MeshComponent> components=Components(vertices,simplified.Indices,locks,out int[] triangleComponents);
            bool[] removed=new bool[components.Count];
            int remaining=simplified.Indices.Length/3;float error=simplified.Error;
            foreach(MeshComponent component in RemovalOrder(components)){
                if(remaining<=targetTriangles){break;}
                // 全部を取り除くと表現が空になるため、最後の部品は残す。
                if(remaining-component.Triangles<=0){continue;}
                removed[component.Order]=true;remaining-=component.Triangles;error=Mathf.Max(error,component.Radius);
            }
            if(remaining==simplified.Indices.Length/3){return simplified;}
            uint[] kept=new uint[remaining*3];int write=0;
            for(int triangle=0;triangle<triangleComponents.Length;triangle++){
                if(removed[triangleComponents[triangle]]){continue;}
                kept[write++]=simplified.Indices[triangle*3];kept[write++]=simplified.Indices[triangle*3+1];kept[write++]=simplified.Indices[triangle*3+2];
            }
            return new MeshOptimizerSimplifyResult(kept,error,simplified.ScratchVertexCount);
        }

        // 除去だけで目標数に届くときの誤差。届かなければ上限なし(縮約を従来どおり目標数まで進める)。
        private static float PruneLimit(List<MeshComponent> components,int triangles,int targetTriangles){
            int remaining=triangles;
            foreach(MeshComponent component in RemovalOrder(components)){
                if(remaining<=targetTriangles){break;}
                if(remaining-component.Triangles<=0){continue;}
                remaining-=component.Triangles;
                if(remaining<=targetTriangles){return component.Radius;}
            }
            return float.MaxValue;
        }

        // 取り除ける部品を小さい順に並べる。同じ大きさは最初に現れた順にして、出力を決定的にする。
        private static IEnumerable<MeshComponent> RemovalOrder(List<MeshComponent> components){
            return components.Where(component=>component.Removable).OrderBy(component=>component.Radius).ThenBy(component=>component.Order);
        }

        // 位置でつながった三角形の集まり(部品)ごとの三角形数・半径(包む箱の対角の半分)・固定頂点の有無。部品番号は最初に現れた順。
        private static List<MeshComponent> Components(VirtualGeometryPackedVertex[] vertices,uint[] indices,HashSet<uint> locks,out int[] triangleComponents){
            Dictionary<Vector3,int> positionIds=new Dictionary<Vector3,int>();
            int[] ids=new int[indices.Length];
            for(int i=0;i<indices.Length;i++){
                Vector3 position=vertices[indices[i]].Position;
                if(!positionIds.TryGetValue(position,out int id)){id=positionIds.Count;positionIds.Add(position,id);}
                ids[i]=id;
            }
            int[] parent=new int[positionIds.Count];
            for(int i=0;i<parent.Length;i++){parent[i]=i;}
            for(int i=0;i<indices.Length;i+=3){Union(parent,ids[i],ids[i+1]);Union(parent,ids[i],ids[i+2]);}
            Dictionary<int,int> componentOfRoot=new Dictionary<int,int>();
            List<int> counts=new List<int>();List<Vector3> minimums=new List<Vector3>();List<Vector3> maximums=new List<Vector3>();List<bool> removable=new List<bool>();
            triangleComponents=new int[indices.Length/3];
            for(int triangle=0;triangle<triangleComponents.Length;triangle++){
                int root=Find(parent,ids[triangle*3]);
                if(!componentOfRoot.TryGetValue(root,out int component)){
                    component=counts.Count;componentOfRoot.Add(root,component);
                    Vector3 first=vertices[indices[triangle*3]].Position;
                    counts.Add(0);minimums.Add(first);maximums.Add(first);removable.Add(true);
                }
                triangleComponents[triangle]=component;counts[component]++;
                for(int corner=0;corner<3;corner++){
                    uint index=indices[triangle*3+corner];Vector3 position=vertices[index].Position;
                    minimums[component]=Vector3.Min(minimums[component],position);maximums[component]=Vector3.Max(maximums[component],position);
                    if(locks.Contains(index)){removable[component]=false;}
                }
            }
            List<MeshComponent> result=new List<MeshComponent>(counts.Count);
            for(int component=0;component<counts.Count;component++){
                result.Add(new MeshComponent(counts[component],(maximums[component]-minimums[component]).magnitude*0.5f,removable[component],component));
            }
            return result;
        }

        private static int Find(int[] parent,int value){
            while(parent[value]!=value){parent[value]=parent[parent[value]];value=parent[value];}
            return value;
        }

        private static void Union(int[] parent,int a,int b){
            int rootA=Find(parent,a);int rootB=Find(parent,b);
            if(rootA<rootB){parent[rootB]=rootA;}else if(rootB<rootA){parent[rootA]=rootB;}
        }

        // groupの外周(隣のgroupと共有する縁)とmeshの開いた縁を固定する。辺は頂点番号ではなく位置で数える。
        // 法線・UVの継ぎ目では同じ位置の頂点が分かれるため、番号で数えると継ぎ目まで縁と判定して固定し、角ばったmeshがほとんど簡略化されない。
        // 位置で見て2枚の三角形が共有する辺は内側(継ぎ目を含む)で、継ぎ目の形はmeshoptimizerが保つ。1枚だけ、または3枚以上の辺を固定する。
        private static HashSet<uint> CreateBoundaryLocks(VirtualGeometryPackedVertex[] vertices,uint[] indices){
            Dictionary<Vector3,int> positionIds=new Dictionary<Vector3,int>();
            int[] ids=new int[indices.Length];
            for(int i=0;i<indices.Length;i++){
                Vector3 position=vertices[indices[i]].Position;
                if(!positionIds.TryGetValue(position,out int id)){id=positionIds.Count;positionIds.Add(position,id);}
                ids[i]=id;
            }
            Dictionary<EdgeKey,int> edgeCounts=new Dictionary<EdgeKey,int>();
            for(int i=0;i<indices.Length;i+=3){
                AddEdge(edgeCounts,new EdgeKey(ids[i],ids[i+1]));
                AddEdge(edgeCounts,new EdgeKey(ids[i+1],ids[i+2]));
                AddEdge(edgeCounts,new EdgeKey(ids[i+2],ids[i]));
            }
            HashSet<int> lockedIds=new HashSet<int>();
            foreach(KeyValuePair<EdgeKey,int> edge in edgeCounts){
                if(edge.Value!=2){lockedIds.Add(edge.Key.A);lockedIds.Add(edge.Key.B);}
            }
            HashSet<uint> locks=new HashSet<uint>();
            for(int i=0;i<indices.Length;i++){if(lockedIds.Contains(ids[i])){locks.Add(indices[i]);}}
            return locks;
        }

        // 三角形を、重心の再帰的な二分割(最も広い軸の中央値)で ceil(数/maxTriangles) 個の塊に分け、塊ごとに並べた配列と、塊ごとの三角形の数を返す。
        // 塊はほぼ同じ数で maxTriangles 以下になり、cluster の外周が短い(Morton の区間で切るより外周が短く、取り残しの小さな cluster が出ない)。
        private static uint[] SortByBisection(uint[] source,VirtualGeometryPackedVertex[] vertices,int maxTriangles,out int[] sizes){
            int count=source.Length/3;
            var order=new int[count];var centroids=new Vector3[count];
            for(int i=0;i<count;i++){
                order[i]=i;
                centroids[i]=(vertices[source[i*3]].Position+vertices[source[i*3+1]].Position+vertices[source[i*3+2]].Position)/3f;
            }
            var chunks=new List<int[]>();
            BisectRange(order,0,count,Math.Max(1,(count+maxTriangles-1)/maxTriangles),centroids,0,chunks);
            uint[] result=new uint[source.Length];
            sizes=new int[chunks.Count];
            int write=0;
            for(int c=0;c<chunks.Count;c++){
                sizes[c]=chunks[c].Length;
                foreach(int t in chunks[c]){result[write++]=source[t*3];result[write++]=source[t*3+1];result[write++]=source[t*3+2];}
            }
            return result;
        }

        // 入力 group(生産者)の球をすべて包む球。親の球が入力 group の球を包む性質は、距離に対する画面誤差が親で入力以上になるために維持する。
        private static void EnclosingSphere(List<VirtualGeometryHierarchyNode> nodes,IEnumerable<uint> members,out Vector3 center,out float radius){
            Vector3 min=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 max=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
            foreach(uint member in members){
                VirtualGeometryHierarchyNode node=nodes[checked((int)member)];
                Vector3 extent=Vector3.one*node.BoundsRadius;
                Encapsulate(ref min,ref max,node.BoundsCenter-extent);Encapsulate(ref min,ref max,node.BoundsCenter+extent);
            }
            center=(min+max)*0.5f;radius=0;
            foreach(uint member in members){
                VirtualGeometryHierarchyNode node=nodes[checked((int)member)];
                radius=Mathf.Max(radius,Vector3.Distance(center,node.BoundsCenter)+node.BoundsRadius);
            }
        }

        // 子の球をすべて包む球。立方体AABBの外接球を使うと段ごとに最大√3倍へ膨らみ、画面誤差を過大に見積もる。
        // 親の球が子の球を包む性質は、距離に対する画面誤差が親で子以上になるために維持する。
        private static void EnclosingSphere(List<VirtualGeometryHierarchyNode> nodes,int first,int count,out Vector3 center,out float radius){
            Vector3 min=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 max=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
            for(int i=0;i<count;i++){
                VirtualGeometryHierarchyNode node=nodes[first+i];
                Vector3 extent=Vector3.one*node.BoundsRadius;
                Encapsulate(ref min,ref max,node.BoundsCenter-extent);Encapsulate(ref min,ref max,node.BoundsCenter+extent);
            }
            center=(min+max)*0.5f;radius=0;
            for(int i=0;i<count;i++){
                VirtualGeometryHierarchyNode node=nodes[first+i];
                radius=Mathf.Max(radius,Vector3.Distance(center,node.BoundsCenter)+node.BoundsRadius);
            }
        }

        private static Vector3[] QuantizePositions(Vector3[] source,int bits,out float maximumError,VirtualGeometryConnection connection=null){
            Vector3[] result=(Vector3[])source.Clone();
            maximumError=0;
            if(bits==0){return result;}
            Bounds bounds=CalculateBounds(source);
            float levels=(1<<bits)-1;
            Vector3 min=connection==null?bounds.min:connection.Minimum;Vector3 size=connection==null?bounds.size:connection.Extent;
            for(int i=0;i<result.Length;i++){
                Vector3 point=source[i];
                Vector3 quantized=new Vector3(
                    QuantizeAxis(point.x,min.x,size.x,levels),
                    QuantizeAxis(point.y,min.y,size.y,levels),
                    QuantizeAxis(point.z,min.z,size.z,levels));
                result[i]=quantized;
                maximumError=Mathf.Max(maximumError,Vector3.Distance(point,quantized));
            }
            return result;
        }

        private static float QuantizeAxis(float value,float min,float size,float levels){
            if(size<=1e-20f){return min;}
            float unit=Mathf.Clamp01((value-min)/size);
            return min+Mathf.Round(unit*levels)/levels*size;
        }

        private static void ValidateSettings(VirtualGeometryBuildSettings settings){
            if(settings.MaxTrianglesPerCluster<1||settings.MaxTrianglesPerCluster>128){throw new ArgumentOutOfRangeException(nameof(settings.MaxTrianglesPerCluster),"Cluster triangle limit must be in [1,128].");}
            if(settings.HierarchyFanout<2||settings.HierarchyFanout>8){throw new ArgumentOutOfRangeException(nameof(settings.HierarchyFanout),"Hierarchy fanout must be in [2,8].");}
            if(!float.IsFinite(settings.SimplificationRatio)||settings.SimplificationRatio<0.1f||settings.SimplificationRatio>0.9f){throw new ArgumentOutOfRangeException(nameof(settings.SimplificationRatio));}
            if(settings.PositionQuantizationBits!=0&&(settings.PositionQuantizationBits<8||settings.PositionQuantizationBits>24)){throw new ArgumentOutOfRangeException(nameof(settings.PositionQuantizationBits),"Position quantization must be disabled or use [8,24] bits.");}
        }

        private static void ValidateAttributes(VirtualGeometryMeshInput input){
            if(input.Positions.Length==0){throw new ArgumentException("Mesh has no vertices.",nameof(input));}
            if(input.SubmeshIndices.Length==0){throw new ArgumentException("Mesh has no submeshes.",nameof(input));}
            if(input.Normals.Length!=0&&input.Normals.Length!=input.Positions.Length){throw new ArgumentException("Normal count does not match positions.",nameof(input));}
            if(input.UV.Length!=0&&input.UV.Length!=input.Positions.Length){throw new ArgumentException("UV count does not match positions.",nameof(input));}
            for(int i=0;i<input.Positions.Length;i++){
                if(!IsFinite(input.Positions[i])){throw new ArgumentException("Vertex position "+i+" is not finite.",nameof(input));}
                if(input.Normals.Length!=0&&!IsFinite(input.Normals[i])){throw new ArgumentException("Vertex normal "+i+" is not finite.",nameof(input));}
                if(input.UV.Length!=0&&(!float.IsFinite(input.UV[i].x)||!float.IsFinite(input.UV[i].y))){throw new ArgumentException("UV "+i+" is not finite.",nameof(input));}
            }
        }

        private static List<Triangle> CollectTriangles(VirtualGeometryMeshInput input,Bounds bounds,List<VirtualGeometryBuildDiagnostic> diagnostics,out int inputTriangleCount){
            List<Triangle> result=new List<Triangle>();
            HashSet<TriangleKey> unique=new HashSet<TriangleKey>();
            int degenerateCount=0;int duplicateCount=0;inputTriangleCount=0;
            for(int material=0;material<input.SubmeshIndices.Length;material++){
                int[] source=input.SubmeshIndices[material]??throw new ArgumentException("Submesh index array is null.",nameof(input));
                if(source.Length%3!=0){throw new ArgumentException("Submesh index count is not divisible by three.",nameof(input));}
                for(int i=0;i<source.Length;i+=3){
                    if((i&1023)==0){buildCancellation.ThrowIfCancellationRequested();}
                    int a=source[i];int b=source[i+1];int c=source[i+2];inputTriangleCount++;
                    if((uint)a>=input.Positions.Length||(uint)b>=input.Positions.Length||(uint)c>=input.Positions.Length){throw new ArgumentException("Triangle contains an out-of-range index.",nameof(input));}
                    if(a==b||b==c||c==a||Vector3.Cross(input.Positions[b]-input.Positions[a],input.Positions[c]-input.Positions[a]).sqrMagnitude<=1e-20f){degenerateCount++;continue;}
                    TriangleKey key=new TriangleKey(a,b,c,material);
                    if(!unique.Add(key)){duplicateCount++;continue;}
                    Vector3 centroid=(input.Positions[a]+input.Positions[b]+input.Positions[c])/3f;
                    result.Add(new Triangle(a,b,c,material,inputTriangleCount-1,CalculateMorton(centroid,bounds)));
                }
            }
            if(degenerateCount>0){diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG1003",VirtualGeometryDiagnosticSeverity.Warning,"Dropped "+degenerateCount+" degenerate triangles."));}
            if(duplicateCount>0){diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG1004",VirtualGeometryDiagnosticSeverity.Warning,"Dropped "+duplicateCount+" duplicate triangles inside material boundaries."));}
            return result;
        }

        private static void DiagnoseTopology(List<Triangle> triangles,List<VirtualGeometryBuildDiagnostic> diagnostics){
            Dictionary<EdgeKey,int> edges=new Dictionary<EdgeKey,int>();
            foreach(Triangle triangle in triangles){
                AddEdge(edges,new EdgeKey(triangle.A,triangle.B));AddEdge(edges,new EdgeKey(triangle.B,triangle.C));AddEdge(edges,new EdgeKey(triangle.C,triangle.A));
            }
            int boundary=0;int nonManifold=0;
            foreach(int count in edges.Values){if(count==1){boundary++;}else if(count>2){nonManifold++;}}
            if(boundary>0){diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG1005",VirtualGeometryDiagnosticSeverity.Info,"Preserved "+boundary+" open boundary edges."));}
            if(nonManifold>0){diagnostics.Add(new VirtualGeometryBuildDiagnostic("VG1006",VirtualGeometryDiagnosticSeverity.Warning,"Preserved "+nonManifold+" non-manifold edges; simplification does not cross them."));}
        }

        private static Vector3[] PrepareNormals(VirtualGeometryMeshInput input,List<Triangle> triangles){
            if(input.Normals.Length==input.Positions.Length){
                Vector3[] copy=(Vector3[])input.Normals.Clone();
                for(int i=0;i<copy.Length;i++){if(copy[i].sqrMagnitude>1e-20f){copy[i].Normalize();}else{copy[i]=Vector3.up;}}
                return copy;
            }
            Vector3[] normals=new Vector3[input.Positions.Length];
            foreach(Triangle triangle in triangles){
                Vector3 face=Vector3.Cross(input.Positions[triangle.B]-input.Positions[triangle.A],input.Positions[triangle.C]-input.Positions[triangle.A]);
                normals[triangle.A]+=face;normals[triangle.B]+=face;normals[triangle.C]+=face;
            }
            for(int i=0;i<normals.Length;i++){if(normals[i].sqrMagnitude>1e-20f){normals[i].Normalize();}else{normals[i]=Vector3.up;}}
            return normals;
        }

        private static Bounds CalculateBounds(Vector3[] positions){
            Vector3 min=positions[0];Vector3 max=positions[0];
            for(int i=1;i<positions.Length;i++){Encapsulate(ref min,ref max,positions[i]);}
            Bounds bounds=new Bounds();bounds.SetMinMax(min,max);return bounds;
        }

        private static uint CalculateMorton(Vector3 point,Bounds bounds){
            // 全軸を最大辺長で正規化する。軸ごとに正規化すると薄い軸(波状平面の高さなど)が他軸と同じ重みに伸び、
            // Morton順が高さ帯で分かれてclusterとgroupが空間的に散らばる。group外周の固定が増え、親の誤差が段で跳ねる。
            Vector3 size=bounds.size;float extent=Mathf.Max(size.x,Mathf.Max(size.y,size.z));
            float x=extent>1e-20f?(point.x-bounds.min.x)/extent:0.5f;
            float y=extent>1e-20f?(point.y-bounds.min.y)/extent:0.5f;
            float z=extent>1e-20f?(point.z-bounds.min.z)/extent:0.5f;
            uint ix=(uint)Mathf.RoundToInt(Mathf.Clamp01(x)*1023f);
            uint iy=(uint)Mathf.RoundToInt(Mathf.Clamp01(y)*1023f);
            uint iz=(uint)Mathf.RoundToInt(Mathf.Clamp01(z)*1023f);
            return ExpandBits(ix)|(ExpandBits(iy)<<1)|(ExpandBits(iz)<<2);
        }

        private static uint ExpandBits(uint value){
            value=(value|(value<<16))&0x030000FF;value=(value|(value<<8))&0x0300F00F;
            value=(value|(value<<4))&0x030C30C3;value=(value|(value<<2))&0x09249249;return value;
        }

        private static void Encapsulate(ref Vector3 min,ref Vector3 max,Vector3 point){min=Vector3.Min(min,point);max=Vector3.Max(max,point);}
        private static void AddEdge(Dictionary<EdgeKey,int> edges,EdgeKey edge){edges.TryGetValue(edge,out int count);edges[edge]=count+1;}
        private static bool IsFinite(Vector3 value){return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);}

        internal static string ComputeSha256(byte[] data){
            using(SHA256 sha=SHA256.Create()){return BitConverter.ToString(sha.ComputeHash(data)).Replace("-",string.Empty).ToLowerInvariant();}
        }
    }
}
