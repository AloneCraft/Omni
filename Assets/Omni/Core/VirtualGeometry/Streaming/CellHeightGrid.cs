using System;
using System.IO;
using System.IO.Compression;
using Omni.Streaming;

namespace VirtualGeometry.Streaming{
    /// <summary>
    /// Cell の格子の高さ(外の 1 周を含む side×side、<see cref="VirtualGeometry.World.PlanetCellMeshBuilder.RingSide"/>)を、共通の固定量子化(step メートル刻みの int16)で
    /// 持つ展開済みの中身。隣り合う Cell の共有する格子点は同じ高さ(同じ整数)になるので、継ぎ目で割れない。
    /// </summary>
    public sealed class CellHeightGrid:IDecodedPayload{
        public readonly int Side;
        public readonly float Step;
        public readonly short[] Heights;
        /// <summary>法線に使う別の高さ(無ければ null)。</summary>
        public readonly short[] Shading;

        public CellHeightGrid(int side,float step,short[] heights,short[] shading){
            if(side<2||heights==null||heights.Length!=side*side){throw new ArgumentException("heights must hold side² values.",nameof(heights));}
            if(shading!=null&&shading.Length!=heights.Length){throw new ArgumentException("shading must hold side² values.",nameof(shading));}
            if(!(step>0)||float.IsInfinity(step)){throw new ArgumentOutOfRangeException(nameof(step));}
            this.Side=side;this.Step=step;this.Heights=heights;this.Shading=shading;
        }

        public long ByteSize=>(this.Heights.Length+(this.Shading?.Length??0))*2L+64;
        public bool HasShading=>this.Shading!=null;
        public void Dispose(){}

        /// <summary>メートルの高さへ戻して配列に書く(shading は、持たなければ書かない)。</summary>
        public void CopyTo(double[] heights,double[] shading){
            if(heights.Length<this.Heights.Length){throw new ArgumentException("heights is too small.",nameof(heights));}
            double step=this.Step;
            for(int i=0;i<this.Heights.Length;i++){heights[i]=this.Heights[i]*step;}
            if(this.Shading!=null&&shading!=null){
                if(shading.Length<this.Shading.Length){throw new ArgumentException("shading is too small.",nameof(shading));}
                for(int i=0;i<this.Shading.Length;i++){shading[i]=this.Shading[i]*step;}
            }
        }
    }

    /// <summary>
    /// 格子の高さの中身の形式 "CHT1": [0..4) "CHT1"、[4..6) side、[6..8) 旗(bit0 = 陰影用の高さの面がある)、[8..12) step(float、メートル/整数)、
    /// 以降は Deflate した面(高さ、あれば陰影)。1 面は side² 個の int16 で、左の格子点との差(各行の先頭は上の行の先頭との差、最初の点は 0 との差)を
    /// 2 byte little endian で並べたもの(差は int16 の剰余で表し、復元は同じ剰余で足すので正確)。滑らかな地形ほど小さな値が並び、Deflate がよく効く。
    /// </summary>
    public static class CellHeightGridCodec{
        /// <summary>カタログの項目の種別(<see cref="IPayloadDecoder.Kind"/>)。</summary>
        public const ushort Kind=0x0101;
        private const int HeaderSize=12;

        /// <summary>メートルの高さを step 刻みの整数にする(Round)。int16 に収まらなければ例外(step を大きくする)。</summary>
        public static short Quantize(double meters,double step){
            double q=Math.Round(meters/step);
            if(double.IsNaN(q)||q<short.MinValue||q>short.MaxValue){throw new ArgumentOutOfRangeException(nameof(meters),"The height "+meters+" m does not fit the step "+step+" m in 16 bits.");}
            return (short)q;
        }

        public static byte[] Encode(double[] heights,double[] shading,int side,float step){
            if(heights==null||heights.Length!=side*side){throw new ArgumentException("heights must hold side² values.",nameof(heights));}
            if(shading!=null&&shading.Length!=heights.Length){throw new ArgumentException("shading must hold side² values.",nameof(shading));}
            var q=new short[heights.Length];
            for(int i=0;i<q.Length;i++){q[i]=Quantize(heights[i],step);}
            short[] s=null;
            if(shading!=null){s=new short[shading.Length];for(int i=0;i<s.Length;i++){s[i]=Quantize(shading[i],step);}}
            return Encode(side,step,q,s);
        }

