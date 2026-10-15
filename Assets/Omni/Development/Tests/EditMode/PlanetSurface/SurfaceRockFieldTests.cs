using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>岩配置の再訪、球面境界、逐次探索、設定分離を月面以外の半径でも確認します。</summary>
    public sealed class SurfaceRockFieldTests{
        [Test]
        public void TryGet_RevisitAndReverseOrderPreserveIdentityAndSize(){
            var field=new SurfaceRockField(32,987,new SurfaceRockSettings());
            var first=All(field);
            Assert.That(first.Count,Is.GreaterThan(300));
            var keys=new List<SurfaceTileKey>(first.Keys);keys.Reverse();
            var regenerated=new SurfaceRockField(32,987,new SurfaceRockSettings());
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
            var field=new SurfaceRockField(32,987,new SurfaceRockSettings());
            var direction=new SurfaceVector(x,y,z).Normalized;
            const double distance=9;
            var expected=new HashSet<SurfaceTileKey>();
            foreach(var rock in All(field).Values){
                if(((rock.Direction-direction)*field.RadiusMeters).Length<=distance){expected.Add(rock.Key);}
            }
            Assert.That(expected.Count,Is.GreaterThan(3),"背景だけの一致を合格にしない。");
            var actual=Collect(field.Query(direction,distance));
            Assert.That(actual.Keys,Is.EquivalentTo(expected));
        }

        [Test]
        public void Query_SmallerDisplayRangeIsAnIdenticalSubset(){
            var field=new SurfaceRockField(1737400,20260911,new SurfaceRockSettings());
            var direction=new SurfaceVector(1,1,1).Normalized;
            var wide=Collect(field.Query(direction,50));
            var narrow=Collect(field.Query(direction,25));
            Assert.That(narrow.Count,Is.GreaterThan(20));
            foreach(var item in narrow){Assert.That(wide[item.Key],Is.EqualTo(item.Value));}
            Assert.That(Collect(field.Query(direction,25)),Is.EquivalentTo(narrow));
        }

        [Test]
        public void Constructor_SnapshotsSettingsAndInvalidatesGenerationHash(){
            var settings=new SurfaceRockSettings();
            var original=new SurfaceRockField(32,987,settings);
            var before=All(original);
            settings.MaximumDiameterMeters=1.5;
            Assert.That(All(original),Is.EquivalentTo(before));
            Assert.That(new SurfaceRockField(32,987,settings).GenerationHash,Is.Not.EqualTo(original.GenerationHash));
            Assert.That(new SurfaceRockField(32,988,new SurfaceRockSettings()).GenerationHash,Is.Not.EqualTo(original.GenerationHash));
            Assert.That(new SurfaceRockField(64,987,new SurfaceRockSettings()).GenerationHash,Is.Not.EqualTo(original.GenerationHash));
        }

        [Test]
        public void InvalidInputs_AreRejectedBeforeEnteringAnUpdateLoop(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceRockField(double.NaN,1,new SurfaceRockSettings()));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new SurfaceRockField(0,1,new SurfaceRockSettings()));
            Assert.Throws<ArgumentNullException>(()=>new SurfaceRockField(32,1,null));
            Assert.Throws<NotSupportedException>(()=>new SurfaceRockField(32,1,new SurfaceRockSettings{AlgorithmVersion=2}));
            var field=new SurfaceRockField(32,1,new SurfaceRockSettings());
            Assert.Throws<ArgumentOutOfRangeException>(()=>field.Query(default,10));
            Assert.Throws<ArgumentOutOfRangeException>(()=>field.Query(new SurfaceVector(0,1,0),-1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>field.TryGet(new SurfaceTileKey(6,field.Level,0,0),out _));
        }

        private static Dictionary<SurfaceTileKey,SurfaceRockCandidate> All(SurfaceRockField field){
            var result=new Dictionary<SurfaceTileKey,SurfaceRockCandidate>();
            int size=1<<field.Level;
            for(int face=0;face<6;face++){
                for(int y=0;y<size;y++){
                    for(int x=0;x<size;x++){
                        if(field.TryGet(new SurfaceTileKey(face,field.Level,x,y),out var rock)){result.Add(rock.Key,rock);}
                    }
                }
            }
            return result;
        }

        private static Dictionary<SurfaceTileKey,SurfaceRockCandidate> Collect(SurfaceRockQuery query){
            var result=new Dictionary<SurfaceTileKey,SurfaceRockCandidate>();
            while(!query.IsComplete){
                int previous=query.VisitedNodes;
                if(query.Step(out var rock)){result.Add(rock.Key,rock);}
                Assert.That(query.VisitedNodes,Is.EqualTo(previous+1),"各Stepは1区画だけ処理する。");
                Assert.That(query.VisitedNodes,Is.LessThan(20000));
            }
            return result;
        }
    }
}
