using System;
using System.Globalization;
using System.Security.Cryptography;

namespace Omni.Streaming{
    /// <summary>
    /// 中身(何)の識別子。SHA-256 の先頭 128 bit。同じ中身なら同じ ID になるので、版の更新・重複の排除・取得元をまたぐキャッシュの共有・
    /// 整合性の検査(<see cref="StreamingOptions.VerifyIntegrity"/>)が、すべて「ID が同じなら同じ」に帰着する。default は空(中身なし)。
    /// </summary>
    public readonly struct ContentId:IEquatable<ContentId>,IComparable<ContentId>{
        public const int ByteCount=16;

        public readonly ulong High;
        public readonly ulong Low;

        public ContentId(ulong high,ulong low){this.High=high;this.Low=low;}

        public bool IsEmpty=>this.High==0&&this.Low==0;

        [ThreadStatic] private static SHA256 s_Hash;

        public static ContentId Compute(ReadOnlySpan<byte> data){
            SHA256 hash=s_Hash??=SHA256.Create();
            Span<byte> digest=stackalloc byte[32];
            if(!hash.TryComputeHash(data,digest,out int written)||written!=32){throw new InvalidOperationException("SHA-256 failed.");}
            return Read(digest);
        }

        /// <summary>16 byte(big endian)から読む。</summary>
        public static ContentId Read(ReadOnlySpan<byte> bytes){
            if(bytes.Length<ByteCount){throw new ArgumentException("A content id needs 16 bytes.",nameof(bytes));}
            ulong high=0,low=0;
            for(int i=0;i<8;i++){high=(high<<8)|bytes[i];low=(low<<8)|bytes[8+i];}
            return new ContentId(high,low);
        }

        public void Write(Span<byte> bytes){
            if(bytes.Length<ByteCount){throw new ArgumentException("A content id needs 16 bytes.",nameof(bytes));}
            for(int i=0;i<8;i++){
                bytes[i]=(byte)(this.High>>(56-8*i));
                bytes[8+i]=(byte)(this.Low>>(56-8*i));
            }
        }

        public static bool TryParse(string text,out ContentId id){
            id=default;
            if(text==null||text.Length!=32){return false;}
            if(!ulong.TryParse(text.AsSpan(0,16),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out ulong high)){return false;}
            if(!ulong.TryParse(text.AsSpan(16,16),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out ulong low)){return false;}
            id=new ContentId(high,low);
            return true;
        }

        public bool Equals(ContentId other)=>this.High==other.High&&this.Low==other.Low;
        public override bool Equals(object obj)=>obj is ContentId other&&this.Equals(other);
        public override int GetHashCode()=>(int)(uint)(this.High^(this.High>>32)^this.Low^(this.Low>>32));
        public int CompareTo(ContentId other){
            int c=this.High.CompareTo(other.High);
            return c!=0?c:this.Low.CompareTo(other.Low);
        }
        public static bool operator==(ContentId a,ContentId b)=>a.Equals(b);
        public static bool operator!=(ContentId a,ContentId b)=>!a.Equals(b);
        public override string ToString()=>this.High.ToString("x16",CultureInfo.InvariantCulture)+this.Low.ToString("x16",CultureInfo.InvariantCulture);
    }
}
