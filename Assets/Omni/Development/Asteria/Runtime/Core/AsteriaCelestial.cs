using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 空の時刻と季節（設計書 DevelopmentDocs/Plans/AsteriaBlackHole.md §10.1・§13）。惑星（天体座標）は回さず、自転の回転 θ（時角）で主星・ブラックホール・星空を一緒に回します。
    /// ・天体座標: (cos φ sin λ, cos φ cos λ, sin φ)（φ 緯度、λ 経度。z は自転軸の北）。
    /// ・空の慣性座標（赤道座標）: 同じ形の (cos δ sin α, cos δ cos α, sin δ)（δ 赤緯、α 赤経。α = 0 は春分点）。天体座標 → 慣性座標は z 軸まわりの回転 Rz(θ)（経度 λ が赤経 λ + θ になる）で、
    ///   シェーダーの <c>_AsteriaSkyRotation</c>（<see cref="SkyRotation"/>）。自転は東向きなので θ は時間とともに増え、主星の直下点は西へ動く。
    /// ・黄道（惑星の公転面）は赤道から自転軸の傾き ε（寸法表 planet.axialTiltDeg = 12°）だけ傾く。系の軌道面（主星がブラックホールを回る面）は黄道と同じ面（相互傾斜 0° の前提。§5）なので、
    ///   主星もブラックホールも黄道の上にある。円盤面は系の軌道面から観測者の側へ 6° 傾く（§9）。仰角が最大（6°）の位相では、円盤の軸の像の向き（n に垂直な面への射影）は黄道の極の射影に一致し、
    ///   帯は黄道に沿って見える（<see cref="BlackHoleImageUp"/>）。仰角が 6° 未満の位相では像の向きが最大 ±6° 回るが、いまの既定（仰角 6°）では扱わない（M5 で仰角を軌道の位相から動かすときの課題）。
    /// ・デモの日（脚本 B〜D）: 主星の赤緯は脚本の仮定 +5°（脚本.md「時間の流れ」の計算: 着陸地点の 14:00 に 60°、15:00 に 45°、16:30 に 22°、日の入り 18:00）。黄道の上で赤緯 +5° になる 2 点のうち、
    ///   赤緯が増えている側（黄経 24.8°）を採る（どちらでも時刻表は同じ。選択）。ブラックホールは反対側の季節で、赤経を主星より 182.5° 進めた黄道の上（黄経 207.3°、赤緯 −5.5°、反太陽点から黄経で 2.5°）:
    ///   日没 18:00 の 10 分後（18:10）に中心が東に昇り、19:30 に中心の高度 約 20°・方位 約 96°、帯の上の端（中心から 14.8°）は 17:11 に昇る（§13 の値。試験 AsteriaSkyClockTests）。
    /// ・一晩の間、主星とブラックホールは慣性の空に止まっているとみなす（主星は黄道の上を 1 日 0.48°、離角は 1 日 0.54° 動くが、デモの一晩では無視する）。時刻は地方の太陽時で、1 時間 = 15°。
    /// 既存の約束（主星が真上にある地点 = 直下点で時刻を表す）を保つため、状態は直下点だけです: 直下点の経度 λs から θ = α☉ − λs（α☉ はデモの日の主星の赤経）。
    /// 主星を高度・方位で置く API（SetSunAt、探検の時刻）は直下点の緯度（= 主星の赤緯）も変えるので、その場合の主星の赤緯はデモの季節と違ってよい（空の回転は経度だけで決まる）。
    /// </summary>
    public sealed class AsteriaCelestial{
        /// <summary>デモの日の主星の赤緯（度）。脚本の仮定（14:00 に高度 60°、16:30 に 22°）。</summary>
        public const double DemoSunDeclinationDegrees=5.0;
        /// <summary>ブラックホールの赤経 − 主星の赤経（度）。180° + 2.5°: 赤道の近くでは主星の日没の 2.5° / 15° = 10 分後にブラックホールの中心が昇る（設計書 §13 の 18:00 → 18:10）。</summary>
        public const double BlackHoleRightAscensionLeadDegrees=182.5;
        /// <summary>地方の太陽時の進み（度/時）。</summary>
        public const double DegreesPerHour=15.0;

        /// <summary>自転軸の傾き ε（度。寸法表 planet.axialTiltDeg）。</summary>
        public readonly double ObliquityDegrees;
        /// <summary>時刻の基準の地点（名所の塔。寸法表 landmarks.heroTower）の緯度・経度（度）。</summary>
        public readonly double SiteLatitudeDegrees,SiteLongitudeDegrees;
        /// <summary>デモの日の主星の黄経・赤経（度）。</summary>
        public readonly double SunEclipticLongitudeDegrees,SunRightAscensionDegrees;
        /// <summary>ブラックホールの黄経・赤経・赤緯（度）。</summary>
        public readonly double BlackHoleEclipticLongitudeDegrees,BlackHoleRightAscensionDegrees,BlackHoleDeclinationDegrees;

        public AsteriaCelestial(AsteriaWorld world):this(world.Node("planet").Number("axialTiltDeg"),world.Node("landmarks","heroTower").Number("latitudeDeg"),world.Node("landmarks","heroTower").Number("longitudeDeg")){}

        public AsteriaCelestial(double obliquityDegrees,double siteLatitudeDegrees,double siteLongitudeDegrees){
            if(!(obliquityDegrees>Math.Abs(DemoSunDeclinationDegrees))||obliquityDegrees>=90.0){throw new ArgumentOutOfRangeException(nameof(obliquityDegrees),obliquityDegrees,"自転軸の傾きは主星の赤緯（5°）より大きく、90° 未満にしてください。");}
            this.ObliquityDegrees=obliquityDegrees;
            this.SiteLatitudeDegrees=siteLatitudeDegrees;
            this.SiteLongitudeDegrees=siteLongitudeDegrees;
            double e=obliquityDegrees*Deg;
            // 黄道の上で赤緯 δ: sin δ = sin ε sin λ。赤緯が増えている側（cos λ > 0）
            this.SunEclipticLongitudeDegrees=Math.Asin(Math.Sin(DemoSunDeclinationDegrees*Deg)/Math.Sin(e))/Deg;
            Ecliptic(this.SunEclipticLongitudeDegrees,obliquityDegrees,out double sx,out double sy,out _);
            this.SunRightAscensionDegrees=Math.Atan2(sx,sy)/Deg;
            double ra=this.SunRightAscensionDegrees+BlackHoleRightAscensionLeadDegrees;
            // 赤経 α の黄道の点: tan α = cos ε tan λ の逆
            this.BlackHoleEclipticLongitudeDegrees=Wrap360(Math.Atan2(Math.Sin(ra*Deg),Math.Cos(ra*Deg)*Math.Cos(e))/Deg);
            Ecliptic(this.BlackHoleEclipticLongitudeDegrees,obliquityDegrees,out double bx,out double by,out double bz);
            this.BlackHoleRightAscensionDegrees=Wrap360(Math.Atan2(bx,by)/Deg);
            this.BlackHoleDeclinationDegrees=Math.Asin(Math.Clamp(bz,-1.0,1.0))/Deg;
        }

        private const double Deg=Math.PI/180.0;

        private static double Wrap360(double degrees){
            double r=degrees%360.0;
            return r<0?r+360.0:r;
        }

        /// <summary>黄経 λ（度）の黄道の点の慣性座標の単位ベクトル（春分点 λ = 0 が +Y、λ = 90° が赤緯 +ε）。</summary>
        public static void Ecliptic(double longitudeDegrees,double obliquityDegrees,out double x,out double y,out double z){
            double l=longitudeDegrees*Deg,e=obliquityDegrees*Deg;
            x=Math.Sin(l)*Math.Cos(e);
            y=Math.Cos(l);
            z=Math.Sin(l)*Math.Sin(e);
        }

        /// <summary>黄道の北極（惑星の公転の角運動量の向き。自転軸の北から ε 傾く）の慣性座標。</summary>
        public void EclipticPole(out double x,out double y,out double z){
            double e=this.ObliquityDegrees*Deg;
            x=-Math.Sin(e);y=0.0;z=Math.Cos(e);
        }

        /// <summary>デモの日の主星の向き（慣性座標の単位ベクトル）。</summary>
        public void SunInertial(out double x,out double y,out double z)=>Ecliptic(this.SunEclipticLongitudeDegrees,this.ObliquityDegrees,out x,out y,out z);

        /// <summary>ブラックホールの中心の向き（慣性座標の単位ベクトル。空のシェーダーの _AsteriaBlackHole0.xyz）。</summary>
        public void BlackHoleInertial(out double x,out double y,out double z)=>Ecliptic(this.BlackHoleEclipticLongitudeDegrees,this.ObliquityDegrees,out x,out y,out z);

        /// <summary>
        /// 円盤の軸の像の向き（慣性座標。ブラックホールの方向 n に垂直な単位ベクトル。_AsteriaBlackHole1.xyz）。円盤の軸 = cos 6° P − sin 6° n（P は黄道の北極。観測者は円盤面から 6° 上）を
        /// n に垂直な面へ射影すると P の射影になるので、帯（円盤面の像）は黄道に沿う。
        /// </summary>
        public void BlackHoleImageUp(out double x,out double y,out double z){
            this.BlackHoleInertial(out double nx,out double ny,out double nz);
            this.EclipticPole(out double px,out double py,out double pz);
            AsteriaBlackHoleSky.ImageUp(nx,ny,nz,px,py,pz,out x,out y,out z);
        }

        /// <summary>自転の回転 θ（度。天体座標 → 慣性座標の z 軸まわりの回転角）を、主星の直下点の経度から求めます（θ = α☉ − λs）。</summary>
        public double RotationDegrees(double subsolarLongitudeDegrees)=>this.SunRightAscensionDegrees-subsolarLongitudeDegrees;

        /// <summary>基準の地点の地方の太陽時（時、0 以上 24 未満）を、主星の直下点の経度から求めます（正午は直下点が地点の経度にあるとき）。</summary>
        public double LocalSolarTime(double subsolarLongitudeDegrees){
            double hours=12.0+(this.SiteLongitudeDegrees-subsolarLongitudeDegrees)/DegreesPerHour;
            hours%=24.0;
            return hours<0?hours+24.0:hours;
        }

        /// <summary>デモの日の基準の地点の地方の太陽時 hours（時）の、主星の直下点（緯度 = 主星の赤緯、経度。度）。</summary>
        public void SubsolarAtLocalTime(double hours,out double latitudeDegrees,out double longitudeDegrees){
            latitudeDegrees=DemoSunDeclinationDegrees;
            double hourAngle=(hours-12.0)*DegreesPerHour;
            double lon=(this.SiteLongitudeDegrees-hourAngle)%360.0;
            if(lon>180.0){lon-=360.0;}
            if(lon<=-180.0){lon+=360.0;}
            longitudeDegrees=lon;
        }

        /// <summary>慣性座標 → 天体座標（Rz(−θ)）。</summary>
        public static void BodyFromInertial(double rotationDegrees,double ix,double iy,double iz,out double bx,out double by,out double bz){
            double t=rotationDegrees*Deg,c=Math.Cos(t),s=Math.Sin(t);
            bx=c*ix-s*iy;
            by=s*ix+c*iy;
            bz=iz;
        }

        /// <summary>天体座標 → 慣性座標（Rz(θ)。経度 λ の向きが赤経 λ + θ になる）。</summary>
        public static void InertialFromBody(double rotationDegrees,double bx,double by,double bz,out double ix,out double iy,out double iz){
            double t=rotationDegrees*Deg,c=Math.Cos(t),s=Math.Sin(t);
            ix=c*bx+s*by;
            iy=-s*bx+c*by;
            iz=bz;
        }

        /// <summary>シェーダーの _AsteriaSkyRotation（天体座標 → 慣性座標。HLSL の mul(M, v) が <see cref="InertialFromBody"/> と同じ）。</summary>
        public static Matrix4x4 SkyRotation(double rotationDegrees){
            double t=rotationDegrees*Deg;
            float c=(float)Math.Cos(t),s=(float)Math.Sin(t);
            var m=Matrix4x4.identity;
            m.m00=c;m.m01=s;
            m.m10=-s;m.m11=c;
            return m;
        }

        /// <summary>地点（緯度・経度、度）から見た天体座標の方向 (x, y, z) の高度・方位（度。方位は北 0°、東 90°。0 以上 360 未満）。</summary>
        public static void Horizontal(double latitudeDegrees,double longitudeDegrees,double x,double y,double z,out double elevationDegrees,out double azimuthDegrees){
            double lat=latitudeDegrees*Deg,lon=longitudeDegrees*Deg;
            AsteriaFrames.BodyFromLatLon(latitudeDegrees,longitudeDegrees,out double ux,out double uy,out double uz);
            double ex=Math.Cos(lon),ey=-Math.Sin(lon);
            double nx=-Math.Sin(lat)*Math.Sin(lon),ny=-Math.Sin(lat)*Math.Cos(lon),nz=Math.Cos(lat);
            double length=Math.Sqrt(x*x+y*y+z*z);
            elevationDegrees=Math.Asin(Math.Clamp((x*ux+y*uy+z*uz)/length,-1.0,1.0))/Deg;
            azimuthDegrees=Wrap360(Math.Atan2(x*ex+y*ey,x*nx+y*ny+z*nz)/Deg);
        }
    }
}
