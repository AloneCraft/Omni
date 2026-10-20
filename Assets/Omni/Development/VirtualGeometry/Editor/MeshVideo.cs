using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;
using VirtualGeometry.Omni;
using VirtualizedGeometry;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// 計測台(<see cref="MeshBench"/>)の物体を、決まったカメラの経路で動かしながら録画する(階層選択の方式を、動画で見比べるため)。
    /// 経路(24 秒、60 fps): ① 3.2 → 1.2 に近づく(7 秒) ② 表面すれすれで周回(6 秒) ③ LOD の境目で距離を細かく揺らす(6 秒) ④ 3.2 まで離れる(5 秒)。
    /// カメラの位置は、フレーム番号だけで決める(録画は 60 fps の固定刻みなので、方式が違っても同じ経路になる)。
    /// 録画の前に、同じ経路を速く 1 周して page を常駐させる(streaming の読み込みの待ちが、動画に写らないように)。
    /// 出力は Recordings/&lt;名前&gt;(エンコーダーのサンプルが無いので ProRes 422 HQ。1920×1080)。
    /// </summary>
    internal static class MeshVideo{
        public const float FrameRate=60f;
        public const int Width=1920,Height=1080;
        private const float Seconds=24f;
        private const float MinimumDistance=1.35f,MaximumDistance=3.2f,WobbleCenter=1.9f,WobbleAmplitude=0.1f;

        public static string Label(string name){
            string suffix=name.Contains("-lodcolor")?"  [colour = LOD level]":"";
            if(name.Contains("-chain")){return "A: chain per level, hysteresis 10%"+suffix;}
            if(name.Contains("-nohyst")){return "chain per level, hysteresis 0"+suffix;}
            if(name.Contains("-indep")&&!name.Contains("-indeph")){return "B: independent per-group test, no hysteresis"+suffix;}
            return "B+H: independent per-group test, hysteresis 10%"+suffix;
        }

        /// <summary>経路上の、フレーム f(録画の 0 から)のカメラの位置と向き。物体は原点。</summary>
        public static void Pose(int frame,out Vector3 position,out Quaternion rotation,out float distance){
            float t=frame/FrameRate;
            float yaw=0f,pitch=0f;
            if(t<7f){
                float u=Smoother(t/7f);
                distance=Mathf.Exp(Mathf.Lerp(Mathf.Log(MaximumDistance),Mathf.Log(MinimumDistance),u));
            }else if(t<13f){
                float u=Smoother((t-7f)/6f);
                distance=MinimumDistance;yaw=Mathf.Lerp(0f,160f,u);pitch=Mathf.Lerp(0f,18f,Mathf.Sin(u*Mathf.PI));
            }else if(t<19f){
                float s=t-13f;
                distance=WobbleCenter+WobbleAmplitude*Mathf.Sin(2f*Mathf.PI*1.0f*s);yaw=160f;pitch=8f;
            }else{
                float u=Smoother((t-19f)/5f);
                distance=Mathf.Lerp(WobbleCenter,MaximumDistance,u);yaw=Mathf.Lerp(160f,200f,u);pitch=Mathf.Lerp(8f,0f,u);
            }
            Quaternion orientation=Quaternion.Euler(pitch,yaw,0f);
            position=orientation*new Vector3(0f,0f,-distance);
            rotation=Quaternion.LookRotation(-position,Vector3.up);
        }

        private static float Smoother(float x){x=Mathf.Clamp01(x);return x*x*x*(x*(x*6f-15f)+10f);}

        /// <summary>経路を録画する(Play 中に、MeshBench の routine から yield return で呼ぶ)。</summary>
        public static IEnumerator Record(string name,Camera camera,VirtualGeometryRenderer renderer,Action<string,string> line){
            if(name.Contains("-lodcolor")&&renderer!=null){renderer.SetDebugView(VirtualGeometryDebugView.LodLevel);}
            var label=camera.gameObject.AddComponent<MeshVideoLabel>();
            label.Text=Label(name);
            int total=Mathf.RoundToInt(Seconds*FrameRate);
            // 1) 速い下見(page を常駐させる)。
            for(int f=0;f<total;f+=4){
                Pose(f,out Vector3 position,out Quaternion rotation,out _);
                camera.transform.SetPositionAndRotation(position,rotation);
                yield return null;
            }
            Pose(0,out Vector3 startPosition,out Quaternion startRotation,out _);
            camera.transform.SetPositionAndRotation(startPosition,startRotation);
            double waitUntil=EditorApplication.timeSinceStartup+60;int quiet=0;
            while(quiet<60&&EditorApplication.timeSinceStartup<waitUntil){
                bool idle=true;
                if(renderer!=null){
                    VirtualGeometryStreamingStatistics streaming=renderer.StreamingStatistics;
                    idle=renderer.IsStreamingRootReady&&(streaming==null||streaming.Queued+streaming.Loading+streaming.Uploading==0);
                }
                quiet=idle?quiet+1:0;
                yield return null;
            }
            line("VIDEO_PREROLL","quietFrames="+quiet);
            // 2) 録画("-lodlog" のときは録画せず、フレームごとの選択 cluster の数を記録する)。
            bool noRecord=name.Contains("-lodlog");
            RecorderController controller=null;string path="";
            if(!noRecord){
                RecorderControllerSettings settings=CreateSettings(name,out path);
                AssetDatabase.DisallowAutoRefresh();
                controller=new RecorderController(settings);
                controller.PrepareRecording();
                if(!controller.StartRecording()){AssetDatabase.AllowAutoRefresh();throw new InvalidOperationException("録画を開始できませんでした。");}
                line("VIDEO_START",path);
            }
            var selectedSeries=new System.Text.StringBuilder("frame,distance,selected,visible,drawnTriangles\n");
            double started=EditorApplication.timeSinceStartup;
            for(int f=0;f<total;f++){
                Pose(f,out Vector3 position,out Quaternion rotation,out float distance);
                camera.transform.SetPositionAndRotation(position,rotation);
                label.Text=Label(name)+"\ndistance "+distance.ToString("0.00")+"   t="+(f/FrameRate).ToString("0.0")+" s";
                if(noRecord&&renderer!=null&&f>0){
                    VirtualGeometryInstanceMetrics metrics=renderer.ReadMetricsForDiagnostics(camera);
                    selectedSeries.Append(f).Append(',').Append(distance.ToString("0.0000",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(metrics.SelectedClusters).Append(',').Append(metrics.VisibleClusters).Append(',').Append(metrics.DrawnTriangles).Append('\n');
                }
                yield return null;
            }
            yield return null;
            if(noRecord){
                string seriesPath=Path.GetFullPath(Path.Combine("Recordings","vgvideo-"+name+".csv"));
                Directory.CreateDirectory(Path.GetDirectoryName(seriesPath));
                File.WriteAllText(seriesPath,selectedSeries.ToString());
                line("LODLOG_FILE",seriesPath);
            }
            if(controller!=null){try{if(controller.IsRecording()){controller.StopRecording();}}finally{AssetDatabase.AllowAutoRefresh();}}
            for(int i=0;i<30;i++){yield return null;}
            line("VIDEO_DONE","frames="+total+" elapsed="+(EditorApplication.timeSinceStartup-started).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"s");
            UnityEngine.Object.Destroy(label);
        }

        /// <summary>H.265 のエンコーダーのサンプルがあればそれ、なければ ProRes 422 HQ。</summary>
        private static RecorderControllerSettings CreateSettings(string name,out string path){
            var movie=ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name=name;movie.Enabled=true;
            IEncoderSettings hevc=CreateFfmpegHevc();
            movie.EncoderSettings=hevc??new ProResEncoderSettings{Format=ProResEncoderSettings.OutputFormat.ProRes422HQ};
            movie.CaptureAlpha=false;movie.CaptureAudio=false;
            movie.ImageInputSettings=new GameViewInputSettings{OutputWidth=Width,OutputHeight=Height};
            path=Path.GetFullPath(Path.Combine("Recordings","vgvideo-"+name));
            movie.OutputFile=path;
            var settings=ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRatePlayback=FrameRatePlayback.Constant;
            settings.FrameRate=FrameRate;
            settings.CapFrameRate=true;
            settings.ExitPlayMode=false;
            return settings;
        }

        private const string FfmpegPath=@"G:\Application\Movie\2026-10-05 1307\bin\ffmpeg.exe";

        private static IEncoderSettings CreateFfmpegHevc(){
            Type type=TypeCache.GetTypesDerivedFrom<IEncoderSettings>().FirstOrDefault(t=>t.FullName=="UnityEditor.Recorder.Examples.FFmpegEncoderSettings");
            if(type==null||!File.Exists(FfmpegPath)){return null;}
            object settings=Activator.CreateInstance(type);
            FieldInfo pathField=type.GetField("ffmpegPath",BindingFlags.Instance|BindingFlags.NonPublic);
            PropertyInfo format=type.GetProperty("Format");
            Type formats=type.GetNestedType("OutputFormat");
            if(pathField==null||format==null||formats==null||!Enum.IsDefined(formats,"HevcNvidia")){return null;}
            pathField.SetValue(settings,FfmpegPath);
            format.SetValue(settings,Enum.Parse(formats,"HevcNvidia"));
            return (IEncoderSettings)settings;
        }
    }
}
