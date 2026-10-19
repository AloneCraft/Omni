using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Omni.Streaming.Formats{
    /// <summary>CRC-32(IEEE 802.3)。ディレクトリページの破損検出に使う。</summary>
    public static class Crc32{
        private static readonly uint[] Table=BuildTable();

        private static uint[] BuildTable(){
            var table=new uint[256];
            for(uint i=0;i<256;i++){
                uint c=i;
                for(int k=0;k<8;k++){c=(c&1)!=0?(0xEDB88320u^(c>>1)):(c>>1);}
                table[i]=c;
            }
            return table;
        }

        public static uint Compute(ReadOnlySpan<byte> data){
            uint crc=0xFFFFFFFFu;
            for(int i=0;i<data.Length;i++){crc=Table[(crc^data[i])&0xFF]^(crc>>8);}
            return ~crc;
        }
    }

    /// <summary>
    /// 四分木のマスを、階層をまたいだ1本の整数 ID にする(PMTiles v3 と同じ考え方): 階層 L のマスは、
    /// 階層 0〜L−1 のマスの総数 (4^L−1)/3 に、その階層内の Hilbert 順の位置を足した値。ID が連続するマスは、空間でも近い。
    /// </summary>
    public static class TileId{
        public static ulong LevelOffset(int level){
            if(level<0||level>StreamKey.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(level));}
            return ((1UL<<(2*level))-1UL)/3UL;
        }

        public static ulong ToId(int level,uint x,uint y)=>LevelOffset(level)+SpatialOrder.Hilbert(level,x,y);

        public static void FromId(ulong id,out int level,out uint x,out uint y){
            level=0;
            while(level<StreamKey.MaximumLevel&&id>=LevelOffset(level+1)){level++;}
            ulong within=id-LevelOffset(level);
            if(within>=1UL<<(2*level)){throw new ArgumentOutOfRangeException(nameof(id));}
            SpatialOrder.InverseHilbert(level,within,out x,out y);
        }
    }

    /// <summary>pack の形式が壊れている・対応しない版、のとき。</summary>
    public sealed class PackFormatException:Exception{
        public PackFormatException(string message):base(message){}
    }

    /// <summary>
    /// pack ファイルの先頭(固定 128 byte、little endian)。版 1.0:
    /// [0..4) "OTPK"、[4..6) 主版、[6..8) 副版、[8..12) 機能フラグ(上位16bit = 必須。読み手が知らない必須の機能があれば拒否する)、
    /// [12..16) 層、[16] 面(255 = どの面も)、[17] 最小階層、[18] 最大階層、[20..22) 既定の種別、
    /// [24..32) 掲載したマスの数、[32..40) 目録の項目数、[40..48) 保存した中身の数、
    /// [48..56)+[56..64) 根の目録の位置と長さ、[64..72)+[72..80) 付随情報、[80..88)+[88..96) 葉の目録、[96..104)+[104..112) 中身の本体、
    /// [112..116) 1ページの項目数、[120..124) ヘッダー([0..120))の CRC-32。
    /// 並び: ヘッダー、根の目録、付随情報、葉の目録、中身の本体。ヘッダー+根の目録+付随情報が 16 KiB 以内なら、先頭1回の取得で足りる。
    /// </summary>
    public readonly struct PackHeader{
        public const int Size=128;
        public const int FirstBlockSize=16384;
        public const ushort MajorVersion=1;
        public const ushort MinorVersion=0;
        public const uint FlagDirectoriesDeflated=1u<<0;
        public const uint SupportedRequiredFlags=0;
        public const byte AnyFace=255;

        public readonly ushort Major,Minor;
        public readonly uint Flags;
        public readonly uint Layer;
        public readonly byte Face,MinLevel,MaxLevel;
        public readonly ushort DefaultKind;
        public readonly ulong TileCount,EntryCount,ContentCount;
        public readonly ulong RootOffset,RootLength,MetadataOffset,MetadataLength,LeavesOffset,LeavesLength,DataOffset,DataLength;
        public readonly uint PageEntries;

        public PackHeader(uint flags,uint layer,byte face,byte minLevel,byte maxLevel,ushort defaultKind,ulong tileCount,ulong entryCount,ulong contentCount,
            ulong rootOffset,ulong rootLength,ulong metadataOffset,ulong metadataLength,ulong leavesOffset,ulong leavesLength,ulong dataOffset,ulong dataLength,uint pageEntries){
            this.Major=MajorVersion;this.Minor=MinorVersion;this.Flags=flags;this.Layer=layer;this.Face=face;this.MinLevel=minLevel;this.MaxLevel=maxLevel;
            this.DefaultKind=defaultKind;this.TileCount=tileCount;this.EntryCount=entryCount;this.ContentCount=contentCount;
            this.RootOffset=rootOffset;this.RootLength=rootLength;this.MetadataOffset=metadataOffset;this.MetadataLength=metadataLength;
            this.LeavesOffset=leavesOffset;this.LeavesLength=leavesLength;this.DataOffset=dataOffset;this.DataLength=dataLength;this.PageEntries=pageEntries;
        }

        private PackHeader(ReadOnlySpan<byte> b){
            this.Major=BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(4));
            this.Minor=BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(6));
            this.Flags=BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(8));
            this.Layer=BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(12));
            this.Face=b[16];this.MinLevel=b[17];this.MaxLevel=b[18];
            this.DefaultKind=BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(20));
            this.TileCount=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(24));
            this.EntryCount=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(32));
            this.ContentCount=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(40));
            this.RootOffset=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(48));
            this.RootLength=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(56));
            this.MetadataOffset=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(64));
            this.MetadataLength=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(72));
            this.LeavesOffset=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(80));
            this.LeavesLength=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(88));
            this.DataOffset=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(96));
            this.DataLength=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(104));
            this.PageEntries=BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(112));
        }

        public bool DirectoriesDeflated=>(this.Flags&FlagDirectoriesDeflated)!=0;

        public static PackHeader Parse(ReadOnlySpan<byte> bytes){
            if(bytes.Length<Size){throw new PackFormatException("The pack header is truncated.");}
            if(bytes[0]!='O'||bytes[1]!='T'||bytes[2]!='P'||bytes[3]!='K'){throw new PackFormatException("Not an OTPK pack.");}
            if(BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(120))!=Crc32.Compute(bytes.Slice(0,120))){throw new PackFormatException("The pack header is corrupted.");}
            var header=new PackHeader(bytes);
            if(header.Major>MajorVersion){throw new PackFormatException("Unsupported pack version "+header.Major+"."+header.Minor+".");}
            uint required=header.Flags&0xFFFF0000u;
            if((required&~SupportedRequiredFlags)!=0){throw new PackFormatException("The pack requires unsupported features.");}
            if(header.MinLevel>header.MaxLevel||header.MaxLevel>StreamKey.MaximumLevel){throw new PackFormatException("The pack's level range is invalid.");}
            if(header.PageEntries==0){throw new PackFormatException("The pack's page size is zero.");}
            return header;
        }

        public void Write(Span<byte> b){
            if(b.Length<Size){throw new ArgumentException("The header needs 128 bytes.",nameof(b));}
            b.Slice(0,Size).Clear();
            b[0]=(byte)'O';b[1]=(byte)'T';b[2]=(byte)'P';b[3]=(byte)'K';
            BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(4),this.Major);
            BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(6),this.Minor);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(8),this.Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(12),this.Layer);
            b[16]=this.Face;b[17]=this.MinLevel;b[18]=this.MaxLevel;
            BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(20),this.DefaultKind);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(24),this.TileCount);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(32),this.EntryCount);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(40),this.ContentCount);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(48),this.RootOffset);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(56),this.RootLength);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(64),this.MetadataOffset);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(72),this.MetadataLength);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(80),this.LeavesOffset);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(88),this.LeavesLength);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(96),this.DataOffset);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(104),this.DataLength);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(112),this.PageEntries);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(120),Crc32.Compute(b.Slice(0,120)));
        }
    }

    /// <summary>根の目録の1項目(32 byte): 葉のページの最初の ID、ページの位置(葉の目録の先頭から)、圧縮後の長さ、項目数、CRC-32。</summary>
    public readonly struct PackRootEntry{
        public const int Size=32;
        public readonly ulong FirstTileId;
        public readonly ulong PageOffset;
        public readonly uint PageLength;
        public readonly uint EntryCount;
        public readonly uint Crc;

        public PackRootEntry(ulong firstTileId,ulong pageOffset,uint pageLength,uint entryCount,uint crc){
            this.FirstTileId=firstTileId;this.PageOffset=pageOffset;this.PageLength=pageLength;this.EntryCount=entryCount;this.Crc=crc;
        }

        public static PackRootEntry Read(ReadOnlySpan<byte> b)=>new PackRootEntry(
            BinaryPrimitives.ReadUInt64LittleEndian(b),BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(8)),
            BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(16)),BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(20)),BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(24)));

        public void Write(Span<byte> b){
            b.Slice(0,Size).Clear();
            BinaryPrimitives.WriteUInt64LittleEndian(b,this.FirstTileId);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(8),this.PageOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(16),this.PageLength);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(20),this.EntryCount);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(24),this.Crc);
        }
    }

    /// <summary>
    /// 葉の目録の1項目(48 byte): ID が TileId から RunLength 個連続するマスが、同じ中身(Offset・Length は本体の先頭から)を指す
    /// (平坦なマスなど同一の中身を1つにまとめる)。中身の ID は取得後の照合に使う。
    /// </summary>
    public readonly struct PackEntry{
        public const int Size=48;
        public readonly ulong TileId;
        public readonly uint RunLength;
        public readonly uint Length;
        public readonly ulong Offset;
        public readonly ContentId Content;
        public readonly ushort Kind;
        public readonly ushort Flags;

        public PackEntry(ulong tileId,uint runLength,uint length,ulong offset,ContentId content,ushort kind,ushort flags=0){
            this.TileId=tileId;this.RunLength=runLength;this.Length=length;this.Offset=offset;this.Content=content;this.Kind=kind;this.Flags=flags;
        }

        public static PackEntry Read(ReadOnlySpan<byte> b)=>new PackEntry(
            BinaryPrimitives.ReadUInt64LittleEndian(b),BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(8)),BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(12)),
            BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(16)),ContentId.Read(b.Slice(24,16)),
            BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(40)),BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(42)));

        public void Write(Span<byte> b){
            b.Slice(0,Size).Clear();
            BinaryPrimitives.WriteUInt64LittleEndian(b,this.TileId);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(8),this.RunLength);
            BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(12),this.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(b.Slice(16),this.Offset);
            this.Content.Write(b.Slice(24,16));
            BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(40),this.Kind);
            BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(42),this.Flags);
        }
    }

    internal static class PackCompression{
        public static byte[] Deflate(ReadOnlySpan<byte> data){
            using(var output=new MemoryStream()){
                using(var stream=new DeflateStream(output,CompressionLevel.Optimal,true)){
                    stream.Write(data);
                }
                return output.ToArray();
            }
        }

        public static byte[] Inflate(ReadOnlySpan<byte> data,int expectedLength){
            var result=new byte[expectedLength];
            using(var input=new MemoryStream(data.ToArray()))
            using(var stream=new DeflateStream(input,CompressionMode.Decompress)){
                int read=0;
                while(read<expectedLength){
                    int n=stream.Read(result,read,expectedLength-read);
                    if(n<=0){throw new PackFormatException("The compressed page is shorter than expected.");}
                    read+=n;
                }
                if(stream.ReadByte()>=0){throw new PackFormatException("The compressed page is longer than expected.");}
            }
            return result;
        }
    }
}
