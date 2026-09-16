using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoonの軌道乗り換えをシークなしで連続撮影し、地球の視界と乗客・乗り物同期を記録します。</summary>
    public sealed class EarthToMoonContinuousProbe:MonoBehaviour{
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install(){
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthToMoonContinuity")<0){return;}
            var director=FindAnyObjectByType<EarthToMoonDirector>();
            if(director!=null){director.gameObject.AddComponent<EarthToMoonContinuousProbe>();}
        }
        private IEnumerator Start(){
            var args=Environment.GetCommandLineArgs();string output="Logs/EarthToMoon/Continuity";
            int arg=Array.IndexOf(args,"-earthToMoonOutput");if(arg>=0&&arg+1<args.Length){output=Path.GetFullPath(args[arg+1]);}
            Directory.CreateDirectory(output);Application.runInBackground=true;
            var d=this.GetComponent<EarthToMoonDirector>();
            yield return new WaitForSecondsRealtime(2);
            var vehicles=d.gameObject.scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<L.Transform>(true)).Where(p=>p.name=="EarthCabin"||p.name=="TransferShip").ToArray();
            var cabin=vehicles.Single(p=>p.name=="EarthCabin");var ship=vehicles.Single(p=>p.name=="TransferShip");
            int previousRate=Application.targetFrameRate;float previousCapture=Time.captureDeltaTime;
            Application.targetFrameRate=30;Time.captureDeltaTime=1f/30;
            var source=new RenderTexture(Screen.width,Screen.height,0);source.Create();
            var small=new RenderTexture(960,540,0);small.Create();
            var readback=new Texture2D(960,540,TextureFormat.RGB24,false);
            var rows=new StringBuilder("frame,time,earthViewportX,earthViewportY,earthInFrustum,relativePoseErrorMeters,bakeApplied\n");
            int frame=0,missing=0,rejected=0;double worst=0;
            d.SelectSequence(false);d.Seek(110);d.TogglePause();
            while(d.TimeSeconds<180&&frame<2400){
                yield return new WaitForEndOfFrame();
                double time=d.TimeSeconds;var eye=d.CameraPose.LocalPosition;
                L.Vector3 delta=EarthToMoonMath.Subtract(L.Vector3.Zero,eye);double distance=EarthToMoonMath.Length(delta);
                var direction=new Vector3((float)(EarthToMoonMath.Read(delta.X)/distance),(float)(EarthToMoonMath.Read(delta.Y)/distance),(float)(EarthToMoonMath.Read(delta.Z)/distance));
                var local=Quaternion.Inverse(EarthToMoonMath.UnityRotation(d.CameraPose.LocalRotation))*direction;
                double half=d.RenderCamera.fieldOfView*Math.PI/360,tan=Math.Tan(half),radius=Math.Asin(EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)/distance);
                double x=0.5+local.x/(2*local.z*tan*d.RenderCamera.aspect),y=0.5+local.y/(2*local.z*tan);
                bool visible=local.z>0&&Math.Abs(Math.Atan2(local.y,local.z))+radius<half&&Math.Abs(Math.Atan2(local.x,local.z))+radius<Math.Atan(tan*d.RenderCamera.aspect);
                if(!visible){missing++;}
                int bakeRate=EarthToMoonRideBake.SamplesPerSecond;
                double a=Math.Floor(time*bakeRate)/bakeRate,b=a+1d/bakeRate,fraction=time*bakeRate-Math.Floor(time*bakeRate);
                var first=EarthToMoonRideModel.Evaluate(a);var second=EarthToMoonRideModel.Evaluate(b);
                var target=cabin;var p0=first.EarthCabin.Position;var p1=second.EarthCabin.Position;
                if(time>=155){target=ship;p0=first.Ship.Position;p1=second.Ship.Position;}
                var expectedEye=EarthToMoonMath.Lerp(first.Camera.Position,second.Camera.Position,EarthToMoonMath.Number(fraction));
                var expectedVehicle=EarthToMoonMath.Lerp(p0,p1,EarthToMoonMath.Number(fraction));
                var actualRelative=EarthToMoonMath.Subtract(eye,target.LocalPosition);var expectedRelative=EarthToMoonMath.Subtract(expectedEye,expectedVehicle);
                double error=EarthToMoonMath.Length(EarthToMoonMath.Subtract(actualRelative,expectedRelative));worst=Math.Max(worst,error);
                bool baked=d.GetComponent<L.BakePlaybackController>().AllChannelsApplied;if(!baked){rejected++;}
                rows.AppendLine(FormattableString.Invariant($"{frame},{time:F6},{x:F6},{y:F6},{visible},{error:R},{baked}"));
                ScreenCapture.CaptureScreenshotIntoRenderTexture(source);Graphics.Blit(source,small);
                var previous=RenderTexture.active;RenderTexture.active=small;readback.ReadPixels(new Rect(0,0,960,540),0,0);readback.Apply();RenderTexture.active=previous;
                File.WriteAllBytes(Path.Combine(output,$"frame-{frame:00000}.jpg"),readback.EncodeToJPG(85));frame++;
            }
            File.WriteAllText(Path.Combine(output,"frames.csv"),rows.ToString());
            File.WriteAllText(Path.Combine(output,"result.txt"),FormattableString.Invariant($"Continuous playback 110-180s; initial seek only\nFrames={frame}\nEarthOutOfFrustumFrames={missing}\nBakeRejectedFrames={rejected}\nMaximumRelativePoseErrorMeters={worst:R}\nCaptureFPS=30\n"));
            Time.captureDeltaTime=previousCapture;Application.targetFrameRate=previousRate;
            source.Release();small.Release();Destroy(source);Destroy(small);Destroy(readback);Application.Quit();
        }
    }
}
