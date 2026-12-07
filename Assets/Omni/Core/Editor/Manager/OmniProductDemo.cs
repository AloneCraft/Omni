namespace Omni.Editor.Manager
{
    /// <summary>
    /// 製品デモ(Build Settingsの先頭に置くScene)です。2026-09-25のユーザー判断で、受入(P11 WebGPU、P12 DX12)を通った
    /// Earth to Moon 2へ切り替え、2026-09-30に旧Earth to Moonを削除して、EarthToMoonの名前へ改めました。
    /// </summary>
    public static class OmniProductDemo
    {
        /// <summary>製品デモのSceneです。</summary>
        public static string ScenePath=>OmniProductPaths.DemoPath("EarthToMoon/EarthToMoon.unity");

        /// <summary>
        /// 並存する太陽系の軌道シミュレーション(実寸、JPL暦、NASA画像)のSceneです。2026-09-26のユーザー判断で製品デモとして同梱し、
        /// Build Settingsには登録しません(先頭はEarthToMoonのまま)。DevelopmentDocs/Plans/SolarSystemDesign.mdを参照してください。
        /// </summary>
        public static string SolarSystemScenePath=>OmniProductPaths.DemoPath("SolarSystem/SolarSystem.unity");

        /// <summary>
        /// サッカーボールから観測可能な宇宙まで、カメラが後退し続けて天体の大きさの違いを見せるSceneです。2026-10-02のユーザー判断で独立した製品デモとして同梱し、
        /// Build Settingsには登録しません。DevelopmentDocs/Plans/CosmicScaleDesign.mdを参照してください。
        /// </summary>
        public static string CosmicScaleScenePath=>OmniProductPaths.DemoPath("CosmicScale/CosmicScale.unity");

        /// <summary>
        /// 月 → 地球 → 太陽 → 天の川銀河 → 局所銀河群 → 超銀河団 → フィラメント → 観測可能な宇宙の入れ子を、実際の配置の3D空間で見せるSceneです。
        /// 2026-10-03のユーザー判断でCosmicScaleデモの2つ目のSceneとして同梱し、Build Settingsには登録しません。DevelopmentDocs/Plans/CosmicHierarchyDesign.mdを参照してください。
        /// </summary>
        public static string CosmicHierarchyScenePath=>OmniProductPaths.DemoPath("CosmicScale/CosmicHierarchy.unity");

        /// <summary>
        /// 宇宙で起きる突発的な現象（パルサー、ブラックホールや中性子星の合体、フレア、超新星、ジェット、銀河の衝突など）を、時間スケールの短い順に連続で見せるSceneです。
        /// 2026-10-05のユーザー判断でCosmicScaleデモの3つ目のSceneとして同梱し、Build Settingsには登録しません。DevelopmentDocs/Plans/CosmicEventsDesign.mdを参照してください。
        /// </summary>
        public static string CosmicEventsScenePath=>OmniProductPaths.DemoPath("CosmicScale/CosmicEvents.unity");

        /// <summary>
        /// 月のデータ(高さ)をネットワークからストリーミングして、全球から地面まで詳細化しながら周回するSceneです。Build Settingsには登録しません。
        /// ストリーミングのランタイムは Assets/Omni/Experimental/Core/VirtualGeometry/Streaming/Common、仕様は DevelopmentDocs/Plans/StreamingRuntime.md と DevelopmentDocs/Plans/MoonDesign.md を参照してください。
        /// </summary>
        public static string MoonScenePath=>OmniProductPaths.DemoPath("Moon/Moon.unity");
    }
}
