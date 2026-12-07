using Omni.Localization;
using UnityEngine;

/// <summary>
/// Unityのfloat TransformだけでSphere列を生成する通常座標版です。
/// CameraCombinationVerificationのLogicalTransformを持たないRootへ直接付与します。
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class FloatCreateSphere : CreateSphereBehaviour
{
    [SerializeField] private Material Material;
    [SerializeField] private int Count = 20;
    [SerializeField] private float InitialDiameter = 0.001f;
    [SerializeField] private float InitialDistance = 3f;
    [SerializeField] private float GrowthRatio = 2f;

    // 0ならGrowthRatioに関わらず隣接する球が接触します。1にすると前の球の直径1個分の
    // すき間が空きます。
    [SerializeField] private float Gap = 0f;

    // 各Sphereとして生成するPrefabです。
    [SerializeField] private GameObject Prefab;

    private readonly Generator m_Generator = new();

    protected override bool TryRegenerate(out string reason)
    {
        m_Generator.SetInitialValues(InitialDiameter, InitialDistance, GrowthRatio, Gap);
        m_Generator.SetPrefab(Prefab);
        return m_Generator.Regenerate(transform, Material, Count, out reason);
    }

    /// <summary>float座標Sphere列の状態計算とTransform反映を担う非Unity共通ロジックです。</summary>
    internal sealed class Generator : CreateSphere<Generator.State>
    {
        internal readonly struct State
        {
            internal readonly float Diameter;
            internal readonly float Distance;

            internal State(float diameter, float distance)
            {
                Diameter = diameter;
                Distance = distance;
            }
        }

        // 旧CreateShpereもこのGeneratorを直接使うため、setterが呼ばれない互換経路では
        // 従来の既定値から生成できるようにしておきます。
        private float m_InitialDiameter = InitialFloatDiameter;
        private float m_InitialDistance = InitialFloatDistance;
        private float m_GrowthRatio = DefaultGrowthRatio;
        private float m_Gap;

        internal void SetInitialValues(float initialDiameter, float initialDistance, float growthRatio, float gap)
        {
            m_InitialDiameter = initialDiameter;
            m_InitialDistance = initialDistance;
            m_GrowthRatio = growthRatio;
            m_Gap = gap;
        }

        /// <summary>旧CreateShpere互換経路専用です。<see cref="SetInitialValues"/>と併用しないでください。</summary>
        internal void SetGap(float gap)
        {
            m_Gap = gap;
        }

        protected override float GrowthRatio => m_GrowthRatio;

        protected override bool CanGenerate(Transform root, out string reason)
        {
            if (root.TryGetComponent(out Omni.Logical.Transform _))
            {
                reason = OmniL10n.Tr("Cannot generate with FloatCreateSphere because Root has a LogicalTransform.");
                return false;
            }

            for (int index = 0; index < root.childCount; index++)
            {
                if (root.GetChild(index).TryGetComponent(out Omni.Logical.Transform _))
                {
                    reason = OmniL10n.Tr("Cannot generate with FloatCreateSphere because a managed child Sphere has a LogicalTransform.");
                    return false;
                }
            }

            reason = null;
            return true;
        }

        protected override bool TryCreateInitialState(out State state)
        {
            state = new State(m_InitialDiameter, m_InitialDistance);
            return !float.IsNaN(state.Diameter) && !float.IsInfinity(state.Diameter) &&
                !float.IsNaN(state.Distance) && !float.IsInfinity(state.Distance) &&
                state.Diameter > 0f && state.Distance >= 0f;
        }

        protected override bool TryApplyState(
            Transform child, in State state, out string displayName, out string labelText)
        {
            displayName = null;
            labelText = null;
            if (child == null || float.IsNaN(state.Diameter) || float.IsInfinity(state.Diameter) ||
                float.IsNaN(state.Distance) || float.IsInfinity(state.Distance) || state.Diameter <= 0f)
            {
                return false;
            }

            child.localPosition = new Vector3(0f, 0f, state.Distance);
            child.localRotation = Quaternion.identity;
            child.localScale = Vector3.one * state.Diameter;
            if (!TryFormatSphereName(state.Diameter, state.Distance, out displayName))
            {
                return false;
            }
            labelText = $"{state.Diameter}m\n{state.Distance}m";
            return true;
        }

        protected override bool TryAdvance(in State state, out State nextState)
        {
            // (1+GrowthRatio)/2 は隣接する球が接触する(surface-to-surface gap=0)ための
            // 距離増分係数です。Gapはこれに上乗せする追加のすき間(前の球の直径に対する倍率)です。
            float distanceFactor = (1f + GrowthRatio) / 2f + m_Gap;
            nextState = new State(
                state.Diameter * GrowthRatio,
                state.Distance + state.Diameter * distanceFactor);
            return !float.IsNaN(nextState.Diameter) && !float.IsInfinity(nextState.Diameter) &&
                !float.IsNaN(nextState.Distance) && !float.IsInfinity(nextState.Distance);
        }
    }
}
