using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Demo.unity の Planet 直下にあるSunプレハブ内カメラを、子順に切り替えます。
    /// 対象GameObject: Planet Camera Tour。CinemachineBrainで位置・回転・レンズを補間します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DemoPlanetCameraTourController : MonoBehaviour
    {
        [SerializeField] private Transform m_Planet;
        [SerializeField] private CinemachineBrain m_Brain;
        [SerializeField, Min(0.01f)] private float m_HoldSeconds = 4.0f;
        [SerializeField, Min(0.01f)] private float m_BlendSeconds = 1.0f;
        [SerializeField] private bool m_Loop = true;

        private CinemachineVirtualCameraBase[] m_Cameras;
        private int[] m_Sequence;
        private int m_SequenceIndex;
        private float m_TimeInShot;
        private bool m_Initialized;

        private void Start()
        {
            if (!TryInitialize())
            {
                enabled = false;
                return;
            }

            Debug.Log(
                $"[DemoPlanetCameraTourController] Planet Camera Tourを開始しました。" +
                $" カメラ数: {m_Cameras.Length}, Hold: {m_HoldSeconds:0.##}秒," +
                $" Blend: {m_BlendSeconds:0.##}秒, Loop: {m_Loop}",
                gameObject);
        }

        private void Update()
        {
            if (!m_Initialized || m_Sequence == null || m_Sequence.Length <= 1)
            {
                return;
            }

            m_TimeInShot += Time.deltaTime;
            bool isLastShot = m_SequenceIndex >= m_Sequence.Length - 1;
            float nextChangeTime = isLastShot
                ? Mathf.Max(m_HoldSeconds, m_BlendSeconds) + Mathf.Min(m_HoldSeconds, m_BlendSeconds)
                : m_HoldSeconds;

            if (m_TimeInShot < nextChangeTime)
            {
                return;
            }

            if (isLastShot)
            {
                if (!m_Loop)
                {
                    m_TimeInShot = nextChangeTime;
                    return;
                }

                m_SequenceIndex = 0;
                m_TimeInShot = 0.0f;
                SetActiveCamera(m_Sequence[m_SequenceIndex], false);
                return;
            }

            m_TimeInShot = 0.0f;
            m_SequenceIndex++;
            SetActiveCamera(m_Sequence[m_SequenceIndex], true);
        }

        private bool TryInitialize()
        {
            if (m_Planet == null)
            {
                GameObject planetObject = GameObject.Find("Planet");
                m_Planet = planetObject != null ? planetObject.transform : null;
            }

            if (m_Brain == null)
            {
                m_Brain = FindAnyObjectByType<CinemachineBrain>();
            }

            if (m_Planet == null)
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourController] Planetが見つかりません。",
                    gameObject);
                return false;
            }

            if (m_Brain == null)
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourController] CinemachineBrainが見つかりません。",
                    gameObject);
                return false;
            }

            if (!TryCollectCameras(out m_Cameras))
            {
                return false;
            }

            m_Sequence = CreatePingPongSequence(m_Cameras.Length);
            m_SequenceIndex = 0;
            m_TimeInShot = 0.0f;

            m_Brain.DefaultBlend = new CinemachineBlendDefinition(
                CinemachineBlendDefinition.Styles.EaseInOut,
                m_BlendSeconds);

            // Timelineの編集プレビューが残したSoloCameraはBrainの優先度選択を無視するため、
            // ランタイムツアー開始時に必ず解除します。
            CinemachineCore.SoloCamera = null;

            for (int i = 0; i < m_Cameras.Length; i++)
            {
                CinemachineVirtualCameraBase camera = m_Cameras[i];
                camera.enabled = true;
                camera.Priority.Value = 0;
            }

            SetActiveCamera(m_Sequence[0], false);
            m_Initialized = true;
            return true;
        }

        private bool TryCollectCameras(out CinemachineVirtualCameraBase[] cameras)
        {
            var collectedCameras = new List<CinemachineVirtualCameraBase>(m_Planet.childCount);
            for (int i = 0; i < m_Planet.childCount; i++)
            {
                Transform target = m_Planet.GetChild(i);
                CinemachineVirtualCameraBase[] candidates =
                    target.GetComponentsInChildren<CinemachineVirtualCameraBase>(true);

                if (candidates.Length != 1)
                {
                    Debug.LogError(
                        $"[DemoPlanetCameraTourController] Sun '{target.name}' の" +
                        $"CinemachineCamera数が不正です。検出数: {candidates.Length}, 必要数: 1",
                        target.gameObject);
                    cameras = Array.Empty<CinemachineVirtualCameraBase>();
                    return false;
                }

                if (candidates[0].LookAt == null)
                {
                    candidates[0].LookAt = target;
                }

                EnsureCameraOutsideTarget(target, candidates[0]);
                collectedCameras.Add(candidates[0]);
            }

            if (collectedCameras.Count == 0)
            {
                Debug.LogError(
                    "[DemoPlanetCameraTourController] Planet直下のSunにCinemachineCameraがありません。",
                    m_Planet.gameObject);
                cameras = Array.Empty<CinemachineVirtualCameraBase>();
                return false;
            }

            cameras = collectedCameras.ToArray();
            return true;
        }

        /// <summary>
        /// Radial Litは背面カリングを行うため、カメラが対象メッシュの内部に入ると
        /// ワイヤーフレーム以外が黒く見えます。プレハブ側の距離設定が古い場合も、
        /// 実際にインポートされたRenderer.boundsを基準に外側へ退避させます。
        /// </summary>
        private static void EnsureCameraOutsideTarget(
            Transform target,
            CinemachineVirtualCameraBase camera)
        {
            if (target == null || camera == null)
            {
                return;
            }

            Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            float radius = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z);
            if (radius <= 0.0f || float.IsNaN(radius) || float.IsInfinity(radius))
            {
                return;
            }

            Vector3 offset = camera.transform.position - bounds.center;
            float distance = offset.magnitude;
            float minimumDistance = radius * 1.15f;
            if (distance >= minimumDistance)
            {
                return;
            }

            Vector3 direction = distance > 0.0001f
                ? offset / distance
                : target.forward.sqrMagnitude > 0.0001f
                    ? target.forward.normalized
                    : Vector3.forward;
            Vector3 safePosition = bounds.center + direction * minimumDistance;
            camera.transform.position = safePosition;
            camera.transform.rotation = Quaternion.LookRotation(
                bounds.center - safePosition,
                target.up.sqrMagnitude > 0.0001f ? target.up : Vector3.up);

            Debug.LogWarning(
                $"[DemoPlanetCameraTourController] '{camera.Name}' が '{target.name}' の" +
                $"メッシュ内部にあったため、カメラを外側へ移動しました。" +
                $" distance={distance:0.##}, required={minimumDistance:0.##}",
                camera.gameObject);
        }

        private void SetActiveCamera(int cameraIndex, bool useBlend)
        {
            if (m_Cameras == null || cameraIndex < 0 || cameraIndex >= m_Cameras.Length)
            {
                return;
            }

            if (!useBlend)
            {
                m_Brain.DefaultBlend = new CinemachineBlendDefinition(
                    CinemachineBlendDefinition.Styles.Cut,
                    0.0f);
            }
            else
            {
                m_Brain.DefaultBlend = new CinemachineBlendDefinition(
                    CinemachineBlendDefinition.Styles.EaseInOut,
                    m_BlendSeconds);
            }

            for (int i = 0; i < m_Cameras.Length; i++)
            {
                m_Cameras[i].Priority.Value = i == cameraIndex ? 100 : 0;
            }

            Debug.Log(
                $"[DemoPlanetCameraTourController] カメラ切替: {m_Cameras[cameraIndex].Name}, " +
                $"index={cameraIndex}, blend={useBlend}",
                gameObject);
        }

        private static int[] CreatePingPongSequence(int cameraCount)
        {
            var sequence = new List<int>(Mathf.Max(1, cameraCount * 2 - 1));
            for (int i = 0; i < cameraCount; i++)
            {
                sequence.Add(i);
            }

            for (int i = cameraCount - 2; i >= 0; i--)
            {
                sequence.Add(i);
            }

            return sequence.ToArray();
        }
    }
}
