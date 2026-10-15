using System;

namespace Omni.Asteria{
    /// <summary>
    /// 黒体の色の表（アステリアの空のブラックホールの円盤の色）。全放射輝度 1 の黒体が可視光（380〜780 nm）で出す線形 sRGB を、
    /// 5,013 K（主星 K2V の有効温度）の R 成分で割った値。主星の色（AsteriaShading: 1.0, 0.80, 0.65）と単位が合い、
    /// 同じ全放射輝度の 5,013 K の黒体が主星と同じ画素値になります。可視光は全放射の一部（5,000 K で約 4 割、3,000 K で 1 割弱、10,000 K で約 3 割）で、
    /// 低温（赤い）ほど、高温（紫外が多い）ほど暗くなります。
    /// 表は 2 つで、等色関数が違います。
    /// 演出の色（PhysicalColor = false）の <see cref="Count"/> 点の表（1,000〜40,000 K。ln T で一様、HLSL が値を線形補間して引く。従来のまま）は、CIE 1931 等色関数の
    /// Wyman, Sloan, Shirley (2013) の多重ローブの解析近似（380〜780 nm、5 nm 刻み。<see cref="RgbPerBolometric"/>）で作ります。この近似は 1,000 K 未満の R 成分を標準値より小さく見積もる
    /// （1,000 K で 5%、680 K で 14%、500 K で 33%）ので、物理の色には使いません。
    /// 物理の色（PhysicalColor = true）の <see cref="PhysicalCount"/> 点の表（300〜40,000 K。値の 1/<see cref="PhysicalRoot"/> 乗を格納して補間する）は、標準の CIE 1931 2° 等色関数
    /// （360〜830 nm、5 nm 刻みの標準の表を <see cref="Cie1931"/> に埋め込み、Simpson 則で積分。<see cref="RgbPerBolometricCie"/>）で作ります。
    /// 物理の色の円盤は f が小さいと輝度温度が数百 K に下がり（静穏 f = 1e-9 で T_peak 356 K、減給餌 1.5e-7 でも 1,246 K）、可視の割合が桁で小さくなる（680 K で R = 8e-10、500 K で 3e-14）ので、従来の表（1,000 K 以上。
    /// 半精度の最小値 6e-8 に値が丸まる。値を線形補間するので 1,000〜1,300 K で R が最大 3.4%、G が最大 6.3% ずれる）では足りない。
    /// Python の基準実装は 仕様/Asteria/blackhole/blackbody.py（演出の色の表の基準。物理の色の表の基準は未反映）。
    /// </summary>
    public static class AsteriaBlackHoleColor{
        public const double TemperatureMin=1000.0;
        public const double TemperatureMax=40000.0;
        public const int Count=128;
        /// <summary>表の正規化に使う色温度（K）。主星 K2V の有効温度（寸法表 effectiveTemperatureK）。</summary>
        public const double ReferenceTemperature=5013.0;

        /// <summary>
        /// 物理の色の表（<see cref="FillPhysicalEntry"/>）の温度の範囲（K）と点数。下端 300 K は R 成分が 5.3e-25（これ未満の色温度は下端へ収める。輝度温度が 300 K 未満の画素の全放射輝度は
        /// σ(300 K)⁴/π = 146 W/m²/sr 以下で、照明の単位（主星の放射照度 198.86 W/m² の白い面）で 2.3 以下なので、下端の色を使っても画素値への寄与は 1.3e-24 未満）。512 点は ln T で一様（刻み 0.0096）。
        /// </summary>
        public const double PhysicalTemperatureMin=300.0;
        public const double PhysicalTemperatureMax=40000.0;
        public const int PhysicalCount=512;
        /// <summary>
        /// 物理の色の表は、色（5,013 K の R 成分で割った線形 sRGB）の 1/<see cref="PhysicalRoot"/> 乗を半精度で格納し、HLSL が補間後に 8 乗する。
        /// 半精度は指数部が 5 bit（通常の数の下限 6.1e-5）で、色の値は 1e-25 まで 25 桁動くので、値のまま格納すると下位が非正規数（刻み 6e-8）に落ちる。
        /// 8 乗根にすると下端（5.3e-25 の 1/8 乗 = 9.2e-4）まで通常の数に収まり、半精度の丸め（相対 2⁻¹¹）は値で相対 8 × 2⁻¹¹ = 0.39% に抑えられる。
        /// 補間の誤差（8 乗根の曲がり。dlnC/dlnT = c/T に比例し、下端の 300 K で最大）は 512 点で、R &gt; 1e-10 なら 0.1% 以下、下端でも最も明るい成分に対して 0.6% 以下。
        /// 出荷する半精度の表で、表の範囲（300〜40,000 K）全体の最も明るい成分に対する誤差は、標準の CIE 1931（1 nm 刻みの積分）に対して 0.63% 以下
        /// （試験 PhysicalChromaTableMatchesThePlanckIntegral が 1% 以内を、PhysicalChromaTableMatchesTheStandardCie1931 が 1 nm 刻みの独立な値に対して 1% 以内を確かめる）。
        /// </summary>
        public const int PhysicalRoot=8;

