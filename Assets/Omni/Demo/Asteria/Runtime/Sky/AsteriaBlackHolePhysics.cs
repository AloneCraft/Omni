using System;

namespace Omni.Asteria{
    /// <summary>ブラックホールの運転の状態（設計書 AsteriaBlackHole.md §7 の表）。エディントン比 f = L / L_Edd は <see cref="AsteriaBlackHolePhysics.EddingtonFraction"/>。</summary>
    public enum AsteriaBlackHoleState{
        /// <summary>休止（f = 1e-10。惑星での照度 0.45 W/m²、S0 の 0.03%）。</summary>
        Dormant,
        /// <summary>静穏（f = 1e-9。4.5 W/m²、S0 の 0.33%。天の川銀河の中心 Sgr A* 級の暗さ）。</summary>
        Quiet,
        /// <summary>通常運転の上限（f = 3e-9。13.4 W/m²、S0 の 1%。居住の条件）。既定。</summary>
        Operating,
        /// <summary>増給餌（f = 1e-8。45 W/m²、S0 の 3.3%。数時間〜数日。屋外活動を制限）。</summary>
        Boosted,
        /// <summary>強い増光（f = 1e-7。450 W/m²、S0 の 33%。防護の中で待つ）。</summary>
        Brightening,
        /// <summary>フレア・事故（f = 1e-6。4,470 W/m²、S0 の 3.3 倍。露出すれば致命的）。</summary>
        Flare,
        /// <summary>大事故（f = 1e-5。44,700 W/m²、S0 の 33 倍。海が沸く規模）。</summary>
        Catastrophe,
    }

    /// <summary>
    /// ブラックホールの明るさの換算（設計書 §7）。f（L_Edd に対する光度の割合）→ 観測者での全放射の放射照度 → 空のシェーダーの画素値の倍率。
    /// シェーダーの単位は地表と同じ（大気の外の主星が白い面に真上から当たると 1 = 放射輝度 S0/π）。
    /// 像の全放射の形状 I_shape（円盤の最大強度 = 1）の立体角積分を J [sr] とすると、画素の放射輝度 = scale × I_shape × (色の表)、scale = π F / (S0 J)。
    /// （像を立体角で積分すると F になる: ∫ I_b dΩ = F、I_b = (F/J) I_shape、画素値 = π I_b / S0。）
    /// </summary>
    public static class AsteriaBlackHolePhysics{
        /// <summary>ブラックホールの質量（太陽質量）。設計書 §3 の推奨値。</summary>
        public const double MassSolar=2e9;
        /// <summary>太陽定数 S0（W/m²）。アステリアは主星から地球と同じ日射を受ける（寸法表の semiMajorAxisAU: Earth-equivalent insolation）。</summary>
        public const double SolarConstant=1361.0;
        /// <summary>エディントン光度（太陽質量あたり、W）。L_Edd = 1.26e31 W × 質量。</summary>
        public const double EddingtonLuminosityPerSolarMass=1.26e31;
        public const double GravitationalConstant=6.67430e-11;
        public const double LightSpeed=2.99792458e8;
        /// <summary>太陽質量（kg。寸法表の solarMass）。</summary>
        public const double SolarMassKilograms=1.98847e30;

        /// <summary>f = 通常運転の上限（3e-9）。</summary>
        public const double DefaultEddingtonFraction=3e-9;

        /// <summary>シュワルツシルト半径 Rs = 2GM/c²（m）。</summary>
        public static double SchwarzschildRadiusMeters=>2.0*GravitationalConstant*MassSolar*SolarMassKilograms/(LightSpeed*LightSpeed);

        /// <summary>観測者（アステリア）までの距離（m）。</summary>
        public static double ObserverDistanceMeters=>AsteriaBlackHoleLens.ObserverDistance*SchwarzschildRadiusMeters;

        /// <summary>運転の状態のエディントン比 f。</summary>
        public static double EddingtonFraction(AsteriaBlackHoleState state){
            switch(state){
                case AsteriaBlackHoleState.Dormant:return 1e-10;
                case AsteriaBlackHoleState.Quiet:return 1e-9;
                case AsteriaBlackHoleState.Operating:return DefaultEddingtonFraction;
                case AsteriaBlackHoleState.Boosted:return 1e-8;
                case AsteriaBlackHoleState.Brightening:return 1e-7;
                case AsteriaBlackHoleState.Flare:return 1e-6;
                case AsteriaBlackHoleState.Catastrophe:return 1e-5;
                default:throw new ArgumentOutOfRangeException(nameof(state),state,null);
            }
        }

        /// <summary>光度 L = f L_Edd（W）。</summary>
        public static double LuminosityWatts(double eddingtonFraction)=>eddingtonFraction*EddingtonLuminosityPerSolarMass*MassSolar;

        /// <summary>観測者での全放射の放射照度 F = L / (4π d²)（W/m²。等方）。f = 3e-9 で 13.4 W/m²。</summary>
        public static double IrradianceWattPerSquareMeter(double eddingtonFraction){
            double d=ObserverDistanceMeters;
            return LuminosityWatts(eddingtonFraction)/(4.0*Math.PI*d*d);
        }

        /// <summary>F / S0（f = 3e-9 で 0.985%）。</summary>
        public static double SolarConstantRatio(double eddingtonFraction)=>IrradianceWattPerSquareMeter(eddingtonFraction)/SolarConstant;

        /// <summary>空のシェーダーの画素値の倍率 scale = π F / (S0 J(el))（露出 1 のとき）。</summary>
        public static double PixelScale(double eddingtonFraction,double elevationDeg){
            return Math.PI*SolarConstantRatio(eddingtonFraction)/AsteriaBlackHoleImage.FluxIntegral(elevationDeg);
        }
    }
}
