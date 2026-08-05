using System;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// ゲーム実行時に Float Origin の自動リベースを担当する MonoBehaviour です。
    /// 実際に描画するカメラ（またはそれを載せたプレイヤーリグ）にアタッチして使用します。
    /// 有効なインスタンスは、全ロード済みシーンで1つだけである必要があります。
    ///
    /// 自身の Transform の Unity 位置を監視し、Origin からの距離が
    /// <see cref="m_MaxLocalRange"/> を超えたときにリベースを実行します。
    /// リベース後はシーン内の全 LogicalTransform の Unity Transform を再同期します。
    /// </summary>
    [AddComponentMenu("Omni/Logical Float Origin Focus")]
    [DefaultExecutionOrder(10000)] // 他の全 LateUpdate（Cinemachineを含む）の後に実行
    public sealed class LogicalFloatOriginFocus : MonoBehaviour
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
        /// </summary>
        private static LogicalFloatOriginFocus s_ActiveInstance;

        private void OnValidate()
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
                    $"[Omni] '{name}' の{nameof(m_AnchorGridSize)}({m_AnchorGridSize})が" +
                    $"2×{nameof(m_MaxLocalRange)}({2.0 * m_MaxLocalRange})を超えています。" +
                    "1回のリベースで閾値の外側へ着地し、次のフレームで即座に再リベースが" +
                    "発生する可能性があります。",
                    this);
            }

            // q ≥ 0.125（無損失条件の目安。1e6クランプ基準の q ≥ W×2⁻²³ ≒ 0.12 を
            // 2の冪へ切り上げた値）を外れると、端数が double→float キャストで丸め落ちます。
            if (m_AnchorGridSize > 0.0 && m_AnchorGridSize < 0.125)
            {
                Debug.LogWarning(
                    $"[Omni] '{name}' の{nameof(m_AnchorGridSize)}({m_AnchorGridSize})が小さすぎます。" +
                    "端数がdouble→floatキャストで丸め落ちて、" +
                    "「量子の倍数だけシフトすれば厳密に戻る」という前提が崩れる可能性があります。",
                    this);
            }
        }

        private void OnEnable()
        {
            if (s_ActiveInstance != null && s_ActiveInstance != this)
            {
                Debug.LogError(
                    $"[Omni] '{name}' が{nameof(LogicalFloatOriginFocus)}を有効化しましたが、" +
                    $"既に '{s_ActiveInstance.name}' が有効です。有効なインスタンスは" +
                    "全ロード済みシーンで1つだけである必要があります。",
                    this);
            }

            s_ActiveInstance = this;
            LogicalFloatOriginRebaseSystem.Focus = transform;
            LogicalFloatOriginRebaseSystem.MarkDirty();
        }

        private void OnDisable()
        {
            if (s_ActiveInstance == this)
            {
                s_ActiveInstance = null;
            }

            LogicalFloatOriginRebaseSystem.Focus = null;
        }

        private void LateUpdate()
        {
            // Focus は毎フレーム反映しておきます
            // （LogicalFloatOriginRebaseSystem 側の追従対象検証に使われるため）。
            LogicalFloatOriginRebaseSystem.Focus = transform;

            Vector3 pos = transform.position;
            var logicalFocus = new double3(pos.x, pos.y, pos.z);
            logicalFocus = LogicalFloatOrigin.UnityToLogical(logicalFocus);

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
        private bool ShouldDeferForBlend(double3 logicalFocus)
        {
            Func<bool> suppressed = LogicalFloatOriginRebaseSystem.RebaseSuppressed;
            if (suppressed == null || !suppressed())
            {
                return false;
            }

            double3 local = logicalFocus - LogicalFloatOrigin.Origin;
            double maxComponent = math.max(math.abs(local.x), math.max(math.abs(local.y), math.abs(local.z)));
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
            LogicalFloatOriginRebaseSystem.Focus = transform;

            Vector3 pos = transform.position;
            var logicalFocus = new double3(pos.x, pos.y, pos.z);
            logicalFocus = LogicalFloatOrigin.UnityToLogical(logicalFocus);

            double3 newOrigin;
            if (m_AnchorGridSize > 0.0)
            {
                newOrigin = new double3(
                    System.Math.Round(logicalFocus.x / m_AnchorGridSize) * m_AnchorGridSize,
                    System.Math.Round(logicalFocus.y / m_AnchorGridSize) * m_AnchorGridSize,
                    System.Math.Round(logicalFocus.z / m_AnchorGridSize) * m_AnchorGridSize);
            }
            else
            {
                newOrigin = logicalFocus;
            }

            // LateUpdate() と同じ理由で差分側を量子化します。
            newOrigin = LogicalFloatOrigin.Origin + LogicalFloatOrigin.QuantizeShift(
                newOrigin - LogicalFloatOrigin.Origin, m_AnchorGridSize);

            // 世界の追従（LogicalTransform の再導出を含む）は
            // LogicalFloatOriginRebaseSystem が OriginChanged を受けて行います。
            LogicalFloatOrigin.SetOrigin(newOrigin);
        }
    }
}
