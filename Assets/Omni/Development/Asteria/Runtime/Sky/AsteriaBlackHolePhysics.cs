using System;

namespace Omni.Asteria{
    /// <summary>
    /// ブラックホールの運転の状態（設計書 AsteriaBlackHole.md §7 の表。並びは f の小さい順）。エディントン比 f = L / L_Edd は <see cref="AsteriaBlackHolePhysics.EddingtonFraction"/>。
    /// 各状態の説明の W/m² は惑星での全放射の放射照度、「主星の」は主星の放射照度（照明の単位 1。<see cref="AsteriaBlackHolePhysics.StarIrradiance"/>）との比、
    /// 最後の K は物理の色（PhysicalColor）の円盤の基準の輝度温度 T_peak（仰角 6°。<see cref="AsteriaBlackHolePhysics.PeakTemperature"/>）。
    /// </summary>
    public enum AsteriaBlackHoleState{
        /// <summary>休止（f = 1e-10。0.21 W/m²、主星の 0.10%。200 K）。</summary>
        Dormant,
        /// <summary>静穏（f = 1e-9。2.1 W/m²、主星の 1.0%。天の川銀河の中心 Sgr A* 級の暗さ。356 K）。</summary>
        Quiet,
        /// <summary>減給餌（f = 1.5e-7。312 W/m²、主星の 1.6 倍。1,246 K で暗い赤）。</summary>
        Reduced,
        /// <summary>通常運転（f = 4.5e-7。937 W/m²、主星の 4.7 倍。主星と合わせて惑星を温める居住の条件。1,640 K で赤橙の帯）。既定。</summary>
        Operating,
        /// <summary>増給餌（f = 9e-7。1,874 W/m²、主星の 9.4 倍。数時間〜数日。屋外活動を制限。1,951 K）。</summary>
        Boosted,
        /// <summary>フレア・事故（f = 1e-5。2.08×10⁴ W/m²、主星の 105 倍。露出すれば致命的。3,561 K）。</summary>
        Flare,
        /// <summary>大事故（f = 1e-4。2.08×10⁵ W/m²、主星の 1,047 倍。海が沸く規模。6,333 K）。</summary>
        Catastrophe,
    }

    /// <summary>
    /// ブラックホールの明るさの換算（設計書 §7）。f（L_Edd に対する光度の割合）→ 観測者での全放射の放射照度 → 空のシェーダーの画素値の倍率。
    /// シェーダーの単位は地表の照明と同じ: 大気の外の主星が白い面に真上から当たると 1（放射照度 E★ = <see cref="StarIrradiance"/>、白い面の放射輝度 E★/π）。
    /// 像の全放射の形状 I_shape（円盤の最大強度 = 1）の立体角積分を J [sr] とすると、画素の放射輝度 = scale × I_shape × (色の表)、scale = π F / (E★ J)。
    /// （像を立体角で積分すると F になる: ∫ I_b dΩ = F、I_b = (F/J) I_shape、画素値 = π I_b / E★。）
    /// 色（PhysicalColor）: 円盤は光学的に厚い熱放射とみなし、局所の全放射輝度 I_b の輝度温度 T = (π I_b / σ)^(1/4) を色温度にする。基準の温度は
    /// T_peak = (π F / (σ J))^(1/4)（<see cref="PeakTemperature"/>）で、局所の温度は T_peak g (F(r)/F_peak)^(1/4)（g⁴ I_shape = 局所の全放射輝度の形状なので輝度温度も g 倍）。
    /// T_peak は g = 1・F(r) = F_peak の点の輝度温度で、像のどこにも現れない（F_peak の r = 49/12 Rs には重力赤方偏移 0.795 が残る）。像で観測される最高の輝度温度は T_peak の約 1.33 倍
    /// （近づく側。模様で最大 1.38 倍、フレア強さ 0.25 で 1.46 倍）、遠ざかる側は重力赤方偏移とドップラーで 0.8 倍以下。
    /// 時間の基準 Rs/c = 24.6 時間（GM/c³ = 12.3 時間）。主星（とアステリア）は距離 78.322 Rs（13,916 AU、光で 80.4 日）を 17.30 年で公転する（速さ 0.0799 c）。
    /// </summary>
    public static class AsteriaBlackHolePhysics{
        /// <summary>ブラックホールの質量（太陽質量。寸法表 blackHole.massSolar）。Rs = 2.658×10¹³ m（177.7 AU）。</summary>
        public const double MassSolar=9e9;
        /// <summary>
        /// 照明の単位 1 の放射照度 E★（W/m²）: 主星（K2V、0.32 L☉）が距離 1.48 AU（寸法表 planet.orbit.semiMajorAxisAU）で、大気の外の白い面に真上から当たる放射照度。
        /// 地球の太陽定数（1,361 W/m²）の 0.146 倍。シェーダーの照明の値はこの単位で、昼の光の弱さは露出で吸収する。
        /// </summary>
        public const double StarIrradiance=198.86;
        /// <summary>エディントン光度（太陽質量あたり、W）。L_Edd = 1.26e31 W × 質量。</summary>
        public const double EddingtonLuminosityPerSolarMass=1.26e31;
        public const double GravitationalConstant=6.67430e-11;
        public const double LightSpeed=2.99792458e8;
        /// <summary>太陽質量（kg。寸法表の solarMass）。</summary>
        public const double SolarMassKilograms=1.98847e30;
        /// <summary>Stefan–Boltzmann 定数 σ = 2π⁵k⁴/(15h³c²)（W/m²/K⁴。AsteriaBlackHoleColor.BolometricRadiance(T) = σT⁴/π の σ。試験が一致を確かめる）。</summary>
        public const double StefanBoltzmann=5.670374419e-8;

