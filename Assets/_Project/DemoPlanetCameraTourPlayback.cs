using System;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni
{
    /// <summary>
    /// Demo.unity の Planet Camera Tour を起動時に明示再生します。
    /// 対象GameObject: Planet Camera Tour。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayableDirector))]
    public sealed class DemoPlanetCameraTourPlayback : MonoBehaviour
    {
        private PlayableDirector m_Director;

        private void Start()
        {
            m_Director = GetComponent<PlayableDirector>();
            if (!ValidateDirector(m_Director))
            {
                return;
            }

            RepairInvalidShotReferences(m_Director.playableAsset as TimelineAsset, m_Director);
            // CinemachineShotはグラフ生成時に参照先を保持するため、修復済みの参照で作り直します。
            m_Director.RebuildGraph();
            // Timelineの編集プレビューで固定されたSoloCameraがPlayモードへ残ると、
            // CinemachineBrainがTimelineのブレンド結果を無視してしまうため解除します。
            CinemachineCore.SoloCamera = null;
            m_Director.time = 0.0d;
            m_Director.Evaluate();
            m_Director.Play();
            Invoke(nameof(LogRuntimeState), 1.0f);
            Invoke(nameof(LogRuntimeState), 6.0f);

            Debug.Log(
                $"[DemoPlanetCameraTourPlayback] Planet Camera Tourの再生を開始しました。" +
                $" Timeline長: {m_Director.duration:0.##}秒, Loop: {m_Director.extrapolationMode == DirectorWrapMode.Loop}",
                gameObject);

            if (!m_Director.playableGraph.IsPlaying())
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourPlayback] PlayableDirector.Play()後も再生状態になりません。" +
                    "PlayableDirectorの有効状態、Timeline、CinemachineBrain bindingを確認してください。",
                    gameObject);
            }
        }

        private void LogRuntimeState()
        {
            CinemachineBrain brain = FindAnyObjectByType<CinemachineBrain>();
            string soloCamera = CinemachineCore.SoloCamera?.Name ?? "(none)";
            string activeCamera = brain?.ActiveVirtualCamera?.Name ?? "(none)";
            string outputRotation = brain?.OutputCamera == null
                ? "(none)"
                : brain.OutputCamera.transform.eulerAngles.ToString("F1");
            string brainRotation = brain == null
                ? "(none)"
                : brain.State.RawOrientation.eulerAngles.ToString("F1");
            Debug.Log(
                $"[DemoPlanetCameraTourPlayback] RuntimeState: directorTime={m_Director.time:0.00}, " +
                $"timeScale={Time.timeScale:0.00}, graphPlaying={m_Director.playableGraph.IsPlaying()}, " +
                $"soloCamera={soloCamera}, activeCamera={activeCamera}, outputRotation={outputRotation}, " +
                $"brainRotation={brainRotation}, brainCount={CinemachineBrain.ActiveBrainCount}",
                gameObject);
            LogActiveTimelineShot();
        }
        private void LogActiveTimelineShot()
        {
            TimelineAsset timeline = m_Director.playableAsset as TimelineAsset;
            if (timeline == null)
            {
                return;
            }

            foreach (TrackAsset track in timeline.GetRootTracks())
            {
                if (!(track is CinemachineTrack))
                {
                    continue;
                }

                foreach (TimelineClip clip in track.GetClips())
                {
                    if (m_Director.time < clip.start || m_Director.time >= clip.end)
                    {
                        continue;
                    }

                    CinemachineShot shot = clip.asset as CinemachineShot;
                    string cameraName = shot?.VirtualCamera.Resolve(m_Director)?.Name ?? "(unresolved)";
                    Debug.Log(
                        $"[DemoPlanetCameraTourPlayback] ActiveTimelineShot: " +
                        $"time={m_Director.time:0.00}, shot={shot?.DisplayName ?? "(none)"}, " +
                        $"camera={cameraName}, clip={clip.start:0.##}-{clip.end:0.##}",
                        gameObject);
                    return;
                }
            }
        }
        private static void RepairInvalidShotReferences(TimelineAsset timeline, PlayableDirector director)
        {
            if (timeline == null || director == null)
            {
                return;
            }

            int repairedCount = 0;
            foreach (TrackAsset track in timeline.GetRootTracks())
            {
                if (!(track is CinemachineTrack))
                {
                    continue;
                }

                foreach (TimelineClip clip in track.GetClips())
                {
                    CinemachineShot shot = clip.asset as CinemachineShot;
                    if (shot == null || string.IsNullOrEmpty(shot.VirtualCamera.exposedName.ToString()))
                    {
                        continue;
                    }

                    if (shot.VirtualCamera.Resolve(director) != null)
                    {
                        continue;
                    }

                    UnityEngine.Object reference = director.GetReferenceValue(
                        shot.VirtualCamera.exposedName,
                        out bool idValid);
                    CinemachineVirtualCameraBase virtualCamera =
                        reference as CinemachineVirtualCameraBase;
                    if (virtualCamera == null && reference is GameObject gameObject)
                    {
                        virtualCamera = gameObject.GetComponent<CinemachineVirtualCameraBase>();
                    }

                    if (virtualCamera == null)
                    {
                        virtualCamera = FindVirtualCameraByDisplayName(shot.DisplayName.ToString());
                    }

                    if (virtualCamera == null)
                    {
                        Debug.LogError(
                            $"[DemoPlanetCameraTourPlayback] ショット参照を解決できません。" +
                            $" Shot: {shot.DisplayName}, ExposedReference有効: {idValid}",
                            director);
                        continue;
                    }

                    director.SetReferenceValue(shot.VirtualCamera.exposedName, virtualCamera);
                    repairedCount++;
                }
            }

            if (repairedCount > 0)
            {
                Debug.LogWarning(
                    $"[DemoPlanetCameraTourPlayback] 実行時にCinemachineCamera参照を{repairedCount}件修復しました。" +
                    "シーンを再読み込みすると保存済み参照も使用されます。",
                    director);
            }
        }

        private static CinemachineVirtualCameraBase FindVirtualCameraByDisplayName(string displayName)
        {
            if (string.IsNullOrEmpty(displayName))
            {
                return null;
            }

            CinemachineVirtualCameraBase[] cameras = UnityEngine.Object.FindObjectsByType<CinemachineVirtualCameraBase>(
                FindObjectsInactive.Include);
            foreach (CinemachineVirtualCameraBase camera in cameras)
            {
                if (displayName.IndexOf(camera.Name, StringComparison.Ordinal) >= 0)
                {
                    return camera;
                }
            }

            return null;
        }
        private bool ValidateDirector(PlayableDirector director)
        {
            if (director == null)
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourPlayback] PlayableDirectorが見つかりません。",
                    gameObject);
                return false;
            }

            if (director.playableAsset == null)
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourPlayback] PlayableDirectorにTimelineAssetが割り当てられていません。",
                    director);
                return false;
            }

            if (!(director.playableAsset is TimelineAsset timeline))
            {
                Debug.LogError(
                    $"[DemoPlanetCameraTourPlayback] PlayableAssetがTimelineAssetではありません: " +
                    $"{director.playableAsset.GetType().Name}",
                    director);
                return false;
            }

            bool hasCinemachineTrack = false;
            bool hasBrainBinding = false;
            foreach (PlayableBinding output in timeline.outputs)
            {
                if (!(output.sourceObject is CinemachineTrack))
                {
                    continue;
                }

                hasCinemachineTrack = true;
                if (director.GetGenericBinding(output.sourceObject) is CinemachineBrain)
                {
                    hasBrainBinding = true;
                }
            }

            if (!hasCinemachineTrack)
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourPlayback] TimelineにCinemachineTrackがありません。",
                    director);
                return false;
            }

            if (!hasBrainBinding)
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourPlayback] CinemachineTrackにCinemachineBrainがbindingされていません。",
                    director);
                return false;
            }

            return true;
        }
    }
}
