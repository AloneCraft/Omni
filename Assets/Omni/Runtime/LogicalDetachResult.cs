namespace Omni
{
    /// <summary>LogicalTransformのDetach結果です。</summary>
    public enum LogicalDetachStatus
    {
        /// <summary>通常Unity TransformへのBakeと削除が完了しました。</summary>
        Success,
        /// <summary>対象が既に削除済みです。</summary>
        AlreadyDetached,
        /// <summary>位置またはScaleがfloatの有限範囲を超えています。</summary>
        FloatRangeExceeded,
        /// <summary>論理階層を安全にBakeできません。</summary>
        InvalidHierarchy,
        /// <summary>ゼロScale等により親基底の逆変換ができません。</summary>
        SingularParent,
        /// <summary>論理値の変換に失敗しました。</summary>
        ConversionFailed,
    }

    /// <summary>Detachの状態と診断メッセージを返す不変値です。</summary>
    public readonly struct LogicalDetachResult
    {
        /// <summary>結果の分類です。</summary>
        public readonly LogicalDetachStatus Status;
        /// <summary>失敗理由または完了内容です。</summary>
        public readonly string Message;

        /// <summary>結果を構築します。</summary>
        public LogicalDetachResult(LogicalDetachStatus status, string message)
        {
            Status = status;
            Message = message ?? string.Empty;
        }

        /// <summary>Detachが完了した場合はtrueです。</summary>
        public bool Succeeded => Status == LogicalDetachStatus.Success;
    }
}
