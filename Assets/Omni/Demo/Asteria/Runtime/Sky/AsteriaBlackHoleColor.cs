using System;

namespace Omni.Asteria{
    /// <summary>
    /// 黒体の色の表（アステリアの空のブラックホールの円盤の色）。全放射輝度 1 の黒体が可視光（380〜780 nm）で出す線形 sRGB を、
    /// 5,013 K（主星 K2V の有効温度）の R 成分で割った値。主星の色（AsteriaShading: 1.0, 0.80, 0.65）と単位が合い、
    /// 同じ全放射輝度の 5,013 K の黒体が主星と同じ画素値になります。可視光は全放射の一部（5,000 K で約 4 割、3,000 K で 1 割弱、10,000 K で約 3 割）で、
    /// 低温（赤い）ほど、高温（紫外が多い）ほど暗くなります。
    /// CIE 1931 等色関数は Wyman, Sloan, Shirley (2013) の多重ローブの解析近似。表は ln T で一様な <see cref="Count"/> 点（HLSL が ln T で線形補間して引く）。
    /// Python の基準実装は 仕様/Asteria/blackhole/blackbody.py。
    /// </summary>
    public static class AsteriaBlackHoleColor{
        public const double TemperatureMin=1000.0;
        public const double TemperatureMax=40000.0;
        public const int Count=128;
        /// <summary>表の正規化に使う色温度（K）。主星 K2V の有効温度（寸法表 effectiveTemperatureK）。</summary>
        public const double ReferenceTemperature=5013.0;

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

        /// <summary>視感効果度（lm/W、全放射の 1 W あたりの光束）。</summary>
        public static double LuminousEfficacy(double temperature){
            RgbPerBolometric(temperature,out _,out _,out _,out double efficacy);
            return efficacy;
        }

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
    }
}
