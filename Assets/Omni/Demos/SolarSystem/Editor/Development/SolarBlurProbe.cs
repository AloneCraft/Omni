using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// 天体のまわりを周回(または視点回転)したときに、Motion Vector(Motion Blur の元)が画面上の実際の動きと合っているかを確かめる。
    /// 金星の近景(VirtualGeometry の地形)で、地表の画素に背景と同じ向きの動きが書かれ、周回すると円盤ごと流れて縁の外へぼけた件の再現と確認用(2026-11-11)。
    /// Play 中に天体へ移動して追従し、時間を止めてから、入力(画素/フレーム)を与えて Game View を撮る。mv なら URP の全画面デバッグを Motion Vector にする。
    /// mv のときは、移動を始めたときにカメラへ向いていた表面の1点(天体固定)について、実際の見かけの動き(前後のフレームの画面位置の差)と、
    /// 撮った画像のその画素に書かれた動きを比べて結果に出す。画素に UI が重なると読めないので、点は画面中央付近に置く。
    /// 結果は Logs/SolarSystem/BlurProbe/&lt;時刻-条件&gt;/(画像と frames.csv)。
    /// </summary>
    public static class SolarBlurProbe{
        private enum Phase{ToBody,Settle,Move,Still,Done}
        private static Phase s_Phase=Phase.Done;
        private static SolarSystemDirector s_Director;
        private static SolarBody s_Body;
        private static Vector2 s_Delta;
        private static bool s_MotionVectors,s_Look,s_HasSurface;
        private static double s_PhaseStart,s_PreviousScale;
        private static string s_Folder,s_Result="idle",s_Label,s_MovePng;
        private static int s_CaptureFrame=-1,s_MoveCaptureFrame=-1,s_LastFrame=-1;
        private static Double3 s_Surface;
        private static StringBuilder s_Csv;
        private static readonly Dictionary<int,Vector2> s_SurfaceUv=new Dictionary<int,Vector2>();
        private static readonly Dictionary<int,Vector3> s_DiskCenter=new Dictionary<int,Vector3>();
        private static bool s_KeepTime;

        public static string Status=>s_Phase==Phase.Done?s_Result:"running phase="+s_Phase;

        /// <param name="keepTime">true なら時間を止めない(実際の操作に近い条件。表面の点の比較は天体が動く分だけずれる)。</param>
        private static bool s_Depth;

        /// <param name="depth">true なら Motion Vector の代わりに URP の深度の全画面デバッグで撮る(輪郭が深度で区別できるかを見る)。</param>
        public static string Start(SolarBody body,float dx,float dy,bool motionVectors,bool look,bool keepTime=false,bool depth=false){
            s_KeepTime=keepTime;s_Depth=depth;if(depth)motionVectors=false;
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play 中に実行してください。");
            if(s_Phase!=Phase.Done)throw new InvalidOperationException("実行中です: "+Status);
            s_Director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
            if(s_Director==null)throw new InvalidOperationException("SolarSystemDirector が見つかりません。");
            s_Body=body;s_Delta=new Vector2(dx,dy);s_MotionVectors=motionVectors;s_Look=look;
            s_Label=FormattableString.Invariant($"{body}-{(look?"look":"orbit")}-{dx:0.#}x{dy:0.#}-{(depth?"depth":motionVectors?"mv":"color")}");
            s_Folder=Path.Combine(SolarSystemAutomation.LogFolder,"BlurProbe",DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+s_Label);
            Directory.CreateDirectory(s_Folder);
            s_Csv=new StringBuilder("frame,phase,captureFrame,surfaceU,surfaceV,surfaceFront\n");
            s_SurfaceUv.Clear();s_DiskCenter.Clear();s_HasSurface=false;s_MovePng=null;
            s_Phase=Phase.ToBody;s_PhaseStart=Time.realtimeSinceStartupAsDouble;s_CaptureFrame=s_MoveCaptureFrame=s_LastFrame=-1;
            s_Director.GoTo(body);
            EditorApplication.update-=Tick;EditorApplication.update+=Tick;
            return "blur probe started "+s_Label+" folder="+s_Folder;
        }

        private static void SetDebug(bool on){
            var settings=UniversalRenderPipelineDebugDisplaySettings.Instance.renderingSettings;
            settings.fullScreenDebugMode=!on?DebugFullScreenMode.None:s_Depth?DebugFullScreenMode.Depth:DebugFullScreenMode.MotionVector;
            settings.fullScreenDebugModeOutputSizeScreenPercent=100;
        }

        // 表面の点の画面位置(左下原点の UV)。カメラの向きは画面に映す向き(待ちの演出を含む)。
        private static void Record(){
            var camera=s_Director.RenderCamera;var controller=s_Director.CameraController;
            Double3 center=SolarSystemMath.Difference(s_Director.Position(s_Body),controller.Position);
            if(!s_HasSurface){s_Surface=center*(-s_Director.Radius(s_Body)/center.Length);s_HasSurface=true;}
            Double3 d=center+s_Surface;double length=d.Length;
            Vector3 local=Quaternion.Inverse(controller.RenderRotation)*new Vector3((float)(d.X/length),(float)(d.Y/length),(float)(d.Z/length));
            double tanY=Math.Tan(camera.fieldOfView*Math.PI/360),tanX=tanY*camera.aspect;
            var uv=new Vector2((float)(.5+.5*(local.x/local.z)/tanX),(float)(.5+.5*(local.y/local.z)/tanY));
            s_SurfaceUv[Time.frameCount]=uv;
            // 円盤の中心(UV)と画面上の半径(画面の高さに対する割合)。
            Vector3 c=Quaternion.Inverse(controller.RenderRotation)*new Vector3((float)(center.X/center.Length),(float)(center.Y/center.Length),(float)(center.Z/center.Length));
            double angular=Math.Asin(Math.Min(1,s_Director.Radius(s_Body)/center.Length));
            s_DiskCenter[Time.frameCount]=new Vector3((float)(.5+.5*(c.x/c.z)/tanX),(float)(.5+.5*(c.y/c.z)/tanY),(float)(.5*Math.Tan(angular)/tanY));
            s_Csv.Append(FormattableString.Invariant($"{Time.frameCount},{s_Phase},{s_CaptureFrame},{uv.x:R},{uv.y:R},{local.z>0}\n"));
        }

        private static void Tick(){
            try{
                if(!EditorApplication.isPlaying||s_Director==null){Finish("play stopped");return;}
                double now=Time.realtimeSinceStartupAsDouble,t=now-s_PhaseStart;
                bool newFrame=Time.frameCount!=s_LastFrame;s_LastFrame=Time.frameCount;
                switch(s_Phase){
                    case Phase.ToBody:
                        if(t>1&&s_Director.CameraController.CurrentMode==SolarSystemCameraController.Mode.Follow&&s_Director.CameraController.Target==s_Body){
                            // 表面の点を天体に固定して比べるため、計測の間だけ時間を止める(終わったら戻す)。
                            s_PreviousScale=s_Director.Clock.Scale;if(!s_KeepTime)s_Director.Clock.SetScale(0);
                            var stack=UnityEngine.Rendering.VolumeManager.instance.stack;
                            var urp=stack.GetComponent<MotionBlur>();var omni=stack.GetComponent<Omni.Rendering.OmniMotionBlur>();
                            Debug.Log(FormattableString.Invariant($"[BlurProbe] arrived at {s_Body} after {t:F1} s urpBlur={urp?.intensity.value}(active={urp?.IsActive()}) omniBlur={omni?.intensity.value}(active={omni?.IsActive()})"));
                            s_Phase=Phase.Settle;s_PhaseStart=now;SetDebug(s_MotionVectors||s_Depth);
                        }
                        else if(newFrame&&Time.frameCount%120==0){
                            // 移動が止まっていれば、地表が待っている理由を残す。
                            var surface=UnityEngine.Object.FindAnyObjectByType<Omni.SolarSystem.Surface.SolarSurfaceController>();
                            var r=surface!=null?surface.Readiness:default;
                            Debug.Log(FormattableString.Invariant($"[BlurProbe] travelling t={t:F0}s status={surface?.MotionStatus} wait={surface?.MotionWaitReason} failure={surface?.MotionFailure} validated={r.Validated} roots={r.RootsReady} drawn={r.Drawn} unavailable={r.Unavailable} pending={r.Pending} dropped={r.Dropped} describeFailed={r.DescribeFailed} selectFrame={surface?.Terrain?.LastSelectFrame} frame={Time.frameCount} terrainActive={surface?.Terrain?.isActiveAndEnabled} surfaceFailure={surface?.Failure}"));
                        }
                        if(t>300)throw new TimeoutException("移動が終わりません: mode="+s_Director.CameraController.CurrentMode+" target="+s_Director.CameraController.Target);
                        break;
                    case Phase.Settle:
                        if(t>2){s_Phase=Phase.Move;s_PhaseStart=now;s_CaptureFrame=-1;}
                        break;
                    case Phase.Move:
                        s_Director.InjectInput(s_Look?new SolarSystemInputSnapshot{LookDelta=s_Delta}:new SolarSystemInputSnapshot{OrbitDelta=s_Delta});
                        if(newFrame)Record();
                        if(s_CaptureFrame<0&&t>1){s_MovePng=Path.Combine(s_Folder,s_Label+"-move.png");ScreenCapture.CaptureScreenshot(s_MovePng);s_CaptureFrame=s_MoveCaptureFrame=Time.frameCount;}
                        if(t>1.5){s_Phase=Phase.Still;s_PhaseStart=now;s_CaptureFrame=-1;}
                        break;
                    case Phase.Still:
                        if(newFrame)Record();
                        if(s_CaptureFrame<0&&t>1){ScreenCapture.CaptureScreenshot(Path.Combine(s_Folder,s_Label+"-still.png"));s_CaptureFrame=Time.frameCount;}
                        if(t>1.5)Finish("done "+Compare()+" folder="+s_Folder);
                        break;
                }
            }catch(Exception error){Debug.LogException(error);Finish("error: "+error.Message);}
        }

        // 撮った Motion Vector 表示の画像から、表面の点の画素に書かれた動きを読み、実際の動き(撮ったフレームと前のフレームの位置の差)と比べる。
        // 表示は URP の DebugFullScreenMode.MotionVector(R,G = 動き(UV/フレーム)を ±0.01 から 0〜1 へ写した値、sRGB で保存)。
        private static string Compare(){
            if(!s_MotionVectors||s_MovePng==null||!File.Exists(s_MovePng))return "surface=(not measured)";
            if(!s_SurfaceUv.TryGetValue(s_MoveCaptureFrame,out Vector2 uv)||!s_SurfaceUv.TryGetValue(s_MoveCaptureFrame-1,out Vector2 previous))return "surface=(no frames)";
            var image=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
            try{
                if(!image.LoadImage(File.ReadAllBytes(s_MovePng)))return "surface=(png unreadable)";
                int x=Mathf.Clamp((int)(uv.x*image.width),0,image.width-1),y=Mathf.Clamp((int)(uv.y*image.height),0,image.height-1);
                Color32 pixel=image.GetPixel(x,y);
                static double Linear(byte c){double s=c/255.0;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);}
                double writtenX=Linear(pixel.r)*.02-.01,writtenY=Linear(pixel.g)*.02-.01;
                double actualX=uv.x-previous.x,actualY=uv.y-previous.y;
                var text=new StringBuilder(FormattableString.Invariant($"surface uv=({uv.x:F3},{uv.y:F3}) actual=({actualX:+0.00000;-0.00000},{actualY:+0.00000;-0.00000}) written=({writtenX:+0.00000;-0.00000},{writtenY:+0.00000;-0.00000}) error=({writtenX-actualX:+0.00000;-0.00000},{writtenY-actualY:+0.00000;-0.00000})"));
                // 天体の円盤の縁のすぐ外(上下左右、画面上の半径の1.08倍)の背景の画素に書かれた動き。背景は回転の向きだけに動くはず。
                if(s_DiskCenter.TryGetValue(s_MoveCaptureFrame,out Vector3 disk)){
                    text.Append(FormattableString.Invariant($" disk=({disk.x:F3},{disk.y:F3},r={disk.z:F3})"));
                    foreach(var (name,dx,dy) in new[]{("right",1f,0f),("left",-1f,0f),("up",0f,1f),("down",0f,-1f)}){
                        float aspect=(float)image.width/image.height;
                        float u=disk.x+dx*disk.z*1.08f/aspect,v=disk.y+dy*disk.z*1.08f;
                        if(u<0||u>=1||v<0||v>=1){text.Append(" "+name+"=(off)");continue;}
                        Color32 p=image.GetPixel((int)(u*image.width),(int)(v*image.height));
                        text.Append(FormattableString.Invariant($" {name}=({Linear(p.r)*.02-.01:+0.00000;-0.00000},{Linear(p.g)*.02-.01:+0.00000;-0.00000})"));
                    }
                }
                return text.ToString();
            }finally{UnityEngine.Object.DestroyImmediate(image);}
        }

        private static void Finish(string reason){
            EditorApplication.update-=Tick;
            if(s_Phase!=Phase.Done){
                try{SetDebug(false);}catch(Exception){}
                if(s_Phase!=Phase.ToBody&&s_Director!=null)s_Director.Clock.SetScale(s_PreviousScale);
            }
            if(s_Csv!=null&&s_Folder!=null)File.WriteAllText(Path.Combine(s_Folder,"frames.csv"),s_Csv.ToString(),new UTF8Encoding(false));
            s_Phase=Phase.Done;s_Result=reason;
        }
    }
}
