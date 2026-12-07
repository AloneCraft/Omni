using System;

namespace Omni.Asteria{
    /// <summary>
    /// 地面の微起伏（Virtual Object の R3、DevelopmentDocs/Plans/AsteriaVirtualObject.md）。波長 16 m から 0.5 m までのオクターブの値ノイズを足します。
    /// 高さの間隔（spacingMeters）で帯域制限するので、頂点間隔が波長の 1/4 より粗いオクターブは入りません（折り返さず、遠景の費用はゼロ）。
    /// 単位方向だけから決まる純粋な関数で状態を持たないため、VG の頂点を作る複数のワーカースレッドから呼べます。
    /// </summary>
    public static class AsteriaMicroRelief{
        /// <summary>最も長い波長と最も短い波長（m）。オクターブごとに波長は半分になる。</summary>
        public const double LongestWavelength=16,ShortestWavelength=0.5;
        /// <summary>最初のオクターブの振幅（m）と、オクターブごとの振幅の比。</summary>
        public const double TopAmplitude=0.5,Persistence=0.6;
        /// <summary>この間隔（m）以上では起伏が入らない（最も長い波長の 1/2。ここで最も長いオクターブの重みが 0 になる）。</summary>
        public const double CoarsestSpacing=LongestWavelength/2;

        /// <summary>
        /// 微起伏の高さ（m、おおよそ ±1.2 m に収まる）。
        /// 方向は天体座標の単位方向、radius は基準半径（m）、spacingMeters は頂点の間隔（0 は帯域制限なし）。
        /// </summary>
        public static double Sample(double x,double y,double z,double radius,double spacingMeters,uint seed){
            if(spacingMeters>=CoarsestSpacing){return 0;}
            double total=0,amplitude=TopAmplitude,wavelength=LongestWavelength;
            for(int octave=0;wavelength>=ShortestWavelength;octave++){
                double weight=Weight(wavelength,spacingMeters);
                if(weight<=0){break;}
                // 値ノイズの格子 1 つの大きさを波長にする（単位方向に radius/wavelength を掛ける）
                double f=radius/wavelength;
                double n=AsteriaNoise.Value(x*f+17.0*octave,y*f+17.0*octave,z*f+17.0*octave,unchecked(seed+2027u*(uint)octave));
                total+=amplitude*weight*(2*n-1);
                amplitude*=Persistence;
                wavelength*=0.5;
            }
            return total;
        }

        /// <summary>オクターブの重み: 波長が間隔の 4 倍以上で 1、2 倍以下で 0、その間は線形。</summary>
        public static double Weight(double wavelength,double spacingMeters){
            if(spacingMeters<=0){return 1;}
            return Math.Clamp(wavelength/spacingMeters/2-1,0,1);
        }
    }
}
