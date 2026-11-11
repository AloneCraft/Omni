using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Profiling;
using Unity.Profiling;
using UnityEngine.Rendering.Universal;

namespace Omni.SolarSystem
{
    /// <summary>実SolarSystem Playerの同一条件で通常/デバッグ動画と独立した実時間計測を保存する。OS入力は使用しない。</summary>
    internal sealed class SaturnRingMovieCapture:MonoBehaviour
    {
        [Serializable]private sealed class MotionEvidence{public string label,error="";public int width,height,draws,movingPixels,total;public double meanPixels,movingP50Pixels,movingP95Pixels,maxPixels;public bool done,historyValid;}
        [Serializable]private sealed class ResourceEvidence{public string mode;public int manualFallbacks,gc0,gc1,gc2,vgGpuSamples;public bool gcCounterAvailable;public long gcBytes,graphicsBytes,vgGeometryBytes;public double vgGpuMeanMs=-1,gasGpuMeanMs=-1;public int gasGpuSamples;public long gasGpuBytes;}
        [Serializable]private sealed class FreeFlightEvidence{public int fps,frames;public bool crossed;public double boundarySpeed,maxLogSpeedChange,maxAcceleration;public int boundarySubmitted;}
        [Serializable]private sealed class Summary{
            public string scope="Actual SolarSystem Windows Player; explicit camera pose, fixed-step offscreen rendering; no OS input claim",device,gpu,error="";
            public string gasBackend=SolarGasGiantRenderer.Backend;public int width=1920,height=1080,fps=60,normalFrames,debugFrames,quality;public bool completed;
            public List<SolarSystemPlayerAcceptance.FrameSummary> performance=new List<SolarSystemPlayerAcceptance.FrameSummary>();
            public List<MotionEvidence> motion=new List<MotionEvidence>();
            public List<SolarSystemPlayerAcceptance.FrameSummary> cpuPerformance=new List<SolarSystemPlayerAcceptance.FrameSummary>();
            public List<ResourceEvidence> resources=new List<ResourceEvidence>();
            public List<FreeFlightEvidence> freeFlight=new List<FreeFlightEvidence>();public bool savedStateReused;
            public long allocatedBytes,reservedBytes;public int rendered;public float deepRayTransmission=-1;
        }
        [Serializable]private sealed class GasProbeEvidence{public string body,mode,status;public double altitudeKm;public int vgSubmitted,vgDrawn,volumeDraws,samples;}
        private readonly List<GasProbeEvidence> gasProof=new List<GasProbeEvidence>();
        private readonly Summary report=new Summary();private string output;private SolarSystemDirector director;
        private RenderTexture target;private Texture2D image;private Camera camera;private int rendered;
        private RenderTexture motionTarget;private RTHandle motionHandle;
        private string motionRequest;
        private readonly FrameTiming[] timing=new FrameTiming[1];private StreamWriter csv;
        private ProfilerRecorder gc;private double cpuMs=-1,gpuMs=-1;
        private bool previousVgRecording;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]private static void Launch(){
            if(Application.isEditor||Option("saturn-movie=")!="pair")return;
            var host=new GameObject("Saturn movie acceptance");DontDestroyOnLoad(host);host.AddComponent<SaturnRingMovieCapture>();
        }
        private static string Option(string name)=>SolarSystemDirector.FindArgumentValue(name,Environment.GetCommandLineArgs(),Application.absoluteURL);
        private IEnumerator Start(){
            output=Option("saturn-output=");if(string.IsNullOrWhiteSpace(output)){Application.Quit(2);yield break;}
            Directory.CreateDirectory(output);report.device=SystemInfo.graphicsDeviceType.ToString();report.gpu=SystemInfo.graphicsDeviceName;
            var routine=Run();while(true){bool next;try{next=routine.MoveNext();}catch(Exception e){report.error=e.ToString();break;}if(!next)break;yield return routine.Current;}
            Finish();
        }
        private IEnumerator Run(){
            for(int i=0;i<600;i++){director=FindAnyObjectByType<SolarSystemDirector>();if(director!=null&&director.Started)break;yield return null;}
            if(director==null||!director.Started)throw new InvalidOperationException("SolarSystem Director unavailable");
            director.InputSuppressed=true;director.Select(SolarBody.Saturn);director.Clock.SetScale(0);director.SetEpoch(new DateTime(2026,10,30,23,43,35,DateTimeKind.Utc));
            SaturnRingAppearance.AutomaticQuality=false;SaturnRingAppearance.QualityLevel=0;SaturnRingAppearance.MotionRate=1;
            previousVgRecording=VirtualizedGeometry.VirtualGeometryDiagnostics.Enabled;VirtualizedGeometry.VirtualGeometryDiagnostics.Enabled=true;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            camera=director.RenderCamera;target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);target.Create();camera.targetTexture=target;
            image=new Texture2D(1920,1080,TextureFormat.RGB24,false);
            motionTarget=new RenderTexture(1920,1080,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);motionTarget.Create();motionHandle=RTHandles.Alloc(motionTarget);
            VirtualizedGeometry.VirtualGeometryDiagnostics.MotionEvidenceCamera=camera;
            RenderPipelineManager.endCameraRendering+=Rendered;
            gc=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
            csv=new StreamWriter(Path.Combine(output,"frames.csv"),false,Encoding.UTF8);csv.WriteLine("mode,frame,time,cameraSpeed,submitted,wVG,wNear,wMiddle,wFar,diameter,spin,quality,renderMilliseconds,memoryBytes,x,y,z,qx,qy,qz,qw,seed,cpuMs,gpuMs,gcBytes,graphicsBytes,vgGeometryBytes,grainId,vgGpuMs,gasAltitudeKm,gasSubmitted,gasDrawn,gasVolumeDraws,gasSamples,guidePhase,blurIntensity,blurClamp");
            Place(30000);var movieStart=director.CameraController.Save();report.savedStateReused=true;
            // 固定時間の録画とは独立して、同じ近景を実時間で1000フレームずつ測る。
            for(int scenario=0;scenario<2;scenario++)for(int mode=0;mode<2;mode++){
                string perfMode=(mode==0?"normal":"debug")+(scenario==0?"-ring":"-gas");
                SaturnRingAppearance.DebugEnabled=mode==1;SaturnRingAppearance.TimeOverride=0;Time.captureFramerate=0;if(scenario==0)Place(24);else PlaceGas(SolarBody.Saturn,-25000);var times=new List<double>();var gpu=new List<double>();
                var cpu=new List<double>();var resources=new ResourceEvidence{mode=perfMode,gcCounterAvailable=gc.Valid};int gc0=0,gc1=0,gc2=0;
                double vgGpuTotal=0,gasGpuTotal=0;
                for(int frame=-120;frame<1000;frame++){
                    int previousRenders=rendered;yield return null;
                    if(frame==0){gc0=GC.CollectionCount(0);gc1=GC.CollectionCount(1);gc2=GC.CollectionCount(2);}
                    if(frame==100)RequestMotion(perfMode+"-static");var start=Stopwatch.GetTimestamp();
                    if(rendered==previousRenders){camera.Render();if(frame>=0)resources.manualFallbacks++;}
                    double elapsed=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
                    if(frame>=0){times.Add(Time.unscaledDeltaTime*1000);FrameTimingManager.CaptureFrameTimings();cpuMs=gpuMs=-1;if(FrameTimingManager.GetLatestTimings(1,timing)>0){cpuMs=timing[0].cpuFrameTime;gpuMs=timing[0].gpuFrameTime;if(gpuMs>0)gpu.Add(gpuMs);if(cpuMs>0)cpu.Add(cpuMs);}resources.gcBytes+=gc.Valid?gc.LastValue:0;double vg=VgGpu();if(vg>=0){vgGpuTotal+=vg;resources.vgGpuSamples++;}double gasGpu=director.GasRenderer.VolumeGpuMilliseconds;if(gasGpu>0){gasGpuTotal+=gasGpu;resources.gasGpuSamples++;}resources.gasGpuBytes=Math.Max(resources.gasGpuBytes,director.GasRenderer.GpuBytes);WriteRow(perfMode+"-perf",frame,elapsed);}
                }
                report.performance.Add(SolarSystemPlayerAcceptance.Summarize(perfMode+"-realtime",times,gpu));
                report.cpuPerformance.Add(SolarSystemPlayerAcceptance.Summarize(perfMode+"-cpu-timing",cpu,new List<double>()));
                resources.gc0=GC.CollectionCount(0)-gc0;resources.gc1=GC.CollectionCount(1)-gc1;resources.gc2=GC.CollectionCount(2)-gc2;
                resources.graphicsBytes=Profiler.GetAllocatedMemoryForGraphicsDriver();resources.vgGeometryBytes=VirtualizedGeometry.VirtualGeometryGpuBudget.ReservedBytes;report.resources.Add(resources);
                if(resources.vgGpuSamples>0)resources.vgGpuMeanMs=vgGpuTotal/resources.vgGpuSamples;
                if(resources.gasGpuSamples>0)resources.gasGpuMeanMs=gasGpuTotal/resources.gasGpuSamples;
            }
            var probe=ValidateGasBodies();while(probe.MoveNext())yield return probe.Current;
            var density=GasGiantDensityProbe.Measure(Resources.Load<Omni.GasGiants.GasGiantCloudProfile>("SolarSystem/SaturnGasCloud"),director.Radius(SolarBody.Saturn),value=>report.deepRayTransmission=value);
            while(density.MoveNext())yield return density.Current;
            var freeFlight=ValidateFreeFlight();while(freeFlight.MoveNext())yield return freeFlight.Current;
            for(int mode=0;mode<2;mode++){
                director.Select(SolarBody.Saturn);SaturnRingAppearance.DebugEnabled=mode==1;SaturnRingAppearance.MotionRate=1;Time.captureFramerate=60;
                string folder=Path.Combine(output,mode==0?"normal":"debug");Directory.CreateDirectory(folder);director.CameraController.Restore(movieStart);
                for(int warm=0;warm<60;warm++){SaturnRingAppearance.TimeOverride=0;yield return null;camera.Render();}
                director.CameraController.TravelViaSaturnRing(100000000,director);
                for(int frame=0;frame<1800;frame++){
                    SaturnRingAppearance.TimeOverride=frame/60.0;yield return null;if(frame==570||frame==810||frame==1410)RequestMotion((mode==0?"normal":"debug")+(frame==570?"-ring-moving":frame==810?"-fast-moving":"-gas-moving"));int before=rendered;var start=Stopwatch.GetTimestamp();camera.Render();
                    if(rendered<=before)throw new InvalidOperationException("Camera did not render frame "+frame);
                    var previous=RenderTexture.active;try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply(false);}finally{RenderTexture.active=previous;}
                    File.WriteAllBytes(Path.Combine(folder,"frame-"+frame.ToString("000000")+".jpg"),image.EncodeToJPG(96));
                    if(frame==570||frame==810||frame==1410)SaveBlurComparison((mode==0?"normal":"debug")+(frame==570?"-ring":frame==810?"-fast":"-gas"));
                    WriteRow(mode==0?"normal":"debug",frame,(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
                    if(mode==0)report.normalFrames++;else report.debugFrames++;
                }
            }
            for(int wait=0;wait<120&&report.motion.Exists(m=>!m.done);wait++)yield return null;
            report.completed=true;
        }
        private IEnumerator ValidateFreeFlight(){
            using(var trace=new StreamWriter(Path.Combine(output,"free-flight.csv"),false,Encoding.UTF8)){
                trace.WriteLine("fps,frame,time,x,y,z,speed,acceleration,submitted");SaturnRingAppearance.DebugEnabled=false;SaturnRingAppearance.TimeOverride=0;
                foreach(int fps in new[]{30,60,120}){
                    var evidence=new FreeFlightEvidence{fps=fps};report.freeFlight.Add(evidence);Time.captureFramerate=fps;Place(50000);
                    var basis=director.BodyToWorld(SolarBody.Saturn);director.CameraController.AimAlong(basis*new Double3(0,-1,0));
                    director.InjectInput(new SolarSystemInputSnapshot{Release=true});yield return null;camera.Render();
                    var previous=director.CameraController.Position;double previousSpeed=double.NaN;
                    for(int frame=0;frame<32*fps;frame++){
                        director.InjectInput(new SolarSystemInputSnapshot{Move=Vector3.forward});yield return null;camera.Render();
                        var local=basis.Transposed*SolarSystemMath.Difference(director.CameraController.Position,director.Position(SolarBody.Saturn));
                        double speed=SolarSystemMath.Difference(director.CameraController.Position,previous).Length*fps,acceleration=double.IsFinite(previousSpeed)?(speed-previousSpeed)*fps:0;
                        if(double.IsFinite(previousSpeed)&&previousSpeed>0&&speed>0)evidence.maxLogSpeedChange=Math.Max(evidence.maxLogSpeedChange,Math.Abs(Math.Log(speed/previousSpeed)));
                        evidence.maxAcceleration=Math.Max(evidence.maxAcceleration,Math.Abs(acceleration));evidence.frames++;
                        trace.WriteLine(FormattableString.Invariant($"{fps},{frame},{(frame+1.0)/fps:R},{local.X:R},{local.Y:R},{local.Z:R},{speed:R},{acceleration:R},{director.SaturnRingSubmittedCount}"));
                        previous=director.CameraController.Position;previousSpeed=speed;
                        if(local.Y<=SolarSystemCameraController.SaturnRingClearanceMeters){
                            evidence.crossed=true;evidence.boundarySpeed=speed;evidence.boundarySubmitted=director.SaturnRingSubmittedCount;
                            if(speed>=12||evidence.maxLogSpeedChange>=.08||evidence.boundarySubmitted<=0)throw new InvalidOperationException("Free-flight boundary failed at "+fps+" FPS");
                            var active=RenderTexture.active;try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply(false);}finally{RenderTexture.active=active;}
                            File.WriteAllBytes(Path.Combine(output,"free-"+fps+"-crossing.jpg"),image.EncodeToJPG(96));break;
                        }
                    }
                    if(!evidence.crossed)throw new InvalidOperationException("Free flight did not reach the ring at "+fps+" FPS");
                }
                director.InjectInput(default);
            }
        }
        private void PlaceGas(SolarBody body,double altitude){
            director.Select(body);
            var basis=director.BodyToWorld(body);
            var radial=(basis.Transposed*SolarSystemMath.Difference(director.Position(SolarBody.Sun),director.Position(body))).Normalized;
            director.CameraController.PlaceRelative(body,basis*(radial*(director.Radius(body)+altitude)),director);
            director.CameraController.AimAlong(basis*(-radial+new Double3(-radial.Z,0,radial.X)*.15));
        }
        private IEnumerator ValidateGasBodies(){
            Directory.CreateDirectory(Path.Combine(output,"gas-proof"));
            foreach(var body in new[]{SolarBody.Saturn,SolarBody.Jupiter,SolarBody.Uranus,SolarBody.Neptune})foreach(double altitude in new[]{30000d,-25000d})for(int mode=0;mode<2;mode++){
                PlaceGas(body,altitude);SaturnRingAppearance.TimeOverride=1;SaturnRingAppearance.DebugEnabled=mode==1;
                for(int warm=0;warm<20;warm++){yield return null;camera.Render();}
                var gas=director.GasRenderer;
                if(gas?.ActiveBody!=body||gas.VolumeDraws<=0)throw new InvalidOperationException("Gas body did not render VG and volume: "+body+" "+gas?.Status);
                string name=body+"-"+altitude+"-"+(mode==0?"normal":"debug");
                var active=RenderTexture.active;try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply(false);}finally{RenderTexture.active=active;}
                File.WriteAllBytes(Path.Combine(output,"gas-proof",name+".png"),image.EncodeToPNG());
                gasProof.Add(new GasProbeEvidence{body=body.ToString(),mode=mode==0?"normal":"debug",status=gas.Status,altitudeKm=gas.AltitudeKm,vgSubmitted=gas.Submitted,vgDrawn=gas.Drawn,volumeDraws=gas.VolumeDraws,samples=gas.Samples});
            }
            File.WriteAllText(Path.Combine(output,"gas-proof.json"),"["+string.Join(",",gasProof.ConvertAll(p=>JsonUtility.ToJson(p)))+"]");
        }
        private void Place(double height){
            director.Select(SolarBody.Saturn);
            var basis=director.BodyToWorld(SolarBody.Saturn);
            var sun=basis.Transposed*SolarSystemMath.Difference(director.Position(SolarBody.Sun),director.Position(SolarBody.Saturn));
            var radial=new Double3(sun.X,0,sun.Z).Normalized;
            director.CameraController.PlaceRelative(SolarBody.Saturn,basis*(radial*1e8+new Double3(0,height,0)),director);
            director.CameraController.AimAlong(basis*new Double3(-radial.Z,-.3,radial.X));
        }
        private void RequestMotion(string label){
            motionRequest=label;
            if(label.Contains("gas")){SolarGasGiantRenderer.MotionEvidenceCamera=camera;SolarGasGiantRenderer.MotionEvidenceTarget=motionHandle;}
            else VirtualizedGeometry.VirtualGeometryDiagnostics.MotionEvidenceTarget=motionHandle;
        }
        private static double VgGpu(){double value=VirtualizedGeometry.VirtualGeometryDiagnostics.GpuMilliseconds;return double.IsFinite(value)?value:-1;}
        private void SaveBlurComparison(string mode){
            File.WriteAllBytes(Path.Combine(output,mode+"-moving-blur-on.jpg"),image.EncodeToJPG(96));
            // SolarSystem は奥行きを見るモーションブラー(Omni.Rendering.OmniMotionBlur)を使う(URP の Motion Blur は手前の色が縁の外へはみ出すので使わない)。
            var blur=VolumeManager.instance.stack.GetComponent<Omni.Rendering.OmniMotionBlur>();if(blur==null||blur.intensity.value<=0)throw new InvalidOperationException("SolarSystem motion blur is not active");
            Omni.Rendering.OmniMotionBlur profileBlur=null;
            foreach(var root in director.gameObject.scene.GetRootGameObjects())foreach(var volume in root.GetComponentsInChildren<Volume>(true))if(volume.isGlobal&&volume.profile.TryGet<Omni.Rendering.OmniMotionBlur>(out var component)){profileBlur=component;break;}
            if(profileBlur==null)throw new InvalidOperationException("SolarSystem volume profile unavailable");
            float intensity=blur.intensity.value,profileIntensity=profileBlur.intensity.value;
            try{
                profileBlur.intensity.value=0;blur.intensity.value=0;camera.Render();var previous=RenderTexture.active;
                try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply(false);}finally{RenderTexture.active=previous;}
                File.WriteAllBytes(Path.Combine(output,mode+"-moving-blur-off.jpg"),image.EncodeToJPG(96));
            }finally{profileBlur.intensity.value=profileIntensity;blur.intensity.value=intensity;}
        }
        private void WriteRow(string mode,int frame,double elapsed){
            var ring=director.RingRenderer;var w=ring?.TrackedWeights??Vector4.zero;
            var position=SolarSystemMath.Difference(director.CameraController.Position,director.Position(SolarBody.Saturn));var q=director.CameraController.Rotation;
            var gas=director.GasRenderer;var blur=VolumeManager.instance.stack.GetComponent<Omni.Rendering.OmniMotionBlur>();
            csv.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2:R},{3:R},{4},{5:R},{6:R},{7:R},{8:R},{9:R},{10:R},{11},{12:R},{13},{14:R},{15:R},{16:R},{17:R},{18:R},{19:R},{20:R},{21},{22:R},{23:R},{24},{25},{26},{27},{28:R},{29:R},{30},{31},{32},{33},{34},{35:R},{36:R}",mode,frame,frame/60.0,director.CameraController.LastSpeed,director.SaturnRingSubmittedCount,w.x,w.y,w.z,w.w,ring?.TrackedDiameter??0,SaturnRingAppearance.SpinDegrees(ring?.TrackedSeed??0),SaturnRingAppearance.QualityLevel,elapsed,Profiler.GetTotalAllocatedMemoryLong(),position.X,position.Y,position.Z,q.x,q.y,q.z,q.w,ring?.TrackedSeed??0,cpuMs,gpuMs,gc.Valid?gc.LastValue:0,Profiler.GetAllocatedMemoryForGraphicsDriver(),VirtualizedGeometry.VirtualGeometryGpuBudget.ReservedBytes,ring?.TrackedId??0,VgGpu(),gas?.AltitudeKm??0,gas?.Submitted??0,gas?.Drawn??0,gas?.VolumeDraws??0,gas?.Samples??0,director.CameraController.SaturnRingTravelStage,blur?.intensity.value??0,blur?.clamp.value??0));
        }
        private void Rendered(ScriptableRenderContext context,Camera view){
            if(view!=camera)return;rendered++;
            if(motionRequest==null)return;var evidence=new MotionEvidence{label=motionRequest};report.motion.Add(evidence);motionRequest=null;
            VirtualizedGeometry.VirtualGeometryDiagnostics.MotionEvidenceTarget=null;
            SolarGasGiantRenderer.MotionEvidenceTarget=null;
            var texture=motionTarget;evidence.width=texture.width;evidence.height=texture.height;evidence.draws=VirtualizedGeometry.VirtualGeometryDiagnostics.LastPairedMotionDraws;evidence.historyValid=evidence.label.Contains("gas")?director.GasRenderer.HistoryValid:director.RingRenderer.LastMotionHistoryValid;
            if(evidence.label.Contains("gas")&&director.GasRenderer.MotionEvidenceFrame!=Time.frameCount){evidence.error="Gas relative motion pass did not write evidence";evidence.done=true;return;}
            if(evidence.draws==0&&!evidence.label.Contains("gas")){evidence.error="Motion pass did not record VG draws";evidence.done=true;return;}
            int motionWidth=texture.width;
            AsyncGPUReadback.Request(texture,0,TextureFormat.RGBAFloat,request=>{
                if(request.hasError){evidence.error="Motion vector readback failed";evidence.done=true;return;}
                var data=request.GetData<Color>();var pixels=new Color32[480*270];var speeds=new List<double>();
                for(int y=0;y<270;y++)for(int x=0;x<480;x++){
                    int index=Math.Min(data.Length-1,(y*4)*motionWidth+x*4);var p=data[index];
                    if(!float.IsFinite(p.r)||!float.IsFinite(p.g)){evidence.error="Nonfinite velocity";continue;}
                    double speed=Math.Sqrt(p.r*p.r*1920*1920+p.g*p.g*1080*1080);evidence.total++;if(speed>.05){evidence.movingPixels++;speeds.Add(speed);}evidence.meanPixels+=speed;evidence.maxPixels=Math.Max(evidence.maxPixels,speed);
                    pixels[y*480+x]=new Color(Mathf.Clamp01(.5f+p.r*10),Mathf.Clamp01(.5f+p.g*10),.5f);
                }
                evidence.meanPixels/=Math.Max(1,evidence.total);var picture=new Texture2D(480,270,TextureFormat.RGB24,false);picture.SetPixels32(pixels);picture.Apply();
                if(speeds.Count>0){speeds.Sort();evidence.movingP50Pixels=speeds[(speeds.Count-1)/2];evidence.movingP95Pixels=speeds[(int)((speeds.Count-1)*.95)];}
                File.WriteAllBytes(Path.Combine(output,evidence.label+"-motion.png"),picture.EncodeToPNG());Destroy(picture);evidence.done=true;
            });
        }
        private void Finish(){
            csv?.Dispose();gc.Dispose();RenderPipelineManager.endCameraRendering-=Rendered;Time.captureFramerate=0;
            VirtualizedGeometry.VirtualGeometryDiagnostics.MotionEvidenceTarget=null;VirtualizedGeometry.VirtualGeometryDiagnostics.MotionEvidenceCamera=null;
            SolarGasGiantRenderer.MotionEvidenceTarget=null;SolarGasGiantRenderer.MotionEvidenceCamera=null;
            VirtualizedGeometry.VirtualGeometryDiagnostics.Enabled=previousVgRecording;
            motionHandle?.Release();if(motionTarget!=null)Destroy(motionTarget);
            SaturnRingAppearance.TimeOverride=null;SaturnRingAppearance.DebugEnabled=false;SaturnRingAppearance.AutomaticQuality=true;
            if(camera!=null)camera.targetTexture=null;if(target!=null){target.Release();Destroy(target);}if(image!=null)Destroy(image);
            report.rendered=rendered;report.quality=SaturnRingAppearance.QualityLevel;report.allocatedBytes=Profiler.GetTotalAllocatedMemoryLong();report.reservedBytes=Profiler.GetTotalReservedMemoryLong();
            File.WriteAllText(Path.Combine(output,"capture.json"),JsonUtility.ToJson(report,true));Application.Quit(report.completed?0:2);
        }
    }
}