        // ── 可視の帯（偽色。AsteriaBlackHoleSettings.VisibleBand） ──
        // 物理の色では、円盤の大半（外側 10〜20 Rs は輝度温度 ≲ 1,000 K）は赤外で画面では真っ黒になる。可視の帯は、局所の全放射輝度 B（画素値の単位）と輝度温度 T_loc を可視の赤〜橙へ写す表示で、
        // HLSL の AsteriaBhBandColor と同じ式: T_disp = clamp(m T_loc, T_min, T_max)、L = L_ref (B / B_ref)^γ、画素値 = L × chroma(T_disp) / 輝度(chroma(T_disp))（輝度は Rec.709 の重み）。
        // m 倍は赤外を可視へ縮める表示（波長を 1/m にするのは、黒体の温度を m 倍にするのと同じ）。B ∝ f、T_loc ∝ f^(1/4) なので、f が大きいほど明るく黄へ寄る。
        /// <summary>表示の色温度の倍率 m（T_disp = m T_loc）。</summary>
        public const double BandTemperatureGain=1.8;
        /// <summary>表示の色温度の範囲（K）。下は色の表の下端を避ける安全、上は高温でも黄白に収めて青白へ行かない。</summary>
        public const double BandTemperatureMin=900.0;
        public const double BandTemperatureMax=6000.0;
        /// <summary>輝度の式 L = L_ref (B / B_ref)^γ。B_ref = 1000（画素値の単位の全放射輝度）で L = 0.4、γ = 0.85（B の 350 倍の幅を 150 倍へ縮め、外縁の暗い赤が見える）。</summary>
        public const double BandReference=1000.0;
        public const double BandLuminance=0.4;
        public const double BandExponent=0.85;
        /// <summary>コロナの B にかける倍率（円盤の周りの淡い霞を、円盤の帯より十分暗くする）。</summary>
        public const double BandCorona=0.2;
        /// <summary>輝度を求める線形 sRGB（Rec.709）の重み。</summary>
        public static readonly double[] BandLuminanceWeights={0.2126,0.7152,0.0722};

        /// <summary>演出の色の表の基準: 5,013 K の R 成分（Wyman の近似）。</summary>
        private static readonly double ReferenceRedLegacy=ComputeReferenceRedLegacy();
        /// <summary>物理の色の表の基準: 5,013 K の R 成分（標準の CIE 1931）。</summary>
        private static readonly double ReferenceRedCie=ComputeReferenceRedCie();

        private static double ComputeReferenceRedLegacy(){
            RgbPerBolometric(ReferenceTemperature,out double rr,out _,out _,out _);
            return rr;
        }

        private static double ComputeReferenceRedCie(){
            RgbPerBolometricCie(ReferenceTemperature,out double rr,out _,out _,out _);
            return rr;
        }

