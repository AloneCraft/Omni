using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.SolarSystem
{
    /// <summary>同じSolarSystem経路をEditor/Windows/WebGPUで実行する診断。実OS入力の代用とはしない。</summary>
    internal sealed class GasGiantPlayerProbe:MonoBehaviour
    {
        [Serializable]private sealed class PoseEvidence
        {public string name,body,status;public double altitudeKm;public int submitted,drawn,volumeDraws,samples;public bool history;public long gpuBytes;}
        [Serializable]private sealed class Report
        {
            public string backend=SolarGasGiantRenderer.Backend;public string scope,device,gpu,error="",traceCoordinates="Saturn body-fixed metres";public double radiusMeters;public float deepRayTransmission=-1;public bool completed,debug;public int frames,renders,storageBuffers,jupiterFrames;
            public List<PoseEvidence> poses=new List<PoseEvidence>();
            public List<SolarSystemPlayerAcceptance.FrameSummary> performance=new List<SolarSystemPlayerAcceptance.FrameSummary>();
        }
        private SolarSystemDirector director;private Camera camera;private RenderTexture target;private Texture2D image;
        private string output;private readonly Report report=new Report();private readonly StringBuilder trace=new StringBuilder();private int renders;
        private static string Option(string key)=>SolarSystemDirector.FindArgumentValue(key,Environment.GetCommandLineArgs(),Application.absoluteURL);
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]private static void Launch()
        {if(Option("gas-probe=")=="1")new GameObject("Gas giant diagnostic").AddComponent<GasGiantPlayerProbe>();}
        internal static void LaunchEditor(string directory){var go=new GameObject("Gas giant Editor diagnostic");var probe=go.AddComponent<GasGiantPlayerProbe>();probe.output=directory;}
        private void Rendered(ScriptableRenderContext context,Camera value){if(value==camera)renders++;}
        private IEnumerator Start()
        {
            output=output??Option("gas-output=");report.scope=Application.isEditor?"Actual SolarSystem Editor Play; internal poses and fixed-time route; not Player or OS input":"Actual SolarSystem Player; fixed-time route and internal poses; no OS input";
            report.device=SystemInfo.graphicsDeviceType.ToString();report.gpu=SystemInfo.graphicsDeviceName;report.storageBuffers=SystemInfo.maxComputeBufferInputsCompute;
            var routine=Run();while(true){bool next;try{next=routine.MoveNext();}catch(Exception e){report.error=e.ToString();break;}if(!next)break;yield return routine.Current;}
            RenderPipelineManager.endCameraRendering-=Rendered;Time.captureFramerate=0;SolarGasGiantRenderer.DiagnosticMode=0;
            SaturnRingAppearance.TimeOverride=null;SaturnRingAppearance.AutomaticQuality=true;
            if(camera!=null)camera.targetTexture=null;
            Publish("gas-route.csv",Encoding.UTF8.GetBytes(trace.ToString()));Publish("gas-report.json",Encoding.UTF8.GetBytes(JsonUtility.ToJson(report,true)));
            if(target!=null){target.Release();Destroy(target);}if(image!=null)Destroy(image);
            if(!Application.isEditor&&Application.platform!=RuntimePlatform.WebGLPlayer)Application.Quit(report.completed?0:2);
        }
        private IEnumerator Tick()
        {
            int before=renders;yield return null;if(renders==before)camera.Render();
        }
        private IEnumerator Run()
        {
            for(int frame=0;frame<600;frame++){director=FindAnyObjectByType<SolarSystemDirector>();if(director!=null&&director.Started)break;yield return null;}
            if(director==null||!director.Started||director.gameObject.scene.path!="Assets/Omni/Demos/SolarSystem/SolarSystem.unity")throw new InvalidOperationException("Actual SolarSystem scene required");
            report.radiusMeters=director.Radius(SolarBody.Saturn);director.InputSuppressed=true;director.Select(SolarBody.Saturn);director.Clock.SetScale(0);director.SetEpoch(new DateTime(2026,10,30,23,43,35,DateTimeKind.Utc));
            SaturnRingAppearance.AutomaticQuality=false;SaturnRingAppearance.QualityLevel=0;
            report.debug=Option("saturn-debug=")=="1";SaturnRingAppearance.DebugEnabled=report.debug;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;camera=director.RenderCamera;
            target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);target.Create();camera.targetTexture=target;
            image=new Texture2D(1920,1080,TextureFormat.RGB24,false);RenderPipelineManager.endCameraRendering+=Rendered;
            var basis=director.BodyToWorld(SolarBody.Saturn);var sun=(basis.Transposed*SolarSystemMath.Difference(director.Position(SolarBody.Sun),director.Position(SolarBody.Saturn)));
            var radial=new Double3(sun.X,0,sun.Z).Normalized;
            director.CameraController.PlaceRelative(SolarBody.Saturn,basis*(radial*1e8+new Double3(0,30000,0)),director);
            SaturnRingAppearance.TimeOverride=0;Time.captureFramerate=60;
            for(int warm=0;warm<30;warm++){var tick=Tick();while(tick.MoveNext())yield return tick.Current;}
            director.CameraController.TravelViaSaturnRing(1e8,director);
            trace.AppendLine("frame,time,x,y,z,qx,qy,qz,qw,phase,gasAltitudeKm,gasSubmitted,gasDrawn,gasVolumeDraws,wVG,wNear,wMiddle,wFar");
            for(int frame=0;frame<1800;frame++)
            {
                SaturnRingAppearance.TimeOverride=frame/60.0;var tick=Tick();while(tick.MoveNext())yield return tick.Current;
                var c=director.CameraController;var p=director.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(c.Position,director.Position(SolarBody.Saturn));var q=c.Rotation;var gas=director.GasRenderer;var w=director.RingRenderer.TrackedWeights;
                trace.AppendLine(FormattableString.Invariant($"{frame},{frame/60.0:R},{p.X:R},{p.Y:R},{p.Z:R},{q.x:R},{q.y:R},{q.z:R},{q.w:R},{c.SaturnRingTravelStage},{gas.AltitudeKm:R},{gas.Submitted},{gas.Drawn},{gas.VolumeDraws},{w.x:R},{w.y:R},{w.z:R},{w.w:R}"));
                report.frames++;
                if(frame==240||frame==570||frame==810||frame==930||frame==1200||frame==1380||frame==1500||frame==1560||frame==1740)Capture("route-"+frame.ToString("0000"),SolarBody.Saturn);
            }
            Time.captureFramerate=0;SaturnRingAppearance.TimeOverride=1;
            // 木星も公開カメラの既存TravelToを通る。撮影側で位置を毎フレーム書き換えない。
            var jupiterBasis=director.BodyToWorld(SolarBody.Jupiter);
            var jupiterRadial=(jupiterBasis.Transposed*SolarSystemMath.Difference(director.Position(SolarBody.Sun),director.Position(SolarBody.Jupiter))).Normalized;
            double jupiterRadius=director.Radius(SolarBody.Jupiter);
            PlaceGas(SolarBody.Jupiter,80000);
            director.CameraController.TravelTo(SolarBody.Jupiter,jupiterBasis*(jupiterRadial*(jupiterRadius-50000)),director,15);
            var jupiterTrace=new StringBuilder("frame,time,altitudeMeters,x,y,z\n");Time.captureFramerate=60;
            for(int frame=0;frame<900;frame++){
                SaturnRingAppearance.TimeOverride=frame/60.0;var tick=Tick();while(tick.MoveNext())yield return tick.Current;
                var local=director.BodyToWorld(SolarBody.Jupiter).Transposed*SolarSystemMath.Difference(director.CameraController.Position,director.Position(SolarBody.Jupiter));
                jupiterTrace.AppendLine(FormattableString.Invariant($"{frame},{frame/60.0:R},{local.Length-jupiterRadius:R},{local.X:R},{local.Y:R},{local.Z:R}"));report.jupiterFrames++;
                if(frame==0||frame==450||frame==899)Capture("Jupiter-route-"+frame,SolarBody.Jupiter);
                if(frame==899&&local.Length-jupiterRadius>-49900)throw new InvalidOperationException("Jupiter camera did not reach gas interior");
            }
            Publish("gas-jupiter-route.csv",Encoding.UTF8.GetBytes(jupiterTrace.ToString()));Time.captureFramerate=0;
            foreach(var body in new[]{SolarBody.Saturn,SolarBody.Jupiter,SolarBody.Uranus,SolarBody.Neptune})
            {
                PlaceGas(body,-25000);SaturnRingAppearance.DebugEnabled=report.debug;
                for(int warm=0;warm<20;warm++){var tick=Tick();while(tick.MoveNext())yield return tick.Current;}
                Capture(body+"-combined",body);
                if(director.GasRenderer.ActiveBody!=body||director.GasRenderer.VolumeDraws<=0)throw new InvalidOperationException("Fractal gas body unavailable: "+body+" "+director.GasRenderer.Status);
            }
            var density=GasGiantDensityProbe.Measure(Resources.Load<Omni.GasGiants.GasGiantCloudProfile>("SolarSystem/SaturnGasCloud"),director.Radius(SolarBody.Saturn),value=>report.deepRayTransmission=value);
            while(density.MoveNext())yield return density.Current;
            // 実画素の反証比較。同じposeでoff/base/detail/combinedを保存し、背景一致を合格にしない。
            PlaceGas(SolarBody.Saturn,-25000);SaturnRingAppearance.DebugEnabled=true;
            for(int mode=3;mode>=0;mode--)
            {
                SolarGasGiantRenderer.DiagnosticMode=mode;
                for(int warm=0;warm<3;warm++){var tick=Tick();while(tick.MoveNext())yield return tick.Current;}
                Capture("contribution-"+mode,SolarBody.Saturn);
            }
            SolarGasGiantRenderer.DiagnosticMode=0;SaturnRingAppearance.DebugEnabled=report.debug;
            foreach(bool gasPose in new[]{false,true})
            {
                if(gasPose)PlaceGas(SolarBody.Saturn,-25000);else director.CameraController.PlaceRelative(SolarBody.Saturn,basis*(radial*1e8+new Double3(0,24,0)),director);
                if(!gasPose)director.CameraController.AimAlong(basis*(new Double3(-radial.Z,-.3,radial.X)));
                var times=new List<double>();var gpuTimes=new List<double>();var timing=new FrameTiming[1];int before=renders;
                for(int frame=-120;frame<1000;frame++)
                {
                    var tick=Tick();while(tick.MoveNext())yield return tick.Current;
                    if(frame>=0){times.Add(Time.unscaledDeltaTime*1000);FrameTimingManager.CaptureFrameTimings();if(FrameTimingManager.GetLatestTimings(1,timing)>0&&timing[0].gpuFrameTime>0)gpuTimes.Add(timing[0].gpuFrameTime);}
                }
                if(renders-before!=1120)throw new InvalidOperationException("Performance sample rendered more or less than once per frame");
                report.performance.Add(SolarSystemPlayerAcceptance.Summarize(gasPose?"gas-realtime":"ring-realtime",times,gpuTimes));
            }
            report.renders=renders;report.completed=true;
        }
        private void PlaceGas(SolarBody body,double altitude)
        {
            director.Select(body);
            var basis=director.BodyToWorld(body);var radial=(basis.Transposed*SolarSystemMath.Difference(director.Position(SolarBody.Sun),director.Position(body))).Normalized;
            director.CameraController.PlaceRelative(body,basis*(radial*(director.Radius(body)+altitude)),director);director.CameraController.AimAlong(basis*(-radial+new Double3(-radial.Z,0,radial.X)*.15));
        }
        private void Capture(string name,SolarBody body)
        {
            var previous=RenderTexture.active;try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply(false);}finally{RenderTexture.active=previous;}
            Publish("gas-"+name+".png",image.EncodeToPNG());var gas=director.GasRenderer;
            report.poses.Add(new PoseEvidence{name=name,body=body.ToString(),status=gas.Status,altitudeKm=gas.AltitudeKm,submitted=gas.Submitted,drawn=gas.Drawn,volumeDraws=gas.VolumeDraws,samples=gas.Samples,history=gas.HistoryValid,gpuBytes=gas.GpuBytes});
        }
        private void Publish(string name,byte[] bytes)
        {
            if(Application.platform==RuntimePlatform.WebGLPlayer){PublishBrowser(name,Convert.ToBase64String(bytes));return;}
            if(string.IsNullOrWhiteSpace(output))throw new InvalidOperationException("Diagnostic output required");Directory.CreateDirectory(output);File.WriteAllBytes(Path.Combine(output,name),bytes);
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]private static extern void SolarSystemPublishArtifact(string name,string base64Content);
        private static void PublishBrowser(string name,string content)=>SolarSystemPublishArtifact(name,content);
#else
        private static void PublishBrowser(string name,string content)=>throw new PlatformNotSupportedException();
#endif
    }
}
