using System;
using UnityEngine;

namespace Omni.Moon{
    /// <summary>
    /// Moon デモのストリーミング設定。pack(.otp)の場所(HTTP の URL、またはローカルのフォルダ)、メモリとディスクの予算、擬似回線(遅延・帯域)。
    /// ここは「今回の事情」(どこから取るか)だけで、ランタイム(Omni.Streaming)は場所を知らない。
    /// </summary>
    [CreateAssetMenu(menuName="Omni/Moon/Streaming Settings",fileName="MoonStreamingSettings")]
    public sealed class MoonStreamingSettings:ScriptableObject{
        /// <summary>
        /// pack のあるフォルダ。"http://" または "https://" で始まれば HTTP(Range 取得)、"StreamingAssets/" で始まれば StreamingAssets 下、それ以外はローカルの絶対パス。
        /// 末尾の "/" は省略できる。"./" か "../" で始まれば、ブラウザ(WebGL)では今のページの URL からの相対 URL として HTTP になる(ページと pack を隣のフォルダーに置く配信用)。
        /// Web 版は URL のクエリで上書きできる(<see cref="MoonWebQuery"/>): <c>moon-packs</c>(場所)、<c>moon-lane</c>(0 か 1)。
        /// </summary>
        [SerializeField] private string baseLocation="StreamingAssets/MoonPacks";
        [SerializeField,Min(1)] private int concurrentRequests=4;
        [SerializeField,Min(1)] private int memoryBudgetMegabytes=64;
        [SerializeField] private bool useDiskCache=true;
        [SerializeField,HideInInspector] private bool initialColorPrefetch=true;
        [SerializeField,Min(1)] private int diskCacheMegabytes=256;
        /// <summary>擬似回線: 最初のバイトまでの遅延(秒)と帯域(Mbit/s)。0 は加えない。デモで遅い回線を再現する。</summary>
        [SerializeField,Min(0)] private float simulatedLatencySeconds;
        [SerializeField,Min(0)] private float simulatedMegabitsPerSecond;
        /// <summary>
        /// true なら HTTP の要求の URL に ?omni-lane=N を足して並列にする(<see cref="HttpByteSource.LaneCount"/>、レーン数は同時要求数)。
        /// ブラウザは同じ URL への Range 違いの同時要求を直列に処理するため。クエリを無視する静的配信でだけ使う(GitHub Pages では遅くなる、StreamingSpike.md)。
        /// </summary>
        [SerializeField] private bool laneQuery;
        [Tooltip("Edit Mode でも地形を用意して描く(Timeline のスクラブで本物の地形を見る)。重いとき・切り分けのときは切る。")]
        [SerializeField] private bool editModeTerrain=true;
        public string BaseLocation{get=>this.baseLocation;set=>this.baseLocation=value;}
        public int ConcurrentRequests=>this.concurrentRequests;
        public int MemoryBudgetMegabytes=>this.memoryBudgetMegabytes;
        public bool LaneQuery{get=>this.laneQuery;set=>this.laneQuery=value;}
        /// <summary>HTTP配信・擬似回線の内容を永続cacheへ保存する。通常のローカルpackは直接読み、重複保存しない。</summary>
        public bool UseDiskCache=>this.useDiskCache;
        /// <summary>Edit Mode でも地形を用意するか(既定は true)。</summary>
        public bool EditModeTerrain=>this.editModeTerrain;
        public bool InitialColorPrefetch=>this.initialColorPrefetch;
        public int DiskCacheMegabytes=>this.diskCacheMegabytes;
        public float SimulatedLatencySeconds{get=>this.simulatedLatencySeconds;set=>this.simulatedLatencySeconds=Mathf.Max(0,value);}
        public float SimulatedMegabitsPerSecond{get=>this.simulatedMegabitsPerSecond;set=>this.simulatedMegabitsPerSecond=Mathf.Max(0,value);}

        /// <summary>実際の場所(StreamingAssets の指定を展開し、末尾に区切りを付ける)。</summary>
        public string ResolveBaseLocation(){
            string location=(this.baseLocation??string.Empty).Trim();
            string overridden=MoonWebQuery.Get("moon-packs");
            if(!string.IsNullOrEmpty(overridden)){location=overridden;}
            if((location.StartsWith("./",StringComparison.Ordinal)||location.StartsWith("../",StringComparison.Ordinal))&&!string.IsNullOrEmpty(Application.absoluteURL)){
                location=new Uri(new Uri(Application.absoluteURL),location).AbsoluteUri;
            }
            const string streamingAssets="StreamingAssets/";
            if(location.StartsWith(streamingAssets,StringComparison.OrdinalIgnoreCase)||string.Equals(location,"StreamingAssets",StringComparison.OrdinalIgnoreCase)){
                string rest=location.Length>streamingAssets.Length?location.Substring(streamingAssets.Length):string.Empty;
                location=Application.streamingAssetsPath.TrimEnd('/','\\')+"/"+rest;
            }
            if(!location.EndsWith("/",StringComparison.Ordinal)&&!location.EndsWith("\\",StringComparison.Ordinal)){location+="/";}
            return location;
        }

        public static bool IsUrl(string location)=>location.Contains("://");
    }
}