        /// <summary>
        /// 標準の CIE 1931 2° 等色関数（CIE の表。360〜830 nm、5 nm 刻み、95 点）。X・Y・Z の各配列の添字 i が波長 <see cref="WavelengthStart"/> + i × <see cref="WavelengthStep"/> に対応する。
        /// 値は CIE の 1 nm 刻みの表（colour 0.4.7 の「CIE 1931 2 Degree Standard Observer」）から 5 nm の波長を取り出し、有効数字 7 桁にした。
        /// </summary>
        public static class Cie1931{
            public const double WavelengthStart=360.0;
            public const double WavelengthStep=5.0;
            public static readonly double[] X={
            0.0001299, 0.0002321, 0.0004149, 0.0007416, 0.001368, 0.002236, 0.004243, 0.00765,
            0.01431, 0.02319, 0.04351, 0.07763, 0.13438, 0.21477, 0.2839, 0.3285,
            0.34828, 0.34806, 0.3362, 0.3187, 0.2908, 0.2511, 0.19536, 0.1421,
            0.09564, 0.05795001, 0.03201, 0.0147, 0.0049, 0.0024, 0.0093, 0.0291,
            0.06327, 0.1096, 0.1655, 0.2257499, 0.2904, 0.3597, 0.4334499, 0.5120501,
            0.5945, 0.6784, 0.7621, 0.8425, 0.9163, 0.9786, 1.0263, 1.0567,
            1.0622, 1.0456, 1.0026, 0.9384, 0.8544499, 0.7514, 0.6424, 0.5419,
            0.4479, 0.3608, 0.2835, 0.2187, 0.1649, 0.1212, 0.0874, 0.0636,
            0.04677, 0.0329, 0.0227, 0.01584, 0.01135916, 0.008110916, 0.005790346, 0.004109457,
            0.002899327, 0.00204919, 0.001439971, 0.0009999493, 0.0006900786, 0.0004760213, 0.0003323011, 0.0002348261,
            0.0001661505, 0.000117413, 8.307527E-5, 5.870652E-5, 4.150994E-5, 2.935326E-5, 2.067383E-5, 1.455977E-5,
            1.025398E-5, 7.221456E-6, 5.085868E-6, 3.581652E-6, 2.522525E-6, 1.776509E-6, 1.251141E-6,
            };
            public static readonly double[] Y={
            3.917E-6, 6.965E-6, 1.239E-5, 2.202E-5, 3.9E-5, 6.4E-5, 0.00012, 0.000217,
            0.000396, 0.00064, 0.00121, 0.00218, 0.004, 0.0073, 0.0116, 0.01684,
            0.023, 0.0298, 0.038, 0.048, 0.06, 0.0739, 0.09098, 0.1126,
            0.13902, 0.1693, 0.20802, 0.2586, 0.323, 0.4073, 0.503, 0.6082,
            0.71, 0.7932, 0.862, 0.9148501, 0.954, 0.9803, 0.9949501, 1.0,
            0.995, 0.9786, 0.952, 0.9154, 0.87, 0.8163, 0.757, 0.6949,
            0.631, 0.5668, 0.503, 0.4412, 0.381, 0.321, 0.265, 0.217,
            0.175, 0.1382, 0.107, 0.0816, 0.061, 0.04458, 0.032, 0.0232,
            0.017, 0.01192, 0.00821, 0.005723, 0.004102, 0.002929, 0.002091, 0.001484,
            0.001047, 0.00074, 0.00052, 0.0003611, 0.0002492, 0.0001719, 0.00012, 8.48E-5,
            6E-5, 4.24E-5, 3E-5, 2.12E-5, 1.499E-5, 1.06E-5, 7.4657E-6, 5.2578E-6,
            3.7029E-6, 2.6078E-6, 1.8366E-6, 1.2934E-6, 9.1093E-7, 6.4153E-7, 4.5181E-7,
            };
            public static readonly double[] Z={
            0.0006061, 0.001086, 0.001946, 0.003486, 0.006450001, 0.01054999, 0.02005001, 0.03621,
            0.06785001, 0.1102, 0.2074, 0.3713, 0.6456, 1.03905, 1.3856, 1.62296,
            1.74706, 1.7826, 1.77211, 1.7441, 1.6692, 1.5281, 1.28764, 1.0419,
            0.8129501, 0.6162, 0.46518, 0.3533, 0.272, 0.2123, 0.1582, 0.1117,
            0.07824999, 0.05725001, 0.04216, 0.02984, 0.0203, 0.0134, 0.008749999, 0.005749999,
            0.0039, 0.002749999, 0.0021, 0.0018, 0.001650001, 0.0014, 0.0011, 0.001,
            0.0008, 0.0006, 0.00034, 0.00024, 0.00019, 0.0001, 4.999999E-5, 3E-5,
            2E-5, 1E-5, -1.905824E-21, 0.0, 0.0, 0.0, 0.0, 0.0,
            0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0,
            0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0,
            0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0,
            0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0,
            };
        }

