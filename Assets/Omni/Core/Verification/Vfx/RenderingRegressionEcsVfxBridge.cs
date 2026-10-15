using System;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Vfx
{
    /// <summary>
    /// 固定時計・seed・Logical anchor 履歴を VisualEffect へ接続します。MonoBehaviour 経路は自分で
    /// anchor を計算し、Hybrid 経路は実 Entity/System（OmniVerification.Ecs が登録する時計）から受け取ります。
    /// 描画自体は VFX Graph であり Entities Graphics ではありません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RenderingRegressionEcsVfxBridge : MonoBehaviour,
        IRenderingRegressionInstanceCountReceiver,
        IRenderingRegressionVfxStateProvider
    {
        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private VisualEffect[] effects = Array.Empty<VisualEffect>();

        private IRenderingRegressionVfxHybridAnchor m_Hybrid;
        private uint m_LastSimulatedStep;
        private string m_PreviousCaseId = string.Empty;
        private RenderingRegressionExecutionPath m_PreviousPath =
            (RenderingRegressionExecutionPath)(-1);

        private int m_ConfiguredInstanceCount = 1;

        public bool UsesEntitiesGraphics => false;
        public int ConfiguredInstanceCount => m_ConfiguredInstanceCount;
        public int EntityCount => m_Hybrid != null ? m_Hybrid.EntityCount : 0;
        public bool IsReady => effects.Length > 0;
        public int ActiveEffectCount
        {
            get
            {
                int count = 0;
                foreach (VisualEffect effect in effects)
                {
                    if (effect != null && effect.gameObject.activeInHierarchy) count++;
                }
                return count;
            }
        }
        public int AliveParticleCount
        {
            get
            {
                int count = 0;
                foreach (VisualEffect effect in effects)
                {
                    if (effect != null && effect.gameObject.activeInHierarchy)
                    {
                        count += effect.aliveParticleCount;
                    }
                }
                return count;
            }
        }
        public uint SimulationGeneration { get; private set; }
        public uint LastSimulatedStep => m_LastSimulatedStep;
        public uint LastStepIndex { get; private set; }
        public Omni.Logical.Position3 CurrentAnchor { get; private set; } =
            Omni.Logical.Position3.Zero;
        public Omni.Logical.Position3 PreviousAnchor { get; private set; } =
            Omni.Logical.Position3.Zero;

        public void Configure(
            RenderingRegressionRuntimeController runtimeController,
            VisualEffect[] visualEffects)
        {
            controller = runtimeController;
            effects = visualEffects ?? Array.Empty<VisualEffect>();
        }

        public bool ConfigureInstanceCount(int instanceCount, out string reason)
        {
            if (instanceCount <= 0 || instanceCount > 100_000)
            {
                reason = "VFX particle count must be in the range 1..100000.";
                return false;
            }
            m_ConfiguredInstanceCount = instanceCount;
            bool applied = instanceCount == 1;
            string[] propertyNames = { "ParticleCount", "Capacity", "SpawnCount" };
            foreach (VisualEffect effect in effects)
            {
                if (effect == null) continue;
                foreach (string propertyName in propertyNames)
                {
                    int propertyId = Shader.PropertyToID(propertyName);
                    if (!effect.HasUInt(propertyId)) continue;
                    effect.SetUInt(propertyId, unchecked((uint)instanceCount));
                    applied = true;
                }
            }
            reason = applied
                ? string.Empty
                : "The selected VFX Graph exposes no ParticleCount/Capacity/SpawnCount property.";
            return applied;
        }

        private void OnEnable()
        {
            if (m_Hybrid != null)
            {
                return;
            }
            // Entities が無い環境では登録が無く、Hybrid 経路は Unsupported になります。
            m_Hybrid = RenderingRegressionExecutionBackends.VfxHybridAnchorFactory?.Invoke();
        }

        private void Update()
        {
            if (!IsReady || controller == null)
            {
                return;
            }

            RenderingRegressionExecutionPath path = controller.ExecutionPath;
            string caseId = controller.SelectedCaseId;
            uint seed = controller.TryGetExecutionContext(
                out RenderingRegressionExecutionContext context)
                ? unchecked((uint)context.Seed)
                : 0x4f4d4e49U;
            if (path != m_PreviousPath || caseId != m_PreviousCaseId)
            {
                ResetEffects(path, seed);
                m_PreviousPath = path;
                m_PreviousCaseId = caseId;
            }

            if (path != RenderingRegressionExecutionPath.VfxMonoBehaviour &&
                path != RenderingRegressionExecutionPath.EcsVfxHybrid)
            {
                SetPaused(true);
                return;
            }

            SetPaused(true);
            if (!controller.TryGetExecutionContext(out context) ||
                !TryCreateAnchorInputs(in context,
                    out Omni.Logical.Position3 anchorCenter,
                    out Omni.Logical.Scalar amplitude,
                    out Omni.Logical.Scalar particleSize))
            {
                return;
            }
            uint targetStep = controller.Clock.StepIndex;
            if (path == RenderingRegressionExecutionPath.EcsVfxHybrid)
            {
                if (m_Hybrid == null)
                {
                    return;
                }
                var input = new RenderingRegressionVfxHybridInput
                {
                    TimeSeconds = controller.Clock.TimeSeconds,
                    StepIndex = targetStep,
                    Seed = seed,
                    AnchorCenter = anchorCenter,
                    TranslationAmplitude = amplitude,
                };
                if (!m_Hybrid.TryStep(in input, out RenderingRegressionVfxHybridState state))
                {
                    return;
                }
                targetStep = state.StepIndex;
                seed = state.Seed;
                PreviousAnchor = state.HistoryValid
                    ? state.PreviousAnchor : state.CurrentAnchor;
                CurrentAnchor = state.CurrentAnchor;
            }
            else
            {
                PreviousAnchor = CurrentAnchor;
                if (!RenderingRegressionVfxAnchor.TryEvaluate(
                        controller.Clock.TimeSeconds, anchorCenter, amplitude,
                        out Omni.Logical.Position3 monoAnchor))
                {
                    return;
                }
                CurrentAnchor = monoAnchor;
            }

            Omni.Logical.Position3 appliedAnchor = CurrentAnchor;
            ApplyAnchorAndSize(in appliedAnchor, context.Diameter, particleSize);

            uint steps = targetStep >= m_LastSimulatedStep
                ? targetStep - m_LastSimulatedStep
                : 0U;
            if (targetStep < m_LastSimulatedStep)
            {
                ResetEffects(path, seed);
                steps = targetStep;
            }
            if (steps == 0)
            {
                return;
            }

            float delta = (float)controller.FixedDeltaSeconds;
            for (int index = 0; index < effects.Length; index++)
            {
                VisualEffect effect = effects[index];
                if (effect == null || !effect.gameObject.activeSelf) continue;
                effect.startSeed = seed;
                effect.resetSeedOnPlay = false;
                effect.Simulate(delta, steps);
            }
            m_LastSimulatedStep = targetStep;
            LastStepIndex = targetStep;
        }

        private void ApplyAnchorAndSize(
            in Omni.Logical.Position3 anchor,
            Omni.Logical.Scalar diameter,
            Omni.Logical.Scalar particleSize)
        {
            for (int index = 0; index < effects.Length; index++)
            {
                VisualEffect effect = effects[index];
                if (effect == null || !effect.gameObject.activeSelf) continue;
                Omni.Logical.Transform logical =
                    effect.GetComponent<Omni.Logical.Transform>();
                if (logical == null)
                {
                    Debug.LogError("VFX fixture is missing its generated LogicalTransform.", effect);
                    continue;
                }
                logical.LocalPosition = anchor.Value;
                // Decal Graphは受け面（Graph原点の単位球のSkinned Mesh）を囲む範囲へ投影体積を置きます。
                // Effect全体を粒子寸法へ縮小すると受け面・Emitter範囲まで同時に縮み、
                // Anchor/範囲/粒子寸法を分離する契約に反します。検証用Decal Graphは
                // 1 Graph unit = D とし、Graph内の決定的な相対サイズを粒子寸法にします。
                // soft particle fixtureも直径Dにします。0.05Dの粒子は画面上で数画素になり、
                // 受け面に重なる画素から不透明度を読めないためです。
                Omni.Logical.Scalar presentationScale = particleSize;
                if (string.Equals(effect.gameObject.name, "VFX_LitDecal", StringComparison.Ordinal) ||
                    string.Equals(effect.gameObject.name, RenderingRegressionSoftParticleFixture.FixtureName,
                        StringComparison.Ordinal))
                {
                    presentationScale = diameter;
                }
                logical.LocalScale = new Omni.Logical.Vector3(
                    presentationScale, presentationScale, presentationScale);
                logical.SyncUnityTransform();
                SetFloatIfPresent(effect, "EmitterRange", 1f);
                SetFloatIfPresent(effect, "ParticleSize", 1f);
                // soft particleの薄める距離は世界単位なので、Effectの縮尺を掛けてGraph単位にそろえます。
                if (presentationScale.TryToFloat(out float scale))
                {
                    SetFloatIfPresent(effect, RenderingRegressionSoftParticleFixture.FadeDistanceProperty,
                        scale * RenderingRegressionSoftParticleFixture.FadeDistance);
                }
            }
        }

        private static void SetFloatIfPresent(VisualEffect effect, string name, float value)
        {
            int id = Shader.PropertyToID(name);
            if (effect.HasFloat(id)) effect.SetFloat(id, value);
        }

        private static bool TryCreateAnchorInputs(
            in RenderingRegressionExecutionContext context,
            out Omni.Logical.Position3 center,
            out Omni.Logical.Scalar amplitude,
            out Omni.Logical.Scalar particleSize)
        {
            center = Omni.Logical.Position3.Zero;
            amplitude = Omni.Logical.Scalar.Zero;
            particleSize = Omni.Logical.Scalar.One;
            return TryScale(context.Diameter, 0.2f, out Omni.Logical.Scalar y) &&
                TryScale(context.Diameter, 8f, out Omni.Logical.Scalar z) &&
                TryScale(context.Diameter, 0.25f, out amplitude) &&
                TryScale(context.Diameter, 0.05f, out particleSize) &&
                AssignCenter(y, z, out center);
        }

        private static bool TryScale(
            in Omni.Logical.Scalar value,
            float multiplier,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Scalar.TryFromFloat(
                       multiplier, out Omni.Logical.Scalar factor) &&
                Omni.Logical.Scalar.TryMultiply(value, factor, out result);
        }

        private static bool AssignCenter(
            Omni.Logical.Scalar y,
            Omni.Logical.Scalar z,
            out Omni.Logical.Position3 center)
        {
            center = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Omni.Logical.Scalar.Zero, y, z));
            return true;
        }

        private void ResetEffects(RenderingRegressionExecutionPath path, uint seed)
        {
            m_LastSimulatedStep = 0U;
            SimulationGeneration = SimulationGeneration == uint.MaxValue
                ? 1U : SimulationGeneration + 1U;
            PreviousAnchor = Omni.Logical.Position3.Zero;
            CurrentAnchor = Omni.Logical.Position3.Zero;
            m_Hybrid?.Reset();
            for (int index = 0; index < effects.Length; index++)
            {
                VisualEffect effect = effects[index];
                if (effect == null) continue;
                bool selected = controller != null &&
                    string.Equals(effect.gameObject.name,
                        GetSelectedVfxFixture(controller.SelectedCaseId),
                        StringComparison.Ordinal);
                effect.gameObject.SetActive(selected);
                effect.startSeed = seed;
                effect.resetSeedOnPlay = false;
                effect.Reinit();
                effect.pause = true;
            }
        }

        private static string GetSelectedVfxFixture(string caseId)
        {
            RenderingRegressionCase selected = null;
            foreach (RenderingRegressionCase candidate in RenderingRegressionDefaults.CreateCases())
            {
                if (string.Equals(candidate.id, caseId, StringComparison.Ordinal))
                {
                    selected = candidate;
                    break;
                }
            }
            return selected != null && selected.fixtureId.StartsWith("VFX_", StringComparison.Ordinal)
                ? selected.fixtureId
                : "VFX_Quad";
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
            m_Hybrid?.Dispose();
            m_Hybrid = null;
            LastStepIndex = 0U;
        }
    }
}
