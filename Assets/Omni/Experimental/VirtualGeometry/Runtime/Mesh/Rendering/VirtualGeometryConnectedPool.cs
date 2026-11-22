using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using L=Omni.Logical;

namespace VirtualizedGeometry{
    /// <summary>
    /// Moon(汎用版)等の局所meshの内部位置は局所float、接続頂点だけは共有Logical正本から評価する。
    /// slotの解放は所有poolの全Camera完了sequenceに従う。main thread専用。
    /// </summary>
    internal sealed class VirtualGeometryConnectedPool:IDisposable{
        internal sealed class Entry{
            /// <summary>接続頂点(供給元の共有の入れ物を指す。写さない)。</summary>
            internal VirtualGeometrySharedVertexReference Shared;
            internal ref readonly VirtualGeometrySharedVertex Vertex=>ref Shared.Value;
            internal int Slot,Owners;internal long Retirement;
            /// <summary>どの登録(Binding)の組み立て中に数えたか。組み立て中に同じ頂点を二重に数えないための印(集合を作らずに済む)。</summary>
            internal long OwnerStamp;
        }
        internal sealed class Frame:IDisposable{
            private readonly VirtualGeometryConnectedPool owner;
            internal readonly L.Vector3 Origin;
            internal readonly GraphicsBuffer Positions;
            // 位置の語と、上げ待ちの頂点の一覧は、手放した Frame の物を使い回す(中心が動くたびに新しい Frame を作り、1 つ数 MB を確保していた。2026-11-21)。
            // 中身は全部の頂点を上げ直すまで使わない(上げる範囲は pending の頂点だけ)ので、前の値が残っていても描画には出ない。
            private uint[] words;
            private readonly List<Entry> pending;
            private int dirtyFirst=int.MaxValue,dirtyEnd;
            private readonly HashSet<int> uploaded=new HashSet<int>();
            private readonly long reservation;
            private bool retired;
            internal int LastUploadBytes{get;private set;}
            internal long CpuPositionWordBytes=>(long)words.Length*4;
            internal Frame(VirtualGeometryConnectedPool owner,in L.Vector3 origin,long reservation){
                this.owner=owner;Origin=origin;int length=checked(owner.capacity*3);
                this.reservation=reservation;
                words=owner.wordsPool.Count>0?owner.wordsPool.Pop():Array.Empty<uint>();
                pending=owner.pendingPool.Count>0?owner.pendingPool.Pop():new List<Entry>();pending.Clear();
                if(pending.Capacity<owner.entries.Count){pending.Capacity=owner.entries.Count;}
                try{Positions=new GraphicsBuffer(GraphicsBuffer.Target.Structured,length,4);foreach(var entry in owner.entries.Values){pending.Add(entry);}owner.frames.Add(this);}
                catch{Positions?.Dispose();VirtualGeometryGpuBudget.Release(reservation);throw;}
            }
            internal void Add(Entry entry){if(!retired){uploaded.Remove(entry.Slot);pending.Add(entry);}}
            internal bool Prepare(Lease lease,int byteBudget){
                LastUploadBytes=0;
                if(retired){return false;}
                int needed=0;foreach(var entry in pending){if(ReferenceEquals(owner.bySlot[entry.Slot],entry)){needed=Math.Max(needed,entry.Slot*3+3);}}
                if(needed>words.Length){Array.Resize(ref words,Math.Min(owner.capacity*3,Math.Max(needed,words.Length==0?256:words.Length*2)));}
                foreach(var entry in pending){
                    if(!ReferenceEquals(owner.bySlot[entry.Slot],entry)){continue;}
                    var absolute=entry.Vertex.Position;
                    if(!L.Vector3.TrySubtract(in absolute,in Origin,out var delta)||!delta.TryToFloat3(out Unity.Mathematics.float3 p)){throw new InvalidDataException("Canonical position is outside the shared frame.");}
                    int at=entry.Slot*3;words[at]=Word(p.x);words[at+1]=Word(p.y);words[at+2]=Word(p.z);
                    dirtyFirst=Math.Min(dirtyFirst,at);dirtyEnd=Math.Max(dirtyEnd,at+3);
                }
                pending.Clear();
                if(dirtyFirst<dirtyEnd){
                    if(byteBudget<12){return false;}
                    int count=Math.Min(dirtyEnd-dirtyFirst,byteBudget/12*3);Positions.SetData(words,dirtyFirst,dirtyFirst,count);dirtyFirst+=count;LastUploadBytes=count*4;
                    if(dirtyFirst<dirtyEnd){return false;}
                    dirtyFirst=int.MaxValue;dirtyEnd=0;uploaded.Clear();foreach(var entry in owner.entries.Values){uploaded.Add(entry.Slot);}
                }
                foreach(var binding in lease.Regions.Values){for(int i=0;i<binding.OwnedCount;i++){if(!uploaded.Contains(binding.Owned[i].Slot)){return false;}}}return true;
            }
            internal Vector3 Position(Entry entry){int at=entry.Slot*3;return new Vector3(Float(words[at]),Float(words[at+1]),Float(words[at+2]));}
            public void Dispose(){if(retired){return;}retired=true;owner.frames.Remove(this);owner.retiringFrames.Add((owner.submitted()+1,this));}
            internal void Release(){
                Positions.Dispose();VirtualGeometryGpuBudget.Release(reservation);
                // GPU が使い終わったので、CPU 側の配列と一覧を次の Frame へ渡す
                if(words.Length>0){owner.wordsPool.Push(words);words=Array.Empty<uint>();}
                pending.Clear();owner.pendingPool.Push(pending);
            }
        }
        /// <summary>
        /// 1 つの region の接続頂点の登録。region は公開後に変わらないので、同じ region を含む公開(別 Camera・次の cut)で共有する。
        /// 接続頂点(Entry)の持ち主はこの登録で、公開(Lease)は登録を参照するだけ。最後の公開が手放した時に頂点を手放す。
        /// 辞書は使わない(1 つの登録に最大 500 件ほど入り、辞書だと拡張の途中の配列も含めて 1 つの region あたり数百 KB を確保した)。
        /// </summary>
        internal sealed class Binding{
            internal VirtualGeometryConnectedRegion Region;
            /// <summary>Entries[k] は Connections[k] の接続頂点。LocalIndex は Connections[k].LocalIndex(重複なし)。公開の登録(Acquire)では Connections は Region.Connections そのもの。</summary>
            internal Entry[] Entries=Array.Empty<Entry>();
            internal VirtualGeometryVertexConnection[] Connections=Array.Empty<VirtualGeometryVertexConnection>();
            /// <summary>Entries / Connections の使っている件数(配列の長さ以下)。合成の登録は配列を使い回すので、長さではなくこの件数で読む。</summary>
            internal int Count;
            /// <summary>この登録が持つ接続頂点(重複なし)。<see cref="Apply"/> が作る合成の登録では空。配列は置き場から借りるので、長さではなく <see cref="OwnedCount"/> で読む。</summary>
            internal Entry[] Owned=Array.Empty<Entry>();
            internal int OwnedCount;
            /// <summary>この登録を参照している公開の数。</summary>
            internal int Leases;
            /// <summary><see cref="Apply"/> が反映した時の元の登録(同じ登録なら反映し直さない)。</summary>
            internal Binding Source;
            /// <summary>局所の頂点番号に結ばれた接続頂点(なければ null)。接続は多くても 500 件ほどで、呼ぶのは診断・当たり判定だけなので線形探索で足りる。</summary>
            internal Entry Find(int localIndex){for(int i=0;i<Count;i++){if(Connections[i].LocalIndex==localIndex){return Entries[i];}}return null;}
            /// <summary>合成の登録へ、作業用の並びの内容を写す。配列は足りるあいだ使い回す(反映のたびに作り直さない)。</summary>
            internal void Assign(List<Entry> entries,List<VirtualGeometryVertexConnection> connections){
                int count=entries.Count;
                if(Entries.Length<count){
                    int length=Math.Max(count,Entries.Length*2);ReturnArrays();
                    Entries=System.Buffers.ArrayPool<Entry>.Shared.Rent(length);Connections=System.Buffers.ArrayPool<VirtualGeometryVertexConnection>.Shared.Rent(length);
                }
                else{for(int i=count;i<Count;i++){Entries[i]=null;}}
                entries.CopyTo(Entries);connections.CopyTo(Connections);Count=count;
            }
            /// <summary>
            /// 借りた配列を置き場へ返す(誰もこの登録の中身を読まなくなった時だけ呼ぶ)。公開の登録は最後の公開が手放した時、合成の登録は外した時。
            /// 返した後は、同じ登録かどうかを比べる(参照の比較)ためにだけ残る。
            /// </summary>
            internal void ReturnArrays(){
                if(Entries.Length>0){System.Buffers.ArrayPool<Entry>.Shared.Return(Entries,true);}
                // 公開の登録の Connections は Region の物を指すので返さない(合成の登録だけが借りた配列を持つ)
                if(OwnsConnections&&Connections.Length>0){System.Buffers.ArrayPool<VirtualGeometryVertexConnection>.Shared.Return(Connections,true);}
                if(Owned.Length>0){System.Buffers.ArrayPool<Entry>.Shared.Return(Owned,true);}
                Entries=Array.Empty<Entry>();Owned=Array.Empty<Entry>();OwnedCount=0;Count=0;
                if(OwnsConnections){Connections=Array.Empty<VirtualGeometryVertexConnection>();}
            }
            /// <summary>Connections を置き場から借りたか(合成の登録)。公開の登録では Region の配列そのもの。</summary>
            internal bool OwnsConnections;
        }
        internal sealed class Lease:IDisposable{
            private VirtualGeometryConnectedPool owner;
            internal readonly long Generation;
            internal readonly Dictionary<int,Binding> Regions;
            internal readonly VirtualGeometryConnectedCut Cut;
            internal Lease(VirtualGeometryConnectedPool owner,VirtualGeometryConnectedCut cut,Dictionary<int,Binding> regions){this.owner=owner;Cut=cut;Regions=regions;Generation=++owner.generation;}
            public void Dispose(){
                var pool=owner;owner=null;if(pool==null){return;}
                foreach(var binding in Regions.Values){pool.Release(binding);}
                // 手放した公開の辞書は誰も読まない(描画器は手放す前に次の公開へ置き換える)ので、次の公開へ渡す
                Regions.Clear();pool.regionsPool.Push(Regions);
            }
        }
        private readonly int capacity,verticesPerSlot;
        private long generation;
        private readonly Func<long> submitted;
        private readonly Dictionary<(VirtualGeometrySharedVertexId,ulong),Entry> entries=new Dictionary<(VirtualGeometrySharedVertexId,ulong),Entry>();
        private readonly List<Entry> bySlot=new List<Entry>();
        private readonly List<int> free=new List<int>();
        private readonly List<Entry> retiring=new List<Entry>();
        private readonly HashSet<Frame> frames=new HashSet<Frame>();
        private readonly List<(long submission,Frame frame)> retiringFrames=new List<(long,Frame)>();
        private readonly Dictionary<object,VirtualGeometryGpuPage> pages=new Dictionary<object,VirtualGeometryGpuPage>();
        private readonly Dictionary<int,Binding> applied=new Dictionary<int,Binding>();
        /// <summary>どれかの公開が参照している region の登録。次の公開は同じ region をここから使い回す。</summary>
        private readonly Dictionary<VirtualGeometryConnectedRegion,Binding> live=new Dictionary<VirtualGeometryConnectedRegion,Binding>();
        // Acquire / Apply の毎回の一時入れ物(main thread 専用)。作り直さず使い回す。
        private readonly List<VirtualGeometryConnectedRegion> addedScratch=new List<VirtualGeometryConnectedRegion>();
        private readonly Dictionary<(VirtualGeometrySharedVertexId,ulong),VirtualGeometrySharedVertexReference> wantedScratch=new Dictionary<(VirtualGeometrySharedVertexId,ulong),VirtualGeometrySharedVertexReference>();
        private readonly List<Entry> ownedScratch=new List<Entry>();
        // 使い回す入れ物の置き場(main thread 専用): 公開ごとの辞書、手放した Frame の位置の語と上げ待ちの一覧
        private readonly Stack<Dictionary<int,Binding>> regionsPool=new Stack<Dictionary<int,Binding>>();
        private readonly Stack<uint[]> wordsPool=new Stack<uint[]>();
        private readonly Stack<List<Entry>> pendingPool=new Stack<List<Entry>>();
        private long ownerStamp;
        /// <summary>局所の頂点番号 → 合成中の並びの位置。使っていない間は全部 -1 に戻しておく。</summary>
        private readonly int[] mergeIndex;
        private readonly List<Entry> mergedEntries=new List<Entry>();
        private readonly List<VirtualGeometryVertexConnection> mergedConnections=new List<VirtualGeometryVertexConnection>();
        private readonly GraphicsBuffer attributes,bounds;
        internal readonly GraphicsBuffer LocalPositions;
        private readonly uint[] attributeScratch,positionScratch;
        private readonly int clustersPerMesh;
        internal int ResidentBoundaryVertices=>entries.Count;
        internal int TemplateCount=>pages.Count;
        internal long AllocatedCanonicalBytes=>(long)(frames.Count+retiringFrames.Count)*capacity*12;
        internal long AllocatedTemplateIndexBytes{get{long total=0;var unique=new HashSet<GraphicsBuffer>();foreach(var page in pages.Values){if(unique.Add(page.IndexBuffer)){total+=(long)page.IndexBuffer.count*page.IndexBuffer.stride;}}return total;}}
        internal double TemplateCreationCpuMilliseconds{get;private set;}
        internal long CpuArrayCapacityBytes{get{long bytes=(long)bySlot.Capacity*IntPtr.Size+(long)free.Capacity*4+(long)(attributeScratch.Length+positionScratch.Length)*4;foreach(var frame in frames){bytes+=frame.CpuPositionWordBytes;}foreach(var retired in retiringFrames){bytes+=retired.frame.CpuPositionWordBytes;}return bytes;}}
        internal VirtualGeometryConnectedPool(int slots,int verticesPerSlot,GraphicsBuffer attributes,GraphicsBuffer bounds,int clustersPerMesh,Func<long> submitted,int boundaryCapacity=262144){
            this.verticesPerSlot=verticesPerSlot;this.attributes=attributes;this.bounds=bounds;this.clustersPerMesh=clustersPerMesh;this.submitted=submitted;capacity=boundaryCapacity;
            LocalPositions=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(slots*verticesPerSlot*3),4);
            attributeScratch=new uint[verticesPerSlot*4];positionScratch=new uint[verticesPerSlot*3];
            mergeIndex=new int[verticesPerSlot];for(int i=0;i<mergeIndex.Length;i++){mergeIndex[i]=-1;}
        }
        private static uint Word(float value)=>unchecked((uint)BitConverter.SingleToInt32Bits(value));
        private static float Float(uint value)=>BitConverter.Int32BitsToSingle(unchecked((int)value));
        internal void Upload(int slot,int offset,VirtualGeometryPackedVertex[] payload,int sourceOffset,int count){
            // 頂点ごとに独立した詰め直しなので、多いときは区切って並行に行う(答えは同じ)。
            const int Chunk=1024;
            if(count>=Chunk*2){int chunks=(count+Chunk-1)/Chunk;System.Threading.Tasks.Parallel.For(0,chunks,k=>EncodeRange(slot,offset,payload,sourceOffset,k*Chunk,Math.Min(count,(k+1)*Chunk)));}
            else{EncodeRange(slot,offset,payload,sourceOffset,0,count);}
            attributes.SetData(attributeScratch,0,(slot*verticesPerSlot+offset)*4,count*4);LocalPositions.SetData(positionScratch,0,(slot*verticesPerSlot+offset)*3,count*3);
        }
        private void EncodeRange(int slot,int offset,VirtualGeometryPackedVertex[] payload,int sourceOffset,int first,int end){
            for(int i=first;i<end;i++){
                var vertex=payload[sourceOffset+i];int at=i*4;attributeScratch[at]=VirtualGeometryVertexCompression.EncodeNormal(vertex.Normal);attributeScratch[at+1]=Word(vertex.UV.x);attributeScratch[at+2]=Word(vertex.UV.y);attributeScratch[at+3]=(uint)(slot*verticesPerSlot+offset+i);
                int p=i*3;positionScratch[p]=Word(vertex.Position.x);positionScratch[p+1]=Word(vertex.Position.y);positionScratch[p+2]=Word(vertex.Position.z);
            }
        }
        internal VirtualGeometryGpuPage Page(object pattern,VirtualGeometryPage topology){
            if(pages.TryGetValue(pattern,out var page)){return page;}
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            page=VirtualGeometryGpuPage.LoadAnchored(topology,attributes,LocalPositions,bounds,clustersPerMesh);page.SupportsIndependentRefinement=true;pages.Add(pattern,page);
            TemplateCreationCpuMilliseconds+=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;return page;
        }
        /// <summary>
        /// cut を公開する。前の公開がまだ参照している region は登録を使い回し、新しい region の接続頂点だけを確かめて登録する
        /// (降下中の cut は毎フレーム数個しか変わらない。全 region を登録し直すと、600 region で 1 回 約 200 ms かかった)。
        /// 位置が食い違う頂点は例外、置き場が足りなければ null。どちらも pool を変えない。
        /// </summary>
        // 測定用(2026-11-22): Acquire の段階ごとの時間と、新しく登録した region・接続の数。
        private static readonly Unity.Profiling.ProfilerMarker ScanMarker=new Unity.Profiling.ProfilerMarker("VG.Acquire.Scan"),CheckMarker=new Unity.Profiling.ProfilerMarker("VG.Acquire.Check"),BindMarker=new Unity.Profiling.ProfilerMarker("VG.Acquire.Bind"),LeaseMarker=new Unity.Profiling.ProfilerMarker("VG.Acquire.Lease");
        internal static long AcquireCalls,AcquireRegions,AcquireAddedRegions,AcquireAddedConnections;
        internal Lease Acquire(VirtualGeometryConnectedCut cut){
            AcquireCalls++;AcquireRegions+=cut.Regions.Length;
            ScanMarker.Begin();
            var added=addedScratch;added.Clear();var wanted=wantedScratch;wanted.Clear();
            var cutRegions=cut.Regions;
            for(int r=0;r<cutRegions.Length;r++){
                var region=cutRegions[r];
                if(live.ContainsKey(region)){continue;}
                if(region.Topology.Vertices.Length!=verticesPerSlot){throw new InvalidDataException("Connected page does not match its source pool.");}
                added.Add(region);
                var regionConnections=region.Connections;
                for(int k=0;k<regionConnections.Length;k++){
                    var connection=regionConnections[k];
                    if(connection.LocalIndex<0||connection.LocalIndex>=verticesPerSlot){throw new InvalidDataException("Connected page does not match its source pool.");}
                    var shared=connection.SharedVertex;ref readonly var vertex=ref shared.Value;var key=(vertex.Id,vertex.Revision);
                    if(wanted.TryGetValue(key,out var other)&&!ReferenceEquals(other,shared)&&!VirtualGeometrySharedVertexPool.Same(in other.Value.Position,in vertex.Position)){throw new InvalidDataException("Conflicting canonical connection position.");}wanted[key]=shared;
                }
            }
            ScanMarker.End();CheckMarker.Begin();
            int needed=0;
            if(added.Count>0){
                // 使い回す region の頂点は生きている(entries にある)ので、新しい頂点との食い違いもここで分かる。
                foreach(var pair in wanted){
                    var requested=pair.Value;
                    if(entries.TryGetValue(pair.Key,out var entry)){if(!ReferenceEquals(entry.Shared,requested)&&!VirtualGeometrySharedVertexPool.Same(in entry.Vertex.Position,in requested.Value.Position)){throw new InvalidDataException("A live canonical connection cannot be overwritten.");}}
                    else{needed++;}
                }
            }
            CheckMarker.End();
            if(needed>free.Count+capacity-bySlot.Count){return null;}
            BindMarker.Begin();AcquireAddedRegions+=added.Count;
            for(int a=0;a<added.Count;a++){AcquireAddedConnections+=added[a].Connections.Length;
                var region=added[a];var connections=region.Connections;
                // 配列は置き場から借り、最後の公開が手放した時に返す(長さは Count・OwnedCount で読む)
                var bound=System.Buffers.ArrayPool<Entry>.Shared.Rent(Math.Max(1,connections.Length));var binding=new Binding{Region=region,Connections=connections,Entries=bound,Count=connections.Length};
                long stamp=++ownerStamp;var owned=ownedScratch;owned.Clear();
                for(int k=0;k<connections.Length;k++){
                    var connection=connections[k];
                    var key=(connection.Vertex.Id,connection.Vertex.Revision);
                    if(!entries.TryGetValue(key,out var entry)){
                        int slot;
                        if(free.Count>0){int last=free.Count-1;slot=free[last];free.RemoveAt(last);}else{slot=bySlot.Count;}
                        entry=new Entry{Shared=wanted[key],Slot=slot};entries.Add(key,entry);if(slot==bySlot.Count){bySlot.Add(entry);}else{bySlot[slot]=entry;}foreach(var frame in frames){frame.Add(entry);}
                    }
                    bound[k]=entry;
                    if(entry.OwnerStamp!=stamp){entry.OwnerStamp=stamp;entry.Owners++;owned.Add(entry);}
                }
                binding.Owned=System.Buffers.ArrayPool<Entry>.Shared.Rent(Math.Max(1,owned.Count));owned.CopyTo(binding.Owned);binding.OwnedCount=owned.Count;
                live.Add(region,binding);
            }
            BindMarker.End();
            using var leaseScope=LeaseMarker.Auto();
            // 公開ごとの辞書も、手放された公開の物を使い回す(Lease.Dispose が返す)
            var regions=regionsPool.Count>0?regionsPool.Pop():new Dictionary<int,Binding>(cutRegions.Length);regions.Clear();
            for(int r=0;r<cutRegions.Length;r++){var region=cutRegions[r];var binding=live[region];binding.Leases++;regions.Add(region.Group,binding);}
            return new Lease(this,cut,regions);
        }
        // 公開が登録を手放す。最後の公開なら登録を捨て、誰も持たなくなった頂点を GPU の完了後に解放する。
        private void Release(Binding binding){
            if(--binding.Leases>0){return;}
            live.Remove(binding.Region);
            for(int i=0;i<binding.OwnedCount;i++){var entry=binding.Owned[i];if(--entry.Owners==0){entry.Retirement=submitted()+1;retiring.Add(entry);}}
            binding.ReturnArrays();
        }
        internal Frame PrepareFrame(in L.Vector3 origin,Frame previous){
            if(previous!=null&&VirtualGeometrySharedVertexPool.Same(in previous.Origin,in origin)){return previous;}
            long bytes=(long)capacity*12;
            if(!VirtualGeometryGpuBudget.TryReserve(bytes,bytes,out long frameReservation)){return null;}
            return new Frame(this,in origin,frameReservation);
        }
        internal void Apply(Lease lease,Func<int,int> slot,Func<int,VirtualGeometryPackedVertex[]> cpuVertices){
            foreach(var pair in lease.Regions){
                int group=pair.Key;var binding=pair.Value;
                if(applied.TryGetValue(group,out var prior)&&ReferenceEquals(prior.Source,binding)){continue;}
                if(prior!=null&&ReferenceEquals(prior.Region,binding.Region)&&CoversSameEntries(prior,binding)){prior.Source=binding;continue;}
                int target=slot(group);var payload=cpuVertices(group);if(target<0||payload==null){throw new InvalidOperationException("A published connected page lost its resident mesh.");}
                // 頂点ごとに独立で書き込み先も別なので、多いときは並行に詰める(上空で反映が 1 フレーム約 5 ms。答えは 1 つずつ詰めたときと同じ)。
                const int Chunk=1024;
                if(verticesPerSlot>=Chunk*2){int chunks=(verticesPerSlot+Chunk-1)/Chunk;System.Threading.Tasks.Parallel.For(0,chunks,k=>EncodeAttributes(target,payload,k*Chunk,Math.Min(verticesPerSlot,(k+1)*Chunk)));}
                else{EncodeAttributes(target,payload,0,verticesPerSlot);}
                // 別Cameraや未完了drawが使う追加の辺頂点を、別patternの公開で消さない(前の反映のうち、まだ生きている頂点に今回の接続を重ねる)。
                var entriesNow=mergedEntries;var connectionsNow=mergedConnections;entriesNow.Clear();connectionsNow.Clear();
                try{
                    if(prior!=null){for(int k=0;k<prior.Count;k++){var item=prior.Entries[k];if(ReferenceEquals(bySlot[item.Slot],item)){MergeConnection(prior.Connections[k],item);}}}
                    for(int k=0;k<binding.Count;k++){MergeConnection(binding.Connections[k],binding.Entries[k]);}
                    for(int k=0;k<connectionsNow.Count;k++){
                        var connection=connectionsNow[k];int at=connection.LocalIndex*4;attributeScratch[at]=VirtualGeometryVertexCompression.EncodeNormal(connection.Normal);attributeScratch[at+1]=Word(connection.Uv.x);attributeScratch[at+2]=Word(connection.Uv.y);attributeScratch[at+3]=0x80000000u|(uint)entriesNow[k].Slot;
                    }
                    attributes.SetData(attributeScratch,0,target*verticesPerSlot*4,verticesPerSlot*4);
                    // 反映済みの合成登録は applied だけが持つので、前の物を同じ group へ上書きして配列を使い回す。
                    var merged=prior??new Binding{OwnsConnections=true};merged.Region=binding.Region;merged.Source=binding;merged.Assign(entriesNow,connectionsNow);applied[group]=merged;
                }finally{
                    for(int k=0;k<connectionsNow.Count;k++){mergeIndex[connectionsNow[k].LocalIndex]=-1;}
                }
            }
        }
        private void EncodeAttributes(int target,VirtualGeometryPackedVertex[] payload,int first,int end){
            for(int i=first;i<end;i++){
                var vertex=payload[i];int at=i*4;attributeScratch[at]=VirtualGeometryVertexCompression.EncodeNormal(vertex.Normal);attributeScratch[at+1]=Word(vertex.UV.x);attributeScratch[at+2]=Word(vertex.UV.y);attributeScratch[at+3]=(uint)(target*verticesPerSlot+i);
            }
        }
        // 局所の頂点番号が同じなら後から入れた接続で置き換え、新しい番号なら末尾へ足す(合成の並びは作業用の List)。
        private void MergeConnection(in VirtualGeometryVertexConnection connection,Entry entry){
            int at=mergeIndex[connection.LocalIndex];
            if(at<0){mergeIndex[connection.LocalIndex]=mergedEntries.Count;mergedEntries.Add(entry);mergedConnections.Add(connection);}
            else{mergedEntries[at]=entry;mergedConnections[at]=connection;}
        }
        // 前の反映が、今回の登録の接続を全て同じ頂点で含んでいるか(含んでいれば反映し直さない)。
        private bool CoversSameEntries(Binding prior,Binding binding){
            var priorConnections=prior.Connections;int priorCount=prior.Count;
            for(int k=0;k<priorCount;k++){mergeIndex[priorConnections[k].LocalIndex]=k;}
            try{
                var connections=binding.Connections;
                for(int k=0;k<binding.Count;k++){
                    int at=mergeIndex[connections[k].LocalIndex];
                    if(at<0||!ReferenceEquals(prior.Entries[at],binding.Entries[k])){return false;}
                }
                return true;
            }finally{
                for(int k=0;k<priorCount;k++){mergeIndex[priorConnections[k].LocalIndex]=-1;}
            }
        }
        internal void Invalidate(int group){if(applied.Remove(group,out var merged)){merged.ReturnArrays();}}
        internal bool Triangle(Lease lease,Frame frame,int group,int triangle,VirtualGeometryPackedVertex[] local,Vector3 high,Vector3 low,out VirtualGeometrySharedLocalTriangle value){
            value=default;if(lease==null||frame==null||local==null||!lease.Regions.TryGetValue(group,out var binding)||triangle<0||triangle>=binding.Region.TriangleIndices.Length/3){return false;}
            var indices=binding.Region.TriangleIndices;int at=triangle*3;uint a=indices[at],b=indices[at+1],c=indices[at+2];
            Vector3 Point(uint index){var canonical=binding.Find((int)index);if(canonical!=null){return frame.Position(canonical);}Vector3 p=local[index].Position;return new Vector3((p.x+low.x)+high.x,(p.y+low.y)+high.y,(p.z+low.z)+high.z);}
            var origin=frame.Origin;var canonicalTriangle=new VirtualGeometrySharedTriangle(lease.Generation,binding.Region.DetailLevel,a,b,c,origin,origin,origin);
            value=new VirtualGeometrySharedLocalTriangle(in canonicalTriangle,in origin,Point(a),Point(b),Point(c));return true;
        }
        internal void Collect(long completed){
            for(int i=retiring.Count-1;i>=0;i--){var entry=retiring[i];if(!ReferenceEquals(bySlot[entry.Slot],entry)||entry.Owners>0){retiring.RemoveAt(i);continue;}if(entry.Retirement>completed){continue;}entries.Remove((entry.Vertex.Id,entry.Vertex.Revision));bySlot[entry.Slot]=null;free.Add(entry.Slot);retiring.RemoveAt(i);}
            for(int i=retiringFrames.Count-1;i>=0;i--){var item=retiringFrames[i];if(item.submission>completed){continue;}item.frame.Release();retiringFrames.RemoveAt(i);}
        }
        public void Dispose(){
            foreach(var page in pages.Values){page.Dispose();}pages.Clear();
            foreach(var frame in frames){frame.Release();}frames.Clear();foreach(var item in retiringFrames){item.frame.Release();}retiringFrames.Clear();LocalPositions.Dispose();
        }
    }
}
