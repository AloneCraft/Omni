using Omni;
using Omni.Core;
using TMPro;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// 固定小数点のLogicalTransformへSphere列を生成する論理座標版です。
/// CameraCombinationVerificationのLogicalTransformを持つRootへ直接付与します。
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(LogicalTransform))]
public sealed class LogicalCreateSphere : CreateSphereBehaviour
{
    [SerializeField] private Material Material;
    [SerializeField] private int Count = 20;
    [SerializeField] private LogicalScalarField InitialDiameter = LogicalScalarField.FromExactString("0.0009765625");
    [SerializeField] private LogicalScalarField InitialDistance = LogicalScalarField.FromExactString("3");

    // 未設定（null）ならラベルは作りません。対数(Radial)表示でも球と一致させたい場合は、
    // LabelMaterial に Omni で対数変換済みのマテリアルを割り当ててください。
    [SerializeField] private TMP_FontAsset LabelFont;
    [SerializeField] private Material LabelMaterial;

    private readonly Generator m_Generator = new();

    protected override bool TryRegenerate(out string reason)
    {
        m_Generator.SetInitialValues(InitialDiameter, InitialDistance);
        return m_Generator.Regenerate(transform, Material, Count, LabelFont, LabelMaterial, out reason);
    }

    /// <summary>論理座標Sphere列の固定小数点状態計算とLogicalTransform反映を担う非Unity共通ロジックです。</summary>
    internal sealed class Generator : CreateSphere<Generator.State>
    {
        internal readonly struct State
        {
            internal readonly LogicalScalar Diameter;
            internal readonly LogicalScalar Distance;

            internal State(LogicalScalar diameter, LogicalScalar distance)
            {
                Diameter = diameter;
                Distance = distance;
            }
        }

        private LogicalScalar m_InitialDiameter=LogicalScalar.Zero;
        private LogicalScalar m_InitialDistance=LogicalScalar.Zero;

        internal void SetInitialValues(LogicalScalar initialDiameter, LogicalScalar initialDistance)
        {
            m_InitialDiameter=initialDiameter;
            m_InitialDistance=initialDistance;
        }

        protected override bool CanGenerate(Transform root, out string reason)
        {
            if (!root.TryGetComponent(out LogicalTransform _))
            {
                reason = "LogicalCreateSphereにはRootのLogicalTransformが必要です。";
                return false;
            }

            reason = null;
            return true;
        }

        protected override bool TryCreateInitialState(out State state)
        {
            state=default;
            return !m_InitialDiameter.IsZero&&!m_InitialDiameter.IsNegative&&
                !m_InitialDistance.IsNegative&&
                AssignState(m_InitialDiameter, m_InitialDistance, out state);
        }

        protected override bool TryApplyState(Transform child, in State state, out string displayName)
        {
            displayName = null;
            if (child == null || state.Diameter.IsZero || state.Diameter.IsNegative || state.Distance.IsNegative)
            {
                return false;
            }

            if (!child.TryGetComponent(out LogicalTransform logicalTransform))
            {
                logicalTransform = child.gameObject.AddComponent<LogicalTransform>();
            }

            logicalTransform.ExactLocalPosition = new LogicalVector3(
                LogicalScalar.Zero, LogicalScalar.Zero, state.Distance);
            logicalTransform.ExactLocalRotation = LogicalQuaternion.Identity;
            logicalTransform.ExactLocalUniformScale = state.Diameter;
            logicalTransform.SyncUnityTransform();
            displayName = $"直径{state.Diameter.ToExactString()}m,距離{state.Distance.ToExactString()}m";
            return true;
        }

        protected override bool TryAdvance(in State state, out State nextState)
        {
            nextState = default;
            return LogicalScalar.TryParseExact("1.5", out LogicalScalar gapFactor) &&
                LogicalScalar.TryParseExact("2", out LogicalScalar growthRatio) &&
                LogicalScalar.TryMultiply(state.Diameter, gapFactor, out LogicalScalar gap) &&
                LogicalScalar.TryAdd(state.Distance, gap, out LogicalScalar nextDistance) &&
                LogicalScalar.TryMultiply(state.Diameter, growthRatio, out LogicalScalar nextDiameter) &&
                !nextDiameter.IsZero && !nextDiameter.IsNegative &&
                AssignState(nextDiameter, nextDistance, out nextState);
        }

        protected override void ApplyRootTilt(Transform root)
        {
            base.ApplyRootTilt(root);
            if (!root.TryGetComponent(out LogicalTransform logicalTransform))
            {
                return;
            }

            Quaternion rotation = root.localRotation;
            logicalTransform.LogicalLocalRotation = new quaternion(
                rotation.x, rotation.y, rotation.z, rotation.w);
            logicalTransform.SyncUnityTransform();
        }

        private static bool AssignState(LogicalScalar diameter, LogicalScalar distance, out State state)
        {
            state = new State(diameter, distance);
            return true;
        }
    }
}