        /// <summary>f = 通常運転（4.5e-7。寸法表 blackHole.eddingtonFraction）。円盤の色を赤橙（仰角 6° の T_peak 約 1,640 K）に保つ値で、惑星での全放射は 937 W/m²。</summary>
        public const double DefaultEddingtonFraction=4.5e-7;

        /// <summary>シュワルツシルト半径 Rs = 2GM/c²（m）。</summary>
        public static double SchwarzschildRadiusMeters=>2.0*GravitationalConstant*MassSolar*SolarMassKilograms/(LightSpeed*LightSpeed);

        /// <summary>観測者（アステリア）までの距離（m）。</summary>
        public static double ObserverDistanceMeters=>AsteriaBlackHoleLens.ObserverDistance*SchwarzschildRadiusMeters;

        /// <summary>運転の状態のエディントン比 f。</summary>
        public static double EddingtonFraction(AsteriaBlackHoleState state){
            switch(state){
                case AsteriaBlackHoleState.Dormant:return 1e-10;
                case AsteriaBlackHoleState.Quiet:return 1e-9;
                case AsteriaBlackHoleState.Reduced:return 1.5e-7;
                case AsteriaBlackHoleState.Operating:return DefaultEddingtonFraction;
                case AsteriaBlackHoleState.Boosted:return 9e-7;
                case AsteriaBlackHoleState.Flare:return 1e-5;
                case AsteriaBlackHoleState.Catastrophe:return 1e-4;
                default:throw new ArgumentOutOfRangeException(nameof(state),state,null);
            }
        }

        /// <summary>光度 L = f L_Edd（W）。</summary>
        public static double LuminosityWatts(double eddingtonFraction)=>eddingtonFraction*EddingtonLuminosityPerSolarMass*MassSolar;

        /// <summary>観測者での全放射の放射照度 F = L / (4π d²)（W/m²。等方）。f = 4.5e-7 で 937 W/m²。</summary>
        public static double IrradianceWattPerSquareMeter(double eddingtonFraction){
            double d=ObserverDistanceMeters;
            return LuminosityWatts(eddingtonFraction)/(4.0*Math.PI*d*d);
        }

        /// <summary>F / E★（照明の単位。f = 4.5e-7 で 4.71、主星の 4.7 倍）。</summary>
        public static double StarIrradianceRatio(double eddingtonFraction)=>IrradianceWattPerSquareMeter(eddingtonFraction)/StarIrradiance;

        /// <summary>空のシェーダーの画素値の倍率 scale = π F / (E★ J(el))（露出 1 のとき。f = 4.5e-7、仰角 6° で 2,064）。</summary>
        public static double PixelScale(double eddingtonFraction,double elevationDeg){
            return Math.PI*StarIrradianceRatio(eddingtonFraction)/AsteriaBlackHoleImage.FluxIntegral(elevationDeg);
        }

        /// <summary>
        /// 像の全放射輝度の基準の輝度温度 T_peak = (π F / (σ J(el)))^(1/4)（K）: I_shape = 1（円盤の最大強度。g = 1・F(r) = F_peak）の画素の全放射輝度 I_b = (F/J) I_shape が黒体の σT⁴/π に等しい温度。
        /// F は観測者での全放射の放射照度、J(el) は像の立体角積分（<see cref="AsteriaBlackHoleImage.FluxIntegral"/>）。f = 4.5e-7、仰角 6° で約 1,640 K、f = 1e-4 で約 6,330 K（F^(1/4) に比例）。
        /// 像のどこにも現れない基準値で、観測される最高の輝度温度は約 1.33 倍（近づく側）、遠ざかる側は 0.8 倍以下（<see cref="AsteriaBlackHolePhysics"/> の説明）。
        /// </summary>
        public static double PeakTemperature(double eddingtonFraction,double elevationDeg){
            double irradiance=IrradianceWattPerSquareMeter(eddingtonFraction);
            return Math.Pow(Math.PI*irradiance/(StefanBoltzmann*AsteriaBlackHoleImage.FluxIntegral(elevationDeg)),0.25);
        }
    }
}
