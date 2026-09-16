using System;
using System.Collections;
using System.IO;
using Omni.PlanetSurface;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.EarthToMoon{
    /// <summary>Windows本体を月面へ移動し、現行の共有LOD・法線atlas・岩・メモリ契約を検証します。</summary>
    public sealed class EarthToMoonSurfaceProbe:MonoBehaviour{
        private const double TimeoutSeconds=120;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install(){
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthToMoonSurfaceProbe")<0){return;}
            var director=FindAnyObjectByType<EarthToMoonDirector>();
            if(director!=null){director.gameObject.AddComponent<EarthToMoonSurfaceProbe>();}
        }

        private IEnumerator Start(){
            Application.runInBackground=true;
            yield return new WaitForSecondsRealtime(2);

            string output=ResolveOutputDirectory();
            Directory.CreateDirectory(output);
            var director=this.GetComponent<EarthToMoonDirector>();
            var lunar=FindAnyObjectByType<EarthToMoonLunarSurface>();
            if(director==null||lunar==null){
                Finish(output,false,"director or EarthToMoonLunarSurface is missing");
                yield break;
            }

            director.ReturnToFacility();
            director.CameraPose.LocalPosition=lunar.SetParentSpaceSurfaceClearance(
                EarthToMoonRideModel.MoonPoint(100,EarthToMoonRideModel.Floor+EarthToMoonRideModel.EyeHeight,0),
                EarthToMoonRideModel.EyeHeight);
            director.CameraPose.SyncUnityTransform();
            var lod=lunar.GetComponent<PlanetSurfaceLod>();
            if(lod==null){
                Finish(output,false,"PlanetSurfaceLod is missing");
                yield break;
            }

            double deadline=Time.realtimeSinceStartupAsDouble+TimeoutSeconds;
            bool settledObserved=false;
            while(Time.realtimeSinceStartupAsDouble<deadline){
                PlanetSurfaceDiagnostics diagnostics=lod.Diagnostics;
                if(diagnostics.LeafCount>0&&diagnostics.RendererCount>0&&
                    diagnostics.DeepestLevel>=diagnostics.DesiredLevel&&!lod.IsTransitioning&&
                    lod.VisibleRockCount>0&&lod.DetailReadyRegionCount>0&&lod.SurfaceMemoryWithinBudget){
                    settledObserved=true;
                    break;
                }
                yield return null;
            }

            string image=Path.Combine(output,"surface.png");
            bool imageCaptured=false;
            string captureFailure=null;
            yield return this.CaptureOffscreen(director.RenderCamera,image,(success,message)=>{
                imageCaptured=success;captureFailure=message;
            });

            PlanetSurfaceDiagnostics final=lod.Diagnostics;
            double clearance=lunar.GetSurfaceClearanceMeters(director.CameraPose.LocalPosition);
            long imageBytes=File.Exists(image)?new FileInfo(image).Length:0;
            bool ready=settledObserved&&lunar.enabled&&final.LeafCount>0&&final.RendererCount>0&&
                final.DeepestLevel>=final.DesiredLevel&&
                lod.VisibleRockCount>0&&lod.DetailReadyRegionCount>0&&lod.SurfaceMemoryWithinBudget&&
                Math.Abs(clearance-EarthToMoonRideModel.EyeHeight)<=0.05&&imageCaptured&&imageBytes>0;
            string detail=FormattableString.Invariant($"meanRadiusAltitude={director.Altitude:R}; surfaceClearance={clearance:R}; settledObserved={settledObserved}; leaves={final.LeafCount}; renderers={final.RendererCount}; level={final.DeepestLevel}/{final.DesiredLevel}; transitioningAtCapture={lod.IsTransitioning}; rocks={lod.VisibleRockCount}; detailRegions={lod.DetailReadyRegionCount}; detailPatches={lod.DetailBoundPatchCount}; cpuBytes={lod.SurfaceCpuReservedBytes}; gpuBytes={lod.SurfaceGpuReservedBytes}; memory={lod.SurfaceMemoryWithinBudget}; imageBytes={imageBytes}; captureFailure={captureFailure??"none"}");
            Finish(output,ready,detail);
        }

        private IEnumerator CaptureOffscreen(Camera camera,string path,Action<bool,string> completed){
            if(camera==null){completed(false,"render camera is missing");yield break;}
            var target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32);
            target.Create();
            var renderRequest=new UniversalRenderPipeline.SingleCameraRequest{destination=target};
            if(!RenderPipeline.SupportsRenderRequest(camera,renderRequest)){
                target.Release();Destroy(target);completed(false,"URP single-camera render request is unsupported");yield break;
            }
            RenderPipeline.SubmitRenderRequest(camera,renderRequest);
            AsyncGPUReadbackRequest readback=AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32);
            while(!readback.done){yield return null;}
            if(readback.hasError){
                target.Release();Destroy(target);completed(false,"asynchronous GPU readback failed");yield break;
            }
            var texture=new Texture2D(1920,1080,TextureFormat.RGBA32,false);
            texture.LoadRawTextureData(readback.GetData<byte>());
            File.WriteAllBytes(path,texture.EncodeToPNG());
            Destroy(texture);target.Release();Destroy(target);
            completed(true,null);
        }

        private static string ResolveOutputDirectory(){
            string[] args=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(args,"-earthToMoonOutput");
            string path=index>=0&&index+1<args.Length?args[index+1]:"Logs/EarthToMoon/SurfaceProbe";
            return Path.GetFullPath(path);
        }

        private static void Finish(string output,bool passed,string detail){
            string status=passed?"PASS":"FAIL";
            string message=$"[EarthToMoonSurfaceProbe] status={status}; {detail}";
            if(passed){SurfaceVerificationLog.Info(message);}else{SurfaceVerificationLog.Error(message);}
            File.WriteAllText(Path.Combine(output,"result.txt"),status+" "+SurfaceVerificationLog.Format(detail,DateTimeOffset.UtcNow));
            Application.Quit(passed?0:2);
        }
    }
}
