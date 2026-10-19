using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Omni.Streaming.Unity{
    /// <summary>
    /// ブラウザ(WebGL)の persistentDataPath の保存を促す。他のプラットフォームでは何もしない。
    /// <see cref="Request"/> は何度呼んでもよい(間引いて、最後の呼びから <see cref="MinimumIntervalSeconds"/> 以上あけて1回保存する)。
    /// 保存の呼び出しは <see cref="StreamingBehaviour"/> の Update が行う。
    /// </summary>
    public static class FileSystemSync{
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void OmniStreaming_SyncFileSystem();
#endif
        public static float MinimumIntervalSeconds=2f;
        private static bool pending;
        private static float lastSync=-1000f;

        public static bool IsPending=>pending;
        public static int SyncCount{get;private set;}

        public static void Request(){pending=true;}

        /// <summary>保留があり、前回から間隔があいていれば保存を実行する。</summary>
        public static void Flush(){
            if(!pending){return;}
            if(Time.realtimeSinceStartup-lastSync<MinimumIntervalSeconds){return;}
            pending=false;lastSync=Time.realtimeSinceStartup;
#if UNITY_WEBGL && !UNITY_EDITOR
            OmniStreaming_SyncFileSystem();
#endif
            SyncCount++;
        }
    }

    /// <summary>プラットフォームの能力から出す既定値(すべて上書きできる)。ランタイムの定数ではなく、ここと利用者のプロファイルで決める。</summary>
    public static class StreamingDefaults{
        /// <summary>ブラウザ(WebGL/WebGPU)はスレッドと同時接続が限られるので控えめに、デスクトップは大きめにする。</summary>
        public static StreamingOptions Options(){
            var options=StreamingOptions.Default;
            long systemBytes=(long)SystemInfo.systemMemorySize*1024L*1024L;
            if(Application.platform==RuntimePlatform.WebGLPlayer){
                // 同時 4(上限 6)。WebGPU ビルドの実測(Docs/Plans/StreamingSpike.md)。同時 1 はフレーム駆動で頭打ち、6 を超えても伸びない。
                options.MaximumInFlightRequests=4;
                options.MaximumInFlightBytes=32L*1024*1024;
                options.DecodedMemoryBudget=Math.Min(192L*1024*1024,Math.Max(32L*1024*1024,systemBytes/16));
            }else{
                options.MaximumInFlightRequests=12;
                options.MaximumInFlightBytes=128L*1024*1024;
                options.DecodedMemoryBudget=Math.Min(1024L*1024*1024,Math.Max(64L*1024*1024,systemBytes/8));
            }
            return options;
        }

        /// <summary>1フレームに展開に使ってよい CPU 時間(ミリ秒)の既定。ブラウザは他の処理(VGのCell生成など)と分け合うので小さめ。</summary>
        public static FrameBudget DefaultFrameBudget()=>new FrameBudget(Application.platform==RuntimePlatform.WebGLPlayer?1.5:3.0);

        /// <summary>persistentDataPath 下の、ディスク(ブラウザでは IndexedDB を背にしたファイルシステム)のストア。</summary>
        public static FileStore CreateDiskStore(string subdirectory,long budgetBytes,BufferPool pool){
            string directory=Path.Combine(Application.persistentDataPath,"OmniStreaming",subdirectory);
            return new FileStore(directory,budgetBytes,pool,Application.platform==RuntimePlatform.WebGLPlayer?(Action)FileSystemSync.Request:null);
        }
    }

    /// <summary>
    /// host を毎フレーム進める。host の組み立ては利用者(プロファイル)が行い、<see cref="Attach"/> で渡す。
    /// 破棄時に host を Dispose する(進行中の取得の取り消し、展開済みの解放)。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class StreamingBehaviour:MonoBehaviour{
        private StreamingHost host;
        private FrameBudget budget=new FrameBudget(3.0);
        private float lastUpdateTime=-1000f;
        private bool backgroundPump;

        public StreamingHost Host=>this.host;

        /// <summary>
        /// true にすると、ブラウザ(WebGL)でタブが背面のとき(Unity のフレームが約 1 fps に絞られる)も、約 10 Hz で host を進める(<see cref="WebBackgroundPump"/>)。
        /// 既定は false: 背面で進めると、Update の外から呼ばれるので、展開などで Unity の API(GPU など)を使う利用者は有効にしてはいけない。
        /// 他のプラットフォームでは何もしない。
        /// </summary>
        public bool BackgroundPump{
            get=>this.backgroundPump;
            set{
                if(this.backgroundPump==value){return;}
                this.backgroundPump=value;
                if(value){WebBackgroundPump.Register(this);}else{WebBackgroundPump.Unregister(this);}
            }
        }

        public void Attach(StreamingHost host,FrameBudget budget){
            if(this.host!=null&&this.host!=host){this.host.Dispose();}
            this.host=host;this.budget=budget;
        }

        public FrameBudget Budget{get=>this.budget;set=>this.budget=value;}

        private void Update(){
            this.host?.Tick(this.budget);
            FileSystemSync.Flush();
            // Tick の後に記録する(最初の Tick が長くても、直後の背面ポンプを確実に抑える)。
            this.lastUpdateTime=Time.realtimeSinceStartup;
        }

        /// <summary><see cref="WebBackgroundPump"/> から(試験のため public)。直前に Update が進めていたら(前面になった直後など)何もしない。</summary>
        public void PumpFromBackground(){
            if(Time.realtimeSinceStartup-this.lastUpdateTime<0.05f){return;}
            this.host?.Tick(this.budget);
            FileSystemSync.Flush();
        }

        private void OnDestroy(){
            if(this.backgroundPump){WebBackgroundPump.Unregister(this);this.backgroundPump=false;}
            this.host?.Dispose();
            this.host=null;
        }
    }
}
