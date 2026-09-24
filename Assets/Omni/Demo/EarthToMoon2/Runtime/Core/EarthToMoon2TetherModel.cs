using System;
using System.Globalization;
using Omni.Celestial;

namespace Omni.EarthToMoon2{
    /// <summary>EarthToMoonTetherModelと同一式のfork。デモの主リボン断面を求める1次元概念モデルで、動的構造解析ではありません。値の同一性はパリティテストで固定します。</summary>
    public static class EarthToMoon2TetherModel{
        public const double EarthLength=100000000,MoonLength=120000000,EarthCounterMass=20100000,MoonCounterMass=453000000;
        public const double EarthDensity=1300,MoonDensity=1810,EarthStress=40e9,MoonStress=2.5e9,EarthAllowable=50e9,MoonAllowable=3.2e9;
        private const double G=6.67430e-11,Omega=7.2921159e-5;
        private static bool s_Ready;
        private static double s_EarthMu,s_MoonMu,s_EarthRadius,s_MoonRadius,s_Distance,s_N2,s_Barycenter,s_EarthStation,s_MoonL1;
        public static double EarthStationAltitude{get{Initialize();return s_EarthStation;}}
        /// <summary>平均月半径面からEarth–Moon L1までの円制限三体近似距離です。</summary>
        public static double MoonL1Altitude{get{Initialize();return s_MoonL1;}}
        private static void Initialize(){
            if(s_Ready){return;}
            var catalog=CelestialCatalogRuntime.GetSnapshotOrThrow();
            if(!catalog.TryGet("Earth",out var earth)||!catalog.TryGet("Moon",out var moon)){throw new InvalidOperationException("天体カタログがありません。");}
            s_EarthMu=G*double.Parse(earth.Physical.Mass.ToString(),CultureInfo.InvariantCulture);
            s_MoonMu=G*double.Parse(moon.Physical.Mass.ToString(),CultureInfo.InvariantCulture);
            s_EarthRadius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);s_MoonRadius=EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius);s_Distance=EarthToMoon2Math.Read(EarthToMoon2Math.Distance);
            s_N2=(s_EarthMu+s_MoonMu)/Math.Pow(s_Distance,3);s_Barycenter=s_Distance*s_MoonMu/(s_EarthMu+s_MoonMu);
            s_EarthStation=Math.Pow(s_EarthMu/(Omega*Omega),1d/3)-s_EarthRadius;
            s_Ready=true;double low=0,high=100000000;
            for(int i=0;i<80;i++){double mid=(low+high)/2;if(MoonGravity(mid)>0){low=mid;}else{high=mid;}}
            s_MoonL1=(low+high)/2;
        }
        public static double EarthGravity(double altitude){Initialize();double r=s_EarthRadius+altitude;return s_EarthMu/(r*r)-Omega*Omega*r;}
        public static double MoonGravity(double altitude){Initialize();double s=s_MoonRadius+altitude;return s_MoonMu/(s*s)-s_EarthMu/Math.Pow(s_Distance-s,2)+s_N2*(s_Distance-s-s_Barycenter);}
        public static double EarthPotential(double altitude){Initialize();double r=s_EarthRadius+altitude;return s_EarthMu*(1/s_EarthRadius-1/r)-0.5*Omega*Omega*(r*r-s_EarthRadius*s_EarthRadius);}
        public static double MoonPotential(double altitude){
            Initialize();double s=s_MoonRadius+altitude,r=s_MoonRadius,d=s_Distance;
            return s_MoonMu*(1/r-1/s)-s_EarthMu*(1/(d-s)-1/(d-r))+s_N2*((d-s_Barycenter)*(s-r)-0.5*(s*s-r*r));
        }
        public static double EarthArea(double altitude)=>0.0001*Math.Exp(EarthDensity/EarthStress*EarthPotential(altitude));
        public static double MoonArea(double altitude)=>0.0001*Math.Exp(MoonDensity/MoonStress*MoonPotential(altitude));
        public static double MaterialMass(bool moon,int steps){
            double length=EarthLength,density=EarthDensity;if(moon){length=MoonLength;density=MoonDensity;}
            double total=0,step=length/steps;
            for(int i=0;i<steps;i++){double h=(i+0.5)*step,area=EarthArea(h);if(moon){area=MoonArea(h);}total+=area*density*step;}
            return total;
        }
    }
}
