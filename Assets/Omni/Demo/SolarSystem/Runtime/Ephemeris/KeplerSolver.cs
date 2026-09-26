using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// 楕円軌道の Kepler 方程式 M = E − e·sin E を Newton 法で解きます（ラジアン）。
    /// 初期値 E₀ = M + e·sin M、|ΔE| &lt; 1e-14 で打ち切り、16 回で収束しなければ例外にします（Fail Closed）。
    /// 対象は太陽系の惑星と月（e &lt; 0.25）で、通常 5 回以内に収束します。
    /// </summary>
    public static class KeplerSolver{
        public const int MaximumIterations=16;
        public const double Tolerance=1e-14;

        /// <summary>平均近点角 M（ラジアン、任意の範囲）から離心近点角 E（M と同じ周回の範囲）を返します。</summary>
        public static double SolveEccentricAnomaly(double meanAnomaly,double eccentricity){
            if(double.IsNaN(meanAnomaly)||double.IsInfinity(meanAnomaly)){throw new ArgumentOutOfRangeException(nameof(meanAnomaly));}
            if(!(eccentricity>=0&&eccentricity<1)){throw new ArgumentOutOfRangeException(nameof(eccentricity),"楕円軌道（0 ≤ e < 1）だけを扱います。");}
            double turns=Math.Round(meanAnomaly/(2*Math.PI));
            double reduced=meanAnomaly-turns*2*Math.PI;
            double anomaly=reduced+eccentricity*Math.Sin(reduced);
            for(int iteration=0;iteration<MaximumIterations;iteration++){
                double delta=(anomaly-eccentricity*Math.Sin(anomaly)-reduced)/(1-eccentricity*Math.Cos(anomaly));
                anomaly-=delta;
                if(Math.Abs(delta)<Tolerance){return anomaly+turns*2*Math.PI;}
            }
            throw new ArithmeticException(FormattableString.Invariant($"Kepler 方程式が収束しません: M={meanAnomaly:R}, e={eccentricity:R}"));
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
