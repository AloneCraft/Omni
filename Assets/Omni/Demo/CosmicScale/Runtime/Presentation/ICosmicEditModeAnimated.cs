namespace Omni.CosmicScale{
    /// <summary>
    /// Edit Mode（Play していないとき）に、シェーダーの時間を Editor から進めてもらう部品です（CosmicScale・CosmicHierarchy の進行役）。
    /// Editor 側の CosmicEditModeAnimation が、Editor が前面にある間だけ一定の間隔で呼び、Game View と Scene View を描き直します。
    /// </summary>
    public interface ICosmicEditModeAnimated{
        /// <summary>シェーダーの時間を seconds 秒進めます。Play 中は何もしません。</summary>
        void AdvanceEditModeTime(double seconds);
    }
}
