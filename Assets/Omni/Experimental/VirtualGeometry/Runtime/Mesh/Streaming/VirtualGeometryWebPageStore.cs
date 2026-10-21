using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace VirtualizedGeometry{
    /// <summary>
    /// WebGL では File を使えない(StreamingAssets は URL)。page archive を HTTP の Range 要求で、必要な page の範囲だけ取る。
    /// サーバーが Range を無視して全体(200)を返す場合は、返ってきた全体から範囲を切り出す。
    /// </summary>
    public sealed class VirtualGeometryWebPageStore:IVirtualGeometryPageStore{
        private readonly string url;private readonly VirtualGeometryStreamMetadata metadata;
        private long bytesRead;
        public long BytesRead=>Interlocked.Read(ref this.bytesRead);
        public VirtualGeometryWebPageStore(string url,VirtualGeometryStreamMetadata metadata){this.url=url;this.metadata=metadata;}

        public async Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken token){
            if(page<0||page>=this.metadata.Pages.Length){throw new InvalidDataException("Requested page is outside metadata.");}
            var descriptor=this.metadata.Pages[page];
            byte[] bytes=await VirtualGeometryWebRange.GetAsync(this.url,descriptor.Offset,descriptor.ByteCount,token);
            Interlocked.Add(ref this.bytesRead,bytes.Length);
            token.ThrowIfCancellationRequested();
            return VirtualGeometryStreamCodec.DecodePayload(bytes,descriptor,this.metadata);
        }
    }

    /// <summary>HTTP の Range 要求で、url の [offset, offset+count) を非同期に取る(UnityWebRequest。WebGL でも動く)。</summary>
    internal static class VirtualGeometryWebRange{
        public static Task<byte[]> GetAsync(string url,long offset,int count,CancellationToken token){
            var completion=new TaskCompletionSource<byte[]>();
            var request=UnityWebRequest.Get(url);
            request.SetRequestHeader("Range","bytes="+offset+"-"+(offset+count-1));
            UnityWebRequestAsyncOperation operation=request.SendWebRequest();
            CancellationTokenRegistration registration=default;
            if(token.CanBeCanceled){registration=token.Register(()=>{if(!request.isDone){request.Abort();}});}
            operation.completed+=_=>{
                try{
                    registration.Dispose();
                    if(request.result!=UnityWebRequest.Result.Success){
                        if(token.IsCancellationRequested){completion.TrySetCanceled();}
                        else{completion.TrySetException(new IOException("Range request failed: "+request.error+" ("+url+")"));}
                        return;
                    }
                    byte[] data=request.downloadHandler.data;
                    if(request.responseCode==206&&data.Length==count){completion.TrySetResult(data);}
                    else if(request.responseCode==200&&data.LongLength>=offset+count){
                        // Range を無視して全体を返したサーバー。
                        byte[] slice=new byte[count];Array.Copy(data,offset,slice,0,count);completion.TrySetResult(slice);
                    }else{completion.TrySetException(new IOException("Unexpected Range response "+request.responseCode+" with "+(data?.Length??0)+" bytes for "+count+" requested ("+url+")"));}
                }catch(Exception error){completion.TrySetException(error);}
                finally{request.Dispose();}
            };
            return completion.Task;
        }
    }

    /// <summary>page archive(streaming 形式)の先頭から metadata を取り、streaming の controller を作るための入力を返す。</summary>
    public sealed class VirtualGeometryWebArchive{
        public VirtualGeometryStreamMetadata Metadata{get;}
        public VirtualGeometryWebPageStore Store{get;}
        public string Url{get;}
        private VirtualGeometryWebArchive(string url,VirtualGeometryStreamMetadata metadata){
            this.Url=url;this.Metadata=metadata;this.Store=new VirtualGeometryWebPageStore(url,metadata);
        }

        private static readonly Dictionary<string,Task<VirtualGeometryWebArchive>> inFlight=new Dictionary<string,Task<VirtualGeometryWebArchive>>();

        /// <summary>同じ url の読み込みは 1 つにまとめる。終わったら登録を外す(次の呼び出しは取り直す)。</summary>
        public static Task<VirtualGeometryWebArchive> OpenAsync(string url){
            if(inFlight.TryGetValue(url,out var running)){return running;}
            Task<VirtualGeometryWebArchive> task=OpenCoreAsync(url);
            inFlight[url]=task;
            task.ContinueWith(_=>{inFlight.Remove(url);},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            return task;
        }

        private static async Task<VirtualGeometryWebArchive> OpenCoreAsync(string url){
            byte[] header=await VirtualGeometryWebRange.GetAsync(url,0,VirtualGeometryStreamCodec.HeaderBytes,CancellationToken.None);
            if(BitConverter.ToUInt32(header,0)!=VirtualGeometryPageCodec.Magic||!VirtualGeometryStreamCodec.IsSupportedVersion(BitConverter.ToUInt32(header,4))){
                throw new InvalidDataException("WebGL では streaming 形式の page archive だけを読めます: "+url);
            }
            int metadataSize=BitConverter.ToInt32(header,12);long fileBytes=BitConverter.ToInt64(header,16);
            if(metadataSize<VirtualGeometryStreamCodec.HeaderBytes||metadataSize>64*1024*1024){throw new InvalidDataException("Invalid metadata size in the page archive header.");}
            byte[] metadataBytes=await VirtualGeometryWebRange.GetAsync(url,0,metadataSize,CancellationToken.None);
            VirtualGeometryStreamMetadata metadata=VirtualGeometryStreamCodec.ReadMetadata(new MemoryStream(metadataBytes,false),fileBytes);
            return new VirtualGeometryWebArchive(url,metadata);
        }
    }
}
