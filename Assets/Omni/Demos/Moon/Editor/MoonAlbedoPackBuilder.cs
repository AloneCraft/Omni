using System;
using System.Diagnostics;
using System.IO;
using Omni.Streaming.Formats;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.Streaming;
using Debug=UnityEngine.Debug;

namespace Omni.Moon.Editor{
    /// <summary>
    /// 月の色の pack(.otp)を作る。元は PlanetSurface の LROC(4096×2048、NASA LRO LROC)。立方体の6面ごとに1ファイル(<see cref="MoonDefinition.AlbedoPackName"/>)へ、
    /// 階層 0〜<see cref="MoonDefinition.AlbedoMaximumLevel"/> の全 Cell を、Cell ごとの画像タイル(BC1、<see cref="MoonDefinition.AlbedoTileSize"/> 四方、余白つき)として焼く。
    /// 色は equirectangular 画像の双一次補間(経度は巻き込み、緯度は端で止める)。出力先の既定は高さの pack と同じ(Assets/StreamingAssets/MoonPacks)。
    /// </summary>
    public static class MoonAlbedoPackBuilder{
        public const string LrocPath="Assets/Omni/Demos/PlanetSurface/Textures/LrocGlobal4k.png";

        /// <summary>equirectangular の画像(行は下から上、列は経度 −180° から東へ)の、方向の色(sRGB の 0〜255)。</summary>
        public sealed class EquirectangularSampler{
            private readonly Color32[] pixels;
            private readonly int width,height;

            public EquirectangularSampler(Color32[] pixels,int width,int height){
                if(pixels==null||pixels.Length!=width*height||width<2||height<2){throw new ArgumentException("The image size does not match its pixels.");}
                this.pixels=pixels;this.width=width;this.height=height;
            }

            public void Sample(double x,double y,double z,out byte r,out byte g,out byte b){
                // shader(MoonTerrainPass.hlsl の MoonUvFromDirection)と同じ規則: Y が北極、u = (atan2(z, x) + π) / 2π、v = asin(y) / π + 0.5。
                double u=(Math.Atan2(z,x)+Math.PI)/(2.0*Math.PI);
                double v=Math.Asin(Math.Max(-1.0,Math.Min(1.0,y)))/Math.PI+0.5;
                double fx=u*this.width-0.5,fy=v*this.height-0.5;
                int x0=(int)Math.Floor(fx),y0=(int)Math.Floor(fy);
                double tx=fx-x0,ty=fy-y0;
                int xa=Wrap(x0,this.width),xb=Wrap(x0+1,this.width);
                int ya=Math.Max(0,Math.Min(this.height-1,y0)),yb=Math.Max(0,Math.Min(this.height-1,y0+1));
                Color32 c00=this.pixels[ya*this.width+xa],c10=this.pixels[ya*this.width+xb],c01=this.pixels[yb*this.width+xa],c11=this.pixels[yb*this.width+xb];
                r=Mix(c00.r,c10.r,c01.r,c11.r,tx,ty);g=Mix(c00.g,c10.g,c01.g,c11.g,tx,ty);b=Mix(c00.b,c10.b,c01.b,c11.b,tx,ty);
            }

            private static int Wrap(int value,int size){int m=value%size;return m<0?m+size:m;}

            private static byte Mix(byte a,byte b,byte c,byte d,double tx,double ty){
                double top=a*(1-tx)+b*tx,bottom=c*(1-tx)+d*tx;
                return (byte)Math.Round(top*(1-ty)+bottom*ty);
            }
        }

        public static EquirectangularSampler LoadLroc(){
            string full=Path.GetFullPath(LrocPath);
            if(!File.Exists(full)){throw new InvalidOperationException("The LROC image was not found: "+LrocPath);}
            // 取り込み設定(読み取り可能か)に依らず、ファイルから読む。
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try{
                if(!ImageConversion.LoadImage(texture,File.ReadAllBytes(full),false)){throw new InvalidOperationException("Could not decode "+LrocPath);}
                return new EquirectangularSampler(texture.GetPixels32(),texture.width,texture.height);
            }finally{UnityEngine.Object.DestroyImmediate(texture);}
        }

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Moon/Build Albedo Packs")]
#endif
        private static void BuildFromMenu(){
            Debug.Log(Build(MoonPackBuilder.DefaultOutput,MoonDefinition.AlbedoMaximumLevel));
            AssetDatabase.Refresh();
        }

        public static string Build(string outputFolder,int maximumLevel){
            Directory.CreateDirectory(outputFolder);
            var timer=Stopwatch.StartNew();
            EquirectangularSampler lroc=LoadLroc();
            long total=0;
            var report=new System.Text.StringBuilder();
            for(int face=0;face<MoonDefinition.FaceCount;face++){
                var options=new CellAlbedoPackBaker.Options{
                    Layer=MoonDefinition.AlbedoLayer,Face=face,MaximumLevel=maximumLevel,Size=MoonDefinition.AlbedoSize,Border=MoonDefinition.AlbedoBorder,
                    Sampler=lroc.Sample,
                };
                options.Metadata["body"]="Moon";
                options.Metadata["source"]="NASA LRO LROC (SVS 4720), 4096x2048";
                options.Metadata["credit"]=MoonDefinition.Credits;
                string path=Path.Combine(outputFolder,MoonDefinition.AlbedoPackName(face));
                PackWriteResult result;
                using(var stream=new FileStream(path,FileMode.Create,FileAccess.Write)){
                    result=CellAlbedoPackBaker.BakeFace(options,stream);
                }
                total+=(long)result.TotalBytes;
                report.Append("face ").Append(face).Append(": ").Append(result.TileCount).Append(" tiles, ").Append(result.ContentCount).Append(" distinct, ")
                    .Append((result.TotalBytes/1024.0).ToString("0")).Append(" KB\n");
            }
            return "Moon albedo packs (levels 0.."+maximumLevel+") written to "+outputFolder+": "+(total/1048576.0).ToString("0.00")+" MB in "+timer.Elapsed.TotalSeconds.ToString("0.0")+" s\n"+report;
        }

        /// <summary>batchmode の入口(-executeMethod)。高さと色の pack を両方作る。引数 -moonPackOutput=パス。</summary>
        public static void BuildAllCommandLine(){
            try{
                string output=MoonPackBuilder.DefaultOutput;
                foreach(string argument in Environment.GetCommandLineArgs()){
                    if(argument.StartsWith("-moonPackOutput=",StringComparison.Ordinal)){output=argument.Substring("-moonPackOutput=".Length);}
                }
                Debug.Log(MoonPackBuilder.Build(output,MoonDefinition.PackMaximumLevel));
                Debug.Log(Build(output,MoonDefinition.AlbedoMaximumLevel));
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
