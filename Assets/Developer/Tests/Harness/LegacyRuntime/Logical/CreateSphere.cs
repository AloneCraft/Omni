using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEngine;
namespace Omni.Logical
{
    /// <summary>
    /// 固定小数点のLogicalTransformへSphere列を生成する論理座標版です。
    /// CameraCombinationVerificationのLogicalTransformを持つRootへ直接付与します。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Omni.Logical.Transform))]
    [global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "", sourceAssembly: null, sourceClassName: "LogicalCreateSphere")]
    public sealed class CreateSphere : CreateSphereBehaviour
    {
        [SerializeField]
        private Material Material;
        [SerializeField]
        private int Count = 20;
        [SerializeField]
        private Omni.Logical.ScalarField InitialDiameter = Omni.Logical.ScalarField.FromString("0.0009765625");
        [SerializeField]
        private Omni.Logical.ScalarField InitialDistance = Omni.Logical.ScalarField.FromString("3");
        [SerializeField]
        private Omni.Logical.ScalarField GrowthRatio = Omni.Logical.ScalarField.FromString("2");
        // 0ならGrowthRatioに関わらず隣接する球が接触します。1にすると前の球の直径1個分の
        // すき間が空きます。
        [SerializeField]
        private Omni.Logical.ScalarField Gap = Omni.Logical.ScalarField.FromString("0");
        // 各Sphereとして生成するPrefabです。
        [SerializeField]
        private GameObject Prefab;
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
                internal readonly Omni.Logical.Scalar Diameter;
                internal readonly Omni.Logical.Scalar Distance;
                internal State(Omni.Logical.Scalar diameter, Omni.Logical.Scalar distance)
                {
                    Diameter = diameter;
                    Distance = distance;
                }
            }

            // 旧CreateShpereもこのGeneratorを直接使うため、setterが呼ばれない互換経路では
            // LogicalCreateSphereのInspector既定値から生成します。
            private Omni.Logical.Scalar m_InitialDiameter = ParseDefault("0.0009765625");
            private Omni.Logical.Scalar m_InitialDistance = ParseDefault("3");
            private Omni.Logical.Scalar m_GrowthRatio = ParseDefault("2");
            private Omni.Logical.Scalar m_Gap = Omni.Logical.Scalar.Zero;
            internal void SetInitialValues(Omni.Logical.Scalar initialDiameter, Omni.Logical.Scalar initialDistance, Omni.Logical.Scalar growthRatio, Omni.Logical.Scalar gap)
            {
                m_InitialDiameter = initialDiameter;
                m_InitialDistance = initialDistance;
                m_GrowthRatio = growthRatio;
                m_Gap = gap;
            }

            /// <summary>旧CreateShpere互換経路専用です。<see cref = "SetInitialValues"/>と併用しないでください。</summary>
            internal void SetGap(Omni.Logical.Scalar gap)
            {
                m_Gap = gap;
            }

            protected override bool CanGenerate(global::UnityEngine.Transform root, out string reason)
            {
                if (!root.TryGetComponent(out Omni.Logical.Transform _))
                {
                    reason = OmniL10n.Tr("LogicalCreateSphere requires Root to have a LogicalTransform.");
                    return false;
                }

                reason = null;
                return true;
            }

            protected override bool TryCreateInitialState(out State state)
            {
                state = default;
                return !m_InitialDiameter.IsZero && !m_InitialDiameter.IsNegative && !m_InitialDistance.IsNegative && AssignState(m_InitialDiameter, m_InitialDistance, out state);
            }

            protected override bool TryApplyState(global::UnityEngine.Transform child, in State state, out string displayName, out string labelText)
            {
                displayName = null;
                labelText = null;
                if (child == null || state.Diameter.IsZero || state.Diameter.IsNegative || state.Distance.IsNegative)
                {
                    return false;
                }

                if (!child.TryGetComponent(out Omni.Logical.Transform logicalTransform))
                {
                    logicalTransform = AddGeneratedComponent<Omni.Logical.Transform>(child.gameObject);
                }

                logicalTransform.LocalPosition = new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, state.Distance);
                logicalTransform.LocalRotation = Omni.Logical.Quaternion.Identity;
                logicalTransform.LocalScale = new Omni.Logical.Vector3(state.Diameter, state.Diameter, state.Diameter);
                logicalTransform.SyncUnityTransform();
                if (!TryFormatSphereName(state.Diameter, state.Distance, out displayName))
                {
                    return false;
                }
                labelText = $"{state.Diameter.ToString()}m\n{state.Distance.ToString()}m";
                return true;
            }

            protected override bool TryAdvance(in State state, out State nextState)
            {
                nextState = default;
                // (1+GrowthRatio)/2 は隣接する球が接触する(surface-to-surface gap=0)ための
                // 距離増分係数です。m_Gapはこれに上乗せする追加のすき間(前の球の直径に対する倍率)です。
                return Omni.Logical.Scalar.TryAdd(Omni.Logical.Scalar.One, m_GrowthRatio, out Omni.Logical.Scalar onePlusGrowth) && Omni.Logical.Scalar.TryParse("0.5", out Omni.Logical.Scalar half) && Omni.Logical.Scalar.TryMultiply(onePlusGrowth, half, out Omni.Logical.Scalar contactFactor) && Omni.Logical.Scalar.TryAdd(contactFactor, m_Gap, out Omni.Logical.Scalar distanceFactor) && Omni.Logical.Scalar.TryMultiply(state.Diameter, distanceFactor, out Omni.Logical.Scalar advance) && Omni.Logical.Scalar.TryAdd(state.Distance, advance, out Omni.Logical.Scalar nextDistance) && Omni.Logical.Scalar.TryMultiply(state.Diameter, m_GrowthRatio, out Omni.Logical.Scalar nextDiameter) && !nextDiameter.IsZero && !nextDiameter.IsNegative && AssignState(nextDiameter, nextDistance, out nextState);
            }

            protected override void ApplyRootTilt(global::UnityEngine.Transform root)
            {
                if (!root.TryGetComponent(out Omni.Logical.Transform logicalTransform))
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
                global::UnityEngine.Vector3 tangentDirection = new(0f, Mathf.Sin(theta), Mathf.Cos(theta));
                global::UnityEngine.Vector3 targetDirection = new(0f, 0f, Mathf.Cos(theta));
                global::UnityEngine.Quaternion rotation = global::UnityEngine.Quaternion.FromToRotation(tangentDirection, targetDirection);
                if (Omni.Logical.Quaternion.TryFromFloat4(rotation.x, rotation.y, rotation.z, rotation.w, out Omni.Logical.Quaternion logicalRotation))
                {
                    logicalTransform.LocalRotation = logicalRotation;
                }

                logicalTransform.SyncUnityTransform();
            }

            private static Omni.Logical.Scalar ParseDefault(string text) => Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value) ? value : Omni.Logical.Scalar.Zero;
            private static bool AssignState(Omni.Logical.Scalar diameter, Omni.Logical.Scalar distance, out State state)
            {
                state = new State(diameter, distance);
                return true;
            }
        }
    }
}
