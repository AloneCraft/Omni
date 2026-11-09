using System;
using System.Diagnostics;
using System.IO;
using Omni.Streaming.Formats;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;
using Debug=UnityEngine.Debug;

namespace Omni.Moon.Editor{
    /// <summary>
    /// 月の高さの pack(.otp)を作る。元は PlanetSurface の LOLA(5760×2880、float32、メートル、約 1.9 km/画素)で、立方体の6面ごとに1ファイル
    /// (<see cref="MoonDefinition.HeightPackName"/>)へ、階層 0〜<see cref="MoonDefinition.PackMaximumLevel"/> の全 Cell の格子の高さを焼く。
    /// 出力先の既定は Assets/StreamingAssets/MoonPacks(.gitignore 済みの生成物。開発用の既定の取得元)。公開用はこのフォルダの中身を配信側へ置く。
    /// より細かい元データ(LOLA 64ppd など)を使うときは、元の取得(Tools/Get-PlanetSurfaceOriginal.ps1)の後に、ここの高さの供給元を差し替える。
    /// </summary>
    public static class MoonPackBuilder{
        public const string LolaPath="Assets/Omni/Demos/PlanetSurface/Data/lola-5760x2880-meters.bytes";
        public const int LolaWidth=5760,LolaHeight=2880;
        public const string DefaultOutput="Assets/StreamingAssets/MoonPacks";

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Moon/Build Height Packs")]
#endif
        private static void BuildFromMenu(){
            string report=Build(DefaultOutput,MoonDefinition.PackMaximumLevel);
            Debug.Log(report);
            AssetDatabase.Refresh();
        }

        /// <summary>batchmode の入口(-executeMethod)。引数 -moonPackOutput=パス、-moonPackLevel=階層 で変えられる。</summary>
        public static void BuildCommandLine(){
            try{
                string output=DefaultOutput;
                int level=MoonDefinition.PackMaximumLevel;
                foreach(string argument in Environment.GetCommandLineArgs()){
                    if(argument.StartsWith("-moonPackOutput=",StringComparison.Ordinal)){output=argument.Substring("-moonPackOutput=".Length);}
                    else if(argument.StartsWith("-moonPackLevel=",StringComparison.Ordinal)){level=int.Parse(argument.Substring("-moonPackLevel=".Length));}
                }
                Debug.Log(Build(output,level));
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        public static IPlanetHeightProvider LoadLola(){
            var data=AssetDatabase.LoadAssetAtPath<TextAsset>(LolaPath);
            if(data==null){throw new InvalidOperationException("The LOLA height data was not found: "+LolaPath);}
            float[] values=data.GetData<float>().ToArray();
            if(values.Length!=LolaWidth*LolaHeight){throw new InvalidOperationException("Unexpected LOLA size: "+values.Length);}
            return new PlanetEquirectangularHeightProvider(values,LolaWidth,LolaHeight,MoonDefinition.RadiusMeters);
        }

        public static string Build(string outputFolder,int maximumLevel){
            Directory.CreateDirectory(outputFolder);
            var timer=Stopwatch.StartNew();
            IPlanetHeightProvider lola=LoadLola();
            long total=0;
            var report=new System.Text.StringBuilder();
            for(int face=0;face<MoonDefinition.FaceCount;face++){
                var options=new CellHeightPackBaker.Options{
                    Layer=MoonDefinition.HeightLayer,Face=face,MaximumLevel=maximumLevel,RadiusMeters=MoonDefinition.RadiusMeters,
                    Heights=lola,Step=MoonDefinition.HeightStepMeters,
                };
                options.Metadata["body"]="Moon";
                options.Metadata["source"]="NASA LRO LOLA (SVS 4720), 5760x2880";
                options.Metadata["credit"]=MoonDefinition.Credits;
                string path=Path.Combine(outputFolder,MoonDefinition.HeightPackName(face));
                PackWriteResult result;
                using(var stream=new FileStream(path,FileMode.Create,FileAccess.Write)){
                    result=CellHeightPackBaker.BakeFace(options,stream);
                }
                total+=(long)result.TotalBytes;
                report.Append("face ").Append(face).Append(": ").Append(result.TileCount).Append(" cells, ").Append(result.EntryCount).Append(" entries, ")
                    .Append((result.TotalBytes/1024.0).ToString("0")).Append(" KB\n");
            }
            return "Moon height packs (levels 0.."+maximumLevel+") written to "+outputFolder+": "+(total/1048576.0).ToString("0.00")+" MB in "+timer.Elapsed.TotalSeconds.ToString("0.0")+" s\n"+report;
        }
    }
}
