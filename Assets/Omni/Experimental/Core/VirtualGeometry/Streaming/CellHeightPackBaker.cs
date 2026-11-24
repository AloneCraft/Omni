using System;
using System.IO;
using Omni.Streaming;
using Omni.Streaming.Formats;
using VirtualGeometry.World;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.Streaming{
    /// <summary>
    /// 高さの供給元(<see cref="IPlanetHeightProvider"/>)を、Cell ごとの格子の高さ(<see cref="CellHeightGridCodec"/>)にして pack(.otp)へ焼く。
    /// 格子点の方向は実行時の <see cref="PlanetCellMeshBuilder.GridDirections"/> と同じなので、実行時に <see cref="PlanetCellMeshBuilder.BuildFromHeights"/> で作った
    /// Cell は、供給元から直接作った Cell と(量子化の範囲で)一致する。階層 0〜MaximumLevel の全 Cell を、面ごとに1つの pack へ書く。
    /// Editor にも Player にも依存しない(コマンドラインのツールからも動かせる)。
    /// </summary>
    public static class CellHeightPackBaker{
        public sealed class Options{
            public uint Layer;
            public int Face;
            public int MaximumLevel;
            public double RadiusMeters;
            public IPlanetHeightProvider Heights;
            /// <summary>法線に使う別の高さ(null なら持たない)。</summary>
            public IPlanetShadingHeightProvider ShadingHeights;
            /// <summary>量子化の刻み(メートル)。int16 で ±32767·Step を表せる範囲に地形が収まること。全 pack で共通にする(継ぎ目のため)。</summary>
            public float Step=0.5f;
            /// <summary>付随情報に足す値(出典、天体名など)。</summary>
            public readonly System.Collections.Generic.Dictionary<string,string> Metadata=new System.Collections.Generic.Dictionary<string,string>();
        }

        /// <summary>面1つ分を output に書く。progress は 0〜1。</summary>
        public static PackWriteResult BakeFace(Options options,Stream output,Action<float> progress=null){
            if(options==null){throw new ArgumentNullException(nameof(options));}
            if(options.Heights==null){throw new ArgumentException("Heights is required.",nameof(options));}
            if(options.Face<0||options.Face>=CubeSphere.FaceCount){throw new ArgumentOutOfRangeException(nameof(options));}
            if(options.MaximumLevel<0||options.MaximumLevel>12){throw new ArgumentOutOfRangeException(nameof(options),"MaximumLevel must be 0..12.");}
            if(!LogicalScalar.TryFromFloat((float)options.RadiusMeters,out LogicalScalar logicalRadius)){throw new ArgumentOutOfRangeException(nameof(options),"The radius is not representable.");}

            var packOptions=new PackWriterOptions{Layer=options.Layer,Face=(byte)options.Face,MinLevel=0,MaxLevel=(byte)options.MaximumLevel,DefaultKind=CellHeightGridCodec.Kind};
            packOptions.Metadata["format"]="cell-heights";
            packOptions.Metadata["radius"]=options.RadiusMeters.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
            packOptions.Metadata["step"]=options.Step.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
            packOptions.Metadata["cellQuads"]=PlanetLayerSource.CellQuads.ToString(System.Globalization.CultureInfo.InvariantCulture);
            packOptions.Metadata["shading"]=options.ShadingHeights!=null?"1":"0";
            foreach(System.Collections.Generic.KeyValuePair<string,string> pair in options.Metadata){packOptions.Metadata[pair.Key]=pair.Value;}
            var writer=new PackWriter(packOptions);

            var builder=new PlanetCellMeshBuilder(PlanetLayerSource.CellQuads);
            int ring=builder.RingSide;
            int count=ring*ring;
            var x=new double[count];var y=new double[count];var z=new double[count];
            var heights=new double[count];
            var shades=options.ShadingHeights!=null?new double[count]:null;
            double total=0;
            for(int level=0;level<=options.MaximumLevel;level++){total+=Math.Pow(4.0,level);}
            double done=0;
            for(int level=0;level<=options.MaximumLevel;level++){
                ulong cells=1UL<<(2*level);
                // 実行時の選択が使う、この階層の 1 quad の弧長(帯域制限の間隔)。
                double spacing=Math.PI*0.5*options.RadiusMeters*Math.Pow(2.0,-level)/PlanetLayerSource.CellQuads;
                for(ulong d=0;d<cells;d++){
                    SpatialOrder.InverseHilbert(level,d,out uint cx,out uint cy);
                    var key=new PlanetCellKey(options.Face,level,new PlanetCellCoordinate(cx,0),new PlanetCellCoordinate(cy,0));
                    if(!PlanetCellFrame.TryCreate(in key,in logicalRadius,out PlanetCellFrame frame)){throw new InvalidOperationException("Cannot create the frame of "+key+".");}
                    builder.GridDirections(in frame,options.RadiusMeters,x,y,z);
                    for(int i=0;i<count;i++){
                        heights[i]=options.Heights.SampleHeightMeters(x[i],y[i],z[i],spacing);
                        if(shades!=null){shades[i]=options.ShadingHeights.SampleShadingHeightMeters(x[i],y[i],z[i],spacing);}
                    }
                    writer.AddTile(level,cx,cy,CellHeightGridCodec.Encode(heights,shades,ring,options.Step));
                    done++;
                    if(progress!=null&&((long)done&255)==0){progress((float)(done/total));}
                }
            }
            progress?.Invoke(1f);
            return writer.Finish(output);
        }
    }
}
