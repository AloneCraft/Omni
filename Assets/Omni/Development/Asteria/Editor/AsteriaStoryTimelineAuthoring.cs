using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// 物語の Timeline のアセット(<see cref="AssetPath"/>、ショットの並びの正本)を用意し、Asteria.unity の物語の監督クラスへ結ぶ。
    /// アセットが無い・読めないときだけ、既定のショットの表(<see cref="AsteriaStoryTimeline.Defaults"/>)から作る。読めるアセットの中身には触らない
    /// (Timeline ウィンドウで直した並びを消さない)。GUID は保つ。
    /// </summary>
    public static class AsteriaStoryTimelineAuthoring{
        public const string AssetPath=AsteriaSceneBuilder.Folder+"/Timeline/AsteriaStory.playable";

        /// <summary>アセットを用意して監督クラスへ結ぶ(Scene の保存は呼び出し側)。</summary>
        public static TimelineAsset Bind(AsteriaStoryDirector story){
            TimelineAsset asset=EnsureAsset();
            if(!story.TryGetComponent(out PlayableDirector director)){director=Undo.AddComponent<PlayableDirector>(story.gameObject);}
            // 時刻は語りの時計が持つ。PlayableDirector はクリップの並びを Timeline ウィンドウで見て直すためのもので、自分では再生しない。
            director.playOnAwake=false;director.timeUpdateMode=DirectorUpdateMode.Manual;director.extrapolationMode=DirectorWrapMode.None;
            director.playableAsset=asset;
            foreach(TrackAsset track in asset.GetOutputTracks()){if(track is AsteriaStoryShotTrack){director.SetGenericBinding(track,story);}}
            story.StoryTimeline=asset;
            EditorUtility.SetDirty(director);EditorUtility.SetDirty(story);
            return asset;
        }

        public static TimelineAsset EnsureAsset(){
            var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(AssetPath);
            if(asset!=null&&AsteriaStoryShotTrack.TryRead(asset,out _,out _)){return asset;}
            if(asset==null){
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(AssetPath));
                asset=ScriptableObject.CreateInstance<TimelineAsset>();asset.name="AsteriaStory";
                AssetDatabase.CreateAsset(asset,AssetPath);
            }else{
                foreach(TrackAsset root in asset.GetRootTracks()){asset.DeleteTrack(root);}
            }
            var shots=asset.CreateTrack<AsteriaStoryShotTrack>(null,"Story shots");
            foreach(AsteriaStoryShot shot in AsteriaStoryTimeline.Defaults()){
                TimelineClip clip=shots.CreateClip<AsteriaStoryShotClip>();
                clip.start=shot.Start;clip.duration=shot.Length;clip.displayName=shot.Name;
                ((AsteriaStoryShotClip)clip.asset).Shot=shot.Clone();
            }
            EditorUtility.SetDirty(asset);AssetDatabase.SaveAssets();
            Omni.Editor.ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(asset);
            if(!AsteriaStoryShotTrack.TryRead(asset,out _,out string error)){throw new InvalidOperationException("The saved story timeline is invalid: "+error);}
            return asset;
        }

        /// <summary>開いている Asteria.unity の物語の監督クラスへ結び、Scene を保存する(自動化の story-timeline)。</summary>
        public static string BindOpenScene(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Edit Mode で実行してください。");}
            Scene scene=SceneManager.GetSceneByPath(AsteriaSceneBuilder.ScenePath);
            if(!scene.IsValid()||!scene.isLoaded){throw new InvalidOperationException("Asteria の Scene を開いてください: "+AsteriaSceneBuilder.ScenePath);}
            AsteriaStoryDirector story=null;
            foreach(GameObject root in scene.GetRootGameObjects()){story=root.GetComponentInChildren<AsteriaStoryDirector>(true);if(story!=null){break;}}
            if(story==null){throw new InvalidOperationException("AsteriaStoryDirector が見つかりません。");}
            TimelineAsset asset=Bind(story);
            EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("Scene の保存に失敗しました。");}
            AsteriaStoryShotTrack.TryRead(asset,out AsteriaStoryShot[] shots,out _);
            return FormattableString.Invariant($"story timeline: {AssetPath} shots={shots.Length} duration={shots[shots.Length-1].End:F1}s bound to {story.name}");
        }
    }
}
