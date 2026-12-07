using System;

namespace Omni.Asteria{
    /// <summary>
    /// ブラックホールを第 2 の光源にするときの、可視の放射照度（設計書 DevelopmentDocs/Plans/AsteriaBlackHole.md §7・§13・§17.7）。
    /// 単位は地表の照明と同じ: 大気の外の主星（198.86 W/m²、<see cref="AsteriaBlackHolePhysics.StarIrradiance"/>）が白い面に真上から当たると R = 1（主星の色は (1, 0.793, 0.632)）。
    /// 全放射 F をそのまま足すと、赤外が主の円盤（全放射の 96% が 1 µm より長い）を可視として足すことになるので、像の画素ごとの輝度温度の黒体の可視の色を足し合わせる:
    ///   E_rgb(f, el) = F(f) / E★ × Σ_k ŵ_k(el) chroma(T_peak(f, el) t_k)
    /// ŵ_k(el) は像の全放射の重みの、輝度温度の比 t = T / T_peak のヒストグラム（f によらない。<see cref="AsteriaBlackHoleLightTable"/>）、chroma は黒体の可視の色
    /// （<see cref="AsteriaBlackHoleColor.ReferenceChroma"/>。全放射輝度 1 あたり、5,013 K の R で割った線形 sRGB。空の物理の色と同じ定義）。
    /// 通常運転（f = 4.5e-7）・仰角 6° で (0.0405, 0.0098, 0.0004)、輝度 0.0157（主星の 1.9%、法線入射で約 309 lx）。f にも仰角にも単調（f で増え、仰角で減る）。
    /// 光源の形: 円盤の像（直径 28.65°）の中心を向きとし、明暗の境と地平線は角半径 <see cref="AngularRadius"/> の広がった光源としてぼかす（HLSL AsteriaLighting.hlsl）。
    /// </summary>
    public static class AsteriaBlackHoleLight{
        /// <summary>
        /// 広がった光源の角半径（rad。0.25 rad = 14.3° は円盤の像の半分の長さ 14.3°）。明暗の境（wrap）、地平線・惑星の縁の半影に使う。
        /// 帯が地平線に縦に昇るデモの日では、帯の上の端が中心より約 1 時間早く（17:11）昇り、下の端は約 1 時間遅く昇るので、中心の出（18:10）の前後 ±1 時間で光が増える。
        /// 円の光源の ±0.25 rad の移り変わり（±1 時間）と同じ長さになる。熱の 90% は中心から 8.3° 以内なので、エネルギーの広がりとしては大きめ。
        /// </summary>
        public const double AngularRadius=0.25;
        /// <summary>
        /// 夜の星明かり（lx）。地球の月の無い晴れた夜空（星と大気光）は 0.001〜0.002 lx。アンドロメダの円盤の中から見る夜空もこの桁とみなす。照明の単位で約 1.2e-7 で、表示ではほぼ黒。
        /// ブラックホールが空にある夜の明るさ（地上で数十〜260 lx）の 1e-5 程度なので、ブラックホールの夜には効かない。ブラックホールが地平線のずっと下の夜（同じ側の季節）は、物理どおり闇（灯りだけ）になる。
        /// </summary>
        public const double StarlightLux=0.002;

        /// <summary>照明の単位 1（主星が白い面に真上から当たる量）の照度（lx）: E★ × 主星（5,013 K の黒体）の視感効果度。約 16,230 lx。</summary>
        public static double UnitIlluminanceLux=>s_UnitIlluminanceLux;
        private static readonly double s_UnitIlluminanceLux=AsteriaBlackHolePhysics.StarIrradiance*AsteriaBlackHoleColor.LuminousEfficacyCie(AsteriaBlackHoleColor.ReferenceTemperature);

        /// <summary>照明の単位 1 の主星の色の輝度（0.2126 R + 0.7152 G + 0.0722 B。約 0.825）。</summary>
        public static double UnitLuminance=>s_UnitLuminance;
        private static readonly double s_UnitLuminance=ComputeUnitLuminance();

        private static double ComputeUnitLuminance(){
            AsteriaBlackHoleColor.ReferenceChroma(AsteriaBlackHoleColor.ReferenceTemperature,out double r,out double g,out double b);
            return Luminance(r,g,b);
        }

        /// <summary>線形 sRGB の輝度。</summary>
        public static double Luminance(double r,double g,double b)=>0.2126*r+0.7152*g+0.0722*b;

        /// <summary>照明の単位の RGB の放射照度 → 照度（lx）。</summary>
        public static double Lux(double r,double g,double b)=>Luminance(r,g,b)/UnitLuminance*UnitIlluminanceLux;

        /// <summary>夜の星明かり（照明の単位。白い面の輝度で表した値）。</summary>
        public static double StarlightIrradiance=>StarlightLux/UnitIlluminanceLux;

        /// <summary>
        /// 大気の外で、ブラックホールの方向に垂直な面が受ける可視の放射照度（照明の単位の線形 sRGB）。f はエディントン比、elevationDeg は観測者の円盤面からの仰角（度。符号は無視し、1°〜10° に収める）。
        /// 仰角は 1° 刻みの行の値を線形補間する（各行は、その行の仰角の T_peak で求める）。
        /// </summary>
        public static void Irradiance(double eddingtonFraction,double elevationDeg,out double r,out double g,out double b){
            double e=Math.Clamp(Math.Abs(elevationDeg),AsteriaBlackHoleLightTable.FirstElevationDegrees,AsteriaBlackHoleLightTable.LastElevationDegrees);
            int i=Math.Min((int)Math.Floor(e),AsteriaBlackHoleLightTable.LastElevationDegrees-1);
            double t=e-i;
            Row(i,eddingtonFraction,out double r0,out double g0,out double b0);
            if(t<=0.0){r=r0;g=g0;b=b0;return;}
            Row(i+1,eddingtonFraction,out double r1,out double g1,out double b1);
            r=r0+(r1-r0)*t;
            g=g0+(g1-g0)*t;
            b=b0+(b1-b0)*t;
        }

        /// <summary>仰角 elevationDeg（整数、1..10）の行の放射照度。</summary>
        private static void Row(int elevationDeg,double eddingtonFraction,out double r,out double g,out double b){
            int row=elevationDeg-AsteriaBlackHoleLightTable.FirstElevationDegrees;
            int bins=AsteriaBlackHoleLightTable.Bins;
            double peak=AsteriaBlackHolePhysics.PeakTemperature(eddingtonFraction,elevationDeg);
            double ratio=AsteriaBlackHolePhysics.StarIrradianceRatio(eddingtonFraction);
            r=0;g=0;b=0;
            for(int k=0;k<bins;k++){
                double w=AsteriaBlackHoleLightTable.Weights[row*bins+k];
                if(w<=0){continue;}
                double temperature=peak*AsteriaBlackHoleLightTable.Ratios[row*bins+k];
                // 300 K 未満の黒体の可視は 5e-25 未満（物理の色の表の下端と同じ）
                if(temperature<AsteriaBlackHoleColor.PhysicalTemperatureMin){continue;}
                AsteriaBlackHoleColor.ReferenceChroma(temperature,out double cr,out double cg,out double cb);
                r+=w*cr;g+=w*cg;b+=w*cb;
            }
            r*=ratio;g*=ratio;b*=ratio;
        }
    }
}
