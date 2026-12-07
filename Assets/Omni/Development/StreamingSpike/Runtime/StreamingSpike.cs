using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace Omni.StreamingSpike{
    /// <summary>
    /// ネットワークストリーミング基盤の前提を WebGL(WebGPU) 上で測るスパイク（製品コードではない）。DevelopmentDocs/Plans/StreamingSpike.md に結果。
    /// ページ URL のクエリで動かす: ?run=a1,a2,...&amp;x=http://127.0.0.1:8082&amp;pages=https://pages.github.com/images/dashboard@2x.png
    /// 結果は window.__spike（JSON の配列）と console の "[SPIKE] " 行へ出る。サーバーは Tools/Serve-StreamingSpike.py。
    /// </summary>
    public sealed class StreamingSpike:MonoBehaviour{
        // ----- ネイティブ（WebGL の jslib）。Editor では何もしない -----
        private static class Native{
#if UNITY_WEBGL && !UNITY_EDITOR
            [DllImport("__Internal")] public static extern void Spike_Post(string s);
            [DllImport("__Internal")] public static extern void Spike_SyncFsStart();
            [DllImport("__Internal")] public static extern int Spike_SyncFsState();
            [DllImport("__Internal")] public static extern double Spike_SyncFsMs();
            [DllImport("__Internal")] public static extern string Spike_SyncFsError();
            [DllImport("__Internal")] public static extern string Spike_Env();
            [DllImport("__Internal")] public static extern string Spike_ResourceInfo(string needle);
            [DllImport("__Internal")] public static extern void Spike_StorageEstimateStart();
            [DllImport("__Internal")] public static extern string Spike_StorageEstimateGet();
            [DllImport("__Internal")] public static extern void Spike_IdbListStart();
            [DllImport("__Internal")] public static extern string Spike_IdbListGet();
#else
            public static void Spike_Post(string s){UnityEngine.Debug.Log("[SPIKE] "+s);}
            public static void Spike_SyncFsStart(){}
            public static int Spike_SyncFsState(){return 2;}
            public static double Spike_SyncFsMs(){return -1;}
            public static string Spike_SyncFsError(){return "not WebGL";}
            public static string Spike_Env(){return "{}";}
            public static string Spike_ResourceInfo(string needle){return "[]";}
            public static void Spike_StorageEstimateStart(){}
            public static string Spike_StorageEstimateGet(){return "{}";}
            public static void Spike_IdbListStart(){}
            public static string Spike_IdbListGet(){return "{}";}
#endif
        }

        // ----- 小道具 -----
        private sealed class J{
            private readonly StringBuilder m_Sb=new StringBuilder("{");
            private bool m_First=true;
            private void Key(string k){if(!m_First){m_Sb.Append(',');}m_First=false;m_Sb.Append('"').Append(k).Append("\":");}
            public J S(string k,string v){Key(k);if(v==null){m_Sb.Append("null");}else{m_Sb.Append('"').Append(v.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\n","\\n").Replace("\r","")).Append('"');}return this;}
            public J N(string k,double v){Key(k);m_Sb.Append(double.IsNaN(v)||double.IsInfinity(v)?"null":v.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture));return this;}
            public J B(string k,bool v){Key(k);m_Sb.Append(v?"true":"false");return this;}
            public J Raw(string k,string raw){Key(k);m_Sb.Append(string.IsNullOrEmpty(raw)?"null":raw);return this;}
            public override string ToString(){return m_Sb+"}";}
        }

        [Serializable] private sealed class LogEntry{public long t;public long dt;public string m;public string path;public string q;public string range;public int status;public int bytes;public int port;public string origin;public string acrh;}
        [Serializable] private sealed class LogDump{public int max_inflight;public LogEntry[] log;}

        private sealed class Res{
            public long code;public string result;public string error;public string contentRange;public string contentLength;public string acceptRanges;
            public int len;public bool ok=true;public double ms;
        }
        private enum Body{None,Bytes,Native}

        private static byte Pat(long i){return (byte)(i+(i>>8)*3+(i>>16)*5);}
        private static double Ms(long t0){return (Stopwatch.GetTimestamp()-t0)*1000.0/Stopwatch.Frequency;}
        private static byte[] MakePattern(int n,long offset=0){var b=new byte[n];for(int i=0;i<n;i++){b[i]=Pat(offset+i);}return b;}

        private Dictionary<string,string> m_Query=new Dictionary<string,string>();
        private string m_Origin="http://127.0.0.1:8081";
        private string m_X="http://127.0.0.1:8082";
        private string m_Pages="https://pages.github.com/images/dashboard@2x.png";
        private string m_Status="starting";
        private string m_Salt;
        private int m_Frames;
        private double m_FrameTime;

        private void Awake(){
            Application.runInBackground=true;
            string url=Application.absoluteURL;
            if(!string.IsNullOrEmpty(url)){
                try{m_Origin=new Uri(url).GetLeftPart(UriPartial.Authority);}catch(Exception){}
                int q=url.IndexOf('?');
                if(q>=0){
                    foreach(string pair in url.Substring(q+1).Split('&')){
                        int e=pair.IndexOf('=');
                        if(e>0){m_Query[pair.Substring(0,e)]=Uri.UnescapeDataString(pair.Substring(e+1));}
                    }
                }
            }
            // run 未指定（スマホなどでそのまま開いたとき）は、同じ場所の pat8m.bin を s1（通し取得）で測り、結果を画面に出す。
            if(!m_Query.ContainsKey("run")&&!string.IsNullOrEmpty(url)){
                m_Query["run"]="s1";
                if(!m_Query.ContainsKey("pages")){
                    string noQuery=url.Split('?')[0];
                    m_Pages=noQuery.Substring(0,noQuery.LastIndexOf('/')+1)+"pat8m.bin";
                }
            }
            if(m_Query.TryGetValue("x",out string x)){m_X=x;}
            if(m_Query.TryGetValue("pages",out string p)){m_Pages=p;}
            if(m_Query.TryGetValue("origin",out string o)){m_Origin=o;}
            m_Salt=DateTime.UtcNow.Ticks.ToString("x");
        }

        private void Update(){m_Frames++;m_FrameTime+=Time.unscaledDeltaTime;}
        private readonly List<string> m_Lines=new List<string>();
        private void OnGUI(){
            var style=new GUIStyle(GUI.skin.label){fontSize=Mathf.Max(14,Screen.width/28),wordWrap=true};
            var sb=new StringBuilder("StreamingSpike: "+m_Status+"\n");
            int from=Mathf.Max(0,m_Lines.Count-14);
            for(int i=from;i<m_Lines.Count;i++){sb.Append(m_Lines[i]).Append('\n');}
            GUI.Label(new Rect(10,10,Screen.width-20,Screen.height-20),sb.ToString(),style);
        }

        private void Start(){StartCoroutine(Main());}

        private void Post(J j){
            string text=j.ToString();
            Native.Spike_Post(text);
            // 画面用の 1 行要約（s1 の通し取得と、失敗・完了）
            if(text.Contains("\"s1-stream\"")){m_Lines.Add(ScreenLine(text));}
            else if(text.Contains("exception")||text.Contains("alldone")){m_Lines.Add(text.Length>90?text.Substring(0,90):text);}
        }
        private static string ScreenLine(string json){
            string Get(string key){int i=json.IndexOf("\""+key+"\":");if(i<0){return "?";}i+=key.Length+3;int e=json.IndexOfAny(new[]{',','}'},i);return json.Substring(i,e-i).Trim('"');}
            return Get("urlMode")+" c"+Get("concurrency")+" "+Get("wallMs")+"ms "+Get("MBps")+"MB/s err"+Get("errors")+" bad"+Get("contentMismatch");
        }
        private void Fail(string test,Exception e){Post(new J().S("test",test).S("exception",e.GetType().Name+": "+e.Message));}

        private IEnumerator Safe(string name,IEnumerator it){
            while(true){
                object current;
                try{if(!it.MoveNext()){break;}current=it.Current;}
                catch(Exception e){Fail(name,e);yield break;}
                yield return current;
            }
        }

        private IEnumerator Main(){
            Post(new J().S("test","env").Raw("env",Native.Spike_Env()).S("origin",m_Origin).S("x",m_X).S("pages",m_Pages).S("unity",Application.unityVersion)
                .S("persistentDataPath",Application.persistentDataPath).S("platform",Application.platform.ToString()).N("targetFrameRate",Application.targetFrameRate));
            m_Query.TryGetValue("run",out string run);
            foreach(string key in (run??"").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries)){
                m_Status="running "+key;
                IEnumerator it=null;
                switch(key){
                    case "a1":it=RangeBasic("same",m_Origin,false);break;
                    case "a2":it=RangeBasic("cross",m_X,false);break;
                    case "a2n":it=CrossNoCors();break;
                    case "a3":it=RangeBasic("pages",m_Pages,true);break;
                    case "a4":it=NativeCost();break;
                    case "a5":it=ScriptHandler();break;
                    case "b1":it=Concurrency(m_Origin,"same");break;
                    case "b1x":it=Concurrency(m_X,"cross");break;
                    case "b1p":it=PagesConcurrency();break;
                    case "s1":it=StreamWhole();break;
                    case "b2":it=CacheMatrix(m_Origin,"same");break;
                    case "b2x":it=CacheMatrix(m_X,"cross");break;
                    case "b2p":it=PagesCache();break;
                    case "c0":it=C0();break;
                    case "c1":it=C1();break;
                    case "c2":it=C2();break;
                    case "c3":it=C3();break;
                    case "c4":it=C4();break;
                    case "c5":it=C5();break;
                }
                if(it==null){Post(new J().S("test","unknown").S("key",key));continue;}
                yield return Safe(key,it);
                Post(new J().S("test","done").S("key",key));
            }
            m_Status="all done";
            Post(new J().S("test","alldone").S("run",run));
        }

        // ----- UnityWebRequest の Range 取得 1 回 -----
        private static string RangeHeader(long start,long end){return end>=0?"bytes="+start+"-"+end:"bytes="+start+"-";}

        private IEnumerator Fetch(string url,long start,long end,Body mode,Res r,byte[] reference=null,bool patterned=true){
            long t0=Stopwatch.GetTimestamp();
            using(UnityWebRequest req=UnityWebRequest.Get(url)){
                if(start>=0){req.SetRequestHeader("Range",RangeHeader(start,end));}
                yield return req.SendWebRequest();
                r.ms=Ms(t0);
                r.code=req.responseCode;r.result=req.result.ToString();r.error=req.error;
                r.contentRange=req.GetResponseHeader("Content-Range");r.contentLength=req.GetResponseHeader("Content-Length");r.acceptRanges=req.GetResponseHeader("Accept-Ranges");
                long off=start<0?0:start;
                if(mode==Body.Bytes){
                    byte[] data=req.downloadHandler?.data;
                    r.len=data==null?0:data.Length;
                    if(data!=null&&(patterned||reference!=null)){r.ok=CheckBytes(data,off,reference);}
                }else if(mode==Body.Native){
                    NativeArray<byte>.ReadOnly nd=req.downloadHandler.nativeData;
                    r.len=nd.Length;
                    if(nd.Length>0&&(patterned||reference!=null)){r.ok=CheckNative(nd,off,reference);}
                }
            }
        }

        private static bool CheckBytes(byte[] d,long off,byte[] reference){
            for(int i=0;i<d.Length;i++){
                byte e=reference!=null?(off+i<reference.Length?reference[off+i]:(byte)0):Pat(off+i);
                if(d[i]!=e){return false;}
            }
            return true;
        }
        private static bool CheckNative(NativeArray<byte>.ReadOnly d,long off,byte[] reference){
            for(int i=0;i<d.Length;i++){
                byte e=reference!=null?(off+i<reference.Length?reference[off+i]:(byte)0):Pat(off+i);
                if(d[i]!=e){return false;}
            }
            return true;
        }

        // ----- サーバーのログ -----
        private IEnumerator ServerReset(string baseUrl){
            using(UnityWebRequest req=UnityWebRequest.Get(baseUrl+"/__reset?r="+Guid.NewGuid().ToString("N"))){yield return req.SendWebRequest();}
        }
        private IEnumerator ServerLog(string baseUrl,Action<LogDump> done){
            using(UnityWebRequest req=UnityWebRequest.Get(baseUrl+"/__log?r="+Guid.NewGuid().ToString("N"))){
                yield return req.SendWebRequest();
                LogDump d=null;
                if(req.result==UnityWebRequest.Result.Success){d=JsonUtility.FromJson<LogDump>(req.downloadHandler.text);}
                done(d);
            }
        }

        // ===== (a1〜a3) Range が 206 で、範囲だけが返るか =====
        private IEnumerator RangeBasic(string label,string baseUrl,bool pages){
            const int size=4194304;
            string url=pages?baseUrl+"?c="+m_Salt:baseUrl+"/d/"+size+".bin?id=a-"+label+"-"+m_Salt;
            byte[] reference=null;
            long total=size;
            if(!pages){yield return ServerReset(baseUrl);}
            if(pages){
                var full=new Res();
                yield return Fetch(url,-1,-1,Body.Bytes,full,null,false);
                Post(Report("a-"+label,"full(no Range)",-1,-1,full,0));
                // 全体の本文を基準にして、あとの範囲取得の中身を突き合わせる
                using(UnityWebRequest req=UnityWebRequest.Get(url+"&ref=1")){yield return req.SendWebRequest();reference=req.downloadHandler.data;}
                total=reference==null?0:reference.Length;
            }
            var cases=new List<(string name,long s,long e,long expectLen)>{
                ("head16K",0,16383,16384),
                ("mid16K",65536,81919,16384),
                ("tail16K",total-16384,total-1,16384),
                ("one-byte",0,0,1),
                ("open-ended",total-1000,-1,1000),
                ("beyond-end(416 expected)",total+1000,total+2000,0),
            };
            foreach(var c in cases){
                var r=new Res();
                yield return Fetch(url,c.s,c.e,Body.Native,r,reference,reference==null);
                Post(Report("a-"+label,c.name,c.s,c.e,r,c.expectLen));
            }
            if(!pages){
                var r=new Res();
                yield return Fetch(url,-1,-1,Body.Native,r,null,false);
                Post(Report("a-"+label,"no-Range full",-1,-1,r,size));
                LogDump dump=null;
                yield return ServerLog(baseUrl,d=>dump=d);
                if(dump!=null){Post(Summarize("a-"+label+"-serverlog",dump));}
            }
        }

        private IEnumerator CrossNoCors(){
            string url=m_X+"/d/65536.bin?cors=0&id=a2n-"+m_Salt;
            var r=new Res();
            yield return Fetch(url,0,16383,Body.Native,r);
            Post(Report("a-cross-nocors","head16K",0,16383,r,16384));
            var r2=new Res();
            yield return Fetch(url+"&n=2",-1,-1,Body.Native,r2,null,false);
            Post(Report("a-cross-nocors","no-Range",-1,-1,r2,65536));
        }

        private J Report(string test,string name,long s,long e,Res r,long expectLen){
            return new J().S("test",test).S("case",name).N("start",s).N("end",e).N("code",r.code).S("result",r.result).S("error",r.error)
                .S("contentRange",r.contentRange).S("contentLength",r.contentLength).S("acceptRanges",r.acceptRanges)
                .N("bodyLen",r.len).N("expectLen",expectLen).B("contentOk",r.ok).N("ms",r.ms);
        }

        private J Summarize(string test,LogDump d){
            int get=0,options=0,partial=0;
            var sb=new StringBuilder("[");
            if(d.log!=null){
                foreach(LogEntry e in d.log){
                    if(e.m=="OPTIONS"){options++;}else{get++;}
                    if(e.status==206){partial++;}
                    if(e.m=="OPTIONS"&&sb.Length<400){sb.Append('"').Append(e.acrh).Append("\",");}
                }
            }
            sb.Append("]");
            return new J().S("test",test).N("get",get).N("options",options).N("status206",partial).N("maxInflight",d.max_inflight).Raw("preflightAcrh",sb.ToString().Replace(",]","]"));
        }

        // ===== (a4) nativeData と byte[] の差 =====
        private IEnumerator NativeCost(){
            const int fileSize=16777216;
            string url=m_Origin+"/d/"+fileSize+".bin?id=a4-"+m_Salt;
            foreach(int size in new[]{65536,1048576,8388608}){
                using(UnityWebRequest req=UnityWebRequest.Get(url+"&s="+size)){
                    req.SetRequestHeader("Range",RangeHeader(0,size-1));
                    yield return req.SendWebRequest();
                    DownloadHandler h=req.downloadHandler;
                    int k=size>=8388608?8:20;
                    byte[] dst=new byte[size];
                    // 1) data（毎回コピー）
                    GC.Collect();
                    int gc0=GC.CollectionCount(0);long mem0=GC.GetTotalMemory(false);long t=Stopwatch.GetTimestamp();
                    int sink=0;
                    for(int i=0;i<k;i++){byte[] b=h.data;sink+=b.Length;}
                    double dataMs=Ms(t)/k;int gcData=GC.CollectionCount(0)-gc0;long memData=GC.GetTotalMemory(false)-mem0;
                    // 2) nativeData（コピー無し。参照を取るだけ）
                    t=Stopwatch.GetTimestamp();
                    for(int i=0;i<k;i++){NativeArray<byte>.ReadOnly nd=h.nativeData;sink+=nd.Length;}
                    double nativeGetMs=Ms(t)/k;
                    // 3) nativeData から自前の byte[] へコピー（再利用バッファ。GC 無し）
                    t=Stopwatch.GetTimestamp();
                    for(int i=0;i<k;i++){h.nativeData.CopyTo(dst);}
                    double nativeCopyMs=Ms(t)/k;
                    // 4) nativeData の先頭 4 バイトだけ読む（Cell のヘッダー判定の想定）
                    t=Stopwatch.GetTimestamp();
                    for(int i=0;i<k*100;i++){NativeArray<byte>.ReadOnly nd=h.nativeData;sink+=nd[0]+nd[1]+nd[2]+nd[3];}
                    double nativeHeadMs=Ms(t)/(k*100);
                    bool okNative=CheckNative(h.nativeData,0,null);
                    bool okBytes=CheckBytes(h.data,0,null);
                    Post(new J().S("test","a4-cost").N("size",size).N("k",k).N("data_ms",dataMs).N("data_gcGen0",gcData).N("data_heapDeltaBytes",memData)
                        .N("nativeGet_ms",nativeGetMs).N("nativeCopyToArray_ms",nativeCopyMs).N("nativeHead4_ms",nativeHeadMs)
                        .B("nativeContentOk",okNative).B("bytesContentOk",okBytes).N("sink",sink));
                }
            }
            // 端から端: 1 MB を 32 回、逐次で受けて「data」「nativeData」を比べる
            foreach(bool native in new[]{false,true,false,true}){
                GC.Collect();
                int gc0=GC.CollectionCount(0);long t0=Stopwatch.GetTimestamp();long bytes=0;int errors=0;
                for(int i=0;i<32;i++){
                    using(UnityWebRequest req=UnityWebRequest.Get(url+"&e2e="+native+"-"+i)){
                        req.SetRequestHeader("Range",RangeHeader(i*1048576L%fileSize,i*1048576L%fileSize+1048575));
                        yield return req.SendWebRequest();
                        if(req.result!=UnityWebRequest.Result.Success||req.responseCode!=206){errors++;continue;}
                        if(native){bytes+=req.downloadHandler.nativeData.Length;}else{bytes+=req.downloadHandler.data.Length;}
                    }
                }
                Post(new J().S("test","a4-e2e").S("mode",native?"nativeData":"data").N("requests",32).N("bytes",bytes).N("errors",errors).N("totalMs",Ms(t0)).N("gcGen0",GC.CollectionCount(0)-gc0));
            }
        }

        // ===== (a5) DownloadHandlerScript の受信が分割されるか（WebGL では本文が貯まってから渡されるのでは、という仮説の検証） =====
        private sealed class ChunkHandler:DownloadHandlerScript{
            public readonly List<int> Sizes=new List<int>();public long Total;public double FirstMs=-1,CompleteMs=-1;public ulong ContentLength;
            private readonly long m_T0=Stopwatch.GetTimestamp();
            public ChunkHandler(byte[] buffer):base(buffer){}
            protected override bool ReceiveData(byte[] data,int dataLength){if(FirstMs<0){FirstMs=Ms(m_T0);}Sizes.Add(dataLength);Total+=dataLength;return true;}
            protected override void ReceiveContentLengthHeader(ulong contentLength){ContentLength=contentLength;}
            protected override void CompleteContent(){CompleteMs=Ms(m_T0);}
        }
        private IEnumerator ScriptHandler(){
            foreach(int size in new[]{262144,8388608}){
                var handler=new ChunkHandler(new byte[65536]);
                using(UnityWebRequest req=new UnityWebRequest(m_Origin+"/d/16777216.bin?id=a5-"+m_Salt+"-"+size+"&delay=0","GET",handler,null)){
                    req.SetRequestHeader("Range",RangeHeader(0,size-1));
                    long t0=Stopwatch.GetTimestamp();
                    UnityWebRequestAsyncOperation op=req.SendWebRequest();
                    int distinct=0;ulong last=ulong.MaxValue;float maxProgress=0;
                    while(!op.isDone){
                        if(req.downloadedBytes!=last){distinct++;last=req.downloadedBytes;}
                        maxProgress=Mathf.Max(maxProgress,req.downloadProgress);
                        yield return null;
                    }
                    int count=handler.Sizes.Count;int maxChunk=0;foreach(int s in handler.Sizes){maxChunk=Math.Max(maxChunk,s);}
                    Post(new J().S("test","a5-script").N("size",size).N("code",req.responseCode).S("result",req.result.ToString()).N("receiveDataCalls",count).N("maxChunk",maxChunk)
                        .N("total",handler.Total).N("contentLengthHeader",handler.ContentLength).N("firstCallbackMs",handler.FirstMs).N("completeMs",handler.CompleteMs).N("wallMs",Ms(t0))
                        .N("distinctDownloadedBytesSamples",distinct).N("maxDownloadProgress",maxProgress));
                }
            }
        }

        // ===== (b1) 同時要求数 =====
        private sealed class PoolStats{public int Done,Errors,Running,Next,Not206;public long Bytes;public readonly List<double> Ms=new List<double>();}

        private IEnumerator Pool(int count,int concurrency,bool callback,Func<int,UnityWebRequest> make,Func<UnityWebRequest,int,bool> accept,PoolStats st){
            if(callback){
                Action launch=null;
                launch=()=>{
                    while(st.Next<count&&st.Running<concurrency){
                        int i=st.Next++;st.Running++;
                        UnityWebRequest req=make(i);long ts=Stopwatch.GetTimestamp();
                        UnityWebRequestAsyncOperation op=req.SendWebRequest();
                        op.completed+=_=>{
                            st.Ms.Add(Ms(ts));
                            if(accept(req,i)){st.Bytes+=req.downloadHandler.nativeData.Length;}else{st.Errors++;if(req.responseCode!=206){st.Not206++;}}
                            req.Dispose();st.Running--;st.Done++;launch();
                        };
                    }
                };
                launch();
                while(st.Done<count){yield return null;}
            }else{
                while(st.Done<count){
                    while(st.Next<count&&st.Running<concurrency){
                        int i=st.Next++;st.Running++;
                        StartCoroutine(PoolJob(make(i),i,accept,st));
                    }
                    yield return null;
                }
            }
        }
        private IEnumerator PoolJob(UnityWebRequest req,int i,Func<UnityWebRequest,int,bool> accept,PoolStats st){
            long ts=Stopwatch.GetTimestamp();
            yield return req.SendWebRequest();
            st.Ms.Add(Ms(ts));
            if(accept(req,i)){st.Bytes+=req.downloadHandler.nativeData.Length;}else{st.Errors++;if(req.responseCode!=206){st.Not206++;}}
            req.Dispose();st.Running--;st.Done++;
        }

        private static double Percentile(List<double> v,double p){if(v.Count==0){return double.NaN;}var c=new List<double>(v);c.Sort();return c[Math.Min(c.Count-1,(int)(p*(c.Count-1)+0.5))];}

        private IEnumerator Concurrency(string baseUrl,string label){
            const int fileSize=16777216;
            // (遅延ms, 同時数, 取得方式 callback/coroutine, チャンク, 個数)
            var runs=new List<(int delay,int conc,bool cb,int chunk,int count,int urlMode)>();
            foreach(int c in new[]{1,4,8,16}){runs.Add((0,c,true,65536,48,0));}
            foreach(int c in new[]{1,4,8,16}){runs.Add((100,c,true,65536,48,0));}
            foreach(int c in new[]{1,4,8}){runs.Add((100,c,false,65536,48,0));}
            foreach(int c in new[]{1,4,8}){runs.Add((0,c,true,1048576,32,0));}
            // 要求ごとに URL のクエリを変える（同じ URL への同時要求がブラウザ側で直列になる、という仮説の検証）
            foreach(int c in new[]{1,4,8,16}){runs.Add((100,c,true,65536,48,2));}
            foreach(int c in new[]{1,4,8}){runs.Add((0,c,true,1048576,32,2));}
            // レーン方式: URL のクエリを (i % 同時数) の少数に限る（CDN のキャッシュ鍵を増やしすぎずに並列化できるか）
            foreach(int c in new[]{4,8,16}){runs.Add((100,c,true,65536,48,1));}
            foreach(var run in runs){
                string id="b1-"+label+"-"+run.delay+"-"+run.conc+"-"+run.cb+"-"+run.chunk+"-"+m_Salt;
                yield return ServerReset(baseUrl);
                var st=new PoolStats();
                int frames0=m_Frames;double ft0=m_FrameTime;long t0=Stopwatch.GetTimestamp();
                int chunk=run.chunk,delay=run.delay;int urlMode=run.urlMode;int lanes=run.conc;
                yield return Pool(run.count,run.conc,run.cb,i=>{
                    var req=UnityWebRequest.Get(baseUrl+"/d/"+fileSize+".bin?id="+id+"&delay="+delay+(urlMode==2?"&q="+i:urlMode==1?"&q=L"+(i%lanes):""));
                    long s=(long)i*chunk%fileSize;
                    req.SetRequestHeader("Range",RangeHeader(s,s+chunk-1));
                    return req;
                },(req,i)=>req.result==UnityWebRequest.Result.Success&&req.responseCode==206&&req.downloadHandler.nativeData.Length==chunk,st);
                double wall=Ms(t0);
                int frames=m_Frames-frames0;double ft=m_FrameTime-ft0;
                LogDump dump=null;
                yield return ServerLog(baseUrl,d=>dump=d);
                Post(new J().S("test","b1-"+label).N("delayMs",run.delay).N("concurrency",run.conc).S("mode",run.cb?"completed-callback":"coroutine").N("chunk",run.chunk).N("count",run.count).S("urlMode",run.urlMode==0?"same-url":run.urlMode==1?"lane":"unique-query")
                    .N("wallMs",wall).N("reqPerSec",run.count*1000.0/wall).N("MBps",st.Bytes/1048576.0/(wall/1000.0)).N("errors",st.Errors).N("not206",st.Not206)
                    .N("p50Ms",Percentile(st.Ms,0.5)).N("p95Ms",Percentile(st.Ms,0.95)).N("fps",frames/Math.Max(0.001,ft))
                    .N("serverMaxInflight",dump==null?-1:dump.max_inflight).N("serverGet",dump?.log==null?-1:CountGets(dump)).N("serverOptions",dump?.log==null?-1:dump.log.Length-CountGets(dump)));
            }
        }
        private static int CountGets(LogDump d){int n=0;foreach(LogEntry e in d.log){if(e.m!="OPTIONS"){n++;}}return n;}

        private IEnumerator PagesConcurrency(){
            // Pages（HTTP/2 想定）。小さな範囲を連続で取る。URL ごとにクエリを変えて前回のキャッシュを避ける。
            const int chunk=8192;const int count=48;
            foreach(int urlMode in new[]{0,1,2})
            foreach(int conc in new[]{1,4,8,16}){
                string url=m_Pages+"?b1p="+conc+"-"+Guid.NewGuid().ToString("N");
                var st=new PoolStats();long t0=Stopwatch.GetTimestamp();
                yield return Pool(count,conc,true,i=>{
                    var req=UnityWebRequest.Get(urlMode==2?url+"&q="+i:urlMode==1?url+"&q=L"+(i%conc):url);
                    long s=(long)i*chunk;
                    req.SetRequestHeader("Range",RangeHeader(s,s+chunk-1));
                    return req;
                },(req,i)=>req.result==UnityWebRequest.Result.Success&&req.responseCode==206&&req.downloadHandler.nativeData.Length==chunk,st);
                double wall=Ms(t0);
                Post(new J().S("test","b1-pages").S("urlMode",urlMode==0?"same-url":urlMode==1?"lane":"unique-query").N("concurrency",conc).N("chunk",chunk).N("count",count).N("wallMs",wall).N("reqPerSec",count*1000.0/wall)
                    .N("errors",st.Errors).N("not206",st.Not206).N("p50Ms",Percentile(st.Ms,0.5)).N("p95Ms",Percentile(st.Ms,0.95)).Raw("resource",ResourceSample(url)));
            }
        }
        // ===== (s1) 実 Pages などの 1 ファイル（?pages= で指定、中身は Pat パターン）を 64 KB の Range で全部取り、中身を検証して所要時間を測る =====
        private IEnumerator StreamWhole(){
            long size=8388608;
            if(m_Query.TryGetValue("size",out string sz)){long.TryParse(sz,out size);}
            const int chunk=65536;
            int count=(int)(size/chunk);
            foreach(int urlMode in new[]{0,1})
            foreach(int conc in new[]{1,4,8,1,4,8}){
                string url=m_Pages+(m_Pages.Contains("?")?"&":"?")+"s1="+conc+"-"+Guid.NewGuid().ToString("N");
                var st=new PoolStats();long t0=Stopwatch.GetTimestamp();int bad=0;
                yield return Pool(count,conc,true,i=>{
                    var req=UnityWebRequest.Get(urlMode==1?url+"&q=L"+(i%conc):url);
                    req.SetRequestHeader("Range",RangeHeader((long)i*chunk,(long)i*chunk+chunk-1));
                    return req;
                },(req,i)=>{
                    bool ok=req.result==UnityWebRequest.Result.Success&&req.responseCode==206&&req.downloadHandler.nativeData.Length==chunk;
                    if(ok&&!CheckNative(req.downloadHandler.nativeData,(long)i*chunk,null)){bad++;ok=false;}
                    return ok;
                },st);
                double wall=Ms(t0);
                Post(new J().S("test","s1-stream").S("urlMode",urlMode==0?"same-url":"lane").N("concurrency",conc).N("chunk",chunk).N("count",count).N("wallMs",wall)
                    .N("MBps",st.Bytes/1048576.0/(wall/1000.0)).N("errors",st.Errors).N("not206",st.Not206).N("contentMismatch",bad).N("p50Ms",Percentile(st.Ms,0.5)).N("p95Ms",Percentile(st.Ms,0.95)));
            }
        }

        private static string ResourceSample(string needle){
            string s=Native.Spike_ResourceInfo(needle);
            return s!=null&&s.Length>600?"[]":s;
        }

        // ===== (b2) ブラウザの HTTP キャッシュが 206 を保持するか =====
        private IEnumerator CacheMatrix(string baseUrl,string label){
            var variants=new List<(string name,string cc,bool etag)>{
                ("no-store","no-store",false),
                ("no-header","none",false),
                ("max-age=3600","max-age=3600",false),
                ("max-age=3600+etag","max-age=3600",true),
                ("public,max-age=31536000,immutable","public, max-age=31536000, immutable",false),
            };
            if(label=="cross"){variants=new List<(string,string,bool)>{variants[2],variants[4]};}
            const int size=1048576;
            foreach(var v in variants){
                string id="b2-"+label+"-"+Guid.NewGuid().ToString("N");
                string url=baseUrl+"/d/"+size+".bin?id="+id+"&cc="+Uri.EscapeDataString(v.cc)+"&etag="+(v.etag?1:0);
                yield return ServerReset(baseUrl);
                var steps=new List<(string name,long s,long e)>{
                    ("R1 0-16383",0,16383),("R1' 0-16383 again",0,16383),("R2 16384-32767",16384,32767),("R1'' 0-16383 after 1s",0,16383),
                    ("FULL no Range",-1,-1),("R1''' 0-16383 after full",0,16383),("R3 1000-2000 (inside full)",1000,2000),
                };
                var results=new StringBuilder("[");
                int prevServer=0;
                for(int i=0;i<steps.Count;i++){
                    if(steps[i].name.Contains("after 1s")){float until=Time.realtimeSinceStartup+1f;while(Time.realtimeSinceStartup<until){yield return null;}}
                    var r=new Res();
                    yield return Fetch(url,steps[i].s,steps[i].e,Body.Native,r,null,false);
                    LogDump dump=null;
                    yield return ServerLog(baseUrl,d=>dump=d);
                    int serverNow=dump?.log==null?-1:dump.log.Length;
                    bool hitServer=serverNow>prevServer;
                    prevServer=serverNow;
                    if(i>0){results.Append(',');}
                    results.Append(new J().S("step",steps[i].name).N("code",r.code).N("bodyLen",r.len).N("ms",r.ms).B("reachedServer",hitServer).ToString());
                }
                results.Append("]");
                Post(new J().S("test","b2-"+label).S("variant",v.name).S("cc",v.cc).B("etag",v.etag).Raw("steps",results.ToString()).Raw("resource",ResourceSample(id)));
            }
        }

        private IEnumerator PagesCache(){
            string url=m_Pages+"?b2p="+Guid.NewGuid().ToString("N");
            var steps=new List<(string name,long s,long e)>{
                ("R1 0-16383",0,16383),("R1' 0-16383 again",0,16383),("R2 16384-32767",16384,32767),("FULL no Range",-1,-1),("R1'' 0-16383 after full",0,16383),("R3 1000-2000 (inside full)",1000,2000),
            };
            var results=new StringBuilder("[");
            for(int i=0;i<steps.Count;i++){
                var r=new Res();
                yield return Fetch(url,steps[i].s,steps[i].e,Body.Native,r,null,false);
                if(i>0){results.Append(',');}
                results.Append(new J().S("step",steps[i].name).N("code",r.code).N("bodyLen",r.len).N("ms",r.ms).ToString());
            }
            results.Append("]");
            Post(new J().S("test","b2-pages").Raw("steps",results.ToString()).Raw("resource",ResourceSample(url)));
        }

        // ===== (c) persistentDataPath と FS.syncfs =====
        private string SpikeDir(){return Path.Combine(Application.persistentDataPath,"spike");}

        private IEnumerator WaitSeconds(float s){float until=Time.realtimeSinceStartup+s;while(Time.realtimeSinceStartup<until){yield return null;}}

        private IEnumerator SyncFs(Action<int,double,string> done){
            Native.Spike_SyncFsStart();
            float timeout=Time.realtimeSinceStartup+120f;
            while(Native.Spike_SyncFsState()==0&&Time.realtimeSinceStartup<timeout){yield return null;}
            done(Native.Spike_SyncFsState(),Native.Spike_SyncFsMs(),Native.Spike_SyncFsError());
        }

        private IEnumerator IdbList(string tag){
            Native.Spike_IdbListStart();
            float timeout=Time.realtimeSinceStartup+10f;
            string s="";
            while(Time.realtimeSinceStartup<timeout){s=Native.Spike_IdbListGet();if(!string.IsNullOrEmpty(s)){break;}yield return null;}
            Post(new J().S("test","c-idb").S("tag",tag).Raw("idb",s));
        }

        private J FileState(string tag,string name,int expectSize){
            string path=Path.Combine(SpikeDir(),name);
            bool exists=File.Exists(path);
            long len=-1;bool ok=false;
            if(exists){
                byte[] b=File.ReadAllBytes(path);
                len=b.Length;ok=b.Length==expectSize&&CheckBytes(b,0,null);
            }
            return new J().S("test","c-file").S("tag",tag).S("name",name).B("exists",exists).N("length",len).B("contentOk",ok);
        }

        private IEnumerator C0(){
            if(Directory.Exists(SpikeDir())){Directory.Delete(SpikeDir(),true);}
            int state=0;double ms=0;string err="";
            yield return SyncFs((s,m,e)=>{state=s;ms=m;err=e;});
            Post(new J().S("test","c0-clean").N("syncState",state).N("syncMs",ms).S("syncErr",err));
            yield return IdbList("c0-after-clean");
        }

        // c1: 書くだけ（syncfs を呼ばない）。待ってから IndexedDB の中身を見る。次はページを読み込み直して c2。
        private IEnumerator C1(){
            Directory.CreateDirectory(SpikeDir());
            File.WriteAllBytes(Path.Combine(SpikeDir(),"c_nosync.bin"),MakePattern(1048576));
            Post(FileState("c1-after-write","c_nosync.bin",1048576));
            Native.Spike_StorageEstimateStart();
            yield return WaitSeconds(8f);
            Post(new J().S("test","c1-storage").Raw("estimate",Native.Spike_StorageEstimateGet()));
            yield return IdbList("c1-8s-after-write-no-sync");
        }

        // c2: 読み込み直した直後。syncfs 無しで書いたファイルが残っているか。そのあと別ファイルを書いて syncfs を呼ぶ。
        private IEnumerator C2(){
            Post(FileState("c2-reload","c_nosync.bin",1048576));
            yield return IdbList("c2-reload");
            Directory.CreateDirectory(SpikeDir());
            File.WriteAllBytes(Path.Combine(SpikeDir(),"c_sync.bin"),MakePattern(1048576));
            int state=0;double ms=0;string err="";
            yield return SyncFs((s,m,e)=>{state=s;ms=m;err=e;});
            Post(new J().S("test","c2-sync").N("syncState",state).N("syncMs",ms).S("syncErr",err));
            yield return IdbList("c2-after-sync");
        }

        // c3: 2 回目の読み込み直し。syncfs を呼んだファイルは残るか。
        private IEnumerator C3(){
            Post(FileState("c3-reload","c_nosync.bin",1048576));
            Post(FileState("c3-reload","c_sync.bin",1048576));
            yield return IdbList("c3-reload");
        }

        // c5: c4 の後にページを読み込み直した状態で、c4 が syncfs した大きなファイルが全部残っているか
        private IEnumerator C5(){
            foreach(int mb in new[]{1,16,64}){Post(FileState("c5-reload","c_size_"+mb+"mb.bin",mb*1048576));}
            Post(FileState("c5-reload","c_tiny_0.bin",1024));
            Post(FileState("c5-reload","c_tiny_1.bin",1024));
            Native.Spike_StorageEstimateStart();
            yield return WaitSeconds(1f);
            Post(new J().S("test","c5-storage").Raw("estimate",Native.Spike_StorageEstimateGet()));
        }

        // c4: syncfs の所要時間とサイズ・差分の関係
        private IEnumerator C4(){
            Directory.CreateDirectory(SpikeDir());
            foreach(int mb in new[]{1,16,64}){
                string name="c_size_"+mb+"mb.bin";
                long tw=Stopwatch.GetTimestamp();
                File.WriteAllBytes(Path.Combine(SpikeDir(),name),MakePattern(mb*1048576));
                double writeMs=Ms(tw);
                int state=0;double ms=0;string err="";
                yield return SyncFs((s,m,e)=>{state=s;ms=m;err=e;});
                Post(new J().S("test","c4-size").N("MB",mb).N("fileWriteMs",writeMs).N("syncMs",ms).N("syncState",state).S("syncErr",err));
            }
            // 既存の約 81 MB を抱えたまま、1 KB のファイルを足して sync（差分だけなら速いはず）
            for(int n=0;n<2;n++){
                File.WriteAllBytes(Path.Combine(SpikeDir(),"c_tiny_"+n+".bin"),MakePattern(1024));
                int state=0;double ms=0;string err="";
                yield return SyncFs((s,m,e)=>{state=s;ms=m;err=e;});
                Post(new J().S("test","c4-tiny-with-81MB-resident").N("n",n).N("syncMs",ms).N("syncState",state).S("syncErr",err));
            }
            // 読み出し: 書いた 64 MB を読み戻す時間
            long tr=Stopwatch.GetTimestamp();
            byte[] b=File.ReadAllBytes(Path.Combine(SpikeDir(),"c_size_64mb.bin"));
            Post(new J().S("test","c4-read64MB").N("ms",Ms(tr)).N("len",b.Length));
            Native.Spike_StorageEstimateStart();
            yield return WaitSeconds(1f);
            Post(new J().S("test","c4-storage").Raw("estimate",Native.Spike_StorageEstimateGet()));
        }
    }
}
