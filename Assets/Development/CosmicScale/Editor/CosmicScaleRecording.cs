using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Omni.CosmicScale;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;

namespace Omni.CosmicScale.Development{
    /// <summary>
    /// 開発用: CosmicScale の通し再生を録画します。配布物には含めません（Unity Recorder に依存するため）。
    /// 設定は Recorder ウィンドウの全体設定に頼らずここで組みます: Game View 1920×1080、60 fps 固定、音声あり。
    /// エンコーダーは、Recorder の FFmpeg エンコーダーのサンプル（Assets/Samples/Recorder、git 管理外）があれば H.265 HEVC NVIDIA
    /// （2026-10-06 のユーザーの指定。出力は Recordings/&lt;名前&gt;.mp4、ffmpeg は <see cref="FFmpegPath"/>）、無ければ Apple ProRes 422 HQ
    /// （劣化の少ない中間ファイル。Recordings/&lt;名前&gt;_ProRes.mov）。どちらも ffmpeg で VP9 + Opus の WebM へ変換できます（Docs/Plans/CosmicScaleDesign.md）。
    /// サンプルの型はリフレクションで使います（サンプルが無い環境でもコンパイルできるように）。
    /// 外部からは Temp/CosmicScale/record-request.txt に "start" か "start:&lt;名前&gt;"（既定 CosmicScale）を書くと始まります（Play 中であること）。
    /// 再生位置を最初へ戻して入力を止め、最後まで再生して最初へ戻ったところで録画を止め、Play を終えます（ユーザーの Recorder の設定「Exit Play Mode」に合わせる）。
    /// 結果は Temp/CosmicScale/record-status.txt に書きます。
    /// 録画の間は描画を録画の品質（<see cref="CosmicRenderQuality"/>、体積の歩数 2 倍）にし、終わったら実時間の品質へ戻します。
    /// </summary>
    [InitializeOnLoad]
    internal static class CosmicScaleRecording{
        private const string RequestPath="Temp/CosmicScale/record-request.txt";
        private const string StatusPath="Temp/CosmicScale/record-status.txt";
        /// <summary>録画の打ち切り（実時間の秒）。1 フレームずつ書き出すので、通し再生（約 10 分）より長くかかる。</summary>
        private const double MaxRecordingSeconds=3*3600;
        public const int Width=1920,Height=1080;
        /// <summary>FFmpeg エンコーダーのサンプルが呼ぶ ffmpeg の実行ファイル（2026-10-06 のユーザーの環境）。</summary>
        public const string FFmpegPath=@"G:\Application\Movie\2026-10-05 1307\bin\ffmpeg.exe";
        public const float FrameRate=60;
        private static RecorderController s_Controller;
        private static CosmicScaleDirector s_Director;
        private static double s_LastU;
        private static bool s_PassedMiddle;
        private static double s_StartedAt;

        static CosmicScaleRecording(){EditorApplication.update+=Poll;}

        private static void Poll(){
            if(s_Controller!=null){Track();return;}
            if(!File.Exists(RequestPath)){return;}
            string request=File.ReadAllText(RequestPath).Trim();
            File.Delete(RequestPath);
            string name="CosmicScale";
            bool raw=false;
            if(request.StartsWith("start:",StringComparison.Ordinal)){
                name=request.Substring(6);
                // "start:<名前>:raw" は ProRes 422 HQ の中間ファイルで録る（Tools/Convert-OmniVideoToH266.ps1 で H.266 へ圧縮する）。
                if(name.EndsWith(":raw",StringComparison.Ordinal)){raw=true;name=name.Substring(0,name.Length-4);}
            }
            else if(request!="start"){WriteStatus("error: unknown request "+request);return;}
            try{Start(name,raw);}catch(Exception e){WriteStatus("error: "+e.Message);Debug.LogException(e);}
        }

