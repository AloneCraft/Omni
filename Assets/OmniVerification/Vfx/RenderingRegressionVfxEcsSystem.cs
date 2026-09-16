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
            anchor = clock.AnchorCenter;
            return Omni.Logical.Scalar.TryFromFloat(
                       (float)System.Math.Sin(clock.TimeSeconds), out Omni.Logical.Scalar sin) &&
                Omni.Logical.Scalar.TryFromFloat(
                    (float)System.Math.Cos(clock.TimeSeconds), out Omni.Logical.Scalar cos) &&
                Omni.Logical.Scalar.TryMultiply(
                    clock.TranslationAmplitude, sin, out Omni.Logical.Scalar x) &&
                Omni.Logical.Scalar.TryMultiply(
                    clock.TranslationAmplitude, cos, out Omni.Logical.Scalar z) &&
                Omni.Logical.Vector3.TryAdd(
                    clock.AnchorCenter.Value,
                    new Omni.Logical.Vector3(x, Omni.Logical.Scalar.Zero, z),
                    out Omni.Logical.Vector3 position) &&
                Assign(position, out anchor);
        }

        private static bool Assign(
            in Omni.Logical.Vector3 position,
            out Omni.Logical.Position3 anchor)
        {
            anchor = new Omni.Logical.Position3(position);
            return true;
        }
    }
}
