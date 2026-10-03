using System;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 寸法表（Assets/Omni/Demo/Asteria/Data/AsteriaWorld.json）の物理的な整合を確かめます。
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

        [Test]
        public void MoonOrbitsFollowKeplerAndStayBound(){
            AsteriaNode star=this.world.Node("star");
            AsteriaNode constants=this.world.Node("constants");
            double starMass=star.Number("massSolar")*constants.Number("solarMass");
            double au=constants.Number("astronomicalUnit");
            double planetOrbit=Math.Sqrt(star.Number("luminositySolar"))*au;
            double hill=planetOrbit*Math.Pow(this.world.PlanetMass/(3*starMass),1.0/3.0);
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
            AsteriaNode star=this.world.Node("star");
            AsteriaNode constants=this.world.Node("constants");
            double starMass=star.Number("massSolar")*constants.Number("solarMass");
            double planetOrbit=Math.Sqrt(star.Number("luminositySolar"))*constants.Number("astronomicalUnit");
            double hill=planetOrbit*Math.Pow(this.world.PlanetMass/(3*starMass),1.0/3.0);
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