        public static byte[] Encode(int side,float step,short[] heights,short[] shading){
            using(var output=new MemoryStream()){
                var header=new byte[HeaderSize];
                header[0]=(byte)'C';header[1]=(byte)'H';header[2]=(byte)'T';header[3]=(byte)'1';
                header[4]=(byte)side;header[5]=(byte)(side>>8);
                header[6]=(byte)(shading!=null?1:0);header[7]=0;
                Buffer.BlockCopy(BitConverter.GetBytes(step),0,header,8,4);
                if(!BitConverter.IsLittleEndian){Array.Reverse(header,8,4);}
                output.Write(header,0,header.Length);
                using(var deflate=new DeflateStream(output,CompressionLevel.Optimal,true)){
                    WritePlane(deflate,heights,side);
                    if(shading!=null){WritePlane(deflate,shading,side);}
                }
                return output.ToArray();
            }
        }

        private static void WritePlane(Stream stream,short[] values,int side){
            var bytes=new byte[values.Length*2];
            for(int j=0;j<side;j++){
                for(int i=0;i<side;i++){
                    int index=j*side+i;
                    int prediction=i>0?values[index-1]:(j>0?values[index-side]:0);
                    short delta=unchecked((short)(values[index]-prediction));
                    bytes[index*2]=(byte)delta;bytes[index*2+1]=(byte)(delta>>8);
                }
            }
            stream.Write(bytes,0,bytes.Length);
        }

        public static CellHeightGrid Decode(ReadOnlySpan<byte> data){
            if(data.Length<HeaderSize||data[0]!='C'||data[1]!='H'||data[2]!='T'||data[3]!='1'){throw new FormatException("Not a CHT1 cell height grid.");}
            int side=data[4]|(data[5]<<8);
            bool hasShading=(data[6]&1)!=0;
            var stepBytes=data.Slice(8,4).ToArray();
            if(!BitConverter.IsLittleEndian){Array.Reverse(stepBytes);}
            float step=BitConverter.ToSingle(stepBytes,0);
            if(side<2||side>1024){throw new FormatException("The grid side "+side+" is out of range.");}
            int count=side*side;
            using(var input=new MemoryStream(data.Slice(HeaderSize).ToArray()))
            using(var inflate=new DeflateStream(input,CompressionMode.Decompress)){
                short[] heights=ReadPlane(inflate,side);
                short[] shading=hasShading?ReadPlane(inflate,side):null;
                if(inflate.ReadByte()>=0){throw new FormatException("The grid has trailing data.");}
                return new CellHeightGrid(side,step,heights,shading);
            }
        }

        private static short[] ReadPlane(Stream stream,int side){
            var bytes=new byte[side*side*2];
            int read=0;
            while(read<bytes.Length){
                int n=stream.Read(bytes,read,bytes.Length-read);
                if(n<=0){throw new FormatException("The grid is truncated.");}
                read+=n;
            }
            var values=new short[side*side];
            for(int j=0;j<side;j++){
                for(int i=0;i<side;i++){
                    int index=j*side+i;
                    short delta=(short)(bytes[index*2]|(bytes[index*2+1]<<8));
                    int prediction=i>0?values[index-1]:(j>0?values[index-side]:0);
                    values[index]=unchecked((short)(prediction+delta));
                }
            }
            return values;
        }
    }

    /// <summary>種別 <see cref="CellHeightGridCodec.Kind"/> の展開器。</summary>
    public sealed class CellHeightGridDecoder:IPayloadDecoder{
        public ushort Kind=>CellHeightGridCodec.Kind;
        public long EstimateDecodedSize(int encodedLength){
            // 67² 個 × int16 を 1 面(陰影があれば 2 面)。圧縮後の長さとは無関係なので、側の上限で見積もる。
            return 67L*67L*2L*2L+64;
        }
        public IDecodedPayload Decode(ReadOnlyMemory<byte> encoded,in StreamKey key)=>CellHeightGridCodec.Decode(encoded.Span);
    }
}