        private const double Planck=6.62607015e-34;
        private const double LightSpeed=2.99792458e8;
        private const double Boltzmann=1.380649e-23;
        private const double WavelengthStart=380.0;
        private const double WavelengthEnd=780.0;
        private const double WavelengthStep=5.0;

        private static double Lobe(double x,double mu,double s1,double s2){
            double s=x<mu?s1:s2;
            double t=(x-mu)/s;
            return Math.Exp(-0.5*t*t);
        }

        /// <summary>CIE 1931 等色関数（nm）。</summary>
        public static void ColorMatching(double lambdaNm,out double x,out double y,out double z){
            x=1.056*Lobe(lambdaNm,599.8,37.9,31.0)+0.362*Lobe(lambdaNm,442.0,16.0,26.7)-0.065*Lobe(lambdaNm,501.1,20.4,26.2);
            y=0.821*Lobe(lambdaNm,568.8,46.9,40.5)+0.286*Lobe(lambdaNm,530.9,16.3,31.1);
            z=1.217*Lobe(lambdaNm,437.0,11.8,36.0)+0.681*Lobe(lambdaNm,459.0,26.0,13.8);
        }

        /// <summary>黒体の分光放射輝度 B_λ(T)（W/m²/sr/m）。</summary>
        public static double PlanckRadiance(double lambdaNm,double temperature){
            double lambda=lambdaNm*1e-9;
            return 2.0*Planck*LightSpeed*LightSpeed/Math.Pow(lambda,5)/(Math.Exp(Planck*LightSpeed/(lambda*Boltzmann*temperature))-1.0);
        }

        /// <summary>全放射輝度 σT⁴/π（W/m²/sr）。</summary>
        public static double BolometricRadiance(double temperature){
            return 2.0*Math.Pow(Math.PI,4)*Math.Pow(Boltzmann,4)/(15.0*Math.Pow(Planck,3)*LightSpeed*LightSpeed)*Math.Pow(temperature,4);
        }

        /// <summary>全放射輝度 1 の黒体の可視光の線形 sRGB（負の成分は 0）と、視感効果度（lm/W、全放射に対する光束）。</summary>
        public static void RgbPerBolometric(double temperature,out double r,out double g,out double b,out double efficacy){
            double sx=0,sy=0,sz=0;
            for(double lambda=WavelengthStart;lambda<=WavelengthEnd+1e-9;lambda+=WavelengthStep){
                ColorMatching(lambda,out double x,out double y,out double z);
                double radiance=PlanckRadiance(lambda,temperature);
                sx+=x*radiance;sy+=y*radiance;sz+=z*radiance;
            }
            double scale=WavelengthStep*1e-9/BolometricRadiance(temperature);
            sx*=scale;sy*=scale;sz*=scale;
            r=Math.Max(3.2406*sx-1.5372*sy-0.4986*sz,0.0);
            g=Math.Max(-0.9689*sx+1.8758*sy+0.0415*sz,0.0);
            b=Math.Max(0.0557*sx-0.2040*sy+1.0570*sz,0.0);
            efficacy=683.0*sy;
        }

