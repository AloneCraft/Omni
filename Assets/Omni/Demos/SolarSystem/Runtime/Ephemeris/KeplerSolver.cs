using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// 楕円軌道の Kepler 方程式 M = E − e sin E を解く。SMB1 の高離心率も含む 0 ≤ e &lt; 1 が対象。
    /// 導関数は常に正なので解を [0,π] に囲み、安全な Newton ステップ以外は二分して有限に収束させる。
    /// </summary>
    public static class KeplerSolver{
        // Newton の採用範囲を bracket の中央半分に制限するため、毎回の区間幅は最大 3/4。
        // π*(3/4)^128 < 3.2e-16 であり、初期区間全体でも角度許容誤差 1e-14 より狭くなる。
        public const int MaximumIterations=128;
        public const double Tolerance=1e-14;

        /// <summary>平均近点角 M（ラジアン、有限値）から同じ周回の離心近点角 E を返す。e ≥ 1 は未対応として拒否する。</summary>
        public static double SolveEccentricAnomaly(double meanAnomaly,double eccentricity){
            if(double.IsNaN(meanAnomaly)||double.IsInfinity(meanAnomaly)){throw new ArgumentOutOfRangeException(nameof(meanAnomaly));}
            if(!(eccentricity>=0&&eccentricity<1)){throw new ArgumentOutOfRangeException(nameof(eccentricity),"楕円軌道（0 ≤ e < 1）だけを扱います。");}
            if(eccentricity==0||meanAnomaly==0){return meanAnomaly;}
            double reduced=Math.IEEERemainder(meanAnomaly,2*Math.PI),origin=meanAnomaly-reduced;
            double sign=reduced<0?-1:1,m=Math.Abs(reduced),low=0,high=Math.PI;
            if(m==0||m==Math.PI){return origin+sign*m;}
            // 高e/近点付近では線形解と立方近似の小さい側を初期値にする。どちらも解の正当性には使わない。
            double anomaly=eccentricity<.8?m+eccentricity*Math.Sin(m):
                Math.Min(Math.PI,Math.Min(m/(1-eccentricity),Math.Pow(6*m/eccentricity,1.0/3)));
            for(int iteration=0;iteration<MaximumIterations;iteration++){
                double halfSin=Math.Sin(anomaly*.5);
                double derivative=(1-eccentricity)+2*eccentricity*halfSin*halfSin;
                double residual=(1-eccentricity)*anomaly+eccentricity*AngleMinusSin(anomaly)-m;
                if(Math.Abs(residual)<=Tolerance*derivative){return origin+sign*anomaly;}
                if(residual>0){high=anomaly;}else{low=anomaly;}
                if(high-low<=Tolerance){return origin+sign*(low+(high-low)*.5);}
                double next=anomaly-residual/derivative;
                double quarter=(high-low)*.25;
                anomaly=next>low+quarter&&next<high-quarter?next:low+(high-low)*.5;
            }
            throw new ArithmeticException(FormattableString.Invariant($"Kepler の区間収束に失敗しました: M={meanAnomaly:R}, e={eccentricity:R}"));
        }

        // 近放物線/近点で E-sin(E) の桁落ちを避ける。|E|<0.1 の打切り誤差は 1e-27 未満。
        private static double AngleMinusSin(double angle){
            if(Math.Abs(angle)>=.1){return angle-Math.Sin(angle);}
            double x2=angle*angle;
            return angle*x2*(1.0/6+x2*(-1.0/120+x2*(1.0/5040+x2*(-1.0/362880+x2*(1.0/39916800+x2*(-1.0/6227020800))))));
        }

        /// <summary>
        /// 軌道要素から軌道の焦点（中心天体）を原点とする基準面座標を求めます。
        /// 角度はラジアン、長さは semiMajorAxis と同じ単位です。
        /// </summary>
        public static Double3 Position(double semiMajorAxis,double eccentricity,double inclination,double ascendingNode,double argumentOfPeriapsis,double meanAnomaly){
            return PositionAtEccentricAnomaly(semiMajorAxis,eccentricity,inclination,ascendingNode,argumentOfPeriapsis,
                SolveEccentricAnomaly(meanAnomaly,eccentricity));
        }

        /// <summary>離心近点角 E（ラジアン）での位置。軌道線のように E で楕円をたどるときは Kepler 方程式を解かずに済みます。</summary>
        public static Double3 PositionAtEccentricAnomaly(double semiMajorAxis,double eccentricity,double inclination,double ascendingNode,double argumentOfPeriapsis,double anomaly){
            double xOrbit=semiMajorAxis*(Math.Cos(anomaly)-eccentricity);
            double yOrbit=semiMajorAxis*Math.Sqrt(1-eccentricity*eccentricity)*Math.Sin(anomaly);
            double cosW=Math.Cos(argumentOfPeriapsis),sinW=Math.Sin(argumentOfPeriapsis);
            double cosN=Math.Cos(ascendingNode),sinN=Math.Sin(ascendingNode);
            double cosI=Math.Cos(inclination),sinI=Math.Sin(inclination);
            return new Double3(
                (cosW*cosN-sinW*sinN*cosI)*xOrbit+(-sinW*cosN-cosW*sinN*cosI)*yOrbit,
                (cosW*sinN+sinW*cosN*cosI)*xOrbit+(-sinW*sinN+cosW*cosN*cosI)*yOrbit,
                sinW*sinI*xOrbit+cosW*sinI*yOrbit);
        }
    }
}
