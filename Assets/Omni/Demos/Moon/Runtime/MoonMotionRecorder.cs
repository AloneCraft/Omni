using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Moon{
    /// <summary>
    /// Moon/Moon2 の実周回を観測する受入用 recorder。Main Camera の経路を変更せず、描画完了時の Logical 位置・姿勢と描画準備を同じ frame に記録する。
    /// Editor の MoonMigrationAcceptance が実行中だけ生成する。通常のデモには保存しない。
    /// </summary>
    [DefaultExecutionOrder(32000)]
    public sealed class MoonMotionRecorder:MonoBehaviour{
        private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        private static readonly FieldInfo GroundField=typeof(MoonOrbitTour).GetField("groundHeight",BindingFlags.NonPublic|BindingFlags.Instance);
        private static readonly FieldInfo SourceIdsField=typeof(VirtualGeometry.World.PlanetMeshGeometrySource).GetField("ids",BindingFlags.NonPublic|BindingFlags.Instance);
        private MoonOrbitTour tour;
        private MoonStreamingSetup setup;
        private Omni.Logical.Transform logical;
        private StreamWriter writer;
        private string output;
        private double started,nextCapture,lastFlush;
        private int captures;
        private bool observedEnd;
        private bool captureImages;
        private double endSeconds;
        private bool probeSurface;
        private Camera recordedCamera;
        private int lastRecordedFrame=-1;
        private double fixedDuration,readyStarted=-1;
        private readonly System.Collections.Generic.HashSet<VirtualGeometry.World.PlanetCellKey> selection=new System.Collections.Generic.HashSet<VirtualGeometry.World.PlanetCellKey>();
        public bool Complete{get;private set;}
        public string Failure{get;private set;}
        public int Frames{get;private set;}
        public int Captures=>this.captures;

        public void Configure(MoonOrbitTour route,MoonStreamingSetup streaming,string directory,bool capture=true,double end=0,bool surfaceProbe=false,double stationarySeconds=0){
            this.tour=route;this.setup=streaming;this.logical=route.GetComponent<Omni.Logical.Transform>();this.output=directory;
            this.captureImages=capture;
            this.endSeconds=end;this.probeSurface=surfaceProbe;
            this.fixedDuration=stationarySeconds;
            Directory.CreateDirectory(directory);Directory.CreateDirectory(Path.Combine(directory,"frames"));
            this.writer=new StreamWriter(Path.Combine(directory,"motion.csv"),false,new System.Text.UTF8Encoding(false),65536);
            this.writer.WriteLine("frame,realtime,delta,route,phase,altitude,latitude,longitude,ground,x,y,z,waiting,pace,targetLevel,deepestLevel,pending,selected,drawn,notReady,starved,capture,hudMeasureMs,generationMs,selectionMs,meshHeight,meshLevel,groundWait,pinned,qx,qy,qz,qw,logicalX,logicalY,logicalZ,geometryAllocationBytes,canonicalAllocationBytes,indexAllocationBytes,retainedCpuPayloadBytes,boundaryVertices,indexPatterns,resourceCreationCpuMs,indexCreationCpuMs,completeGroups,publishedGroups,connectionWaitReason,publicationMs,reusedPreparedBoundaryVertices");
            this.started=Time.realtimeSinceStartupAsDouble;this.nextCapture=this.started;this.lastFlush=this.started;
            this.recordedCamera=route.GetComponent<Camera>();RenderPipelineManager.endCameraRendering+=this.OnCameraRendered;
        }

        [Serializable] private sealed class BalanceChildObservation{
            public string key,state;public int id=-1;public bool exists,ready,vertices,prepared,framePrepared,pinned,everResident,protectedGroup,inComplete;
            public long lastRequested,priorityWindow;public int preparedFrame;public float priority,currentPriority,previousPriority;
        }
        [Serializable] private sealed class BalanceStatistics{
            public long requests,reRequests,deduplicated,misses,queueOverflow,evictions,cancellations,cpuBytes,gpuResidentBytes;
            public int queued,loading,uploading,resident,failed;public string lastError;
            public int queueObserved,queuePinned,minPriorityCount,maxPriorityCount;public float minPriority,maxPriority;
        }
        [Serializable] private sealed class BalanceObservation{
            public string run,status,reason,wait,coarseKey,completeHash,drawError;
            public int frame,completeCount,coarseId=-1,publishedCount;public long poolFrame;public double realtime;
            public bool poolFailed,completeChanged;public int[] completeIds;
            public BalanceChildObservation[] children;
            public BalanceStatistics statistics;
        }
        private StreamWriter balanceWriter;
        private double nextBalance;
        private string lastCompleteHash,lastWait;
        private VirtualGeometry.World.PlanetCellKey cachedCoarse;
        private bool hasCachedCoarse;
        private const BindingFlags InstanceFields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;

        // 受入用recorderだけが非公開状態を読み、page生成や要求は行わない。
        private void ObserveBalance(VirtualizedGeometry.VirtualGeometryGeometryRenderer renderer,VirtualGeometry.World.PlanetMeshGeometrySource source,Camera camera,double now){
            if(!this.probeSurface||now<this.nextBalance){return;}
            this.nextBalance=now+.5;
            BalanceObservation row=new BalanceObservation{run=Path.GetFileName(this.output.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)),frame=Time.frameCount,realtime=now-this.started,status="Unavailable"};
            try{
                if(this.balanceWriter==null){this.balanceWriter=new StreamWriter(Path.Combine(this.output,"balance-observation.jsonl"),false,new System.Text.UTF8Encoding(false),16384);}
                object pool=typeof(VirtualizedGeometry.VirtualGeometryGeometryRenderer).GetField("pool",InstanceFields)?.GetValue(renderer);
                var cameras=typeof(VirtualizedGeometry.VirtualGeometryGeometryRenderer).GetField("cameras",InstanceFields)?.GetValue(renderer) as System.Collections.IDictionary;
                if(pool==null||cameras==null||!cameras.Contains(camera)){throw new InvalidOperationException("pool or camera state unavailable");}
                object state=cameras[camera];
                var cut=state.GetType().GetField("Cut",InstanceFields)?.GetValue(state) as VirtualizedGeometry.VirtualGeometryGeometryCut;
                var ids=typeof(VirtualGeometry.World.PlanetMeshGeometrySource).GetField("ids",InstanceFields)?.GetValue(source) as System.Collections.IDictionary;
                var controller=pool.GetType().GetField("controller",InstanceFields)?.GetValue(pool);
                var cpu=pool.GetType().GetMethod("CpuVertices",InstanceFields);
                var getState=controller?.GetType().GetMethod("GetState",InstanceFields);
                if(cut==null||ids==null||controller==null||cpu==null||getState==null){throw new InvalidOperationException("cut, source IDs, controller or CPU vertices accessor unavailable");}
                var entries=controller.GetType().GetField("entries",InstanceFields)?.GetValue(controller) as Array;
                var queued=controller.GetType().GetField("queuedPages",InstanceFields)?.GetValue(controller) as System.Collections.Generic.IEnumerable<int>;
                var pinned=controller.GetType().GetField("pinned",InstanceFields)?.GetValue(controller) as bool[];
                var groups=typeof(VirtualGeometry.World.PlanetMeshGeometrySource).GetField("groups",InstanceFields)?.GetValue(source) as System.Collections.IList;
                var frameField=pool.GetType().GetField("frame",InstanceFields);
                if(entries==null||queued==null||pinned==null||groups==null||frameField==null||entries.Length==0){throw new InvalidOperationException("priority entries, queue, pinned, groups or pool frame unavailable");}
                row.poolFrame=(long)frameField.GetValue(pool);
                Type entryType=entries.GetValue(0).GetType();
                FieldInfo PriorityField(string name)=>entryType.GetField(name,InstanceFields)??throw new InvalidOperationException("entry field unavailable: "+name);
                var priority=PriorityField("Priority");var current=PriorityField("CurrentPriority");var previous=PriorityField("PreviousPriority");
                var requested=PriorityField("LastRequested");var window=PriorityField("PriorityWindow");
                if(cut.Complete.Count>source.CatalogCapacity){throw new InvalidOperationException("complete cut exceeds source catalog");}
                var sorted=new System.Collections.Generic.List<int>(cut.Complete);sorted.Sort();
                // ソートしたIDの4byteをlittle-endianでFNV-1aへ渡す。集合順序には依存しない。
                ulong hash=14695981039346656037UL;
                foreach(int id in sorted){uint value=(uint)id;for(int i=0;i<4;i++){hash=unchecked((hash^(byte)(value>>(8*i)))*1099511628211UL);}}
                row.completeHash=hash.ToString("x16",Invariant);row.completeCount=sorted.Count;
                row.completeChanged=row.completeHash!=this.lastCompleteHash;
                if(row.completeChanged){row.completeIds=sorted.ToArray();}
                row.publishedCount=renderer.PublishedGroupCount;row.wait=source.ConnectionWaitReason??"";row.drawError=renderer.DrawError;
                row.poolFailed=(bool)pool.GetType().GetProperty("Failed",InstanceFields).GetValue(pool);
                var stats=renderer.StreamingStatistics;if(stats==null){throw new InvalidOperationException("streaming statistics unavailable");}
                row.statistics=new BalanceStatistics{requests=stats.Requests,reRequests=stats.ReRequests,deduplicated=stats.Deduplicated,misses=stats.Misses,queueOverflow=stats.QueueOverflow,evictions=stats.Evictions,cancellations=stats.Cancellations,cpuBytes=stats.CpuBytes,gpuResidentBytes=stats.GpuResidentBytes,queued=stats.Queued,loading=stats.Loading,uploading=stats.Uploading,resident=stats.Resident,failed=stats.Failed,lastError=stats.LastError};
                // controllerの実queue集合だけを集計し、pinned混在数を別に残す。
                foreach(int id in queued){
                    if(id<0||id>=entries.Length||id>=pinned.Length){throw new InvalidOperationException("queued ID outside controller");}
                    float p=(float)priority.GetValue(entries.GetValue(id));var st=row.statistics;
                    if(st.queueObserved==0||p<st.minPriority){st.minPriority=p;st.minPriorityCount=1;}else if(p==st.minPriority){st.minPriorityCount++;}
                    if(st.queueObserved==0||p>st.maxPriority){st.maxPriority=p;st.maxPriorityCount=1;}else if(p==st.maxPriority){st.maxPriorityCount++;}
                    st.queueObserved++;if(pinned[id]){st.queuePinned++;}
                }
                const string prefix="balance-page:";
                if(row.wait.StartsWith(prefix,StringComparison.Ordinal)){
                    string target=row.wait.Substring(prefix.Length);
                    if(row.wait!=this.lastWait||!this.hasCachedCoarse){
                        this.hasCachedCoarse=false;
                        foreach(System.Collections.DictionaryEntry entry in ids){
                            var key=(VirtualGeometry.World.PlanetCellKey)entry.Key;
                            if(key.ToString()==target){this.cachedCoarse=key;this.hasCachedCoarse=true;break;}
                        }
                        this.lastWait=row.wait;
                    }
                    if(!this.hasCachedCoarse||!ids.Contains(this.cachedCoarse)){throw new InvalidOperationException("balance coarse key not found in existing source IDs: "+target);}
                    row.coarseKey=this.cachedCoarse.ToString();row.coarseId=(int)ids[this.cachedCoarse];
                    row.children=new BalanceChildObservation[4];
                    for(int i=0;i<4;i++){
                        var child=this.cachedCoarse.Child(i);var item=new BalanceChildObservation{key=child.ToString(),exists=ids.Contains(child)};
                        if(item.exists){
                            item.id=(int)ids[child];item.ready=renderer.IsReady(item.id);item.state=getState.Invoke(controller,new object[]{item.id}).ToString();item.vertices=cpu.Invoke(pool,new object[]{item.id})!=null;
                            if(item.id<0||item.id>=entries.Length||item.id>=groups.Count||item.id>=pinned.Length){throw new InvalidOperationException("child ID outside source/controller");}
                            object e=entries.GetValue(item.id),g=groups[item.id];Type groupType=g.GetType();
                            item.lastRequested=(long)requested.GetValue(e);item.priority=(float)priority.GetValue(e);item.currentPriority=(float)current.GetValue(e);item.previousPriority=(float)previous.GetValue(e);item.priorityWindow=(long)window.GetValue(e);item.pinned=pinned[item.id];
                            item.everResident=(bool)entryType.GetField("EverResident",InstanceFields).GetValue(e);item.inComplete=sorted.BinarySearch(item.id)>=0;
                            foreach(int protectedId in source.ProtectedGroups){if(protectedId==item.id){item.protectedGroup=true;break;}}
                            item.prepared=(bool)groupType.GetField("Prepared",InstanceFields).GetValue(g);item.preparedFrame=(int)groupType.GetField("PreparedFrame",InstanceFields).GetValue(g);item.framePrepared=(bool)groupType.GetField("FramePrepared",InstanceFields).GetValue(g);
                        }
                        row.children[i]=item;
                    }
                }else{this.lastWait=null;this.hasCachedCoarse=false;}
                row.status="Available";
                this.balanceWriter.WriteLine(JsonUtility.ToJson(row));this.balanceWriter.Flush();this.lastCompleteHash=row.completeHash;
            }catch(Exception error){
                row.status="Unavailable";row.reason=error.GetType().Name+": "+error.Message;
                try{this.balanceWriter?.WriteLine(JsonUtility.ToJson(row));this.balanceWriter?.Flush();}catch(Exception writeError){Debug.LogWarning("Moon balance observation unavailable: "+writeError.Message);}
                if(this.balanceWriter==null){Debug.LogWarning("Moon balance observation unavailable: "+row.reason);}
            }
        }

        private void LateUpdate(){
            if(this.writer!=null&&Time.realtimeSinceStartupAsDouble-this.started>900){this.Failure="The camera/tour did not complete within 900 seconds.";this.Complete=true;this.Close();}
        }

        private void OnCameraRendered(ScriptableRenderContext context,Camera camera){
            if(camera!=this.recordedCamera||this.lastRecordedFrame==Time.frameCount){return;}
            if(this.writer==null||this.tour==null||this.Complete){return;}
            this.lastRecordedFrame=Time.frameCount;
            try{
                double now=Time.realtimeSinceStartupAsDouble;
                var position=this.logical.LocalPosition;
                var rotation=this.logical.LocalRotation;
                var generic=this.setup.GetComponent<VirtualizedGeometry.VirtualGeometryGeometryRenderer>();
                if(this.probeSurface&&generic!=null&&generic.Source is VirtualGeometry.World.PlanetMeshGeometrySource probe){this.ObserveBalance(generic,probe,camera,now);}
                position.X.TryToDouble(out double x);position.Y.TryToDouble(out double y);position.Z.TryToDouble(out double z);
                double ground=GroundField!=null?(double)GroundField.GetValue(this.tour):double.NaN;
                var terrain=this.setup!=null?this.setup.Geometry:null;
                double meshHeight=double.NaN;int meshLevel=-1;
                if(this.probeSurface&&terrain!=null&&this.tour.AltitudeMeters<30){
                    double3 n=MoonTourMath.Direction(this.tour.LatitudeDegrees,this.tour.LongitudeDegrees);
                    Omni.Logical.Scalar.TryFromDouble(n.x*MoonDefinition.RadiusMeters,out var sx);
                    Omni.Logical.Scalar.TryFromDouble(n.y*MoonDefinition.RadiusMeters,out var sy);
                    Omni.Logical.Scalar.TryFromDouble(n.z*MoonDefinition.RadiusMeters,out var sz);
                    var surface=new Omni.Logical.Vector3(in sx,in sy,in sz);
                    var key=VirtualGeometry.World.PlanetCellLocator.KeyAt(n.x,n.y,n.z,Math.Min(62,terrain.MaximumLevel));
                    if(generic!=null&&generic.Source is VirtualGeometry.World.PlanetMeshGeometrySource publishedSource){
                        // 直下のセルは視錐台外でも公開cutへ含まれる。新しいIDや入力要求を作らず調べる。
                        var sourceIds=SourceIdsField?.GetValue(publishedSource) as System.Collections.IDictionary;
                        while(sourceIds!=null){
                            if(sourceIds.Contains(key)&&generic.TryGetPublishedRegion(camera,(int)sourceIds[key],out _)){meshLevel=key.Level;break;}
                            if(key.Level==0){break;}key=key.Parent();
                        }
                    }else{
                        this.selection.Clear();foreach(var selected in terrain.SelectedForCamera(camera)){this.selection.Add(selected);}
                        while(true){if(this.selection.Contains(key)){meshLevel=key.Level;break;}if(key.Level==0){break;}key=key.Parent();}
                    }
                    if(meshLevel>=0&&!terrain.TrySampleMeshHeight(in surface,meshLevel,false,out meshHeight)){meshHeight=double.NaN;}
                }
                // 低空の連続区間は10Hz、それ以外は1Hz。画像は実Game Viewのframe終端で保存される。
                string capture="";
                if(this.captureImages&&now>=this.nextCapture){
                    capture="frame-"+this.captures.ToString("D6",Invariant)+".png";
                    ScreenCapture.CaptureScreenshot(Path.Combine(this.output,"frames",capture));this.captures++;
                    this.nextCapture=now+(this.tour.AltitudeMeters<=30?0.1:1.0);
                }
                this.writer.WriteLine(string.Join(",",Time.frameCount.ToString(Invariant),(now-this.started).ToString("R",Invariant),
                    Time.unscaledDeltaTime.ToString("R",Invariant),this.tour.Elapsed.ToString("R",Invariant),this.tour.PhaseName,
                    this.tour.AltitudeMeters.ToString("R",Invariant),this.tour.LatitudeDegrees.ToString("R",Invariant),this.tour.LongitudeDegrees.ToString("R",Invariant),
                    ground.ToString("R",Invariant),x.ToString("R",Invariant),y.ToString("R",Invariant),z.ToString("R",Invariant),
                    this.tour.WaitingForTerrain?"1":"0",this.tour.LastPaceRate.ToString("R",Invariant),this.tour.LastTargetLevel.ToString(Invariant),
                    (terrain?.DeepestSelectedLevel??-1).ToString(Invariant),(terrain?.PendingGeneration??0).ToString(Invariant),
                    (terrain?.SelectedCount??0).ToString(Invariant),(terrain?.LastDrawnCells??0).ToString(Invariant),
                    (terrain?.LastNotReadyCells??0).ToString(Invariant),(terrain?.StarvedRequests??0).ToString(Invariant),capture,
                    (this.tour.LastViewMeasurementFrame==Time.frameCount?this.tour.LastViewMeasurementMilliseconds:0).ToString("R",Invariant),
                    (terrain?.LastFrameBuildMilliseconds??0).ToString("R",Invariant),(terrain?.LastSelectMilliseconds??0).ToString("R",Invariant),
                    meshHeight.ToString("R",Invariant),meshLevel.ToString(Invariant),this.tour.GroundWaitReason.Replace(',','/'),(terrain?.PinnedCells??0).ToString(Invariant),
                    rotation.X.ToString(),rotation.Y.ToString(),rotation.Z.ToString(),rotation.W.ToString(),position.X.ToString(),position.Y.ToString(),position.Z.ToString(),
                    (generic?.AllocatedGeometryBytes??-1).ToString(Invariant),(generic?.AllocatedCanonicalPositionBytes??-1).ToString(Invariant),
                    (generic?.AllocatedTemplateIndexBytes??-1).ToString(Invariant),(generic?.RetainedCpuGeometryBytes??-1).ToString(Invariant),
                    (generic?.SharedBoundaryVertexCount??-1).ToString(Invariant),(generic?.ResidentIndexPatterns??-1).ToString(Invariant),
                    (generic?.ResourceCreationCpuMilliseconds??float.NaN).ToString("R",Invariant),(generic?.TemplateCreationCpuMilliseconds??double.NaN).ToString("R",Invariant),
                    (generic?.CompleteGroupCount??-1).ToString(Invariant),(generic?.PublishedGroupCount??-1).ToString(Invariant),
                    (generic?.Source is VirtualGeometry.World.PlanetMeshGeometrySource producer?producer.ConnectionWaitReason:"")?.Replace(',','/'),
                    (generic?.LastPublicationMilliseconds??float.NaN).ToString("R",Invariant),
                    (generic?.Source is VirtualGeometry.World.PlanetMeshGeometrySource boundaryProducer?boundaryProducer.ReusedPreparedBoundaryVertices:-1).ToString(Invariant)));
                this.Frames++;
                if(this.fixedDuration>0&&!this.tour.WaitingForTerrain&&terrain!=null&&terrain.LastDrawnCells>0){
                    if(this.readyStarted<0){this.readyStarted=now;}
                    if(now-this.readyStarted>=this.fixedDuration){this.Complete=true;this.Close();return;}
                }
                if(now-this.lastFlush>=1){this.writer.Flush();this.lastFlush=now;}
                if(this.tour.Elapsed>=MoonOrbitTour.Duration-0.05){this.observedEnd=true;}
                if(this.observedEnd&&this.tour.Elapsed<1){this.Complete=true;this.Close();}
                if(this.endSeconds>0&&this.tour.Elapsed>=this.endSeconds){this.Complete=true;this.Close();}
                if(now-this.started>900){this.Failure="The tour did not complete within 900 seconds.";this.Complete=true;this.Close();}
            }catch(Exception error){this.Failure=error.ToString();this.Complete=true;this.Close();}
        }

        private void Close(){RenderPipelineManager.endCameraRendering-=this.OnCameraRendered;this.writer?.Dispose();this.writer=null;this.balanceWriter?.Dispose();this.balanceWriter=null;}
        private void OnDestroy(){this.Close();}
    }
}