        /// <summary>
        /// <see cref="RgbPerBolometric"/> の標準の CIE 1931 版（360〜830 nm、5 nm 刻み、Simpson 則。物理の色の表の基準）。
        /// 1 nm 刻みの積分に対する相対差は、R で 300 K が −0.37%、400 K が −0.07%、500 K 以上は 0.02% 以下（Planck 関数が 300 K で急に立ち上がるため、低温ほど差が出る。台形則では 300 K で +1.5%）。
        /// </summary>
        public static void RgbPerBolometricCie(double temperature,out double r,out double g,out double b,out double efficacy){
            double sx=0,sy=0,sz=0;
            double[] xs=Cie1931.X,ys=Cie1931.Y,zs=Cie1931.Z;
            int last=ys.Length-1;
            for(int i=0;i<=last;i++){
                double weight=1.0;
                if(i!=0&&i!=last){weight=(i&1)==1?4.0:2.0;}
                double radiance=weight*PlanckRadiance(Cie1931.WavelengthStart+i*Cie1931.WavelengthStep,temperature);
                sx+=xs[i]*radiance;sy+=ys[i]*radiance;sz+=zs[i]*radiance;
            }
            double scale=Cie1931.WavelengthStep*1e-9/3.0/BolometricRadiance(temperature);
            sx*=scale;sy*=scale;sz*=scale;
            r=Math.Max(3.2406*sx-1.5372*sy-0.4986*sz,0.0);
            g=Math.Max(-0.9689*sx+1.8758*sy+0.0415*sz,0.0);
            b=Math.Max(0.0557*sx-0.2040*sy+1.0570*sz,0.0);
            efficacy=683.0*sy;
        }

        /// <summary>視感効果度（lm/W、全放射の 1 W あたりの光束）。Wyman の近似（演出の色の表の基準）。</summary>
        public static double LuminousEfficacy(double temperature){
            RgbPerBolometric(temperature,out _,out _,out _,out double efficacy);
            return efficacy;
        }

        /// <summary>視感効果度（lm/W）の標準の CIE 1931 版（<see cref="RgbPerBolometricCie"/>）。</summary>
        public static double LuminousEfficacyCie(double temperature){
            RgbPerBolometricCie(temperature,out _,out _,out _,out double efficacy);
            return efficacy;
        }

        /// <summary>5,013 K の黒体の R 成分（全放射輝度 1 あたり。標準の CIE 1931）。物理の色の画素値 1 の輝度の換算に使う（683 × E★ × この値 / π。E★ は照明の単位の放射照度 AsteriaBlackHolePhysics.StarIrradiance）。</summary>
        public static double ReferenceRedStandard=>ReferenceRedCie;

        /// <summary>表の index（0..Count-1）の色温度（K）。ln T で一様。</summary>
        public static double TemperatureAt(int index){
            return Math.Exp(Math.Log(TemperatureMin)+(Math.Log(TemperatureMax)-Math.Log(TemperatureMin))*index/(Count-1));
        }

        /// <summary>表の index の色（5,013 K の R 成分で割った線形 sRGB）を destination[offset..offset+2] へ書きます。</summary>
        public static void FillEntry(float[] destination,int offset,int index){
            RgbPerBolometric(ReferenceTemperature,out double rr,out _,out _,out _);
            RgbPerBolometric(TemperatureAt(index),out double r,out double g,out double b,out _);
            destination[offset]=(float)(r/rr);
            destination[offset+1]=(float)(g/rr);
            destination[offset+2]=(float)(b/rr);
        }

        /// <summary>
        /// 演出の色の表の値の基準: Wyman の近似で、全放射輝度 1 の黒体の可視光の線形 sRGB を 5,013 K の R 成分（同じ近似）で割った値（数値積分そのまま。表の補間も丸めも含まない）。
        /// </summary>
        public static void ReferenceChromaLegacy(double temperature,out double r,out double g,out double b){
            RgbPerBolometric(temperature,out r,out g,out b,out _);
            double rr=ReferenceRedLegacy;
            r/=rr;g/=rr;b/=rr;
        }

