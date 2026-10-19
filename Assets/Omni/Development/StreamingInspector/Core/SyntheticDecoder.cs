using System;
using Omni.Streaming;

namespace Omni.StreamingInspector{
    /// <summary>展開済みの合成データ(中身のコピーを持つ)。破棄は host が追い出したとき、かつ利用者の lease が全部戻ったときに 1 回だけ。</summary>
    public sealed class SyntheticPayload:IDecodedPayload{
        private readonly SyntheticDecoder owner;
        public readonly StreamKey Key;
        public readonly int Version;
        public readonly byte[] Bytes;
        public bool Disposed{get;private set;}

        internal SyntheticPayload(SyntheticDecoder owner,in StreamKey key,int version,byte[] bytes){
            this.owner=owner;this.Key=key;this.Version=version;this.Bytes=bytes;
        }

        public long ByteSize=>this.Bytes.Length;

        public void Dispose(){
            if(this.Disposed){throw new InvalidOperationException("The payload "+this.Key+" was disposed twice.");}
            this.Disposed=true;
            this.owner.DisposedCount++;
        }
    }

    /// <summary>
    /// 合成データの展開器。中身がキーのものか(<see cref="SyntheticWorld.TryVerify"/>)を検査し、合わなければ例外にする
    /// (host は DecodeFailures に数え、そのキーを再試行しない)。内容 ID の照合が効いていれば、ここへ壊れた中身は届かない(<see cref="RejectedCount"/> が 0 のまま)。
    /// 作った数・破棄した数を数えて、展開済みの中身の漏れ(作ったのに破棄されない)を見つけられるようにする。
    /// </summary>
    public sealed class SyntheticDecoder:IPayloadDecoder{
        public long CreatedCount{get;private set;}
        public long DisposedCount{get;internal set;}
        public long RejectedCount{get;private set;}
        public string LastRejection{get;private set;}

        public ushort Kind=>SyntheticWorld.KindCode;
        public long LiveCount=>this.CreatedCount-this.DisposedCount;

        public long EstimateDecodedSize(int encodedLength)=>encodedLength;

        public IDecodedPayload Decode(ReadOnlyMemory<byte> encoded,in StreamKey key){
            if(!SyntheticWorld.TryVerify(encoded.Span,in key,out int version,out string error)){
                this.RejectedCount++;this.LastRejection=key+": "+error;
                throw new FormatException(error);
            }
            this.CreatedCount++;
            return new SyntheticPayload(this,in key,version,encoded.ToArray());
        }
    }
}
