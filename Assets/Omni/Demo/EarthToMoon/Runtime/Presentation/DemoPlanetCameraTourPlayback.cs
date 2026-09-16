using System;
using Omni.Localization;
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
                OmniL10n.Tr(
                    "[DemoPlanetCameraTourPlayback] Started playing the Planet Camera Tour. " +
                    "Timeline length: {0:0.##}s, Loop: {1}",
                    m_Director.duration, m_Director.extrapolationMode == DirectorWrapMode.Loop),
                gameObject);

            if (!m_Director.playableGraph.IsPlaying())
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[DemoPlanetCameraTourPlayback] Still not in a playing state even after " +
                        "PlayableDirector.Play(). Check the PlayableDirector's enabled state, the " +
                        "Timeline, and the CinemachineBrain binding."),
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
                            OmniL10n.Tr(
                                "[DemoPlanetCameraTourPlayback] Could not resolve the shot reference. " +
                                "Shot: {0}, ExposedReference valid: {1}", shot.DisplayName, idValid),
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
                    OmniL10n.Tr(
                        "[DemoPlanetCameraTourPlayback] Repaired {0} CinemachineCamera reference(s) at " +
                        "runtime. Reloading the scene will also use the saved references.", repairedCount),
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
                    OmniL10n.Tr("[DemoPlanetCameraTourPlayback] PlayableDirector was not found."),
                    gameObject);
                return false;
            }

            if (director.playableAsset == null)
            {
                Debug.LogError(
                    OmniL10n.Tr("[DemoPlanetCameraTourPlayback] No TimelineAsset is assigned to the PlayableDirector."),
                    director);
                return false;
            }

            if (!(director.playableAsset is TimelineAsset timeline))
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[DemoPlanetCameraTourPlayback] The PlayableAsset is not a TimelineAsset: {0}",
                        director.playableAsset.GetType().Name),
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
                    OmniL10n.Tr("[DemoPlanetCameraTourPlayback] The Timeline has no CinemachineTrack."),
                    director);
                return false;
            }

            if (!hasBrainBinding)
            {
                Debug.LogError(
                    OmniL10n.Tr("[DemoPlanetCameraTourPlayback] No CinemachineBrain is bound to the CinemachineTrack."),
                    director);
                return false;
            }

            return true;
        }
    }
}
