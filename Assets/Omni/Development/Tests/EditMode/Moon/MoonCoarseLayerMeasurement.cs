using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Streaming;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon.Tests{
    /// <summary>
    /// 常駐する粗い層(<see cref="ResidentCellHeights"/>)の階層を決める測定(2026-11-12 の設計「PlanetSurface の高さの部品を VG へ一本化」の段 1)。
    /// 実際の月のパック(Assets/StreamingAssets/MoonPacks)を読み、階層ごとに 容量・揃うまでの時間・細かい格子(階層 4)との高さの差(届いた瞬間の跳び)を測る。
    /// 結果は TestResults/PlanetSurfaceMigration/coarse-level-*.json。パックが無い環境では Inconclusive。
    /// Unity のテスト実行は [Explicit] でもアセンブリ全体の実行に含めるので、依頼のファイル
    /// (TestResults/PlanetSurfaceMigration/measure-coarse-level.request)があるときだけ測る(無ければ Ignore)。
    /// </summary>
    [Explicit("測定用。設計の段 1 で一度だけ実行する")]
    public sealed class MoonCoarseLayerMeasurement{
        [Test]
        public void MeasureResidentCoarseLevels(){
            string request=Path.GetFullPath(Path.Combine(Application.dataPath,"../TestResults/PlanetSurfaceMigration/measure-coarse-level.request"));
            if(!File.Exists(request)){Assert.Ignore("測定の依頼がありません: "+request);}
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"StreamingAssets/MoonPacks"));
            if(!File.Exists(Path.Combine(folder,MoonDefinition.HeightPackName(0)))){Assert.Inconclusive("MoonPacks がありません: "+folder);}
            var settings=ScriptableObject.CreateInstance<MoonStreamingSettings>();
            settings.BaseLocation=folder;
            var json=new StringBuilder("{\n  \"packs\": \""+folder.Replace("\\","/")+"\",\n  \"fineLevel\": "+MoonDefinition.PackMaximumLevel+",\n  \"levels\": [\n");
            try{
                using(MoonStreaming streaming=MoonStreaming.Create(settings)){
                    var fine=new StreamedCellHeightSource(streaming.Host,MoonDefinition.HeightLayer,MoonDefinition.PackMaximumLevel){MaximumPinned=100000,PinFrames=int.MaxValue/2};
                    var fineHeights=new StreamedPlanetHeightProvider(fine,MoonDefinition.HeightMaximumMeters);
                    // 方向の組: 全球の一様な 600 方向と、到着地点(0N/0E。VG の向きで +X)の周り ±20 km の 400 方向。
                    var rnd=new System.Random(20261112);
                    var dirs=new double[1000][];
                    for(int i=0;i<600;i++){
                        double z=rnd.NextDouble()*2-1,a=rnd.NextDouble()*2*Math.PI,r=Math.Sqrt(1-z*z);
                        dirs[i]=new[]{r*Math.Cos(a),z,r*Math.Sin(a)};
                    }
                    for(int i=600;i<1000;i++){
                        double e=(rnd.NextDouble()*2-1)*20000/MoonDefinition.RadiusMeters,n=(rnd.NextDouble()*2-1)*20000/MoonDefinition.RadiusMeters;
                        double l=Math.Sqrt(1+Math.Tan(e)*Math.Tan(e)+Math.Tan(n)*Math.Tan(n));
                        dirs[i]=new[]{1/l,Math.Tan(n)/l,Math.Tan(e)/l};
                    }
                    // 細かい格子を全部の方向で確保する。
                    int frame=1;var watch=Stopwatch.StartNew();
                    for(bool done=false;!done&&watch.Elapsed.TotalSeconds<300;frame++){
                        done=true;
                        foreach(double[] d in dirs){if(fine.RequestGridAt(d[0],d[1],d[2],1f)!=PlanetCellHeightStatus.Ready){done=false;}}
                        fine.PublishInterest(frame);streaming.Host.Tick(FrameBudget.Unlimited);
                        if(!done){System.Threading.Thread.Sleep(1);}
                    }
                    bool first=true;
                    for(int level=1;level<=3;level++){
                        using(var resident=new ResidentCellHeights(streaming.Host,MoonDefinition.HeightLayer,level,MoonDefinition.HeightMaximumMeters)){
                            var load=Stopwatch.StartNew();
                            while(!resident.IsComplete&&load.Elapsed.TotalSeconds<300){resident.Tick();streaming.Host.Tick(FrameBudget.Unlimited);System.Threading.Thread.Sleep(1);}
                            double seconds=load.Elapsed.TotalSeconds;
                            Assert.That(resident.IsComplete,Is.True,"階層 "+level+" が揃わない");
                            double globalMax=0,globalSum=0,anchorMax=0,anchorSum=0;int globalCount=0,anchorCount=0,missing=0;
                            for(int i=0;i<dirs.Length;i++){
                                double[] d=dirs[i];
                                double f=fineHeights.SampleHeightMeters(d[0],d[1],d[2],0),c=resident.SampleHeightMeters(d[0],d[1],d[2],0);
                                if(double.IsNaN(f)||double.IsNaN(c)){missing++;continue;}
                                double jump=Math.Abs(f-c);
                                if(i<600){globalMax=Math.Max(globalMax,jump);globalSum+=jump;globalCount++;}
                                else{anchorMax=Math.Max(anchorMax,jump);anchorSum+=jump;anchorCount++;}
                            }
                            if(!first){json.Append(",\n");}first=false;
                            json.Append(string.Format(CultureInfo.InvariantCulture,
                                "    {{\"level\": {0}, \"cells\": {1}, \"bytes\": {2}, \"loadSeconds\": {3:0.000}, \"quadArcMeters\": {4:0.0}, \"globalJumpMaxMeters\": {5:0.0}, \"globalJumpMeanMeters\": {6:0.0}, \"anchorJumpMaxMeters\": {7:0.0}, \"anchorJumpMeanMeters\": {8:0.0}, \"missingSamples\": {9}}}",
                                level,resident.TotalCount,resident.ByteCount,seconds,MoonDefinition.QuadArcMeters(level),
                                globalMax,globalCount>0?globalSum/globalCount:0,anchorMax,anchorCount>0?anchorSum/anchorCount:0,missing));
                            UnityEngine.Debug.Log(string.Format(CultureInfo.InvariantCulture,"[CoarseLayer] level={0} cells={1} bytes={2} load={3:0.000}s globalMax={4:0.0}m globalMean={5:0.0}m anchorMax={6:0.0}m anchorMean={7:0.0}m missing={8}",
                                level,resident.TotalCount,resident.ByteCount,seconds,globalMax,globalCount>0?globalSum/globalCount:0,anchorMax,anchorCount>0?anchorSum/anchorCount:0,missing));
                        }
                    }
                    fine.Dispose();
                }
            }finally{UnityEngine.Object.DestroyImmediate(settings);}
            json.Append("\n  ]\n}\n");
            string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../TestResults/PlanetSurfaceMigration"));
            Directory.CreateDirectory(output);
            string path=Path.Combine(output,"coarse-level-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+".json");
            File.WriteAllText(path,json.ToString());
            UnityEngine.Debug.Log("[CoarseLayer] wrote "+path);
        }
    }
}
