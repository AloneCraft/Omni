using System;
using System.Collections.Generic;
using System.IO;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.Streaming.Unity;
using UnityEngine;

namespace Omni.StreamingInspector{
    public enum InspectorSource{
        /// <summary>合成した pack をメモリに置く(Editor・Player とも同じ。起動時に pack を作る)。</summary>
        Memory,
        /// <summary>書き出した pack のファイルから取る(Web では URL への Range 取得、Windows・Editor ではファイル)。</summary>
        Real,
    }

    /// <summary>Web 版の URL のクエリ(<see cref="Application.absoluteURL"/>)から値を読む。Editor・Windows では常に null。</summary>
    public static class InspectorWebQuery{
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
    /// ストリーミングの試験台の本体: 合成の世界・取得元・カタログ・ストア・host を組み立て、条件(遅延・帯域・失敗・破損・同時数・予算)を実行中に変える口を持つ。
    /// 取得元の積み方: 基底(メモリ/ファイル/HTTP)→ 擬似回線(<see cref="ImpairedByteSource"/>)→ 故障(<see cref="FaultyByteSource"/>)。
    /// pack の目録(<see cref="PackCatalog"/>)は壊れた中身を受け取らないよう、破損を足さない故障の包み(目録用)を通る。
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class InspectorSetup:MonoBehaviour{
        public const string PackFolder="StreamingInspector";
        public const string PackName="synthetic.otp";
        public const string PackNameV2="synthetic-v2.otp";
        private const int NormalContainer=0,DeadContainer=1,UpdatedContainer=2;
        private const int LogLimit=14;

        [SerializeField] private int maximumLevel=7;
        [SerializeField] private InspectorSource source=InspectorSource.Memory;
        [SerializeField] private bool useDiskCache=true;

        private static byte[] cachedPack1,cachedPack2,cachedDeadPack;
        private static int cachedLevel=-1;

        private SyntheticWorld world;
        private StreamingHost host;
        private StreamingBehaviour behaviour;
        private SyntheticDecoder decoder;
        private IByteSource baseSource;
        private MemoryByteSource memory;
        private ImpairedByteSource network;
        private FaultyByteSource contentFaults,catalogFaults;
        private SwappableCatalog catalog;
        private MemoryStore memoryStore;
        private FileStore diskStore;
        private IContentStore store;
        private StreamingOptions options;
        private FrameBudget frameBudget;
        private string frameBudgetText="";
        private bool updatedPackAvailable;
        private int version=1;
        private bool initialized;
        private readonly List<string> log=new List<string>();
        private readonly Queue<string> pendingLog=new Queue<string>();

        public event Action Rebuilt;

        public bool Initialized=>this.initialized;
        public StreamingHost Host=>this.host;
        public SyntheticWorld World=>this.world;
        public SyntheticDecoder Decoder=>this.decoder;
        public ImpairedByteSource Network=>this.network;
        public FaultyByteSource ContentFaults=>this.contentFaults;
        public MemoryStore MemoryStore=>this.memoryStore;
        public FileStore DiskStore=>this.diskStore;
        public StreamingOptions Options=>this.options;
        public InspectorSource Source=>this.source;
        public int MaximumLevel=>this.maximumLevel;
        public int Version=>this.version;
        public string SourceDescription{get;private set;}="";
        public bool LimitsRecentlyLowered{get;set;}
        public double FrameBudgetMilliseconds{get;private set;}
        public int ConcurrentRequests{get;private set;}
        public long Rebuilds{get;private set;}
        public string Status{get;private set;}="starting";
        public IReadOnlyList<string> Log=>this.log;

        private void Start(){this.Initialize();}

        /// <summary>組み立てる(最初の 1 回)。冪等。</summary>
        public void Initialize(){
            if(this.initialized){return;}
            Debug.Log("[InspectorSetup] Initialize (instance "+this.GetEntityId()+")");
            this.behaviour=this.GetComponent<StreamingBehaviour>();
            if(this.behaviour==null){this.behaviour=this.gameObject.AddComponent<StreamingBehaviour>();}
            // 試験台の展開は純 C#(Unity の API を使わない)なので、背面のタブでも進める(ブラウザが描画を約 1 fps に絞るため)。
            this.behaviour.BackgroundPump=true;
            if(!string.IsNullOrEmpty(InspectorWebQuery.Get("inspector-memdiag"))&&this.GetComponent<InspectorMemoryDiagnosis>()==null){this.gameObject.AddComponent<InspectorMemoryDiagnosis>();}
            string requested=InspectorWebQuery.Get("inspector-source");
            if(requested=="real"){this.source=InspectorSource.Real;}else if(requested=="memory"){this.source=InspectorSource.Memory;}
            this.Build();
            this.initialized=true;
        }

        private void OnDestroy(){Debug.Log("[InspectorSetup] OnDestroy (instance "+this.GetEntityId()+")");this.Teardown();}

        // ---- 組み立て ----
        private void Build(){
            this.Status="building";
            this.world=new SyntheticWorld(this.maximumLevel,1).AddDefaultHoles();
            var pool=new ArrayBufferPool();
            IByteSource inner;
            if(this.source==InspectorSource.Memory){
                this.EnsurePacks();
                this.memory=new MemoryByteSource();
                this.memory.Add(cachedPack1);
                this.memory.Add(cachedDeadPack);
                this.memory.Add(cachedPack2);
                inner=this.memory;
                this.SourceDescription="memory (synthetic pack built in the process, "+(cachedPack1.Length/1048576.0).ToString("0.0")+" MB)";
                this.updatedPackAvailable=true;
            }else{
                string location=Application.streamingAssetsPath+"/"+PackFolder+"/";
                bool http=location.IndexOf("://",StringComparison.Ordinal)>=0;
                if(http){
                    var httpSource=new HttpByteSource(8);
                    if(InspectorWebQuery.Get("inspector-lane")=="1"){httpSource.LaneCount=8;}
                    httpSource.Add(location+PackName);httpSource.Add(location+"dead-container");httpSource.Add(location+PackNameV2);
                    inner=httpSource;
                }else{
                    var fileSource=new FileByteSource();
                    fileSource.Add(Path.Combine(Application.streamingAssetsPath,PackFolder,PackName));
                    fileSource.Add(Path.Combine(Application.streamingAssetsPath,PackFolder,"dead-container"));
                    fileSource.Add(Path.Combine(Application.streamingAssetsPath,PackFolder,PackNameV2));
                    inner=fileSource;
                }
                this.SourceDescription=(http?"HTTP Range: ":"file: ")+location;
                this.updatedPackAvailable=true;
            }
            this.baseSource=inner;
            this.network=new ImpairedByteSource(inner,SystemClock.Instance);
            this.catalogFaults=new FaultyByteSource(this.network);
            this.contentFaults=new FaultyByteSource(this.network);
            this.catalogFaults.KillContainer(DeadContainer);
            this.contentFaults.KillContainer(DeadContainer);

            this.version=1;
            this.catalog=new SwappableCatalog(this.MakeCatalog(NormalContainer,pool));
            this.memoryStore=new MemoryStore(96L*1024*1024);
            this.store=this.memoryStore;
            this.diskStore=null;
            if(this.useDiskCache){
                try{
                    this.diskStore=StreamingDefaults.CreateDiskStore("Inspector",128L*1024*1024,pool);
                    this.store=new TieredStore(this.memoryStore,this.diskStore);
                }catch(Exception error){
                    this.Add("disk cache unavailable: "+error.Message);
                }
            }
            this.options=StreamingDefaults.Options();
            this.decoder=new SyntheticDecoder();
            var config=new StreamingHostConfig{Catalog=this.catalog,Source=this.contentFaults,Store=this.store,Options=this.options,Pool=pool};
            config.Decoders.Add(this.decoder);
            this.host=new StreamingHost(config);
            // host は設定の写しを持つ。実行中に変える設定(上限・照合・再試行)は host の写しに書く。
            this.options=this.host.Options;
            this.host.TransferFinished+=this.OnTransfer;
            this.host.KeyFailed+=this.OnKeyFailed;
            this.host.InternalError+=this.OnInternalError;
            FrameBudget budget=StreamingDefaults.DefaultFrameBudget();
            this.frameBudget=budget;this.FrameBudgetMilliseconds=budget.CpuMilliseconds;
            this.ConcurrentRequests=this.options.MaximumInFlightRequests;
            this.behaviour.Attach(this.host,budget);
            this.Status="running";
            this.Rebuilds++;
            this.Add("host ready: "+this.SourceDescription);
            this.Rebuilt?.Invoke();
        }

        private ICatalog MakeCatalog(int normalContainer,BufferPool pool){
            var set=new PackSetCatalog();
            set.Add(SyntheticWorld.NormalLayer,SyntheticWorld.Face,new PackCatalog(this.catalogFaults,pool,normalContainer));
            set.Add(SyntheticWorld.DeadLayer,SyntheticWorld.Face,new PackCatalog(this.catalogFaults,pool,DeadContainer));
            // 層 2(UnregisteredLayer)は登録しない: Unavailable になる。
            return set;
        }

        private void EnsurePacks(){
            if(cachedLevel==this.maximumLevel&&cachedPack1!=null){return;}
            var timer=System.Diagnostics.Stopwatch.StartNew();
            cachedPack1=new SyntheticWorld(this.maximumLevel,1).AddDefaultHoles().BuildPack(SyntheticWorld.NormalLayer);
            cachedPack2=new SyntheticWorld(this.maximumLevel,2).AddDefaultHoles().BuildPack(SyntheticWorld.NormalLayer);
            cachedDeadPack=new SyntheticWorld(0,1).BuildPack(SyntheticWorld.DeadLayer);
            cachedLevel=this.maximumLevel;
            this.Add("synthetic packs built in "+timer.ElapsedMilliseconds+" ms");
        }

        private void Teardown(){
            if(this.host!=null){
                this.host.TransferFinished-=this.OnTransfer;
                this.host.KeyFailed-=this.OnKeyFailed;
                this.host.InternalError-=this.OnInternalError;
            }
            // StreamingBehaviour.Attach は古い host を Dispose する。
            if(this.behaviour!=null){this.behaviour.Attach(null,this.frameBudget);}else{this.host?.Dispose();}
            this.host=null;
        }

        // ---- 操作(HUD・台本から) ----
        /// <summary>取得元を替えて、host を作り直す(キャッシュのディスクは残る。メモリは空)。</summary>
        public void Restart(InspectorSource newSource,bool coldCaches){
            if(coldCaches){this.ClearCaches();}
            this.Teardown();
            this.source=newSource;
            this.Build();
        }

        public void Restart(bool coldCaches)=>this.Restart(this.source,coldCaches);

        /// <summary>メモリとディスクのストアを空にする(常駐している展開済みの中身は、Invalidate するまで残る)。</summary>
        public int ClearCaches(){
            int removed=this.memoryStore!=null?this.memoryStore.Count:0;
            this.memoryStore?.Clear();
            if(this.diskStore!=null){removed+=this.diskStore.Clear();}
            this.Add("caches cleared ("+removed+" contents)");
            return removed;
        }

        public void InvalidateAll(){
            this.host?.InvalidateAll();
            this.Add("invalidate all");
        }

        /// <summary>版 2 の pack(中身が違う = 内容 ID が違う)へ切り替えて、全部を Invalidate する(データ更新の再現)。</summary>
        public bool UpdateVersion(){
            if(this.host==null||!this.updatedPackAvailable||this.version>=2){return false;}
            var pool=new ArrayBufferPool();
            this.catalog.Set(this.MakeCatalog(UpdatedContainer,pool));
            this.version=2;
            this.world=new SyntheticWorld(this.maximumLevel,2).AddDefaultHoles();
            this.host.InvalidateAll();
            this.Add("data updated to version 2; invalidate all");
            return true;
        }

        public void SetLatencyMilliseconds(double milliseconds){if(this.network!=null){this.network.LatencySeconds=Math.Max(0.0,milliseconds)/1000.0;}}
        public void SetMegabits(double megabitsPerSecond){if(this.network!=null){this.network.BytesPerSecond=Math.Max(0.0,megabitsPerSecond)*1000000.0/8.0;}}
        public void SetFailureRate(double rate){if(this.network!=null){this.network.FailureRate=Math.Max(0.0,Math.Min(1.0,rate));}}
        public void FailNext(int count){this.network?.FailNext(count);this.Add("the next "+count+" requests will fail");}
        public void CorruptNext(int count){this.contentFaults?.CorruptNext(count);this.Add("the next "+count+" downloads will be damaged");}

        public void SetConcurrency(int requests){
            requests=Math.Max(1,requests);
            if(requests<this.ConcurrentRequests){this.LimitsRecentlyLowered=true;}
            this.ConcurrentRequests=requests;
            this.host?.SetConcurrency(requests);
        }

        public void SetMaximumInFlightMegabytes(int megabytes){
            long bytes=megabytes<=0?0:megabytes*1024L*1024L;
            if(bytes>0&&bytes<this.options.MaximumInFlightBytes){this.LimitsRecentlyLowered=true;}
            this.options.MaximumInFlightBytes=bytes;
        }

        public void SetDecodedBudgetMegabytes(float megabytes){
            long bytes=(long)(Math.Max(0f,megabytes)*1024f*1024f);
            if(bytes>0&&bytes<this.options.DecodedMemoryBudget){this.LimitsRecentlyLowered=true;}
            this.options.DecodedMemoryBudget=bytes;
        }

        public void SetCoalesceGapBytes(int bytes){this.options.MaximumCoalesceGap=Math.Max(0,bytes);}
        public void SetMaximumRetries(int retries){this.options.MaximumRetries=Math.Max(0,retries);}
        public void SetVerifyIntegrity(bool verify){this.options.VerifyIntegrity=verify;}

        public void SetFrameBudgetMilliseconds(double milliseconds){
            this.FrameBudgetMilliseconds=Math.Max(0.1,milliseconds);
            this.frameBudget=new FrameBudget(this.FrameBudgetMilliseconds);
            this.behaviour.Budget=this.frameBudget;
        }

        // ---- ログ ----
        private void OnTransfer(TransferInfo info){
            this.pendingLog.Enqueue((info.Success?"ok   ":"FAIL ")+info.Location+"  "+info.Bytes+" B  "+(info.Seconds*1000.0).ToString("0")+" ms  "+info.Contents+" content(s)"+(info.Success?"":"  "+info.Error));
        }

        private void OnKeyFailed(StreamKey key,string error){this.pendingLog.Enqueue("key failed "+key+": "+error);}
        private void OnInternalError(Exception error){this.pendingLog.Enqueue("INTERNAL ERROR: "+error.Message);}

        private void Add(string line){
            this.log.Add(line);
            while(this.log.Count>LogLimit){this.log.RemoveAt(0);}
        }

        private void Update(){
            // Editor で Play 中にスクリプトが再コンパイルされると(ドメインの再読み込み)、serialize できない host などの状態は失われ、Start は呼ばれ直さない。
            // 初期化済みなのに host が無いときは、組み立て直す(Editor の開発中の便宜。Player では起きない)。
            if(this.initialized&&this.host==null){
                this.Add("the host was lost (script reload during Play); rebuilding");
                this.initialized=false;
                this.Initialize();
            }
            while(this.pendingLog.Count>0){this.Add(this.pendingLog.Dequeue());}
        }
    }
}