        /// <summary>
        /// 物理の色の表の値の基準: 標準の CIE 1931 で、全放射輝度 1 の黒体の可視光の線形 sRGB を 5,013 K の R 成分（同じ積分）で割った値（数値積分そのまま。表の補間も丸めも含まない）。
        /// </summary>
        public static void ReferenceChroma(double temperature,out double r,out double g,out double b){
            RgbPerBolometricCie(temperature,out r,out g,out b,out _);
            double rr=ReferenceRedCie;
            r/=rr;g/=rr;b/=rr;
        }

        /// <summary>
        /// float を半精度（IEEE 754 binary16）のビット列へ。最近接偶数丸め（GPU の変換と同じ）、非正規数あり、範囲外は ±∞。物理の色の表の格納に使う（Mathf.FloatToHalf の丸めの向きに依存せず、
        /// 試験が出荷するビット列そのものを検証できる）。
        /// </summary>
        public static ushort FloatToHalfBits(float value){
            int bits=BitConverter.SingleToInt32Bits(value);
            int sign=(bits>>16)&0x8000;
            int exponent=((bits>>23)&0xFF)-127+15;
            int mantissa=bits&0x7FFFFF;
            if(((bits>>23)&0xFF)==0xFF){
                if(mantissa!=0){return (ushort)(sign|0x7E00);}
                return (ushort)(sign|0x7C00);
            }
            if(exponent>=31){return (ushort)(sign|0x7C00);}
            if(exponent<=0){
                // 非正規数（半精度の最小の通常の数 6.1e-5 未満）。mantissa に隠れた 1 を足し、2⁻²⁴ の単位へ丸める
                if(exponent<-10){return (ushort)sign;}
                mantissa|=0x800000;
                int shift=14-exponent;
                int half=mantissa>>shift;
                int remainder=mantissa&((1<<shift)-1);
                int middle=1<<(shift-1);
                if(remainder>middle||(remainder==middle&&(half&1)!=0)){half++;}
                return (ushort)(sign|half);
            }
            int result=(exponent<<10)|(mantissa>>13);
            int lower=mantissa&0x1FFF;
            // 繰り上がりが指数部へ伝わってよい（65520 以上は ∞ になる）
            if(lower>0x1000||(lower==0x1000&&(result&1)!=0)){result++;}
            return (ushort)(sign|result);
        }

        /// <summary>半精度のビット列 → float（正確）。</summary>
        public static float HalfBitsToFloat(ushort bits){
            int sign=(bits&0x8000)<<16;
            int exponent=(bits>>10)&0x1F;
            int mantissa=bits&0x3FF;
            if(exponent==0){
                if(mantissa==0){return BitConverter.Int32BitsToSingle(sign);}
                // 非正規数: mantissa × 2⁻²⁴
                float magnitude=mantissa*(1f/16777216f);
                if(sign!=0){return -magnitude;}
                return magnitude;
            }
            if(exponent==31){return BitConverter.Int32BitsToSingle(sign|0x7F800000|(mantissa<<13));}
            return BitConverter.Int32BitsToSingle(sign|((exponent-15+127)<<23)|(mantissa<<13));
        }

        /// <summary>物理の色の表の index（0..PhysicalCount-1）の色温度（K）。ln T で一様。</summary>
        public static double PhysicalTemperatureAt(int index){
            double lnMin=Math.Log(PhysicalTemperatureMin),lnMax=Math.Log(PhysicalTemperatureMax);
            return Math.Exp(lnMin+(lnMax-lnMin)*index/(PhysicalCount-1));
        }

        /// <summary>物理の色の表の index の色（<see cref="ReferenceChroma"/> の 1/<see cref="PhysicalRoot"/> 乗）を destination[offset..offset+2] へ書きます。</summary>
        public static void FillPhysicalEntry(float[] destination,int offset,int index){
            ReferenceChroma(PhysicalTemperatureAt(index),out double r,out double g,out double b);
            double root=1.0/PhysicalRoot;
            destination[offset]=(float)Math.Pow(r,root);
            destination[offset+1]=(float)Math.Pow(g,root);
            destination[offset+2]=(float)Math.Pow(b,root);
        }
    }
}
