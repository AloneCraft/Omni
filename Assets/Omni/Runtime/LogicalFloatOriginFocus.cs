using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// ゲーム実行時に Float Origin の自動リベースを担当する MonoBehaviour です。
    /// プレイヤーやメインカメラの GameObject にアタッチして使用します。
    ///
    /// 自身の Transform の Unity 位置を監視し、Origin からの距離が
    /// <see cref="m_MaxLocalRange"/> を超えたときにリベースを実行します。
    /// リベース後はシーン内の全 LogicalTransform の Unity Transform を再同期します。
    /// </summary>
    [AddComponentMenu("Omni/Logical Float Origin")]
    [DefaultExecutionOrder(10000)] // 他の全 LateUpdate の後に実行
    public sealed class LogicalFloatOriginComponent : MonoBehaviour
    {
        [SerializeField] private LogicalFloatOriginMode m_Mode = LogicalFloatOriginMode.Threshold;

        [Tooltip("Origin からの許容最大距離（Unity 単位）。この距離を超えるとリベースが実行されます。")]
        [SerializeField] private double m_MaxLocalRange = 1_000.0;

        [Tooltip("リベース時のグリッドスナップサイズ（論理単位）。0 以下でスナップ無効。\n" +
            "シフト量の量子にも使われるため、2の冪へ自動で丸められます。")]
        [SerializeField] private double m_AnchorGridSize = 1_024.0;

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
            LogicalFloatOriginRebaseSystem.Focus = transform;
            LogicalFloatOriginRebaseSystem.MarkDirty();
        }

        private void OnDisable()
        {
            LogicalFloatOriginRebaseSystem.Focus = null;
        }

        private void Start()
        {
            LogicalFloatOrigin.Mode = m_Mode;
        }

        private void Update()
        {
            // Focus は毎フレーム反映しておきます
            // （LogicalFloatOriginRebaseSystem 側の追従対象検証に使われるため）。
            LogicalFloatOriginRebaseSystem.Focus = transform;

            Vector3 pos = transform.position;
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
            }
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

            // Update() と同じ理由で差分側を量子化します。
            newOrigin = LogicalFloatOrigin.Origin + LogicalFloatOrigin.QuantizeShift(
                newOrigin - LogicalFloatOrigin.Origin, m_AnchorGridSize);

            // 世界の追従（LogicalTransform の再導出を含む）は
            // LogicalFloatOriginRebaseSystem が OriginChanged を受けて行います。
            LogicalFloatOrigin.SetOrigin(newOrigin);
        }
    }
}
