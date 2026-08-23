using Omni.Core;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 素のUnity Transformだけを見てFloat Originを自動リベースします。
    /// 実際に描画するカメラ（またはそれを載せたプレイヤーリグ）にアタッチして使用します。
    /// <para>
    /// <see cref="LogicalTransform"/>とは同居できません。同居すると、
    /// このコンポーネントが読む<c>transform.position</c>自体を<see cref="LogicalTransform"/>が
    /// 書いているという循環（自分が書いた結果を読み返してOriginを動かす）が生じ、破綻します。
    /// カメラを<see cref="LogicalTransform"/>で（<c>LogicalFloatMove</c>等を使って）動かしたい場合は、
    /// 代わりに<see cref="LogicalOriginFocus"/>を使ってください。
    /// </para>
    /// </summary>
    [AddComponentMenu("Omni/Float Origin Focus")]
    public sealed class FloatOriginFocus : OriginFocus
    {
        protected override void OnEnable()
        {
            base.OnEnable();

            if (TryGetComponent<LogicalTransform>(out _))
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}' has both {1} and {2}. This combination creates a circular " +
                        "reference and breaks. If you want to move this object with {2}, use {3} instead.",
                        name, nameof(FloatOriginFocus), nameof(LogicalTransform), nameof(LogicalOriginFocus)),
                    this);
            }
        }

        protected override double3 ResolveLogicalFocus()
        {
            Vector3 pos = transform.position;
            return LogicalFloatOrigin.UnityToLogical(new double3(pos.x, pos.y, pos.z));
        }
    }
}
