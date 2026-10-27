using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Omni.Streaming;
using Omni.Streaming.Unity;
using UnityEngine;
using UnityEngine.Networking;

namespace Omni.SolarSystem.Surface{
    /// <summary>content.json の準備中も pack の番号を固定し、準備後に検証済み chunk へ範囲 read を委譲する。</summary>
    public sealed class SolarContentSource:IByteSource,IDisposable{
        [Serializable] private sealed class Manifest{public int version,chunkBytes;public Chunk[] chunks;public FileEntry[] files;}
        [Serializable] private sealed class Chunk{public string path,sha256;public int bytes;}
        [Serializable] private sealed class FileEntry{public string path;public long bytes;public int[] chunks;}

        private readonly string m_Location;
        private readonly string[] m_Packs;
        private readonly bool m_Http;
        private readonly HashSet<WaitingRequest> m_Waiting=new HashSet<WaitingRequest>();
        private Task<string> m_FileTask;
        private UnityWebRequest m_WebRequest;
        private UnityWebRequestAsyncOperation m_WebOperation;
        private ChunkedByteSource m_Chunks;
        private string m_Error;
        private bool m_Disposed;

        public ByteSourceInfo Info=>new ByteSourceInfo("solar-content",true,SolarSurfaceStreaming.ConcurrentRequests);
        public string Error=>m_Error;

        public SolarContentSource(string manifestLocation,IReadOnlyList<string> packPaths){
            if(string.IsNullOrWhiteSpace(manifestLocation)){throw new ArgumentException("A content manifest location is required.",nameof(manifestLocation));}
            if(packPaths==null){throw new ArgumentNullException(nameof(packPaths));}
            m_Location=manifestLocation.Trim();
            m_Http=Uri.TryCreate(m_Location,UriKind.Absolute,out Uri uri)&&(uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps);
            if(!m_Http&&Uri.TryCreate(m_Location,UriKind.Absolute,out uri)&&uri.IsFile){m_Location=uri.LocalPath;}
            m_Packs=new string[packPaths.Count];
            for(int i=0;i<m_Packs.Length;i++){
                if(!SafeRelativePath(packPaths[i])){throw new ArgumentException("Invalid logical pack path.",nameof(packPaths));}
                m_Packs[i]=packPaths[i];
            }
        }

        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            if(m_Disposed){return CompletedByteRequest.Failure("content source disposed");}
            if(pool==null){throw new ArgumentNullException(nameof(pool));}
            if(location.Container<0||location.Container>=m_Packs.Length){return CompletedByteRequest.Failure("unknown logical pack");}
            var request=new WaitingRequest(this,location,pool);
            m_Waiting.Add(request);
            return request;
        }

        private void PollManifest(){
            if(m_Disposed||m_Chunks!=null||m_Error!=null){return;}
            try{
                if(m_Http){
                    if(m_WebRequest==null){m_WebRequest=UnityWebRequest.Get(m_Location);m_WebRequest.timeout=60;m_WebOperation=m_WebRequest.SendWebRequest();return;}
                    if(!m_WebOperation.isDone){return;}
                    if(m_WebRequest.result!=UnityWebRequest.Result.Success){throw new IOException(m_WebRequest.error);}
                    string json=m_WebRequest.downloadHandler.text;
                    m_WebRequest.Dispose();m_WebRequest=null;m_WebOperation=null;
                    Register(json);
                }else{
                    if(m_FileTask==null){string path=m_Location;m_FileTask=Task.Run(()=>File.ReadAllText(path));return;}
                    if(!m_FileTask.IsCompleted){return;}
                    string json=m_FileTask.GetAwaiter().GetResult();m_FileTask=null;
                    Register(json);
                }
            }catch(Exception error){m_Error="content manifest: "+error.Message;m_WebRequest?.Dispose();m_WebRequest=null;m_WebOperation=null;}
        }

