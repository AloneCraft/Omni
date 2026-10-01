using System;

namespace Omni.Galaxy{
    /// <summary>
    /// Galaxyの見た目だけを定義する1天体分のPresentation値です。
    /// 天体の直径・質量・自転軸傾斜・軌道は保持せず、共有CelestialCatalogから取得します。
    /// </summary>
    public readonly struct GalaxyBodyPresentation{
        /// <summary>共有CelestialCatalogと一致する天体キーです。</summary>
        public readonly string Key;

        /// <summary>演出用の自転速度（度/秒）です。</summary>
        public readonly float SpinDegreesPerSecond;

        /// <summary>アルベドテクスチャのアセットパスです。</summary>
        public readonly string AlbedoTexturePath;

        /// <summary>自己発光テクスチャのアセットパスです。不要な場合は空文字です。</summary>
        public readonly string EmissionTexturePath;

        /// <summary>自己発光のHDR強度です。</summary>
        public readonly float EmissionHdrIntensity;

        /// <summary>Galaxyの表示用リングメッシュを付ける場合はtrueです。</summary>
        public readonly bool HasRingVisual;

        /// <summary>
        /// Galaxy表示用のテクスチャ・演出定数を構築します。
        /// </summary>
        /// <param name="key">共有CelestialCatalogと同じ天体キー。</param>
        /// <param name="spinDegreesPerSecond">演出用自転速度（度/秒）。</param>
        /// <param name="albedoTexturePath">アルベドテクスチャのAssetパス。</param>
        /// <param name="emissionTexturePath">発光テクスチャのAssetパス。不要なら空文字。</param>
        /// <param name="emissionHdrIntensity">発光HDR強度。</param>
        /// <param name="hasRingVisual">リングメッシュを表示する場合はtrue。</param>
        public GalaxyBodyPresentation(string key,float spinDegreesPerSecond,string albedoTexturePath,string emissionTexturePath,float emissionHdrIntensity,bool hasRingVisual){
            this.Key=key??string.Empty;
            this.SpinDegreesPerSecond=spinDegreesPerSecond;
            this.AlbedoTexturePath=albedoTexturePath??string.Empty;
            this.EmissionTexturePath=emissionTexturePath??string.Empty;
            this.EmissionHdrIntensity=emissionHdrIntensity;
            this.HasRingVisual=hasRingVisual;
        }
    }

    /// <summary>
    /// Galaxyデモ固有のテクスチャ、発光、自転速度、星空などのPresentation SoTです。
    /// 物理定数をここへ追加してはならず、必ず共有CelestialCatalogを利用します。
    /// </summary>
    public static class GalaxyPresentationCatalog{
        /// <summary>既存プロジェクト内の天体テクスチャ置き場です。</summary>
        private const string DemoTextureFolder="Assets/Development/Tests/LegacyScenarios/PlanetTour/";

        /// <summary>Galaxyデモ専用テクスチャ置き場です。</summary>
        private const string GalaxyTextureFolder="Assets/Development/Tests/LegacyScenarios/Galaxy/Textures/";

        /// <summary>太陽のテクスチャは発光にも使います。</summary>
        public const string SunTexturePath=DemoTextureFolder+"8k_sun.jpg";

        /// <summary>星空スカイボックス用のパノラマテクスチャです。</summary>
        public const string StarfieldTexturePath=GalaxyTextureFolder+"8k_stars_milky_way.jpg";

        /// <summary>土星の環の表示テクスチャです。</summary>
        public const string SaturnRingTexturePath=GalaxyTextureFolder+"8k_saturn_ring_alpha.png";

        /// <summary>Galaxyが表示する各天体のテクスチャ・演出値です。</summary>
        public static readonly GalaxyBodyPresentation[] Bodies={
            new GalaxyBodyPresentation("Moon",0.35f,GalaxyTextureFolder+"8k_moon.jpg",string.Empty,0.0f,false),
            new GalaxyBodyPresentation("Mercury",0.30f,DemoTextureFolder+"8k_mercury.jpg",string.Empty,0.0f,false),
            new GalaxyBodyPresentation("Mars",0.58f,DemoTextureFolder+"8k_mars.jpg",string.Empty,0.0f,false),
            new GalaxyBodyPresentation("Venus",0.12f,DemoTextureFolder+"8k_venus_surface.jpg",string.Empty,0.0f,false),
            new GalaxyBodyPresentation("Earth",0.60f,DemoTextureFolder+"8k_earth_daymap.jpg",DemoTextureFolder+"8k_earth_nightmap.jpg",0.55f,false),
            new GalaxyBodyPresentation("Neptune",0.90f,DemoTextureFolder+"2k_neptune.jpg",string.Empty,0.0f,false),
            new GalaxyBodyPresentation("Uranus",0.85f,DemoTextureFolder+"2k_uranus.jpg",string.Empty,0.0f,false),
            new GalaxyBodyPresentation("Saturn",1.10f,DemoTextureFolder+"8k_saturn.jpg",string.Empty,0.0f,true),
            new GalaxyBodyPresentation("Jupiter",1.20f,DemoTextureFolder+"8k_jupiter.jpg",string.Empty,0.0f,false),
            new GalaxyBodyPresentation("Sun",0.08f,SunTexturePath,SunTexturePath,3.5f,false),
        };

        /// <summary>キーからPresentation値を取得します。見つからない場合は例外です。</summary>
        public static GalaxyBodyPresentation Get(string key){
            if(TryGet(key,out GalaxyBodyPresentation presentation)){
                return presentation;
            }

            throw new ArgumentException($"Galaxy Presentationに存在しない天体キーです: {key}",nameof(key));
        }

        /// <summary>キーからPresentation値を取得します。</summary>
        public static bool TryGet(string key,out GalaxyBodyPresentation presentation){
            if(!string.IsNullOrEmpty(key)){
                for(int i=0;i<Bodies.Length;i++){
                    if(string.Equals(Bodies[i].Key,key,StringComparison.Ordinal)){
                        presentation=Bodies[i];
                        return true;
                    }
                }
            }

            presentation=default;
            return false;
        }
    }
}
