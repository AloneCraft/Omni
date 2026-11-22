using System;
using System.Collections.Generic;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World{
    public sealed partial class PlanetMeshGeometrySource:IVirtualGeometryConnectedMeshSource{
        private static readonly Guid BoundaryDomain=new Guid("938486ec-9bd2-48e7-b4d0-9c1573056c6b");
        private const int Quads=64,Side=65,GridCount=Side*Side;
        private readonly Dictionary<int,VirtualGeometryPage> connectionTopologies=new Dictionary<int,VirtualGeometryPage>();
        private VirtualGeometryPage connectionBase;
        private VirtualGeometryPackedVertex[] connectionTemplateVertices;
        private readonly Dictionary<int,uint[]> connectionTriangles=new Dictionary<int,uint[]>();
        private readonly Dictionary<(int group,int pattern),WeakReference<VirtualGeometryConnectedRegion>> connectionRegions=new Dictionary<(int,int),WeakReference<VirtualGeometryConnectedRegion>>();
        private readonly Dictionary<(int group,int pattern),VirtualGeometryConnectedRegion> pendingConnectionRegions=new Dictionary<(int,int),VirtualGeometryConnectedRegion>();
        // 正本頂点の控え。共有の入れ物で持ち、同じ頂点を使う region・境目の頂点の置き場へ同じ物を渡す(写さない)。
        private readonly Dictionary<PlanetSharedVertexKey,VirtualGeometrySharedVertexReference> canonicalMemo=new Dictionary<PlanetSharedVertexKey,VirtualGeometrySharedVertexReference>();
        private readonly Queue<PlanetSharedVertexKey> canonicalOrder=new Queue<PlanetSharedVertexKey>();
        private readonly Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexReference> adjacentBoundaryScratch=new Dictionary<VirtualGeometrySharedVertexId,VirtualGeometrySharedVertexReference>();
        // TryPrepareCut / TryRegion は main thread 専用。毎フレームの一時入れ物は作り直さず使い回す。
        private readonly HashSet<PlanetCellKey> activeScratch=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> coveredScratch=new HashSet<PlanetCellKey>();
        private readonly List<PlanetCellKey> activeSnapshotScratch=new List<PlanetCellKey>();
        private readonly List<int> orderedScratch=new List<int>();
        private readonly HashSet<(int,int)> neededRegionsScratch=new HashSet<(int,int)>();
        private readonly List<(int,int)> staleRegionsScratch=new List<(int,int)>();
        private readonly List<VirtualGeometryVertexConnection> connectionScratch=new List<VirtualGeometryVertexConnection>(512);
        public Func<double,double,double,float,bool> EnsureCanonicalHeight{get;set;}
        public int MaximumPublicationRegions{get;set;}=2304;
        public string ConnectionWaitReason{get;private set;}
        public long ReusedPreparedBoundaryVertices{get;private set;}
        /// <summary>作った region の数(初めての group と境界の形の組)。</summary>
        public long CreatedConnectionRegions{get;private set;}
        /// <summary>前に作った region が GC に回収された後で、同じ組をもう一度作った数。</summary>
        public long RecreatedConnectionRegions{get;private set;}
        /// <summary>前に作った region を、そのまま使い回した数。</summary>
        public long ReusedConnectionRegions{get;private set;}

        private static readonly Unity.Profiling.ProfilerMarker BalanceMarker=new Unity.Profiling.ProfilerMarker("VG.PrepareCut.Balance"),RegionsMarker=new Unity.Profiling.ProfilerMarker("VG.PrepareCut.Regions");
        private static readonly int SharedFrameOffsetHighId=Shader.PropertyToID("_VGSharedFrameOffsetHigh"),SharedFrameOffsetLowId=Shader.PropertyToID("_VGSharedFrameOffsetLow"),MeshToMaterialId=Shader.PropertyToID("_MoonMeshToMaterial"),MeshToMaterialLowId=Shader.PropertyToID("_MoonMeshToMaterialLow");
        private bool PrepareBoundary(Group group,float priority){
            if(group.CanonicalBoundary.Count==Quads*4){return true;}
            // 高さを別スレッドから引けて、高さの入力の要求(EnsureCanonicalHeight)が無いときは、控えに無い点の計算を並行で行う。
            if(EnsureCanonicalHeight==null&&heights is IThreadSafePlanetHeightProvider){return PrepareBoundaryParallel(group);}
            bool ready=true;
            // 同じ順序で境界だけ走査し、未準備の頂点はこれまでどおり再要求する。
            for(int y=0;y<=Quads;y++){int step=y==0||y==Quads?1:Quads;for(int x=0;x<=Quads;x+=step){
                int index=y*Side+x;if(group.CanonicalBoundary.Contains(index)){continue;}
                var key=PlanetSharedVertexKey.Create(in group.Key,Quads,x,y);
                if(TryCanonicalShared(in key,out var vertex,priority)){group.CanonicalBoundary.Add(index,vertex);}else{ready=false;}
            }}
            return ready;
        }

        // 新しい Cell の境界 256 点のうち控えに無い点は、1 点ごとに地形の高さを計算する(降りる区間で 1 フレーム約 8 ms、2026-11-22 の測定)。
        // 計算は点ごとに独立なので、控えを引いた後に足りない点だけを並行で計算し、控えと境界への登録は主スレッドで、1 点ずつ作るときと同じ順に行う。
        // 頂点の値・ID・控えの中身と順序は、1 点ずつ作るときと同じになる。
        private const int ParallelBoundaryMinimum=16;
        private readonly List<int> boundaryMissingIndex=new List<int>(Quads*4);
        private PlanetSharedVertexKey[] boundaryMissingKeys=new PlanetSharedVertexKey[Quads*4];
        private readonly VirtualGeometrySharedVertex[] boundaryComputed=new VirtualGeometrySharedVertex[Quads*4];
        private readonly bool[] boundaryComputedOk=new bool[Quads*4];
        private readonly VirtualGeometrySharedVertexReference[] boundaryKnown=new VirtualGeometrySharedVertexReference[Quads*4];
        private bool PrepareBoundaryParallel(Group group){
            // 準備の済んでいない外周の点を集める(局所の番号だけ。鍵づくりと控えの検索は、下の並行の中で行う)
            var missing=boundaryMissingIndex;missing.Clear();
            for(int y=0;y<=Quads;y++){int step=y==0||y==Quads?1:Quads;for(int x=0;x<=Quads;x+=step){
                int index=y*Side+x;if(!group.CanonicalBoundary.Contains(index)){missing.Add(index);}
            }}
            int count=missing.Count;if(count==0){return true;}
            // 点ごとに: 鍵を作り、控えを引き(並行の間は誰も控えへ書かないので、読むだけなら同時でよい)、無ければ頂点を計算する。
            var cell=group.Key;var keys=boundaryMissingKeys;var known=boundaryKnown;var computed=boundaryComputed;var ok=boundaryComputedOk;var memo=canonicalMemo;
            void One(int i){
                int index=missing[i];int y=index/Side,x=index-y*Side;
                keys[i]=PlanetSharedVertexKey.Create(in cell,Quads,x,y);
                if(memo.TryGetValue(keys[i],out known[i])){ok[i]=true;return;}
                ok[i]=TryComputeCanonical(in keys[i],out computed[i]);
            }
            if(count<ParallelBoundaryMinimum){for(int i=0;i<count;i++){One(i);}}
            else{System.Threading.Tasks.Parallel.For(0,count,One);}
            // 控えと境界への登録は主スレッドで、外周を回る順に行う(1 点ずつ作るときと同じ控えの中身と順序)
            bool ready=true;
            for(int i=0;i<count;i++){
                if(!ok[i]){ready=false;continue;}
                var shared=known[i];known[i]=null;
                if(shared==null&&!canonicalMemo.TryGetValue(keys[i],out shared)){shared=new VirtualGeometrySharedVertexReference(in computed[i]);RememberCanonical(in keys[i],shared);}
                group.CanonicalBoundary.Add(missing[i],shared);
            }
            return ready;
        }

        /// <summary>共有境界の高さ入力をまとめて要求し、2:1へ釣り合わせた完全cutだけを公開する。</summary>
        public bool TryPrepareCut(IReadOnlyList<int> selected,IVirtualGeometryGeometryResidency residency,Func<int,VirtualGeometryPackedVertex[]> vertices,VirtualGeometryConnectedCut previous,out VirtualGeometryConnectedCut cut){
            ConnectionWaitReason="";
            cut=null;if(selected==null||selected.Count<roots.Length){ConnectionWaitReason="incomplete-cut";return false;}var active=activeScratch;active.Clear();for(int s=0;s<selected.Count;s++){int id=selected[s];if(!residency.IsReady(id)||vertices(id)==null){ConnectionWaitReason="selected-page:"+KeyFor(id);return false;}active.Add(KeyFor(id));}
            BalanceMarker.Begin();
            // active の区画の祖先の集合。隣がこれに入っていれば、隣はこちらより細かく分かれていて、こちらから見る釣り合いの条件は無い。
            // 以前は親を根(段 0)までたどって active を探し、見つからないことで同じ結論を出していた(1 回に最大 24 回の検索)。
            var covered=coveredScratch;covered.Clear();
            foreach(var activeKey in active){var parent=activeKey;while(parent.Level>0){parent=parent.Parent();if(!covered.Add(parent)){break;}}}
            bool changed;
            do{
                changed=false;bool pending=false;
                var snapshot=activeSnapshotScratch;snapshot.Clear();snapshot.AddRange(active);
                for(int k=0;k<snapshot.Count;k++){
                    var key=snapshot[k];if(!active.Contains(key)){continue;}
                    for(int edge=0;edge<4;edge++){
                        var adjacent=key.Neighbor(edge);
                        if(!active.Contains(adjacent)){if(covered.Contains(adjacent)){continue;}while(!active.Contains(adjacent)&&adjacent.Level>0){adjacent=adjacent.Parent();}}
                        if(!active.Contains(adjacent)||key.Level<=adjacent.Level+1){continue;}
                        if(active.Count+3>MaximumPublicationRegions){ConnectionWaitReason="balanced-cut-budget:"+active.Count;BalanceMarker.End();return false;}
                        int id=IdFor(in adjacent);var children=Inputs(id);bool ready=true;
                        for(int c=0;c<children.Count;c++){int child=children[c];residency.Request(child,float.MaxValue*.25f);if(!residency.IsReady(child)||vertices(child)==null){ready=false;}}
                        if(!ready){ConnectionWaitReason="balance-page:"+adjacent;pending=true;continue;}
                        active.Remove(adjacent);covered.Add(adjacent);for(int c=0;c<children.Count;c++){active.Add(KeyFor(children[c]));}changed=true;
                    }
                }
                if(pending){BalanceMarker.End();return false;}
            }while(changed);
            BalanceMarker.End();
            var ordered=orderedScratch;ordered.Clear();foreach(var activeKey in active){ordered.Add(IdFor(in activeKey));}VirtualGeometryIntSort.SortAscending(ordered);
            if(previous!=null&&previous.Matches(Epoch,ordered)){cut=previous;return true;}
            using var regionsScope=RegionsMarker.Auto();
            int[] output=ordered.ToArray();
            var regions=new VirtualGeometryConnectedRegion[output.Length];bool complete=true;var neededRegions=neededRegionsScratch;neededRegions.Clear();
            for(int i=0;i<output.Length;i++){
                int id=output[i],pattern=0;var key=KeyFor(id);
                for(int edge=0;edge<4;edge++){
                    var adjacent=key.Neighbor(edge);if(active.Contains(adjacent)){continue;}
                    if(adjacent.Level<maximumLevel){bool finer=false;for(int child=0;child<4;child++){if(active.Contains(adjacent.Child(child))){finer=true;break;}}if(finer){pattern|=1<<edge;}}
                }
                neededRegions.Add((id,pattern));
                if(pendingConnectionRegions.TryGetValue((id,pattern),out var prepared)){regions[i]=prepared;continue;}
                bool known=connectionRegions.TryGetValue((id,pattern),out var cached);
                if(known&&cached.TryGetTarget(out var prior)){regions[i]=prior;ReusedConnectionRegions++;continue;}
                if(!TryRegion(id,pattern,vertices(id),out regions[i])){complete=false;continue;}
                // 作った region の数を、初めての(group, 境界の形)と、GC に回収された後に作り直した物に分けて数える(減らし方を選ぶため)
                if(known){RecreatedConnectionRegions++;}else{CreatedConnectionRegions++;}
                connectionRegions[(id,pattern)]=new WeakReference<VirtualGeometryConnectedRegion>(regions[i]);
                pendingConnectionRegions[(id,pattern)]=regions[i];
            }
            var stale=staleRegionsScratch;stale.Clear();foreach(var old in pendingConnectionRegions.Keys){if(!neededRegions.Contains((old.group,old.pattern))){stale.Add((old.group,old.pattern));}}
            for(int i=0;i<stale.Count;i++){pendingConnectionRegions.Remove(stale[i]);}
            if(!complete){ConnectionWaitReason="canonical-height:"+pendingConnectionRegions.Count+"/"+output.Length;return false;}cut=new VirtualGeometryConnectedCut(Epoch,output,regions);pendingConnectionRegions.Clear();return true;
        }

        internal bool TryCanonical(in PlanetSharedVertexKey key,out VirtualGeometrySharedVertex vertex,float priority=.5f){
            if(TryCanonicalShared(in key,out var shared,priority)){vertex=shared.Value;return true;}
            vertex=default;return false;
        }
        /// <summary><see cref="TryCanonical"/> と同じ頂点を、共有の入れ物で返す(控えにあれば同じ物)。</summary>
        internal bool TryCanonicalShared(in PlanetSharedVertexKey key,out VirtualGeometrySharedVertexReference shared,float priority=.5f){
            if(canonicalMemo.TryGetValue(key,out shared)){return true;}
            shared=null;
            if(EnsureCanonicalHeight!=null){
                // pageの入力は要求元の優先度を保つ。独立したregion組立では既定の低優先度を使い、
                // 遠方を含むcutの全境界を接地用の最優先へ昇格させない。
                CanonicalDirection(in key,out double ux,out double uy,out double uz);
                if(!EnsureCanonicalHeight(ux,uy,uz,priority)){return false;}
            }
            if(!TryComputeCanonical(in key,out var vertex)){return false;}
            shared=new VirtualGeometrySharedVertexReference(in vertex);RememberCanonical(in key,shared);return true;
        }
        private void RememberCanonical(in PlanetSharedVertexKey key,VirtualGeometrySharedVertexReference shared){
            if(canonicalMemo.Count>=65536){canonicalMemo.Remove(canonicalOrder.Dequeue());}canonicalMemo.Add(key,shared);canonicalOrder.Enqueue(key);
        }
        private static void CanonicalDirection(in PlanetSharedVertexKey key,out double x,out double y,out double z){
            double scale=Math.Pow(2,key.Shift);
            double Component(in PlanetLatticeInt value){double numerator=value.TryToExactDouble(out double exact)?exact:(double)value.ToBigInteger();double fraction=numerator/scale;return Math.Abs(fraction)==1?fraction:Math.Tan(fraction*Math.PI*.25);}
            x=Component(in key.LatticeX);y=Component(in key.LatticeY);z=Component(in key.LatticeZ);double length=Math.Sqrt(x*x+y*y+z*z);x/=length;y/=length;z/=length;
        }
        /// <summary>正本頂点を計算する(控え・要求に触れない。別スレッドから呼べる: 高さが IThreadSafePlanetHeightProvider のとき)。</summary>
        private bool TryComputeCanonical(in PlanetSharedVertexKey key,out VirtualGeometrySharedVertex vertex){
            vertex=default;
            // Moonの形状関数と同じdouble精度で局所的に作り、絶対world座標へ狭小化せずLogical正本として保存する。
            CanonicalDirection(in key,out double x,out double y,out double z);
            double height=heights.SampleHeightMeters(x,y,z,Quad(maximumLevel));
            if(!double.IsFinite(height)){return false;}
            double distance=radius+height;L.Vector3 position;
            if(radius*Math.Pow(2,-49)<=1e-7){
                if(!L.Scalar.TryFromDouble(x*distance,out var px)||!L.Scalar.TryFromDouble(y*distance,out var py)||!L.Scalar.TryFromDouble(z*distance,out var pz)){return false;}position=new L.Vector3(in px,in py,in pz);
            }else{
                if(!key.TryDirection(out var exactDirection)||!L.Scalar.TryFromDouble(height,out var h)||!L.Scalar.TryAdd(in logicalRadius,in h,out var radial)||!L.Vector3.TryScale(in exactDirection,in radial,out position)){return false;}
            }
            vertex=new VirtualGeometrySharedVertex(BoundaryIdentity(in key),1,in position);return true;
        }
        private static VirtualGeometrySharedVertexId BoundaryIdentity(in PlanetSharedVertexKey key){
            return new VirtualGeometrySharedVertexId(BoundaryDomain,key.IdentityHash());
        }
        private bool TryRegion(int id,int pattern,VirtualGeometryPackedVertex[] vertices,out VirtualGeometryConnectedRegion region){
            region=null;if(vertices==null){return false;}var group=groups[id];var connections=connectionScratch;connections.Clear();bool ready=true;float padding=0;
            // 細かい側のpageが保持する正本は、有限memoやnative入力の退避後も準備済みである。
            // 接続用の中間点を再取得せず、同じID/revision/Logical位置を粗い側から参照する。
            adjacentBoundaryScratch.Clear();
            for(int edge=0;edge<4;edge++){
                if((pattern&(1<<edge))==0){continue;}
                var neighbor=group.Key.Neighbor(edge);
                for(int child=0;child<4;child++){
                    var childKey=neighbor.Child(child);if(!ids.TryGetValue(childKey,out int fineId)){continue;}
                    groups[fineId].CanonicalBoundary.CopyInto(adjacentBoundaryScratch);
                }
            }
            void Add(int localIndex,int gridQuads,int x,int y,Vector3 normal,Vector2 uv,Vector3 original){
                // 頂点は共有の入れ物のまま接続へ渡す(写さない)。Cell の境目の置き場・隣の細かい Cell・控えの、どれかにある同じ物を使う。
                VirtualGeometrySharedVertexReference vertex;
                if(gridQuads==Quads&&group.CanonicalBoundary.TryGetShared(localIndex,out var prepared)){vertex=prepared;}
                else{
                    var key=PlanetSharedVertexKey.Create(in group.Key,gridQuads,x,y);
                    if(adjacentBoundaryScratch.TryGetValue(BoundaryIdentity(in key),out var retained)){vertex=retained;ReusedPreparedBoundaryVertices++;}
                    else if(!TryCanonicalShared(in key,out vertex)){ready=false;return;}
                }
                if(!L.Vector3.TrySubtract(in vertex.Value.Position,in group.Frame.Origin,out var relative)||!relative.TryToFloat3(out Unity.Mathematics.float3 local)){ready=false;return;}
                padding=Math.Max(padding,Vector3.Distance(local,original));connections.Add(new VirtualGeometryVertexConnection(localIndex,vertex,normal,uv));
            }
            for(int y=0;y<=Quads;y++){for(int x=0;x<=Quads;x++){
                if(x!=0&&x!=Quads&&y!=0&&y!=Quads){continue;}int index=y*Side+x;var value=vertices[index];Add(index,Quads,x,y,value.Normal,value.UV,value.Position);
            }}
            for(int edge=0;edge<4;edge++){
                if((pattern&(1<<edge))==0){continue;}
                for(int t=0;t<Quads;t++){
                    Edge(edge,t,out int x0,out int y0);Edge(edge,t+1,out int x1,out int y1);var a=vertices[y0*Side+x0];var b=vertices[y1*Side+x1];
                    Add(GridCount+edge*Quads+t,Quads*2,x0+x1,y0+y1,(a.Normal+b.Normal).normalized,(a.UV+b.UV)*.5f,(a.Position+b.Position)*.5f);
                }
            }
            if(!ready){return false;}var topology=TopologyFor(pattern);region=new VirtualGeometryConnectedRegion(id,topology,topology,connections.ToArray(),connectionTriangles[pattern],padding+1e-6f,group.Key.Level);return true;
        }
        private static void Edge(int edge,int t,out int x,out int y){
            // PlanetCellKey.Neighborの順序(左、右、下、上)に合わせる。
            x=edge==0?0:edge==1?Quads:t;y=edge==2?0:edge==3?Quads:t;
        }
        internal VirtualGeometryPage TopologyFor(int pattern){
            if(connectionTopologies.TryGetValue(pattern,out var page)){return page;}
            var original=connectionBase??(connectionBase=PlanarGridPage.Create());const int leafCount=64;
            var leaves=new List<uint[]>();
            for(int cluster=0;cluster<leafCount;cluster++){
                var description=original.Clusters[cluster];var indices=new uint[description.IndexCount];Array.Copy(original.Indices,description.FirstIndex,indices,0,indices.Length);
                for(int edge=0;edge<4;edge++){
                    if((pattern&(1<<edge))==0){continue;}
                    int cx=cluster%8,cy=cluster/8;
                    if((edge==0&&cx!=0)||(edge==1&&cx!=7)||(edge==2&&cy!=0)||(edge==3&&cy!=7)){continue;}
                    int begin=(edge<2?cy:cx)*8;
                    for(int t=begin;t<begin+8;t++){
                        Edge(edge,t,out int x0,out int y0);Edge(edge,t+1,out int x1,out int y1);uint a=(uint)(y0*Side+x0),b=(uint)(y1*Side+x1);bool forward=false,reverse=false;
                        for(int i=0;i<indices.Length;i+=3){for(int e=0;e<3;e++){uint p=indices[i+e],q=indices[i+(e+1)%3];forward|=p==a&&q==b;reverse|=p==b&&q==a;}}
                        uint mid=(uint)(GridCount+edge*Quads+t);
                        if(forward){indices=VirtualGeometrySharedEdgeSplit.Replace(indices,new[]{a,mid,b});}else if(reverse){indices=VirtualGeometrySharedEdgeSplit.Replace(indices,new[]{b,mid,a});}
                    }
                }
                leaves.Add(indices);
            }
            if(connectionTemplateVertices==null){
                connectionTemplateVertices=(VirtualGeometryPackedVertex[])original.Vertices.Clone();
                for(int edge=0;edge<4;edge++){for(int t=0;t<Quads;t++){Edge(edge,t,out int x0,out int y0);Edge(edge,t+1,out int x1,out int y1);var a=original.Vertices[y0*Side+x0];var b=original.Vertices[y1*Side+x1];connectionTemplateVertices[GridCount+edge*Quads+t]=new VirtualGeometryPackedVertex((a.Position+b.Position)*.5f,(a.Normal+b.Normal).normalized,(a.UV+b.UV)*.5f);}}
            }
            var templateVertices=connectionTemplateVertices;
            var all=new List<uint>();var clusters=new List<VirtualGeometryCluster>();var nodes=new List<VirtualGeometryHierarchyNode>();
            for(int leaf=0;leaf<leafCount;leaf++){
                var cluster=original.Clusters[leaf];cluster.FirstIndex=(uint)all.Count;cluster.IndexCount=(uint)leaves[leaf].Length;cluster.Parent=leafCount;cluster.ChildStart=(uint)leaf;clusters.Add(cluster);all.AddRange(leaves[leaf]);
                var node=original.Nodes[leaf];node.FirstCluster=(uint)leaf;nodes.Add(node);
            }
            // 粗密のclusterが同じ三角形を描くこの供給元では、階層metadataだけを分けてindex列を共有する。
            // 一般meshの異なる粗密三角形へこの規則を強制しない。
            var explicitIndices=all.ToArray();connectionTriangles.Add(pattern,explicitIndices);
            for(int leaf=0;leaf<leafCount;leaf++){var cluster=clusters[leaf];cluster.Parent=-1;cluster.ChildStart=leafCount;clusters.Add(cluster);}
            var root=original.Nodes[original.RootNodeIndices[0]];root.FirstCluster=leafCount;root.ClusterCount=leafCount;root.ChildCount=leafCount;nodes.Add(root);
            var links=new uint[leafCount];for(uint i=0;i<leafCount;i++){links[i]=i;}
            page=new VirtualGeometryPage(templateVertices,explicitIndices,clusters.ToArray(),nodes.ToArray(),links,new[]{(uint)leafCount},1,original.Bounds);connectionTopologies.Add(pattern,page);return page;
        }
        private sealed class SharedFrameState{
            internal PlanetCellFrame Frame;
        }
        public bool TrySharedFrame(in VirtualGeometryGeometryView frame,object previous,out object state,out L.Vector3 origin){
            state=null;origin=default;
            foreach(int protectedId in protectedGroups){
                if(groups[protectedId].Key.Level!=maximumLevel){continue;}
                if(!Prepare(protectedId,float.MaxValue*.5f)){return false;}
                var contact=groups[protectedId].Frame;
                if(previous is SharedFrameState held&&held.Frame.Key.Level>0&&L.Vector3.TrySubtract(in contact.Origin,in held.Frame.Origin,out var offset)&&offset.TryToFloat3(out Unity.Mathematics.float3 near)&&near.x*near.x+near.y*near.y+near.z*near.z<1){state=held;origin=held.Frame.Origin;return true;}
                state=new SharedFrameState{Frame=contact};origin=contact.Origin;return true;
            }
            if(!frame.Eye.X.TryToDouble(out double x)||!frame.Eye.Y.TryToDouble(out double y)||!frame.Eye.Z.TryToDouble(out double z)){return false;}
            double length=Math.Sqrt(x*x+y*y+z*z),altitude=length-radius;
            if(altitude<=heights.MaximumAbsoluteHeightMeters+30){double ground=heights.SampleHeightMeters(x/length,y/length,z/length,Quad(maximumLevel));if(!double.IsFinite(ground)){return false;}altitude-=ground;}
            if(previous is SharedFrameState prior){
                if(altitude>30&&prior.Frame.Key.Level==0){state=prior;origin=prior.Frame.Origin;return true;}
                double threshold=Math.Max(1,Math.Max(.01,altitude)*256);
                if(altitude<=30&&prior.Frame.Key.Level>0&&L.Vector3.TrySubtract(in frame.Eye,in prior.Frame.Origin,out var delta)&&delta.TryToFloat3(out Unity.Mathematics.float3 relative)&&relative.x*relative.x+relative.y*relative.y+relative.z*relative.z<threshold*threshold){state=prior;origin=prior.Frame.Origin;return true;}
            }
            PlanetCellKey key=altitude>30?PlanetCellKey.Root(0):PlanetCellLocator.KeyAt(x,y,z,maximumLevel);int id=IdFor(in key);
            if(!Prepare(id,float.MaxValue*.5f)){return false;}var selected=new SharedFrameState{Frame=groups[id].Frame};state=selected;origin=selected.Frame.Origin;return true;
        }
        public bool TrySharedPlacement(int group,in VirtualGeometryGeometryView frame,object sharedFrame,MaterialPropertyBlock properties,out Matrix4x4 objectToWorld){
            objectToWorld=default;if(!(sharedFrame is SharedFrameState shared)){return false;}
            var planet=(PlanetPlacementFrame)frame.PlacementState;
            if(!placement.Describe(in planet,in shared.Frame,out objectToWorld,out _,properties)||!L.Vector3.TrySubtract(groups[group].Frame.Origin,in shared.Frame.Origin,out var difference)||
                !difference.X.TryToDouble(out double x)||!difference.Y.TryToDouble(out double y)||!difference.Z.TryToDouble(out double z)){return false;}
            var high=new Vector3((float)x,(float)y,(float)z);var low=new Vector3((float)(x-high.x),(float)(y-high.y),(float)(z-high.z));
            properties.SetVector(SharedFrameOffsetHighId,high);properties.SetVector(SharedFrameOffsetLowId,low);properties.SetVector(MeshToMaterialId,new Vector4(-high.x,-high.y,-high.z,1));properties.SetVector(MeshToMaterialLowId,new Vector4(-low.x,-low.y,-low.z,0));return true;
        }

        /// <summary>公開済み接続三角形のうち、問い合わせ点を含むclusterだけを描画と同じfloat位置で照合する。</summary>
        public bool TrySamplePublishedHeight(VirtualGeometryGeometryRenderer renderer,Camera camera,in L.Vector3 point,int level,out double height){
            height=0;if(!point.X.TryToDouble(out double px)||!point.Y.TryToDouble(out double py)||!point.Z.TryToDouble(out double pz)){return false;}
            double length=Math.Sqrt(px*px+py*py+pz*pz);if(!(length>0)){return false;}double nx=px/length,ny=py/length,nz=pz/length;
            var key=PlanetCellLocator.KeyAt(nx,ny,nz,level);int id=IdFor(in key);
            if(!renderer.TryGetPublishedRegion(camera,id,out var region)){return false;}
            var frame=groups[id].Frame;var face=CubeSphere.Normal(key.Face);var u=CubeSphere.U(key.Face);var v=CubeSphere.V(key.Face);
            double normal=nx*face.x+ny*face.y+nz*face.z;if(!(normal>0)){return false;}
            double tu=(nx*u.x+ny*u.y+nz*u.z)/normal,tv=(nx*v.x+ny*v.y+nz*v.z)/normal;
            frame.TangentU.TryToDouble(out double originU);frame.TangentV.TryToDouble(out double originV);double angle=Math.PI*.5*Math.Pow(2,-level)/Quads;
            int ix=Math.Clamp((int)Math.Floor(Quads*.5+Math.Atan((tu-originU)/(1+tu*originU))/angle),0,Quads-1),iy=Math.Clamp((int)Math.Floor(Quads*.5+Math.Atan((tv-originV)/(1+tv*originV))/angle),0,Quads-1);
            var page=region.Topology;var root=page.Nodes[page.RootNodeIndices[0]];int cluster=(iy/8)*8+ix/8;
            uint rootStart=page.Clusters[root.FirstCluster].FirstIndex;var description=page.Clusters[root.FirstCluster+cluster];int first=(int)(description.FirstIndex-rootStart)/3;
            var ray=new PlanetDouble3(nx,ny,nz);
            for(int triangle=0;triangle<description.IndexCount/3;triangle++){
                if(!renderer.TryGetPublishedTriangle(camera,id,first+triangle,out var rendered)){return false;}
                var renderOrigin=rendered.Origin;
                if(!L.Vector3.TrySubtract(in renderOrigin,in point,out var offset)||!offset.X.TryToDouble(out double ox)||!offset.Y.TryToDouble(out double oy)||!offset.Z.TryToDouble(out double oz)){return false;}
                var delta=new PlanetDouble3(ox,oy,oz);
                PlanetDouble3 P(Vector3 p)=>new PlanetDouble3(p.x,p.y,p.z)+delta;
                if(Intersect(P(rendered.PositionA),P(rendered.PositionB),P(rendered.PositionC),ray,out double distance)){height=distance+(length-radius);return double.IsFinite(height);}
            }
            return false;
        }
        private static bool Intersect(PlanetDouble3 a,PlanetDouble3 b,PlanetDouble3 c,PlanetDouble3 direction,out double distance){
            distance=0;var ab=b-a;var ac=c-a;var n=PlanetDouble3.Cross(ab,ac);double denominator=PlanetDouble3.Dot(n,direction);
            if(Math.Abs(denominator)<1e-30){return false;}distance=PlanetDouble3.Dot(n,a)/denominator;var p=direction*distance-a;
            double d00=PlanetDouble3.Dot(ab,ab),d01=PlanetDouble3.Dot(ab,ac),d11=PlanetDouble3.Dot(ac,ac),d20=PlanetDouble3.Dot(p,ab),d21=PlanetDouble3.Dot(p,ac),det=d00*d11-d01*d01;
            if(!(det>0)){return false;}double u=(d11*d20-d01*d21)/det,v=(d00*d21-d01*d20)/det;return u>=-1e-5&&v>=-1e-5&&u+v<=1.00001;
        }
    }
}
