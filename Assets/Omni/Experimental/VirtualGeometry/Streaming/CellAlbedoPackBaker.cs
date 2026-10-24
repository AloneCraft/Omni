using System;
using System.IO;
using Omni.Streaming;
using Omni.Streaming.Formats;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming{
    /// <summary>方向(単位ベクトル)の色を返す(0〜255、sRGB)。月なら equirectangular 画像の双一次補間。</summary>
    public delegate void DirectionColorSampler(double x,double y,double z,out byte r,out byte g,out byte b);

    /// <summary>
    /// 色の供給元(<see cref="DirectionColorSampler"/>)を、Cell ごとの画像タイル(<see cref="ImageTile"/>、BC1)にして pack(.otp)へ焼く。
    /// 1 タイルは Cell を size×size の画素で表し、外周に border 画素の余白(隣の Cell の色)を持つ(全体は size + 2·border 四方で、4 の倍数)。
    /// 画素の位置は Cell の面の座標で等角に並ぶ(shader が面の UV から引く規則と同じ)。階層 0〜MaximumLevel の全 Cell を、面ごとに1つの pack へ書く。
    /// 同じ色の Cell は内容が同じなので、pack の中で1つにまとまる。
    /// </summary>
    public static class CellAlbedoPackBaker{
        public sealed class Options{
            public uint Layer;
            public int Face;
            public int MaximumLevel;
            /// <summary>Cell を表す画素の数(1 辺)。</summary>
            public int Size=128;
            /// <summary>外周の余白の画素数。Size + 2·Border が 4 の倍数であること。</summary>
            public int Border=2;
            public DirectionColorSampler Sampler;
            /// <summary>
            /// 階層ごとの色の供給元(null なら全階層で <see cref="Sampler"/>)。階層が浅い(粗い)ほど 1 画素が元画像の多くの画素に当たり、
            /// 1 点だけ拾うとエイリアシング(ごま塩状の点)になるので、元画像が細かいときは階層の画素の大きさに合わせて平均した値を返す供給元を渡す。
            /// </summary>
            public System.Func<int,DirectionColorSampler> LevelSampler;
            public readonly System.Collections.Generic.Dictionary<string,string> Metadata=new System.Collections.Generic.Dictionary<string,string>();

            public int TileSize=>this.Size+2*this.Border;
        }

        public static PackWriteResult BakeFace(Options options,Stream output,Action<float> progress=null){
            if(options==null){throw new ArgumentNullException(nameof(options));}
            if(options.Sampler==null&&options.LevelSampler==null){throw new ArgumentException("Sampler or LevelSampler is required.",nameof(options));}
            if(options.Face<0||options.Face>=CubeSphere.FaceCount){throw new ArgumentOutOfRangeException(nameof(options));}
            if(options.MaximumLevel<0||options.MaximumLevel>12){throw new ArgumentOutOfRangeException(nameof(options),"MaximumLevel must be 0..12.");}
            if(options.Size<4||options.Border<0||(options.TileSize&3)!=0){throw new ArgumentException("Size + 2·Border must be a multiple of 4.",nameof(options));}

            var packOptions=new PackWriterOptions{Layer=options.Layer,Face=(byte)options.Face,MinLevel=0,MaxLevel=(byte)options.MaximumLevel,DefaultKind=ImageTileCodec.Kind};
            packOptions.Metadata["format"]="cell-albedo";
            packOptions.Metadata["tile"]=options.TileSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
            packOptions.Metadata["size"]=options.Size.ToString(System.Globalization.CultureInfo.InvariantCulture);
            packOptions.Metadata["border"]=options.Border.ToString(System.Globalization.CultureInfo.InvariantCulture);
            packOptions.Metadata["encoding"]="bc1-srgb";
            foreach(System.Collections.Generic.KeyValuePair<string,string> pair in options.Metadata){packOptions.Metadata[pair.Key]=pair.Value;}
            var writer=new PackWriter(packOptions);

            int full=options.TileSize;
            var rgba=new byte[full*full*4];
            double total=0;
            for(int level=0;level<=options.MaximumLevel;level++){total+=Math.Pow(4.0,level);}
            double done=0;
            for(int level=0;level<=options.MaximumLevel;level++){
                ulong cells=1UL<<(2*level);
                DirectionColorSampler sampler=options.LevelSampler!=null?options.LevelSampler(level):options.Sampler;
                if(sampler==null){throw new InvalidOperationException("LevelSampler returned null for level "+level+".");}
                for(ulong d=0;d<cells;d++){
                    SpatialOrder.InverseHilbert(level,d,out uint cx,out uint cy);
                    for(int j=0;j<full;j++){
                        double v=(j-options.Border+0.5)/options.Size;
                        for(int i=0;i<full;i++){
                            double u=(i-options.Border+0.5)/options.Size;
                            CubeGridMap.DirectionFromCell(options.Face,level,cx,cy,u,v,out double x,out double y,out double z);
                            sampler(x,y,z,out byte r,out byte g,out byte b);
                            int index=(j*full+i)*4;
                            rgba[index]=r;rgba[index+1]=g;rgba[index+2]=b;rgba[index+3]=255;
                        }
                    }
                    byte[] blocks=Bc1.EncodeImage(rgba,full,full);
                    writer.AddTile(level,cx,cy,ImageTileCodec.Encode(full,full,ImageTileFormat.Bc1,blocks));
                    done++;
                    if(progress!=null&&((long)done&63)==0){progress((float)(done/total));}
                }
            }
            progress?.Invoke(1f);
            return writer.Finish(output);
        }
    }
}
