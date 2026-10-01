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

        /// <summary>
        /// 位置（メートル）と速度（メートル/秒）、中心天体の GM（m³/s²）から接触楕円を求めます。基準面は位置の座標系の xy 平面です。
        /// 楕円でない（束縛されていない）状態は例外にします。軌道傾斜が 0 の場合は昇交点を 0 とします。
        /// </summary>
        public static OrbitEllipse FromState(Double3 position,Double3 velocity,double mu){
            if(!(mu>0)){throw new ArgumentOutOfRangeException(nameof(mu));}
            double r=position.Length;
            double v2=Double3.Dot(velocity,velocity);
            Double3 h=Double3.Cross(position,velocity);
            double hLength=h.Length;
            if(!(r>0)||!(hLength>0)){throw new ArithmeticException("位置が原点、または速度が動径方向だけの状態から軌道は求められません。");}
            double energy=v2/2-mu/r;
            if(!(energy<0)){throw new ArithmeticException("束縛されていない状態（楕円軌道ではない）です。");}
            double semiMajorAxis=-mu/(2*energy);
            Double3 eVector=(position*(v2-mu/r)-velocity*Double3.Dot(position,velocity))*(1.0/mu);
            double eccentricity=eVector.Length;
            Double3 hUnit=h*(1.0/hLength);
            double inclination=Math.Acos(Math.Clamp(hUnit.Z,-1,1));
            Double3 node=new Double3(-hUnit.Y,hUnit.X,0);
            double nodeLength=node.Length;
            double ascendingNode;
            Double3 xAxis;// 近点方向（円軌道では位置の方向）。
            Double3 nodeUnit;
            if(nodeLength>1e-12){
                nodeUnit=node*(1.0/nodeLength);
                ascendingNode=Math.Atan2(nodeUnit.Y,nodeUnit.X);
            }else{
                nodeUnit=new Double3(1,0,0);
                ascendingNode=0;
            }
            xAxis=eccentricity>1e-12?eVector*(1.0/eccentricity):position*(1.0/r);
            double argumentOfPeriapsis=Math.Atan2(Double3.Dot(Double3.Cross(nodeUnit,xAxis),hUnit),Double3.Dot(nodeUnit,xAxis));
            Double3 rUnit=position*(1.0/r);
            double trueAnomaly=Math.Atan2(Double3.Dot(Double3.Cross(xAxis,rUnit),hUnit),Double3.Dot(xAxis,rUnit));
            double eccentricAnomaly=Math.Atan2(Math.Sqrt(1-eccentricity*eccentricity)*Math.Sin(trueAnomaly),eccentricity+Math.Cos(trueAnomaly));
            return new OrbitEllipse(semiMajorAxis,eccentricity,inclination,ascendingNode,argumentOfPeriapsis,eccentricAnomaly);
        }
    }
}
