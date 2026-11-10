using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.SolarSystem.Editor{
    /// <summary>Explicit file request, actual SolarSystem Play scene, no host input. Saves fixed movie poses and far-sheet observables.</summary>
    [InitializeOnLoad] internal static class SolarSaturnGrazingProbe{
        [Serializable]private sealed class Pose{public int frame;public double x,y,z;public float qx,qy,qz,qw;}
        [Serializable]private sealed class Request{public string output;public Pose[] poses;}
        [Serializable]private sealed class Result{public string scope="Actual SolarSystem Editor Play; fixed saved movie poses; internal API, no OS input";public bool completed;public int captures;public string error="";public double[] bodyToWorld;public float verticalFov,aspect,meanRadius;}
        private const string RequestPath="Temp/SaturnGrazing/request.json";
        private static IEnumerator routine;private static Request request;private static Result result;
        static SolarSaturnGrazingProbe(){EditorApplication.update+=Tick;AssemblyReloadEvents.beforeAssemblyReload+=ResetProbe;}
        private static void ResetProbe(){Shader.SetGlobalFloat("_SaturnRingFarProbe",0);}
        private static void Tick(){
            if(routine==null){
                if(!EditorApplication.isPlaying||!File.Exists(RequestPath))return;
                var director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
                if(director==null||!director.Started)return;
                request=JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath));
                string root=Path.GetFullPath("TestResults/SaturnRingAcceptance")+Path.DirectorySeparatorChar;
                if(!Path.GetFullPath(request.output).StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Owned Saturn result folder required");
                File.Move(RequestPath,RequestPath+".accepted");Directory.CreateDirectory(request.output);
                result=new Result();routine=Run(director);
            }
            try{if(routine.MoveNext())return;result.completed=true;}
            catch(Exception e){result.error=e.ToString();Debug.LogException(e);}
            finally{if(result.completed||result.error.Length>0){(routine as IDisposable)?.Dispose();routine=null;ResetProbe();File.WriteAllText(Path.Combine(request.output,"editor-probe.json"),JsonUtility.ToJson(result,true));}}
        }
        private static IEnumerator Run(SolarSystemDirector director){
            var camera=director.RenderCamera;var oldTarget=camera.targetTexture;var state=director.CameraController.Save();
            bool oldInput=director.InputSuppressed,oldDebug=SaturnRingAppearance.DebugEnabled,oldAutomatic=SaturnRingAppearance.AutomaticQuality;
            int oldQuality=SaturnRingAppearance.QualityLevel;float oldMotion=SaturnRingAppearance.MotionRate,oldSpin=SaturnRingAppearance.SpinRate;double? oldTime=SaturnRingAppearance.TimeOverride;
            var data=camera.GetUniversalAdditionalCameraData();bool post=data.renderPostProcessing;
            var target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);target.Create();
            var image=new Texture2D(1920,1080,TextureFormat.RGBAFloat,false,true);
            try{
                director.InputSuppressed=true;director.Clock.SetScale(0);director.SetEpoch(new DateTime(2026,10,30,23,43,35,DateTimeKind.Utc));
                SaturnRingAppearance.AutomaticQuality=false;SaturnRingAppearance.QualityLevel=0;SaturnRingAppearance.MotionRate=1;camera.targetTexture=target;
                var basis=director.BodyToWorld(SolarBody.Saturn);result.bodyToWorld=new[]{basis.M00,basis.M01,basis.M02,basis.M10,basis.M11,basis.M12,basis.M20,basis.M21,basis.M22};
                result.verticalFov=camera.fieldOfView;result.aspect=camera.aspect;result.meanRadius=Shader.GetGlobalVector("_SaturnRingParticleStatistics").y;
                foreach(var pose in request.poses){
                    director.CameraController.Place(SolarSystemMath.Add(director.Position(SolarBody.Saturn),SolarSystemMath.Vector(pose.x,pose.y,pose.z)),new Quaternion(pose.qx,pose.qy,pose.qz,pose.qw));
                    SaturnRingAppearance.TimeOverride=pose.frame/60.0;
                    for(int warm=0;warm<5;warm++)yield return null;
                    string[] labels={"normal","debug","normal-no-far","debug-no-far","parameters","distance","far-geometry"};
                    for(int mode=0;mode<labels.Length;mode++){
                        SaturnRingAppearance.DebugEnabled=mode==1||mode==3;
                        Shader.SetGlobalFloat("_SaturnRingFarProbe",mode<2?0:mode<4?-1:mode-3);
                        data.renderPostProcessing=mode<4&&post;
                        yield return null;yield return null;camera.Render();
                        var previous=RenderTexture.active;
                        try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply(false);}
                        finally{RenderTexture.active=previous;}
                        string stem=Path.Combine(request.output,pose.frame.ToString("0000",CultureInfo.InvariantCulture)+"-"+labels[mode]);
                        File.WriteAllBytes(stem+".png",image.EncodeToPNG());
                        if(mode>=4)File.WriteAllBytes(stem+".exr",image.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                        result.captures++;
                    }
                }
            }finally{
                ResetProbe();camera.targetTexture=oldTarget;data.renderPostProcessing=post;director.InputSuppressed=oldInput;
                director.CameraController.Restore(state);SaturnRingAppearance.DebugEnabled=oldDebug;SaturnRingAppearance.AutomaticQuality=oldAutomatic;SaturnRingAppearance.QualityLevel=oldQuality;SaturnRingAppearance.MotionRate=oldMotion;SaturnRingAppearance.SpinRate=oldSpin;SaturnRingAppearance.TimeOverride=oldTime;
                target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
