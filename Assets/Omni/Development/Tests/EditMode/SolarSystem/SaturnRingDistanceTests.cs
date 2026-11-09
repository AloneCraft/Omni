using System;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEngine;

namespace Omni.SolarSystem.Tests
{
    /// <summary>SolarSystemの環の固定粒と、投影径による距離表現の保存則を検証する。</summary>
    public sealed class SaturnRingDistanceTests
    {
        [TestCase(30)][TestCase(60)][TestCase(120)]
        public void BudgetFallbackStopsSpinContinuouslyAndRestartsAtTheSamePose(int fps){
            SaturnRingAppearance.Reset();double slow=0,fast=0;int quality=0;
            try{
                for(int i=0;i<500;i++)quality=SaturnRingPresentation.BudgetQuality(quality,.05,ref slow,ref fast);
                Assert.That(quality,Is.EqualTo(4));
                for(int i=0;i<2000;i++)quality=SaturnRingPresentation.BudgetQuality(quality,.016,ref slow,ref fast);
                Assert.That(quality,Is.Zero);
                SaturnRingAppearance.AdvanceAt(0,0);var previous=SaturnRingAppearance.Rotation(981273,0);
                for(int i=1;i<=20*fps;i++){
                    if(i==5*fps)SaturnRingAppearance.QualityLevel=4;
                    SaturnRingAppearance.AdvanceAt((double)i/fps,1f/fps);var current=SaturnRingAppearance.Rotation(981273,SaturnRingAppearance.Seconds);
                    Assert.That(Quaternion.Angle(previous,current),Is.LessThan(6.1f/fps+.06f),"No spin pose jump at a quality transition");previous=current;
                }
                Assert.That(SaturnRingAppearance.SpinRate,Is.LessThan(.0001));Assert.That(SaturnRingAppearance.MotionRate,Is.EqualTo(.5).Within(.0001));
                double stopped=SaturnRingAppearance.Seconds;SaturnRingAppearance.QualityLevel=0;SaturnRingAppearance.AdvanceAt(20,0);
                Assert.That(SaturnRingAppearance.Seconds,Is.EqualTo(stopped).Within(1e-6));SaturnRingAppearance.AdvanceAt(22,2);
                Assert.That(SaturnRingAppearance.Seconds,Is.GreaterThan(stopped+.5));
            }finally{SaturnRingAppearance.Reset();}
        }
        [Test]
        public void FourRepresentationsConserveCoverageAndSpinIsReproducible()
        {
            for(int i=0;i<4000;i++){
                var w=SaturnRingAppearance.Weights(i*.02,i*.5,700);
                Assert.That(w.x+w.y+w.z+w.w,Is.EqualTo(1).Within(1e-6));
                Assert.That(Math.Min(Math.Min(w.x,w.y),Math.Min(w.z,w.w)),Is.GreaterThanOrEqualTo(0));
            }
            for(uint seed=1;seed<128;seed++){
                var q=SaturnRingAppearance.Rotation(seed,17.5);
                Assert.That(Quaternion.Angle(q,SaturnRingAppearance.Rotation(seed,17.5)),Is.LessThan(.01));
                Assert.That(Quaternion.Angle(q,SaturnRingAppearance.Rotation(seed,18.5)),Is.InRange(.95,6.05));
            }
            for(int shape=0;shape<8;shape++)Assert.That(Resources.Load<TextAsset>("SolarSystem/SaturnRingIcePage"+(shape==0?"":shape.ToString())),Is.Not.Null);
        }
        [Test]
        public void GeneratedVgIcePageRetainsIrregularRockShape()
        {
            var asset=Resources.Load<TextAsset>("SolarSystem/SaturnRingIcePage");
            Assert.That(asset,Is.Not.Null);
            var page=VirtualizedGeometry.VirtualGeometryPageCodec.Read(asset.bytes);
            double min=double.PositiveInfinity,max=0;
            foreach(var vertex in page.Vertices){double r=vertex.Position.magnitude;min=Math.Min(min,r);max=Math.Max(max,r);}
            Assert.That(max-min,Is.GreaterThan(.1),"Generated VG geometry must retain the ice rock's uneven silhouette.");
        }
        [TestCase(0, 0, 10, false)]
        [TestCase(11, 0, 10, false)]
        [TestCase(12, 0, 10, true)]
        [TestCase(0, 11, 10, false)]
        [TestCase(0, 12, 10, true)]
        [TestCase(0, 0, -0.5, false)]
        [TestCase(0, 0, -2, true)]
        public void ConeCullingKeepsParticlesTouchingTheView(double x,double y,double z,bool outside)
        {
            Assert.That(SolarSaturnRingRenderer.OutsideCameraCone(new Double3(x,y,z),1,
                Vector3.forward,Vector3.up,Vector3.right,1,1),Is.EqualTo(outside));
        }

