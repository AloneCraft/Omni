using Unity.Entities;

namespace Omni.Verification.Vfx
{
    /// <summary>
    /// ECS→VFX Hybrid の anchor 時計です。実 Entity/System の固定時計・seed・Logical anchor 履歴を
    /// VisualEffect 側（<c>RenderingRegressionEcsVfxBridge</c>）へ返します。
    /// </summary>
    internal sealed class RenderingRegressionVfxHybridAnchor : IRenderingRegressionVfxHybridAnchor
    {
        private World m_World;
        private readonly RenderingRegressionVfxEcsSystem m_System;
        private readonly Entity m_ClockEntity;
        private readonly Entity m_StateEntity;

        public RenderingRegressionVfxHybridAnchor()
        {
            m_World = new World("Omni Rendering Regression VFX Hybrid");
            m_System = m_World.GetOrCreateSystemManaged<RenderingRegressionVfxEcsSystem>();
            EntityManager manager = m_World.EntityManager;
            m_ClockEntity = manager.CreateEntity(typeof(RenderingRegressionVfxEcsClock));
            m_StateEntity = manager.CreateEntity(typeof(RenderingRegressionVfxEcsState));
            manager.SetComponentData(m_StateEntity, new RenderingRegressionVfxEcsState
            {
                CurrentAnchor = Omni.Logical.Position3.Zero,
                PreviousAnchor = Omni.Logical.Position3.Zero,
                Seed = 0x4f4d4e49U,
                Generation = 1U,
            });
        }

        public int EntityCount => m_World != null && m_World.IsCreated ? 2 : 0;

        public void Reset()
        {
            if (m_World == null || !m_World.IsCreated ||
                !m_World.EntityManager.Exists(m_StateEntity))
            {
                return;
            }

            RenderingRegressionVfxEcsState state =
                m_World.EntityManager.GetComponentData<RenderingRegressionVfxEcsState>(
                    m_StateEntity);
            state.Generation = state.Generation == uint.MaxValue
                ? 1U : state.Generation + 1U;
            state.StepIndex = 0U;
            state.HistoryValid = 0;
            state.PreviousAnchor = state.CurrentAnchor;
            m_World.EntityManager.SetComponentData(m_StateEntity, state);
        }

        public bool TryStep(
            in RenderingRegressionVfxHybridInput input,
            out RenderingRegressionVfxHybridState result)
        {
            result = default;
            if (m_World == null || !m_World.IsCreated)
            {
                return false;
            }

            m_World.EntityManager.SetComponentData(m_ClockEntity,
                new RenderingRegressionVfxEcsClock
                {
                    TimeSeconds = input.TimeSeconds,
                    StepIndex = input.StepIndex,
                    Seed = input.Seed,
                    AnchorCenter = input.AnchorCenter,
                    TranslationAmplitude = input.TranslationAmplitude,
                });
            // 手動 World は既定 group へ自動登録されないため所有 System を直接更新します。
            m_System.Update();
            RenderingRegressionVfxEcsState state =
                m_World.EntityManager.GetComponentData<RenderingRegressionVfxEcsState>(m_StateEntity);
            result = new RenderingRegressionVfxHybridState
            {
                StepIndex = state.StepIndex,
                Seed = state.Seed,
                CurrentAnchor = state.CurrentAnchor,
                PreviousAnchor = state.PreviousAnchor,
                HistoryValid = state.HistoryValid != 0,
            };
            return true;
        }

        public void Dispose()
        {
            if (m_World != null && m_World.IsCreated)
            {
                m_World.Dispose();
            }
            m_World = null;
        }
    }
}
