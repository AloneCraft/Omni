using System;
using System.IO;
using Omni.CosmicScale;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEngine;

namespace Omni.CosmicScale.Development{
    /// <summary>
    /// 開発用: CosmicScale の通し再生を、Recorder ウィンドウの全体設定（Library/Recorder/recorder.pref の RecorderControllerSettings）の
    /// まま録画します。配布物には含めません（Unity Recorder に依存するため）。
    /// 外部からは Temp/CosmicScale/record-request.txt に "start" を書くと始まります（Play 中であること）。
    /// 再生位置を最初へ戻して入力を止め、最後まで再生して最初へ戻ったところで録画を止めます（Play の終了は Recorder の設定に従う）。
    /// 結果は Temp/CosmicScale/record-status.txt に書きます。
    /// </summary>
    [InitializeOnLoad]
    internal static class CosmicScaleRecording{
        private const string RequestPath="Temp/CosmicScale/record-request.txt";
        private const string StatusPath="Temp/CosmicScale/record-status.txt";
        private const double MaxRecordingSeconds=600;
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
            if(request!="start"){WriteStatus("error: unknown request "+request);return;}
            try{Start();}catch(Exception e){WriteStatus("error: "+e.Message);Debug.LogException(e);}
        }

        private static void Start(){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中に要求してください。");}
            s_Director=UnityEngine.Object.FindFirstObjectByType<CosmicScaleDirector>();
            if(s_Director==null||!s_Director.Started){throw new InvalidOperationException("CosmicScale Director が再生されていません。");}
            RecorderControllerSettings settings=RecorderControllerSettings.GetGlobalSettings();
            s_Director.InputSuppressed=true;
            s_Director.Restart();
            s_LastU=0;s_PassedMiddle=false;s_StartedAt=EditorApplication.timeSinceStartup;
            s_Controller=new RecorderController(settings);
            s_Controller.PrepareRecording();
            if(!s_Controller.StartRecording()){s_Controller=null;throw new InvalidOperationException("録画を開始できませんでした。");}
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
            if(s_Director!=null){s_Director.InputSuppressed=false;}
            s_Director=null;
            WriteStatus(state+" elapsed="+(EditorApplication.timeSinceStartup-s_StartedAt).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"s");
            if(EditorApplication.isPlaying&&RecorderControllerSettings.GetGlobalSettings().ExitPlayMode){EditorApplication.isPlaying=false;}
        }

        private static void WriteStatus(string text){
            Directory.CreateDirectory(Path.GetDirectoryName(StatusPath));
            File.WriteAllText(StatusPath,text+"\n");
        }
    }
}
