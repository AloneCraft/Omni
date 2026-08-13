using TMPro;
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

    // 未設定（null）ならラベルは作りません。対数(Radial)表示でも球と一致させたい場合は、
    // LabelMaterial に Omni で対数変換済みのマテリアルを割り当ててください。
    [SerializeField] private TMP_FontAsset LabelFont;
    [SerializeField] private Material LabelMaterial;

    private readonly Generator m_Generator = new();

    protected override bool TryRegenerate(out string reason)
    {
        m_Generator.SetInitialValues(InitialDiameter, InitialDistance, GrowthRatio);
        return m_Generator.Regenerate(transform, Material, Count, LabelFont, LabelMaterial, out reason);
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

        internal void SetInitialValues(float initialDiameter, float initialDistance, float growthRatio)
        {
            m_InitialDiameter = initialDiameter;
            m_InitialDistance = initialDistance;
            m_GrowthRatio = growthRatio;
        }

        protected override float GrowthRatio => m_GrowthRatio;

        protected override bool CanGenerate(Transform root, out string reason)
        {
            if (root.TryGetComponent(out Omni.LogicalTransform _))
            {
                reason = "RootにLogicalTransformがあるため、FloatCreateSphereでは生成できません。";
                return false;
            }

            for (int index = 0; index < root.childCount; index++)
            {
                if (root.GetChild(index).TryGetComponent(out Omni.LogicalTransform _))
                {
                    reason = "管理対象の子SphereがLogicalTransformを持つため、FloatCreateSphereでは生成できません。";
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

        protected override bool TryApplyState(Transform child, in State state, out string displayName)
        {
            displayName = null;
            if (child == null || float.IsNaN(state.Diameter) || float.IsInfinity(state.Diameter) ||
                float.IsNaN(state.Distance) || float.IsInfinity(state.Distance) || state.Diameter <= 0f)
            {
                return false;
            }

            child.localPosition = new Vector3(0f, 0f, state.Distance);
            child.localRotation = Quaternion.identity;
            child.localScale = Vector3.one * state.Diameter;
            displayName = $"直径{state.Diameter}m,距離{state.Distance}m";
            return true;
        }

        protected override bool TryAdvance(in State state, out State nextState)
        {
            nextState = new State(
                state.Diameter * GrowthRatio,
                state.Distance + state.Diameter * GapFactor);
            return !float.IsNaN(nextState.Diameter) && !float.IsInfinity(nextState.Diameter) &&
                !float.IsNaN(nextState.Distance) && !float.IsInfinity(nextState.Distance);
        }
    }
}
