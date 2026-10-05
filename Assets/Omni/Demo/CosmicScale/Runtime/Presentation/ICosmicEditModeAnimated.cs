namespace Omni.CosmicScale{
    /// <summary>
    /// Edit Mode（Play していないとき）にも表示する進行役（CosmicScale・CosmicHierarchy）。Editor 側の CosmicEditModeAnimation が、
    /// Editor が前面にある間だけ一定の間隔でシェーダーの時間を進め、Game View と Scene View を描き直します。
    /// 写す段（再生位置 u）は Inspector のスライダーで選び（Scene には保存しない）、Scene の保存の前に開始位置へ戻します。
    /// </summary>
    public interface ICosmicEditModeAnimated{
        /// <summary>シェーダーの時間を seconds 秒進めます。Play 中は何もしません。</summary>
        void AdvanceEditModeTime(double seconds);
        /// <summary>今の再生位置。</summary>
        double U{get;}
        /// <summary>Play の開始位置（Scene に保存する値）。</summary>
        double StartU{get;}
        /// <summary>再生位置の上限。</summary>
        double MaxU{get;}
        /// <summary>Edit Mode で写す段を変えます（主カメラなどの姿勢を書く）。Play 中は何もしません。</summary>
        void SetEditModeU(double u);
        /// <summary>主カメラなどの姿勢を開始位置の値へ戻します（Edit Mode の Scene の保存の前）。Play 中は何もしません。</summary>
        void RestoreSavedPose();
        /// <summary>再生位置 u の段の名前（Inspector の表示）。</summary>
        string EditModeStageName(double u);
    }
}
