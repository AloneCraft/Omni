namespace Omni.Logical{
    /// <summary>
    /// ベイク済みサンプルを使えないと判断した理由です。
    /// <para>
    /// 「使えない」ことを bool ひとつで返すと、どの前提が崩れたのかが再生時に分からなくなります。
    /// フォールバックは正常動作の一部（ベイク未生成のクリーンチェックアウトでも絵は出る）なので、
    /// 理由を値として持ち、診断とテストの両方から同じ列挙で確認できるようにします。
    /// </para>
    /// </summary>
    public enum PoseBakeRejection{
        /// <summary>棄却していません。ベイク済みサンプルをそのまま使えます。</summary>
        None=0,

        /// <summary>ベイクアセットが割り当てられていません。</summary>
        MissingAsset=1,

        /// <summary>ベイクデータの形式バージョンが現在の実装と一致しません。</summary>
        FormatVersionMismatch=2,

        /// <summary>
        /// ベイク時と現在で固定小数点の構成（総ビット数・小数部ビット数）が異なります。
        /// raw limbの意味が変わるため、詰め直さずに棄却します。
        /// </summary>
        PrecisionMismatch=3,

        /// <summary>ベイク元のシーンが現在のシーンと一致しません。</summary>
        SceneMismatch=4,

        /// <summary>ベイク元のシーケンス（Timeline）が一致しません。</summary>
        SourceMismatch=5,

        /// <summary>ベイク後にシーケンスまたは天体配置が変更されています。</summary>
        ContentHashMismatch=6,

        /// <summary>サンプルが1つも入っていないか、配列長が宣言と食い違っています。</summary>
        EmptySamples=7,

        /// <summary>この時刻に有効な（重みが正の）ベイククリップがありません。ベイク範囲の外の時刻は端のサンプルへ寄せるので、このコードにはなりません。</summary>
        TimeOutOfRange=8,

        /// <summary>チャンネルが要求された種類のデータを持っていません。</summary>
        ChannelUnavailable=9,

        /// <summary>注視対象IDをシーン上のオブジェクトへ解決できませんでした。</summary>
        TargetUnresolved=10,

        /// <summary>ベイク時の対象位置と現在の対象位置が一致しません（動的ターゲットが移動した）。</summary>
        TargetMoved=11,

        /// <summary>Observerの視点差分が必要な状態です。ベイクは絶対Logical座標なので使えません。</summary>
        ObserverEyeRequired=12,

        /// <summary>ユーザーがカメラを操作したため、演出の姿勢を上書きできません。</summary>
        UserCameraOverride=13,

        /// <summary>Logical値の復元または補間が失敗しました。</summary>
        InterpolationFailed=14,
    }
}
