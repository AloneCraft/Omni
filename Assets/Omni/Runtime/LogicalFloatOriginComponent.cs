using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// ゲーム実行時に Float Origin の自動リベースを担当する MonoBehaviour です。
    /// プレイヤーやメインカメラの GameObject にアタッチして使用します。
    ///
    /// フォーカス Transform の Unity 位置を監視し、Origin からの距離が
    /// <see cref="m_MaxLocalRange"/> を超えたときにリベースを実行します。
    /// リベース後はシーン内の全 LogicalTransform の Unity Transform を再同期します。
    /// </summary>
    [AddComponentMenu("Omni/Logical Float Origin")]
    [DefaultExecutionOrder(10000)] // 他の全 LateUpdate の後に実行
    public sealed class LogicalFloatOriginComponent : MonoBehaviour
    {
        [SerializeField] private LogicalFloatOriginMode m_Mode = LogicalFloatOriginMode.Threshold;

        [Tooltip("リベース時に何を追従させるか。\n" +
            "None = LogicalTransform だけ（従来の挙動）。素の GameObject と GPU ワープ対象は動きません。\n" +
            "AllSceneRoots = 除外規則に該当しないシーンルートをすべてシフト（推奨）。")]
        [SerializeField]
        private LogicalFloatOriginShiftScope m_ShiftScope = LogicalFloatOriginShiftScope.None;

        [Tooltip("Origin からの許容最大距離（Unity 単位）。この距離を超えるとリベースが実行されます。")]
        [SerializeField] private double m_MaxLocalRange = 1_000.0;

        [Tooltip("リベース時のグリッドスナップサイズ（論理単位）。0 以下でスナップ無効。\n" +
            "シフト量の量子にも使われるため、2の冪へ自動で丸められます。")]
        [SerializeField] private double m_AnchorGridSize = 1_024.0;

        [Tooltip("追跡対象の Transform。未設定の場合は自身の Transform を使用します。")]
        [SerializeField] private Transform m_FocusTarget;

        /// <summary>
        /// 実際に追跡する Transform です。
        /// </summary>
        private Transform Focus => m_FocusTarget != null ? m_FocusTarget : transform;

        private void Reset()
        {
            // 新規に付けたときは推奨値にします。既存シーンは m_ShiftScope の
            // 既定値 None（＝シリアライズ値 0）のままなので挙動が変わりません。
            m_ShiftScope = LogicalFloatOriginShiftScope.AllSceneRoots;
        }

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
        }

        private void OnEnable()
        {
            LogicalFloatOriginRebaseSystem.Scope = m_ShiftScope;
            LogicalFloatOriginRebaseSystem.Focus = Focus;
            LogicalFloatOriginRebaseSystem.MarkDirty();
        }

        private void OnDisable()
        {
            LogicalFloatOriginRebaseSystem.Scope = LogicalFloatOriginShiftScope.None;
            LogicalFloatOriginRebaseSystem.Focus = null;
        }

        private void Start()
        {
            LogicalFloatOrigin.Mode = m_Mode;
        }

        private void Update()
        {
            Transform focus = Focus;
            if (focus == null)
            {
                return;
            }

            // Inspector で変えられうるので毎フレーム反映します（どちらも代入のみ）。
            LogicalFloatOriginRebaseSystem.Scope = m_ShiftScope;
            LogicalFloatOriginRebaseSystem.Focus = focus;

            Vector3 pos = focus.position;
            var logicalFocus = new double3(pos.x, pos.y, pos.z);
            logicalFocus = LogicalFloatOrigin.UnityToLogical(logicalFocus);

            // 世界の追従は LogicalFloatOriginRebaseSystem が OriginChanged で行います。
            // ここは「いつリベースするか」だけを決めます。
            switch (LogicalFloatOrigin.Mode)
            {
                case LogicalFloatOriginMode.Continuous:
                    LogicalFloatOrigin.UpdateOriginContinuous(
                        logicalFocus, m_AnchorGridSize, m_AnchorGridSize);
                    break;
                case LogicalFloatOriginMode.Threshold:
                    LogicalFloatOrigin.TryRebaseIfNeeded(
                        logicalFocus, m_MaxLocalRange, m_AnchorGridSize, m_AnchorGridSize);
                    break;
                case LogicalFloatOriginMode.Manual:
                    // 明示的な呼び出しのみ。何もしない。
                    break;
            }
        }

        /// <summary>
        /// 手動リベースを実行します。Manual モード時にボタン等から呼び出します。
        /// </summary>
        public void RebaseNow()
        {
            Transform focus = Focus;
            if (focus == null)
            {
                return;
            }

            LogicalFloatOriginRebaseSystem.Scope = m_ShiftScope;
            LogicalFloatOriginRebaseSystem.Focus = focus;

            Vector3 pos = focus.position;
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

            // Update() と同じ理由で差分側を量子化します。
            newOrigin = LogicalFloatOrigin.Origin + LogicalFloatOrigin.QuantizeShift(
                newOrigin - LogicalFloatOrigin.Origin, m_AnchorGridSize);

            // 世界の追従（LogicalTransform の再導出を含む）は
            // LogicalFloatOriginRebaseSystem が OriginChanged を受けて行います。
            LogicalFloatOrigin.SetOrigin(newOrigin);
        }
    }
}
