using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// 保存済みAPV Sceneの同一動的球を暖色側・寒色側へ動かし、
    /// Standard/Radial CameraとMaterialを同時に切り替える視覚確認用UI。
    /// ベイク済みProbe、ライト、Scene AssetはPlay中に変更しない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LightingVerificationApvWitnessMotion : MonoBehaviour, ILightingVerificationMotion
    {
        [SerializeField] private LightingVerificationController controller;
        [SerializeField] private Transform witness;
        [SerializeField] private Camera standardCamera;
        [SerializeField] private Camera radialCamera;
        [SerializeField] private Vector3 warmLocalPosition = new(-3f, 1.1f, 1.5f);
        [SerializeField] private Vector3 coolLocalPosition = new(3f, 1.1f, 1.5f);
        [SerializeField, Min(0.01f)] private float travelSeconds = 6f;
        [SerializeField] private bool animate = true;
        [SerializeField] private bool radial;

        private float phase;

        public Transform Witness => witness;
        public LightingVerificationController Controller => controller;
        public Camera StandardCamera => standardCamera;
        public Camera RadialCamera => radialCamera;
        public Vector3 WarmLocalPosition => warmLocalPosition;
        public Vector3 CoolLocalPosition => coolLocalPosition;

        public void Configure(LightingVerificationController sceneController,
            Renderer movingWitness, Camera standard, Camera omni)
        {
            controller = sceneController;
            witness = movingWitness != null ? movingWitness.transform : null;
            standardCamera = standard;
            radialCamera = omni;
        }

        private void Start()
        {
            if (!Application.isPlaying) return;
            phase = 0f;
            SetNormalizedPosition(phase);
            SelectRadial(false);
        }

        private void Update()
        {
            if (!Application.isPlaying || !animate || witness == null) return;
            phase = Mathf.PingPong(Time.timeSinceLevelLoad / travelSeconds, 1f);
            SetNormalizedPosition(phase);
        }

        public void SetNormalizedPosition(float value)
        {
            phase = Mathf.Clamp01(value);
            if (witness != null)
                witness.localPosition = Vector3.Lerp(warmLocalPosition,
                    coolLocalPosition, phase);
        }

        public void SelectRadial(bool useRadial)
        {
            radial = useRadial;
            if (controller != null) controller.SelectOmni(useRadial);
            if (standardCamera != null) standardCamera.enabled = !useRadial;
            if (radialCamera != null) radialCamera.enabled = useRadial;
        }

        private void OnGUI()
        {
            if (!Application.isPlaying) return;
            // 左上は共通操作パネルが使うため、検証の対象を隠さないよう右上へ置く。Hキーで隠れる。
            if (!OmniVerificationUiVisibility.BeginRightImguiArea(
                    340f, 166f, OmniVerificationUiVisibility.Margin, out Rect area))
                return;
            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.Label("APV indirect light: same moving sphere");
            bool selectedRadial = GUILayout.Toggle(radial,
                radial ? "Radial / LogDepth" : "Standard URP");
            if (selectedRadial != radial) SelectRadial(selectedRadial);
            animate = GUILayout.Toggle(animate, "Move between warm and cool probes");
            GUILayout.Label($"Warm ← position {phase:0.00} → Cool");
            float requested = GUILayout.HorizontalSlider(phase, 0f, 1f);
            if (Mathf.Abs(requested - phase) > 0.001f)
            {
                animate = false;
                SetNormalizedPosition(requested);
            }
            GUILayout.EndArea();
            OmniVerificationUiVisibility.EndImgui();
        }
    }
}
