using System;
using System.Collections.Generic;
using System.IO;
using Omni.Streaming;
using Omni.Streaming.Formats;

namespace Omni.StreamingInspector{
    /// <summary>四分木の 1 つのマスの範囲(階層 Level の格子 X0..X1・Y0..Y1)。その子孫の階層も覆う。</summary>
    public readonly struct HoleRect{
        public readonly int Level;
        public readonly uint X0,Y0,X1,Y1;

        public HoleRect(int level,uint x0,uint y0,uint x1,uint y1){
            this.Level=level;this.X0=x0;this.Y0=y0;this.X1=x1;this.Y1=y1;
        }

        public bool Covers(int level,uint x,uint y){
            if(level<this.Level){return false;}
            int shift=level-this.Level;
            uint ax=x>>shift,ay=y>>shift;
            return ax>=this.X0&&ax<=this.X1&&ay>=this.Y0&&ay<=this.Y1;
        }
    }

    /// <summary>
    /// ストリーミングの試験台が使う合成データ: 四分木のマスごとに、キーから決まる中身(<see cref="MakeContent"/>)を持つ pack(.otp)。
    /// 中身は先頭にキー・版、末尾に CRC-32 を持つので、受け取った側が「この中身はこのキーのものか」を検査できる(<see cref="TryVerify"/>)。
    /// 穴(<see cref="HoleRect"/>)の中のマスは pack に入れない(カタログが Absent と答える)。版が違うと中身が変わり、内容 ID も変わる。
    /// </summary>
    public sealed class SyntheticWorld{
        /// <summary>通常の層(pack がある)。</summary>
        public const uint NormalLayer=1;
        /// <summary>カタログが登録されていない層(Unavailable になる)。</summary>
        public const uint UnregisteredLayer=2;
        /// <summary>pack のコンテナが常に失敗する層(目録を読めず Unavailable になる)。</summary>
        public const uint DeadLayer=3;
        public const int Face=0;
        public const ushort KindCode=0x0201;
        public const int MinimumContentBytes=192;
        public const int MaximumContentBytes=704;
        public const int HeaderBytes=24;
        public const uint Magic=0x31594E53; // "SNY1"

        private readonly List<HoleRect> holes=new List<HoleRect>();

        public SyntheticWorld(int maximumLevel,int version=1){
            if(maximumLevel<0||maximumLevel>12){throw new ArgumentOutOfRangeException(nameof(maximumLevel),"The maximum level must be 0..12.");}
            if(version<1){throw new ArgumentOutOfRangeException(nameof(version));}
            this.MaximumLevel=maximumLevel;this.Version=version;
        }

        public int MaximumLevel{get;}
        public int Version{get;}
        public IReadOnlyList<HoleRect> Holes=>this.holes;

        public SyntheticWorld AddHole(HoleRect hole){
            this.holes.Add(hole);
            return this;
        }

        /// <summary>既定の穴: 階層 2 の 1 マス(階層 2 の右上寄り)とその子孫、階層 5 の小さな島。</summary>
        public SyntheticWorld AddDefaultHoles(){
            if(this.MaximumLevel>=2){this.AddHole(new HoleRect(2,2,1,2,1));}
            if(this.MaximumLevel>=5){this.AddHole(new HoleRect(5,20,6,23,9));}
            return this;
        }

        public bool IsHole(int level,uint x,uint y){
            for(int i=0;i<this.holes.Count;i++){
                if(this.holes[i].Covers(level,x,y)){return true;}
            }
            return false;
        }

        /// <summary>階層 0〜maximumLevel の全マスの数。</summary>
        public static long TileCount(int maximumLevel){
            long total=0;
            for(int level=0;level<=maximumLevel;level++){total+=1L<<(2*level);}
            return total;
        }

        public static int ContentLength(in StreamKey key){
            ulong hash=Mix(key,1);
            return MinimumContentBytes+(int)(hash%(ulong)(MaximumContentBytes-MinimumContentBytes+1));
        }

