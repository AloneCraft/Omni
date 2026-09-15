using System;
using Unity.Entities;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Vfx
{
    /// <summary>
    /// 実 Entity/System の固定時計・seed・Logical anchor 履歴を VisualEffect へ接続します。
    /// 描画自体は VFX Graph であり Entities Graphics ではない Hybrid 経路です。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RenderingRegressionEcsVfxBridge : MonoBehaviour
    {
        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private VisualEffect[] effects = Array.Empty<VisualEffect>();

        private World m_World;
        private Entity m_ClockEntity;
        private Entity m_StateEntity;
        private RenderingRegressionVfxEcsSystem m_System;
        private uint m_LastSimulatedStep;
        private RenderingRegressionExecutionPath m_PreviousPath =
            (RenderingRegressionExecutionPath)(-1);

        public bool UsesEntitiesGraphics => false;
        public int EntityCount => m_World != null && m_World.IsCreated ? 2 : 0;
        public bool IsReady => m_World != null && m_World.IsCreated && effects.Length > 0;
        public uint LastStepIndex { get; private set; }

        public void Configure(
            RenderingRegressionRuntimeController runtimeController,
            VisualEffect[] visualEffects)
        {
            controller = runtimeController;
            effects = visualEffects ?? Array.Empty<VisualEffect>();
        }

        private void OnEnable()
        {
            if (m_World != null && m_World.IsCreated)
            {
                return;
            }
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

        private void Update()
        {
            if (!IsReady || controller == null)
            {
                return;
            }

            RenderingRegressionExecutionPath path = controller.ExecutionPath;
            if (path != m_PreviousPath)
            {
                ResetEffects(path);
                m_PreviousPath = path;
            }

            if (path == RenderingRegressionExecutionPath.VfxMonoBehaviour)
            {
                SetPaused(false);
                return;
            }
            if (path != RenderingRegressionExecutionPath.EcsVfxHybrid)
            {
                SetPaused(true);
                return;
            }

            SetPaused(true);
            m_World.EntityManager.SetComponentData(m_ClockEntity,
                new RenderingRegressionVfxEcsClock
                {
                    TimeSeconds = controller.Clock.TimeSeconds,
                    StepIndex = controller.Clock.StepIndex,
                    Seed = 0x4f4d4e49U,
                });
            // 手動 World は既定 group へ自動登録されないため所有 System を直接更新します。
            m_System.Update();
            RenderingRegressionVfxEcsState state =
                m_World.EntityManager.GetComponentData<RenderingRegressionVfxEcsState>(m_StateEntity);
            uint steps = state.StepIndex >= m_LastSimulatedStep
                ? state.StepIndex - m_LastSimulatedStep
                : 0U;
            if (state.StepIndex < m_LastSimulatedStep)
            {
                ResetEffects(path);
                steps = state.StepIndex;
            }
            if (steps == 0)
            {
                return;
            }

            float delta = (float)controller.FixedDeltaSeconds;
            for (int index = 0; index < effects.Length; index++)
            {
                VisualEffect effect = effects[index];
                if (effect == null) continue;
                effect.startSeed = state.Seed;
                effect.resetSeedOnPlay = false;
                effect.Simulate(delta, steps);
            }
            m_LastSimulatedStep = state.StepIndex;
            LastStepIndex = state.StepIndex;
        }

        private void ResetEffects(RenderingRegressionExecutionPath path)
        {
            m_LastSimulatedStep = 0U;
            for (int index = 0; index < effects.Length; index++)
            {
                VisualEffect effect = effects[index];
                if (effect == null) continue;
                effect.Reinit();
                effect.pause = path != RenderingRegressionExecutionPath.VfxMonoBehaviour;
            }
        }

        private void SetPaused(bool paused)
        {
            for (int index = 0; index < effects.Length; index++)
            {
                if (effects[index] != null)
                {
                    effects[index].pause = paused;
                }
            }
        }

        private void OnDisable()
        {
            if (m_World != null && m_World.IsCreated)
            {
                m_World.Dispose();
            }
            m_World = null;
            m_System = null;
            LastStepIndex = 0U;
        }
    }
}
