using System;
using System.Collections.Generic;
using Omni.Streaming;

namespace Omni.Streaming.Tests{
    internal sealed class TestPayload:IDecodedPayload{
        public readonly byte[] Bytes;
        public bool Disposed;
        private readonly TestDecoder owner;
        public TestPayload(byte[] bytes,TestDecoder owner){this.Bytes=bytes;this.owner=owner;}
        public long ByteSize=>this.Bytes.Length;
        public void Dispose(){
            if(this.Disposed){throw new InvalidOperationException("disposed twice");}
            this.Disposed=true;this.owner.DisposedCount++;
        }
    }

    internal sealed class TestDecoder:IPayloadDecoder{
        public const ushort KindCode=7;
        public int DecodedCount;
        public int DisposedCount;
        public Func<ReadOnlyMemory<byte>,bool> Reject;
        public Action OnDecode;
        public ushort Kind=>KindCode;
        public long EstimateDecodedSize(int encodedLength)=>encodedLength;
        public IDecodedPayload Decode(ReadOnlyMemory<byte> encoded,in StreamKey key){
            this.DecodedCount++;
            this.OnDecode?.Invoke();
            if(this.Reject!=null&&this.Reject(encoded)){throw new FormatException("rejected");}
            return new TestPayload(encoded.ToArray(),this);
        }
    }

    /// <summary>キー i の中身 = 長さ size の決定的なバイト列。コンテナへ順に並べ、間に隙間を空けられる。</summary>
    internal sealed class TestWorld{
        public readonly ManualClock Clock=new ManualClock();
        public readonly InMemoryCatalog Catalog=new InMemoryCatalog();
        public readonly MemoryByteSource Memory=new MemoryByteSource();
        public readonly ImpairedByteSource Source;
        public readonly TestDecoder Decoder=new TestDecoder();
        public readonly List<StreamKey> Keys=new List<StreamKey>();
        public readonly List<byte[]> Contents=new List<byte[]>();
        public byte[] Container;
        public StreamingHost Host;
        public StreamingOptions Options=StreamingOptions.Default;
        public MemoryStore Store=new MemoryStore(64L*1024*1024);

        public TestWorld(int count,int size,int gap=0,double latency=0.0,double bytesPerSecond=0.0,int seed=1){
            var bytes=new List<byte>();
            for(int i=0;i<count;i++){
                StreamKey key=new StreamKey(1,0,6,(uint)(i%64),(uint)(i/64));
                byte[] content=new byte[size];
                for(int b=0;b<size;b++){content[b]=(byte)((i*31+b*7+1)&0xff);}
                long offset=bytes.Count;
                bytes.AddRange(content);
                for(int g=0;g<gap;g++){bytes.Add(0xEE);}
                this.Keys.Add(key);this.Contents.Add(content);
                this.Catalog.Add(key,new CatalogEntry(ContentId.Compute(content),new ByteLocation(0,offset,size),TestDecoder.KindCode));
            }
            this.Container=bytes.ToArray();
            this.Memory.Add(this.Container);
            this.Source=new ImpairedByteSource(this.Memory,this.Clock,seed){LatencySeconds=latency,BytesPerSecond=bytesPerSecond};
        }

        public void Build(){
            var config=new StreamingHostConfig{Catalog=this.Catalog,Source=this.Source,Store=this.Store,Options=this.Options,Clock=this.Clock};
            config.Decoders.Add(this.Decoder);
            this.Host=new StreamingHost(config);
        }

        public void Tick(double advanceMilliseconds=1.0){
            this.Host.Tick(FrameBudget.Unlimited);
            this.Clock.AdvanceMilliseconds(advanceMilliseconds);
        }

        public bool RunUntil(Func<bool> done,int maximumTicks=2000,double stepMilliseconds=1.0){
            for(int i=0;i<maximumTicks;i++){
                this.Tick(stepMilliseconds);
                if(done()){return true;}
            }
            return false;
        }

        public bool IsResident(int index)=>this.Host.GetState(this.Keys[index])==PayloadState.Resident;

        public byte[] ResidentBytes(int index){
            if(!this.Host.TryAcquire(this.Keys[index],out PayloadLease lease)){return null;}
            using(lease){return ((TestPayload)lease.Payload).Bytes;}
        }
    }

    internal static class Wanting{
        public static void Set(IInterestWriter writer,IEnumerable<StreamKey> keys,float priority=1f){
            writer.Begin();
            foreach(StreamKey key in keys){writer.Want(key,priority);}
            writer.End();
        }
    }
}
