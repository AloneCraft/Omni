using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification
{
    /// <summary>
    /// 検証 Scene を Play している間だけ、有効な URP 資産を検証用の資産
    /// （Forward／Forward+ の回帰用 Renderer 2本だけを持つ）へ切り替えます。
    /// URP の Camera は有効な URP 資産の Renderer List からしか Renderer を選べないため、
    /// 購入者の Project Settings を書き換えずに回帰用 Renderer を使うための切り替えです。
    /// Play の終了（無効化）で元の資産へ戻します。Edit Mode では何もしません。
    /// </summary>
    [DefaultExecutionOrder(-32000)]
    [DisallowMultipleComponent]
    public sealed class OmniVerificationPipelineScope : MonoBehaviour
    {
        [SerializeField] private RenderPipelineAsset pipelineAsset;

        private static int s_ActiveCount;
        private static RenderPipelineAsset s_Previous;
        private bool m_Entered;

        public RenderPipelineAsset PipelineAsset => pipelineAsset;

        public void Configure(RenderPipelineAsset asset)
        {
            pipelineAsset = asset;
        }

        private void OnEnable()
        {
            if (!Application.isPlaying || pipelineAsset == null)
            {
                return;
            }

            Enter(pipelineAsset);
            m_Entered = true;
        }

        private void OnDisable()
        {
            if (!m_Entered)
            {
                return;
            }

            m_Entered = false;
            Exit();
        }

        /// <summary>複数の検証 Scene が同時に読み込まれても、最初の切り替え前の資産へ戻せるよう数えます。</summary>
        internal static void Enter(RenderPipelineAsset asset)
        {
            if (s_ActiveCount == 0)
            {
                s_Previous = QualitySettings.renderPipeline;
            }

            s_ActiveCount++;
            if (QualitySettings.renderPipeline != asset)
            {
                QualitySettings.renderPipeline = asset;
            }
        }

        internal static void Exit()
        {
            if (s_ActiveCount == 0)
            {
                return;
            }

            s_ActiveCount--;
            if (s_ActiveCount == 0)
            {
                QualitySettings.renderPipeline = s_Previous;
                s_Previous = null;
            }
        }

        internal static int ActiveCount => s_ActiveCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_ActiveCount = 0;
            s_Previous = null;
        }
    }
}
