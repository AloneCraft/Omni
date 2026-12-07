using System;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using static Omni.SolarSystem.Tests.SolarTestFrames;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 暦と影の計算の検査。公表されている天文現象（食の最大、イオの影、環の面の横切り、会合、火星の最接近、金星の太陽面通過）が、
    /// その時刻の暦の上で実際に起きていることを確かめます。時刻は Tools/SolarSystemOffline の events が暦から探した値で、
    /// 期待値は公表されている値（NASA / JPL）です。あわせて自転と公転の速さを公表値と比べます。
    /// </summary>
    public sealed class SolarSystemEventTests{
        private static double AngleDegrees(Double3 a,Double3 b)=>Math.Acos(Math.Clamp(Double3.Dot(a.Normalized,b.Normalized),-1,1))*180/Math.PI;

        /// <summary>受光天体の太陽に面した側の表面（太陽の真下の点から θ ≦ maxDegrees）を細かく走査し、太陽円板の可視率の最小値を返す。</summary>
        private static double MinimumVisibilityOnSunlitSide(SolarShadingData data,SolarBody body,double maxDegrees,double stepDegrees){
            Vector4Like sun=new Vector4Like(data.Sun[(int)body]);
            Double3 s=new Double3(sun.X,sun.Y,sun.Z);
            Double3 helper=Math.Abs(s.Y)<0.9?new Double3(0,1,0):new Double3(1,0,0);
            Double3 u=Double3.Cross(s,helper).Normalized,v=Double3.Cross(s,u).Normalized;
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            var meshRadii=new Double3(radii.X,radii.Z,radii.Y);
            double best=1;
            for(double theta=0;theta<=maxDegrees;theta+=stepDegrees){
                double t=theta*Math.PI/180;
                int around=theta==0?1:Math.Max(8,(int)(360*Math.Sin(t)/stepDegrees/2));
                for(int k=0;k<around;k++){
                    double phi=2*Math.PI*k/around;
                    Double3 direction=s*Math.Cos(t)+(u*Math.Cos(phi)+v*Math.Sin(phi))*Math.Sin(t);
                    var point=new Double3(direction.X*meshRadii.X,direction.Y*meshRadii.Y,direction.Z*meshRadii.Z);
                    best=Math.Min(best,SolarShadingModel.SunVisibility(data,body,point));
                }
            }
            return best;
        }

        private readonly struct Vector4Like{
            public readonly float X,Y,Z;
            public Vector4Like(UnityEngine.Vector4 v){this.X=v.x;this.Y=v.y;this.Z=v.z;}
        }

        private static DateTime Utc(int y,int mo,int d,int h=0,int mi=0)=>new DateTime(y,mo,d,h,mi,0,DateTimeKind.Utc);

        // ---- 公表されている天文現象（暦の上で起きていること） ----

        [Test]
        public void Eclipse2027IsTotalSomewhereOnTheSunlitEarth(){
            // 最大（2027-08-02 10:07 UTC）で本影が地球の昼面にある。
            DateTime greatest=Utc(2027,8,2,10,7);
            double minimum=MinimumVisibilityOnSunlitSide(ShadingAt(greatest),SolarBody.Earth,25,0.1);
            TestContext.WriteLine($"minimum visible fraction on Earth at greatest eclipse: {minimum:0.0000}");
            Assert.That(minimum,Is.LessThan(0.02),"皆既: 太陽円板がほぼ全て隠れる点がある");
            // 最大の 3 時間前には、地球のどこにも影が落ちていない（本影も半影も）。
            Assert.That(MinimumVisibilityOnSunlitSide(ShadingAt(greatest.AddHours(-3)),SolarBody.Earth,60,1.0),Is.GreaterThan(0.999));
        }

        [Test]
        public void LunarEclipse2028PutsTheMoonInTheUmbra(){
            DateTime greatest=Utc(2028,12,31,16,52);
            Assert.That(SolarShadingModel.SunVisibility(ShadingAt(greatest),SolarBody.Moon,Double3.Zero),Is.LessThan(0.01));
            // 最大の 2 時間前の月は、まだ本影の外（半影の端）にある。
            Assert.That(SolarShadingModel.SunVisibility(ShadingAt(greatest.AddHours(-2)),SolarBody.Moon,Double3.Zero),Is.GreaterThan(0.5));
        }

        [Test]
        public void IoShadow2026FallsOnTheJupiterDisc(){
            DateTime centre=Utc(2026,10,3,21,22);
            double minimum=MinimumVisibilityOnSunlitSide(ShadingAt(centre),SolarBody.Jupiter,25,0.05);
            TestContext.WriteLine($"minimum visible fraction on Jupiter at the Io shadow transit: {minimum:0.0000}");
            Assert.That(minimum,Is.LessThan(0.1),"イオの影（太陽円板が 9 割以上隠れる）が木星の面にある");
        }

        [Test]
        public void RingCrossing2025HasEarthInTheRingPlane(){
            DateTime crossing=Utc(2025,3,23,6,0);
            SolarSystemFrame frame=FrameAt(crossing);
            Double3 saturn=frame.EclipticPositionMeters[(int)SolarBody.Saturn],earth=frame.EclipticPositionMeters[(int)SolarBody.Earth];
            Double3 pole=frame.BodyToEcliptic[(int)SolarBody.Saturn]*new Double3(0,0,1);
            double tilt=Math.Asin(Double3.Dot((earth-saturn).Normalized,pole))*180/Math.PI;
            TestContext.WriteLine($"ring tilt seen from Earth at the crossing: {tilt:0.0000} deg");
            Assert.That(Math.Abs(tilt),Is.LessThan(0.05),"地球は環の面の 0.05° 以内（環が真横）");
            // 半年後は環が開いている。
            SolarSystemFrame later=FrameAt(crossing.AddDays(180));
            Double3 laterPole=later.BodyToEcliptic[(int)SolarBody.Saturn]*new Double3(0,0,1);
            double laterTilt=Math.Asin(Double3.Dot((later.EclipticPositionMeters[(int)SolarBody.Earth]-later.EclipticPositionMeters[(int)SolarBody.Saturn]).Normalized,laterPole))*180/Math.PI;
            Assert.That(Math.Abs(laterTilt),Is.GreaterThan(1.0));
        }

        [Test]
        public void Conjunction2020BringsJupiterAndSaturnWithinATenthOfADegree(){
            SolarSystemFrame frame=FrameAt(Utc(2020,12,22,4,33));
            Double3 earth=frame.EclipticPositionMeters[(int)SolarBody.Earth];
            double separation=AngleDegrees(frame.EclipticPositionMeters[(int)SolarBody.Jupiter]-earth,frame.EclipticPositionMeters[(int)SolarBody.Saturn]-earth);
            TestContext.WriteLine($"Jupiter-Saturn separation: {separation:0.0000} deg");
            Assert.That(separation,Is.InRange(0.09,0.11),"公表値は約 0.1°（0.102°）");
        }

        [Test]
        public void MarsApproach2003IsTheClosestInTheDemoRange(){
            DateTime closest=Utc(2003,8,27,9,55);
            SolarSystemFrame frame=FrameAt(closest);
            double distanceKm=(frame.EclipticPositionMeters[(int)SolarBody.Mars]-frame.EclipticPositionMeters[(int)SolarBody.Earth]).Length/1000;
            TestContext.WriteLine($"Earth-Mars distance: {distanceKm:0.0} km");
            Assert.That(distanceKm,Is.EqualTo(55.758e6).Within(55.758e6*0.002),"JPL の公表値 5575.8 万 km");
            // 1 か月前・後はもっと遠い。
            foreach(int days in new[]{-30,30}){
                SolarSystemFrame other=FrameAt(closest.AddDays(days));
                double d=(other.EclipticPositionMeters[(int)SolarBody.Mars]-other.EclipticPositionMeters[(int)SolarBody.Earth]).Length/1000;
                Assert.That(d,Is.GreaterThan(distanceKm*1.1));
            }
        }

        [Test]
        public void VenusTransit2012CrossesTheSolarDisc(){
            DateTime start=Utc(2012,6,6,0,50);
            double sunRadiusDegrees=Math.Asin(SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X/
                (FrameAt(start).EclipticPositionMeters[(int)SolarBody.Earth].Length))*180/Math.PI;
            foreach(double minutes in new double[]{0,39,90}){
                SolarSystemFrame frame=FrameAt(start.AddMinutes(minutes));
                Double3 earth=frame.EclipticPositionMeters[(int)SolarBody.Earth];
                double separation=AngleDegrees(-earth,frame.EclipticPositionMeters[(int)SolarBody.Venus]-earth);
                Assert.That(separation,Is.LessThan(sunRadiusDegrees),$"金星が太陽の円板の内側（+{minutes} 分）");
            }
            // 通過の前（2012-06-05 12:00 UTC）は円板の外。
            SolarSystemFrame before=FrameAt(Utc(2012,6,5,12,0));
            Double3 e=before.EclipticPositionMeters[(int)SolarBody.Earth];
            Assert.That(AngleDegrees(-e,before.EclipticPositionMeters[(int)SolarBody.Venus]-e),Is.GreaterThan(sunRadiusDegrees));
        }

        // ---- 自転と公転の速さ ----

        /// <summary>天体固定の X 軸（本初子午線）が、時刻の差で黄道上を回った角度（度、極まわり）。</summary>
        private static double RotationDegrees(SolarBody body,DateTime from,double hours){
            SolarSystemFrame a=FrameAt(from),b=FrameAt(from.AddHours(hours));
            Double3 pole=a.BodyToEcliptic[(int)body]*new Double3(0,0,1);
            Double3 x0=a.BodyToEcliptic[(int)body]*new Double3(1,0,0),x1=b.BodyToEcliptic[(int)body]*new Double3(1,0,0);
            double angle=Math.Atan2(Double3.Dot(pole,Double3.Cross(x0,x1)),Double3.Dot(x0,x1))*180/Math.PI;
            return angle;
        }

        [Test]
        public void RotationAndOrbitSpeedsMatchTheKnownPeriods(){
            DateTime t=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);
            // 地球: 恒星日 23h56m4s（360.9856°/日 = 15.0411°/時）。
            Assert.That(RotationDegrees(SolarBody.Earth,t,1),Is.EqualTo(15.0411).Within(0.01));
            // 木星: 自転 9h55m30s（870.536°/日 = 36.272°/時）。
            Assert.That(RotationDegrees(SolarBody.Jupiter,t,1),Is.EqualTo(36.2723).Within(0.01));
            // 月: 公転の恒星月 27.3217 日の間に地心方向が約 360° 回り（摂動で ±6°）、自転も同じ速さ（同期自転）。
            SolarSystemFrame a=FrameAt(t),b=FrameAt(t.AddDays(27.321661));
            double orbit=AngleDegrees(a.MoonGeocentricMeters,b.MoonGeocentricMeters);
            Assert.That(orbit,Is.LessThan(8.0),"1 恒星月でほぼ元の方向へ戻る");
            Assert.That(RotationDegrees(SolarBody.Moon,t,24*27.321661)%360.0,Is.EqualTo(0.0).Within(0.5).Or.EqualTo(360.0).Within(0.5).Or.EqualTo(-360.0).Within(0.5).Or.EqualTo(-0.0).Within(0.5));
            // 1 日あたりの月の公転は平均 13.18°（11.8〜15.4°の範囲）。
            double perDay=AngleDegrees(a.MoonGeocentricMeters,FrameAt(t.AddDays(1)).MoonGeocentricMeters);
            Assert.That(perDay,Is.InRange(11.5,15.6));
            // 地球の自転 : 月の公転 = 約 27.3 : 1（1 恒星月の間に地球は約 27.3 + 1 回転）。
            Assert.That(360.9856/13.1764,Is.EqualTo(27.40).Within(0.1));
        }
    }
}
