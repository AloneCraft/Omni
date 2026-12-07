using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// Play 中に Scene View を動かしたときの 1 フレームの時間を測る(Scene View が要るので、-batchmode では使えない。画面付きの Editor で実行する)。
    /// 元の比較デモは、手動分割の 10,000 枚の Renderer のせいで、Scene View を動かすと 1 フレーム 約 105 ms(止めると約 10 ms)かかった。その回帰の確認用。
    /// 実行: -force-d3d12 -executeMethod VirtualGeometry.Omni.Editor.ScaleComparisonSceneViewProbe.Run(終わると Editor を終了する)
    /// 結果は TestResults/VirtualGeometry/SceneViewProbe/Report.txt。
    /// </summary>
    public static class ScaleComparisonSceneViewProbe{
        private const string Results="TestResults/VirtualGeometry/SceneViewProbe";
        private const string RequestedKey="ScaleComparisonSceneViewProbe.Requested";
        private const int WarmFrames=150;
        private const int MeasureFrames=240;
        private const double Timeout=900;

        private static IEnumerator steps;
        private static double started;
        private static double last;
        private static double deltaSeconds;
        private static bool begun;
        private static readonly List<string> report=new List<string>();

        public static void Run(){
            SessionState.SetBool(RequestedKey,true);
            ScaleComparisonBatch.WhenSettled(Begin);
        }

        [InitializeOnLoadMethod]
        private static void Resume(){
            if(SessionState.GetBool(RequestedKey,false)){ScaleComparisonBatch.WhenSettled(Begin);}
        }

        private static void Begin(){
            if(begun){return;}
            begun=true;
            report.Clear();started=EditorApplication.timeSinceStartup;last=started;
            Directory.CreateDirectory(Results);
            try{
                ScaleComparisonPipeline.Ensure();
                EditorSceneManager.OpenScene(ScaleComparisonSceneBuilder.ScenePath,OpenSceneMode.Single);
                steps=Steps();
                EditorApplication.update+=Tick;
                EditorApplication.EnterPlaymode();
            }catch(Exception error){
                Finish(error);
            }
        }

        private static void Tick(){
            try{
                double now=EditorApplication.timeSinceStartup;
                deltaSeconds=now-last;last=now;
                if(now-started>Timeout){throw new TimeoutException("Scene View probe timeout.");}
                if(!EditorApplication.isPlaying){return;}
                if(!steps.MoveNext()){Finish(null);}
            }catch(Exception error){
                Finish(error);
            }
        }

        private static SceneView EnsureSceneView(){
            SceneView view=SceneView.lastActiveSceneView;
            if(view==null){view=EditorWindow.GetWindow<SceneView>();}
            view.Show();view.Focus();
            // 面の上、斜めから見下ろす(Omni の Scene View の視点は、Logical の位置から作られる)。
            view.LookAt(Vector3.zero,Quaternion.Euler(30f,0f,0f),50f,false,true);
            return view;
        }

        private static IEnumerator Steps(){
            ScaleComparisonDemo demo=null;
            int waited=0;
            while(demo==null||!demo.IsInitialized){
                demo=UnityEngine.Object.FindAnyObjectByType<ScaleComparisonDemo>();
                if(waited++>900){throw new TimeoutException("ScaleComparisonDemo が初期化されません。");}
                yield return null;
            }
            SceneView view=EnsureSceneView();
            var windows=new List<string>();
            foreach(EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>()){windows.Add(window.GetType().Name);}
            report.Add("Scene View size="+view.position.size+" windows="+string.Join(",",windows));
            // 1) Scene View を止めたまま。2) Scene View を毎フレーム回す。
            IEnumerator still=Measure("Scene View 静止",view,false);
            while(still.MoveNext()){yield return null;}
            IEnumerator moving=Measure("Scene View 回転",view,true);
            while(moving.MoveNext()){yield return null;}
        }

        // WarmFrames は捨て、続く MeasureFrames の 1 フレームの時間(Editor の更新の間隔)を平均して report に足す。
        private static IEnumerator Measure(string name,SceneView view,bool rotate){
            int frame=0;
            for(int i=0;i<WarmFrames;i++){Step(view,rotate,frame++);yield return null;}
            double sum=0;double max=0;
            for(int i=0;i<MeasureFrames;i++){
                Step(view,rotate,frame++);
                yield return null;
                sum+=deltaSeconds;if(deltaSeconds>max){max=deltaSeconds;}
            }
            double average=sum/MeasureFrames;
            report.Add(name+": 平均 "+(average*1000).ToString("F1",CultureInfo.InvariantCulture)+" ms("+(1/average).ToString("F1",CultureInfo.InvariantCulture)+" fps)、最大 "+(max*1000).ToString("F0",CultureInfo.InvariantCulture)+" ms、"+MeasureFrames+" フレーム");
        }

        private static void Step(SceneView view,bool rotate,int frame){
            if(rotate){view.rotation=Quaternion.Euler(30f,frame%360,0f);}
            view.Repaint();
        }

        private static void Finish(Exception error){
            EditorApplication.update-=Tick;
            SessionState.EraseBool(RequestedKey);
            if(error!=null){report.Add("FAILED "+error);}
            report.Add("UTC="+DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture)+" Unity="+Application.unityVersion+" GPU="+SystemInfo.graphicsDeviceName+" API="+SystemInfo.graphicsDeviceType);
            Directory.CreateDirectory(Results);
            File.WriteAllLines(Results+"/Report.txt",report);
            EditorApplication.Exit(error==null?0:1);
        }
    }
}