        private static void Start(string name,bool raw){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中に要求してください。");}
            s_Director=UnityEngine.Object.FindFirstObjectByType<CosmicScaleDirector>();
            if(s_Director==null||!s_Director.Started){throw new InvalidOperationException("CosmicScale Director が再生されていません。");}
            RecorderControllerSettings settings=CreateSettings(name,raw);
            s_Director.InputSuppressed=true;
            s_Director.Restart();
            s_LastU=0;s_PassedMiddle=false;s_StartedAt=EditorApplication.timeSinceStartup;
            CosmicRenderQuality.SetRecording(true);
            s_Controller=new RecorderController(settings);
            s_Controller.PrepareRecording();
            if(!s_Controller.StartRecording()){s_Controller=null;CosmicRenderQuality.SetRecording(false);throw new InvalidOperationException("録画を開始できませんでした。");}
            WriteStatus("recording");
        }

        private static void Track(){
            if(!EditorApplication.isPlaying||s_Director==null){Finish("stopped (play mode ended)");return;}
            double u=s_Director.U;
            if(u>CosmicShot.MaxU*0.5){s_PassedMiddle=true;}
            bool wrapped=s_PassedMiddle&&u<s_LastU-1.0;
            s_LastU=u;
            if(wrapped){
                Finish("done");
                // 設定の ExitPlayMode だけでは、こちらから止めた録画の後に Play が終わらなかった（2026-10-06）ので、明示的に終えます。
                EditorApplication.ExitPlaymode();
                return;
            }
            if(EditorApplication.timeSinceStartup-s_StartedAt>MaxRecordingSeconds){Finish("stopped (time limit)");}
        }

        private static void Finish(string state){
            RecorderController controller=s_Controller;s_Controller=null;
            try{if(controller!=null&&controller.IsRecording()){controller.StopRecording();}}catch(Exception e){Debug.LogException(e);}
            CosmicRenderQuality.SetRecording(false);
            if(s_Director!=null){s_Director.InputSuppressed=false;}
            s_Director=null;
            WriteStatus(state+" elapsed="+(EditorApplication.timeSinceStartup-s_StartedAt).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"s");
        }

        /// <summary>
        /// FFmpeg エンコーダーのサンプルの設定（H.265 HEVC NVIDIA）。サンプルか ffmpeg が無ければ null。
        /// </summary>
        private static IEncoderSettings CreateFFmpegHevc(){
            Type type=TypeCache.GetTypesDerivedFrom<IEncoderSettings>().FirstOrDefault(t=>t.FullName=="UnityEditor.Recorder.Examples.FFmpegEncoderSettings");
            if(type==null||!File.Exists(FFmpegPath)){return null;}
            object settings=Activator.CreateInstance(type);
            FieldInfo path=type.GetField("ffmpegPath",BindingFlags.Instance|BindingFlags.NonPublic);
            PropertyInfo format=type.GetProperty("Format");
            Type formats=type.GetNestedType("OutputFormat");
            if(path==null||format==null||formats==null){return null;}
            path.SetValue(settings,FFmpegPath);
            format.SetValue(settings,Enum.Parse(formats,"HevcNvidia"));
            return (IEncoderSettings)settings;
        }

        /// <summary>録画の設定（Game View 1920×1080、60 fps 固定、音声あり。H.265 HEVC NVIDIA の Recordings/&lt;name&gt;.mp4、または ProRes 422 HQ の Recordings/&lt;name&gt;_ProRes.mov）。</summary>
        private static RecorderControllerSettings CreateSettings(string name,bool raw){
            var movie=ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name=name;
            movie.Enabled=true;
            IEncoderSettings hevc=raw?null:CreateFFmpegHevc();
            movie.EncoderSettings=hevc??new ProResEncoderSettings{Format=ProResEncoderSettings.OutputFormat.ProRes422HQ};
            movie.CaptureAlpha=false;
            movie.CaptureAudio=true;
            movie.ImageInputSettings=new GameViewInputSettings{OutputWidth=Width,OutputHeight=Height};
            movie.OutputFile=Path.GetFullPath(Path.Combine("Recordings",hevc!=null?name:name+"_ProRes"));
            var settings=ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRatePlayback=FrameRatePlayback.Constant;
            settings.FrameRate=FrameRate;
            settings.CapFrameRate=true;
            // ユーザーの Recorder の設定「Exit Play Mode」に合わせます（こちらから止めたときは、Track が Play を終える）。
            settings.ExitPlayMode=true;
            return settings;
        }

        private static void WriteStatus(string text){
            Directory.CreateDirectory(Path.GetDirectoryName(StatusPath));
            File.WriteAllText(StatusPath,text+"\n");
        }
    }
}
