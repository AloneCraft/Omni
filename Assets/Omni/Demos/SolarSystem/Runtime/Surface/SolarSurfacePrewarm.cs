using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Omni.Streaming;
using Omni.SolarSystem.Ephemeris;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.SolarSystem.Surface{
    public readonly struct SolarPrewarmEvent{
        public readonly string Kind;public readonly SolarBody Body;public readonly long Ticks;
        public SolarPrewarmEvent(string kind,SolarBody body){this.Kind=kind;this.Body=body;this.Ticks=Stopwatch.GetTimestamp();}
    }
    public enum SolarPrewarmState{Idle,Preparing,Ready,HandoffRequested,Transferred,Cancelled,Failed}
    public enum SolarPrewarmTake{Unavailable,Pending,Transferred,Failed}
    public sealed class SolarPreparedSurface:IDisposable{
        public SolarSurfaceStreaming Streaming;public IPlanetHeightProvider Heights;public PreloadHandle Interest;
        public void Dispose(){this.Interest?.Dispose();this.Interest=null;this.Streaming?.Dispose();this.Streaming=null;this.Heights=null;}
    }
    /// <summary>Hostはworkerか引継ぎ先の一方だけが所有する。main threadからは完了Taskだけを回収する。</summary>
    public sealed class SolarSurfacePrewarm{
        private sealed class Job{
            public SolarSurfaceLoadConfiguration Config;public byte[] Earth;public ISolarEarthHeightFactory EarthFactory;public volatile bool Cancel,Take,Ready;
            public StreamKey[] Keys,ReadyKeys;public Task<SolarPreparedSurface> Task;
            public readonly System.Collections.Concurrent.ConcurrentQueue<SolarPrewarmEvent> Events=new System.Collections.Concurrent.ConcurrentQueue<SolarPrewarmEvent>();
            public void Event(string kind)=>this.Events.Enqueue(new SolarPrewarmEvent(kind,this.Config.Definition.Body));
        }
        private Job job;private SolarSurfaceLoadConfiguration pending;private byte[] pendingEarth;private Double3? pendingDirection;
        private readonly Func<SolarSurfaceLoadConfiguration,SolarSurfaceStreaming> factory;
        public SolarSurfacePrewarm(Func<SolarSurfaceLoadConfiguration,SolarSurfaceStreaming> factory=null){this.factory=factory??SolarSurfaceStreaming.CreateLocal;}
        public SolarPrewarmState State{get;private set;}
        public string Failure{get;private set;}
        public long RequestedAtTicks{get;private set;}public long WorkerStartedAtTicks{get;private set;}public long ReadyAtTicks{get;private set;}public long TransferredAtTicks{get;private set;}
        public Action<string,long> Trace;
        public readonly System.Collections.Concurrent.ConcurrentQueue<SolarPrewarmEvent> Events=new System.Collections.Concurrent.ConcurrentQueue<SolarPrewarmEvent>();
        private void Event(string name){while(this.Events.Count>1024)this.Events.TryDequeue(out _);this.Trace?.Invoke(name,Stopwatch.GetTimestamp());}
        /// <summary>地球の高さを GEBCO08 の格子の代わりに作る供給元(任意)。別スレッドから呼ぶ。</summary>
        public ISolarEarthHeightFactory EarthFactory{get;set;}
        public void Request(SolarSurfaceLoadConfiguration config,byte[] earth=null){
            if(config==null){this.Cancel();return;}
            if(this.job!=null&&!this.job.Cancel&&this.job.Config.Identity==config.Identity)return;
            this.pending=config;this.pendingEarth=earth;this.pendingDirection=null;if(this.job!=null)this.job.Cancel=true;
            this.RequestedAtTicks=Stopwatch.GetTimestamp();this.Events.Enqueue(new SolarPrewarmEvent("requested",config.Definition.Body));this.Event("requested");this.Poll();
        }
        public void SetArrivalDirection(Double3 direction){
            if(this.pending!=null){this.pendingDirection=direction;return;}
            if(this.job==null||this.job.Cancel)return;
            Volatile.Write(ref this.job.Keys,BuildKeys(this.job.Config.Definition,direction));
            this.State=SolarPrewarmState.Preparing;
        }
        public void Poll(){
            if(this.job!=null)this.Drain(this.job);
            if(this.job!=null&&this.job.Cancel&&this.job.Task.IsCompleted){
                this.Drain(this.job);
                try{this.job.Task.GetAwaiter().GetResult()?.Dispose();}catch(Exception e){this.Failure=e.GetBaseException().Message;}
                this.job=null;this.State=SolarPrewarmState.Cancelled;this.Event("cancelled");
            }
            if(this.job==null&&this.pending!=null){
                var next=new Job{Config=this.pending,Earth=this.pendingEarth,EarthFactory=this.EarthFactory,Keys=BuildKeys(this.pending.Definition,this.pendingDirection)};
                this.pending=null;this.pendingEarth=null;this.pendingDirection=null;this.job=next;this.State=SolarPrewarmState.Preparing;this.Failure=null;
                this.WorkerStartedAtTicks=Stopwatch.GetTimestamp();this.Event("worker-started");next.Task=Task.Run(()=>Run(next,this.factory));
            }
            if(this.job!=null&&this.job.Ready&&(this.job.Config.Definition.LocalTerrain||ReferenceEquals(Volatile.Read(ref this.job.Keys),Volatile.Read(ref this.job.ReadyKeys)))&&this.State==SolarPrewarmState.Preparing){this.State=SolarPrewarmState.Ready;this.ReadyAtTicks=Stopwatch.GetTimestamp();this.Event("ready");}
        }
        private void Drain(Job current){while(current.Events.TryDequeue(out var item))this.Events.Enqueue(item);while(this.Events.Count>1024)this.Events.TryDequeue(out _);}
        public SolarPrewarmTake TryTake(SolarSurfaceLoadConfiguration config,out SolarPreparedSurface result){
            result=null;this.Poll();if(this.job==null||this.job.Cancel||this.job.Config.Identity!=config.Identity)return SolarPrewarmTake.Unavailable;
            if(!this.job.Take)this.Events.Enqueue(new SolarPrewarmEvent("handoff-requested",config.Definition.Body));
            this.job.Take=true;this.State=SolarPrewarmState.HandoffRequested;
            if(!this.job.Task.IsCompleted)return SolarPrewarmTake.Pending;
            this.Drain(this.job);
            try{result=this.job.Task.GetAwaiter().GetResult();}
            catch(Exception e){this.Failure=e.GetBaseException().Message;this.State=SolarPrewarmState.Failed;this.job=null;this.Event("failed");return SolarPrewarmTake.Failed;}
            this.job=null;
            if(result==null){this.State=SolarPrewarmState.Cancelled;return SolarPrewarmTake.Unavailable;}
            result.Streaming?.Promote(config);this.State=SolarPrewarmState.Transferred;this.TransferredAtTicks=Stopwatch.GetTimestamp();this.Events.Enqueue(new SolarPrewarmEvent("transferred",config.Definition.Body));this.Event("transferred");return SolarPrewarmTake.Transferred;
        }
        public void Cancel(){this.pending=null;this.pendingEarth=null;if(this.job!=null)this.job.Cancel=true;this.Poll();}
        private static async Task<SolarPreparedSurface> Run(Job job,Func<SolarSurfaceLoadConfiguration,SolarSurfaceStreaming> factory){
            var result=new SolarPreparedSurface();
            StreamingHost tracedHost=null;Action<TransferInfo> fetchTrace=null;
            try{
                job.Event("worker-started");
                var d=job.Config.Definition;
                if(d.LocalTerrain){
                    // デモ共通の地球の高さ(アルプスの実在の標高と浸食)。作れなければ(null)GEBCO08 の格子へ戻る。
                    var shared=d.Body==SolarBody.Earth&&job.EarthFactory!=null?job.EarthFactory.Create(d.ReferenceRadiusMeters,()=>job.Cancel):null;
                    if(job.Cancel)return null;
                    if(shared!=null){
                        result.Heights=shared;job.Earth=null;
                    }else if(d.Body==SolarBody.Earth){
                        if(job.Earth==null||job.Earth.Length!=2880*1440*4)throw new InvalidOperationException("Earth height grid size mismatch");
                        var heights=new float[2880*1440];Buffer.BlockCopy(job.Earth,0,heights,0,job.Earth.Length);job.Earth=null;
                        for(int i=0;i<heights.Length;i++){if((i&4095)==0&&job.Cancel)return null;heights[i]=Math.Max(0,heights[i]);}
                        result.Heights=new PlanetEquirectangularHeightProvider(heights,2880,1440,d.ReferenceRadiusMeters);
                    }else result.Heights=new PlanetAmplifiedHeightProvider(new SolarLevelHeight(),d.ReferenceRadiusMeters,200000,1800,.87,.1,d.Body==SolarBody.Venus?20261025u:d.DetailSeed);
                    job.Ready=true;job.Event("decoded-ready");
                    while(!job.Cancel&&!job.Take)await Task.Delay(10).ConfigureAwait(false);
                }else{
                    result.Streaming=factory(job.Config);StreamKey[] previous=null;bool fetched=false,decoded=false;
                    tracedHost=result.Streaming.Host;fetchTrace=_=>{if(!fetched){fetched=true;job.Event("first-fetch-completed");}};tracedHost.TransferFinished+=fetchTrace;
                    while(!job.Cancel){
                        var keys=Volatile.Read(ref job.Keys);
                        if(!ReferenceEquals(previous,keys)){result.Interest?.Dispose();result.Interest=result.Streaming.Host.Preload(keys,1);previous=keys;job.Ready=false;}
                        result.Streaming.Host.Tick(new FrameBudget(3,4));
                        bool? valid=result.Streaming.ValidateHeights(d,out string reason);if(valid==false)throw new InvalidOperationException(reason);
                        if(result.Interest.HasFailures)throw new InvalidOperationException("Prewarm payload unavailable");
                        if(!decoded&&result.Streaming.Host.GetStats().DecodedBytes>0){decoded=true;job.Event("first-decoded");}
                        bool ready=valid==true&&result.Interest.IsComplete;
                        if(ready&&!job.Ready){Volatile.Write(ref job.ReadyKeys,keys);job.Event("decoded-ready");}job.Ready=ready;
                        if(job.Take)break;
                        await Task.Delay(10).ConfigureAwait(false);
                    }
                }
                if(job.Cancel){result.Dispose();job.Event("cancelled-released");return null;}return result;
            }catch{result.Dispose();job.Event("failed-released");throw;}
            finally{if(tracedHost!=null)tracedHost.TransferFinished-=fetchTrace;}
        }
        /// <summary>root→中心/祖先→3x3近傍の順。方向は面の外へ延長して再投影し、面境界も含める。</summary>
        public static StreamKey[] BuildKeys(SolarSurfaceDefinition d,Double3? direction){
            var keys=new List<StreamKey>();var seen=new HashSet<StreamKey>();long bytes=0;
            Action<StreamKey> add=key=>{long size=key.Layer==d.HeightLayer?67L*67*4+64:(long)d.AlbedoTileSize*d.AlbedoTileSize*4+64;if(!seen.Contains(key)&&bytes+size<=32L*1024*1024&&keys.Count<256){seen.Add(key);keys.Add(key);bytes+=size;}};
            foreach(uint layer in new[]{d.HeightLayer,d.AlbedoLayer})for(int face=0;face<d.FaceCount;face++)add(new StreamKey(layer,face,0,0,0));
            if(direction.HasValue&&direction.Value.IsFinite&&direction.Value.Length>0){
                var v=direction.Value.Normalized;
                foreach(int ring in new[]{0,1})foreach(uint layer in new[]{d.HeightLayer,d.AlbedoLayer}){
                    int level=layer==d.HeightLayer?d.PackMaximumLevel:d.AlbedoMaximumLevel;
                    CubeGridMap.FromDirection(v.X,v.Y,v.Z,level,64,out int face,out uint x,out uint y,out _,out _);
                    for(int dy=-ring;dy<=ring;dy++)for(int dx=-ring;dx<=ring;dx++){
                        if(ring==1&&dx==0&&dy==0)continue;
                        CubeGridMap.DirectionFromCell(face,level,x,y,dx+.5,dy+.5,out double a,out double b,out double c);
                        CubeGridMap.FromDirection(a,b,c,level,64,out int f,out uint cx,out uint cy,out _,out _);
                        for(int l=0;l<=level;l++)add(new StreamKey(layer,f,l,cx>>(level-l),cy>>(level-l)));
                    }
                }
            }
            return keys.ToArray();
        }
    }
}
