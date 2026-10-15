using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// IAU WGCCRE 2015 の自転モデル1天体分（NAIF の PCK 形式の係数）。
    /// α₀ = RA₀ + RA₁T + RA₂T² + Σ a_i sin θ_i、δ₀ = Dec₀ + Dec₁T + Dec₂T² + Σ d_i cos θ_i、
    /// W = PM₀ + PM₁d + PM₂d² + Σ w_i sin θ_i、θ_i = A_i0 + A_i1 T + A_i2 T²（T はユリウス世紀、d は日、TDB）。
    /// </summary>
    public sealed class IauRotationModel{
        private const double Degree=Math.PI/180.0;
        /// <summary>J2000 の黄道傾斜角（84381.448″、ラジアン）。Horizons の ECLIPTIC 基準面と同じ値です。</summary>
        public const double ObliquityJ2000=84381.448/3600.0*Degree;
        public readonly string Name;
        public readonly int NaifId;
        private readonly double[] m_PoleRa,m_PoleDec,m_PrimeMeridian;
        private readonly double[][] m_Angles;
        private readonly double[] m_NutRa,m_NutDec,m_NutPm;
        private readonly double[] m_RadiiKm;

        public IauRotationModel(string name,int naifId,double[] poleRa,double[] poleDec,double[] primeMeridian,double[][] angles,double[] nutRa,double[] nutDec,double[] nutPm,double[] radiiKm){
            this.Name=name;this.NaifId=naifId;
            this.m_PoleRa=poleRa;this.m_PoleDec=poleDec;this.m_PrimeMeridian=primeMeridian;
            this.m_Angles=angles;this.m_NutRa=nutRa;this.m_NutDec=nutDec;this.m_NutPm=nutPm;this.m_RadiiKm=radiiKm;
        }

        /// <summary>自転角 W の 1 日あたりの変化率（度/日、負なら逆行自転）。周期項は含みません。</summary>
        public double RotationRateDegreesPerDay=>this.m_PrimeMeridian[1];

        /// <summary>三軸半径（x=本初子午線方向の赤道半径, y, z=極半径、メートル）。</summary>
        public Double3 RadiiMeters=>new Double3(this.m_RadiiKm[0]*1000.0,this.m_RadiiKm[1]*1000.0,this.m_RadiiKm[2]*1000.0);

        /// <summary>極の赤経・赤緯と自転角（度、ICRF）を評価します。</summary>
        public void Evaluate(double ttSeconds,out double poleRaDeg,out double poleDecDeg,out double primeMeridianDeg){
            double t=SolarTime.JulianCenturies(ttSeconds);
            double d=SolarTime.Days(ttSeconds);
            poleRaDeg=this.m_PoleRa[0]+this.m_PoleRa[1]*t+this.m_PoleRa[2]*t*t;
            poleDecDeg=this.m_PoleDec[0]+this.m_PoleDec[1]*t+this.m_PoleDec[2]*t*t;
            primeMeridianDeg=this.m_PrimeMeridian[0]+this.m_PrimeMeridian[1]*d+this.m_PrimeMeridian[2]*d*d;
            for(int i=0;i<this.m_Angles.Length;i++){
                double[] angle=this.m_Angles[i];
                double theta=(angle[0]+angle[1]*t+angle[2]*t*t)*Degree;
                double sin=Math.Sin(theta),cos=Math.Cos(theta);
                poleRaDeg+=this.m_NutRa[i]*sin;
                poleDecDeg+=this.m_NutDec[i]*cos;
                primeMeridianDeg+=this.m_NutPm[i]*sin;
            }
            primeMeridianDeg%=360.0;
            if(primeMeridianDeg<0){primeMeridianDeg+=360.0;}
        }

        /// <summary>
        /// 天体固定座標（z=北極、x=本初子午線、右手系）から J2000 黄道座標への能動回転を返します。
        /// R = Rx(−ε)·Rz(α₀+90°)·Rx(90°−δ₀)·Rz(W)。
        /// </summary>
        public Matrix3 BodyToEcliptic(double ttSeconds){
            this.Evaluate(ttSeconds,out double ra,out double dec,out double w);
            return Matrix3.RotationX(-ObliquityJ2000)*Matrix3.RotationZ((ra+90.0)*Degree)*Matrix3.RotationX((90.0-dec)*Degree)*Matrix3.RotationZ(w*Degree);
        }
    }
}
