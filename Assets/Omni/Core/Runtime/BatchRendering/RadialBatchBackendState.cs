namespace Omni.BatchRendering
{
    /// <summary>
    /// SaturnのMesoリングをBRGで描画するバックエンドの状態です。
    /// <para>
    /// <c>MacroOnly</c> はMacroリングだけを描く安全な縮退であり、BRG描画の成功を意味しません。
    /// Saturnシーンの <c>SaturnMesoBatchRenderer</c> がこの値を通信UIとbenchmark JSONへ公開します。
    /// </para>
    /// </summary>
    public enum RadialBatchBackendState
    {
        /// <summary>資源をまだ確保していない停止状態です。</summary>
        Disabled,

        /// <summary>BRG、Mesh、Material、RawBufferを検証・確保している状態です。</summary>
        Initializing,

        /// <summary>BRGは有効だが、描画可能なCamera viewがまだ登録されていない状態です。</summary>
        Ready,

        /// <summary>少なくとも1つのCamera viewが最新フレームの資源を持つ稼働状態です。</summary>
        Active,

        /// <summary>viewごとのGPU資源を置換中で、旧資源を保持したまま更新する状態です。</summary>
        Rebuilding,

        /// <summary>BRGを使わずMacroリングのみを描く安全な縮退状態です。</summary>
        MacroOnly,

        /// <summary>予期しないBRG例外が起き、明示的な再初期化まで描画を停止した状態です。</summary>
        Faulted
    }

    /// <summary>
    /// BRGのfail-open判断をbenchmark・検証へ渡すための不変カウンターです。
    /// Saturnシーンの複数Camera検証では、A→B→Aの各callback数とstale view数を照合します。
    /// </summary>
    public readonly struct RadialBatchRuntimeCounters
    {
        /// <summary>現在値からスナップショットを作成します。</summary>
        internal RadialBatchRuntimeCounters(
            int cullingCallbackCount,
            long drawCommandCount,
            int failOpenCount,
            int staleViewCount,
            int unregisteredViewCount,
            int macroOnlyCount,
            int faultCount)
        {
            CullingCallbackCount = cullingCallbackCount;
            DrawCommandCount = drawCommandCount;
            FailOpenCount = failOpenCount;
            StaleViewCount = staleViewCount;
            UnregisteredViewCount = unregisteredViewCount;
            MacroOnlyCount = macroOnlyCount;
            FaultCount = faultCount;
        }

        /// <summary>UnityがBRG callbackを呼んだ回数です。</summary>
        public int CullingCallbackCount { get; }

        /// <summary>実際に <see cref="UnityEngine.Rendering.BatchCullingOutputDrawCommands.drawCommandCount"/> へ書き込んだDirect draw command数です。</summary>
        public long DrawCommandCount { get; }

        /// <summary>provider障害等で全Resident可視へ倒した回数です。</summary>
        public int FailOpenCount { get; }

        /// <summary>最新frame revisionのview資源が見つからなかった回数です。</summary>
        public int StaleViewCount { get; }

        /// <summary>未登録Camera viewを受けた回数です。</summary>
        public int UnregisteredViewCount { get; }

        /// <summary>MacroOnlyへ縮退した回数です。</summary>
        public int MacroOnlyCount { get; }

        /// <summary>回復不能なBRG例外を記録した回数です。</summary>
        public int FaultCount { get; }
    }

    /// <summary>
    /// Camera viewごとの最後に確定したDirect draw command数を表す不変診断値です。
    /// A→B→A検証ではview keyとframe revisionを一緒に比較し、他Cameraの結果が混ざらないことを確認します。
    /// </summary>
    public readonly struct RadialBatchViewDrawDiagnostics
    {
        /// <summary>診断値を作成します。</summary>
        /// <param name="viewKey">結果を確定したCamera viewのキーです。</param>
        /// <param name="frameRevision">対応するCamera Snapshot revisionです。</param>
        /// <param name="lastDirectDrawCommandCount">最後に出力したDirect draw command数です。</param>
        public RadialBatchViewDrawDiagnostics(
            in RadialBatchViewKey viewKey,
            ulong frameRevision,
            int lastDirectDrawCommandCount)
        {
            ViewKey = viewKey;
            FrameRevision = frameRevision;
            LastDirectDrawCommandCount = lastDirectDrawCommandCount;
        }

        /// <summary>Camera viewを一意に表すEntityId由来キーです。</summary>
        public RadialBatchViewKey ViewKey { get; }

        /// <summary>このdraw command数に対応するCamera Snapshot revisionです。</summary>
        public ulong FrameRevision { get; }

        /// <summary>最後に <see cref="UnityEngine.Rendering.BatchCullingOutputDrawCommands.drawCommandCount"/> へ書き込んだDirect command数です。</summary>
        public int LastDirectDrawCommandCount { get; }
    }
}
