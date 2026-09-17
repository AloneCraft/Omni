using Omni.Core;
using System;

namespace Omni.Saturn
{
    /// <summary>
    /// Saturn Mesoリングへ適用するCPUカリング方式です。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Meso BRG</c>。
    /// <see cref="AllResidentVisible"/> はBRG配線と欠落調査だけに使う診断方式であり、
    /// FrustumOnly対Omniの性能比較結果としては扱いません。
    /// </para>
    /// </summary>
    public enum SaturnRingCullingMode
    {
        /// <summary>診断用に全Resident粒子を可視として出力します。</summary>
        AllResidentVisible,

        /// <summary>Unityが渡すCamera錐台だけで粒子を判定します。</summary>
        FrustumOnly,

        /// <summary>epochセル候補と錐台判定を組み合わせます。不確定値は可視側へ倒します。</summary>
        Omni,
    }

    /// <summary>
    /// Saturn Mesoリングの常駐方針です。
    /// <para>
    /// v1のBRG recordは固定IDのResident配列を保持します。Streamingは同じID・軌道値の
    /// epoch候補を先読みする実行方針であり、メモリ削減backendが未成立なら比較可能ではない
    /// 状態として公開します。
    /// </para>
    /// </summary>
    public enum SaturnRingResidencyMode
    {
        /// <summary>全Resident粒子recordをGPUへ固定常駐させます。</summary>
        Resident,

        /// <summary>epoch索引を先読みし、同じ粒子IDを時間窓ごとに問い合わせます。</summary>
        Streaming,
    }

    /// <summary>
    /// Saturn Runtimeが公開する描画到達状態です。
    /// <para>
    /// <see cref="MacroOnly"/> と <see cref="Faulted"/> はMacroリングだけを表示する安全な
    /// 縮退であり、Saturn v1のBRG完成や性能比較の合格を意味しません。
    /// </para>
    /// </summary>
    public enum SaturnRingRuntimeState
    {
        /// <summary>Definitionまたは描画資源の初期化前です。</summary>
        Disabled,

        /// <summary>固定粒子recordまたはBRG資源を構築中です。</summary>
        Initializing,

        /// <summary>BRGを初期化し、最初のCamera Snapshotを待っています。</summary>
        Ready,

        /// <summary>Camera別BRG viewを使ってMeso粒子を描画しています。</summary>
        Active,

        /// <summary>epoch索引の直接構築待ちで、精密全数錐台判定へ安全に倒しています。</summary>
        Rebuilding,

        /// <summary>BRGを使わずMacroリングだけを描画しています。</summary>
        MacroOnly,

        /// <summary>回復不能な初期化またはGPU資源エラーを検出しました。</summary>
        Faulted,
    }

