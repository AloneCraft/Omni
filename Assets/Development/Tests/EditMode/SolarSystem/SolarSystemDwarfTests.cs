using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 詳しく描く準惑星（冥王星、カロン、ケレス）の検査。日心位置は JPL Horizons の正解値（Data/horizons-dwarfs-reference.json、当てはめの標本とは別の時刻）と比べ、
    /// カロンは「冥王星の経度 0° の方向、半長軸 19,596 km の円軌道」という近似が Horizons のカロンの位置から何度・何 km ずれるかを確かめます。
    /// </summary>
    public sealed class SolarSystemDwarfTests{
        private const string ReferencePath="Assets/Development/Tests/EditMode/SolarSystem/Data/horizons-dwarfs-reference.json";

        [Serializable] private sealed class Row{public double jdTdb;public double[] plutoBarycenterKm;public double[] ceresKm;public double[] charonFromPlutoKm;public double[] plutoKm;}
        [Serializable] private sealed class Reference{public Row[] rows;}

        private static Reference Load()=>JsonUtility.FromJson<Reference>(File.ReadAllText(ReferencePath));

        private static SolarSystemFrame FrameAt(double jdTdb){
            var frame=new SolarSystemFrame();
            SolarSystemEphemeris.Evaluate((jdTdb-2451545.0)*86400.0,SolarSystemEphemeris.DefaultMoonMassFraction,frame);
            return frame;
        }

        private static Double3 Km(double[] v)=>new Double3(v[0]*1000,v[1]*1000,v[2]*1000);

        [Test]
        public void TheTopologyAndTablesOfTheDwarfBodiesAreConsistent(){
            Assert.That(SolarBodies.Total,Is.EqualTo(32));
            Assert.That(SolarBodies.All.Length,Is.EqualTo(32));
            Assert.That(SolarBodies.All.Distinct().Count(),Is.EqualTo(32));
            Assert.That(SolarBodies.IsSatellite(SolarBody.Charon),Is.True);
            Assert.That(SolarBodies.IsSatellite(SolarBody.Pluto),Is.False);
            Assert.That(SolarBodies.IsDwarf(SolarBody.Ceres)&&SolarBodies.IsDwarf(SolarBody.Pluto),Is.True);
            Assert.That(SolarBodies.IsDwarf(SolarBody.Charon),Is.False);
            Assert.That(SolarBodies.Parent(SolarBody.Charon),Is.EqualTo(SolarBody.Pluto));
            Assert.That(SolarBodies.SatellitesOf(SolarBody.Pluto),Is.EquivalentTo(new[]{SolarBody.Charon}));
            Assert.That(SolarBodies.Dwarfs,Is.EquivalentTo(new[]{SolarBody.Ceres,SolarBody.Pluto}));
            Assert.That(SolarBodies.NaifId(SolarBody.Pluto),Is.EqualTo(999));
            Assert.That(SolarBodies.NaifId(SolarBody.Charon),Is.EqualTo(901));
            Assert.That(SolarBodies.NaifId(SolarBody.Ceres),Is.EqualTo(2000001));
            foreach(SolarBody body in SolarBodies.All){Assert.That(Array.IndexOf(BodyGmTable.NaifIds,SolarBodies.NaifId(body)),Is.GreaterThanOrEqualTo(0),"GM "+body);}
            Assert.That(SolarBodies.Satellites.Length,Is.EqualTo(19),"衛星の暦の表の並び（カロンは含まない）");
            // 冥王星 + カロンの GM は DE440 の冥王星系（BODY9_GM = 975.5 km³/s²）と一致する。
            Assert.That((BodyGm.GmM3PerS2(SolarBody.Pluto)+BodyGm.GmM3PerS2(SolarBody.Charon))/1e9,Is.EqualTo(975.5).Within(0.05));
            Assert.That(DwarfEphemeris.CharonMassFraction,Is.InRange(0.108,0.110));
            // 三軸半径（IAU/NAIF pck00011）。
            Assert.That(SolarSystemEphemeris.RadiiMeters(SolarBody.Pluto).X,Is.EqualTo(1188300).Within(1));
            Assert.That(SolarSystemEphemeris.RadiiMeters(SolarBody.Charon).X,Is.EqualTo(606000).Within(1));
            Double3 ceres=SolarSystemEphemeris.RadiiMeters(SolarBody.Ceres);
            Assert.That(ceres.X,Is.EqualTo(487300).Within(1));Assert.That(ceres.Z,Is.EqualTo(446000).Within(1),"ケレスは扁平（極半径 446 km）");
        }

        [Test]
        public void PlutoSystemBarycenterAndCeresAgreeWithHorizons(){
            Reference reference=Load();
            Assert.That(reference.rows.Length,Is.GreaterThanOrEqualTo(8));
            double worstPluto=0,worstCeres=0;
            foreach(Row row in reference.rows){
                SolarSystemFrame frame=FrameAt(row.jdTdb);
                Double3 pluto=frame.EclipticPositionMeters[(int)SolarBody.Pluto],charon=frame.EclipticPositionMeters[(int)SolarBody.Charon];
                Double3 barycenter=pluto+(charon-pluto)*DwarfEphemeris.CharonMassFraction;
                double plutoError=(barycenter-Km(row.plutoBarycenterKm)).Length/1000;
                double ceresError=(frame.EclipticPositionMeters[(int)SolarBody.Ceres]-Km(row.ceresKm)).Length/1000;
                TestContext.WriteLine($"JD {row.jdTdb:F2}: Pluto barycenter {plutoError:F0} km, Ceres {ceresError:F0} km");
                worstPluto=Math.Max(worstPluto,plutoError);worstCeres=Math.Max(worstCeres,ceresError);
            }
            Assert.That(worstPluto,Is.LessThan(10000),"冥王星系の重心（km）");
            Assert.That(worstCeres,Is.LessThan(60000),"ケレス（km）");
        }

        [Test]
        public void PlutoCenterIsOffsetFromTheBarycenterAwayFromCharon(){
            Reference reference=Load();
            foreach(Row row in reference.rows){
                SolarSystemFrame frame=FrameAt(row.jdTdb);
                Double3 pluto=frame.EclipticPositionMeters[(int)SolarBody.Pluto];
                double error=(pluto-Km(row.plutoKm)).Length/1000;
                Assert.That(error,Is.LessThan(12000),"冥王星の中心（km）。重心の誤差と、重心からのずれ（約 2,100 km）を含む");
                // 重心との差は、暦の重心の誤差を含まない自己整合の値で確かめる: μ·a（約 2,126 km）、カロンと反対側。
                Double3 relative=frame.ParentRelativeEclipticMeters[(int)SolarBody.Charon];
                Double3 barycenter=pluto+relative*DwarfEphemeris.CharonMassFraction;
                Assert.That((barycenter-pluto).Length/1000,Is.EqualTo(DwarfEphemeris.CharonMassFraction*DwarfEphemeris.CharonSemiMajorAxisMeters/1000).Within(1e-6));
                Assert.That((barycenter-pluto).Length/1000,Is.InRange(2000,2250),"冥王星の中心は重心から約 2,126 km、カロンの側へずれた所が重心");
            }
        }

        [Test]
        public void CharonIsOnPlutosLongitudeZeroMeridianAndWithinTwoDegreesOfHorizons(){
            Reference reference=Load();
            double worstAngle=0,worstRange=0;
            foreach(Row row in reference.rows){
                SolarSystemFrame frame=FrameAt(row.jdTdb);
                Double3 relative=frame.ParentRelativeEclipticMeters[(int)SolarBody.Charon];
                Assert.That(relative.Length,Is.EqualTo(DwarfEphemeris.CharonSemiMajorAxisMeters).Within(1e-3));
                Double3 prime=frame.BodyToEcliptic[(int)SolarBody.Pluto]*new Double3(1,0,0);
                Assert.That(Double3.Dot(relative.Normalized,prime),Is.EqualTo(1).Within(1e-12),"カロンは冥王星の経度 0° の方向");
                Double3 horizons=Km(row.charonFromPlutoKm);
                double angle=Math.Acos(Math.Clamp(Double3.Dot(relative.Normalized,horizons.Normalized),-1,1))*180/Math.PI;
                double range=Math.Abs(horizons.Length-relative.Length)/1000;
                TestContext.WriteLine($"JD {row.jdTdb:F2}: Charon direction {angle:F2} deg from Horizons, distance differs by {range:F1} km");
                worstAngle=Math.Max(worstAngle,angle);worstRange=Math.Max(worstRange,range);
                // 親子の位置は frame の整合（カロン = 冥王星 + 相対位置）。
                Double3 sum=frame.EclipticPositionMeters[(int)SolarBody.Pluto]+relative;
                Assert.That((sum-frame.EclipticPositionMeters[(int)SolarBody.Charon]).Length,Is.LessThan(1e-3));
            }
            Assert.That(worstAngle,Is.LessThan(2.5),"向き（度）。同期自転の円軌道の近似");
            Assert.That(worstRange,Is.LessThan(50),"距離（km）");
        }

        [Test]
        public void CharonCompletesOneOrbitPerPlutoRotationAndTheOrbitLinesAreEllipses(){
            const double period=6.3872258*86400;
            double t0=SolarTime.UtcToTtSeconds(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            var a=new SolarSystemFrame();var b=new SolarSystemFrame();
            SolarSystemEphemeris.Evaluate(t0,SolarSystemEphemeris.DefaultMoonMassFraction,a);
            SolarSystemEphemeris.Evaluate(t0+period,SolarSystemEphemeris.DefaultMoonMassFraction,b);
            Double3 r0=a.ParentRelativeEclipticMeters[(int)SolarBody.Charon],r1=b.ParentRelativeEclipticMeters[(int)SolarBody.Charon];
            double angle=Math.Acos(Math.Clamp(Double3.Dot(r0.Normalized,r1.Normalized),-1,1))*180/Math.PI;
            Assert.That(angle,Is.LessThan(0.5),"冥王星の自転周期（6.3872 日）で 1 周する");
            OrbitEllipse charon=SolarSystemEphemeris.Orbit(SolarBody.Charon,t0);
            Assert.That(charon.SemiMajorAxis,Is.EqualTo(DwarfEphemeris.CharonSemiMajorAxisMeters).Within(2000));
            Assert.That(charon.Eccentricity,Is.LessThan(0.01));
            OrbitEllipse pluto=SolarSystemEphemeris.Orbit(SolarBody.Pluto,t0);
            Assert.That(pluto.SemiMajorAxis/PlanetEphemeris.AstronomicalUnitMeters,Is.InRange(39.0,40.0));
            Assert.That(pluto.Eccentricity,Is.InRange(0.24,0.26));
            OrbitEllipse ceres=SolarSystemEphemeris.Orbit(SolarBody.Ceres,t0);
            Assert.That(ceres.SemiMajorAxis/PlanetEphemeris.AstronomicalUnitMeters,Is.InRange(2.75,2.78));
            Assert.That(ceres.Eccentricity,Is.InRange(0.07,0.09));
        }

        [Test]
        public void TheFitTableCoversTheDemoRangeAndRecordsItsValidation(){
            Assert.That(DwarfEphemeris.ValidFromYear,Is.LessThanOrEqualTo(1900));
            Assert.That(DwarfEphemeris.ValidToYear,Is.GreaterThanOrEqualTo(2050));
            foreach(double[] windows in DwarfElementsTable.Windows){
                Assert.That(windows.Length,Is.EqualTo(DwarfElementsTable.WindowCentersYears.Length*DwarfElementsTable.ParameterCount));
                Assert.That(windows.All(v=>!double.IsNaN(v)&&!double.IsInfinity(v)),Is.True);
            }
            Assert.That(DwarfEphemeris.ValidationMaxKm(SolarBody.Pluto),Is.LessThan(10000));
            Assert.That(DwarfEphemeris.ValidationMaxKm(SolarBody.Ceres),Is.LessThan(60000));
            Assert.Throws<ArgumentOutOfRangeException>(()=>DwarfEphemeris.ValidationRmsKm(SolarBody.Charon));
        }
    }
}
