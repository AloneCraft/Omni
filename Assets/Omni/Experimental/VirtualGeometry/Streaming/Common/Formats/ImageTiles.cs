using System;
using System.Buffers.Binary;

namespace Omni.Streaming.Formats{
    /// <summary>
    /// BC1(DXT1)。4×4 画素を 8 byte に圧縮する GPU 圧縮形式。GPU が圧縮のまま読めるので、届いたタイルを展開せずにテクスチャへ送れる。
    /// 符号化は包含箱の両端を色の端点にする簡易な方式(月面のような低彩度の画像向け。4 色モードのみ、アルファなし)。
    /// GPU が BC1 を使えない環境のために、RGBA32 へ展開する復号もある(<see cref="DecodeImage"/>)。
    /// </summary>
    public static class Bc1{
        public const int BlockBytes=8;

        private static int To565(int r,int g,int b)=>((r*31+127)/255<<11)|((g*63+127)/255<<5)|((b*31+127)/255);

        private static void From565(int value,out int r,out int g,out int b){
            int r5=(value>>11)&31,g6=(value>>5)&63,b5=value&31;
            r=(r5<<3)|(r5>>2);g=(g6<<2)|(g6>>4);b=(b5<<3)|(b5>>2);
        }

        /// <summary>16 画素(RGBA、各 4 byte、行の順)を 1 ブロックへ。</summary>
        public static void EncodeBlock(ReadOnlySpan<byte> rgba,Span<byte> block){
            if(rgba.Length<64||block.Length<BlockBytes){throw new ArgumentException("A block needs 64 input bytes and 8 output bytes.");}
            int minR=255,minG=255,minB=255,maxR=0,maxG=0,maxB=0;
            for(int i=0;i<16;i++){
                int r=rgba[i*4],g=rgba[i*4+1],b=rgba[i*4+2];
                if(r<minR){minR=r;}if(g<minG){minG=g;}if(b<minB){minB=b;}
                if(r>maxR){maxR=r;}if(g>maxG){maxG=g;}if(b>maxB){maxB=b;}
            }
            // 箱を少し内側へ寄せる(両端の外れ値に引かれにくくする)。
            int insetR=(maxR-minR)>>4,insetG=(maxG-minG)>>4,insetB=(maxB-minB)>>4;
            minR+=insetR;minG+=insetG;minB+=insetB;maxR-=insetR;maxG-=insetG;maxB-=insetB;
            int c0=To565(maxR,maxG,maxB),c1=To565(minR,minG,minB);
            if(c0<c1){int t=c0;c0=c1;c1=t;}
            if(c0==c1){
                // 単色: 4 色モードを保つには c0 > c1 が要る(c0 == c1 だと 3 色モードになる)。
                if(c0>0){c1=c0-1;}else{c0=1;}
                From565(c0,out int sr,out int sg,out int sb);
                // 単色は c0 の色に最も近い index 0 で表す。
                BinaryPrimitives.WriteUInt16LittleEndian(block,(ushort)c0);
                BinaryPrimitives.WriteUInt16LittleEndian(block.Slice(2),(ushort)c1);
                block[4]=block[5]=block[6]=block[7]=0;
                _=sr;_=sg;_=sb;
                return;
            }
            From565(c0,out int r0,out int g0,out int b0);
            From565(c1,out int r1,out int g1,out int b1);
            // 4 色: c0, c1, (2·c0 + c1)/3, (c0 + 2·c1)/3。
            Span<int> pr=stackalloc int[4];Span<int> pg=stackalloc int[4];Span<int> pb=stackalloc int[4];
            pr[0]=r0;pg[0]=g0;pb[0]=b0;pr[1]=r1;pg[1]=g1;pb[1]=b1;
            pr[2]=(2*r0+r1)/3;pg[2]=(2*g0+g1)/3;pb[2]=(2*b0+b1)/3;
            pr[3]=(r0+2*r1)/3;pg[3]=(g0+2*g1)/3;pb[3]=(b0+2*b1)/3;
            uint indices=0;
            for(int i=0;i<16;i++){
                int r=rgba[i*4],g=rgba[i*4+1],b=rgba[i*4+2];
                int best=0,bestError=int.MaxValue;
                for(int k=0;k<4;k++){
                    int dr=r-pr[k],dg=g-pg[k],db=b-pb[k];
                    int error=dr*dr+dg*dg+db*db;
                    if(error<bestError){bestError=error;best=k;}
                }
                indices|=(uint)best<<(2*i);
            }
            BinaryPrimitives.WriteUInt16LittleEndian(block,(ushort)c0);
            BinaryPrimitives.WriteUInt16LittleEndian(block.Slice(2),(ushort)c1);
            BinaryPrimitives.WriteUInt32LittleEndian(block.Slice(4),indices);
        }