        /// <summary>キーと版から決まる中身(決定的)。</summary>
        public static byte[] MakeContent(in StreamKey key,int version){
            int length=ContentLength(in key);
            var data=new byte[length];
            WriteUInt32(data,0,Magic);
            WriteUInt32(data,4,key.Layer);
            data[8]=key.Face;data[9]=key.Level;
            data[10]=(byte)(length&0xFF);data[11]=(byte)(length>>8);
            WriteUInt32(data,12,key.X);WriteUInt32(data,16,key.Y);WriteUInt32(data,20,(uint)version);
            ulong state=Mix(key,version)|1UL;
            for(int i=HeaderBytes;i<length-4;i++){
                state^=state<<13;state^=state>>7;state^=state<<17;
                data[i]=(byte)(state>>24);
            }
            WriteUInt32(data,length-4,Crc32.Compute(new ReadOnlySpan<byte>(data,0,length-4)));
            return data;
        }

        /// <summary>中身がこのキーのもの(先頭のキー・長さ・末尾の CRC-32 が合う)か。版を返す。</summary>
        public static bool TryVerify(ReadOnlySpan<byte> content,in StreamKey key,out int version,out string error){
            version=0;error=null;
            if(content.Length<HeaderBytes+4){error="too short ("+content.Length+" bytes)";return false;}
            if(ReadUInt32(content,0)!=Magic){error="bad magic";return false;}
            if(ReadUInt32(content,4)!=key.Layer||content[8]!=key.Face||content[9]!=key.Level||ReadUInt32(content,12)!=key.X||ReadUInt32(content,16)!=key.Y){
                error="the content belongs to another key";return false;
            }
            int length=content[10]|(content[11]<<8);
            if(length!=content.Length){error="length mismatch ("+length+" vs "+content.Length+")";return false;}
            uint expected=Crc32.Compute(content.Slice(0,content.Length-4));
            if(ReadUInt32(content,content.Length-4)!=expected){error="checksum mismatch";return false;}
            version=(int)ReadUInt32(content,20);
            return true;
        }

        /// <summary>この世界の pack(.otp)。階層 0〜MaximumLevel の全マス(穴を除く)を Hilbert 順に書く。layer は pack の層(キーの層と合うこと)。</summary>
        public byte[] BuildPack(uint layer=NormalLayer){
            var options=new PackWriterOptions{Layer=layer,Face=(byte)Face,MinLevel=0,MaxLevel=(byte)this.MaximumLevel,DefaultKind=KindCode};
            options.Metadata["format"]="synthetic";
            options.Metadata["version"]=this.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
            options.Metadata["maximumLevel"]=this.MaximumLevel.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var writer=new PackWriter(options);
            for(int level=0;level<=this.MaximumLevel;level++){
                ulong cells=1UL<<(2*level);
                for(ulong d=0;d<cells;d++){
                    SpatialOrder.InverseHilbert(level,d,out uint x,out uint y);
                    if(this.IsHole(level,x,y)){continue;}
                    writer.AddTile(level,x,y,MakeContent(new StreamKey(layer,Face,level,x,y),this.Version));
                }
            }
            using(var stream=new MemoryStream()){
                writer.Finish(stream);
                return stream.ToArray();
            }
        }

        private static ulong Mix(in StreamKey key,int salt){
            ulong h=14695981039346656037UL;
            h=(h^key.Layer)*1099511628211UL;
            h=(h^key.Face)*1099511628211UL;
            h=(h^key.Level)*1099511628211UL;
            h=(h^key.X)*1099511628211UL;
            h=(h^key.Y)*1099511628211UL;
            h=(h^(uint)salt)*1099511628211UL;
            h^=h>>29;h*=0xBF58476D1CE4E5B9UL;h^=h>>32;
            return h;
        }

        private static void WriteUInt32(byte[] data,int offset,uint value){
            data[offset]=(byte)value;data[offset+1]=(byte)(value>>8);data[offset+2]=(byte)(value>>16);data[offset+3]=(byte)(value>>24);
        }

        private static uint ReadUInt32(ReadOnlySpan<byte> data,int offset){
            return (uint)(data[offset]|(data[offset+1]<<8)|(data[offset+2]<<16)|(data[offset+3]<<24));
        }
    }
}
