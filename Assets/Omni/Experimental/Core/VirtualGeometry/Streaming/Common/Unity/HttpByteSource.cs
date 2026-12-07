using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace Omni.Streaming.Unity{
    /// <summary>
    /// HTTP(S) の取得元(UnityWebRequest)。Container は <see cref="Add"/> した URL の番号。範囲は Range ヘッダーで取る(サーバーが 206 を返すこと)。
    /// サーバーが Range を無視して 200 で全体を返した場合は、全体から要求の範囲を切り出して使う(毎回全体を取るので、警告を1回出す)。
    /// WebGL(ブラウザ)では別のオリジンの URL は CORS が通るサーバーに限る。どの URL を使うかは利用者(プロファイル)が決める。
    /// 独立chunkはwholeFilesを明示し、RangeなしGETで全body長を照合する。従来の範囲取得は既定のまま維持する。
    /// 取得した中身は、プールのバッファへコピーして渡す(UnityWebRequest の寿命と切り離すため)。
    /// </summary>
    public sealed class HttpByteSource:IByteSource{
        private readonly List<string> urls=new List<string>();
        private readonly int preferredConcurrency;
        private readonly bool wholeFiles;
        private bool warnedRangeIgnored;
        private int laneCursor;

        /// <summary>1回の要求の期限(秒)。0 は Unity の既定。</summary>
        public int TimeoutSeconds=60;

        /// <summary>
        /// 0 より大きいと、要求の URL に ?omni-lane=N(N は 0〜LaneCount−1 を順に回す)を足す。ブラウザは同じ URL への Range 違いの同時要求を直列に処理する
        /// (WebGPU ビルドの実測、DevelopmentDocs/Plans/StreamingSpike.md)ので、URL を変えて並列にする。サーバーが無視するクエリ(静的なファイル配信)でだけ使う。
        /// 既定は 0(足さない。GitHub Pages のように、URL ごとの別ファイル(面ごとの pack)で並列になる配信では不要)。
        /// </summary>
        public int LaneCount;

        /// <summary>wholeFiles=true は独立ファイルの完全取得。offset=0・HTTP200・復号後byte長一致を要求し、Rangeを送らない。</summary>
        public HttpByteSource(int preferredConcurrency=6,bool wholeFiles=false){
            this.preferredConcurrency=Math.Max(1,preferredConcurrency);
            this.wholeFiles=wholeFiles;
        }

        public ByteSourceInfo Info=>new ByteSourceInfo("http",true,this.preferredConcurrency);

        public int Add(string url){
            if(string.IsNullOrEmpty(url)){throw new ArgumentException("A url is required.",nameof(url));}
            this.urls.Add(url);
            return this.urls.Count-1;
        }

        public string UrlOf(int container)=>container>=0&&container<this.urls.Count?this.urls[container]:null;

        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            if(location.Container<0||location.Container>=this.urls.Count){return CompletedByteRequest.Failure("unknown container "+location.Container);}
            if(this.wholeFiles&&location.Offset!=0){return CompletedByteRequest.Failure("whole-file requests require offset zero");}
            if(location.Length==0){return CompletedByteRequest.Success(pool.Rent(0));}
            string url=this.urls[location.Container];
            if(this.LaneCount>0){
                url+=(url.IndexOf('?')>=0?"&":"?")+"omni-lane="+(this.laneCursor++%this.LaneCount);
            }
            UnityWebRequest request=UnityWebRequest.Get(url);
            if(!this.wholeFiles){request.SetRequestHeader("Range","bytes="+location.Offset+"-"+(location.End-1));}
            if(this.TimeoutSeconds>0){request.timeout=this.TimeoutSeconds;}
            UnityWebRequestAsyncOperation operation=request.SendWebRequest();
            return new HttpRequest(this,request,operation,location,pool);
        }

        private void WarnRangeIgnored(string url){
            if(this.warnedRangeIgnored){return;}
            this.warnedRangeIgnored=true;
            Debug.LogWarning("[OmniStreaming] The server ignored the Range header (HTTP 200) for "+url+". The whole file is downloaded for every request.");
        }

        private sealed class HttpRequest:IByteRequest{
            private readonly HttpByteSource owner;
            private UnityWebRequest request;
            private readonly UnityWebRequestAsyncOperation operation;
            private readonly ByteLocation location;
            private readonly BufferPool pool;
            private bool canceled;
            private bool evaluated;
            private string error;
            private bool success;
            private bool taken;

            public HttpRequest(HttpByteSource owner,UnityWebRequest request,UnityWebRequestAsyncOperation operation,in ByteLocation location,BufferPool pool){
                this.owner=owner;this.request=request;this.operation=operation;this.location=location;this.pool=pool;
            }

            public bool IsDone=>this.canceled||this.operation.isDone;
            public bool IsSuccess{get{this.Evaluate();return this.success;}}
            public string Error{get{this.Evaluate();return this.error;}}
            public long ReceivedBytes=>this.request!=null?(long)this.request.downloadedBytes:0;

            private void Evaluate(){
                if(this.evaluated||!this.IsDone){return;}
                this.evaluated=true;
                if(this.canceled){this.error="canceled";return;}
                if(this.request.result!=UnityWebRequest.Result.Success){
                    this.error=string.IsNullOrEmpty(this.request.error)?"request failed":this.request.error;
                    return;
                }
                long code=this.request.responseCode;
                int body=this.request.downloadHandler.nativeData.Length;
                if(this.owner.wholeFiles){
                    if(code!=200){this.error="whole-file HTTP "+code;return;}
                    if(body!=this.location.Length){this.error="whole-file length mismatch: "+body+" of "+this.location.Length+" bytes";return;}
                    this.success=true;
                    return;
                }
                if(code==206){
                    if(body!=this.location.Length){this.error="short read: "+body+" of "+this.location.Length+" bytes";return;}
                    this.success=true;
                }else if(code==200){
                    // Range を無視して全体を返した。要求の範囲が全体に収まるなら切り出す。
                    if(this.location.End>body){this.error="range "+this.location+" is outside the "+body+" bytes the server returned";return;}
                    this.owner.WarnRangeIgnored(this.request.url);
                    this.success=true;
                }else{
                    this.error="HTTP "+code;
                }
            }

            public PooledBuffer TakeResult(){
                this.Evaluate();
                if(!this.success||this.taken){throw new InvalidOperationException("The request has no result.");}
                this.taken=true;
                NativeArray<byte>.ReadOnly data=this.request.downloadHandler.nativeData;
                long code=this.request.responseCode;
                int start=this.owner.wholeFiles||code==206?0:(int)this.location.Offset;
                PooledBuffer buffer=this.pool.Rent(this.location.Length);
                data.AsReadOnlySpan().Slice(start,this.location.Length).CopyTo(buffer.Memory.Span);
                this.Dispose();
                return buffer;
            }

            public void Cancel(){
                if(this.canceled){return;}
                this.canceled=true;
                if(this.request==null){return;}
                if(!this.operation.isDone){this.request.Abort();}
                this.Dispose();
            }

            private void Dispose(){
                this.request?.Dispose();
                this.request=null;
            }
        }
    }
}