        private void Register(string json){
            Manifest manifest=JsonUtility.FromJson<Manifest>(json);
            if(manifest==null||manifest.version!=1||manifest.chunkBytes<1||manifest.chunkBytes>4*1024*1024||manifest.chunks==null||manifest.files==null){throw new InvalidDataException("Unsupported or incomplete content manifest.");}
            IByteSource inner=m_Http?(IByteSource)new HttpByteSource(SolarSurfaceStreaming.ConcurrentRequests,wholeFiles:true):new FileByteSource();
            var chunks=new ContentChunk[manifest.chunks.Length];
            string root=m_Http?null:Path.GetDirectoryName(Path.GetFullPath(m_Location));
            var baseUri=m_Http?new Uri(m_Location):null;
            for(int i=0;i<chunks.Length;i++){
                Chunk item=manifest.chunks[i];
                if(item==null||!SafeRelativePath(item.path)||item.bytes<1||item.bytes>manifest.chunkBytes){throw new InvalidDataException("Invalid chunk entry.");}
                string location=m_Http?new Uri(baseUri,item.path).AbsoluteUri:Path.Combine(root,item.path.Replace('/',Path.DirectorySeparatorChar));
                int container=m_Http?((HttpByteSource)inner).Add(location):((FileByteSource)inner).Add(location);
                chunks[i]=new ContentChunk(container,item.bytes,item.sha256);
            }
            var files=new Dictionary<string,FileEntry>(StringComparer.Ordinal);
            foreach(FileEntry file in manifest.files){
                if(file==null||!SafeRelativePath(file.path)||file.bytes<0||file.chunks==null||files.ContainsKey(file.path)){throw new InvalidDataException("Invalid or duplicate file entry.");}
                files.Add(file.path,file);
            }
            var source=new ChunkedByteSource(inner,chunks,new ArrayBufferPool(0),32L*1024*1024,SolarSurfaceStreaming.ConcurrentRequests);
            try{
                for(int i=0;i<m_Packs.Length;i++){
                    if(!files.TryGetValue(m_Packs[i],out FileEntry file)){throw new InvalidDataException("Missing pack: "+m_Packs[i]);}
                    if(source.Add(file.bytes,manifest.chunkBytes,file.chunks)!=i){throw new InvalidDataException("Pack registration order changed.");}
                }
                m_Chunks=source;
            }catch{source.Dispose();throw;}
        }

        private static bool SafeRelativePath(string path){
            if(string.IsNullOrEmpty(path)||path[0]=='/'||path.IndexOfAny(new[]{'\\',':','?','#','%','<','>','"','|','*'})>=0){return false;}
            // Uri が除去する制御文字、Windows が正規化する末尾の空白と dot を先に拒否する。
            foreach(char value in path){if(char.IsControl(value)){return false;}}
            foreach(string part in path.Split('/')){
                if(part.Length==0||part=="."||part==".."||char.IsWhiteSpace(part[0])||char.IsWhiteSpace(part[part.Length-1])||part[part.Length-1]=='.'){return false;}
            }
            return true;
        }

        private void StopManifestRead(){
            m_WebRequest?.Abort();m_WebRequest?.Dispose();m_WebRequest=null;m_WebOperation=null;
            if(m_FileTask!=null){m_FileTask.ContinueWith(task=>{var ignored=task.Exception;},TaskContinuationOptions.OnlyOnFaulted);m_FileTask=null;}
        }

        public void Dispose(){
            if(m_Disposed){return;}m_Disposed=true;
            StopManifestRead();
            foreach(WaitingRequest request in new List<WaitingRequest>(m_Waiting)){request.Cancel();}
            m_Chunks?.Dispose();m_Chunks=null;
        }

        private sealed class WaitingRequest:IByteRequest{
            private readonly SolarContentSource m_Owner;
            private readonly ByteLocation m_Location;
            private readonly BufferPool m_Pool;
            private IByteRequest m_Inner;
            private string m_Error;
            private bool m_Done;
            public WaitingRequest(SolarContentSource owner,in ByteLocation location,BufferPool pool){m_Owner=owner;m_Location=location;m_Pool=pool;}
            private void Advance(){
                if(m_Done){return;}
                if(m_Inner!=null){
                    if(m_Inner.IsDone&&!m_Inner.IsSuccess){Fail(m_Inner.Error??"content read failed");}
                    return;
                }
                if(m_Owner.m_Disposed){Fail("content source disposed");return;}
                m_Owner.PollManifest();
                if(m_Owner.m_Error!=null){Fail(m_Owner.m_Error);return;}
                if(m_Owner.m_Chunks!=null){m_Inner=m_Owner.m_Chunks.Begin(m_Location,m_Pool);Advance();}
            }
            // Catalog は失敗要求を Cancel せず捨てるため、失敗の終端で所有者の追跡から外す。
            private void Fail(string reason){
                m_Error=reason;m_Done=true;m_Inner?.Cancel();m_Inner=null;m_Owner.m_Waiting.Remove(this);
                // 他の利用者がいなければ manifest の native buffer を保持し続けない。
                if(m_Owner.m_Waiting.Count==0&&m_Owner.m_Chunks==null){m_Owner.StopManifestRead();}
            }
            public bool IsDone{get{Advance();return m_Done||m_Inner!=null&&m_Inner.IsDone;}}
            public bool IsSuccess{get{Advance();return !m_Done&&m_Inner!=null&&m_Inner.IsSuccess;}}
            public string Error{get{Advance();return m_Error??m_Inner?.Error;}}
            public long ReceivedBytes=>m_Inner?.ReceivedBytes??0;
            public PooledBuffer TakeResult(){Advance();if(m_Done||m_Inner==null||!m_Inner.IsDone||!m_Inner.IsSuccess){throw new InvalidOperationException("No completed content read.");}PooledBuffer result=m_Inner.TakeResult();m_Done=true;m_Owner.m_Waiting.Remove(this);return result;}
            public void Cancel(){if(m_Done){return;}Fail("canceled");}
        }
    }
}
