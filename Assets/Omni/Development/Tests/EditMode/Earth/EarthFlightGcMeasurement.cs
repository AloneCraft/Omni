using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Earth.Demo;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Earth.Tests{
    /// <summary>
    /// Earth.unity の決まった飛行(<see cref="EarthFlight"/>、約 70 秒)を実際に Play で通し、1 フレームあたりの GC 割り当て(回数・バイト数)と GC の回数を記録する。
    /// 地形生成・つなぎ目の公開・地面の木や岩を含む、プロセス全体の割り当てが対象。通常の回帰には入れず、メソッドの完全な名前を指定して動かす
    /// (<c>run-earth-tests:Omni.Earth.Tests.EarthFlightGcMeasurement.FlightAllocationPerFrame</c>)。
    /// 結果は <c>TestResults/EarthGc/</c> に残る。割り当ての削減前後は、この同じ飛行で比べる。
    /// </summary>
    public sealed class EarthFlightGcMeasurement{
        private const string ScenePath="Assets/Omni/Development/Earth/Earth.unity";
        private const double StartTimeoutSeconds=90,FlightTimeoutSeconds=400;

        private static string ResultDirectory(){
            string directory=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"TestResults","EarthGc");Directory.CreateDirectory(directory);return directory;
        }

        /// <summary>1 回の飛行の記録(フレームごと)。</summary>
        private sealed class FlightRecording{
            public readonly List<long> Counts=new List<long>(4096),Sizes=new List<long>(4096);public readonly List<double> FrameMs=new List<double>(4096),Times=new List<double>(4096);
            public int VertexRecycled,VertexAllocated;public long StartupAllocations,StartupBytes;public int StartupFrames,Gc0,Gc1,Gc2;public double RealSeconds;public bool Finished;
        }

        /// <summary>
        /// Play に入った後の記録。Play の出入り(<see cref="EnterPlayMode"/>)は入れ子の列挙子の中では動かないので、試験メソッドの最上位で行い、ここは null だけを返す。
        /// </summary>
        private static IEnumerator RecordFlight(FlightRecording recording){
            int recycled0=VirtualGeometry.World.PlanetMeshGeometrySource.TotalVerticesRecycled,allocated0=VirtualGeometry.World.PlanetMeshGeometrySource.TotalVerticesAllocated;
            var count=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocation In Frame Count");
            var bytes=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
            Assert.That(count.Valid&&bytes.Valid,Is.True,"GC の計測器が使える");
            var flight=UnityEngine.Object.FindFirstObjectByType<EarthFlight>();
            Assert.That(flight,Is.Not.Null,"Earth.unity に EarthFlight がある");

            // 起動(侵食の計算など)が終わって飛行が始まるまで待つ。その間の割り当ては別に数える。
            double waitStart=Time.realtimeSinceStartupAsDouble;
            while(!flight.Playing&&Time.realtimeSinceStartupAsDouble-waitStart<StartTimeoutSeconds){
                yield return null;recording.StartupAllocations+=count.LastValue;recording.StartupBytes+=bytes.LastValue;recording.StartupFrames++;
            }
            Assert.That(flight.Playing,Is.True,"飛行が始まる");

            int gc0=GC.CollectionCount(0),gc1=GC.CollectionCount(1),gc2=GC.CollectionCount(2);
            double begin=Time.realtimeSinceStartupAsDouble;
            while(flight.Playing&&Time.realtimeSinceStartupAsDouble-begin<FlightTimeoutSeconds){
                yield return null;
                recording.Counts.Add(count.LastValue);recording.Sizes.Add(bytes.LastValue);recording.FrameMs.Add(Time.unscaledDeltaTime*1000.0);recording.Times.Add(flight.Time);
            }
            recording.Gc0=GC.CollectionCount(0)-gc0;recording.Gc1=GC.CollectionCount(1)-gc1;recording.Gc2=GC.CollectionCount(2)-gc2;
            recording.RealSeconds=Time.realtimeSinceStartupAsDouble-begin;recording.Finished=!flight.Playing;
            recording.VertexRecycled=VirtualGeometry.World.PlanetMeshGeometrySource.TotalVerticesRecycled-recycled0;recording.VertexAllocated=VirtualGeometry.World.PlanetMeshGeometrySource.TotalVerticesAllocated-allocated0;
            count.Dispose();bytes.Dispose();
        }

        private static void WriteFlightResults(FlightRecording r){
            string directory=ResultDirectory();
            var csv=new StringBuilder("flightTime,allocCount,allocBytes,frameMs\n");
            for(int i=0;i<r.Counts.Count;i++){csv.Append(r.Times[i].ToString("F2",CultureInfo.InvariantCulture)).Append(',').Append(r.Counts[i]).Append(',').Append(r.Sizes[i]).Append(',').Append(r.FrameMs[i].ToString("F1",CultureInfo.InvariantCulture)).Append('\n');}
            File.WriteAllText(Path.Combine(directory,"flight-gc.csv"),csv.ToString());
            string summary=Summarize(r.Counts,r.Sizes,r.FrameMs,r.StartupFrames,r.StartupAllocations,r.StartupBytes,r.Gc0,r.Gc1,r.Gc2,r.RealSeconds,r.Finished)
                +"\nvertexArrays recycled="+r.VertexRecycled+" allocated="+r.VertexAllocated;
            File.WriteAllText(Path.Combine(directory,"flight-gc-summary.txt"),summary);
            TestContext.WriteLine("EARTH_FLIGHT_GC "+summary.Replace("\n"," | "));
            Assert.That(r.Counts.Count,Is.GreaterThan(30),"飛行のフレームを記録できた");
        }

        /// <summary>1 フレームごとの GC.Alloc の回数・バイト数・フレーム時間と、GC の回数を <c>flight-gc.csv</c> / <c>flight-gc-summary.txt</c> に書く。</summary>
        [UnityTest,Explicit("実際の飛行を Play で再生する測定(約 2 分)。名前を指定して動かす。")]
        [Timeout(900000)]
        public IEnumerator FlightAllocationPerFrame(){
            Assert.That(SceneManager.GetSceneByPath(ScenePath).isLoaded,Is.False,"テストランナーの一時シーンで実行する。");
            Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
            Assert.That(SceneManager.SetActiveScene(scene),Is.True);
            yield return new EnterPlayMode();
            Assert.That(Application.isPlaying,Is.True);
            var recording=new FlightRecording();
            yield return RecordFlight(recording);
            yield return new ExitPlayMode();
            Scene loaded=SceneManager.GetSceneByPath(ScenePath);if(loaded.isLoaded){EditorSceneManager.CloseScene(loaded,true);}
            WriteFlightResults(recording);
        }

        /// <summary>
        /// 手放された Cell の頂点配列(使い回しの対象)を NaN で潰した状態で、同じ飛行を通す。手放した後にその配列を読む持ち主がいれば、
        /// 値が壊れて region の作成などが失敗し、エラーがログに出る。エラーが 0 件なら、使い回しの数え方に漏れがないことの実地の確認になる。
        /// 割り当ての測定(<see cref="FlightAllocationPerFrame"/>と同じ記録)も同時に取る。
        /// </summary>
        [UnityTest,Explicit("手放した頂点配列を NaN で潰して飛行を通す測定(約 2 分)。名前を指定して動かす。")]
        [Timeout(900000)]
        public IEnumerator FlightWithPoisonedRecycledVerticesHasNoErrors(){
            Assert.That(SceneManager.GetSceneByPath(ScenePath).isLoaded,Is.False,"テストランナーの一時シーンで実行する。");
            int errors=0;string first=null;
            Application.LogCallback handler=(condition,stack,type)=>{if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert){System.Threading.Interlocked.Increment(ref errors);first??=condition;}};
            Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
            Assert.That(SceneManager.SetActiveScene(scene),Is.True);
            yield return new EnterPlayMode();
            Assert.That(Application.isPlaying,Is.True);
            Application.logMessageReceivedThreaded+=handler;VirtualGeometry.World.PlanetMeshGeometrySource.PoisonRecycledVertices=true;
            var recording=new FlightRecording();
            yield return RecordFlight(recording);
            Application.logMessageReceivedThreaded-=handler;VirtualGeometry.World.PlanetMeshGeometrySource.PoisonRecycledVertices=false;
            yield return new ExitPlayMode();
            Scene loaded=SceneManager.GetSceneByPath(ScenePath);if(loaded.isLoaded){EditorSceneManager.CloseScene(loaded,true);}
            WriteFlightResults(recording);
            Assert.That(errors,Is.Zero,"手放した配列を読む持ち主がいる(最初のエラー): "+first);
        }

        /// <summary>
        /// 飛行の一部(道筋の時刻 15〜35 秒)をプロファイラで記録し、GC.Alloc を「どの処理の下で、何回・何バイト」に集計する。
        /// 主スレッドとプロファイラに登録されたスレッドが対象(未登録のスレッドの確保は、<see cref="FlightAllocationPerFrame"/> の全体の数との差になる)。
        /// 結果は <c>TestResults/EarthGc/flight-gc-attribution.txt</c>。
        /// </summary>
        [UnityTest,Explicit("実際の飛行をプロファイラ付きで再生する測定(約 2 分)。名前を指定して動かす。")]
        [Timeout(900000)]
        public IEnumerator FlightAllocationAttribution(){
            Assert.That(SceneManager.GetSceneByPath(ScenePath).isLoaded,Is.False,"テストランナーの一時シーンで実行する。");
            string directory=ResultDirectory();
            string raw=Path.Combine(directory,"flight-profile.raw");
            foreach(string old in Directory.GetFiles(directory,"flight-profile*")){File.Delete(old);}
            Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
            Assert.That(SceneManager.SetActiveScene(scene),Is.True);
            yield return new EnterPlayMode();
            var flight=UnityEngine.Object.FindAnyObjectByType<EarthFlight>();
            Assert.That(flight,Is.Not.Null);
            double waitStart=Time.realtimeSinceStartupAsDouble;
            while(!flight.Playing&&Time.realtimeSinceStartupAsDouble-waitStart<StartTimeoutSeconds){yield return null;}
            Assert.That(flight.Playing,Is.True,"飛行が始まる");
            double begin=Time.realtimeSinceStartupAsDouble;
            while(flight.Playing&&flight.Time<15&&Time.realtimeSinceStartupAsDouble-begin<FlightTimeoutSeconds){yield return null;}
            Profiler.logFile=raw;Profiler.enableBinaryLog=true;Profiler.enableAllocationCallstacks=true;Profiler.enabled=true;
            while(flight.Playing&&flight.Time<35&&Time.realtimeSinceStartupAsDouble-begin<FlightTimeoutSeconds){yield return null;}
            Profiler.enabled=false;Profiler.enableAllocationCallstacks=false;Profiler.enableBinaryLog=false;Profiler.logFile="";
            yield return new ExitPlayMode();
            Scene loaded=SceneManager.GetSceneByPath(ScenePath);if(loaded.isLoaded){EditorSceneManager.CloseScene(loaded,true);}

            string file=File.Exists(raw)?raw:Path.ChangeExtension(raw,".data");
            Assert.That(File.Exists(file),Is.True,"プロファイラの記録がある: "+raw);
            Assert.That(ProfilerDriver.LoadProfile(file,false),Is.True);
            string report=Attribute(ProfilerDriver.firstFrameIndex,ProfilerDriver.lastFrameIndex);
            ProfilerDriver.ClearAllFrames();
            File.WriteAllText(Path.Combine(directory,"flight-gc-attribution.txt"),report);
            TestContext.WriteLine("EARTH_FLIGHT_GC_ATTRIBUTION "+report.Replace("\n"," | "));
        }

        private static string Attribute(int first,int last){
            var byPath=new Dictionary<string,long[]>();var byThread=new Dictionary<string,long[]>();int frames=0;
            for(int frame=first;frame<=last;frame++){
                bool any=false;
                for(int thread=0;thread<64;thread++){
                    using(RawFrameDataView view=ProfilerDriver.GetRawFrameDataView(frame,thread)){
                        if(view==null||!view.valid){break;}
                        any=true;string threadName=view.threadName;var names=new string[256];var addresses=new List<ulong>();var ends=new int[256];int level=-1;
                        for(int i=0;i<view.sampleCount;i++){
                            // サンプルは深さ優先の順。子孫の最後の番号(ends)を超えたら、1 つ浅い階層へ戻る。
                            while(level>=0&&i>ends[level]){level--;}
                            level++;int depth=Math.Min(level,255);string name=view.GetSampleName(i);names[depth]=name;ends[depth]=i+view.GetSampleChildrenCountRecursive(i);
                            if(name!="GC.Alloc"){continue;}
                            long size=view.GetSampleMetadataCount(i)>0?view.GetSampleMetadataAsLong(i,0):0;
                            // 確保した場所(呼び出し元の関数と行)。コールスタックが取れたときは、処理の名前より細かい単位で集計する。
                            Add(byPath,threadName+" | "+Path3(names,depth)+" => "+Where(view,i,addresses),size);Add(byThread,threadName,size);
                        }
                    }
                }
                if(any){frames++;}
            }
            var inv=CultureInfo.InvariantCulture;var sb=new StringBuilder();
            sb.Append("frames=").Append(frames).Append('\n');
            sb.Append("== スレッドごと(回数 / MB / スレッド) ==\n");
            foreach(var pair in Sorted(byThread,false)){sb.Append(pair.Value[0]).Append('\t').Append((pair.Value[1]/1048576.0).ToString("F1",inv)).Append('\t').Append(pair.Key).Append('\n');}
            sb.Append("== 回数の多い順(回数 / MB / 処理) ==\n");
            int n=0;foreach(var pair in Sorted(byPath,false)){if(n++>=40){break;}sb.Append(pair.Value[0]).Append('\t').Append((pair.Value[1]/1048576.0).ToString("F1",inv)).Append('\t').Append(pair.Key).Append('\n');}
            sb.Append("== バイト数の多い順(回数 / MB / 処理) ==\n");
            n=0;foreach(var pair in Sorted(byPath,true)){if(n++>=40){break;}sb.Append(pair.Value[0]).Append('\t').Append((pair.Value[1]/1048576.0).ToString("F1",inv)).Append('\t').Append(pair.Key).Append('\n');}
            return sb.ToString();
        }
        private static string Where(RawFrameDataView view,int sample,List<ulong> addresses){
            addresses.Clear();view.GetSampleCallstack(sample,addresses);if(addresses.Count==0){return "(no callstack)";}
            var sb=new StringBuilder();int used=0;
            for(int k=0;k<addresses.Count&&used<3;k++){
                var info=view.ResolveMethodInfo(addresses[k]);string method=info.methodName;if(string.IsNullOrEmpty(method)){continue;}
                if(method.StartsWith("GC.")||method.Contains("Alloc")&&method.Contains("Unity")){continue;}
                if(used>0){sb.Append(" < ");}sb.Append(method);if(info.sourceFileLine>0){sb.Append(':').Append(info.sourceFileLine);}used++;
            }
            return sb.Length==0?"(unresolved)":sb.ToString();
        }
        private static string Path3(string[] names,int depth){
            var parts=new List<string>(3);for(int d=depth-1;d>=0&&parts.Count<3;d--){if(names[d]!=null){parts.Add(names[d]);}}
            parts.Reverse();return parts.Count==0?"(root)":string.Join(" > ",parts);
        }
        private static void Add(Dictionary<string,long[]> map,string key,long size){
            if(!map.TryGetValue(key,out var value)){value=new long[2];map[key]=value;}value[0]++;value[1]+=size;
        }
        private static List<KeyValuePair<string,long[]>> Sorted(Dictionary<string,long[]> map,bool byBytes){
            var list=new List<KeyValuePair<string,long[]>>(map);list.Sort((a,b)=>byBytes?b.Value[1].CompareTo(a.Value[1]):b.Value[0].CompareTo(a.Value[0]));return list;
        }

        private static string Summarize(List<long> counts,List<long> sizes,List<double> frameMs,int startupFrames,long startupAllocations,long startupBytes,int gc0,int gc1,int gc2,double realSeconds,bool finished){
            var sortedCounts=new List<long>(counts);sortedCounts.Sort();var sortedSizes=new List<long>(sizes);sortedSizes.Sort();var sortedMs=new List<double>(frameMs);sortedMs.Sort();
            double Mean(List<long> v){double sum=0;for(int i=0;i<v.Count;i++){sum+=v[i];}return v.Count==0?0:sum/v.Count;}
            double MeanMs(List<double> v){double sum=0;for(int i=0;i<v.Count;i++){sum+=v[i];}return v.Count==0?0:sum/v.Count;}
            long Percentile(List<long> sorted,double p)=>sorted.Count==0?0:sorted[Math.Min(sorted.Count-1,(int)(p*(sorted.Count-1)))];
            double PercentileMs(List<double> sorted,double p)=>sorted.Count==0?0:sorted[Math.Min(sorted.Count-1,(int)(p*(sorted.Count-1)))];
            long total=0,totalBytes=0;for(int i=0;i<counts.Count;i++){total+=counts[i];totalBytes+=sizes[i];}
            var inv=CultureInfo.InvariantCulture;
            return "finished="+finished+" realSeconds="+realSeconds.ToString("F1",inv)+" flightFrames="+counts.Count+"\n"
                +"allocCountPerFrame mean="+Mean(counts).ToString("F0",inv)+" p50="+Percentile(sortedCounts,.5)+" p95="+Percentile(sortedCounts,.95)+" max="+Percentile(sortedCounts,1)+" total="+total+"\n"
                +"allocBytesPerFrame mean="+Mean(sizes).ToString("F0",inv)+" p95="+Percentile(sortedSizes,.95)+" max="+Percentile(sortedSizes,1)+" totalMB="+(totalBytes/1048576.0).ToString("F1",inv)+"\n"
                +"frameMs mean="+MeanMs(frameMs).ToString("F1",inv)+" p95="+PercentileMs(sortedMs,.95).ToString("F1",inv)+" max="+PercentileMs(sortedMs,1).ToString("F1",inv)+"\n"
                +"gcCollections gen0="+gc0+" gen1="+gc1+" gen2="+gc2+"\n"
                +"startup frames="+startupFrames+" allocs="+startupAllocations+" bytesMB="+(startupBytes/1048576.0).ToString("F1",inv);
        }
    }
}
