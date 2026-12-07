using System;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;

namespace Omni.Streaming.Tests{
    public sealed class Bc1Tests{
        private static byte[] Gradient(int width,int height,Func<int,int,(int r,int g,int b)> color){
            var rgba=new byte[width*height*4];
            for(int y=0;y<height;y++){for(int x=0;x<width;x++){
                var (r,g,b)=color(x,y);
                int i=(y*width+x)*4;
                rgba[i]=(byte)r;rgba[i+1]=(byte)g;rgba[i+2]=(byte)b;rgba[i+3]=255;
            }}
            return rgba;
        }

        private static double Psnr(byte[] a,byte[] b){
            double sum=0;int n=0;
            for(int i=0;i<a.Length;i+=4){for(int c=0;c<3;c++){double d=a[i+c]-b[i+c];sum+=d*d;n++;}}
            double mse=sum/n;
            return mse<=0?double.PositiveInfinity:10*Math.Log10(255.0*255.0/mse);
        }

        [Test]
        public void ConstantColorsSurviveWithinTheFiveSixFiveGrid(){
            foreach(var (r,g,b) in new[]{(0,0,0),(255,255,255),(128,128,128),(200,150,100),(31,31,31)}){
                byte[] image=Gradient(8,8,(x,y)=>(r,g,b));
                byte[] decoded=Bc1.DecodeImage(Bc1.EncodeImage(image,8,8),8,8);
                for(int i=0;i<decoded.Length;i+=4){
                    Assert.LessOrEqual(Math.Abs(decoded[i]-r),8,"r of "+r+","+g+","+b);
                    Assert.LessOrEqual(Math.Abs(decoded[i+1]-g),4,"g");
                    Assert.LessOrEqual(Math.Abs(decoded[i+2]-b),8,"b");
                    Assert.AreEqual(255,decoded[i+3]);
                }
            }
        }

        [Test]
        public void SmoothGreyGradientsKeepAHighSignalToNoiseRatio(){
            byte[] image=Gradient(64,64,(x,y)=>{int v=(x*3+y*2)&255;return (v,v,v);});
            byte[] decoded=Bc1.DecodeImage(Bc1.EncodeImage(image,64,64),64,64);
            Assert.Greater(Psnr(image,decoded),38.0);
        }

        [Test]
        public void NoisyMoonLikeTexturesStayReasonable(){
            var random=new Random(5);
            byte[] image=Gradient(64,64,(x,y)=>{int v=Math.Max(0,Math.Min(255,120+(int)(40*Math.Sin(x*0.3)*Math.Cos(y*0.2))+random.Next(-12,13)));return (v,v,(int)(v*0.97));});
            byte[] decoded=Bc1.DecodeImage(Bc1.EncodeImage(image,64,64),64,64);
            Assert.Greater(Psnr(image,decoded),28.0);
        }

        [Test]
        public void EncodingIsDeterministicAndTheBlockLayoutHasTheRightSize(){
            byte[] image=Gradient(32,16,(x,y)=>((x*8)&255,(y*16)&255,((x+y)*5)&255));
            byte[] a=Bc1.EncodeImage(image,32,16),b=Bc1.EncodeImage(image,32,16);
            CollectionAssert.AreEqual(a,b);
            Assert.AreEqual((32/4)*(16/4)*8,a.Length);
        }

        [Test]
        public void KnownBlockDecodesToTheDocumentedPalette(){
            // c0 = 0xF800(赤)、c1 = 0x001F(青)、index: 画素 0 → 0、1 → 1、2 → 2、3 → 3。
            var block=new byte[]{0x00,0xF8,0x1F,0x00,0b11_10_01_00,0,0,0};
            var rgba=new byte[64];
            Bc1.DecodeBlock(block,rgba);
            Assert.AreEqual((255,0,0),((int)rgba[0],(int)rgba[1],(int)rgba[2]));
            Assert.AreEqual((0,0,255),((int)rgba[4],(int)rgba[5],(int)rgba[6]));
            Assert.AreEqual((170,0,85),((int)rgba[8],(int)rgba[9],(int)rgba[10]));
            Assert.AreEqual((85,0,170),((int)rgba[12],(int)rgba[13],(int)rgba[14]));
        }

