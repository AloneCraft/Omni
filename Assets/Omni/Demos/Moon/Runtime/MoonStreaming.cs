using System;
using System.IO;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.Streaming.Unity;
using UnityEngine;
using VirtualGeometry.Streaming;

namespace Omni.Moon{
    /// <summary>Web 版の URL のクエリ(<see cref="Application.absoluteURL"/>)から値を読む。Editor・Windows(absoluteURL が空)では常に null。</summary>
    public static class MoonWebQuery{
        public static string Get(string name){
            string url=Application.absoluteURL;
            if(string.IsNullOrEmpty(url)){return null;}
            int question=url.IndexOf('?');
            if(question<0){return null;}
            int hash=url.IndexOf('#',question);
            string query=hash<0?url.Substring(question+1):url.Substring(question+1,hash-question-1);
            foreach(string pair in query.Split('&')){
                int equals=pair.IndexOf('=');
                string key=equals<0?pair:pair.Substring(0,equals);
                if(key!=name){continue;}
                return equals<0?string.Empty:Uri.UnescapeDataString(pair.Substring(equals+1));
            }
            return null;
        }
    }

    /// <summary>
    /// Moon デモのストリーミング一式(host・取得元・カタログ・ストア)を設定から組み立てる。
    /// 取得元は場所で選ぶ: URL なら <see cref="HttpByteSource"/>(WebGL でも同じ)、フォルダなら <see cref="FileByteSource"/>。
    /// ストアはメモリ(LRU)+ディスク(persistentDataPath。WebGL では IndexedDB を背にしたファイルシステム)の2段。
    /// </summary>
    public sealed class MoonStreaming:IDisposable{
        private MoonStreaming(){}

        public StreamingHost Host{get;private set;}
        public ICatalog Catalog{get;private set;}
        public IByteSource Source{get;private set;}
        /// <summary>擬似回線(設定で遅延・帯域を指定したときだけ。HUD から切り替えられる)。</summary>
        public ImpairedByteSource Impaired{get;private set;}
        public FileStore Disk{get;private set;}
        public MemoryStore Memory{get;private set;}
        public string Location{get;private set;}
        public bool IsHttp{get;private set;}
        public FrameBudget FrameBudget{get;private set;}
        public readonly StreamingOptions Options=StreamingDefaults.Options();

        public static MoonStreaming Create(MoonStreamingSettings settings){
            if(settings==null){throw new ArgumentNullException(nameof(settings));}
            var result=new MoonStreaming();
            var pool=new ArrayBufferPool();
            string location=settings.ResolveBaseLocation();
            result.Location=location;
            bool http=MoonStreamingSettings.IsUrl(location);
            result.IsHttp=http;
            IByteSource inner;
            var containers=new int[MoonDefinition.FaceCount];
            var albedoContainers=new int[MoonDefinition.FaceCount];
            if(http){
                var source=new HttpByteSource(settings.ConcurrentRequests);
                bool lanes=settings.LaneQuery;
                string laneOverride=MoonWebQuery.Get("moon-lane");
                if(laneOverride!=null){lanes=laneOverride=="1";}
                if(lanes){source.LaneCount=settings.ConcurrentRequests;}
                for(int face=0;face<containers.Length;face++){
                    containers[face]=source.Add(location+MoonDefinition.HeightPackName(face));
                    albedoContainers[face]=source.Add(location+MoonDefinition.AlbedoPackName(face));
                }
                inner=source;
            }else{
                var source=new FileByteSource();
                for(int face=0;face<containers.Length;face++){
                    containers[face]=source.Add(Path.Combine(location,MoonDefinition.HeightPackName(face)));
                    albedoContainers[face]=source.Add(Path.Combine(location,MoonDefinition.AlbedoPackName(face)));
                }
                inner=source;
            }
            result.Source=inner;
            if(settings.SimulatedLatencySeconds>0||settings.SimulatedMegabitsPerSecond>0){
                result.Impaired=new ImpairedByteSource(inner,SystemClock.Instance){
                    LatencySeconds=settings.SimulatedLatencySeconds,
                    BytesPerSecond=settings.SimulatedMegabitsPerSecond*1000000.0/8.0,
                };
                result.Source=result.Impaired;
            }
            var catalog=new PackSetCatalog();
            for(int face=0;face<containers.Length;face++){
                catalog.Add(MoonDefinition.HeightLayer,face,new PackCatalog(result.Source,pool,containers[face]));
                catalog.Add(MoonDefinition.AlbedoLayer,face,new PackCatalog(result.Source,pool,albedoContainers[face]));
            }
            result.Catalog=catalog;
            result.Memory=new MemoryStore(settings.MemoryBudgetMegabytes*1024L*1024L);
            IContentStore store=result.Memory;
            // ローカルpackは既に永続化済み。二重の小ファイルI/Oを避け、通信・擬似回線だけをdisk cacheへ通す。
            if(settings.UseDiskCache&&(http||result.Impaired!=null)){
                try{
                    result.Disk=StreamingDefaults.CreateDiskStore("Moon",settings.DiskCacheMegabytes*1024L*1024L,pool);
                    store=new TieredStore(result.Memory,result.Disk);
                }catch(Exception error){
                    // ディスクが使えなくてもメモリだけで動く(キャッシュなので)。
                    Debug.LogWarning("[Moon] The disk cache is unavailable: "+error.Message);
                }
            }
            result.Options.MaximumInFlightRequests=Math.Min(result.Options.MaximumInFlightRequests,settings.ConcurrentRequests);
            var config=new StreamingHostConfig{Catalog=catalog,Source=result.Source,Store=store,Options=result.Options,Pool=pool};
            config.Decoders.Add(new CellHeightGridDecoder());
            config.Decoders.Add(new ImageTileDecoder(MoonDefinition.AlbedoTileSize*MoonDefinition.AlbedoTileSize));
            result.Host=new StreamingHost(config);
            result.FrameBudget=StreamingDefaults.DefaultFrameBudget();
            return result;
        }

        public void Dispose(){
            this.Host?.Dispose();
            this.Host=null;
        }
    }
}
