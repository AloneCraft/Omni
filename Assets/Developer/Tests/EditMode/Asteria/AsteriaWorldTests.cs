using System;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 寸法表（Assets/Developer/Prototypes/Asteria/Data/AsteriaWorld.json）の物理的な整合を確かめます。
    /// 計算値（computed）が式どおりであること、衛星の軌道が安定な範囲にあること、名所の配置が両立することを検査します。
    /// 同じ式のローカル版は 仕様/Asteria/tools/check_world.py。
    /// </summary>
    public sealed class AsteriaWorldTests{
        private AsteriaWorld world;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
        }

        [Test]
        public void SurfaceGravityMatchesMassAndRadius(){
            double g=this.world.PlanetGm/(this.world.PlanetRadius*this.world.PlanetRadius)/9.80665;
            Assert.That(this.world.Node("planet").Number("surfaceGravityStandard"),Is.EqualTo(g).Within(0.002).Percent.Or.EqualTo(g).Within(0.0005));
        }

        private double StarMass=>this.world.Node("star").Number("massSolar")*this.world.Node("constants").Number("solarMass");
        private double PlanetOrbit=>this.world.Node("planet","orbit").Number("semiMajorAxisAU")*this.world.Node("constants").Number("astronomicalUnit");
        private double PlanetHill=>this.PlanetOrbit*Math.Pow(this.world.PlanetMass/(3*this.StarMass),1.0/3.0);

        [Test]
        public void PlanetOrbitFollowsKeplerAndTheStarLooksHalfTheSun(){
            AsteriaNode constants=this.world.Node("constants");
            double g=constants.Number("gravitationalConstant");
            double a=this.PlanetOrbit;
            double period=2*Math.PI*Math.Sqrt(a*a*a/(g*this.StarMass))/constants.Number("day");
            Assert.That(this.world.Node("planet","orbit").Number("periodDays"),Is.EqualTo(period).Within(0.01));
            double starDiameterDeg=2*Math.Atan(this.world.Node("star").Number("radiusSolar")*constants.Number("solarRadius")/a)*180/Math.PI;
            double sunDiameterDeg=2*Math.Atan(constants.Number("solarRadius")/constants.Number("astronomicalUnit"))*180/Math.PI;
            Assert.That(starDiameterDeg/sunDiameterDeg,Is.EqualTo(0.5).Within(0.02),"主星の見かけは太陽の 1/2");
        }

        [Test]
        public void BlackHoleWarmsThePlanetWithinTheRunawayMargin(){
            AsteriaNode constants=this.world.Node("constants");
            AsteriaNode hole=this.world.Node("blackHole");
            double c=constants.Number("speedOfLight");
            double mass=hole.Number("massSolar")*constants.Number("solarMass");
            double rs=2*constants.Number("gravitationalConstant")*mass/(c*c);
            double luminosity=hole.Number("eddingtonFraction")*constants.Number("eddingtonLuminosityPerSolarMass")*hole.Number("massSolar");
            double irradiance=hole.Number("irradianceAtPlanet");
            double distance=Math.Sqrt(luminosity/(4*Math.PI*irradiance));
            Assert.That(hole.Number("starOrbitRadiusRs"),Is.EqualTo(distance/rs).Within(0.001*distance/rs));
            double period=2*Math.PI*Math.Sqrt(distance*distance*distance/(constants.Number("gravitationalConstant")*mass))/constants.Number("year");
            Assert.That(hole.Number("starOrbitPeriodYears"),Is.EqualTo(period).Within(0.01));
            // 主星だけでは凍り（平衡温度 約 157 K）、主星とブラックホールを合わせても地球の日射を超えない（暴走温室の余裕は地球と同じ。設計書）。
            double star=this.world.Node("star").Number("luminositySolar")*constants.Number("solarLuminosity")/(4*Math.PI*this.PlanetOrbit*this.PlanetOrbit);
            Assert.That(star+irradiance,Is.InRange(1100.0,1361.0));
            Assert.That(irradiance,Is.GreaterThan(4*star));
        }

        [Test]
        public void PlanetStaysWellInsideTheStarHillSphereOnARetrogradeOrbit(){
            AsteriaNode constants=this.world.Node("constants");
            AsteriaNode hole=this.world.Node("blackHole");
            double c=constants.Number("speedOfLight");
            double mass=hole.Number("massSolar")*constants.Number("solarMass");
            double rs=2*constants.Number("gravitationalConstant")*mass/(c*c);
            double starHill=hole.Number("starOrbitRadiusRs")*rs*Math.Pow(this.StarMass/(3*mass),1.0/3.0);
            Assert.That(this.world.Node("planet","orbit").Number("retrograde"),Is.EqualTo(1));
            // 逆行の安定限界は 0.93 ヒル半径（Domingos ほか 2006）。その半分より内側に置く。
            Assert.That(this.PlanetOrbit/starHill,Is.LessThan(0.5*0.9309));
        }

        [Test]
        public void MoonOrbitsFollowKeplerAndStayBound(){
            AsteriaNode constants=this.world.Node("constants");
            double hill=this.PlanetHill;
            foreach(AsteriaNode moon in this.world.Root.Children("moons")){
                double period=moon.Number("periodDays")*constants.Number("day");
                double a=Math.Pow(this.world.PlanetGm*period*period/(4*Math.PI*Math.PI),1.0/3.0);
                Assert.That(moon.Number("semiMajorAxis"),Is.EqualTo(a).Within(1e-6*a),moon.Path);
                Assert.That(a,Is.LessThan(0.5*hill),$"{moon.Path} はヒル圏の半分より内側にある");
                double mass=moon.Number("densityAssumed")*4.0/3.0*Math.PI*Math.Pow(moon.Number("radius"),3);
                Assert.That(moon.Number("mass"),Is.EqualTo(mass).Within(0.001*mass),moon.Path);
            }
        }

        [Test]
        public void RelayIsAtTheHillRadius(){
            double hill=this.PlanetHill;
            Assert.That(this.world.Node("swarm","relay").Number("distanceFromPlanet"),Is.EqualTo(hill).Within(0.001*hill));
        }

        [Test]
        public void RingsAndLanderSeparationClearTheAtmosphere(){
            double top=this.world.PlanetRadius+this.world.Node("planet","atmosphere").Number("topAltitude");
            double outer=0;
            foreach(AsteriaNode ring in this.world.Node("rings").Children("items")){
                Assert.That(ring.Number("radius")-ring.Number("width")/2,Is.GreaterThan(top),ring.Path);
                Assert.That(ring.Number("thickness"),Is.LessThan(ring.Number("width")),ring.Path);
                outer=Math.Max(outer,ring.Number("radius")+ring.Number("width")/2);
            }
            Assert.That(this.world.Node("lander").Number("separationRadius"),Is.GreaterThan(outer));
        }

        [Test]
        public void TimelineLetsEarthSeeTheLivingCivilization(){
            AsteriaNode story=this.world.Node("story");
            double lightAge=story.Number("distanceFromEarthLightYears")+story.Number("outsideElapsedYears");
            Assert.That(story.Number("observedLightAgeAtArrivalYears"),Is.EqualTo(lightAge).Within(0.001*lightAge));
            Assert.That(story.Number("civilizationEndedYearsBeforeArrival"),Is.LessThan(lightAge));
        }

        [Test]
        public void JourneyIsOneGeeWithAMidpointFlip(){
            AsteriaNode constants=this.world.Node("constants");
            AsteriaNode story=this.world.Node("story");
            double c=constants.Number("speedOfLight");
            double g=constants.Number("standardGravity");
            double year=constants.Number("year");
            double half=story.Number("distanceFromEarthLightYears")*c*year/2;
            double gamma=1+g*half/(c*c);
            double halfShip=c/g*Math.Log(gamma+Math.Sqrt(gamma*gamma-1));
            Assert.That(story.Number("shipElapsedYears"),Is.EqualTo(2*halfShip/year).Within(0.01));
            Assert.That(story.Number("outsideElapsedYears"),Is.EqualTo(2*c/g*Math.Sinh(g*halfShip/c)/year).Within(1.0));
            Assert.That(story.Number("maximumLorentzFactor"),Is.EqualTo(gamma).Within(0.001*gamma));
        }

        [Test]
        public void CubeFaceEdgeMatchesTheRadius(){
            Assert.That(this.world.Node("city","grid").Number("faceEdge"),Is.EqualTo(this.world.PlanetRadius*Math.PI/2).Within(1.0));
        }

        [Test]
        public void ProvenanceObjectsAndPlainNumbersBothRead(){
            Assert.That(this.world.PlanetRadius,Is.EqualTo(6500000));
            Assert.That(this.world.Node("star").Number("massSolar"),Is.EqualTo(0.78));
            Assert.That(()=>this.world.Node("planet").Number("noSuchKey"),Throws.TypeOf<System.Collections.Generic.KeyNotFoundException>());
        }
    }
}
