using Omni;
namespace Omni.Logical
{
    /// <summary>LogicalTransformのDetach結果です。</summary>
    public enum DetachStatus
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
    public readonly struct DetachResult
    {
        /// <summary>結果の分類です。</summary>
        public readonly Omni.Logical.DetachStatus Status;
        /// <summary>
        /// 診断用の補足メッセージです。呼び出し元は現状すべて<see cref="string.Empty"/>を渡しており
        /// （分類の判定は<see cref="Status"/>で行うため）、常に空文字になります。
        /// </summary>
        public readonly string Message;

        /// <summary>結果を構築します。</summary>
        public DetachResult(Omni.Logical.DetachStatus status, string message)
        {
            Status = status;
            Message = message ?? string.Empty;
        }
    }
}
