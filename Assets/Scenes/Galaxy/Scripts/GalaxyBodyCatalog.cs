using System;
using Omni.Core;

namespace Omni.Galaxy{
    /// <summary>
    /// Galaxyデモに登場する1天体の静的データです。直径は実測値（メートル）で、
    /// このカタログがキャプションの倍率表記・配置・メッシュ選択すべての唯一の正本になります。
    /// <para>
    /// ScriptableObjectにしていないのは、シーンが完全にコード生成であるため
    /// Inspector編集の利点が無く、逆にEditorビルダー／ランタイムDirector／EditModeテストの
    /// 3者が同一の値を参照できることの方が重要だからです（キャプションの「約11倍」といった
    /// 文言が実データと食い違わないことをテストで機械的に保証できます）。
    /// </para>
    /// </summary>
    public readonly struct GalaxyBodyInfo{
        /// <summary>天体を一意に指すキー。ショット定義やキャプションからの参照名です。</summary>
        public readonly string Key;

        /// <summary>画面に出す表示名。</summary>
        public readonly string DisplayName;

        /// <summary>実直径（メートル）。LogicalTransformのScaleへそのまま入ります（球メッシュが直径1mのため）。</summary>
        public readonly LogicalScalar DiameterMeters;

        /// <summary>自転軸の傾き（度）。初期回転として焼き込みます。</summary>
        public readonly float AxialTiltDegrees;

        /// <summary>演出用の自転速度（度/秒）。実自転周期は動画尺では見えないため誇張しています。</summary>
        public readonly float SpinDegreesPerSecond;

        /// <summary>アルベドテクスチャのアセットパス。</summary>
        public readonly string AlbedoTexturePath;

        /// <summary>自己発光テクスチャのアセットパス。太陽と地球（夜側の街明かり）のみ。不要ならnull。</summary>
        public readonly string EmissionTexturePath;

        /// <summary>自己発光のHDR強度。0なら発光しません。</summary>
        public readonly float EmissionHdrIntensity;

        /// <summary>環を持つか（土星のみtrue）。</summary>
        public readonly bool HasRing;

        public GalaxyBodyInfo(string key,string displayName,LogicalScalar diameterMeters,float axialTiltDegrees,float spinDegreesPerSecond,string albedoTexturePath,string emissionTexturePath,float emissionHdrIntensity,bool hasRing){
            this.Key=key;
            this.DisplayName=displayName;
            this.DiameterMeters=diameterMeters;
            this.AxialTiltDegrees=axialTiltDegrees;
            this.SpinDegreesPerSecond=spinDegreesPerSecond;
            this.AlbedoTexturePath=albedoTexturePath;
            this.EmissionTexturePath=emissionTexturePath;
            this.EmissionHdrIntensity=emissionHdrIntensity;
            this.HasRing=hasRing;
        }

        /// <summary>半径（メートル）。カメラの最接近距離の算出に使います。</summary>
        public LogicalScalar RadiusMeters{
            get{
                if(!LogicalScalar.TryScaleByPowerOfTwo(this.DiameterMeters,-1,out LogicalScalar radius)){
                    throw new InvalidOperationException($"天体半径をLogical型で計算できません: {this.Key}");
                }

                return radius;
            }
        }
    }

    /// <summary>
    /// Galaxyデモの天体データ表です。<see cref="Bodies"/>は直径の昇順に並んでおり、
    /// 一列整列（Lineup）の並び順としてそのまま使えます。
    /// <para>
    /// 直径はいずれも赤道直径の実測値です。キャプションで倍率を語る箇所は必ず
    /// <see cref="DiameterRatio"/> を通し、文言と数値が食い違わないようにしてください。
    /// </para>
    /// </summary>
    public static class GalaxyBodyCatalog{
        /// <summary>既存プロジェクト内の8Kテクスチャ置き場。</summary>
        private const string DemoTextureFolder="Assets/Scenes/Demo/";

        /// <summary>Galaxyデモ用に新規取得したテクスチャ置き場。</summary>
        private const string GalaxyTextureFolder="Assets/Scenes/Galaxy/Textures/";

        /// <summary>太陽のテクスチャは発光にも使うため個別に公開します。</summary>
        public const string SunTexturePath=DemoTextureFolder+"8k_sun.jpg";

        /// <summary>星空スカイボックス用のパノラマテクスチャ。</summary>
        public const string StarfieldTexturePath=GalaxyTextureFolder+"8k_stars_milky_way.jpg";

        /// <summary>土星の環のテクスチャ（アルファ付き横1本のストリップ）。</summary>
        public const string SaturnRingTexturePath=GalaxyTextureFolder+"8k_saturn_ring_alpha.png";

