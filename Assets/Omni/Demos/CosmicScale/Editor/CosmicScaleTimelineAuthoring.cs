using System;
using Omni.Sequencer.Path;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicScale の自動再生の Timeline を、デザイン時のアセットとして保存し、Scene の PlayableDirector へ設定する(Timeline の設定の見本)。
    /// 中身は台本(<see cref="CosmicScaleTimeline.Clips"/>)と同じ並び: 始めの静止 → 各段 → 終わりの静止。
    /// Play 前に Timeline ウィンドウで開くとクリップの並びが見え、スクラブするとカメラと球がその時刻へ動く。
    /// 時刻の正本は台本なので、台本を変えたらこれを作り直す(食い違うと Play 中は実行時に組んだ Timeline を使い、警告を出す)。
    /// </summary>
    internal static class CosmicScaleTimelineAuthoring{
        public static readonly string AssetPath=CosmicScaleSceneBuilder.Folder+"/Timeline/CosmicScaleAutoplay.playable";

        /// <summary>
        /// Edit Mode で Scene の PlayableDirector を指定の時刻で評価し(Timeline ウィンドウのスクラブと同じ)、監督クラスが受け取った u を返す。
        /// 台本の式(<see cref="CosmicScaleTimeline.UAtSeconds"/>)の値も並べる。
        /// </summary>
        public static string Scrub(double seconds){
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode で実行してください。");
            var owner=UnityEngine.Object.FindAnyObjectByType<CosmicScaleDirector>();
            if(owner==null||!owner.TryGetComponent(out PlayableDirector director)||director.playableAsset==null)throw new InvalidOperationException("Timeline を設定した CosmicScaleDirector が見つかりません(build-autoplay-timeline を先に実行)。");
            director.time=seconds;director.Evaluate();
            return FormattableString.Invariant($"scrub seconds={seconds:F2} u={owner.U:F4} script={CosmicScaleTimeline.UAtSeconds(seconds):F4}");
        }

        public static string Build(){
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode で実行してください。");
            Scene scene=SceneManager.GetSceneByPath(CosmicScaleSceneBuilder.ScenePath);
            if(!scene.IsValid()||!scene.isLoaded)throw new InvalidOperationException("CosmicScale の Scene を開いてください: "+CosmicScaleSceneBuilder.ScenePath);
            CosmicScaleDirector owner=null;
            foreach(var root in scene.GetRootGameObjects()){owner=root.GetComponentInChildren<CosmicScaleDirector>(true);if(owner!=null)break;}
            if(owner==null)throw new InvalidOperationException("CosmicScaleDirector が見つかりません。");

            // 作り直す(古いトラック・クリップを残さない)。GUID を保つため、アセットがあれば中身だけ入れ替える。
            var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(AssetPath);
            if(asset==null){
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(AssetPath));
                asset=ScriptableObject.CreateInstance<TimelineAsset>();asset.name="CosmicScaleAutoplay";
                AssetDatabase.CreateAsset(asset,AssetPath);
            }else{
                foreach(var track in asset.GetRootTracks())asset.DeleteTrack(track);
            }
            var clips=CosmicScaleTimeline.Clips();
            var logical=LogicalTimelineDriver.AddClips(asset,clips,"CosmicScale");
            EditorUtility.SetDirty(asset);AssetDatabase.SaveAssets();

            // 監督クラスと同じ GameObject の PlayableDirector。手動更新(時刻は監督クラスの時計が進める)、起動時に自分では再生しない。
            if(!owner.TryGetComponent(out PlayableDirector director)||(director.hideFlags&HideFlags.DontSave)!=0){
                if(director!=null)UnityEngine.Object.DestroyImmediate(director);
                director=Undo.AddComponent<PlayableDirector>(owner.gameObject);
            }
            director.playOnAwake=false;director.timeUpdateMode=DirectorUpdateMode.Manual;director.extrapolationMode=DirectorWrapMode.None;
            director.playableAsset=asset;
            director.SetGenericBinding(logical,owner);
            owner.AutoplayTimeline=asset;
            EditorUtility.SetDirty(director);EditorUtility.SetDirty(owner);
            EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);

            if(!LogicalTimelineDriver.Matches(asset,clips,out string difference))throw new InvalidOperationException("保存した Timeline が台本と一致しません: "+difference);
            return FormattableString.Invariant($"autoplay timeline saved: {AssetPath} clips={clips.Count} duration={CosmicScaleTimeline.Duration:F1}s bound to {owner.name}");
        }
    }
}
