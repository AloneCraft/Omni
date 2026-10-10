using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>天体の物理量・軌道・暦のモデルと典型誤差（情報パネルに出す値）。計算は純粋で、UnityEngine に依存しません。</summary>
    public readonly struct SolarBodyInfo{
        public readonly SolarBody Body;
        /// <summary>質量（kg、GM/G）。</summary>
        public readonly double MassKg;
        /// <summary>体積平均半径（メートル、三軸半径の幾何平均）。</summary>
        public readonly double MeanRadiusMeters;
        public readonly double EquatorialRadiusMeters,PolarRadiusMeters;
        /// <summary>平均密度（kg/m³、質量 / 三軸楕円体の体積）。</summary>
        public readonly double DensityKgPerM3;
        /// <summary>表面重力（m/s²、GM/R²、R は体積平均半径）。</summary>
        public readonly double SurfaceGravity;
        /// <summary>脱出速度（m/s、√(2GM/R)）。</summary>
        public readonly double EscapeVelocity;
        /// <summary>自転周期（日、IAU の自転角 W の変化率から）。</summary>
        public readonly double RotationPeriodDays;
        /// <summary>逆行自転（W が減る）なら true。</summary>
        public readonly bool Retrograde;
        public readonly bool HasOrbit;
        /// <summary>軌道の中心（惑星は太陽、衛星は親の惑星）。</summary>
        public readonly SolarBody OrbitCenter;
        public readonly double SemiMajorAxisMeters,Eccentricity,InclinationDegrees,OrbitalPeriodDays;
        /// <summary>軌道要素の基準面の名前の文言 ID（惑星・月は J2000 黄道、衛星は J2000 黄道の接触要素）。</summary>
        public readonly string ReferencePlaneKey;
        /// <summary>暦のモデルの文言 ID と、典型誤差（位置の角度誤差 ″ と距離誤差 km、不明は NaN）。</summary>
        public readonly string ModelKey;
        public readonly double ErrorArcsec,ErrorKm;
        /// <summary>中心（太陽または親の天体）までの現在の距離と、中心に対する速さ（メートル、メートル/秒）。</summary>
        public readonly double DistanceToCenterMeters,SpeedMetersPerSecond;

        internal SolarBodyInfo(SolarBody body,double mass,double mean,double equatorial,double polar,double density,double gravity,double escape,
            double rotationDays,bool retrograde,bool hasOrbit,SolarBody center,double a,double e,double inclination,double period,string plane,
            string model,double errorArcsec,double errorKm,double distance,double speed){
            this.Body=body;this.MassKg=mass;this.MeanRadiusMeters=mean;this.EquatorialRadiusMeters=equatorial;this.PolarRadiusMeters=polar;
            this.DensityKgPerM3=density;this.SurfaceGravity=gravity;this.EscapeVelocity=escape;this.RotationPeriodDays=rotationDays;this.Retrograde=retrograde;
            this.HasOrbit=hasOrbit;this.OrbitCenter=center;this.SemiMajorAxisMeters=a;this.Eccentricity=e;this.InclinationDegrees=inclination;this.OrbitalPeriodDays=period;
            this.ReferencePlaneKey=plane;this.ModelKey=model;this.ErrorArcsec=errorArcsec;this.ErrorKm=errorKm;this.DistanceToCenterMeters=distance;this.SpeedMetersPerSecond=speed;
        }
    }

    public static class SolarSystemBodyInfo{
        private const double SecondsPerDay=86400.0;
        /// <summary>速度を求める中心差分の幅（秒）。</summary>
        private const double VelocityStepSeconds=60.0;

        // JPL の Standish 近似暦の公称誤差（日心経度の角度誤差 ″、距離誤差 km）。出典: https://ssd.jpl.nasa.gov/planets/approx_pos.html
        private static (double arcsec,double km) StandishError(SolarBody body)=>body switch{
            SolarBody.Mercury=>(15,1000),SolarBody.Venus=>(20,4000),SolarBody.Earth=>(20,6000),SolarBody.Mars=>(40,25000),
            SolarBody.Jupiter=>(400,600000),SolarBody.Saturn=>(600,1500000),SolarBody.Uranus=>(50,1000000),SolarBody.Neptune=>(10,200000),
            _=>(double.NaN,double.NaN),
        };

        /// <summary>天体の情報。時刻（J2000 からの TT 秒）での距離と速さ・軌道要素を含みます。</summary>
        public static SolarBodyInfo Compute(SolarBody body,double ttSeconds,double moonMassFraction){
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            double mean=Math.Pow(radii.X*radii.Y*radii.Z,1.0/3.0);
            double gm=BodyGm.GmM3PerS2(body);
            double mass=BodyGm.MassKg(body);
            double volume=4.0/3.0*Math.PI*radii.X*radii.Y*radii.Z;
            IauRotationModel rotation=SolarSystemEphemeris.Rotation(body);
            double rate=rotation.RotationRateDegreesPerDay;
            double rotationDays=Math.Abs(rate)>0?360.0/Math.Abs(rate):double.NaN;

            bool hasOrbit=body!=SolarBody.Sun;
            SolarBody center=hasOrbit?(SolarBodies.IsSatellite(body)?SolarBodies.Parent(body):SolarBody.Sun):SolarBody.Sun;
            double a=double.NaN,e=double.NaN,inclination=double.NaN,period=double.NaN,distance=double.NaN,speed=double.NaN;
            string plane="plane.ecliptic",model="model.none";
            double errorArcsec=double.NaN,errorKm=double.NaN;
            if(hasOrbit){
                OrbitEllipse orbit=SolarSystemEphemeris.Orbit(body,ttSeconds);
                a=orbit.SemiMajorAxis;e=orbit.Eccentricity;inclination=orbit.Inclination*180.0/Math.PI;
                double centerGm=center==SolarBody.Sun?BodyGm.GmM3PerS2(SolarBody.Sun):BodyGm.SystemGmM3PerS2(body);
                period=2*Math.PI*Math.Sqrt(a*a*a/centerGm)/SecondsPerDay;
                var before=new SolarSystemFrame();var after=new SolarSystemFrame();var now=new SolarSystemFrame();
                SolarSystemEphemeris.Evaluate(ttSeconds-VelocityStepSeconds,moonMassFraction,before);
                SolarSystemEphemeris.Evaluate(ttSeconds+VelocityStepSeconds,moonMassFraction,after);
                SolarSystemEphemeris.Evaluate(ttSeconds,moonMassFraction,now);
                Double3 Relative(SolarSystemFrame frame)=>frame.EclipticPositionMeters[(int)body]-frame.EclipticPositionMeters[(int)center];
                distance=Relative(now).Length;
                speed=(Relative(after)-Relative(before)).Length/(2*VelocityStepSeconds);
                if(body==SolarBody.Moon){model="model.moonSeries";errorArcsec=13.1;errorKm=23.9;}
                else if(body==SolarBody.Charon){model="model.charon";errorKm=700;}
                else if(SolarBodies.IsSatellite(body)){model="model.satellite";errorKm=SatelliteEphemeris.ValidationMaxKm(body);}
                else if(SolarBodies.IsDwarf(body)){model="model.dwarf";errorKm=DwarfEphemeris.ValidationMaxKm(body);}
                else{model="model.standish";(errorArcsec,errorKm)=StandishError(body);}
            }
            return new SolarBodyInfo(body,mass,mean,radii.X,radii.Z,mass/volume,gm/(mean*mean),Math.Sqrt(2*gm/mean),rotationDays,rate<0,hasOrbit,center,
                a,e,inclination,period,plane,model,errorArcsec,errorKm,distance,speed);
        }
    }
}
