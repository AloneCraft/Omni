using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Omni.Streaming{
    /// <summary>1個の独立した配信ファイル。ContainerはHTTP/FileByteSourceへ登録した番号。</summary>
    public readonly struct ContentChunk{
        public readonly int Container,Length;
        public readonly string Sha256;
        public ContentChunk(int container,int length,string sha256){
            if(container<0||length<1||length>4*1024*1024||sha256==null||sha256.Length!=64){throw new ArgumentException("Invalid content chunk");}
            foreach(char c in sha256){if(!Uri.IsHexDigit(c)){throw new ArgumentException("Invalid SHA256");}}
            this.Container=container;this.Length=length;this.Sha256=sha256.ToLowerInvariant();
        }
    }

    /// <summary>
    /// 大きい論理packの範囲readを、最大4MiBの独立ファイルへ変換する。Unity不要の本体。
    /// 同じchunkの同時取得を共有し、hash照合後だけ公開する。Unityのmain threadからpollする。
    /// </summary>
    public sealed class ChunkedByteSource:IByteSource,IDisposable{
        private sealed class Container{public long Length;public int ChunkSize;public int[] Chunks;}
        private sealed class Entry{public int Index,Waiters;public long Touched;public PooledBuffer Data;public IByteRequest Pending;public string Error;}
        private readonly IByteSource inner;
        private readonly ContentChunk[] chunks;
        private readonly List<Container> containers=new List<Container>();
        private readonly Dictionary<int,Entry> entries=new Dictionary<int,Entry>();
        private readonly HashSet<ReadRequest> readers=new HashSet<ReadRequest>();
        private readonly BufferPool chunkPool;
        private readonly long budget;
        private readonly int concurrency;
        private long reserved,sequence;
        private int inFlight;
        private bool disposed;
        public long CachedBytes{get;private set;}
        public long DownloadedBytes{get;private set;}
        public long FetchCount{get;private set;}
        public int InFlight=>this.inFlight;
        public ByteSourceInfo Info=>new ByteSourceInfo("chunked-verified",true,this.concurrency);
        public ChunkedByteSource(IByteSource inner,IReadOnlyList<ContentChunk> chunks,BufferPool chunkPool,long cacheBudgetBytes=64L*1024*1024,int maximumConcurrency=4){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));this.chunkPool=chunkPool??throw new ArgumentNullException(nameof(chunkPool));
            if(chunks==null||cacheBudgetBytes<1||maximumConcurrency<1){throw new ArgumentException("Invalid chunk source options");}
            this.chunks=new ContentChunk[chunks.Count];
            for(int i=0;i<chunks.Count;i++){if(chunks[i].Length<1||chunks[i].Sha256==null||chunks[i].Length>cacheBudgetBytes){throw new ArgumentException("Invalid chunk or cache cannot hold one complete chunk");}this.chunks[i]=chunks[i];}
            this.budget=cacheBudgetBytes;this.concurrency=maximumConcurrency;
        }
        /// <summary>論理packを登録する。先頭からchunkSizeずつ、末尾だけ短い形を厳密に照合する。</summary>
        public int Add(long length,int chunkSize,IReadOnlyList<int> chunkIndices){
            if(this.disposed){throw new ObjectDisposedException(nameof(ChunkedByteSource));}
            if(length<0||chunkSize<1||chunkSize>4*1024*1024||chunkIndices==null||chunkIndices.Count!=(length==0?0:(length-1)/chunkSize+1)){throw new ArgumentException("Invalid logical container");}
            var refs=new int[chunkIndices.Count];long total=0;
            for(int i=0;i<refs.Length;i++){
                int index=chunkIndices[i];if(index<0||index>=this.chunks.Length){throw new ArgumentException("Unknown chunk index");}
                int expected=(int)Math.Min(chunkSize,length-total);
                if(this.chunks[index].Length!=expected){throw new ArgumentException("Chunk length differs from logical index");}
                refs[i]=index;total+=expected;
            }
            this.containers.Add(new Container{Length=length,ChunkSize=chunkSize,Chunks=refs});return this.containers.Count-1;
        }
        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            if(this.disposed){return CompletedByteRequest.Failure("chunk source disposed");}
            if(pool==null){throw new ArgumentNullException(nameof(pool));}
            if(location.Container<0||location.Container>=this.containers.Count){return CompletedByteRequest.Failure("unknown logical container");}
            var container=this.containers[location.Container];
            if(location.Offset>container.Length||location.Length>container.Length-location.Offset||location.Length>16*1024*1024){return CompletedByteRequest.Failure("logical read is outside its bounds or exceeds 16MiB");}
            if(location.Length==0){return CompletedByteRequest.Success(pool.Rent(0));}
            var result=new ReadRequest(this,container,location,pool.Rent(location.Length));this.readers.Add(result);return result;
        }
        private Entry Join(int index){
            if(!this.entries.TryGetValue(index,out Entry entry)){entry=new Entry{Index=index};this.entries.Add(index,entry);}
            entry.Waiters++;entry.Touched=++this.sequence;return entry;
        }
        private void Release(Entry entry){
            if(entry==null){return;}entry.Waiters--;
            if(entry.Waiters!=0){return;}
            if(entry.Pending!=null){entry.Pending.Cancel();entry.Pending=null;this.reserved-=this.chunks[entry.Index].Length;this.inFlight--;}
            if(entry.Data==null){this.entries.Remove(entry.Index);}
        }
        private bool Reserve(int length){
            while(this.CachedBytes+this.reserved+length>this.budget){
                Entry oldest=null;
                foreach(Entry candidate in this.entries.Values){if(candidate.Data!=null&&candidate.Waiters==0&&(oldest==null||candidate.Touched<oldest.Touched)){oldest=candidate;}}
                if(oldest==null){return false;}
                this.CachedBytes-=oldest.Data.Length;oldest.Data.Release();this.entries.Remove(oldest.Index);
            }
            return true;
        }
        private void Poll(Entry entry){
            if(entry.Data!=null||entry.Error!=null){return;}
            var chunk=this.chunks[entry.Index];
            if(entry.Pending==null){
                if(this.inFlight>=this.concurrency||!this.Reserve(chunk.Length)){return;}
                try{entry.Pending=this.inner.Begin(new ByteLocation(chunk.Container,0,chunk.Length),this.chunkPool);}
                catch(Exception error){entry.Error=error.Message;return;}
                this.inFlight++;this.reserved+=chunk.Length;this.FetchCount++;
            }
            if(!entry.Pending.IsDone){return;}
            this.inFlight--;this.reserved-=chunk.Length;IByteRequest request=entry.Pending;entry.Pending=null;
            PooledBuffer downloaded=null;
            try{
                this.DownloadedBytes+=request.ReceivedBytes;
                if(!request.IsSuccess){entry.Error=request.Error??"chunk fetch failed";return;}
                downloaded=request.TakeResult();
                if(downloaded.Length!=chunk.Length||!MatchesHash(downloaded.ReadOnlyMemory,chunk.Sha256)){entry.Error="chunk size or SHA256 mismatch";return;}
                entry.Data=downloaded;entry.Touched=++this.sequence;this.CachedBytes+=downloaded.Length;downloaded=null;
            }catch(Exception error){entry.Error=error.Message;}
            finally{downloaded?.Release();request.Cancel();}
        }
        private static bool MatchesHash(ReadOnlyMemory<byte> memory,string expected){
            byte[] digest;
            using(var hash=SHA256.Create()){
                if(MemoryMarshal.TryGetArray(memory,out ArraySegment<byte> segment)){digest=hash.ComputeHash(segment.Array,segment.Offset,segment.Count);}
                else{digest=hash.ComputeHash(memory.ToArray());}
            }
            const string hex="0123456789abcdef";
            for(int i=0;i<digest.Length;i++){if(hex[digest[i]>>4]!=expected[i*2]||hex[digest[i]&15]!=expected[i*2+1]){return false;}}
            return true;
        }
        public void Dispose(){
            if(this.disposed){return;}this.disposed=true;
            foreach(var reader in new List<ReadRequest>(this.readers)){reader.Cancel();}
            foreach(var entry in this.entries.Values){entry.Pending?.Cancel();entry.Data?.Release();}
            this.entries.Clear();this.CachedBytes=0;this.reserved=0;this.inFlight=0;
        }
        private sealed class ReadRequest:IByteRequest{
            private readonly ChunkedByteSource owner;
            private readonly Container container;
            private readonly ByteLocation location;
            private PooledBuffer result;
            private Entry joined;
            private int copied;
            private bool done,success;
            private string error;
            public ReadRequest(ChunkedByteSource owner,Container container,ByteLocation location,PooledBuffer result){this.owner=owner;this.container=container;this.location=location;this.result=result;}
            public bool IsDone{get{this.Advance();return this.done;}}
            public bool IsSuccess{get{this.Advance();return this.success;}}
            public string Error{get{this.Advance();return this.error;}}
            // consumerの返却範囲量。実際の重複しない通信量はowner.DownloadedBytesで観測する。
            public long ReceivedBytes=>this.copied;
            private void Advance(){
                if(this.done){return;}
                if(this.owner.disposed){this.Cancel();return;}
                while(this.copied<this.location.Length){
                    long offset=this.location.Offset+this.copied;int slot=(int)(offset/this.container.ChunkSize),inside=(int)(offset%this.container.ChunkSize);
                    this.joined??=this.owner.Join(this.container.Chunks[slot]);this.owner.Poll(this.joined);
                    if(this.joined.Error!=null){this.Fail(this.joined.Error);return;}
                    if(this.joined.Data==null){return;}
                    int count=Math.Min(this.location.Length-this.copied,this.joined.Data.Length-inside);
                    this.joined.Data.ReadOnlyMemory.Span.Slice(inside,count).CopyTo(this.result.Memory.Span.Slice(this.copied,count));this.copied+=count;
                    this.owner.Release(this.joined);this.joined=null;
                }
                this.success=true;this.done=true;
            }
            private void Fail(string reason){this.owner.Release(this.joined);this.joined=null;this.result?.Release();this.result=null;this.error=reason;this.done=true;this.success=false;this.owner.readers.Remove(this);}
            public PooledBuffer TakeResult(){this.Advance();if(!this.done||!this.success||this.result==null){throw new InvalidOperationException("No completed chunk read");}var taken=this.result;this.result=null;this.owner.readers.Remove(this);return taken;}
            public void Cancel(){if(this.result==null&&this.done){return;}this.Fail("canceled");}
        }
    }
}