        [Test]
        public void FixedGrainIsIndependentOfCameraAndTileEnumerationOrder()
        {
            var first = SaturnRingParticleField.GrainAt(6000001, -17, 1);
            for (long x = -32; x < 32; x++) { SaturnRingParticleField.GrainAt(x, 0, 0); }
            var again = SaturnRingParticleField.GrainAt(6000001, -17, 1);
            Assert.That(again.X, Is.EqualTo(first.X));
            Assert.That(again.Z, Is.EqualTo(first.Z));
            Assert.That(again.Radius, Is.EqualTo(first.Radius));
            Assert.That(again.Id, Is.EqualTo(first.Id));
            var periodic=SaturnRingParticleField.GrainAt(6000001+SaturnRingParticleField.PeriodTiles,-17,1);
            Assert.That(periodic.Seed,Is.EqualTo(first.Seed));Assert.That(periodic.Id,Is.Not.EqualTo(first.Id));
            Assert.That(periodic.X-first.X,Is.EqualTo(SaturnRingParticleField.PeriodMeters));
            Assert.That(SaturnRingParticleField.Tile(-0.01), Is.EqualTo(-1));
        }

        [Test]
        public void RepresentationWeightsConserveEnergyAndAreContinuousInBothDirections()
        {
            for (int i = 0; i <= 20000; i++)
            {
                double pixels = i * 0.002;
                var w = SaturnRingParticleField.Weights(pixels, 100);
                var next = SaturnRingParticleField.Weights(pixels + 0.000001, 100);
                Assert.That(w.x + w.y + w.z, Is.EqualTo(1).Within(0.000001));
                Assert.That(w.x, Is.InRange(0, 1)); Assert.That(w.y, Is.InRange(0, 1)); Assert.That(w.z, Is.InRange(0, 1));
                Assert.That(Math.Abs(next.x - w.x) + Math.Abs(next.y - w.y) + Math.Abs(next.z - w.z), Is.LessThan(0.00002));
            }
            Assert.That(SaturnRingParticleField.Weights(40, 0).x, Is.EqualTo(1));
            Assert.That(SaturnRingParticleField.Weights(4, 100).y, Is.EqualTo(1));
            Assert.That(SaturnRingParticleField.Weights(0, 100).z, Is.EqualTo(1));
            Assert.That(SaturnRingParticleField.Weights(40, 512).x, Is.EqualTo(1), "A finite CPU window must not force a resolved grain into the far sheet");
        }

        [Test]
        public void FarAtlasPreservesTheCrossSectionOfTheSameGrains()
        {
            double area = 0;
            for (int x = 0; x < SaturnRingParticleField.PeriodTiles; x++)
            for (int z = 0; z < SaturnRingParticleField.PeriodTiles; z++)
            for (int k = 0; k < SaturnRingParticleField.GrainsPerTile; k++)
            {
                var grain = SaturnRingParticleField.GrainAt(x, z, k);
                area += Math.PI * grain.Radius * grain.Radius*SaturnRingAppearance.AreaFactor(grain.Seed);
            }
            Assert.That(SaturnRingParticleField.MeanOpticalDepth, Is.EqualTo(area / Math.Pow(SaturnRingParticleField.PeriodMeters, 2)).Within(0.000001));
            var atlas = SaturnRingParticleField.BuildOpticalDepthAtlas(512);
            double sum = 0;
            foreach (var value in atlas) { sum += value; }
            Assert.That(sum / atlas.Length, Is.EqualTo(SaturnRingParticleField.MeanOpticalDepth).Within(0.003));
        }
    }
}
