using Omni;
using Omni.Core;
using Omni.Localization;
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
    [SerializeField] private LogicalScalarField InitialDiameter = LogicalScalarField.FromString("0.0009765625");
    [SerializeField] private LogicalScalarField InitialDistance = LogicalScalarField.FromString("3");
    [SerializeField] private LogicalScalarField GrowthRatio = LogicalScalarField.FromString("2");

    // 0ならGrowthRatioに関わらず隣接する球が接触します。1にすると前の球の直径1個分の
    // すき間が空きます。
    [SerializeField] private LogicalScalarField Gap = LogicalScalarField.FromString("0");

    // 各Sphereとして生成するPrefabです。
    [SerializeField] private GameObject Prefab;

    private readonly Generator m_Generator = new();

    protected override bool TryRegenerate(out string reason)
    {
        m_Generator.SetInitialValues(InitialDiameter, InitialDistance, GrowthRatio, Gap);
        m_Generator.SetPrefab(Prefab);
        return m_Generator.Regenerate(transform, Material, Count, out reason);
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

        // 旧CreateShpereもこのGeneratorを直接使うため、setterが呼ばれない互換経路では
        // LogicalCreateSphereのInspector既定値から生成します。
        private LogicalScalar m_InitialDiameter = ParseDefault("0.0009765625");
        private LogicalScalar m_InitialDistance = ParseDefault("3");
        private LogicalScalar m_GrowthRatio = ParseDefault("2");
        private LogicalScalar m_Gap = LogicalScalar.Zero;

        internal void SetInitialValues(
            LogicalScalar initialDiameter, LogicalScalar initialDistance, LogicalScalar growthRatio, LogicalScalar gap)
        {
            m_InitialDiameter=initialDiameter;
            m_InitialDistance=initialDistance;
            m_GrowthRatio=growthRatio;
            m_Gap=gap;
        }

        /// <summary>旧CreateShpere互換経路専用です。<see cref="SetInitialValues"/>と併用しないでください。</summary>
        internal void SetGap(LogicalScalar gap)
        {
            m_Gap = gap;
        }

        protected override bool CanGenerate(Transform root, out string reason)
        {
            if (!root.TryGetComponent(out LogicalTransform _))
            {
                reason = OmniL10n.Tr("LogicalCreateSphere requires Root to have a LogicalTransform.");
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

        protected override bool TryApplyState(
            Transform child, in State state, out string displayName, out string labelText)
        {
            displayName = null;
            labelText = null;
            if (child == null || state.Diameter.IsZero || state.Diameter.IsNegative || state.Distance.IsNegative)
            {
                return false;
            }

            if (!child.TryGetComponent(out LogicalTransform logicalTransform))
            {
                logicalTransform = child.gameObject.AddComponent<LogicalTransform>();
            }

            logicalTransform.LocalPosition = new LogicalVector3(
                LogicalScalar.Zero, LogicalScalar.Zero, state.Distance);
            logicalTransform.LocalRotation = LogicalQuaternion.Identity;
            logicalTransform.LocalScale =
                new LogicalVector3(state.Diameter, state.Diameter, state.Diameter);
            logicalTransform.SyncUnityTransform();
            displayName = OmniL10n.Tr(
                "Diameter {0}m, Distance {1}m", state.Diameter.ToString(), state.Distance.ToString());
            labelText = $"{state.Diameter.ToString()}m\n{state.Distance.ToString()}m";
            return true;
        }

        protected override bool TryAdvance(in State state, out State nextState)
        {
            nextState = default;

            // (1+GrowthRatio)/2 は隣接する球が接触する(surface-to-surface gap=0)ための
            // 距離増分係数です。m_Gapはこれに上乗せする追加のすき間(前の球の直径に対する倍率)です。
            return LogicalScalar.TryAdd(LogicalScalar.One, m_GrowthRatio, out LogicalScalar onePlusGrowth) &&
                LogicalScalar.TryParse("0.5", out LogicalScalar half) &&
                LogicalScalar.TryMultiply(onePlusGrowth, half, out LogicalScalar contactFactor) &&
                LogicalScalar.TryAdd(contactFactor, m_Gap, out LogicalScalar distanceFactor) &&
                LogicalScalar.TryMultiply(state.Diameter, distanceFactor, out LogicalScalar advance) &&
                LogicalScalar.TryAdd(state.Distance, advance, out LogicalScalar nextDistance) &&
                LogicalScalar.TryMultiply(state.Diameter, m_GrowthRatio, out LogicalScalar nextDiameter) &&
                !nextDiameter.IsZero && !nextDiameter.IsNegative &&
                AssignState(nextDiameter, nextDistance, out nextState);
        }

        protected override void ApplyRootTilt(Transform root)
        {
            if (!root.TryGetComponent(out LogicalTransform logicalTransform))
            {
                return;
            }

            // Transformへ先に書くとLogicalTransformの単一書き手不変条件を破るため、
            // 共通式から回転を求めてLogicalTransformだけへ設定します。
            if (!m_GrowthRatio.TryToFloat(out float growthRatio))
            {
                return;
            }
            float limitRatio = Mathf.Clamp((growthRatio - 1f) / (growthRatio + 1f), -1f, 1f);
            float theta = Mathf.Asin(limitRatio);
            Vector3 tangentDirection = new(0f, Mathf.Sin(theta), Mathf.Cos(theta));
            Vector3 targetDirection = new(0f, 0f, Mathf.Cos(theta));
            Quaternion rotation = Quaternion.FromToRotation(tangentDirection, targetDirection);
            if (LogicalQuaternion.TryFromFloat4(
                    rotation.x, rotation.y, rotation.z, rotation.w, out LogicalQuaternion logicalRotation))
            {
                logicalTransform.LocalRotation = logicalRotation;
            }

            logicalTransform.SyncUnityTransform();
        }

        private static LogicalScalar ParseDefault(string text) =>
            LogicalScalar.TryParse(text, out LogicalScalar value)
                ? value
                : LogicalScalar.Zero;

        private static bool AssignState(LogicalScalar diameter, LogicalScalar distance, out State state)
        {
            state = new State(diameter, distance);
            return true;
        }
    }
}
