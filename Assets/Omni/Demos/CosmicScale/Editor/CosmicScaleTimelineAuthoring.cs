using System;
using System.Collections.Generic;
using System.Text;
using Omni.Sequencer.Path;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicScale・CosmicEvents・CosmicHierarchy の自動再生の Timeline のアセットを用意し、各 Scene の監督クラスの PlayableDirector へ結ぶ。
    /// <para>
    /// アセットがクリップの並びの正本(標準の Timeline と同じく、クリップを動かす・伸ばすと再生が変わる)。ここはアセットが無いとき、
    /// または読めない(並びが不正)ときだけ、コードの既定の並び(<c>CosmicScaleTimeline.Clips</c> など)から作る。読めるアセットの中身には触らない
    /// (Timeline ウィンドウで直した並びを消さない)。GUID は保つ。Scene の生成(各 SceneBuilder)もこれで結ぶ。
    /// </para>
    /// </summary>
    internal static class CosmicScaleTimelineAuthoring{
        public static readonly string AssetPath=CosmicScaleSceneBuilder.Folder+"/Timeline/CosmicScaleAutoplay.playable";
        public static readonly string EventsAssetPath=CosmicScaleSceneBuilder.Folder+"/Timeline/CosmicEventsAutoplay.playable";
        public static readonly string HierarchyAssetPath=CosmicScaleSceneBuilder.Folder+"/Timeline/CosmicHierarchyAutoplay.playable";

        /// <summary>CosmicScale のアセットを用意し、監督クラスへ結ぶ(Scene の保存は呼び出し側)。</summary>
        public static TimelineAsset BindScale(CosmicScaleDirector owner){
            var asset=EnsureAsset(AssetPath,"CosmicScaleAutoplay","CosmicScale",CosmicScaleTimeline.Clips,CosmicScaleTimeline.TryUse);
            Bind(owner,asset);owner.AutoplayTimeline=asset;EditorUtility.SetDirty(owner);
            return asset;
        }
        public static TimelineAsset BindEvents(CosmicEventsDirector owner){
            var asset=EnsureAsset(EventsAssetPath,"CosmicEventsAutoplay","CosmicEvents",CosmicEventsTimeline.Clips,CosmicEventsTimeline.TryUse);
            Bind(owner,asset);owner.AutoplayTimeline=asset;EditorUtility.SetDirty(owner);
            return asset;
        }
        public static TimelineAsset BindHierarchy(CosmicHierarchyDirector owner){
            var asset=EnsureAsset(HierarchyAssetPath,"CosmicHierarchyAutoplay","CosmicHierarchy",CosmicHierarchyTimeline.Clips,CosmicHierarchyTimeline.TryUse);
            Bind(owner,asset);owner.AutoplayTimeline=asset;EditorUtility.SetDirty(owner);
            return asset;
        }

        /// <summary>
        /// 3 つの Scene を順に開き(開いていなければ追加で開いて、終わったら閉じる)、アセットを用意して結び、保存する。未保存の変更がある Scene は触らずに止める。
        /// </summary>
        public static string Build(){
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode で実行してください。");
            var report=new StringBuilder();
            report.AppendLine(InScene(CosmicScaleSceneBuilder.ScenePath,scene=>Describe(BindScale(Find<CosmicScaleDirector>(scene)))));
            report.AppendLine(InScene(CosmicEventsSceneBuilder.ScenePath,scene=>Describe(BindEvents(Find<CosmicEventsDirector>(scene)))));
            report.Append(InScene(CosmicHierarchySceneBuilder.ScenePath,scene=>Describe(BindHierarchy(Find<CosmicHierarchyDirector>(scene)))));
            return report.ToString();
        }

        /// <summary>
        /// Edit Mode で、開いている Scene の自動再生の PlayableDirector を指定の時刻で評価し(Timeline ウィンドウのスクラブと同じ)、監督クラスが受け取った位置を返す。
        /// </summary>
        public static string Scrub(double seconds){
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode で実行してください。");
            var report=new StringBuilder();
            foreach(var director in UnityEngine.Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Exclude)){
                if(director.playableAsset==null)continue;
                director.time=seconds;director.Evaluate();
                report.AppendLine(FormattableString.Invariant($"scrub {director.name} seconds={seconds:F2} {Position(director)}"));
            }
            if(report.Length==0)throw new InvalidOperationException("Timeline を設定した監督クラスが見つかりません(build-autoplay-timeline を先に実行)。");
            return report.ToString().TrimEnd();
        }

        /// <summary>
        /// Edit Mode のプレビューを終える(Timeline ウィンドウでプレビューを止めたときと同じく、Stop の後に ProcessPendingGraphChanges でグラフを壊す)。監督クラスは位置をスクラブの前へ戻す。
        /// </summary>
        public static string EndScrub(){
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Edit Mode で実行してください。");
            var report=new StringBuilder();
            foreach(var director in UnityEngine.Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Exclude)){
                if(director.playableAsset==null||!director.playableGraph.IsValid())continue;
                // Timeline ウィンドウ(WindowState.Stop)と同じ。ProcessPendingGraphChanges は Timeline の Editor だけに公開されているので、リフレクションで呼ぶ。
                director.Stop();typeof(PlayableDirector).GetMethod("ProcessPendingGraphChanges",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)?.Invoke(director,null);
                report.AppendLine(FormattableString.Invariant($"preview ended {director.name} {Position(director)}"));
            }
            return report.Length==0?"no preview":report.ToString().TrimEnd();
        }

        private static string Position(PlayableDirector director){
            if(director.TryGetComponent(out CosmicScaleDirector scale))return FormattableString.Invariant($"u={scale.U:F4} script={CosmicScaleTimeline.UAtSeconds(director.time):F4}");
            if(director.TryGetComponent(out CosmicEventsDirector events))return FormattableString.Invariant($"position={events.Position:F4} script={CosmicEventsTimeline.PositionAtSeconds(director.time):F4}");
            if(director.TryGetComponent(out CosmicHierarchyDirector hierarchy)){
                var phase=CosmicHierarchyTimeline.Evaluate(director.time,out double u,out _,out _);
                return FormattableString.Invariant($"u={hierarchy.U:F4} script={phase}:{u:F4}");
            }
            return "(no director)";
        }

        private static TimelineAsset EnsureAsset(string path,string name,string trackName,Func<List<LogicalTimelineClipSpec>> defaults,CosmicTimelineAsset.LayoutUser use){
            var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
            if(asset!=null&&LogicalTimelineDriver.TryReadClips(asset,out var saved,out _)&&use(saved,out _)){return asset;}
            if(asset==null){
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                asset=ScriptableObject.CreateInstance<TimelineAsset>();asset.name=name;
                AssetDatabase.CreateAsset(asset,path);
            }else{
                foreach(var track in asset.GetRootTracks())asset.DeleteTrack(track);
            }
            LogicalTimelineDriver.AddClips(asset,defaults(),trackName);
            EditorUtility.SetDirty(asset);AssetDatabase.SaveAssets();
            Omni.Editor.ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(asset);
            if(!LogicalTimelineDriver.TryReadClips(asset,out var clips,out string error)||!use(clips,out error)){throw new InvalidOperationException("The saved autoplay timeline is invalid: "+path+": "+error);}
            return asset;
        }

        /// <summary>監督クラスと同じ GameObject の PlayableDirector(Scene に保存する)。手動更新(時刻は監督クラスの時計が進める)、起動時に自分では再生しない。</summary>
        private static void Bind(MonoBehaviour owner,TimelineAsset asset){
            if(!owner.TryGetComponent(out PlayableDirector director)||(director.hideFlags&HideFlags.DontSave)!=0){
                if(director!=null)UnityEngine.Object.DestroyImmediate(director);
                director=Undo.AddComponent<PlayableDirector>(owner.gameObject);
            }
            director.playOnAwake=false;director.timeUpdateMode=DirectorUpdateMode.Manual;director.extrapolationMode=DirectorWrapMode.None;
            director.playableAsset=asset;
            foreach(var track in asset.GetOutputTracks()){if(track is LogicalTimelineTrack){director.SetGenericBinding(track,owner);}}
            EditorUtility.SetDirty(director);
        }

        private static string Describe(TimelineAsset asset){
            LogicalTimelineDriver.TryReadClips(asset,out var clips,out _);
            double end=0;foreach(var clip in clips)end=Math.Max(end,clip.Start+clip.Duration);
            return FormattableString.Invariant($"{AssetDatabase.GetAssetPath(asset)} clips={clips.Count} duration={end:F1}s");
        }

        private static T Find<T>(Scene scene) where T:MonoBehaviour{
            foreach(var root in scene.GetRootGameObjects()){var found=root.GetComponentInChildren<T>(true);if(found!=null)return found;}
            throw new InvalidOperationException(typeof(T).Name+" が見つかりません: "+scene.path);
        }

        private static string InScene(string path,Func<Scene,string> action){
            Scene scene=SceneManager.GetSceneByPath(path);
            bool opened=false;
            if(!scene.IsValid()||!scene.isLoaded){scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);opened=true;}
            try{
                if(scene.isDirty&&!opened)throw new InvalidOperationException("未保存の変更があります。保存または破棄してから実行してください: "+path);
                string result=action(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene の保存に失敗しました: "+path);
                return path+": "+result;
            }finally{
                if(opened)EditorSceneManager.CloseScene(scene,true);
            }
        }
    }
}