    /// <summary>
    /// GPU比較suiteがCamera view別に照合する、BRG direct drawと可視IDの確定診断値です。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の比較Camera。A→B→Aで同じAの
    /// <see cref="VisibleIdFingerprint"/>、near/far、<see cref="DirectDrawCommandCount"/>が
    /// 同一revisionにそろう場合だけ、カメラ資源分離の比較へ使えます。
    /// </para>
    /// </summary>
    public readonly struct SaturnRingViewDiagnosticsSnapshot
    {
        /// <summary>Camera EntityId由来のviewキーです。</summary>
        public readonly ulong ViewKey;

        /// <summary>この可視IDとdraw出力が対応するRadialViewSnapshot revisionです。</summary>
        public readonly ulong FrameRevision;

        /// <summary>RadialViewSnapshotを公開したUnity frame番号です。</summary>
        public readonly int UnityFrameIndex;

        /// <summary>RadialViewSnapshot由来の論理near clipです。</summary>
        public readonly Omni.Logical.Scalar NearClip;

        /// <summary>RadialViewSnapshot由来の論理far clipです。</summary>
        public readonly Omni.Logical.Scalar FarClip;

        /// <summary>RadialViewSnapshot由来の描画near clipです。</summary>
        public readonly float RenderNearClip;

        /// <summary>RadialViewSnapshot由来の描画far clipです。</summary>
        public readonly float RenderFarClip;

        /// <summary>可視IDの出力順を含む64 bit fingerprintです。</summary>
        public readonly ulong VisibleIdFingerprint;

        /// <summary>sentinelを除く確定可視粒子数です。</summary>
        public readonly int VisibleInstanceCount;


        /// <summary>同一view/revisionで確定した候補数・可視数・fail-openを含む全culling metricsです。</summary>
        public readonly SaturnMesoCullingMetrics Metrics;
        /// <summary>BRG callbackが実際に出力したDirect draw command数です。</summary>
        public readonly int DirectDrawCommandCount;

        /// <summary>Radialワープが有効なviewならtrueです。</summary>
        public readonly bool IsRadialActive;

        /// <summary>可視側へのfail-open入力である場合trueです。</summary>
        public readonly bool IsFailOpen;

        /// <summary>culling、draw、RadialViewSnapshotのrevisionが一致する場合trueです。</summary>
        public readonly bool IsRevisionSynchronized;

        /// <summary>
        /// Camera別のGPU比較診断値を作ります。
        /// </summary>
        /// <param name="culling">providerが確定した可視ID、metrics、near/farです。</param>
        /// <param name="directDrawCommandCount">同じview/revisionでadapterが出力した実Direct command数です。</param>
        /// <param name="isRevisionSynchronized">providerとadapterのrevisionが一致する場合trueです。</param>
        public SaturnRingViewDiagnosticsSnapshot(
            in SaturnMesoViewCullingSnapshot culling,
            int directDrawCommandCount,
            bool isRevisionSynchronized)
        {
            this.ViewKey = culling.ViewKey;
            this.FrameRevision = culling.FrameRevision;
            this.UnityFrameIndex = culling.UnityFrameIndex;
            this.NearClip = culling.NearClip;
            this.FarClip = culling.FarClip;
            this.RenderNearClip = culling.RenderNearClip;
            this.RenderFarClip = culling.RenderFarClip;
            this.VisibleIdFingerprint = culling.VisibleIdFingerprint;
            this.VisibleInstanceCount = culling.Metrics.VisibleInstanceCount;
            this.DirectDrawCommandCount = directDrawCommandCount < 0 ? 0 : directDrawCommandCount;
            this.IsRadialActive = culling.IsRadialActive;
            this.Metrics = culling.Metrics;
            this.IsFailOpen = culling.IsFailOpen;
            this.IsRevisionSynchronized = isRevisionSynchronized && culling.IsRevisionSynchronized;
        }
    }


