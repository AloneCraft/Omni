using System;
using System.IO;
using Omni.CosmicScale;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;

namespace Omni.CosmicScale.Development{
    /// <summary>
    /// 開発用: CosmicScale の通し再生を録画します。配布物には含めません（Unity Recorder に依存するため）。
    /// 設定は Recorder ウィンドウの全体設定に頼らずここで組みます: Game View 1920×1080、60 fps 固定、音声あり、Apple ProRes 422 HQ
    /// （Unity Recorder は VP9 を書けないので、劣化の少ない中間ファイルにし、ffmpeg で VP9 + Opus の WebM へ変換する。Docs/Plans/CosmicScaleDesign.md）。
    /// 出力は Recordings/&lt;名前&gt;_ProRes.mov（拡張子は Recorder が付ける）。
    /// 外部からは Temp/CosmicScale/record-request.txt に "start" か "start:&lt;名前&gt;"（既定 CosmicScale）を書くと始まります（Play 中であること）。
    /// 再生位置を最初へ戻して入力を止め、最後まで再生して最初へ戻ったところで録画を止めます（Play の終了は Recorder の設定に従う）。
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
            if(request.StartsWith("start:",StringComparison.Ordinal)){name=request.Substring(6);}
            else if(request!="start"){WriteStatus("error: unknown request "+request);return;}
            try{Start(name);}catch(Exception e){WriteStatus("error: "+e.Message);Debug.LogException(e);}
        }

        private static void Start(string name){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中に要求してください。");}
            s_Director=UnityEngine.Object.FindFirstObjectByType<CosmicScaleDirector>();
            if(s_Director==null||!s_Director.Started){throw new InvalidOperationException("CosmicScale Director が再生されていません。");}
            RecorderControllerSettings settings=CreateSettings(name);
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
            if(wrapped){Finish("done");return;}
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

        /// <summary>録画の設定（Game View 1920×1080、60 fps 固定、音声あり、ProRes 422 HQ、出力 Recordings/&lt;name&gt;_ProRes）。</summary>
        private static RecorderControllerSettings CreateSettings(string name){
            var movie=ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name=name;
            movie.Enabled=true;
            movie.EncoderSettings=new ProResEncoderSettings{Format=ProResEncoderSettings.OutputFormat.ProRes422HQ};
            movie.CaptureAlpha=false;
            movie.CaptureAudio=true;
            movie.ImageInputSettings=new GameViewInputSettings{OutputWidth=Width,OutputHeight=Height};
            movie.OutputFile=Path.GetFullPath(Path.Combine("Recordings",name+"_ProRes"));
            var settings=ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRatePlayback=FrameRatePlayback.Constant;
            settings.FrameRate=FrameRate;
            settings.CapFrameRate=true;
            settings.ExitPlayMode=false;
            return settings;
        }

        private static void WriteStatus(string text){
            Directory.CreateDirectory(Path.GetDirectoryName(StatusPath));
            File.WriteAllText(StatusPath,text+"\n");
        }
    }
}
