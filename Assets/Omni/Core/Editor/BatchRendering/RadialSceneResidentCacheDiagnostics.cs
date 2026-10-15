namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// 外部Editor自動化からResident cacheだけをA/B計測するための狭い診断入口です。
    /// Runtimeの内部cache型や公開APIは露出しません。
    /// </summary>
    public static class RadialSceneResidentCacheDiagnostics
    {
        /// <summary>Precise Basis Resident Cacheの有効状態と現在の統計を返します。</summary>
        public static string ReportPreciseBasisResidentState()
        {
            var work = RadialGlobalRenderSystem.RadialBasisResidentCacheWork;
            return $"enabled={RadialGlobalRenderSystem.PreciseBasisResidentCacheEnabledForDebug}, " +
                $"hits={work.Hits}, misses={work.Misses}, count={work.Count}";
        }

        /// <summary>
        /// 自動化によるA/B計測用にPrecise Basis Resident Cacheを切り替え、変更後の状態を返します。
        /// </summary>
        /// <param name="enabled">cacheを有効にする場合はtrue、比較のため無効にする場合はfalse。</param>
        public static string SetPreciseBasisResidentState(bool enabled)
        {
            RadialGlobalRenderSystem.SetPreciseBasisResidentCacheEnabledForDebug(enabled);
            return ReportPreciseBasisResidentState();
        }
    }
}
