using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// ある時刻の軌道要素で固定した楕円（接触軌道）。惑星は日心、月は地心の J2000 黄道座標（メートル）。
    /// 天体の現在位置は CurrentEccentricAnomaly の点と一致します（位置の計算と同じ要素・同じ式）。
    /// </summary>
    public readonly struct OrbitEllipse{
        public readonly double SemiMajorAxis,Eccentricity,Inclination,AscendingNode,ArgumentOfPeriapsis,CurrentEccentricAnomaly;

        public OrbitEllipse(double semiMajorAxis,double eccentricity,double inclination,double ascendingNode,double argumentOfPeriapsis,double currentEccentricAnomaly){
            this.SemiMajorAxis=semiMajorAxis;this.Eccentricity=eccentricity;this.Inclination=inclination;
            this.AscendingNode=ascendingNode;this.ArgumentOfPeriapsis=argumentOfPeriapsis;this.CurrentEccentricAnomaly=currentEccentricAnomaly;
        }

        /// <summary>離心近点角 E（ラジアン）の点。</summary>
        public Double3 Point(double eccentricAnomaly)=>KeplerSolver.PositionAtEccentricAnomaly(
            this.SemiMajorAxis,this.Eccentricity,this.Inclination,this.AscendingNode,this.ArgumentOfPeriapsis,eccentricAnomaly);
    }
}