        [Test]
        public void ThreeColorBlocksDecodeToo(){
            var block=new byte[]{0x1F,0x00,0x00,0xF8,0b00_00_00_10,0,0,0};
            var rgba=new byte[64];
            Bc1.DecodeBlock(block,rgba);
            // c0 = 青 ≤ c1 = 赤 → 3 色: 画素 0 の index は 2(2 色の平均)、画素 1 の index は 0(c0 = 青)。
            Assert.AreEqual((127,0,127),((int)rgba[0],(int)rgba[1],(int)rgba[2]).ToTuple3());
            Assert.AreEqual((0,0,255),((int)rgba[4],(int)rgba[5],(int)rgba[6]).ToTuple3());
        }

        [Test]
        public void InvalidSizesAreRejected(){
            Assert.Throws<ArgumentException>(()=>Bc1.EncodeImage(new byte[100],5,5));
            Assert.Throws<ArgumentException>(()=>Bc1.EncodeImage(new byte[10],8,8));
            Assert.Throws<ArgumentException>(()=>Bc1.DecodeImage(new byte[4],8,8));
            Assert.Throws<ArgumentException>(()=>Bc1.EncodeBlock(new byte[10],new byte[8]));
        }
    }

    internal static class TupleExtensions{
        public static (int,int,int) ToTuple3(this (int r,int g,int b) value)=>value;
    }

    public sealed class ImageTileCodecTests{
        [Test]
        public void Bc1AndRgbaTilesRoundTrip(){
            var pixels=new byte[16*16*4];
            for(int i=0;i<pixels.Length;i+=4){pixels[i]=(byte)(i/4);pixels[i+1]=(byte)(i/8);pixels[i+2]=(byte)(255-i/4);pixels[i+3]=255;}
            byte[] blocks=Bc1.EncodeImage(pixels,16,16);
            ImageTile bc1=ImageTileCodec.Decode(ImageTileCodec.Encode(16,16,ImageTileFormat.Bc1,blocks));
            Assert.AreEqual(ImageTileFormat.Bc1,bc1.Format);
            CollectionAssert.AreEqual(blocks,bc1.Data);
            Assert.AreEqual(16*16*4,bc1.ToRgba32().Length);
            ImageTile rgba=ImageTileCodec.Decode(ImageTileCodec.Encode(16,16,ImageTileFormat.Rgba32,pixels));
            CollectionAssert.AreEqual(pixels,rgba.Data);
            CollectionAssert.AreEqual(pixels,rgba.ToRgba32());
        }

        [Test]
        public void CorruptTilesAreRejected(){
            byte[] good=ImageTileCodec.Encode(8,8,ImageTileFormat.Bc1,new byte[(8/4)*(8/4)*8]);
            Assert.DoesNotThrow(()=>ImageTileCodec.Decode(good));
            var badMagic=(byte[])good.Clone();badMagic[0]=(byte)'X';
            Assert.Throws<FormatException>(()=>ImageTileCodec.Decode(badMagic));
            Assert.Throws<FormatException>(()=>ImageTileCodec.Decode(good.AsSpan(0,good.Length-1)));
            Assert.Throws<FormatException>(()=>ImageTileCodec.Decode(good.AsSpan(0,5)));
            var badFormat=(byte[])good.Clone();badFormat[8]=9;
            Assert.Throws<FormatException>(()=>ImageTileCodec.Decode(badFormat));
            var notMultiple=ImageTileCodec.Encode(8,8,ImageTileFormat.Rgba32,new byte[8*8*4]);
            notMultiple[8]=(byte)ImageTileFormat.Bc1;notMultiple[4]=6;
            Assert.Throws<FormatException>(()=>ImageTileCodec.Decode(notMultiple));
        }

        [Test]
        public void DecoderReportsKindAndSize(){
            var decoder=new ImageTileDecoder();
            Assert.AreEqual(ImageTileCodec.Kind,decoder.Kind);
            Assert.GreaterOrEqual(decoder.EstimateDecodedSize(8192),8192);
            byte[] bytes=ImageTileCodec.Encode(8,8,ImageTileFormat.Bc1,new byte[32]);
            using(IDecodedPayload payload=decoder.Decode(bytes,new StreamKey(2,0,0,0,0))){Assert.IsInstanceOf<ImageTile>(payload);}
        }
    }
}