        /// <summary>1 ブロックを 16 画素(RGBA、アルファ 255)へ。c0 ≤ c1 の 3 色モードも復号できる。</summary>
        public static void DecodeBlock(ReadOnlySpan<byte> block,Span<byte> rgba){
            if(block.Length<BlockBytes||rgba.Length<64){throw new ArgumentException("A block needs 8 input bytes and 64 output bytes.");}
            int c0=BinaryPrimitives.ReadUInt16LittleEndian(block),c1=BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(2));
            From565(c0,out int r0,out int g0,out int b0);
            From565(c1,out int r1,out int g1,out int b1);
            Span<int> pr=stackalloc int[4];Span<int> pg=stackalloc int[4];Span<int> pb=stackalloc int[4];
            pr[0]=r0;pg[0]=g0;pb[0]=b0;pr[1]=r1;pg[1]=g1;pb[1]=b1;
            if(c0>c1){
                pr[2]=(2*r0+r1)/3;pg[2]=(2*g0+g1)/3;pb[2]=(2*b0+b1)/3;
                pr[3]=(r0+2*r1)/3;pg[3]=(g0+2*g1)/3;pb[3]=(b0+2*b1)/3;
            }else{
                pr[2]=(r0+r1)/2;pg[2]=(g0+g1)/2;pb[2]=(b0+b1)/2;
                pr[3]=0;pg[3]=0;pb[3]=0;
            }
            uint indices=BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(4));
            for(int i=0;i<16;i++){
                int k=(int)((indices>>(2*i))&3);
                rgba[i*4]=(byte)pr[k];rgba[i*4+1]=(byte)pg[k];rgba[i*4+2]=(byte)pb[k];rgba[i*4+3]=255;
            }
        }

        /// <summary>RGBA32(行の順、幅・高さは 4 の倍数)を BC1 のブロック列(ブロックの行の順)へ。</summary>
        public static byte[] EncodeImage(byte[] rgba,int width,int height){
            if(width<=0||height<=0||(width&3)!=0||(height&3)!=0){throw new ArgumentException("The size must be a positive multiple of 4.");}
            if(rgba==null||rgba.Length<width*height*4){throw new ArgumentException("rgba is too small.",nameof(rgba));}
            var output=new byte[(width/4)*(height/4)*BlockBytes];
            Span<byte> pixels=stackalloc byte[64];
            int blockIndex=0;
            for(int by=0;by<height;by+=4){
                for(int bx=0;bx<width;bx+=4){
                    for(int y=0;y<4;y++){
                        for(int x=0;x<4;x++){
                            int source=((by+y)*width+(bx+x))*4;
                            int target=(y*4+x)*4;
                            pixels[target]=rgba[source];pixels[target+1]=rgba[source+1];pixels[target+2]=rgba[source+2];pixels[target+3]=rgba[source+3];
                        }
                    }
                    EncodeBlock(pixels,output.AsSpan(blockIndex*BlockBytes,BlockBytes));
                    blockIndex++;
                }
            }
            return output;
        }

        public static byte[] DecodeImage(ReadOnlySpan<byte> blocks,int width,int height){
            if(width<=0||height<=0||(width&3)!=0||(height&3)!=0){throw new ArgumentException("The size must be a positive multiple of 4.");}
            int count=(width/4)*(height/4);
            if(blocks.Length<count*BlockBytes){throw new ArgumentException("blocks is too small.",nameof(blocks));}
            var rgba=new byte[width*height*4];
            Span<byte> pixels=stackalloc byte[64];
            int blockIndex=0;
            for(int by=0;by<height;by+=4){
                for(int bx=0;bx<width;bx+=4){
                    DecodeBlock(blocks.Slice(blockIndex*BlockBytes,BlockBytes),pixels);
                    blockIndex++;
                    for(int y=0;y<4;y++){
                        for(int x=0;x<4;x++){
                            int target=((by+y)*width+(bx+x))*4;
                            int source=(y*4+x)*4;
                            rgba[target]=pixels[source];rgba[target+1]=pixels[source+1];rgba[target+2]=pixels[source+2];rgba[target+3]=pixels[source+3];
                        }
                    }
                }
            }
            return rgba;
        }
    }

    public enum ImageTileFormat:byte{
        /// <summary>BC1(DXT1)。GPU が圧縮のまま読める。4×4 画素 = 8 byte。</summary>
        Bc1=1,
        /// <summary>RGBA32。4 byte/画素。</summary>
        Rgba32=2,
    }

    /// <summary>展開済みの画像タイル(幅×高さの画素)。<see cref="Data"/> は <see cref="Format"/> のまま(BC1 ならブロック列)。</summary>
    public sealed class ImageTile:IDecodedPayload{
        public readonly int Width,Height;
        public readonly ImageTileFormat Format;
        public readonly byte[] Data;

        public ImageTile(int width,int height,ImageTileFormat format,byte[] data){
            if(width<=0||height<=0){throw new ArgumentOutOfRangeException(nameof(width));}
            if(data==null||data.Length!=ExpectedBytes(width,height,format)){throw new ArgumentException("The data length does not match the format.",nameof(data));}
            this.Width=width;this.Height=height;this.Format=format;this.Data=data;
        }

        public long ByteSize=>this.Data.Length+48L;
        public void Dispose(){}

        public static int ExpectedBytes(int width,int height,ImageTileFormat format){
            switch(format){
                case ImageTileFormat.Bc1:
                    if((width&3)!=0||(height&3)!=0){throw new ArgumentException("BC1 needs a multiple of 4.");}
                    return (width/4)*(height/4)*Bc1.BlockBytes;
                case ImageTileFormat.Rgba32:return width*height*4;
                default:throw new ArgumentOutOfRangeException(nameof(format));
            }
        }

        /// <summary>RGBA32 の画素列(BC1 なら復号する)。</summary>
        public byte[] ToRgba32()=>this.Format==ImageTileFormat.Rgba32?(byte[])this.Data.Clone():Bc1.DecodeImage(this.Data,this.Width,this.Height);
    }

    /// <summary>画像タイルの中身の形式 "IMT1": [0..4) "IMT1"、[4..6) 幅、[6..8) 高さ、[8] 形式、[9..12) 予備、以降は画素のデータ(形式のまま)。</summary>
    public static class ImageTileCodec{
        /// <summary>カタログの項目の種別(<see cref="IPayloadDecoder.Kind"/>)。</summary>
        public const ushort Kind=0x0102;
        private const int HeaderSize=12;

        public static byte[] Encode(int width,int height,ImageTileFormat format,byte[] data){
            int expected=ImageTile.ExpectedBytes(width,height,format);
            if(data==null||data.Length!=expected){throw new ArgumentException("The data length does not match the format.",nameof(data));}
            var bytes=new byte[HeaderSize+expected];
            bytes[0]=(byte)'I';bytes[1]=(byte)'M';bytes[2]=(byte)'T';bytes[3]=(byte)'1';
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4),(ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6),(ushort)height);
            bytes[8]=(byte)format;
            Buffer.BlockCopy(data,0,bytes,HeaderSize,expected);
            return bytes;
        }

        public static ImageTile Decode(ReadOnlySpan<byte> bytes){
            if(bytes.Length<HeaderSize||bytes[0]!='I'||bytes[1]!='M'||bytes[2]!='T'||bytes[3]!='1'){throw new FormatException("Not an IMT1 image tile.");}
            int width=BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(4)),height=BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(6));
            var format=(ImageTileFormat)bytes[8];
            if(width<4||height<4||width>4096||height>4096){throw new FormatException("The tile size "+width+"x"+height+" is out of range.");}
            if(format!=ImageTileFormat.Bc1&&format!=ImageTileFormat.Rgba32){throw new FormatException("Unknown tile format "+bytes[8]+".");}
            int expected;
            try{expected=ImageTile.ExpectedBytes(width,height,format);}catch(ArgumentException error){throw new FormatException(error.Message);}
            if(bytes.Length!=HeaderSize+expected){throw new FormatException("The tile has "+(bytes.Length-HeaderSize)+" data bytes, expected "+expected+".");}
            return new ImageTile(width,height,format,bytes.Slice(HeaderSize,expected).ToArray());
        }
    }

    /// <summary>種別 <see cref="ImageTileCodec.Kind"/> の展開器。</summary>
    public sealed class ImageTileDecoder:IPayloadDecoder{
        private readonly int estimatedPixels;

        /// <param name="estimatedPixels">1 タイルの画素数の見積もり(メモリ予算の判断用。既定は 128×128)。</param>
        public ImageTileDecoder(int estimatedPixels=128*128){this.estimatedPixels=Math.Max(16,estimatedPixels);}

        public ushort Kind=>ImageTileCodec.Kind;
        public long EstimateDecodedSize(int encodedLength)=>Math.Max(encodedLength,this.estimatedPixels/2)+64;
        public IDecodedPayload Decode(ReadOnlyMemory<byte> encoded,in StreamKey key)=>ImageTileCodec.Decode(encoded.Span);
    }
}
