using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using L=Omni.Logical;

namespace VirtualizedGeometry{
    /// <summary>
    /// Moon2等の局所meshの内部位置は局所float、接続頂点だけは共有Logical正本から評価する。
    /// slotの解放は所有poolの全Camera完了sequenceに従う。main thread専用。
    /// </summary>
    internal sealed class VirtualGeometryConnectedPool:IDisposable{
        internal sealed class Entry{
            internal VirtualGeometrySharedVertex Vertex;internal int Slot,Owners;internal long Retirement;
        }
        internal sealed class Frame:IDisposable{
            private readonly VirtualGeometryConnectedPool owner;
            internal readonly L.Vector3 Origin;
            internal readonly GraphicsBuffer Positions;
            private uint[] words=Array.Empty<uint>();
            private readonly List<Entry> pending=new List<Entry>();
            private int dirtyFirst=int.MaxValue,dirtyEnd;
            private readonly HashSet<int> uploaded=new HashSet<int>();
            private readonly long reservation;
            private bool retired;
            internal int LastUploadBytes{get;private set;}
            internal long CpuPositionWordBytes=>(long)words.Length*4;
            internal Frame(VirtualGeometryConnectedPool owner,in L.Vector3 origin,long reservation){
                this.owner=owner;Origin=origin;int length=checked(owner.capacity*3);
                this.reservation=reservation;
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
                foreach(var entry in lease.owned){if(!uploaded.Contains(entry.Slot)){return false;}}return true;
            }
            internal Vector3 Position(Entry entry){int at=entry.Slot*3;return new Vector3(Float(words[at]),Float(words[at+1]),Float(words[at+2]));}
            public void Dispose(){if(retired){return;}retired=true;owner.frames.Remove(this);owner.retiringFrames.Add((owner.submitted()+1,this));}
            internal void Release(){Positions.Dispose();VirtualGeometryGpuBudget.Release(reservation);}
        }
        internal sealed class Binding{
            internal VirtualGeometryConnectedRegion Region;
            internal readonly Dictionary<int,Entry> Connections=new Dictionary<int,Entry>();
            internal readonly Dictionary<int,VirtualGeometryVertexConnection> Overrides=new Dictionary<int,VirtualGeometryVertexConnection>();
        }
        internal sealed class Lease:IDisposable{
            private VirtualGeometryConnectedPool owner;
            internal readonly Entry[] owned;
            internal readonly long Generation;
            internal readonly Dictionary<int,Binding> Regions;
            internal readonly VirtualGeometryConnectedCut Cut;
            internal Lease(VirtualGeometryConnectedPool owner,VirtualGeometryConnectedCut cut,Entry[] owned,Dictionary<int,Binding> regions){this.owner=owner;Cut=cut;this.owned=owned;Regions=regions;Generation=++owner.generation;}
            public void Dispose(){var pool=owner;owner=null;if(pool==null){return;}foreach(var entry in owned){if(--entry.Owners==0){entry.Retirement=pool.submitted()+1;pool.retiring.Add(entry);}}}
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
        }
        private static uint Word(float value)=>unchecked((uint)BitConverter.SingleToInt32Bits(value));
        private static float Float(uint value)=>BitConverter.Int32BitsToSingle(unchecked((int)value));
        internal void Upload(int slot,int offset,VirtualGeometryPackedVertex[] payload,int sourceOffset,int count){
            for(int i=0;i<count;i++){
                var vertex=payload[sourceOffset+i];int at=i*4;attributeScratch[at]=VirtualGeometryVertexCompression.EncodeNormal(vertex.Normal);attributeScratch[at+1]=Word(vertex.UV.x);attributeScratch[at+2]=Word(vertex.UV.y);attributeScratch[at+3]=(uint)(slot*verticesPerSlot+offset+i);
                int p=i*3;positionScratch[p]=Word(vertex.Position.x);positionScratch[p+1]=Word(vertex.Position.y);positionScratch[p+2]=Word(vertex.Position.z);
            }
            attributes.SetData(attributeScratch,0,(slot*verticesPerSlot+offset)*4,count*4);LocalPositions.SetData(positionScratch,0,(slot*verticesPerSlot+offset)*3,count*3);
        }
        internal VirtualGeometryGpuPage Page(object pattern,VirtualGeometryPage topology){
            if(pages.TryGetValue(pattern,out var page)){return page;}
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            page=VirtualGeometryGpuPage.LoadAnchored(topology,attributes,LocalPositions,bounds,clustersPerMesh);page.AssetBuilderVersion=VirtualGeometryMeshAsset.IndependentCutBuilderVersion;pages.Add(pattern,page);
            TemplateCreationCpuMilliseconds+=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;return page;
        }
        internal Lease Acquire(VirtualGeometryConnectedCut cut){
            var wanted=new Dictionary<(VirtualGeometrySharedVertexId,ulong),VirtualGeometrySharedVertex>();int needed=0;
            foreach(var region in cut.Regions){
                if(region.Topology.Vertices.Length!=verticesPerSlot){throw new InvalidDataException("Connected page does not match its source pool.");}
                foreach(var connection in region.Connections){
                if(connection.LocalIndex<0||connection.LocalIndex>=verticesPerSlot){throw new InvalidDataException("Connected page does not match its source pool.");}
                var vertex=connection.Vertex;var key=(vertex.Id,vertex.Revision);
                if(wanted.TryGetValue(key,out var other)&&!VirtualGeometrySharedVertexPool.Same(in other.Position,in vertex.Position)){throw new InvalidDataException("Conflicting canonical connection position.");}wanted[key]=vertex;
            }}
            foreach(var pair in wanted){
                var requested=pair.Value;
                if(entries.TryGetValue(pair.Key,out var entry)){if(!VirtualGeometrySharedVertexPool.Same(in entry.Vertex.Position,in requested.Position)){throw new InvalidDataException("A live canonical connection cannot be overwritten.");}}
                else{needed++;}
            }
            if(needed>free.Count+capacity-bySlot.Count){return null;}
            var owned=new Entry[wanted.Count];int next=0;
            foreach(var pair in wanted){
                if(!entries.TryGetValue(pair.Key,out var entry)){
                    int slot;
                    if(free.Count>0){int last=free.Count-1;slot=free[last];free.RemoveAt(last);}else{slot=bySlot.Count;}
                    entry=new Entry{Vertex=pair.Value,Slot=slot};entries.Add(pair.Key,entry);if(slot==bySlot.Count){bySlot.Add(entry);}else{bySlot[slot]=entry;}foreach(var frame in frames){frame.Add(entry);}
                }
                entry.Owners++;owned[next++]=entry;
            }
            var regions=new Dictionary<int,Binding>();
            foreach(var region in cut.Regions){var binding=new Binding{Region=region};foreach(var vertex in region.Connections){binding.Connections.Add(vertex.LocalIndex,entries[(vertex.Vertex.Id,vertex.Vertex.Revision)]);binding.Overrides.Add(vertex.LocalIndex,vertex);}regions.Add(region.Group,binding);}
            return new Lease(this,cut,owned,regions);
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
                if(applied.TryGetValue(group,out var prior)&&ReferenceEquals(prior.Region,binding.Region)){
                    bool same=true;foreach(var connection in binding.Connections){if(!prior.Connections.TryGetValue(connection.Key,out var old)||!ReferenceEquals(old,connection.Value)){same=false;break;}}if(same){continue;}
                }
                int target=slot(group);var payload=cpuVertices(group);if(target<0||payload==null){throw new InvalidOperationException("A published connected page lost its resident mesh.");}
                for(int i=0;i<verticesPerSlot;i++){
                    var vertex=payload[i];int at=i*4;attributeScratch[at]=VirtualGeometryVertexCompression.EncodeNormal(vertex.Normal);attributeScratch[at+1]=Word(vertex.UV.x);attributeScratch[at+2]=Word(vertex.UV.y);attributeScratch[at+3]=(uint)(target*verticesPerSlot+i);
                }
                // 別Cameraや未完了drawが使う追加の辺頂点を、別patternの公開で消さない。
                var merged=new Binding{Region=binding.Region};
                if(prior!=null){foreach(var item in prior.Connections){if(ReferenceEquals(bySlot[item.Value.Slot],item.Value)){merged.Connections[item.Key]=item.Value;merged.Overrides[item.Key]=prior.Overrides[item.Key];}}}
                foreach(var item in binding.Connections){merged.Connections[item.Key]=item.Value;merged.Overrides[item.Key]=binding.Overrides[item.Key];}
                foreach(var pairOverride in merged.Overrides){
                    var connection=pairOverride.Value;int at=connection.LocalIndex*4;attributeScratch[at]=VirtualGeometryVertexCompression.EncodeNormal(connection.Normal);attributeScratch[at+1]=Word(connection.Uv.x);attributeScratch[at+2]=Word(connection.Uv.y);attributeScratch[at+3]=0x80000000u|(uint)merged.Connections[connection.LocalIndex].Slot;
                }
                attributes.SetData(attributeScratch,0,target*verticesPerSlot*4,verticesPerSlot*4);applied[group]=merged;
            }
        }
        internal void Invalidate(int group){applied.Remove(group);}
        internal bool Triangle(Lease lease,Frame frame,int group,int triangle,VirtualGeometryPackedVertex[] local,Vector3 high,Vector3 low,out VirtualGeometrySharedLocalTriangle value){
            value=default;if(lease==null||frame==null||local==null||!lease.Regions.TryGetValue(group,out var binding)||triangle<0||triangle>=binding.Region.TriangleIndices.Length/3){return false;}
            var indices=binding.Region.TriangleIndices;int at=triangle*3;uint a=indices[at],b=indices[at+1],c=indices[at+2];
            Vector3 Point(uint index){if(binding.Connections.TryGetValue((int)index,out var canonical)){return frame.Position(canonical);}Vector3 p=local[index].Position;return new Vector3((p.x+low.x)+high.x,(p.y+low.y)+high.y,(p.z+low.z)+high.z);}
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
