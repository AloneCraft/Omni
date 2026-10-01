using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// 衛星 19 個（<see cref="SolarBodies.Satellites"/>、月を除く）の惑星中心位置（J2000 黄道、メートル）。
    /// <see cref="SatelliteElementsTable"/> の窓ごとの楕円（a・e・i 一定、ϖ・Ω 一定の速さで歳差、λ は 2 次）を評価し、
    /// 各窓には、衛星どうしと太陽の見かけの経度の組合せを引数とする摂動項（軌道方向・動径方向）を足し、隣り合う 2 つの窓の位置を Hann 窓の重みで混ぜます。表は Horizons への当てはめで、範囲は
    /// <see cref="ValidFromYear"/>〜<see cref="ValidToYear"/> 年（外側は端の窓の外挿で、誤差が増える）。
    /// </summary>
    public static class SatelliteEphemeris{
        public static double ValidFromYear=>SatelliteElementsTable.ValidFromYear;
        public static double ValidToYear=>SatelliteElementsTable.ValidToYear;
        private const double DaysPerJulianYear=365.25;
        /// <summary>速度を求める中心差分の幅（日）。</summary>
        private const double VelocityStepDays=0.0002;
        private const double SecondsPerDay=86400.0;

        /// <summary>当てはめに使っていない標本での誤差の rms（km）。</summary>
        public static double ValidationRmsKm(SolarBody satellite)=>SatelliteElementsTable.ValidationRmsKm[Index(satellite)];
        /// <summary>同じ標本での誤差の最大値（km）。</summary>
        public static double ValidationMaxKm(SolarBody satellite)=>SatelliteElementsTable.ValidationMaxKm[Index(satellite)];

        /// <summary>J2000.0 からの日数（TDB）での、親の惑星の中心から見た衛星の位置（J2000 黄道、メートル）。</summary>
        public static Double3 PlanetocentricPosition(SolarBody satellite,double days){
            int index=Index(satellite);
            double[] centers=SatelliteElementsTable.WindowCentersYears;
            double years=2000.0+days/DaysPerJulianYear;
            double position=(years-centers[0])/(centers[1]-centers[0]);
            int k=(int)Math.Floor(position);
            if(k<0){k=0;}
            if(k>centers.Length-2){k=centers.Length-2;}
            double u=position<0?0.0:position>centers.Length-1?1.0:position-k;
            double next=0.5*(1-Math.Cos(Math.PI*u));
            Double3 first=next<1?WindowPosition(index,k,centers,days):Double3.Zero;
            Double3 second=next>0?WindowPosition(index,k+1,centers,days):Double3.Zero;
            return (first*(1-next)+second*next)*1000.0;
        }

        /// <summary>惑星中心の速度（J2000 黄道、メートル/秒、位置の中心差分）。</summary>
        public static Double3 PlanetocentricVelocity(SolarBody satellite,double days){
            Double3 ahead=PlanetocentricPosition(satellite,days+VelocityStepDays);
            Double3 behind=PlanetocentricPosition(satellite,days-VelocityStepDays);
            return (ahead-behind)*(1.0/(2*VelocityStepDays*SecondsPerDay));
        }

        /// <summary>位置と速度から求めた接触軌道（惑星中心、J2000 黄道、メートル）。軌道線に使います。</summary>
        public static OrbitEllipse Orbit(SolarBody satellite,double days)=>OrbitEllipse.FromState(
            PlanetocentricPosition(satellite,days),PlanetocentricVelocity(satellite,days),BodyGm.SystemGmM3PerS2(satellite));

        private static int Index(SolarBody satellite){
            int index=(int)satellite-(int)SolarBody.Phobos;
            if(index<0||index>=SolarBodies.Satellites.Length){throw new ArgumentOutOfRangeException(nameof(satellite),satellite,"表にある衛星ではありません。");}
            return index;
        }

        /// <summary>窓 k の楕円の惑星中心位置（キロメートル）。</summary>
        private static Double3 WindowPosition(int index,int k,double[] centers,double days){
            const int P=SatelliteElementsTable.ParameterCount;
            double[] w=SatelliteElementsTable.Windows[index];
            int o=k*P;
            double a=w[o],lam0=w[o+1],n=w[o+2],q=w[o+3],k0=w[o+4],h0=w[o+5],wdot=w[o+6],p0=w[o+7],q0=w[o+8],ndot=w[o+9],dx=w[o+10],dy=w[o+11];
            double t=days-(centers[k]-2000.0)*DaysPerJulianYear;
            double e=Math.Min(Math.Sqrt(k0*k0+h0*h0),0.99);
            double varpi=Math.Atan2(h0,k0)+wdot*t;
            double inc=2*Math.Atan(Math.Sqrt(p0*p0+q0*q0));
            double node=Math.Atan2(q0,p0)+ndot*t;
            double lambda=lam0+n*t+0.5*q*t*t;
            double big=KeplerSolver.SolveEccentricAnomaly(lambda-varpi,e);
            double xo=a*(Math.Cos(big)-e);
            double yo=a*Math.Sqrt(1-e*e)*Math.Sin(big);
            double omega=varpi-node;
            double cw=Math.Cos(omega),sw=Math.Sin(omega),cn=Math.Cos(node),sn=Math.Sin(node),ci=Math.Cos(inc),si=Math.Sin(inc);
            double lx=(cw*cn-sw*sn*ci)*xo+(-sw*cn-cw*sn*ci)*yo;
            double ly=(cw*sn+sw*cn*ci)*xo+(-sw*sn+cw*cn*ci)*yo;
            double lz=sw*si*xo+cw*si*yo;
            // 基準面の軸（極 + 微調整）。x は元の x 軸を新しい極に直交させたもの。
            double[] b=SatelliteElementsTable.BasisColumns[index];
            Double3 bx=new Double3(b[0],b[1],b[2]),by=new Double3(b[3],b[4],b[5]),bz=new Double3(b[6],b[7],b[8]);
            Double3 z=(bz+bx*dx+by*dy).Normalized;
            Double3 x=(bx-z*Double3.Dot(bx,z)).Normalized;
            Double3 y=Double3.Cross(z,x);
            Double3 position=x*lx+y*ly+z*lz;
            int[] arguments=SatelliteElementsTable.TermArguments[index];
            int termCount=arguments.Length/5;
            if(termCount==0){return position;}
            // 摂動項: 動径方向と軌道方向（進行方向）へ、衛星どうしと太陽の見かけの経度の組合せ ψ の sin/cos を足す。
            Double3 radial=position*(1.0/position.Length);
            Double3 normal=x*(si*sn)+y*(-si*cn)+z*ci;
            Double3 along=Double3.Cross(normal,radial);
            double[] coefficients=SatelliteElementsTable.TermCoefficients[index];
            double dAlong=0,dRadial=0;
            for(int j=0;j<termCount;j++){
                int a0=j*5;
                double psi=arguments[a0]*lambda;
                for(int slot=0;slot<2;slot++){
                    int other=arguments[a0+1+slot*2];
                    if(other<0){continue;}
                    int c=arguments[a0+2+slot*2];
                    psi+=c*(other==SatelliteElementsTable.SunIndex
                        ?SatelliteElementsTable.SunLongitudeRad[index]+SatelliteElementsTable.SunMeanMotionRadPerDay[index]*days
                        :MeanLongitude(other,k,t));
                }
                int o2=(k*termCount+j)*4;
                double sin=Math.Sin(psi),cos=Math.Cos(psi);
                dAlong+=coefficients[o2]*sin+coefficients[o2+1]*cos;
                dRadial+=coefficients[o2+2]*sin+coefficients[o2+3]*cos;
            }
            return position+along*dAlong+radial*dRadial;
        }

        /// <summary>衛星 other の窓 k の平均経度（t は窓の中心からの日数）。</summary>
        private static double MeanLongitude(int other,int k,double t){
            const int P=SatelliteElementsTable.ParameterCount;
            double[] w=SatelliteElementsTable.Windows[other];
            int o=k*P;
            return w[o+1]+w[o+2]*t+0.5*w[o+3]*t*t;
        }
    }
}
