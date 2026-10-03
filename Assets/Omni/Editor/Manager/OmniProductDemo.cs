namespace Omni.Editor.Manager
{
    /// <summary>
    /// 製品デモ(Build Settingsの先頭に置くScene)です。2026-09-25のユーザー判断で、受入(P11 WebGPU、P12 DX12)を通った
    /// Earth to Moon 2へ切り替え、2026-09-30に旧Earth to Moonを削除して、EarthToMoonの名前へ改めました。
    /// </summary>
    public static class OmniProductDemo
    {
        /// <summary>製品デモのSceneです。</summary>
        public const string ScenePath="Assets/Omni/Demo/EarthToMoon/EarthToMoon.unity";

        /// <summary>
        /// 並存する太陽系の軌道シミュレーション(実寸、JPL暦、NASA画像)のSceneです。2026-09-26のユーザー判断で製品デモとして同梱し、
        /// Build Settingsには登録しません(先頭はEarthToMoonのまま)。Docs/Plans/SolarSystemDesign.mdを参照してください。
        /// </summary>
        public const string SolarSystemScenePath="Assets/Omni/Demo/SolarSystem/SolarSystem.unity";

        /// <summary>
        /// 月から観測可能な宇宙まで、カメラが後退し続けて天体の大きさの違いを見せるSceneです。2026-10-02のユーザー判断で独立した製品デモとして同梱し、
        /// Build Settingsには登録しません。Docs/Plans/CosmicScaleDesign.mdを参照してください。
        /// </summary>
        public const string CosmicScaleScenePath="Assets/Omni/Demo/CosmicScale/CosmicScale.unity";

        /// <summary>
        /// 月 → 地球 → 太陽 → 天の川銀河 → 局所銀河群 → 超銀河団 → フィラメント → 観測可能な宇宙の入れ子を、実際の配置の3D空間で見せるSceneです。
        /// 2026-10-03のユーザー判断でCosmicScaleデモの2つ目のSceneとして同梱し、Build Settingsには登録しません。Docs/Plans/CosmicHierarchyDesign.mdを参照してください。
        /// </summary>
        public const string CosmicHierarchyScenePath="Assets/Omni/Demo/CosmicScale/CosmicHierarchy.unity";

        /// <summary>
        /// 人工惑星アステリアの恒星系を、移民船の到着から地上の施設まで約10分の物語で見せるSceneです（形はすべて実行時に手続き生成）。
        /// 2026-10-03のユーザー依頼で独立した製品デモとして作り、Build Settingsには登録しません。Docs/Plans/AsteriaDesign.mdを参照してください。
        /// </summary>
        public const string AsteriaScenePath="Assets/Omni/Demo/Asteria/Asteria.unity";
    }
}
