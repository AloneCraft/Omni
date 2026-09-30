using Unity.Entities;

namespace Omni.Verification.Vfx
{
    /// <summary>共通固定時計から VFX Hybrid 用 Logical anchor と履歴を更新します。</summary>
    [DisableAutoCreation]
    public sealed partial class RenderingRegressionVfxEcsSystem : SystemBase
    {
        private EntityQuery m_ClockQuery;
        private EntityQuery m_StateQuery;

        protected override void OnCreate()
        {
            m_ClockQuery = GetEntityQuery(ComponentType.ReadOnly<RenderingRegressionVfxEcsClock>());
            m_StateQuery = GetEntityQuery(ComponentType.ReadWrite<RenderingRegressionVfxEcsState>());
        }

        protected override void OnUpdate()
        {
            if (m_ClockQuery.CalculateEntityCount() != 1 ||
                m_StateQuery.CalculateEntityCount() != 1)
            {
                return;
            }

            RenderingRegressionVfxEcsClock clock =
                m_ClockQuery.GetSingleton<RenderingRegressionVfxEcsClock>();
            Entity entity = m_StateQuery.GetSingletonEntity();
            RenderingRegressionVfxEcsState state =
                EntityManager.GetComponentData<RenderingRegressionVfxEcsState>(entity);
            state.PreviousAnchor = state.CurrentAnchor;
            if (TryEvaluateAnchor(in clock, out Omni.Logical.Position3 anchor))
            {
                state.CurrentAnchor = anchor;
                state.HistoryValid = clock.StepIndex == 0 ? (byte)0 : (byte)1;
            }
            else
            {
                state.HistoryValid = 0;
            }
            state.TimeSeconds = clock.TimeSeconds;
            state.StepIndex = clock.StepIndex;
            state.Seed = clock.Seed;
            EntityManager.SetComponentData(entity, state);
        }

        internal static bool TryEvaluateAnchor(
            in RenderingRegressionVfxEcsClock clock,
            out Omni.Logical.Position3 anchor)
        {
            return RenderingRegressionVfxAnchor.TryEvaluate(
                clock.TimeSeconds,
                clock.AnchorCenter,
                clock.TranslationAmplitude,
                out anchor);
        }
    }
}
