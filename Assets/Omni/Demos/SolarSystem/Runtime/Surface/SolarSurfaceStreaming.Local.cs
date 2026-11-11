using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.Streaming.Unity;
using UnityEngine;
using VirtualGeometry.Streaming;

namespace Omni.SolarSystem.Surface{
    /// <summary>main threadで作り、workerへ渡すUnity非依存の設定。</summary>
    public sealed class SolarSurfaceLoadConfiguration{
        public readonly SolarSurfaceDefinition Definition;
        public readonly string Location,CacheDirectory,Identity;
        public readonly StreamingOptions ActiveOptions;
        public readonly FrameBudget ActiveBudget;
        public readonly StreamingTraceContext Diagnostics;
        public readonly bool AsyncIo;
        public SolarSurfaceLoadConfiguration(SolarSurfaceDefinition definition,string location,string cacheDirectory,StreamingOptions options,FrameBudget budget){
            // 定義の可変propertyと配列を共有しない。
            this.Definition=new SolarSurfaceDefinition();
            foreach(var p in typeof(SolarSurfaceDefinition).GetProperties())if(p.CanWrite){object value=p.GetValue(definition);p.SetValue(this.Definition,value is double[] a?(double[])a.Clone():value);}
            this.Diagnostics=SolarStreamingTrace.Create(definition.Body);this.AsyncIo=SolarSurfaceStreaming.UseAsyncLocalIo;
            this.Location=location;this.CacheDirectory=cacheDirectory;this.ActiveOptions=options.Clone();this.ActiveBudget=budget;
            this.Identity=this.AsyncIo+"|"+location+"|"+cacheDirectory+"|"+string.Join("|",typeof(SolarSurfaceDefinition).GetProperties().OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>{
                object value=p.GetValue(this.Definition);return value is double[] a?string.Join(",",a.Select(x=>x.ToString("R",CultureInfo.InvariantCulture))):Convert.ToString(value,CultureInfo.InvariantCulture);
            }));
        }
    }

    /// <summary>Host以外が所有するcatalog要求も、所有workerの終了時に回収する。</summary>
    internal sealed class SolarTrackedByteSource:IByteSource,IDisposable{
        private readonly IByteSource inner;
        private readonly HashSet<Request> requests=new HashSet<Request>();
        private bool disposed;
        public SolarTrackedByteSource(IByteSource inner){this.inner=inner;}
        public ByteSourceInfo Info=>this.inner.Info;
        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            if(this.disposed)return CompletedByteRequest.Failure("source disposed");
            var request=new Request(this,this.inner.Begin(in location,pool));this.requests.Add(request);return request;
        }
        public void Dispose(){if(this.disposed)return;this.disposed=true;foreach(var r in this.requests.ToArray())r.Cancel();}
        private sealed class Request:IByteRequest{
            private readonly SolarTrackedByteSource owner;private readonly IByteRequest inner;
            public Request(SolarTrackedByteSource owner,IByteRequest inner){this.owner=owner;this.inner=inner;}
            public bool IsDone=>this.inner.IsDone;public bool IsSuccess=>this.inner.IsSuccess;public string Error=>this.inner.Error;
            public long ReceivedBytes=>this.inner.ReceivedBytes;
            public PooledBuffer TakeResult(){try{return this.inner.TakeResult();}finally{this.owner.requests.Remove(this);}}
            public void Cancel(){try{this.inner.Cancel();}finally{this.owner.requests.Remove(this);}}
        }
    }

    public sealed partial class SolarSurfaceStreaming{
        public static bool UseAsyncLocalIo=true;
        private LocalIoSession m_LocalIo;
        /// <summary>Unity APIを使うsnapshot。local pack以外は既存経路へ残す。</summary>
        /// <param name="cacheRoot">ディスクの保存先。null・空・空白は既定(persistentDataPath)。JsonUtility は未指定の文字列を空で返すので、空を「今いるフォルダー」と扱わない。</param>
        public static SolarSurfaceLoadConfiguration CaptureLocal(SolarSurfaceDefinition definition,string cacheRoot=null){
            if(Application.platform!=RuntimePlatform.WindowsEditor)return null;
            if(SolarSystemDirector.FindArgumentValue(ContentArgument,Environment.GetCommandLineArgs(),Application.absoluteURL)!=null)return null;
            string location=ResolveLocation(definition);if(location.Contains("://"))return null;
            string directory=string.IsNullOrWhiteSpace(cacheRoot)?Path.Combine(Application.persistentDataPath,"OmniStreaming"):cacheRoot;
            var options=StreamingDefaults.Options();options.MaximumInFlightRequests=Math.Min(options.MaximumInFlightRequests,ConcurrentRequests);
            return new SolarSurfaceLoadConfiguration(definition,location,Path.Combine(directory,"SolarSystem-"+definition.Body),options,StreamingDefaults.DefaultFrameBudget());
        }
        /// <summary>worker専用。Unity APIやGPUを呼ばずにlocal Hostを構築する。</summary>
        public static SolarSurfaceStreaming CreateLocal(SolarSurfaceLoadConfiguration config){
            if(config==null)throw new ArgumentNullException(nameof(config));
            var d=config.Definition;var options=config.ActiveOptions.Clone();options.DecodedMemoryBudget=32L*1024*1024;options.MaximumInFlightBytes=8L*1024*1024;options.MaximumInFlightRequests=2;
            var result=new SolarSurfaceStreaming(options){Location=config.Location,FrameBudget=config.ActiveBudget};
            try{
                var pool=new ArrayBufferPool();var files=new FileByteSource{Diagnostics=config.AsyncIo?null:config.Diagnostics};
                if(config.AsyncIo)result.m_LocalIo=new LocalIoSession(8L*1024*1024,config.Diagnostics);
                result.m_Tracked=new SolarTrackedByteSource(config.AsyncIo?(IByteSource)new QueuedFileByteSource(files,result.m_LocalIo):files);
                var catalog=new PackSetCatalog();
                for(int face=0;face<d.FaceCount;face++){
                    int h=files.Add(Path.Combine(config.Location,d.HeightPackName(face))),a=files.Add(Path.Combine(config.Location,d.AlbedoPackName(face)));
                    var height=new PackCatalog(result.m_Tracked,pool,h);result.m_HeightCatalogs.Add(height);
                    catalog.Add(d.HeightLayer,face,height);catalog.Add(d.AlbedoLayer,face,new PackCatalog(result.m_Tracked,pool,a));
                }
                result.m_Memory=new MemoryStore(16L*1024*1024);IContentStore store=result.m_Memory;
                try{
                    var disk=new FileStore(config.CacheDirectory,DiskCacheMegabytes*1024L*1024L,pool,diagnostics:config.AsyncIo?null:config.Diagnostics);
                    store=config.AsyncIo?(IContentStore)new AsyncLocalContentStore(result.m_Memory,disk,result.m_LocalIo,disk.SnapshotInventory()):new TieredStore(result.m_Memory,disk);
                }
                catch(IOException){/* cache is optional; payload validation remains mandatory */}
                catch(UnauthorizedAccessException){/* read-only cache directory */}
                var host=new StreamingHostConfig{Catalog=catalog,Source=result.m_Tracked,Store=store,Pool=pool,Options=options,Clock=SystemClock.Instance,Diagnostics=config.Diagnostics};
                host.Decoders.Add(new CellHeightGridDecoder());host.Decoders.Add(new ImageTileDecoder(d.AlbedoTileSize*d.AlbedoTileSize));
                result.Host=new StreamingHost(host);return result;
            }catch{result.Dispose();throw;}
        }
        /// <summary>worker停止・所有権移転の後、通常の地表予算へ戻す。</summary>
        public void Promote(SolarSurfaceLoadConfiguration config){
            if(this.Host.Diagnostics!=null)this.Host.Diagnostics.Owner=1;
            var options=config.ActiveOptions;this.m_LocalIo?.SetLimit(options.MaximumInFlightBytes>0?options.MaximumInFlightBytes:long.MaxValue/2);this.Host.SetResourceLimits(options.DecodedMemoryBudget,options.MaximumInFlightBytes,options.MaximumInFlightRequests);
            this.Options.DecodedMemoryBudget=options.DecodedMemoryBudget;this.Options.MaximumInFlightBytes=options.MaximumInFlightBytes;this.Options.MaximumInFlightRequests=options.MaximumInFlightRequests;
            this.m_Memory.SetBudget(MemoryBudgetMegabytes*1024L*1024L);this.FrameBudget=config.ActiveBudget;
        }
    }
}
