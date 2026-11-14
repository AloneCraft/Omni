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
    /// コマンド: status | update-scenes(Moon と Moon2 に星空・周回の Timeline・HUD の PanelRenderer を当てて保存) | inspect-terrain(地形の部品の今の設定) | revert-moon-scene(Moon の未保存の変更を捨てて開き直す) | timeline-scrub:&lt;秒&gt;(Edit Mode で Timeline を評価)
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
            const string scrub="timeline-scrub:";
            if(text.StartsWith(scrub,StringComparison.Ordinal)){
                if(!double.TryParse(text.Substring(scrub.Length),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds)){throw new ArgumentException("Bad seconds: "+text);}
                return Scrub(seconds);
            }
            throw new ArgumentException("Unknown Moon command: "+text);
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
