using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Moon.Editor{
    /// <summary>
    /// Moon 専用のファイル要求ブリッジ。Temp/Moon/request.txt を読み、Temp/Moon/response.txt へ結果を書く(Tools/Invoke-Moon.ps1)。
    /// ほかのデモのブリッジとは別のファイルを使い、要求を奪い合わない。共有 Editor で他の作業を止めないよう、Play 中・コンパイル中は待つ。
    /// コマンド: status | update-scenes(Moon に星空・周回の Timeline・HUD の PanelRenderer を当てて保存) | inspect-terrain(地形の部品の今の設定) | revert-moon-scene(Moon の未保存の変更を捨てて開き直す) | timeline-scrub:&lt;秒&gt;(Edit Mode で Timeline を評価)
    /// </summary>
    [InitializeOnLoad]
    public static class MoonAutomation{
        private const string Request="Temp/Moon/request.txt";
        private const string Response="Temp/Moon/response.txt";
        private static double s_Next;

        static MoonAutomation(){EditorApplication.update+=Poll;}

        private static void Poll(){
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text;
            try{text=File.ReadAllText(Request).Trim();File.Delete(Request);}
            catch(IOException){return;}
            try{Write("OK\n"+Execute(text));}
            catch(Exception e){Write("ERROR\n"+e);Debug.LogException(e);}
        }

        private static void Write(string body){
            Directory.CreateDirectory(Path.GetDirectoryName(Response));
            File.WriteAllText(Response,body,new UTF8Encoding(false));
        }

        internal static string Execute(string text){
            if(text=="status"){
                var report=new StringBuilder();
                report.Append("PlayMode=").Append(EditorApplication.isPlaying).Append('\n');
                for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);report.Append("Scene=").Append(scene.path).Append(scene.isDirty?" (dirty)":"").Append('\n');}
                return report.ToString();
            }
            if(text=="update-scenes"){return MoonSceneBuilder.UpdateSavedScenes();}
            if(text=="inspect-terrain"){return InspectTerrain();}
            if(text=="revert-moon-scene"){return RevertMoonScene();}
            // 診断: Edit Mode で周回のカメラを RenderTexture へ描いて Logs/Moon/<名前>.png に保存する(Timeline のスクラブの見た目の確認)。
            if(text=="edit-state"){return EditState();}
            // play-check:<起動の指定> — 開いている Editor で MoonPlayCheck を撮る(Editor を閉じない。終わると Play を止め、出力先に report.txt を書く)。
            // build-scene — Moon.unity を作り直す(月はデモ共通の月の Prefab の写し)。開いていた Scene は作った後に開き直す(共有の Editor の作業を閉じない)。保存していない Scene があれば始めない。
            if(text=="build-scene"){return BuildScene();}
            const string playCheck="play-check:";
            if(text.StartsWith(playCheck,StringComparison.Ordinal)){return MoonPlayCheck.RunInEditor(text.Substring(playCheck.Length));}
            const string capture="edit-capture:";
            if(text.StartsWith(capture,StringComparison.Ordinal)){return EditCapture(text.Substring(capture.Length));}
            const string scrub="timeline-scrub:";
            if(text.StartsWith(scrub,StringComparison.Ordinal)){
                if(!double.TryParse(text.Substring(scrub.Length),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds)){throw new ArgumentException("Bad seconds: "+text);}
                return Scrub(seconds);
            }
            throw new ArgumentException("Unknown Moon command: "+text);
        }

        // 診断: 地形の用意と描画の状態(Edit Mode でも Play でも)。
        private static string BuildScene(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("build-scene needs Edit Mode.");}
            var saved=UnityEditor.SceneManagement.EditorSceneManager.GetSceneManagerSetup();
            foreach(var item in saved){
                if(string.IsNullOrEmpty(item.path)||UnityEngine.SceneManagement.SceneManager.GetSceneByPath(item.path).isDirty){throw new InvalidOperationException("Open scenes must be saved and clean.");}
            }
            try{
                MoonSceneBuilder.Build();
            }finally{
                if(saved.Length>0){UnityEditor.SceneManagement.EditorSceneManager.RestoreSceneManagerSetup(saved);}
            }
            return "built "+MoonSceneBuilder.ScenePath;
        }

        private static string EditState(){
            var report=new StringBuilder();
            var setup=UnityEngine.Object.FindAnyObjectByType<MoonStreamingSetup>();
            if(setup==null){return "no MoonStreamingSetup";}
            report.Append("initialized=").Append(setup.Initialized);
            if(setup.Initialized){
                var stats=setup.Streaming.Host.GetStats();
                var g=setup.Geometry;
                report.Append(" resident=").Append(stats.Resident).Append(" pending=").Append(stats.Pending).Append(" failed=").Append(stats.Failed)
                    .Append(" drawn=").Append(g.LastDrawnCells).Append(" selected=").Append(g.SelectedCount).Append(" notReady=").Append(g.LastNotReadyCells).Append(" generation=").Append(g.PendingGeneration);
            }
            var generic=setup.GetComponent<VirtualizedGeometry.VirtualGeometryGeometryRenderer>();
            if(generic!=null){report.Append(" generic drawn=").Append(generic.DrawnCount).Append(" selected=").Append(generic.SelectedCount).Append(" error=").Append(generic.DrawError??"-");}
            report.Append(" frame=").Append(Time.frameCount).Append(" rendered=").Append(Time.renderedFrameCount);
            return report.ToString();
        }

        private static string EditCapture(string name){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("edit-capture is for Edit Mode.");}
            var tour=UnityEngine.Object.FindAnyObjectByType<MoonOrbitTour>();
            if(tour==null||!tour.TryGetComponent(out Camera camera)){throw new InvalidOperationException("No orbit tour camera.");}
            const int width=960,height=540;
            var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
            var image=new Texture2D(width,height,TextureFormat.RGB24,false);
            RenderTexture previousTarget=camera.targetTexture,previousActive=RenderTexture.active;
            try{
                camera.targetTexture=target;camera.Render();
                RenderTexture.active=target;image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
            }finally{camera.targetTexture=previousTarget;RenderTexture.active=previousActive;}
            string path="Logs/Moon/"+name+".png";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path,image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);
            return "captured "+path;
        }

        /// <summary>
        /// 開いている Moon の Scene の未保存の変更を捨て、保存済みの内容で開き直す(利用者が捨ててよいと言ったときだけ使う)。
        /// Moon 以外の Scene に未保存の変更があれば、何もしない。
        /// </summary>
        private static string RevertMoonScene(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Run in Edit Mode.");}
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                if(scene.isDirty&&scene.path!=MoonSceneBuilder.ScenePath){throw new InvalidOperationException("Another scene has unsaved changes: "+scene.path);}
            }
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(MoonSceneBuilder.ScenePath,UnityEditor.SceneManagement.OpenSceneMode.Single);
            return "reverted "+MoonSceneBuilder.ScenePath+"\n";
        }

        /// <summary>開いている Scene の地形の部品の、保存される設定の今の値(未保存の変更を含む)を返す。Scene は変えない。</summary>
        private static string InspectTerrain(){
            var report=new StringBuilder();
            foreach(var source in UnityEngine.Object.FindObjectsByType<VirtualGeometry.World.PlanetLayerSource>(FindObjectsInactive.Include)){
                var so=new SerializedObject(source);
                report.Append(source.gameObject.scene.path).Append(' ').Append(source.name).Append(' ').Append(source.GetType().Name)
                    .Append(" lodBudgetMode=").Append(so.FindProperty("lodBudgetMode")?.intValue)
                    .Append(" lodBudgetSignals=").Append(so.FindProperty("lodBudgetSignals")?.intValue)
                    .Append(" dirty=").Append(EditorUtility.IsDirty(source)).Append('\n');
            }
            return report.Length>0?report.ToString():"no PlanetLayerSource\n";
        }

        /// <summary>
        /// Edit Mode で、開いている Moon の Scene の PlayableDirector を指定の時刻で評価する(Timeline ウィンドウのスクラブと同じ)。
        /// 周回の部品が受け取った区間と、書いた高度・ピッチを返す。Scene は保存しない(評価で動いたカメラは保存しない)。
        /// </summary>
        private static string Scrub(double seconds){
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Run in Edit Mode.");}
            var tour=UnityEngine.Object.FindAnyObjectByType<MoonOrbitTour>();
            if(tour==null||!tour.TryGetComponent(out UnityEngine.Playables.PlayableDirector director)||director.playableAsset==null){throw new InvalidOperationException("No Moon orbit tour with a timeline is open.");}
            director.time=seconds;director.Evaluate();
            return FormattableString.Invariant($"scrub seconds={seconds:F2} phase={tour.PhaseIndex}:{tour.PhaseName} altitude={tour.AltitudeMeters:R} pitch={tour.ViewPitchDegrees:F2}");
        }
    }
}
