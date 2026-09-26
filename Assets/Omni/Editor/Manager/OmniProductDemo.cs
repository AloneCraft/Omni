namespace Omni.Editor.Manager
{
    /// <summary>
    /// 製品デモ(Build Settingsの先頭に置くScene)です。2026-09-25のユーザー判断で、受入(P11 WebGPU、P12 DX12)を通った
    /// Earth to Moon 2へ切り替えました。旧Earth to Moonは並存するデモとして残し、旧デモ専用の道具
    /// (性能計測Player、検証用にSceneを開くコマンド)はそのまま旧Sceneを使います。
    /// </summary>
    public static class OmniProductDemo
    {
        /// <summary>製品デモのSceneです。</summary>
        public const string ScenePath="Assets/Omni/Demo/EarthToMoon2/EarthToMoon2.unity";

        /// <summary>並存する旧デモのSceneです。</summary>
        public const string LegacyScenePath="Assets/Omni/Demo/EarthToMoon/EarthToMoon.unity";

        /// <summary>
        /// 並存する太陽系の軌道シミュレーション(実寸、JPL暦、NASA画像)のSceneです。2026-09-26のユーザー判断で製品デモとして同梱し、
        /// Build Settingsには登録しません(先頭はEarthToMoon2のまま)。Docs/Plans/SolarSystemDesign.mdを参照してください。
        /// </summary>
        public const string SolarSystemScenePath="Assets/Omni/Demo/SolarSystem/SolarSystem.unity";
    }
}
