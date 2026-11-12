using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.CosmicScale;
using Omni.Demos.Bodies;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;

namespace Omni.Demos.Bodies.Tests{
    /// <summary>
    /// 天体の表面の値は「同じ天体はどのデモでも同じ、違う天体は違うシード」(2026-11-12 の設計「PlanetSurface の高さの部品を VG へ一本化」の段 2)。
    /// Moon デモの側は Omni.Moon.Tests の <c>MoonDefinitionUsesTheSharedMoonProfile</c>。
    /// </summary>
    public sealed class BodySurfaceProfileTests{
        private static BodySurfaceProfile Moon=>BodySurfaceProfiles.Moon;

        [Test]
        public void SolarSystemMoonUsesTheSharedMoonProfile(){
            Assert.That(SolarSurfaceCatalog.TryGetForBake(SolarBody.Moon,out SolarSurfaceDefinition moon),Is.True);
            Assert.That(moon.DetailAmplitudeMeters,Is.EqualTo(Moon.DetailAmplitudeMeters));
            Assert.That(moon.DetailHurst,Is.EqualTo(Moon.DetailHurst));
            Assert.That(moon.DetailSeed,Is.EqualTo(Moon.DetailSeed));
            Assert.That(moon.RegolithWavelengthMeters,Is.EqualTo(Moon.RegolithWavelengthMeters));
            Assert.That(moon.RegolithAmplitudeMeters,Is.EqualTo(Moon.RegolithAmplitudeMeters));
            Assert.That(moon.RegolithHurst,Is.EqualTo(Moon.RegolithHurst));
            Assert.That(moon.RegolithSeed,Is.EqualTo(Moon.RegolithSeed));
        }

        [Test]
        public void SolarSystemMoonUsesTheSharedColorAndCraters(){
            //色のゆらぎのシードと生成クレーターの場は、EarthToMoon・Moon と同じ共通の値(2026-11-12 の設計「月のクレーターを VG の共通部品にする」)
            Assert.That(SolarSurfaceCatalog.TryGetForBake(SolarBody.Moon,out SolarSurfaceDefinition moon),Is.True);
            Assert.That(SolarSurfaceProperties.ColorSeed(moon),Is.EqualTo(Moon.ColorSeed));
            var field=SolarSurfaceController.CreateCraterField(moon);
            Assert.That(field,Is.Not.Null);
            Assert.That(field.Settings.Seed,Is.EqualTo(Moon.Craters.Seed));
            Assert.That(field.Settings.Levels,Is.EqualTo(Moon.Craters.Levels));
            Assert.That(field.Settings.SmallestDiameterMeters,Is.EqualTo(Moon.Craters.SmallestDiameterMeters));
            Assert.That(field.Settings.EquilibriumLimitMeters,Is.EqualTo(Moon.Craters.EquilibriumLimitMeters));
            Assert.That(Omni.EarthToMoon.EarthToMoonMoonFrame.MoonCraterSettings.Seed,Is.EqualTo(Moon.Craters.Seed));
            Assert.That(Omni.Moon.MoonDefinition.CraterSettings.Seed,Is.EqualTo(Moon.Craters.Seed));
            //月以外の天体にはクレーターを生成しない(値を決めていない)
            Assert.That(SolarSurfaceCatalog.TryGetForBake(SolarBody.Mercury,out SolarSurfaceDefinition mercury),Is.True);
            Assert.That(SolarSurfaceController.CreateCraterField(mercury),Is.Null);
        }

        [Test]
        public void CosmicScaleMoonUsesTheSharedMoonProfile(){
            Assert.That(CosmicMoonTerrain.DetailAmplitudeMeters,Is.EqualTo(Moon.DetailAmplitudeMeters));
            Assert.That(CosmicMoonTerrain.DetailHurst,Is.EqualTo(Moon.DetailHurst));
            Assert.That(CosmicMoonTerrain.RegolithWavelengthMeters,Is.EqualTo(Moon.RegolithWavelengthMeters));
            Assert.That(CosmicMoonTerrain.RegolithAmplitudeMeters,Is.EqualTo(Moon.RegolithAmplitudeMeters));
            Assert.That(CosmicMoonTerrain.RegolithHurst,Is.EqualTo(Moon.RegolithHurst));
        }

        [Test]
        public void DifferentBodiesNeverShareASeed(){
            var detail=new Dictionary<uint,string>();var regolith=new Dictionary<uint,string>();
            // 高さが 0 の層(足さない層)はシードを使わないので比べない。
            void Add(string body,double detailAmplitude,uint detailSeed,double regolithAmplitude,uint regolithSeed){
                if(detailAmplitude>0){
                    if(detail.TryGetValue(detailSeed,out string other)&&other!=body){Assert.Fail("細部のシード "+detailSeed+" が "+other+" と "+body+" で重なっています。");}
                    detail[detailSeed]=body;
                }
                if(regolithAmplitude>0){
                    if(regolith.TryGetValue(regolithSeed,out string other)&&other!=body){Assert.Fail("砂のシード "+regolithSeed+" が "+other+" と "+body+" で重なっています。");}
                    regolith[regolithSeed]=body;
                }
            }
            foreach(BodySurfaceProfile profile in BodySurfaceProfiles.All){
                Add(profile.BodyId,profile.DetailAmplitudeMeters,profile.DetailSeed,profile.RegolithAmplitudeMeters,profile.RegolithSeed);
            }
            foreach(SolarSurfaceDefinition definition in SolarSurfaceCatalog.All.Concat(SolarSurfaceCatalog.Pending)){
                Add(definition.Body.ToString(),definition.DetailAmplitudeMeters,definition.DetailSeed,definition.RegolithAmplitudeMeters,definition.RegolithSeed);
            }
            Assert.That(detail.Count,Is.GreaterThan(3),"比べた天体の数(月・水星・火星・推定地形)");
            var rocks=BodySurfaceProfiles.All.Where(p=>p.Rocks!=null).Select(p=>p.Rocks.Seed).ToList();
            Assert.That(rocks.Distinct().Count(),Is.EqualTo(rocks.Count),"岩のシードも天体ごとに違う");
        }

        [Test]
        public void ProfilesAreLookedUpByBodyId(){
            Assert.That(BodySurfaceProfiles.TryGet("Moon",out BodySurfaceProfile moon),Is.True);
            Assert.That(moon,Is.SameAs(BodySurfaceProfiles.Moon));
            Assert.That(BodySurfaceProfiles.TryGet("moon",out _),Is.False);
            Assert.That(BodySurfaceProfiles.All.Select(p=>p.BodyId).Distinct().Count(),Is.EqualTo(BodySurfaceProfiles.All.Count));
        }
    }
}
