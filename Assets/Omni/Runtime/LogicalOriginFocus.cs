using Omni.Core;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 同じGameObjectの<see cref="LogicalTransform"/>の論理値（正本）を直接見て
    /// Float Originを自動リベースします。論理座標を直接操作するツールで
    /// このオブジェクト自身を動かしたい場合に使います。
    /// <para>
    /// <see cref="LogicalTransform"/>が書く<c>transform.position</c>を経由せず、
    /// <see cref="LogicalTransform.TryGetWorldLogicalExactTrs"/>で論理値をそのまま
    /// 固定小数点のまま読むため、「自分が書いた結果を読み返してOriginを動かす」循環が
    /// 起きません（<see cref="FloatOriginFocus"/>との違いはこの1点だけです）。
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

        protected override bool TryResolveLogicalFocusExact(out LogicalPosition3 logicalFocus)
        {
            logicalFocus = LogicalPosition3.Zero;
            if (m_LogicalTransform == null)
            {
                return false;
            }

            return m_LogicalTransform.TryGetWorldLogicalExactTrs(
                out logicalFocus, out LogicalQuaternion _, out LogicalVector3 _);
        }
    }
}
