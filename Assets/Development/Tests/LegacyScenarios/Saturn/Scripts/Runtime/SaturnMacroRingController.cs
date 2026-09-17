using UnityEngine;

namespace Omni.Saturn
{
    /// <summary>
    /// 純粋な<see cref="SaturnFrameState"/>のMacroリング回転だけをSceneへ適用します。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Macro Ring</c>。
    /// GameObject: MacroリングのMeshRendererを持つTransform。Meso BRGが未初期化・Faultedでも
    /// このControllerは表示を保つため、縮退状態を隠さず全体の土星シルエットを維持します。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnMacroRingController : MonoBehaviour
    {
        [SerializeField] private Transform m_RingTransform;
        [SerializeField] private Renderer m_RingRenderer;

        private Quaternion m_InitialLocalRotation = Quaternion.identity;
        private bool m_HasInitialLocalRotation;

        /// <summary>回転適用先のMacroリングTransformです。</summary>
        public Transform RingTransform
        {
            get
            {
                return this.m_RingTransform;
            }
        }

        /// <summary>MacroリングのRendererです。nullでも回転だけは適用できます。</summary>
        public Renderer RingRenderer
        {
            get
            {
                return this.m_RingRenderer;
            }
        }

        private void Awake()
        {
            this.CaptureInitialRotation();
        }

        private void OnEnable()
        {
            this.CaptureInitialRotation();
        }

        /// <summary>
        /// Scene Builderまたは<see cref="SaturnDirector"/>がMacroリング参照を注入します。
        /// </summary>
        /// <param name="ringTransform">Saturn Macro RingのTransform。nullなら自身のTransformを使います。</param>
        /// <param name="ringRenderer">MacroリングのRenderer。nullは診断用途として許可します。</param>
        public void Configure(Transform ringTransform, Renderer ringRenderer)
        {
            this.m_RingTransform = ringTransform == null ? this.transform : ringTransform;
            this.m_RingRenderer = ringRenderer;
            this.m_HasInitialLocalRotation = false;
            this.CaptureInitialRotation();
        }

        /// <summary>
        /// 指定フレームのMacroリング演出回転を適用します。
        /// </summary>
        /// <param name="frameState">純粋Evaluatorの出力。無効状態なら現在のTransformを変更しません。</param>
        /// <returns>有限な回転を適用できた場合はtrueです。</returns>
        public bool Apply(in SaturnFrameState frameState)
        {
            if (!frameState.IsValid || !double.IsFinite(frameState.RingRotationRadians))
            {
                return false;
            }

            this.CaptureInitialRotation();
            if (this.m_RingTransform == null)
            {
                return false;
            }

            float degrees = (float)(frameState.RingRotationRadians * Mathf.Rad2Deg);
            if (!float.IsFinite(degrees))
            {
                return false;
            }

            this.m_RingTransform.localRotation = this.m_InitialLocalRotation * Quaternion.AngleAxis(degrees, Vector3.up);
            return true;
        }

        /// <summary>
        /// MacroリングのRenderer表示を切り替えます。
        /// </summary>
        /// <param name="visible">表示する場合はtrue。BRG縮退時も通常はtrueを渡します。</param>
        public void SetVisible(bool visible)
        {
            if (this.m_RingRenderer != null)
            {
                this.m_RingRenderer.enabled = visible;
            }
        }

        private void CaptureInitialRotation()
        {
            if (this.m_HasInitialLocalRotation)
            {
                return;
            }

            if (this.m_RingTransform == null)
            {
                this.m_RingTransform = this.transform;
            }

            this.m_InitialLocalRotation = this.m_RingTransform.localRotation;
            this.m_HasInitialLocalRotation = true;
        }
    }
}
