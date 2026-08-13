using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 同じGameObjectの<see cref="LogicalTransform"/>の論理値（正本）を直接見て
    /// Float Originを自動リベースします。<see cref="LogicalFloatMove"/>のような
    /// Logical系のツールでこのオブジェクト自身を動かしたい場合に使います。
    /// <para>
    /// <see cref="LogicalTransform"/>が書く<c>transform.position</c>を経由せず、
    /// <see cref="LogicalTransform.TryGetWorldLogical"/>で論理値をそのまま読むため、
    /// 「自分が書いた結果を読み返してOriginを動かす」循環が起きません
    /// （<see cref="FloatOriginFocus"/>との違いはこの1点だけです）。
    /// </para>
    /// </summary>
    [RequireComponent(typeof(LogicalTransform))]
    [AddComponentMenu("Omni/Logical Origin Focus")]
    public sealed class LogicalOriginFocus : OriginFocus
    {
        private LogicalTransform m_LogicalTransform;

        protected override void OnEnable()
        {
            m_LogicalTransform = GetComponent<LogicalTransform>();
            base.OnEnable();
        }

        protected override double3 ResolveLogicalFocus()
        {
            return m_LogicalTransform != null &&
                m_LogicalTransform.TryGetWorldLogicalTrs(
                    out double3 world, out quaternion _, out double3 _)
                ? world
                : double3.zero;
        }
    }
}
