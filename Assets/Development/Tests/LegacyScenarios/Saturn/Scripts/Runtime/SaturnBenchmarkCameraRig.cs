using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Saturn
{
    /// <summary>
    /// Saturnベンチマーク中だけ通常ショーのCamera群を専用固定Cameraへ切り替える実行時Componentです。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c>。GameObject: <c>Saturn Benchmark Camera Rig</c>。
    /// 通常の180秒ショーは<see cref="SaturnRingRenderer"/>に配線済みのCamera構成をそのまま使い、
    /// benchmark runnerが<see cref="TryEnterBenchmark"/>を呼んだ間だけMeso BRGの対象を
    /// <see cref="BenchmarkCamera"/>一台に限定します。終了時、無効化時、破棄時には必ず元の配線と
    /// Cameraの有効状態を復元するため、通常再生・Editor PlayMode・連続benchmark実行へ状態を残しません。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnBenchmarkCameraRig : MonoBehaviour
    {
        [SerializeField] private SaturnRingRenderer m_RingRenderer;
        [SerializeField] private Camera m_BenchmarkCamera;

        private readonly List<CameraState> m_OriginalCameraStates = new List<CameraState>();
        private Camera[] m_OriginalRenderingCameras = Array.Empty<Camera>();
        private bool m_HasCapturedShowConfiguration;
        private bool m_IsBenchmarkActive;

        /// <summary>固定ベンチマークCameraへ切り替え済みならtrueです。</summary>
        public bool IsBenchmarkActive
        {
            get
            {
                return this.m_IsBenchmarkActive;
            }
        }

        /// <summary>
        /// ベンチマークで唯一BRGへ渡す固定Cameraです。nullなら開始要求を安全に拒否します。
        /// </summary>
        public Camera BenchmarkCamera
        {
            get
            {
                return this.m_BenchmarkCamera;
            }
        }

        private void Awake()
        {
            this.ResolveRingRenderer();
        }

        private void OnDisable()
        {
            this.ExitBenchmark();
        }

        private void OnDestroy()
        {
            this.ExitBenchmark();
        }

        /// <summary>
        /// Scene BuilderまたはテストがRingRendererと固定benchmark Cameraを明示配線します。
        /// </summary>
        /// <param name="ringRenderer">Saturn Meso BRGを持つRenderer。nullなら同じGameObject上のComponentを探索します。</param>
        /// <param name="benchmarkCamera">1920×1080等の固定条件で描画する専用Camera。nullではbenchmarkを開始できません。</param>
        public void Configure(SaturnRingRenderer ringRenderer, Camera benchmarkCamera)
        {
            this.ExitBenchmark();
            this.m_RingRenderer = ringRenderer;
            this.m_BenchmarkCamera = benchmarkCamera;
            this.DisableBenchmarkCamera();
        }

        /// <summary>
        /// 通常ショーのCamera配列と各有効状態を保存し、固定benchmark Camera一台だけをBRG描画対象にします。
        /// </summary>
        /// <param name="error">開始できない理由。成功時は空文字列です。</param>
        /// <returns>専用CameraとRingRenderer配列を矛盾なく切り替えられた場合はtrueです。</returns>
        public bool TryEnterBenchmark(out string error)
        {
            error = string.Empty;
            if (this.m_IsBenchmarkActive)
            {
                if (this.m_BenchmarkCamera != null)
                {
                    this.EnableBenchmarkCamera(this.m_BenchmarkCamera);
                    return true;
                }

                this.ExitBenchmark();
                error = "ベンチマーク中に固定Cameraが破棄されました。通常ショー構成へ復帰しました。";
                return false;
            }

            if (!this.TryResolveRequiredReferences(out SaturnRingRenderer ringRenderer, out Camera benchmarkCamera, out error))
            {
                return false;
            }

            Camera[] showCameras = ringRenderer.GetRenderingCameras();
            if (ContainsCamera(showCameras, benchmarkCamera) ||
                (showCameras.Length == 0 && Camera.main == benchmarkCamera))
            {
                error = "ベンチマーク固定Cameraが通常ショーのBRG Camera構成に含まれています。専用Cameraを指定してください。";
                return false;
            }

            this.CaptureShowCameraConfiguration(showCameras);
            try
            {
                this.SetCapturedShowCamerasEnabled(false);
                this.EnableBenchmarkCamera(benchmarkCamera);
                ringRenderer.SetRenderingCameras(new[] { benchmarkCamera });
                this.m_IsBenchmarkActive = true;
                return true;
            }
            catch (Exception exception)
            {
                this.ExitBenchmark();
                error = $"SaturnベンチマークCameraの切替に失敗しました: {exception.Message}";
                return false;
            }
        }

        /// <summary>
        /// benchmark終了または通常ショー再生前に、固定Cameraを無効化してから通常の配列とCamera状態を復帰します。
        /// </summary>
        /// <remarks>
        /// 未開始、初期化失敗後、複数回呼び出しは安全なno-opです。失敗途中でもこの経路を通すことで、
        /// 固定Cameraだけが残って通常ショーが映らなくなる状態を防ぎます。
        /// </remarks>
        public void ExitBenchmark()
        {
            this.DisableBenchmarkCamera();

            if (this.m_HasCapturedShowConfiguration && this.m_RingRenderer != null)
            {
                try
                {
                    this.m_RingRenderer.SetRenderingCameras(this.m_OriginalRenderingCameras);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"Saturn benchmark Camera配列の復帰に失敗しました: {exception.Message}", this);
                }
            }

            this.RestoreShowCameraStates();
            this.m_OriginalRenderingCameras = Array.Empty<Camera>();
            this.m_HasCapturedShowConfiguration = false;
            this.m_IsBenchmarkActive = false;
        }

        private bool TryResolveRequiredReferences(
            out SaturnRingRenderer ringRenderer,
            out Camera benchmarkCamera,
            out string error)
        {
            ringRenderer = this.ResolveRingRenderer();
            benchmarkCamera = this.m_BenchmarkCamera;
            error = string.Empty;
            if (ringRenderer == null)
            {
                error = "SaturnRingRendererが未設定です。固定benchmark Cameraへ切り替えられません。";
                return false;
            }

            if (benchmarkCamera == null)
            {
                error = "ベンチマーク専用の固定Cameraが未設定です。通常ショー構成を維持します。";
                return false;
            }

            return true;
        }

        private SaturnRingRenderer ResolveRingRenderer()
        {
            if (this.m_RingRenderer == null)
            {
                this.m_RingRenderer = this.GetComponent<SaturnRingRenderer>();
            }

            return this.m_RingRenderer;
        }

        private void CaptureShowCameraConfiguration(Camera[] showCameras)
        {
            this.m_OriginalRenderingCameras = CopyCameraArray(showCameras);
            this.m_HasCapturedShowConfiguration = true;
            this.m_OriginalCameraStates.Clear();

            var knownCameras = new HashSet<Camera>();
            for (int index = 0; index < this.m_OriginalRenderingCameras.Length; index++)
            {
                this.CaptureCameraState(this.m_OriginalRenderingCameras[index], knownCameras);
            }

            // 空配列はRingRendererの既定MainCamera意味なので、その通常Cameraも有効状態を保存します。
            if (this.m_OriginalRenderingCameras.Length == 0)
            {
                this.CaptureCameraState(Camera.main, knownCameras);
            }
        }

        private void SetCapturedShowCamerasEnabled(bool enabled)
        {
            for (int index = 0; index < this.m_OriginalCameraStates.Count; index++)
            {
                CameraState state = this.m_OriginalCameraStates[index];
                if (state.Camera != null)
                {
                    state.Camera.enabled = enabled;
                }
            }
        }

        private void RestoreShowCameraStates()
        {
            for (int index = 0; index < this.m_OriginalCameraStates.Count; index++)
            {
                CameraState state = this.m_OriginalCameraStates[index];
                if (state.Camera == null)
                {
                    continue;
                }

                state.Camera.gameObject.SetActive(state.IsGameObjectActiveSelf);
                state.Camera.enabled = state.IsCameraEnabled;
            }

            this.m_OriginalCameraStates.Clear();
        }

        private void EnableBenchmarkCamera(Camera benchmarkCamera)
        {
            benchmarkCamera.gameObject.SetActive(true);
            benchmarkCamera.enabled = true;
        }

        private void DisableBenchmarkCamera()
        {
            if (this.m_BenchmarkCamera != null)
            {
                this.m_BenchmarkCamera.enabled = false;
                // 通常ショーでは専用CameraをHierarchy上でも無効に保ち、余分なRender callbackを防ぎます。
                this.m_BenchmarkCamera.gameObject.SetActive(false);
            }
        }

        private void CaptureCameraState(Camera camera, HashSet<Camera> knownCameras)
        {
            if (camera == null || !knownCameras.Add(camera))
            {
                return;
            }

            this.m_OriginalCameraStates.Add(new CameraState(
                camera,
                camera.gameObject.activeSelf,
                camera.enabled));
        }

        private static bool ContainsCamera(Camera[] cameras, Camera target)
        {
            if (cameras == null || target == null)
            {
                return false;
            }

            for (int index = 0; index < cameras.Length; index++)
            {
                if (cameras[index] == target)
                {
                    return true;
                }
            }

            return false;
        }

        private static Camera[] CopyCameraArray(Camera[] cameras)
        {
            if (cameras == null || cameras.Length == 0)
            {
                return Array.Empty<Camera>();
            }

            var copy = new Camera[cameras.Length];
            Array.Copy(cameras, copy, cameras.Length);
            return copy;
        }

        private readonly struct CameraState
        {
            public CameraState(Camera camera, bool isGameObjectActiveSelf, bool isCameraEnabled)
            {
                this.Camera = camera;
                this.IsGameObjectActiveSelf = isGameObjectActiveSelf;
                this.IsCameraEnabled = isCameraEnabled;
            }

            public Camera Camera { get; }

            public bool IsGameObjectActiveSelf { get; }

            public bool IsCameraEnabled { get; }
        }
    }
}
