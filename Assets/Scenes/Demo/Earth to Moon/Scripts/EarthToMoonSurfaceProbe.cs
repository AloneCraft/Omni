using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>Windowsの512m試作面で同じカメラから法線OFF/ONを撮り、描画反映を検証します。</summary>
    public sealed class EarthToMoonSurfaceProbe:MonoBehaviour{
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install(){if(Array.IndexOf(Environment.GetCommandLineArgs(),"-earthToMoonSurfaceProbe")>=0){var d=FindAnyObjectByType<EarthToMoonDirector>();if(d!=null){d.gameObject.AddComponent<EarthToMoonSurfaceProbe>();}}}
        private IEnumerator Start(){
            Application.runInBackground=true;yield return new WaitForSecondsRealtime(2);
            var args=Environment.GetCommandLineArgs();string output="Logs/EarthToMoon/SurfaceDetailProbe";int index=Array.IndexOf(args,"-earthToMoonOutput");if(index>=0&&index+1<args.Length){output=Path.GetFullPath(args[index+1]);}Directory.CreateDirectory(output);
            var director=this.GetComponent<EarthToMoonDirector>();director.Seek(359);director.EnterFree();
            var surface=director.gameObject.scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<MeshFilter>()).Single(f=>f.sharedMesh!=null&&f.sharedMesh.name.StartsWith("LandingTerrain_",StringComparison.Ordinal));
            var origin=surface.GetComponent<L.Transform>().LocalPosition;double cx=EarthToMoonMath.Read(origin.X),cy=EarthToMoonMath.Read(origin.Y),cz=EarthToMoonMath.Read(origin.Z);
            var vertex=surface.sharedMesh.vertices.OrderBy(v=>Math.Pow(v.x+cx-80,2)+Math.Pow(v.z+cz,2)).First();double ground=cy+vertex.y-EarthToMoonMath.Read(EarthToMoonMath.MoonRadius);
            director.CameraPose.LocalPosition=EarthToMoonRideModel.MoonPoint(80,ground+1.7,0);director.CameraPose.LocalRotation=EarthToMoonMath.Rotation(EarthToMoonRideModel.MoonRotation*Quaternion.Euler(35,0,0));director.CameraPose.SyncUnityTransform();
            yield return new WaitForSecondsRealtime(1);
            var detail=director.GetComponent<EarthToMoonSurfaceDetail>();detail.enabled=false;
            var source=surface.GetComponent<MeshRenderer>().sharedMaterial;var sidecar=detail.DrawingMaterial;
            if(sidecar==null){File.WriteAllText(Path.Combine(output,"result.txt"),"FAIL missing registered sidecar");Application.Quit();yield break;}
            foreach(float scale in new[]{0f,1f}){
                source.SetFloat("_BumpScale",scale);sidecar.SetFloat("_BumpScale",scale);yield return new WaitForSecondsRealtime(0.5f);yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(output,"normal-"+scale+".png"));
            }
            yield return new WaitForSecondsRealtime(0.5f);File.WriteAllText(Path.Combine(output,"result.txt"),"Same camera at local x=80m,z=0m; eye=terrain+1.7m; registered source/sidecar; normal scale 0 and 1 captured. Image difference requires inspection.");Application.Quit();
        }
    }
}