        /// <summary>
        /// 直径の昇順に並んだ天体データです。Lineup（サイズ比較の一列整列）はこの順で配置します。
        /// </summary>
        public static readonly GalaxyBodyInfo[] Bodies={
            new GalaxyBodyInfo("Moon","Moon",Meters("3474800"),6.68f,0.35f,GalaxyTextureFolder+"8k_moon.jpg",null,0.0f,false),
            new GalaxyBodyInfo("Mercury","Mercury",Meters("4879400"),0.03f,0.30f,DemoTextureFolder+"8k_mercury.jpg",null,0.0f,false),
            new GalaxyBodyInfo("Mars","Mars",Meters("6779000"),25.19f,0.58f,DemoTextureFolder+"8k_mars.jpg",null,0.0f,false),
            new GalaxyBodyInfo("Venus","Venus",Meters("12104000"),177.36f,0.12f,DemoTextureFolder+"8k_venus_surface.jpg",null,0.0f,false),
            new GalaxyBodyInfo("Earth","Earth",Meters("12742000"),23.44f,0.60f,DemoTextureFolder+"8k_earth_daymap.jpg",DemoTextureFolder+"8k_earth_nightmap.jpg",0.55f,false),
            new GalaxyBodyInfo("Neptune","Neptune",Meters("49244000"),28.32f,0.90f,DemoTextureFolder+"2k_neptune.jpg",null,0.0f,false),
            new GalaxyBodyInfo("Uranus","Uranus",Meters("50724000"),97.77f,0.85f,DemoTextureFolder+"2k_uranus.jpg",null,0.0f,false),
            new GalaxyBodyInfo("Saturn","Saturn",Meters("116460000"),26.73f,1.10f,DemoTextureFolder+"8k_saturn.jpg",null,0.0f,true),
            new GalaxyBodyInfo("Jupiter","Jupiter",Meters("139820000"),3.13f,1.20f,DemoTextureFolder+"8k_jupiter.jpg",null,0.0f,false),
            new GalaxyBodyInfo("Sun","Sun",Meters("1392700000"),7.25f,0.08f,SunTexturePath,SunTexturePath,3.5f,false),
        };

        /// <summary>
        /// 土星の環の内縁半径（メートル）。C環の内縁の実測値です。
        /// </summary>
        /// <remarks>
        /// 比ではなく実寸で持つのは、天体の直径を平均直径で統一している都合で、
        /// 「半径の何倍」を手計算で書くと基準の取り違えが起きるためです。比は
        /// <see cref="SaturnRingInnerRadiusRatio"/> がここから導出します。
        /// </remarks>
        public static readonly LogicalScalar SaturnRingInnerRadiusMeters=Meters("74658000");

        /// <summary>
        /// 土星の環の外縁半径（メートル）。A環の外縁の実測値です。
        /// </summary>
        public static readonly LogicalScalar SaturnRingOuterRadiusMeters=Meters("136780000");

        /// <summary>
        /// 土星の環の内縁半径を、土星の半径を1とした比で返します。
        /// </summary>
        public static float SaturnRingInnerRadiusRatio{
            get{
                return DivideToDimensionlessFloat(SaturnRingInnerRadiusMeters,Get("Saturn").RadiusMeters);
            }
        }

        /// <summary>
        /// 土星の環の外縁半径を、土星の半径を1とした比で返します。
        /// </summary>
        public static float SaturnRingOuterRadiusRatio{
            get{
                return DivideToDimensionlessFloat(SaturnRingOuterRadiusMeters,Get("Saturn").RadiusMeters);
            }
        }

        /// <summary>
        /// 地球と月の実際の平均距離（メートル）。実距離カットで使います。
        /// </summary>
        public static readonly LogicalScalar EarthMoonDistanceMeters=Meters("384400000");

        /// <summary>
        /// 太陽と地球の実際の平均距離＝1天文単位（メートル）。
        /// </summary>
        public static readonly LogicalScalar SunEarthDistanceMeters=Meters("149597870700");

        /// <summary>
        /// キーから天体データを引きます。見つからない場合は例外を投げます
        /// （ショット定義のtypoをテストとビルド時に即座に検出するためです）。
        /// </summary>
        /// <param name="key">天体キー（"Earth"など。大文字小文字を区別します）。</param>
        public static GalaxyBodyInfo Get(string key){
            if(TryGet(key,out GalaxyBodyInfo body)){
                return body;
            }

            throw new ArgumentException($"Galaxyカタログに存在しない天体キーです: {key}",nameof(key));
        }

        /// <summary>
        /// キーから天体データを引きます。
        /// </summary>
        /// <param name="key">天体キー。nullや空文字ならfalseを返します。</param>
        /// <param name="body">見つかった天体データ。</param>
        public static bool TryGet(string key,out GalaxyBodyInfo body){
            if(!string.IsNullOrEmpty(key)){
                for(int i=0;i<Bodies.Length;i++){
                    if(string.Equals(Bodies[i].Key,key,StringComparison.Ordinal)){
                        body=Bodies[i];
                        return true;
                    }
                }
            }

            body=default;
            return false;
        }

        /// <summary>
        /// 2天体の直径比を返します。キャプションの「約11倍」といった表記は必ずこれを通してください。
        /// </summary>
        /// <param name="largerKey">大きい方の天体キー。</param>
        /// <param name="smallerKey">小さい方の天体キー。</param>
        public static float DiameterRatio(string largerKey,string smallerKey){
            return DivideToDimensionlessFloat(Get(largerKey).DiameterMeters,Get(smallerKey).DiameterMeters);
        }

        private static LogicalScalar Meters(string text){
            if(!LogicalScalar.TryParse(text,out LogicalScalar value)){
                throw new InvalidOperationException($"Logical距離を解析できません: {text}");
            }

            return value;
        }

        private static float DivideToDimensionlessFloat(in LogicalScalar numerator,in LogicalScalar denominator){
            if(!LogicalScalar.TryDivide(numerator,denominator,out LogicalScalar ratio)||!ratio.TryToFloat(out float value)){
                throw new InvalidOperationException("Logical比をfloat境界へ変換できません。");
            }

            return value;
        }
    }
}
