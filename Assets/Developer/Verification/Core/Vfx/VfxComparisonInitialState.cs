using System;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Vfx
{
    /// <summary>標準と対数の VFX を共通のシードと比較時刻で表示します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class VfxComparisonInitialState : MonoBehaviour
    {
        [SerializeField] private VisualEffect[] m_Effects = Array.Empty<VisualEffect>();
        [SerializeField, Min(0)] private int m_FixedComparisonSteps;
#if UNITY_EDITOR
        private int m_PreviewUpdates;
        private bool m_EditorFixedStepPending;
#endif

        /// <summary>比較列を登録し、正のステップ数を指定した場合は 60 Hz の同じ時刻で停止します。</summary>
        public void Configure(VisualEffect[] effects, int fixedComparisonSteps = 0)
        {
            m_Effects = effects;
            m_FixedComparisonSteps = fixedComparisonSteps;
        }

        private void OnEnable()
        {
            bool fixedFrame = m_FixedComparisonSteps > 0;
#if UNITY_EDITOR
            if (!Application.IsPlaying(gameObject) && m_Effects.Length > 0)
            {
                // Edit Mode では粒子バッファが動作してから固定時刻へ進みます。
                m_EditorFixedStepPending = fixedFrame;
                fixedFrame = false;
                m_PreviewUpdates = 16;
                UnityEditor.EditorApplication.update -= UpdatePreview;
                UnityEditor.EditorApplication.update += UpdatePreview;
            }
#endif
            InitializeEffects(fixedFrame);
        }

        private void InitializeEffects(bool fixedFrame)
        {
            foreach (VisualEffect effect in m_Effects)
            {
                if (effect == null) continue;
                effect.resetSeedOnPlay = false;
                effect.startSeed = 48u;
                effect.Reinit();
                if (m_FixedComparisonSteps > 0)
                    effect.pause = fixedFrame;
                effect.Simulate(1f / 60f, fixedFrame ? (uint)m_FixedComparisonSteps : 10u);
            }
        }

#if UNITY_EDITOR
        private void OnDisable() => UnityEditor.EditorApplication.update -= UpdatePreview;

        private void UpdatePreview()
        {
            // Scene の切り替え中は Editor が解除前に取得した delegate を呼ぶ場合があります。
            if (this == null || !isActiveAndEnabled || Application.IsPlaying(gameObject))
            {
                UnityEditor.EditorApplication.update -= UpdatePreview;
                return;
            }
            // Edit Mode の Game View 用にも VFX の PlayerLoop を進めて、粒子バッファを生成します。
            bool ready = true;
            foreach (VisualEffect effect in m_Effects)
                ready &= effect != null && effect.aliveParticleCount > 0;
            if (ready && m_EditorFixedStepPending)
            {
                m_EditorFixedStepPending = false;
                InitializeEffects(fixedFrame: true);
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
            }
            if (ready || m_PreviewUpdates-- == 0)
            {
                UnityEditor.EditorApplication.update -= UpdatePreview;
                return;
            }
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
        }
#endif
    }
}
