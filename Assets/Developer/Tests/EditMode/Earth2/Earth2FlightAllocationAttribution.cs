using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEditor.Profiling;

namespace Omni.Earth2.Tests{
    /// <summary>
    /// Earth2 の決まった飛行の 10〜50 秒で、メモリ確保(GC.Alloc)をプロファイラのコールスタック付きで記録し、「どの関数が何回・何バイト確保したか」を集める。
    /// GC のスパイクを減らす前に、出どころを推測でなく数で確かめるための測定(今の Earth の EarthFlightGcMeasurement.FlightAllocationAttribution と同じ集計)。
    /// 印のファイル(Temp/Earth2FlightMeasurement.request)がある時だけ動く。結果は <c>TestResults/Earth2Flight/alloc-attribution.txt</c>。
    /// </summary>
    public sealed class Earth2FlightAllocationAttribution{
        private const string ScenePath="Assets/Omni/Demos/Earth2/Earth2.unity";

        [UnityTest,Explicit("実際の飛行をプロファイラ付きで再生する測定(約 2 分)。Temp/Earth2FlightMeasurement.request を置いて、名前を指定して動かす。")]
        [Timeout(900000)]
        public IEnumerator FlightAllocations(){
            if(!File.Exists(Earth2FlightMeasurement.RequestPath)){Assert.Ignore("測定を頼む印が無いので測らない。");}
            File.Delete(Earth2FlightMeasurement.RequestPath);
            string directory=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"TestResults","Earth2Flight");
            Directory.CreateDirectory(directory);
            string raw=Path.Combine(directory,"alloc-profile.raw");
            foreach(string old in Directory.GetFiles(directory,"alloc-profile*")){File.Delete(old);}
            var setup=EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            yield return new EnterPlayMode();
            var flight=UnityEngine.Object.FindAnyObjectByType<Earth2Flight>();
            Assert.IsNotNull(flight);
            for(int i=0;i<30;i++){yield return null;}
            flight.Play();
            double begin=Time.realtimeSinceStartupAsDouble;
            while(!flight.Finished&&flight.Time<10&&Time.realtimeSinceStartupAsDouble-begin<120){yield return null;}
            Profiler.logFile=raw;Profiler.enableBinaryLog=true;Profiler.enableAllocationCallstacks=true;Profiler.enabled=true;
            while(!flight.Finished&&flight.Time<50&&Time.realtimeSinceStartupAsDouble-begin<300){yield return null;}
            Profiler.enabled=false;Profiler.enableAllocationCallstacks=false;Profiler.enableBinaryLog=false;Profiler.logFile="";
            yield return new ExitPlayMode();
            string file=File.Exists(raw)?raw:Path.ChangeExtension(raw,".data");
            Assert.IsTrue(File.Exists(file),"プロファイラの記録がある: "+raw);
            Assert.IsTrue(ProfilerDriver.LoadProfile(file,false));
            string report=Attribute(ProfilerDriver.firstFrameIndex,ProfilerDriver.lastFrameIndex);
            ProfilerDriver.ClearAllFrames();
            File.WriteAllText(Path.Combine(directory,"alloc-attribution.txt"),report,new UTF8Encoding(false));
            TestContext.WriteLine(report.Replace("\n"," | "));
            bool restorable=setup.Length>0&&Array.TrueForAll(setup,s=>!string.IsNullOrEmpty(s.path));
            if(restorable){EditorSceneManager.RestoreSceneManagerSetup(setup);}else{EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);}
        }

        private static void Add(Dictionary<string,long[]> map,string key,long bytes){
            if(!map.TryGetValue(key,out long[] value)){value=new long[2];map[key]=value;}
            value[0]++;value[1]+=bytes;
        }

        private static List<KeyValuePair<string,long[]>> Sorted(Dictionary<string,long[]> map,bool byBytes){
            var list=new List<KeyValuePair<string,long[]>>(map);
            list.Sort((a,b)=>byBytes?b.Value[1].CompareTo(a.Value[1]):b.Value[0].CompareTo(a.Value[0]));
            return list;
        }

        private static string Attribute(int first,int last){
            var byPath=new Dictionary<string,long[]>();int frames=0;
            for(int frame=first;frame<=last;frame++){
                bool any=false;
                for(int thread=0;thread<64;thread++){
                    using(RawFrameDataView view=ProfilerDriver.GetRawFrameDataView(frame,thread)){
                        if(view==null||!view.valid){break;}
                        any=true;string threadName=view.threadName;var addresses=new List<ulong>();
                        for(int i=0;i<view.sampleCount;i++){
                            if(view.GetSampleName(i)!="GC.Alloc"){continue;}
                            long size=view.GetSampleMetadataCount(i)>0?view.GetSampleMetadataAsLong(i,0):0;
                            addresses.Clear();view.GetSampleCallstack(i,addresses);
                            var sb=new StringBuilder();int used=0;
                            for(int k=0;k<addresses.Count&&used<3;k++){
                                var info=view.ResolveMethodInfo(addresses[k]);string method=info.methodName;
                                if(string.IsNullOrEmpty(method)||method.StartsWith("GC.")){continue;}
                                if(used>0){sb.Append(" < ");}sb.Append(method);if(info.sourceFileLine>0){sb.Append(':').Append(info.sourceFileLine);}used++;
                            }
                            Add(byPath,threadName+" | "+(sb.Length==0?"(unresolved)":sb.ToString()),size);
                        }
                    }
                }
                if(any){frames++;}
            }
            var inv=CultureInfo.InvariantCulture;var text=new StringBuilder();
            text.Append("frames=").Append(frames).Append('\n');
            text.Append("== 回数の多い順(回数 / 1 フレームあたり / MB / 場所) ==\n");
            int n=0;foreach(var pair in Sorted(byPath,false)){if(n++>=40){break;}text.Append(pair.Value[0]).Append('\t').Append((pair.Value[0]/(double)Math.Max(1,frames)).ToString("F1",inv)).Append('\t').Append((pair.Value[1]/1048576.0).ToString("F2",inv)).Append('\t').Append(pair.Key).Append('\n');}
            text.Append("== バイト数の多い順 ==\n");
            n=0;foreach(var pair in Sorted(byPath,true)){if(n++>=25){break;}text.Append(pair.Value[0]).Append('\t').Append((pair.Value[1]/1048576.0).ToString("F2",inv)).Append('\t').Append(pair.Key).Append('\n');}
            return text.ToString();
        }
    }
}
