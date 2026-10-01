using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Celestial;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// SolarSystem デモの暦（Standish Table 1・Horizons へ当てた月の三角級数・IAU 自転モデル）を JPL Horizons の固定値と比べます。
    /// 正解値は Tools/Get-SolarSystemHorizonsReference.py で取得した Data/horizons-reference.json（日心/地心の J2000 黄道ベクトル、太陽直下点）。
    /// 閾値は JPL が示す公称誤差を目安に、初回実測（2026-09-26）の最大値の約1.3倍で固定しています。座標系・単位・時刻系の取り違えは
    /// 度・天文単位の桁で外れるので、この閾値で検出できます。
    /// </summary>
    public sealed class SolarSystemEphemerisTests{
        private const string ReferencePath="Assets/Development/Tests/EditMode/SolarSystem/Data/horizons-reference.json";
        private const double ArcSecond=1.0/3600.0;

        [Serializable] private sealed class Reference{public VectorRow[] vectors;public SubSolarSet[] subSolar;}
        [Serializable] private sealed class VectorRow{public string target;public string center;public double jdTdb;public double[] positionKm;public bool monthly;}
        [Serializable] private sealed class SubSolarSet{public string target;public string longitudePositive;public double[] radiiKm;public SubSolarRow[] rows;}
        [Serializable] private sealed class SubSolarRow{public double jdTt;public double lonDeg;public double latDeg;}

        // 角度誤差の上限（秒角）と距離誤差の上限（km）。括弧内は JPL の公称誤差（経度″、距離 km）と初回実測の最大値。
        private static readonly Dictionary<string,(double arcsec,double km)> Limits=new Dictionary<string,(double,double)>{
            {"Mercury",(20,5000)},          // 公称 15″/1,000 km、実測 11.7″/3,095 km
            {"Venus",(30,15000)},           // 公称 20″/4,000 km、実測 18.3″/9,691 km
            {"EarthMoonBarycenter",(30,20000)}, // 公称 20″/6,000 km、実測 21.5″/15,486 km（月次）
            {"Earth",(30,20000)},           // 実測 21.5″/15,525 km（EMB − μ·月）
            {"Mars",(90,100000)},           // 公称 40″/25,000 km、実測 66.6″/70,717 km
            {"Jupiter",(450,1500000)},      // 公称 400″/600,000 km、実測 309″/1,149,805 km
            {"Saturn",(800,6000000)},       // 公称 600″/1,500,000 km、実測 610″/4,395,661 km
            {"Uranus",(150,2000000)},       // 公称 50″/1,000,000 km、実測 103″/1,388,879 km
            {"Neptune",(60,1500000)},       // 公称 10″/200,000 km、実測 45″/1,099,284 km
            {"Moon",(17,31)},                // Horizons へ当てた三角級数。実測 13.1″/23.9 km（2026-10-01、月次132件）
        };

        private static Reference Load(){
            Assert.That(File.Exists(ReferencePath),Is.True,ReferencePath);
            return JsonUtility.FromJson<Reference>(File.ReadAllText(ReferencePath));
        }

        [Test]
        public void KeplerSolverResidualIsBelowTolerance(){
            for(int ei=0;ei<=25;ei++){
                double e=ei*0.01;
                for(int mi=-40;mi<=40;mi++){
                    double m=mi*Math.PI/20+0.123;
                    double anomaly=KeplerSolver.SolveEccentricAnomaly(m,e);
                    Assert.That(Math.Abs(anomaly-e*Math.Sin(anomaly)-m),Is.LessThan(1e-12),$"e={e} M={m}");
                }
            }
            Assert.Throws<ArgumentOutOfRangeException>(()=>KeplerSolver.SolveEccentricAnomaly(1,1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>KeplerSolver.SolveEccentricAnomaly(double.NaN,0.1));
        }

        [Test]
        public void TimeScalesMatchIersLeapSeconds(){
            Assert.That(SolarTime.TtSecondsToUtc(0),Is.EqualTo(new DateTime(2000,1,1,11,58,55,816,DateTimeKind.Utc)));
            Assert.That(SolarTime.UtcToTtSeconds(new DateTime(2000,1,1,11,58,55,816,DateTimeKind.Utc)),Is.EqualTo(0).Within(1e-6));
            Assert.That(SolarTime.TtMinusUtcSeconds(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc)),Is.EqualTo(69.184).Within(1e-9));
            Assert.That(SolarTime.TtMinusUtcSeconds(new DateTime(2016,12,31,23,59,59,DateTimeKind.Utc)),Is.EqualTo(68.184).Within(1e-9));
            Assert.That(SolarTime.TtMinusUtcSeconds(new DateTime(2017,1,1,0,0,0,DateTimeKind.Utc)),Is.EqualTo(69.184).Within(1e-9));
            Assert.That(SolarTime.TtMinusUtcSeconds(new DateTime(1900,1,1,0,0,0,DateTimeKind.Utc)),Is.EqualTo(42.184).Within(1e-9));
            foreach(DateTime utc in new[]{new DateTime(1850,3,1,6,0,0,DateTimeKind.Utc),new DateTime(2026,9,26,12,34,56,DateTimeKind.Utc),new DateTime(2050,6,1,0,0,0,DateTimeKind.Utc)}){
                Assert.That((SolarTime.TtSecondsToUtc(SolarTime.UtcToTtSeconds(utc))-utc).Duration().TotalMilliseconds,Is.LessThan(1),utc.ToString("O"));
            }
            Assert.That(SolarTime.IsWithinValidRange(new DateTime(1799,12,31,0,0,0,DateTimeKind.Utc)),Is.False);
            Assert.That(SolarTime.IsWithinValidRange(new DateTime(2051,1,1,0,0,0,DateTimeKind.Utc)),Is.False);
        }

        [Test]
        public void PositionsMatchHorizonsWithinLimits(){
            Reference reference=Load();
            var frame=new SolarSystemFrame();
            var worst=new Dictionary<string,(double arcsec,double km)>();
            int count=0;
            foreach(VectorRow row in reference.vectors){
                SolarSystemEphemeris.Evaluate(SolarTime.JulianDayToSeconds(row.jdTdb),SolarSystemEphemeris.DefaultMoonMassFraction,frame);
                Double3 expected=new Double3(row.positionKm[0],row.positionKm[1],row.positionKm[2])*1000;
                Double3 actual=row.target switch{
                    "Moon"=>frame.MoonGeocentricMeters,
                    "EarthMoonBarycenter"=>frame.EarthMoonBarycenterMeters,
                    _=>frame.EclipticPositionMeters[(int)Enum.Parse<SolarBody>(row.target)],
                };
                double km=(actual-expected).Length/1000;
                double arcsec=Math.Acos(Math.Clamp(Double3.Dot(actual.Normalized,expected.Normalized),-1,1))*180/Math.PI*3600;
                worst.TryGetValue(row.target,out var previous);
                worst[row.target]=(Math.Max(previous.arcsec,arcsec),Math.Max(previous.km,km));
                count++;
            }
            Assert.That(count,Is.EqualTo(450),"正解値の件数");
            foreach(var pair in worst){
                var limit=Limits[pair.Key];
                TestContext.WriteLine($"{pair.Key}: {pair.Value.arcsec:0.0}″ / {pair.Value.km:0} km (limit {limit.arcsec}″ / {limit.km} km)");
                Assert.That(pair.Value.arcsec,Is.LessThanOrEqualTo(limit.arcsec),pair.Key+" angle");
                Assert.That(pair.Value.km,Is.LessThanOrEqualTo(limit.km),pair.Key+" distance");
            }
        }

        /// <summary>
        /// 太陽から見た円板中心の天体固定経緯度（Horizons の QUANTITIES=15、光行時間込み、測地緯度）と、IAU 自転モデルで求めた値を比べます。
        /// 経度・緯度の向き、自転角の符号、黄道と赤道の変換、Mesh ローカルとの軸の入れ替えの誤りを検出します。
        /// </summary>
        [Test]
        public void SubSolarPointsMatchHorizons(){
            Reference reference=Load();
            var frame=new SolarSystemFrame();
            foreach(SubSolarSet set in reference.subSolar){
                SolarBody body=Enum.Parse<SolarBody>(set.target);
                bool west=set.longitudePositive=="West";
                foreach(SubSolarRow row in set.rows){
                    double t=SolarTime.JulianDayToSeconds(row.jdTt);
                    SolarSystemEphemeris.Evaluate(t,SolarSystemEphemeris.DefaultMoonMassFraction,frame);
                    double lightTime=frame.EclipticPositionMeters[(int)body].Length/299792458.0;
                    SolarSystemEphemeris.Evaluate(t-lightTime,SolarSystemEphemeris.DefaultMoonMassFraction,frame);
                    Double3 local=frame.BodyToEcliptic[(int)body].Transposed*(-frame.EclipticPositionMeters[(int)body]).Normalized;
                    double eastLongitude=Math.Atan2(local.Y,local.X)*180/Math.PI;
                    double centric=Math.Asin(local.Z);
                    double flattening=set.radiiKm[2]/set.radiiKm[0];
                    double detic=Math.Atan(Math.Tan(centric)/(flattening*flattening))*180/Math.PI;
                    double expectedEast=west?-row.lonDeg:row.lonDeg;
                    double longitudeError=((eastLongitude-expectedEast)%360+540)%360-180;
                    Assert.That(Math.Abs(longitudeError),Is.LessThan(0.3),$"{body} {row.jdTt} longitude");
                    Assert.That(Math.Abs(detic-row.latDeg),Is.LessThan(0.1),$"{body} {row.jdTt} latitude");
                }
            }
        }

        /// <summary>級数の平均引数の速度から、既知の月（近点月 27.55455 日、交点月 27.21222 日）が得られること。</summary>
        [Test]
        public void MoonSeriesReproducesKnownMonths(){
            const double centuryDays=36525;
            double sidereal=MoonSeriesTable.MeanLongitudeDeg[1];
            double anomalistic=360/((MoonSeriesTable.MoonAnomalyDeg[1])/centuryDays);
            double draconic=360/((MoonSeriesTable.ArgumentOfLatitudeDeg[1])/centuryDays);
            Assert.That(360/(sidereal/centuryDays),Is.EqualTo(27.32166).Within(0.005));
            Assert.That(anomalistic,Is.EqualTo(27.55455).Within(0.005));
            Assert.That(draconic,Is.EqualTo(27.21222).Within(0.005));
        }

        /// <summary>月の接触楕円が、その時刻の月の位置を通り、速度・離心率・長半径が月として妥当であること。</summary>
        [Test]
        public void MoonOrbitEllipsePassesThroughTheMoon(){
            foreach(double year in new[]{1850.3,1950.7,2000.0,2026.74,2049.9}){
                double days=(year-2000.0)*365.25;
                OrbitEllipse orbit=MoonEphemeris.Orbit(days);
                Double3 position=MoonEphemeris.GeocentricPosition(days);
                Assert.That((orbit.Point(orbit.CurrentEccentricAnomaly)-position).Length,Is.LessThan(1.0),$"{year} position (m)");
                Assert.That(orbit.Eccentricity,Is.InRange(0.01,0.1),$"{year} e");
                Assert.That(orbit.SemiMajorAxis/1000,Is.InRange(360000,410000),$"{year} a (km)");
                Assert.That(MoonEphemeris.GeocentricVelocity(days).Length,Is.InRange(900,1150),$"{year} speed (m/s)");
            }
        }

        /// <summary>MoonSeriesTable の holdout 誤差の記録値が、生成時のゲート（60″、50 km）を満たしていること。</summary>
        [Test]
        public void MoonSeriesTableRecordsHoldoutErrorWithinGate(){
            Assert.That(MoonSeriesTable.HoldoutLongitudeMaxArcsec,Is.LessThanOrEqualTo(60));
            Assert.That(MoonSeriesTable.HoldoutLatitudeMaxArcsec,Is.LessThanOrEqualTo(60));
            Assert.That(MoonSeriesTable.HoldoutRadiusMaxKm,Is.LessThanOrEqualTo(50));
        }

        [Test]
        public void EvaluationIsDeterministic(){
            var a=new SolarSystemFrame();var b=new SolarSystemFrame();
            double t=SolarTime.UtcToTtSeconds(new DateTime(2031,4,5,6,7,8,DateTimeKind.Utc));
            SolarSystemEphemeris.Evaluate(t,SolarSystemEphemeris.DefaultMoonMassFraction,a);
            SolarSystemEphemeris.Evaluate(t,SolarSystemEphemeris.DefaultMoonMassFraction,b);
            foreach(SolarBody body in SolarBodies.All){
                Assert.That(a.EclipticPositionMeters[(int)body],Is.EqualTo(b.EclipticPositionMeters[(int)body]),body.ToString());
                Assert.That(a.BodyToEcliptic[(int)body].M01,Is.EqualTo(b.BodyToEcliptic[(int)body].M01),body.ToString());
            }
        }

        /// <summary>IAU の極と軌道面の法線のなす角（逆行自転は 180° から引く）が、共有カタログの自転軸傾斜と 0.5° 以内で一致すること。</summary>
        [Test]
        public void AxialTiltsAgreeWithSharedCatalog(){
            CelestialCatalogSnapshot catalog=CelestialCatalogRuntime.GetSnapshotOrThrow();
            double t=SolarTime.UtcToTtSeconds(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            var frame=new SolarSystemFrame();var later=new SolarSystemFrame();var soon=new SolarSystemFrame();
            SolarSystemEphemeris.Evaluate(t,SolarSystemEphemeris.DefaultMoonMassFraction,frame);
            SolarSystemEphemeris.Evaluate(t+86400,SolarSystemEphemeris.DefaultMoonMassFraction,later);
            // 自転の向きは 10 分後の本初子午線で判定します（1 日後だと火星は 350.9° 回って −9° に見え、逆行と誤判定した）。
            SolarSystemEphemeris.Evaluate(t+600,SolarSystemEphemeris.DefaultMoonMassFraction,soon);
            foreach(SolarBody body in SolarBodies.All){
                Assert.That(catalog.TryGet(body.ToString(),out CelestialBodySnapshot snapshot),Is.True,body.ToString());
                Assert.That(snapshot.Physical.AxialTiltDegrees.TryToFloat(out float tilt),Is.True);
                Double3 pole=frame.BodyToEcliptic[(int)body]*new Double3(0,0,1);
                Double3 normal;
                if(body==SolarBody.Sun){normal=new Double3(0,0,1);}
                else if(body==SolarBody.Moon){normal=Double3.Cross(frame.MoonGeocentricMeters,later.MoonGeocentricMeters-frame.MoonGeocentricMeters).Normalized;}
                else{
                    Double3 p=frame.EclipticPositionMeters[(int)body];Double3 q=later.EclipticPositionMeters[(int)body];
                    normal=Double3.Cross(p,q-p).Normalized;
                }
                double angle=Math.Acos(Math.Clamp(Double3.Dot(pole,normal),-1,1))*180/Math.PI;
                // 自転角が減る（逆行）天体は IAU の北極が角運動量と逆向きなので、傾斜は 180° から引いた値です。
                Matrix3 now=frame.BodyToEcliptic[(int)body],next=soon.BodyToEcliptic[(int)body];
                Double3 meridianNow=now*new Double3(1,0,0),meridianNext=next*new Double3(1,0,0);
                bool retrograde=Double3.Dot(Double3.Cross(meridianNow,meridianNext),pole)<0;
                if(retrograde){angle=180-angle;}
                TestContext.WriteLine($"{body}: IAU {angle:0.00}° catalog {tilt:0.00}° retrograde={retrograde}");
                Assert.That(angle,Is.EqualTo(tilt).Within(0.5),body.ToString());
            }
        }

        [Test]
        public void StandishSemiMajorAxesAgreeWithSharedCatalogOrbits(){
            CelestialCatalogSnapshot catalog=CelestialCatalogRuntime.GetSnapshotOrThrow();
            foreach((string key,int row) in new[]{("Earth",2),("Saturn",5)}){
                Assert.That(catalog.TryGet(key,out CelestialBodySnapshot snapshot),Is.True);
                Assert.That(snapshot.Orbit.IsDefined,Is.True,key);
                double catalogA=SolarSystemMath.Read(snapshot.Orbit.SemiMajorAxisMeters);
                double standishA=StandishTable1.Rows[row][0]*PlanetEphemeris.AstronomicalUnitMeters;
                Assert.That(Math.Abs(standishA-catalogA)/catalogA,Is.LessThan(0.01),key);
            }
        }
    }
}
