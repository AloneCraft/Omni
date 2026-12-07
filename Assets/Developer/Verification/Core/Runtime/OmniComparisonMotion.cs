using System;
using UnityEngine;
using L = Omni.Logical;

namespace Omni.Verification
{
    /// <summary>同じ時刻に、標準列と対数列の対象を横に往復させます。</summary>
    public sealed class OmniComparisonMotion : MonoBehaviour
    {
        [SerializeField] private Transform m_Standard;
        [SerializeField] private L.Transform m_Logarithmic;
        [SerializeField] private double m_Travel;
        private Vector3 m_StandardOrigin;
        private L.Vector3 m_LogicalOrigin;
        private bool m_HasOrigin;

        public double Travel => m_Travel;

        internal static double ProgressAt(double seconds) =>
            1 - Math.Abs(2 * Math.Clamp(seconds, 0, 1) - 1);

        internal void Configure(Transform standard, L.Transform logarithmic, double travel)
        {
            m_Standard = standard;
            m_Logarithmic = logarithmic;
            m_Travel = travel;
        }

        internal void SetComparisonTime(double seconds)
        {
            if (!m_HasOrigin)
            {
                m_StandardOrigin = m_Standard.localPosition;
                m_LogicalOrigin = m_Logarithmic.LocalPosition;
                m_HasOrigin = true;
            }

            double offset = m_Travel * ProgressAt(seconds);
            if (!L.Scalar.TryFromDouble(offset, out var delta) ||
                !L.Scalar.TryAdd(m_LogicalOrigin.X, delta, out var x))
                throw new InvalidOperationException("比較対象の横移動を論理座標で表せません。");
            m_Standard.localPosition = m_StandardOrigin + new Vector3((float)offset, 0, 0);
            m_Logarithmic.LocalPosition = new L.Vector3(x, m_LogicalOrigin.Y, m_LogicalOrigin.Z);
            m_Logarithmic.SyncUnityTransform();
            if (Omni.BatchRendering.RadialSceneBatchRendererService.IsActive)
                Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
        }

        private void OnDisable()
        {
            if (m_HasOrigin && m_Standard != null && m_Logarithmic != null) SetComparisonTime(0);
        }
    }
}
