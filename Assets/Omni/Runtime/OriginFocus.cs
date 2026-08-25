using System;
using Omni.Core;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Float Origin の自動リベースを担当するコンポーネントの共通基底です。
    /// サブクラスが実装するのは<see cref="ResolveLogicalFocus"/>（今フレームの論理注視位置を
    /// どこから読むか）だけで、リベースの発火判定・重複検出・ブレンド抑止といった
    /// それ以外のロジックはすべてここに集約します。
    /// <para>
    /// サブクラスは2種類です: 素のUnity Transformだけを見る<see cref="FloatOriginFocus"/>と、
    /// <see cref="LogicalTransform"/>の論理値（正本）を直接見る<see cref="LogicalOriginFocus"/>です。
    /// 型そのものを分けているため、「LogicalTransformを持っているかどうかで挙動を変える」
    /// という実行時分岐は存在しません。どちらの型を付けるかが、そのまま挙動の宣言になります。
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(10000)] // 他の全 LateUpdate（Cinemachineを含む）の後に実行
    public abstract class OriginFocus : MonoBehaviour
    {
        [SerializeField] private LogicalFloatOriginMode m_Mode = LogicalFloatOriginMode.Threshold;

        [Tooltip("Origin からの許容最大距離（Unity 単位）。この距離を超えるとリベースが実行されます。\n" +
            "この大きさでの最悪位置誤差は ε = R × 2⁻²³ です（既定の1024なら約122µm）。")]
        [SerializeField] private double m_MaxLocalRange = 1_024.0;

        [Tooltip("リベース時のグリッドスナップサイズ（論理単位）。0 以下でスナップ無効。\n" +
            "シフト量の量子にも使われるため、2の冪へ自動で丸められます。")]
        [SerializeField] private double m_AnchorGridSize = 1_024.0;

        /// <summary>
        /// 現在有効な唯一のインスタンスです。重複検出にのみ使います。
        /// <see cref="FloatOriginFocus"/>/<see cref="LogicalOriginFocus"/>のどちらであっても、
        /// 有効なのは全ロード済みシーンで1つだけである必要があります。
        /// </summary>
        private static OriginFocus s_ActiveInstance;

        /// <summary>
        /// 今フレームの論理注視位置を試みます。読み先はサブクラスごとに異なります。
        /// </summary>
        protected abstract bool TryResolveLogicalFocusExact(out LogicalPosition3 logicalFocus);

        protected virtual void OnValidate()
        {
            // シフト量の量子は2の冪でなければ float キャストが無損失になりません。
            if (m_AnchorGridSize > 0.0)
            {
                double normalized = LogicalFloatOrigin.NormalizeShiftQuantum(m_AnchorGridSize);
                if (normalized > 0.0 && normalized != m_AnchorGridSize)
                {
                    m_AnchorGridSize = normalized;
                }
            }

            // q ≤ 2R（収束条件）を外れると、1回のリベースが閾値の外側へ着地し、
            // 次のフレームで即座に再リベースが発生し得ます。
            if (m_AnchorGridSize > 2.0 * m_MaxLocalRange)
            {
                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s {1}({2}) exceeds 2×{3}({4}). A single rebase may land outside " +
                        "the threshold, potentially triggering another rebase immediately on the next frame.",
                        name, nameof(m_AnchorGridSize), m_AnchorGridSize, nameof(m_MaxLocalRange), 2.0 * m_MaxLocalRange),
                    this);
            }

            // q ≥ 0.125（無損失条件の目安。1e6クランプ基準の q ≥ W×2⁻²³ ≒ 0.12 を
            // 2の冪へ切り上げた値）を外れると、端数が double→float キャストで丸め落ちます。
            if (m_AnchorGridSize > 0.0 && m_AnchorGridSize < 0.125)
            {
                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s {1}({2}) is too small. The fraction may be rounded away by the " +
                        "double→float cast, potentially breaking the assumption that \"shifting by a " +
                        "multiple of the quantum returns exactly.\"",
                        name, nameof(m_AnchorGridSize), m_AnchorGridSize),
                    this);
            }
        }

        protected virtual void OnEnable()
        {
            // CameraCombinationVerification の比較モードでは、各カメラのFocusを局所Originへ
            // 隔離する。ここでグローバルFocusを奪うと、並列カメラのTransformが一斉に
            // 再同期されてしまうためです。
            if (ComparisonLocalOriginRegistry.TryGet(this, out LogicalPosition3 _))
            {
                return;
            }

            if (s_ActiveInstance != null && s_ActiveInstance != this)
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}' enabled a Float Origin Focus ({1}), but '{2}' ({3}) is already " +
                        "enabled. There must be exactly one enabled instance across all loaded scenes.",
                        name, GetType().Name, s_ActiveInstance.name, s_ActiveInstance.GetType().Name),
                    this);
            }

            s_ActiveInstance = this;
            LogicalFloatOriginRebaseSystem.Focus = transform;
            LogicalFloatOriginRebaseSystem.MarkDirty();
        }

        protected virtual void OnDisable()
        {
            ComparisonLocalOriginRegistry.Deactivate(this);

            if (s_ActiveInstance == this)
            {
                s_ActiveInstance = null;
            }

            LogicalFloatOriginRebaseSystem.Focus = null;
        }

        private void LateUpdate()
        {
            if (!TryResolveLogicalFocusExact(out LogicalPosition3 logicalFocus))
            {
                return;
            }

            if (ComparisonLocalOriginRegistry.TryUpdate(this, logicalFocus))
            {
                return;
            }

            // Focus は毎フレーム反映しておきます
            // （LogicalFloatOriginRebaseSystem 側の追従対象検証に使われるため）。
            LogicalFloatOriginRebaseSystem.Focus = transform;

            if (ShouldDeferForBlend(logicalFocus))
            {
                return;
            }

            // 世界の追従は LogicalFloatOriginRebaseSystem が OriginChanged で行います。
            // ここは「いつリベースするか」だけを決めます（自身の m_Mode のみで判断し、
            // グローバルな LogicalFloatOrigin 側には状態を持たせません）。
            switch (m_Mode)
            {
                case LogicalFloatOriginMode.Continuous:
                    LogicalFloatOrigin.UpdateOriginContinuous(
                        logicalFocus, m_AnchorGridSize, m_AnchorGridSize);
                    break;
                case LogicalFloatOriginMode.Threshold:
                    LogicalFloatOrigin.TryRebaseIfNeeded(
                        logicalFocus, m_MaxLocalRange, m_AnchorGridSize, m_AnchorGridSize);
                    break;
            }
        }

        /// <summary>
        /// <see cref="LogicalFloatOriginRebaseSystem.RebaseSuppressed"/>（Cinemachineのブレンド中等）を
        /// 尊重してこのフレームのリベースを見送るべきかを判定します。
        /// <para>
        /// ただし局所オフセットが既に <c>2 × <see cref="m_MaxLocalRange"/></c> を超えている場合は
        /// 見送りません。見送り続けると、ブレンドが終わるまで Origin が全く動かないのに
        /// Focus だけ離れ続けるデッドロックになるためです（強制上限）。
        /// </para>
        /// </summary>
        private bool ShouldDeferForBlend(in LogicalPosition3 logicalFocus)
        {
            Func<bool> suppressed = LogicalFloatOriginRebaseSystem.RebaseSuppressed;
            if (suppressed == null || !suppressed())
            {
                return false;
            }

            if (!LogicalPosition3.TryDifference(logicalFocus, LogicalFloatOrigin.Origin, out LogicalVector3 local))
            {
                return false;
            }

            double3 localDouble = local.ToDouble3();
            double maxComponent = math.max(math.abs(localDouble.x), math.max(math.abs(localDouble.y), math.abs(localDouble.z)));
            return maxComponent <= m_MaxLocalRange * 2.0;
        }

        /// <summary>
        /// 即座に強制リベースを実行します。Threshold/Continuous のどちらのモードでも、
        /// 自動発火を待たずに今すぐ Origin を自身の現在地へ合わせたい場合に呼び出します。
        /// 旧 Manual モードの代替は、このコンポーネントを無効化した上で必要な時にだけ
        /// 本メソッドを外部から呼び出すことで実現できます（Unity は無効化された
        /// MonoBehaviour の public メソッドも呼び出せます）。
        /// </summary>
        public void RebaseNow()
        {
            if (!TryResolveLogicalFocusExact(out LogicalPosition3 logicalFocus))
            {
                return;
            }

            if (ComparisonLocalOriginRegistry.TryUpdate(this, logicalFocus))
            {
                return;
            }

            LogicalFloatOriginRebaseSystem.Focus = transform;

            // Originからの差分は固定小数点のまま求めます（両者が銀河スケールの巨大な絶対値でも
            // 減算だけは無損失にするため）。グリッドスナップ・量子化は、この小さいことが
            // 保証された差分に対してdoubleで行います（UpdateOriginContinuousと同じ理由）。
            if (!LogicalPosition3.TryDifference(logicalFocus, LogicalFloatOrigin.Origin, out LogicalVector3 diffVector))
            {
                return;
            }

            double3 diff = diffVector.ToDouble3();
            double3 delta;
            if (m_AnchorGridSize > 0.0)
            {
                delta = new double3(
                    System.Math.Round(diff.x / m_AnchorGridSize) * m_AnchorGridSize,
                    System.Math.Round(diff.y / m_AnchorGridSize) * m_AnchorGridSize,
                    System.Math.Round(diff.z / m_AnchorGridSize) * m_AnchorGridSize);
            }
            else
            {
                delta = diff;
            }

            // LateUpdate() と同じ理由で差分側を量子化します。
            delta = LogicalFloatOrigin.QuantizeShift(delta, m_AnchorGridSize);

            if (!LogicalVector3.TryFromDouble3(delta, out LogicalVector3 deltaVector) ||
                !LogicalPosition3.TryAdd(LogicalFloatOrigin.Origin, deltaVector, out LogicalPosition3 newOrigin))
            {
                return;
            }

            // 世界の追従（LogicalTransform の再導出を含む）は
            // LogicalFloatOriginRebaseSystem が OriginChanged を受けて行います。
            LogicalFloatOrigin.SetOrigin(newOrigin);
        }

        /// <summary>
        /// 比較モードが特定Focusを局所Originへ移す際、グローバルな追従対象を安全に
        /// 解除します。ComparisonLocalOriginRegistry以外から呼び出してはいけません。
        /// </summary>
        internal static void ReleaseGlobalFocusForComparison(OriginFocus focus)
        {
            if (s_ActiveInstance != focus)
            {
                return;
            }

            s_ActiveInstance = null;
            if (LogicalFloatOriginRebaseSystem.Focus == focus.transform)
            {
                LogicalFloatOriginRebaseSystem.Focus = null;
            }
        }
    }
}
