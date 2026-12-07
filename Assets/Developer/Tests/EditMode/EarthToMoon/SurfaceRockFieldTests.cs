using Omni.Moon;
using System;
using System.Collections.Generic;
using NUnit.Framework;

using global::VirtualGeometry.World;
namespace Omni.EarthToMoon.Tests{
    /// <summary>岩配置の再訪、球面境界、逐次探索、設定分離を月面以外の半径でも確認します。</summary>
    public sealed class SurfaceRockFieldTests{
        [Test]
        public void TryGet_RevisitAndReverseOrderPreserveIdentityAndSize(){
            var field=new SurfaceRockField(32,RockTestSettings.Rocks(987));
            var first=All(field);
            Assert.That(first.Count,Is.GreaterThan(300));
            var keys=new List<RockTileKey>(first.Keys);keys.Reverse();
            var regenerated=new SurfaceRockField(32,RockTestSettings.Rocks(987));
            foreach(var key in keys){
                Assert.That(regenerated.TryGet(key,out var rock),Is.True);
                Assert.That(rock,Is.EqualTo(first[key]));
                Assert.That(rock.Direction.Length,Is.EqualTo(1).Within(1e-14));
                Assert.That(rock.DiameterMeters,Is.InRange(0.04,0.8));
                Assert.That(rock.YawRadians,Is.InRange(0,2*Math.PI));
            }
        }

        [TestCase(0,1,0)]
        [TestCase(1,1,0)]
        [TestCase(-1,-1,0)]
        [TestCase(1,1,1)]
        [TestCase(-1,-1,-1)]
        [TestCase(0,0,1)]
        [TestCase(0,0,-1)]
        [TestCase(0,-1,0)]
        public void Query_AtFacesEdgesCornersPolesAndLongitudeSeamMatchesExhaustiveScan(double x,double y,double z){
            var field=new SurfaceRockField(32,RockTestSettings.Rocks(987));
            var direction=new PlanetDouble3(x,y,z).Normalized;
            const double distance=9;
            var expected=new HashSet<RockTileKey>();
            foreach(var rock in All(field).Values){
                if(((rock.Direction-direction)*field.RadiusMeters).Length<=distance){expected.Add(rock.Key);}
            }
            Assert.That(expected.Count,Is.GreaterThan(3),"背景だけの一致を合格にしない。");
            var actual=Collect(field.Query(direction,distance));
            Assert.That(actual.Keys,Is.EquivalentTo(expected));
        }

        [Test]
        public void Query_SmallerDisplayRangeIsAnIdenticalSubset(){
            var field=new SurfaceRockField(1737400,RockTestSettings.Rocks(20260911));
            var direction=new PlanetDouble3(1,1,1).Normalized;
            var wide=Collect(field.Query(direction,50));
            var narrow=Collect(field.Query(direction,25));
            Assert.That(narrow.Count,Is.GreaterThan(20));
            foreach(var item in narrow){Assert.That(wide[item.Key],Is.EqualTo(item.Value));}
            Assert.That(Collect(field.Query(direction,25)),Is.EquivalentTo(narrow));
        }

        [Test]
        public void Constructor_SnapshotsSettingsAndInvalidatesGenerationHash(){
            var original=new SurfaceRockField(32,RockTestSettings.Rocks(987));
            var before=All(original);
            // 分布の値は変えられない(BodyRockDistribution)。同じ値からは同じ岩、直径の上限を変えると識別子が変わる。
            Assert.That(All(new SurfaceRockField(32,RockTestSettings.Rocks(987))),Is.EquivalentTo(before));
            var larger=new Omni.Demos.Bodies.BodyRockDistribution(987,4,0.04,0.04,1.5);
            Assert.That(new SurfaceRockField(32,larger).GenerationHash,Is.Not.EqualTo(original.GenerationHash));
            Assert.That(new SurfaceRockField(32,RockTestSettings.Rocks(988)).GenerationHash,Is.Not.EqualTo(original.GenerationHash));
            Assert.That(new SurfaceRockField(64,RockTestSettings.Rocks(987)).GenerationHash,Is.Not.EqualTo(original.GenerationHash));
        }

        [Test]
        public void InvalidInputs_AreRejectedBeforeEnteringAnUpdateLoop(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceRockField(double.NaN,RockTestSettings.Rocks(1)));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceRockField(0,RockTestSettings.Rocks(1)));
            Assert.Throws<ArgumentNullException>(()=>new SurfaceRockField(32,null));
            // 1区画に2個以上の岩が要る密度は拒否する。
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceRockField(32,new Omni.Demos.Bodies.BodyRockDistribution(1,4,0.1,0.04,0.8)));
            var field=new SurfaceRockField(32,RockTestSettings.Rocks(1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>field.Query(default,10));
            Assert.Throws<ArgumentOutOfRangeException>(()=>field.Query(new PlanetDouble3(0,1,0),-1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>field.TryGet(new RockTileKey(6,field.Level,0,0),out _));
        }

        private static Dictionary<RockTileKey,SurfaceRockCandidate> All(SurfaceRockField field){
            var result=new Dictionary<RockTileKey,SurfaceRockCandidate>();
            int size=1<<field.Level;
            for(int face=0;face<6;face++){
                for(int y=0;y<size;y++){
                    for(int x=0;x<size;x++){
                        if(field.TryGet(new RockTileKey(face,field.Level,x,y),out var rock)){result.Add(rock.Key,rock);}
                    }
                }
            }
            return result;
        }

        private static Dictionary<RockTileKey,SurfaceRockCandidate> Collect(SurfaceRockQuery query){
            var result=new Dictionary<RockTileKey,SurfaceRockCandidate>();
            while(!query.IsComplete){
                int previous=query.VisitedNodes;
                if(query.Step(out var rock)){result.Add(rock.Key,rock);}
                Assert.That(query.VisitedNodes,Is.EqualTo(previous+1),"各Stepは1区画だけ処理する。");
                Assert.That(query.VisitedNodes,Is.LessThan(20000));
            }
            return result;
        }
    }

    /// <summary>岩のテストで使う分布(今の月の値。シードだけ変える)。</summary>
    internal static class RockTestSettings{
        internal static Omni.Demos.Bodies.BodyRockDistribution Rocks(int seed)=>new Omni.Demos.Bodies.BodyRockDistribution(seed,4,0.04,0.04,0.8);
    }
}