    /// <summary>
    /// Saturn Runtimeがフレームごとに公開する診断カウンターです。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の Benchmark Controller。値は
    /// <see cref="SaturnRingRenderer"/> がBRG providerとepoch索引から集約し、JSON v4の
    /// culling件数へ渡します。
    /// </para>
    /// </summary>
    public readonly struct SaturnRingRuntimeCounters
    {
        /// <summary>詳細カリングへ渡した候補粒子数です。</summary>
        public readonly long CullingCandidateCount;

        /// <summary>通常の錐台判定を通過した粒子数です。</summary>
        public readonly long FrustumVisibleCount;

        /// <summary>最終的にBRGへ渡した可視粒子数です。</summary>
        public readonly long VisibleInstanceCount;

        /// <summary>Omniのepoch候補外として除外した粒子数です。</summary>
        public readonly long OmniRejectedCount;

        /// <summary>カリング候補ワーキングセットへ書き込んだinstance slot数です。最終可視ID数は<see cref="VisibleInstanceCount"/>を使います。</summary>
        public readonly long InstanceWriteCount;

        /// <summary>このフレームでBRGが作成したdraw command数です。</summary>
        public readonly long DrawCommandCount;

        /// <summary>完了して採用したepoch索引の直接再構築数です。</summary>
        public readonly long EpochRebuildCount;

        /// <summary>不正値・不足view情報で可視側へ倒した回数です。</summary>
        public readonly long FailOpenCount;

        /// <summary>現在フレームのRadialViewSnapshotを取得できなかった回数です。</summary>
        public readonly long StaleViewContextCount;

        /// <summary>shell比較を安全に確定できず可視側へ倒した回数です。</summary>
        public readonly long IndeterminateShellRelationCount;

        /// <summary>epoch索引未準備で精密全数判定へ縮退した回数です。</summary>
        public readonly long EpochFallbackCount;

        /// <summary>BRGが使えずMacroOnlyへ縮退した回数です。</summary>
        public readonly long MacroOnlyCount;

        /// <summary>
        /// すべての診断カウンターを作ります。
        /// </summary>
        /// <param name="cullingCandidateCount">詳細判定に渡した粒子数。負値は0へ正規化します。</param>
        /// <param name="frustumVisibleCount">錐台を通過した粒子数。負値は0へ正規化します。</param>
        /// <param name="visibleInstanceCount">最終可視粒子数。負値は0へ正規化します。</param>
        /// <param name="omniRejectedCount">Omni候補外の粒子数。負値は0へ正規化します。</param>
        /// <param name="instanceWriteCount">GPUへ転送したrecord数。負値は0へ正規化します。</param>
        /// <param name="drawCommandCount">BRG draw command数。負値は0へ正規化します。</param>
        /// <param name="epochRebuildCount">完了したepoch再構築数。負値は0へ正規化します。</param>
        /// <param name="failOpenCount">fail-open回数。負値は0へ正規化します。</param>
        /// <param name="staleViewContextCount">stale view検出回数。負値は0へ正規化します。</param>
        /// <param name="indeterminateShellRelationCount">shell比較不能回数。負値は0へ正規化します。</param>
        /// <param name="epochFallbackCount">epoch未準備の縮退回数。負値は0へ正規化します。</param>
        /// <param name="macroOnlyCount">MacroOnly縮退回数。負値は0へ正規化します。</param>
        public SaturnRingRuntimeCounters(
            long cullingCandidateCount,
            long frustumVisibleCount,
            long visibleInstanceCount,
            long omniRejectedCount,
            long instanceWriteCount,
            long drawCommandCount,
            long epochRebuildCount,
            long failOpenCount,
            long staleViewContextCount,
            long indeterminateShellRelationCount,
            long epochFallbackCount,
            long macroOnlyCount)
        {
            this.CullingCandidateCount = ClampNonNegative(cullingCandidateCount);
            this.FrustumVisibleCount = ClampNonNegative(frustumVisibleCount);
            this.VisibleInstanceCount = ClampNonNegative(visibleInstanceCount);
            this.OmniRejectedCount = ClampNonNegative(omniRejectedCount);
            this.InstanceWriteCount = ClampNonNegative(instanceWriteCount);
            this.DrawCommandCount = ClampNonNegative(drawCommandCount);
            this.EpochRebuildCount = ClampNonNegative(epochRebuildCount);
            this.FailOpenCount = ClampNonNegative(failOpenCount);
            this.StaleViewContextCount = ClampNonNegative(staleViewContextCount);
            this.IndeterminateShellRelationCount = ClampNonNegative(indeterminateShellRelationCount);
            this.EpochFallbackCount = ClampNonNegative(epochFallbackCount);
            this.MacroOnlyCount = ClampNonNegative(macroOnlyCount);
        }

        /// <summary>0で初期化されたカウンターを返します。</summary>
        public static SaturnRingRuntimeCounters Empty
        {
            get
            {
                return new SaturnRingRuntimeCounters(0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L, 0L);
            }
        }

        /// <summary>
        /// 別のフレームカウンターを各項目ごとに加算します。
        /// </summary>
        /// <param name="other">加算する同種カウンターです。</param>
        /// <returns>非負値へ正規化した合計です。</returns>
        public SaturnRingRuntimeCounters Add(in SaturnRingRuntimeCounters other)
        {
            return new SaturnRingRuntimeCounters(
                this.CullingCandidateCount + other.CullingCandidateCount,
                this.FrustumVisibleCount + other.FrustumVisibleCount,
                this.VisibleInstanceCount + other.VisibleInstanceCount,
                this.OmniRejectedCount + other.OmniRejectedCount,
                this.InstanceWriteCount + other.InstanceWriteCount,
                this.DrawCommandCount + other.DrawCommandCount,
                this.EpochRebuildCount + other.EpochRebuildCount,
                this.FailOpenCount + other.FailOpenCount,
                this.StaleViewContextCount + other.StaleViewContextCount,
                this.IndeterminateShellRelationCount + other.IndeterminateShellRelationCount,
                this.EpochFallbackCount + other.EpochFallbackCount,
                this.MacroOnlyCount + other.MacroOnlyCount);
        }

        private static long ClampNonNegative(long value)
        {
            return value < 0L ? 0L : value;
        }
    }
}
