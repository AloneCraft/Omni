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
        private const string ScenePath="Assets/Developer/Prototypes/Earth/Earth.unity";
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
            var flight=UnityEngine.Object.FindAnyObjectByType<EarthFlight>();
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

        /// <summary>
        /// 飛行の 3 つの区間で、主スレッドの CPU の時間を「プロファイラーの分類ごと」と「自分の時間の長い関数ごと」に集計する。
        /// A 上空(飛行の 20〜40 秒)、B 降りる(50〜62 秒)、D 森の近く(62 秒〜飛行の終わり)、C 止まった地上(飛行が終わって止まり、細かさが仕上がるまで 300 フレーム待った後の 300 フレーム。確保の出どころも数える)。
        /// Animation・GarbageCollector が本当に重いのか、グラフの色の取り違えなのかを数で確かめる。結果は <c>TestResults/EarthGc/flight-cpu-breakdown.txt</c>。
        /// </summary>
        [UnityTest,Explicit("実際の飛行をプロファイラ付きで再生し、CPU の時間を分類と関数ごとに集計する測定(約 3 分)。名前を指定して動かす。")]
        [Timeout(900000)]
        public IEnumerator FlightCpuBreakdown()=>RunCpuBreakdown(false);

        /// <summary>
        /// <see cref="FlightCpuBreakdown"/> と同じ飛行で、全部の区間の確保の出どころ(呼び出しの道筋)も集める。
        /// 道筋を集める費用(`Profiler.Callstack` など)が時間に上乗せされるので、時間の比較には使わない。
        /// GC のスパイクの前に、どの関数がどれだけ確保したかを見るために使う(2026-11-21)。
        /// </summary>
        [UnityTest,Explicit("確保の出どころを全区間で集める測定(約 4 分)。名前を指定して動かす。")]
        [Timeout(900000)]
        public IEnumerator FlightAllocationSources()=>RunCpuBreakdown(true);

        private IEnumerator RunCpuBreakdown(bool attributeAll){
            Assert.That(SceneManager.GetSceneByPath(ScenePath).isLoaded,Is.False,"テストランナーの一時シーンで実行する。");
            string directory=ResultDirectory();
            foreach(string old in Directory.GetFiles(directory,"flight-cpu-*")){File.Delete(old);}
            // D は利用者がプロファイラーで遅いと示した、森の近くの最後の区間(2026-11-21)。B は前の測定と比べるために残す。
            string[] names={"A 上空(飛行の 20〜40 秒)","B 降りる(飛行の 50〜62 秒)","D 森の近く(飛行の 62 秒〜終わり)","C 止まった地上(70 秒で停止し、300 フレーム待った後の 300 フレーム)"};
            string[] raws={Path.Combine(directory,"flight-cpu-a.raw"),Path.Combine(directory,"flight-cpu-b.raw"),Path.Combine(directory,"flight-cpu-d.raw"),Path.Combine(directory,"flight-cpu-c.raw")};
            const int Still=3;
            Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
            Assert.That(SceneManager.SetActiveScene(scene),Is.True);
            yield return new EnterPlayMode();
            var flight=UnityEngine.Object.FindAnyObjectByType<EarthFlight>();
            Assert.That(flight,Is.Not.Null);
            // 試験の一時 Scene の既定のカメラ(位置 (0,1,-10)、画角 60 度)も地形を描いてしまうので止める(利用者が Earth.unity だけで Play するときには無い)。
            var stopped=new List<string>();
            foreach(Camera other in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude)){
                if(other.gameObject.scene.path!=ScenePath&&other.enabled){other.enabled=false;stopped.Add(other.name+"("+other.gameObject.scene.name+")");}
            }
            // 同じカメラの音の聞き手も止める。止めないと聞き手が 2 つになり、毎フレーム警告が Console へ出て、
            // その書き出しが 1 フレーム約 8 ms を足していた(2026-11-22、測定 1 回で 9,528 件)。利用者の Play には無い重さ。
            foreach(AudioListener listener in UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude)){
                if(listener.gameObject.scene.path!=ScenePath&&listener.enabled){listener.enabled=false;}
            }
            double waitStart=Time.realtimeSinceStartupAsDouble;
            while(!flight.Playing&&Time.realtimeSinceStartupAsDouble-waitStart<StartTimeoutSeconds){yield return null;}
            Assert.That(flight.Playing,Is.True,"飛行が始まる");
            double begin=Time.realtimeSinceStartupAsDouble;
            bool TimedOut()=>Time.realtimeSinceStartupAsDouble-begin>FlightTimeoutSeconds;
            // 区間ごとの、VG が止まったカメラで前の結果を使い回したフレーム数(全部の描画器の合計)
            var reused=new int[names.Length];var perType=new string[names.Length];var rebuildReasons=new string[names.Length];var viewInfo=new string[names.Length];
            // A・B・D: 飛行の時刻で区切る(D は飛行が終わるまで)
            double[][] windows={new[]{20.0,40.0},new[]{50.0,62.0},new[]{62.0,double.MaxValue}};
            for(int w=0;w<windows.Length;w++){
                while(flight.Playing&&flight.Time<windows[w][0]&&!TimedOut()){yield return null;}
                int reusedStart=TotalReusedFrames();string typesStart=PerCameraType();StartRecording(raws[w],attributeAll);
                // BRG の全部の作り直しの回数と理由(1 フレームに複数回あれば、最後の理由だけが見える)
                var rebuilds=new Dictionary<string,int>();int attempts=Omni.BatchRendering.RadialSceneBatchRendererService.RebuildAttemptCount;
                while(flight.Playing&&flight.Time<windows[w][1]&&!TimedOut()){
                    yield return null;
                    int now=Omni.BatchRendering.RadialSceneBatchRendererService.RebuildAttemptCount;
                    if(now!=attempts){
                        string detail=Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildDetail??"";
                        string key=Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildReasons+" | "+(detail.Length>160?detail.Substring(0,160):detail);
                        rebuilds.TryGetValue(key,out int seen);rebuilds[key]=seen+(now-attempts);attempts=now;
                    }
                }
                viewInfo[w]=ViewInfo();
                var rebuildText=new StringBuilder();foreach(var pair in rebuilds){rebuildText.Append("  ").Append(pair.Value).Append(" 回\t").Append(pair.Key).Append('\n');}
                rebuildReasons[w]=rebuildText.Length==0?"  なし\n":rebuildText.ToString();
                StopRecording();reused[w]=TotalReusedFrames()-reusedStart;perType[w]="前: "+typesStart+" / 後: "+PerCameraType();
            }
            // C: 飛行が終わって止まった後、木・岩の区画の待ちが 0 の状態が 60 フレーム続くまで待ってから(最大 30 秒)、300 フレーム。
            while(flight.Playing&&!TimedOut()){yield return null;}
            double settleStart=Time.realtimeSinceStartupAsDouble;int quiet=0;
            while(quiet<60&&Time.realtimeSinceStartupAsDouble-settleStart<30){
                yield return null;
                bool pending=false;
                foreach(EarthGroundScatter scatter in UnityEngine.Object.FindObjectsByType<EarthGroundScatter>(FindObjectsInactive.Exclude)){if(scatter.PendingCount>0){pending=true;}}
                quiet=pending?0:quiet+1;
            }
            // 止まった後、細かさが仕上がるまで(読み込みが追いつくまで)の 300 フレームは記録せず、100 フレームごとの様子だけを出す。
            // 記録(C)は、その後の 300 フレーム(仕上がった後の止まった地上。2026-11-22 から。前は止まってすぐの 300 フレームで、追いつく途中を含んでいた)。
            // 100 フレームごとの、VG が前の結果を使い回した数と 1 フレームの平均(ms)(止まった後に細かさが仕上がるまでの様子を見る)
            var stillSteps=new StringBuilder(" 100 フレームごとの使い回し/平均 ms:");
            // あわせて、地表の読み込みの各段の数(待ち・作っている・作り終えて置き場待ち・退避中)と、100 フレームの間の退避・取りこぼし・細かくした数の増加を出す(仕上がりが遅い所を見る)
            for(int step=0;step<3;step++){
                int stepReused=TotalReusedFrames();double stepStart=Time.realtimeSinceStartupAsDouble;
                var stepGeometry=EarthGeometryRenderer();var stepStream=stepGeometry?.StreamingStatistics;
                long evictions0=stepStream?.Evictions??0,overflow0=stepStream?.QueueOverflow??0,requests0=stepStream?.Misses??0,refined0=stepGeometry!=null?stepGeometry.NotStableRefinedAdded:0;
                for(int i=0;i<100;i++){yield return null;}
                stillSteps.Append(' ').Append(TotalReusedFrames()-stepReused).Append('/').Append(((Time.realtimeSinceStartupAsDouble-stepStart)*10.0).ToString("F1"));
                if(stepStream!=null){
                    stillSteps.Append(" [queued=").Append(stepStream.Queued).Append(" loading=").Append(stepStream.Loading).Append(" cached=").Append(stepStream.Cached).Append(" retiring=").Append(stepStream.Retiring)
                        .Append(" uploading=").Append(stepStream.Uploading).Append(" resident=").Append(stepStream.Resident).Append(" +evict=").Append(stepStream.Evictions-evictions0)
                        .Append(" +miss=").Append(stepStream.Misses-requests0).Append(" +overflow=").Append(stepStream.QueueOverflow-overflow0).Append(" +refined=").Append(stepGeometry.NotStableRefinedAdded-refined0).Append(']');
                }
            }
            int reusedStill=TotalReusedFrames();string typesStill=PerCameraType();
            StartRecording(raws[Still],true);
            for(int i=0;i<300;i++){yield return null;}
            viewInfo[Still]=ViewInfo()+stillSteps;
            StopRecording();reused[Still]=TotalReusedFrames()-reusedStill;perType[Still]="前: "+typesStill+" / 後: "+PerCameraType();
            // 描画の段ごとの GPU の時間(ms、60 フレームの平均)。Recorder が GPU の時間を返せる段だけ出す(環境によっては 0)。
            string[] gpuSamplers={"Earth Sky Copy","Earth Sky Froxel","Earth Sky","Earth Cloud Volume","Earth Cloud Resolve","VG Draw","Draw Opaque Objects","Draw Transparent Objects",
                "Copy Depth","Copy Color","Draw Skybox","Render PostProcessing Effects","Uber Post Process","Bloom","Blit Post Processing","Final Blit","Render Main Shadowmap","Draw DepthNormals","Draw Depth Normal Prepass"};
            var gpuRecorders=new Recorder[gpuSamplers.Length];var gpuTotals=new double[gpuSamplers.Length];
            for(int g=0;g<gpuSamplers.Length;g++){gpuRecorders[g]=Recorder.Get(gpuSamplers[g]);if(gpuRecorders[g].isValid){gpuRecorders[g].enabled=true;}}
            for(int i=0;i<10;i++){yield return null;}
            for(int i=0;i<60;i++){yield return null;for(int g=0;g<gpuSamplers.Length;g++){if(gpuRecorders[g].isValid){gpuTotals[g]+=gpuRecorders[g].gpuElapsedNanoseconds/1e6;}}}
            var gpuText=new StringBuilder(" 段ごとの GPU(ms):");
            for(int g=0;g<gpuSamplers.Length;g++){if(gpuRecorders[g].isValid){gpuRecorders[g].enabled=false;if(gpuTotals[g]>0){gpuText.Append(' ').Append(gpuSamplers[g]).Append('=').Append((gpuTotals[g]/60.0).ToString("F2"));}}}
            viewInfo[Still]+=gpuText;
            // 描画の部品を 1 つずつ(前に止めた物は止めたまま)止めて、1 フレームの時間の変わり方を見る。止まった地上は GPU が律速なので、
            // 差がその部品の GPU の重さの目安になる(2026-11-22、仕上がった後も GPU を待つ時間が 1 フレーム約 38 ms あったため)。
            var ablationSteps=new List<(string Name,Action Off)>();
            foreach(EarthScatterKind kind in new[]{EarthScatterKind.TreesFar,EarthScatterKind.Trees,EarthScatterKind.Rocks}){
                foreach(EarthGroundScatter scatter in UnityEngine.Object.FindObjectsByType<EarthGroundScatter>(FindObjectsInactive.Exclude)){if(scatter.Kind==kind){var target=scatter;ablationSteps.Add((kind.ToString(),()=>target.enabled=false));}}
            }
            // 空は、雲だけを止めてから(大気は残す)、大気ごと止める
            foreach(EarthSkyRenderer sky in UnityEngine.Object.FindObjectsByType<EarthSkyRenderer>(FindObjectsInactive.Exclude)){var target=sky;ablationSteps.Add(("Clouds",()=>target.CloudMode=EarthCloudMode.None));ablationSteps.Add(("Sky",()=>target.enabled=false));}
            foreach(var geometry in UnityEngine.Object.FindObjectsByType<VirtualizedGeometry.VirtualGeometryGeometryRenderer>(FindObjectsInactive.Exclude)){var target=geometry;ablationSteps.Add(("VG "+geometry.name,()=>target.enabled=false));}
            var ablation=new StringBuilder(" 部品を順に止めた 1 フレーム(ms、60 フレームの平均): 全部");
            for(int step=-1;step<ablationSteps.Count;step++){
                if(step>=0){ablationSteps[step].Off();ablation.Append(" → ").Append(ablationSteps[step].Name).Append("を止めて");}
                for(int i=0;i<30;i++){yield return null;}
                double ablationStart=Time.realtimeSinceStartupAsDouble;
                for(int i=0;i<60;i++){yield return null;}
                ablation.Append(' ').Append(((Time.realtimeSinceStartupAsDouble-ablationStart)*1000.0/60.0).ToString("F1"));
            }
            viewInfo[Still]+=ablation;
            yield return new ExitPlayMode();
            Scene loaded=SceneManager.GetSceneByPath(ScenePath);if(loaded.isLoaded){EditorSceneManager.CloseScene(loaded,true);}

            var report=new StringBuilder();
            report.Append("主スレッドの自分の時間の 1 フレーム平均(ms)。分類の合計は、主スレッドの全部のサンプルの自分の時間の和。").Append('\n');
            report.Append("止めた Earth.unity 以外のカメラ: ").Append(stopped.Count==0?"なし":string.Join(", ",stopped)).Append('\n');
            for(int w=0;w<names.Length;w++){
                string file=File.Exists(raws[w])?raws[w]:Path.ChangeExtension(raws[w],".data");
                report.Append('\n').Append("==== ").Append(names[w]).Append(" ====").Append('\n');
                report.Append("VG が前の結果を使い回したフレーム(全描画器・全カメラの合計)=").Append(reused[w]).Append('\n');
                report.Append("VG の Camera の種類ごとの累計(使い回し/やり直し): ").Append(perType[w]).Append('\n');
                if(viewInfo[w]!=null){report.Append("区間の終わりの画面と VG: ").Append(viewInfo[w]).Append('\n');}
                if(rebuildReasons[w]!=null){report.Append("BRG の全部の作り直し(理由ごとの回数):").Append('\n').Append(rebuildReasons[w]);}
                if(!File.Exists(file)){report.Append("記録が無い: ").Append(raws[w]).Append('\n');continue;}
                Assert.That(ProfilerDriver.LoadProfile(file,false),Is.True,"記録を読める: "+file);
                report.Append(Breakdown(ProfilerDriver.firstFrameIndex,ProfilerDriver.lastFrameIndex));
                if(w==Still||attributeAll){report.Append("== 確保の出どころ ==").Append('\n').Append(Attribute(ProfilerDriver.firstFrameIndex,ProfilerDriver.lastFrameIndex));}
                ProfilerDriver.ClearAllFrames();
            }
            File.WriteAllText(Path.Combine(directory,attributeAll?"flight-allocation-sources.txt":"flight-cpu-breakdown.txt"),report.ToString());
            TestContext.WriteLine("EARTH_FLIGHT_CPU_BREAKDOWN "+report.ToString().Replace("\n"," | "));
            // 木の細部の段の切り替えは形の差し替えだけで済むので、登録の約束の変化による全部の作り直しは起きない(2026-11-21 に直した)
            foreach(string reasons in rebuildReasons){
                if(reasons!=null){Assert.That(reasons,Does.Not.Contain(nameof(Omni.BatchRendering.RadialSceneBatchRebuildReason.RegisteredRendererContractChanged)),"BRG の全部の作り直し: "+reasons);}
            }
        }

        // 描画しているカメラの画素数と、VG の描画器ごとの描いた区画の数・常駐の数(画面の大きさで VG の細かさと重さが変わるので、比べる前に揃っているかを見る)
        private static string ViewInfo(){
            var sb=new StringBuilder();
            foreach(Camera c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude)){if(c.enabled){sb.Append(c.name).Append(' ').Append(c.pixelWidth).Append('x').Append(c.pixelHeight).Append(' ');}}
            foreach(var renderer in UnityEngine.Object.FindObjectsByType<VirtualizedGeometry.VirtualGeometryGeometryRenderer>(FindObjectsInactive.Exclude)){
                sb.Append("| ").Append(renderer.name).Append(": drawn=").Append(renderer.DrawnCount).Append(" deepest=").Append(renderer.DeepestSelectedLevel).Append(' ');
                // 履歴が落ち着かなかったときの、細かくした group の増減の累計(区間の前後の差で見る)
                sb.Append("notStableRefined added=").Append(renderer.NotStableRefinedAdded).Append(" removed=").Append(renderer.NotStableRefinedRemoved).Append(' ');
                // 読み込みの状態(止まった後も細かい区画を読み込み続けるので、何が読み込みを遅らせているかを見る。累計は区間の前後の差で見る)
                var stream=renderer.StreamingStatistics;
                if(stream!=null){sb.Append("stream resident=").Append(stream.Resident).Append(" queued=").Append(stream.Queued).Append(" loading=").Append(stream.Loading).Append(" uploading=").Append(stream.Uploading)
                    .Append(" gpu=").Append(stream.GpuResidentBytes>>20).Append('/').Append(stream.GpuAllocatedBytes>>20).Append("MB requests=").Append(stream.Requests).Append(" misses=").Append(stream.Misses)
                    .Append(" evictions=").Append(stream.Evictions).Append(" overflow=").Append(stream.QueueOverflow).Append(" qualityMisses=").Append(stream.QualityTargetMisses).Append(" peakTransfer=").Append(stream.PeakTransferBytesPerFrame>>10).Append("KB ");}
                // つなぎ目の region の累計(初めて作った / GC の後に作り直した / 使い回した)。区間の前後の差で見る。
                if(renderer.Source is VirtualGeometry.World.PlanetMeshGeometrySource planet){
                    sb.Append("regions created=").Append(planet.CreatedConnectionRegions).Append(" recreated=").Append(planet.RecreatedConnectionRegions).Append(" reused=").Append(planet.ReusedConnectionRegions).Append(' ');
                }
            }
            // 森の木の置き物の累計: 使い回した / 新しく作った
            foreach(EarthGroundScatter scatter in UnityEngine.Object.FindObjectsByType<EarthGroundScatter>(FindObjectsInactive.Exclude)){
                if(scatter.TreesReused+scatter.TreesCreated>0){sb.Append("| ").Append(scatter.name).Append(" trees reused=").Append(scatter.TreesReused).Append(" created=").Append(scatter.TreesCreated).Append(' ');}
                if(scatter.TilesReused+scatter.TilesCreated>0){sb.Append("| ").Append(scatter.name).Append(" tiles reused=").Append(scatter.TilesReused).Append(" created=").Append(scatter.TilesCreated).Append(' ');}
            }
            // 区画の準備(Prepare)の累計: 呼んだ / 同じフレームで済み / 高さ待ち / 境目待ち。区間の前後の差で見る。
            sb.Append("| prepare calls=").Append(VirtualGeometry.World.PlanetMeshGeometrySource.PrepareCalls).Append(" same=").Append(VirtualGeometry.World.PlanetMeshGeometrySource.PrepareSameFrame)
                .Append(" acquire calls=").Append(VirtualizedGeometry.VirtualGeometryConnectedPool.AcquireCalls).Append(" regions=").Append(VirtualizedGeometry.VirtualGeometryConnectedPool.AcquireRegions)
                .Append(" added=").Append(VirtualizedGeometry.VirtualGeometryConnectedPool.AcquireAddedRegions).Append(" addedConnections=").Append(VirtualizedGeometry.VirtualGeometryConnectedPool.AcquireAddedConnections)
                .Append(" waitRings=").Append(VirtualGeometry.World.PlanetMeshGeometrySource.PrepareWaitRings).Append(" waitBoundary=").Append(VirtualGeometry.World.PlanetMeshGeometrySource.PrepareWaitBoundary);
            return sb.ToString();
        }

        /// <summary>
        /// 利用者が Profiler で保存した記録(<c>ProfilerCaptures</c> の一番新しい .data)を読み、前半・後半の分類と関数の内訳、
        /// GC が長かったフレームの一覧(その前の 30 フレームで確保の多かった処理)を <c>TestResults/EarthGc/capture-breakdown.txt</c> に書く(2026-11-21)。
        /// グラフの色(Animation と Scripts、GarbageCollector と Others は似ている)で判断せず、数で確かめるために使う。
        /// </summary>
        [Test,Explicit("保存した Profiler の記録を読む集計。名前を指定して動かす。")]
        public void SavedCaptureBreakdown(){
            string root=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"ProfilerCaptures");
            Assert.That(Directory.Exists(root),Is.True,"ProfilerCaptures が無い");
            var files=new List<FileInfo>(new DirectoryInfo(root).GetFiles("*.data"));
            Assert.That(files,Is.Not.Empty,"記録(.data)が無い");
            files.Sort((a,b)=>b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            string file=files[0].FullName;
            Assert.That(ProfilerDriver.LoadProfile(file,false),Is.True,"記録を読める: "+file);
            try{
                int first=ProfilerDriver.firstFrameIndex,last=ProfilerDriver.lastFrameIndex,middle=(first+last)/2;
                var report=new StringBuilder();
                report.Append("記録: ").Append(file).Append(" フレーム ").Append(first).Append("〜").Append(last).Append('\n');
                report.Append("\n==== 前半 ").Append(first).Append("〜").Append(middle).Append(" ====\n").Append(Breakdown(first,middle));
                report.Append("\n==== 後半 ").Append(middle+1).Append("〜").Append(last).Append(" ====\n").Append(Breakdown(middle+1,last));
                report.Append("\n==== GC が長かったフレーム ====\n").Append(GcSpikes(first,last));
                File.WriteAllText(Path.Combine(ResultDirectory(),"capture-breakdown.txt"),report.ToString());
                TestContext.WriteLine("CAPTURE_BREAKDOWN written");
            }finally{ProfilerDriver.ClearAllFrames();}
        }

        // フレームごとの GC.* の自分の時間を求め、長い順に 20 フレーム。各フレームの前の 30 フレーム(そのフレームを含む)で、
        // GC.Alloc の直接の親(確保した処理)ごとのバイト数の上位 5 を添える。
        private static string GcSpikes(int first,int last){
            int count=last-first+1;var gc=new double[count];var frameMs=new double[count];
            var allocByParent=new Dictionary<string,long>[count];
            for(int frame=first;frame<=last;frame++){
                int k=frame-first;allocByParent[k]=new Dictionary<string,long>();
                using(RawFrameDataView view=ProfilerDriver.GetRawFrameDataView(frame,0)){
                    if(view==null||!view.valid){continue;}
                    frameMs[k]=view.frameTimeMs;
                    var stack=new List<(int End,string Name)>();
                    for(int i=0;i<view.sampleCount;i++){
                        string name=view.GetSampleName(i)??"(名前なし)";
                        while(stack.Count>0&&stack[stack.Count-1].End<i){stack.RemoveAt(stack.Count-1);}
                        if(name=="GC.Alloc"){
                            long bytes=view.GetSampleMetadataCount(i)>0?view.GetSampleMetadataAsLong(i,0):0;
                            string parent=stack.Count>0?stack[stack.Count-1].Name:"(親なし)";
                            allocByParent[k].TryGetValue(parent,out long old);allocByParent[k][parent]=old+bytes;
                        }else if(name.StartsWith("GC.",StringComparison.Ordinal)){
                            double time=view.GetSampleTimeMs(i);int end=i+view.GetSampleChildrenCountRecursive(i);double children=0;
                            for(int j=i+1;j<=end;j+=view.GetSampleChildrenCountRecursive(j)+1){children+=view.GetSampleTimeMs(j);}
                            gc[k]+=Math.Max(0,time-children);
                        }
                        stack.Add((i+view.GetSampleChildrenCountRecursive(i),name));
                    }
                }
            }
            var order=new List<int>();for(int k=0;k<count;k++){if(gc[k]>0){order.Add(k);}}
            order.Sort((a,b)=>gc[b].CompareTo(gc[a]));
            var inv=CultureInfo.InvariantCulture;var sb=new StringBuilder();
            double totalGc=0;int over5=0;foreach(double g in gc){totalGc+=g;if(g>=5){over5++;}}
            sb.Append("GC.* の合計=").Append(totalGc.ToString("F0",inv)).Append(" ms、5 ms 以上のフレーム=").Append(over5).Append('\n');
            for(int n=0;n<order.Count&&n<20;n++){
                int k=order[n];
                sb.Append("frame ").Append(first+k).Append(" GC=").Append(gc[k].ToString("F1",inv)).Append(" ms frame=").Append(frameMs[k].ToString("F1",inv)).Append(" ms | 前 30 フレームの確保:");
                var sum=new Dictionary<string,long>();
                for(int j=Math.Max(0,k-29);j<=k;j++){foreach(var pair in allocByParent[j]){sum.TryGetValue(pair.Key,out long old);sum[pair.Key]=old+pair.Value;}}
                var list=new List<KeyValuePair<string,long>>(sum);list.Sort((a,b)=>b.Value.CompareTo(a.Value));
                for(int t=0;t<list.Count&&t<5;t++){sb.Append(' ').Append(list[t].Key).Append('=').Append((list[t].Value/1024).ToString(inv)).Append("KB");}
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // 地球の地表の VG の描画器(名前が Earth。無ければ null)
        private static VirtualizedGeometry.VirtualGeometryGeometryRenderer EarthGeometryRenderer(){
            foreach(var renderer in UnityEngine.Object.FindObjectsByType<VirtualizedGeometry.VirtualGeometryGeometryRenderer>(FindObjectsInactive.Exclude)){if(renderer.name=="Earth"){return renderer;}}
            return null;
        }
        private static int TotalReusedFrames(){
            int total=0;
            foreach(var renderer in UnityEngine.Object.FindObjectsByType<VirtualizedGeometry.VirtualGeometryGeometryRenderer>(FindObjectsInactive.Exclude)){total+=renderer.ReusedFrames;}
            return total;
        }

        // 全部の VG 描画器の、Camera の種類ごとの「使い回し/やり直し」の累計(区間の前後で読み、差で見る)。
        private static string PerCameraType(){
            var sb=new StringBuilder();
            foreach(CameraType type in new[]{CameraType.Game,CameraType.SceneView,CameraType.Preview,CameraType.Reflection}){
                int reused=0,recomputed=0;
                foreach(var renderer in UnityEngine.Object.FindObjectsByType<VirtualizedGeometry.VirtualGeometryGeometryRenderer>(FindObjectsInactive.Exclude)){reused+=renderer.ReusedFramesOf(type);recomputed+=renderer.RecomputedFrames(type);}
                if(reused+recomputed>0){sb.Append(type).Append('=').Append(reused).Append('/').Append(recomputed).Append(' ');}
            }
            // 描画器ごとの、使い回せなかった理由の累計
            foreach(var renderer in UnityEngine.Object.FindObjectsByType<VirtualizedGeometry.VirtualGeometryGeometryRenderer>(FindObjectsInactive.Exclude)){
                sb.Append("| ").Append(renderer.name).Append(':');
                foreach(var pair in renderer.ReuseBlockers){sb.Append(' ').Append(pair.Key).Append('=').Append(pair.Value);}
                sb.Append(' ');
            }
            return sb.ToString();
        }

        private static void StartRecording(string raw,bool callstacks){
            Profiler.logFile=raw;Profiler.enableBinaryLog=true;Profiler.enableAllocationCallstacks=callstacks;Profiler.enabled=true;
        }

        private static void StopRecording(){
            Profiler.enabled=false;Profiler.enableAllocationCallstacks=false;Profiler.enableBinaryLog=false;Profiler.logFile="";
        }

        // 主スレッド(番号 0)の各サンプルの自分の時間(その時間 − 直下の子の時間の和)を、分類と関数の名前ごとに足す。
        private static string Breakdown(int first,int last){
            var byCategory=new Dictionary<string,double>();var byMarker=new Dictionary<string,double>();var byInclusive=new Dictionary<string,double>();var calls=new Dictionary<string,double[]>();
            int frames=0;double frameMs=0,mainMs=0,gcMs=0;int gcCollect=0;long allocs=0,allocBytes=0;
            for(int frame=first;frame<=last;frame++){
                using(RawFrameDataView view=ProfilerDriver.GetRawFrameDataView(frame,0)){
                    if(view==null||!view.valid){continue;}
                    frames++;frameMs+=view.frameTimeMs;
                    int count=view.sampleCount;
                    var stack=new List<(int End,string Name)>();
                    for(int i=0;i<count;i++){
                        // 名前・分類の名前が取れない記録もある(2026-11-21 に分類で見た)。捨てずに番号で数える
                        string name=view.GetSampleName(i)??"(名前なし)";
                        while(stack.Count>0&&stack[stack.Count-1].End<i){stack.RemoveAt(stack.Count-1);}
                        if(name.StartsWith("Omni.BRG",StringComparison.Ordinal)||name.StartsWith("Earth.Scatter",StringComparison.Ordinal)){
                            // 呼ばれた回数・1 回の最大・呼び出し元(親の 3 段)。同じ印がどの経路から、どれだけまとめて走るかを見る
                            string caller=name;for(int s=stack.Count-1;s>=0&&s>=stack.Count-3;s--){caller=stack[s].Name+" > "+caller;}
                            double t=view.GetSampleTimeMs(i);
                            if(!calls.TryGetValue(caller,out var c)){c=new double[3];calls[caller]=c;}
                            c[0]++;c[1]+=t;c[2]=Math.Max(c[2],t);
                        }
                        stack.Add((i+view.GetSampleChildrenCountRecursive(i),name));
                        if(name=="GC.Alloc"){allocs++;allocBytes+=view.GetSampleMetadataCount(i)>0?view.GetSampleMetadataAsLong(i,0):0;continue;}
                        double time=view.GetSampleTimeMs(i);
                        int end=i+view.GetSampleChildrenCountRecursive(i);
                        double children=0;
                        for(int j=i+1;j<=end;j+=view.GetSampleChildrenCountRecursive(j)+1){children+=view.GetSampleTimeMs(j);}
                        double self=Math.Max(0.0,time-children);
                        ushort categoryIndex=view.GetSampleCategoryIndex(i);
                        string category=view.GetCategoryInfo(categoryIndex).name??("(分類 "+categoryIndex+")");
                        AddTime(byCategory,category,self);AddTime(byMarker,name,self);mainMs+=self;
                        // VG・地球の木・BRG の印は、子を含む時間も数える(印の中の AddComponent や Logical Transform などが、どの印の中かを見るため)
                        if(name.StartsWith("VG.",StringComparison.Ordinal)||name.StartsWith("Earth.",StringComparison.Ordinal)||name.StartsWith("Omni.BRG",StringComparison.Ordinal)){AddTime(byInclusive,name,time);}
                        if(name.StartsWith("GC.",StringComparison.Ordinal)){gcMs+=self;if(name=="GC.Collect"){gcCollect++;}}
                    }
                }
            }
            var inv=CultureInfo.InvariantCulture;var sb=new StringBuilder();
            if(frames==0){return "フレームが無い\n";}
            sb.Append("frames=").Append(frames).Append(" frameMs(平均)=").Append((frameMs/frames).ToString("F1",inv))
              .Append(" 主スレッドの合計(平均)=").Append((mainMs/frames).ToString("F1",inv));
            // Editor 自身(EditorLoop)は、他の Unity の負荷などで大きく変わり、Player には無い。比べるときはこれを除いた値を見る。
            byMarker.TryGetValue("EditorLoop",out double editorLoop);
            sb.Append(" EditorLoop を除く(平均)=").Append(((mainMs-editorLoop)/frames).ToString("F1",inv)).Append('\n');
            sb.Append("GC.* の自分の時間(平均)=").Append((gcMs/frames).ToString("F2",inv)).Append(" ms、GC.Collect=").Append(gcCollect).Append(" 回")
              .Append("、GC.Alloc(平均)=").Append((allocs/(double)frames).ToString("F0",inv)).Append(" 回・").Append((allocBytes/(double)frames/1024.0).ToString("F0",inv)).Append(" KB").Append('\n');
            sb.Append("== 分類(平均 ms) ==").Append('\n');
            foreach(var pair in SortedTimes(byCategory)){sb.Append((pair.Value/frames).ToString("F2",inv)).Append('\t').Append(pair.Key).Append('\n');}
            sb.Append("== 自分の時間の長い関数 上位 30(平均 ms) ==").Append('\n');
            int n=0;foreach(var pair in SortedTimes(byMarker)){if(n++>=30){break;}sb.Append((pair.Value/frames).ToString("F2",inv)).Append('\t').Append(pair.Key).Append('\n');}
            sb.Append("== VG・木・BRG の印の、子を含む時間(平均 ms) ==").Append('\n');
            foreach(var pair in SortedTimes(byInclusive)){if(pair.Value/frames<0.05){break;}sb.Append((pair.Value/frames).ToString("F2",inv)).Append('\t').Append(pair.Key).Append('\n');}
            sb.Append("== BRG・木の印の、呼び出し元ごとの回数・合計・1 回の最大(ms) ==").Append('\n');
            var callList=new List<KeyValuePair<string,double[]>>(calls);callList.Sort((a,b)=>b.Value[1].CompareTo(a.Value[1]));
            foreach(var pair in callList){if(pair.Value[1]/frames<0.05){break;}sb.Append(pair.Value[0].ToString("F0",inv)).Append(" 回\t").Append(pair.Value[1].ToString("F1",inv)).Append('\t').Append(pair.Value[2].ToString("F1",inv)).Append('\t').Append(pair.Key).Append('\n');}
            return sb.ToString();
        }

        private static void AddTime(Dictionary<string,double> map,string key,double value){map.TryGetValue(key,out double old);map[key]=old+value;}

        private static List<KeyValuePair<string,double>> SortedTimes(Dictionary<string,double> map){
            var list=new List<KeyValuePair<string,double>>(map);list.Sort((a,b)=>b.Value.CompareTo(a.Value));return list;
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
