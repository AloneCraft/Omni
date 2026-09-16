using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Unity.Profiling;

namespace Omni.EarthToMoon{
    /// <summary>Windows実行版の実時間測定。-earthToMoonBenchmark指定時のみ保存・入力検証・終了します。</summary>
    public sealed class EarthToMoonCapture:MonoBehaviour{
        private readonly List<float> m_Frames=new List<float>(100000);
        private readonly List<long> m_GcAllocatedBytes=new List<long>(100000);
        private readonly List<string> m_Errors=new List<string>();
        private readonly double[] m_CaptureTimes={2,20,40,70,100,125,140,180,225,250,280,310,335,350,359};
        private EarthToMoonDirector m_Director;
        private ProfilerRecorder m_GcAllocatedRecorder;
        // Release PlayerでProfilerRecorderが使えない環境では、同じmain threadの割当量差分へ切り替えます。
        private bool m_UsesProfilerGcAllocation;
        private long m_PreviousThreadAllocatedBytes;
        private string m_Output;
        private double m_Start,m_FreeInputStart;
        private int m_Gc0Start,m_Gc1Start,m_Gc2Start;
        private int m_Index;
        private bool m_Enabled,m_CaptureScreens,m_Moved,m_KeyReleased,m_Returned;
        private Omni.Logical.Vector3 m_Before;
        private void Start(){
            string[] args=Environment.GetCommandLineArgs();this.m_Enabled=Array.IndexOf(args,"-earthToMoonBenchmark")>=0;
            if(!this.m_Enabled){return;}
            Application.runInBackground=true;
            this.m_CaptureScreens=Array.IndexOf(args,"-earthToMoonScreenshots")>=0;
            this.m_Output=Path.Combine(Application.persistentDataPath,"EarthToMoon");
            int index=Array.IndexOf(args,"-earthToMoonOutput");if(index>=0&&index+1<args.Length){this.m_Output=Path.GetFullPath(args[index+1]);}
            Directory.CreateDirectory(this.m_Output);this.m_Director=this.GetComponent<EarthToMoonDirector>();
            this.m_GcAllocatedRecorder=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame",1);
            this.m_UsesProfilerGcAllocation=this.m_GcAllocatedRecorder.Valid;
            this.m_PreviousThreadAllocatedBytes=GC.GetAllocatedBytesForCurrentThread();
            this.m_Gc0Start=GC.CollectionCount(0);this.m_Gc1Start=GC.CollectionCount(1);this.m_Gc2Start=GC.CollectionCount(2);
            this.m_Start=Time.realtimeSinceStartupAsDouble;Application.logMessageReceived+=this.OnLog;
        }
        private void OnLog(string message,string stack,LogType type){if((type==LogType.Error||type==LogType.Exception||type==LogType.Assert)&&this.m_Errors.Count<30){this.m_Errors.Add(message+"\n"+stack);}}
        private void OnDestroy(){Application.logMessageReceived-=this.OnLog;if(this.m_GcAllocatedRecorder.Valid){this.m_GcAllocatedRecorder.Dispose();}}
        private void LateUpdate(){
            if(!this.m_Enabled){return;}double elapsed=Time.realtimeSinceStartupAsDouble-this.m_Start;
            double timelineTime=this.m_Director!=null?this.m_Director.TimeSeconds:elapsed;
            if(elapsed>=0&&elapsed<390){
                this.m_Frames.Add(Time.unscaledDeltaTime*1000);
                long currentThreadAllocatedBytes=GC.GetAllocatedBytesForCurrentThread();
                long allocatedBytes=this.m_UsesProfilerGcAllocation&&this.m_GcAllocatedRecorder.Valid
                    ? Math.Max(0,this.m_GcAllocatedRecorder.LastValue)
                    : Math.Max(0,currentThreadAllocatedBytes-this.m_PreviousThreadAllocatedBytes);
                this.m_GcAllocatedBytes.Add(allocatedBytes);
                this.m_PreviousThreadAllocatedBytes=currentThreadAllocatedBytes;
            }
            if(this.m_CaptureScreens&&this.m_Index<this.m_CaptureTimes.Length&&timelineTime>=this.m_CaptureTimes[this.m_Index]){
                ScreenCapture.CaptureScreenshot(Path.Combine(this.m_Output,$"view-{this.m_Index:00}.png"));this.m_Index++;
            }
            if(timelineTime>359.98&&!this.m_Moved){
                this.m_Before=this.m_Director.CameraPose.LocalPosition;this.m_Director.EnterFree();this.m_FreeInputStart=elapsed;
                if(Keyboard.current!=null){InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState(Key.W,Key.D));}
                this.m_Moved=true;
            }
            if(this.m_Moved&&elapsed>this.m_FreeInputStart+3&&!this.m_KeyReleased){
                if(Keyboard.current!=null){InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState());}
                bool moved=this.m_Director.CameraPose.LocalPosition!=this.m_Before;
                File.WriteAllText(Path.Combine(this.m_Output,"free-input.txt"),"InputSystem W+D moved Logical camera: "+moved);
                this.m_KeyReleased=true;
            }
            if(this.m_KeyReleased&&elapsed>this.m_FreeInputStart+9&&!this.m_Returned){this.m_Director.ResumeCinematic();this.m_Returned=true;}
            if((this.m_Returned&&elapsed>this.m_FreeInputStart+25)||elapsed>420){this.Finish();}
        }
        private void Finish(){
            this.m_Enabled=false;double total=0;foreach(float value in this.m_Frames){total+=value;}
            var csv=new System.Text.StringBuilder("frame,milliseconds\n");for(int i=0;i<this.m_Frames.Count;i++){csv.Append(i).Append(',').Append(this.m_Frames[i].ToString("F4",CultureInfo.InvariantCulture)).Append('\n');}
            File.WriteAllText(Path.Combine(this.m_Output,"frames.csv"),csv.ToString());this.m_Frames.Sort();
            var gcCsv=new System.Text.StringBuilder("frame,allocatedBytes\n");long gcTotal=0;
            for(int i=0;i<this.m_GcAllocatedBytes.Count;i++){long value=this.m_GcAllocatedBytes[i];gcTotal+=value;gcCsv.Append(i).Append(',').Append(value).Append('\n');}
            File.WriteAllText(Path.Combine(this.m_Output,"gc-allocated.csv"),gcCsv.ToString());this.m_GcAllocatedBytes.Sort();
            double average=total/Math.Max(1,this.m_Frames.Count);float p50=Percentile(this.m_Frames,0.5),p95=Percentile(this.m_Frames,0.95),p99=Percentile(this.m_Frames,0.99);
            long gcP95=Percentile(this.m_GcAllocatedBytes,0.95),gcP99=Percentile(this.m_GcAllocatedBytes,0.99);
            ReadBrgTransferCounters(out string transferStatus,out long transferUploads,out long transferBytes);
            File.WriteAllText(Path.Combine(this.m_Output,"performance.txt"),$"Resolution={Screen.width}x{Screen.height}\nGPU={SystemInfo.graphicsDeviceName}\nCPU={SystemInfo.processorType}\nGraphicsAPI={SystemInfo.graphicsDeviceType}\nVSync={QualitySettings.vSyncCount}\nTargetFrameRate={Application.targetFrameRate}\nRecorder=OFF\nScreenCaptures={(this.m_CaptureScreens?"ON":"OFF")}\nFrames={this.m_Frames.Count}\nMeanFPS={1000/average:F2}\nMeanMs={average:F3}\nP50Ms={p50:F3}\nP95Ms={p95:F3}\nP99Ms={p99:F3}\nGcAllocationSource={(this.m_UsesProfilerGcAllocation?"ProfilerRecorder":"GC.GetAllocatedBytesForCurrentThread")}\nGcAllocatedTotalBytes={gcTotal}\nGcAllocatedP95Bytes={gcP95}\nGcAllocatedP99Bytes={gcP99}\nGcCollectionsGen0={GC.CollectionCount(0)-this.m_Gc0Start}\nGcCollectionsGen1={GC.CollectionCount(1)-this.m_Gc1Start}\nGcCollectionsGen2={GC.CollectionCount(2)-this.m_Gc2Start}\nCameraRelativeTransfer={transferStatus}\nCameraRelativeUploads={transferUploads}\nCameraRelativeBytes={transferBytes}\nErrors={this.m_Errors.Count}\nFreeMode={this.m_Director.Free}\n");
            File.WriteAllText(Path.Combine(this.m_Output,"errors.txt"),string.Join("\n",this.m_Errors));Application.Quit();
            File.AppendAllText(Path.Combine(this.m_Output,"performance.txt"),$"Quality={QualitySettings.names[QualitySettings.GetQualityLevel()]}\nRAM_MB={SystemInfo.systemMemorySize}\nMaxMs={Percentile(this.m_Frames,1):F3}\nOver50Ms={this.m_Frames.FindAll(f=>f>50).Count}\nOver100Ms={this.m_Frames.FindAll(f=>f>100).Count}\nTimelineEnd={this.m_Director.TimeSeconds:F3}\nWholeJourneyMeasured=True\n");
        }
        private static float Percentile(List<float> frames,double p){if(frames.Count==0){return 0;}return frames[Math.Min(frames.Count-1,(int)(frames.Count*p))];}
        private static long Percentile(List<long> values,double p){if(values.Count==0){return 0;}return values[Math.Min(values.Count-1,(int)(values.Count*p))];}
        private static void ReadBrgTransferCounters(out string status,out long uploads,out long bytes){
            status="Unavailable";uploads=0;bytes=0;
            try{
                Type service=Type.GetType("Omni.BatchRendering.RadialSceneBatchRendererService, Omni.BatchRendering.Runtime");
                object backend=service?.GetField("s_Backend",BindingFlags.Static|BindingFlags.NonPublic)?.GetValue(null);
                if(backend==null){return;}
                BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
                object count=backend.GetType().GetProperty("CameraRelativeTransformUploadCount",flags)?.GetValue(backend);
                object total=backend.GetType().GetProperty("CameraRelativeTransformUploadBytes",flags)?.GetValue(backend);
                if(count==null||total==null){return;}
                uploads=Convert.ToInt64(count,CultureInfo.InvariantCulture);bytes=Convert.ToInt64(total,CultureInfo.InvariantCulture);status="Recorded";
            }catch(Exception exception){status=exception.GetType().Name;}
        }
    }
}
