using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace PcgWfc.Tests{
    public sealed class PcgHashTests{
        /// <summary>乱数の計算が変わると、すべての世界が変わる。変えるときは生成の版の運用と一緒に、この固定値を更新する。</summary>
        [Test]
        public void HashValuesArePinned(){
            Assert.That(PcgHash.Mix(0),Is.EqualTo(0xE220A8397B1DCDAFUL));
            Assert.That(PcgHash.Hash(1,2,3),Is.EqualTo(PcgHash.Combine(PcgHash.Combine(PcgHash.Mix(1),2),3)));
        }

        [Test]
        public void BelowStaysInRange(){
            for(ulong i=0;i<10000;i++){int v=PcgHash.Below(PcgHash.Mix(i),7);Assert.That(v,Is.InRange(0,6));}
        }

        [Test]
        public void QuantizeRejectsNonFinite(){
            Assert.That(PcgQuantize.TryQuantize(float.NaN,1,out _),Is.False);
            Assert.That(PcgQuantize.TryQuantize(float.PositiveInfinity,1,out _),Is.False);
            Assert.That(PcgQuantize.TryQuantize(0.35f,0.01f,out int q),Is.True);
            Assert.That(q,Is.EqualTo(34).Or.EqualTo(35));
        }
    }

    public sealed class GridLayoutTests{
        [Test]
        public void NeighborBoundsShareTheSameEdge(){
            var layout=new GridLayout2D(64);
            for(int level=0;level<6;level++){
                for(long x=-5;x<5;x++){
                    RegionBounds a=layout.Bounds(layout.Region(level,x,0)),b=layout.Bounds(layout.Region(level,x+1,0));
                    Assert.That(a.Max.x,Is.EqualTo(b.Min.x));
                }
            }
        }

        [Test]
        public void ParentAndChildrenRoundTrip(){
            var layout=new GridLayout2D(10);
            RegionId parent=layout.Region(3,-3,5);
            for(int i=0;i<4;i++){Assert.That(layout.Parent(layout.Child(parent,i)),Is.EqualTo(parent));}
            Assert.That(layout.RegionSize(3),Is.EqualTo(1.25));
        }
    }

    public sealed class PcgGeneratorTests{
        private static PcgGraph Graph(double spacing=2,double minDistance=3,int finest=2,bool extra=false){
            var nodes=new List<PcgNode>{
                new ScatterNode(1,spacing,minDistance),
                new FieldFilterNode<ValueNoiseField>(2,new ValueNoiseField(77,20),0.01f,30,PcgCompare.AtLeast),
            };
            if(extra){nodes.Add(new RandomizeNode(9,2,3,false));}
            nodes.Add(new LevelFilterNode(3,finest));
            nodes.Add(new RandomizeNode(4,0.5f,1.5f));
            nodes.Add(new SpawnNode(5,new[]{10,20,30},new[]{5,3,2}));
            return new PcgGraph(nodes.ToArray());
        }

        private static List<PcgInstance> Region(PcgGenerator generator,in GridLayout2D layout,in GenerationKey key,int level,long x,long z,out RegionBounds bounds){
            RegionId id=layout.Region(level,x,z);
            bounds=layout.Bounds(in id);
            generator.Begin(in key,in id,in bounds);
            // Worker では Job の完了を次の Step で確かめるので、終わるまで呼び続ける。
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(generator.Step()==PcgStatus.Pending){Assert.That(timer.Elapsed.TotalSeconds,Is.LessThan(30),"生成が終わらない");}
            Assert.That(generator.Status,Is.EqualTo(PcgStatus.Ready),generator.FailureReason);
            return generator.Instances.ToArray().ToList();
        }

        private static Dictionary<ulong,double3> WorldPoints(PcgGraph graph,PcgExecutionMode mode,GenerationKey key,int level,long x0,long z0,long count,bool reverse=false){
            var layout=new GridLayout2D(64);
            var result=new Dictionary<ulong,double3>();
            using var generator=new PcgGenerator(graph,mode,16);
            var order=new List<(long,long)>();
            for(long z=z0;z<z0+count;z++){for(long x=x0;x<x0+count;x++){order.Add((x,z));}}
            if(reverse){order.Reverse();}
            foreach(var (x,z) in order){
                foreach(PcgInstance instance in Region(generator,in layout,in key,level,x,z,out RegionBounds bounds)){
                    Assert.That(result.ContainsKey(instance.StableId),Is.False,"同じ点が 2 つの区画から出た");
                    result.Add(instance.StableId,bounds.Min+(double3)instance.LocalPosition);
                }
            }
            return result;
        }

        [Test]
        public void SameKeyGivesSameResultInAnyOrderAndMode(){
            var key=new GenerationKey(1,42);
            var a=WorldPoints(Graph(),PcgExecutionMode.Inline,key,1,-1,-1,3);
            var b=WorldPoints(Graph(),PcgExecutionMode.Inline,key,1,-1,-1,3,reverse:true);
            var c=WorldPoints(Graph(),PcgExecutionMode.Worker,key,1,-1,-1,3);
            Assert.That(a.Count,Is.GreaterThan(50));
            Assert.That(b.Keys.OrderBy(k=>k),Is.EqualTo(a.Keys.OrderBy(k=>k)));
            Assert.That(c.Keys.OrderBy(k=>k),Is.EqualTo(a.Keys.OrderBy(k=>k)));
            foreach(var pair in a){Assert.That(math.distance(b[pair.Key],pair.Value),Is.LessThan(1e-3));}
        }

        [Test]
        public void RegionsTileTheSameAsOneLargeArea(){
            // 2×2 の区画(段 1、辺 32)と、同じ範囲(64×64)を 1 回で埋めた結果が一致する: 境目で重なりも抜けも無い。
            var key=new GenerationKey(1,7);
            PcgInstance[] whole=PcgSimple.Generate(Graph(),new double3(0,0,0),new double3(64,0,64),7);
            var wholeIds=new HashSet<ulong>(whole.Select(i=>i.StableId));
            // 1 回で埋める使い方は、すべての段の点を使う。区画の側も間引きが効かないよう、finest=1 のグラフを段 1 で流して比べる。
            var regionsAll=WorldPoints(Graph(finest:1),PcgExecutionMode.Inline,key,1,0,0,2);
            Assert.That(new HashSet<ulong>(regionsAll.Keys).SetEquals(wholeIds),Is.True,"区画に分けても、1 回で埋めても同じ点の集まり");
        }

        [Test]
        public void MinDistanceHoldsAcrossRegionBorders(){
            var key=new GenerationKey(1,3);
            var points=WorldPoints(Graph(spacing:1,minDistance:2.5,finest:1),PcgExecutionMode.Inline,key,1,0,0,2).Values.ToArray();
            Assert.That(points.Length,Is.GreaterThan(30));
            for(int i=0;i<points.Length;i++){
                for(int j=i+1;j<points.Length;j++){
                    double dx=points[i].x-points[j].x,dz=points[i].z-points[j].z;
                    Assert.That(math.sqrt(dx*dx+dz*dz),Is.GreaterThanOrEqualTo(2.5-1e-3));
                }
            }
        }

        [Test]
        public void CoarseLevelKeepsASubsetOfFinerLevel(){
            // 段 0 の区画 1 つ(辺 64)と、段 1 の区画 4 つ(同じ範囲)。finest=1 なので段 1 はすべて、段 0 は順位の高い 1/4。
            var key=new GenerationKey(1,11);
            var coarse=WorldPoints(Graph(finest:1),PcgExecutionMode.Inline,key,0,0,0,1);
            var fine=WorldPoints(Graph(finest:1),PcgExecutionMode.Inline,key,1,0,0,2);
            Assert.That(coarse.Count,Is.GreaterThan(0));
            Assert.That(coarse.Count,Is.LessThan(fine.Count));
            foreach(ulong id in coarse.Keys){Assert.That(fine.ContainsKey(id),Is.True,"粗い段の点が細かい段で消えた");}
        }

        [Test]
        public void AddingANodeDoesNotChangeOtherNodesRandomness(){
            var key=new GenerationKey(1,5);
            PcgInstance[] a=PcgSimple.Generate(Graph(),new double3(0,0,0),new double3(40,0,40),5);
            PcgInstance[] b=PcgSimple.Generate(Graph(extra:true),new double3(0,0,0),new double3(40,0,40),5);
            Assert.That(b.Length,Is.EqualTo(a.Length));
            for(int i=0;i<a.Length;i++){
                Assert.That(b[i].StableId,Is.EqualTo(a[i].StableId));
                Assert.That(b[i].Prototype,Is.EqualTo(a[i].Prototype),"置く部品の選択が、別の部品の追加で変わった");
                Assert.That(b[i].Scale,Is.EqualTo(a[i].Scale),"部品 4 の大きさが、別の部品の追加で変わった");
            }
        }

        [Test]
        public void DuplicateNodeIdIsRejected(){
            Assert.Throws<ArgumentException>(()=>new PcgGraph(new ScatterNode(1,1),new SpawnNode(1,new[]{0})));
        }

        [Test]
        public void VersionChangesTheWorld(){
            PcgInstance[] a=PcgSimple.Generate(Graph(),new double3(0),new double3(40,0,40),5,version:1);
            PcgInstance[] b=PcgSimple.Generate(Graph(),new double3(0),new double3(40,0,40),5,version:1);
            PcgInstance[] c=PcgSimple.Generate(Graph(),new double3(0),new double3(40,0,40),5,version:2);
            Assert.That(b.Select(i=>i.StableId),Is.EqualTo(a.Select(i=>i.StableId)));
            Assert.That(c.Select(i=>i.StableId).Intersect(a.Select(i=>i.StableId)),Is.Empty);
        }

        private struct NaNField:IScalarField{public float Sample(double3 world)=>float.NaN;}

        [Test]
        public void NonFiniteFieldFailsInsteadOfHiding(){
            var graph=new PcgGraph(new ScatterNode(1,2),new FieldFilterNode<NaNField>(2,default,1,0,PcgCompare.AtLeast));
            using var generator=new PcgGenerator(graph,PcgExecutionMode.Inline);
            generator.Begin(new GenerationKey(1,1),new RegionId(0,0,0,0,0),new RegionBounds(new double3(0),new double3(20,0,20)));
            Assert.That(generator.Step(),Is.EqualTo(PcgStatus.Failed));
            Assert.That(generator.FailureReason,Does.Contain("有限でない"));
        }

        [Test]
        public void ExclusionCircleRemovesPoints(){
            var graph=new PcgGraph(new ScatterNode(1,1),new FieldFilterNode<CircleMaskField>(2,new CircleMaskField(new double2(20,20),8),1,1,PcgCompare.Below),new SpawnNode(3,new[]{0}));
            PcgInstance[] result=PcgSimple.Generate(graph,new double3(0),new double3(40,0,40),9);
            Assert.That(result.Length,Is.GreaterThan(1000));
            foreach(PcgInstance i in result){
                double dx=i.LocalPosition.x-20,dz=i.LocalPosition.z-20;
                Assert.That(dx*dx+dz*dz,Is.GreaterThanOrEqualTo(64-1e-3));
            }
        }

        [Test]
        public void StepWithZeroBudgetResumes(){
            using var generator=new PcgGenerator(Graph(),PcgExecutionMode.Inline);
            // 比べる相手(一番簡単な使い方)と同じく、すべての段の点を使う区画にする。
            generator.Begin(new GenerationKey(1,1),new RegionId(PcgSimple.SpaceId,PcgContext.AllLevels,0,0,0),new RegionBounds(new double3(0),new double3(30,0,30)));
            int steps=0;
            while(generator.Step(0)==PcgStatus.Pending){steps++;Assert.That(steps,Is.LessThan(100));}
            Assert.That(generator.Status,Is.EqualTo(PcgStatus.Ready));
            PcgInstance[] expected=PcgSimple.Generate(Graph(),new double3(0),new double3(30,0,30),1);
            Assert.That(generator.Instances.ToArray().Select(i=>i.StableId),Is.EqualTo(expected.Select(i=>i.StableId)));
        }

        /// <summary>一番簡単な使い方の例(このまま 10 行ほどで使える)。</summary>
        [Test]
        public void SimplestUsage(){
            var graph=new PcgGraph(
                new ScatterNode(id:1,spacing:2,minDistance:3),
                new RandomizeNode(id:2,minScale:0.8f,maxScale:1.2f),
                new SpawnNode(id:3,prototypes:new[]{0,1}));
            PcgInstance[] trees=PcgSimple.Generate(graph,min:new double3(0,0,0),max:new double3(100,0,100),seed:1234);
            Assert.That(trees.Length,Is.GreaterThan(100));
        }
    }

    public sealed class PcgIndependenceTests{
        [Serializable]private sealed class AsmDef{public string name;public string[] references;}

        private static readonly string[] Allowed={"Unity.Mathematics","Unity.Collections","Unity.Burst"};

        [TestCase("Core/PcgWfc.Core.asmdef")]
        [TestCase("Pcg/PcgWfc.Pcg.asmdef")]
        [TestCase("Preview/PcgWfc.Preview.asmdef")]
        public void ProductAssembliesDoNotReferenceOmni(string relative){
            string path=Path.Combine(Application.dataPath,"Omni/Experimental/Core/PcgWfc",relative);
            Assert.That(File.Exists(path),Is.True,path);
            var asm=JsonUtility.FromJson<AsmDef>(File.ReadAllText(path));
            foreach(string reference in asm.references??Array.Empty<string>()){
                bool ok=reference.StartsWith("PcgWfc.",StringComparison.Ordinal)||Array.IndexOf(Allowed,reference)>=0;
                Assert.That(ok,Is.True,asm.name+" が製品の外を参照しています: "+reference);
            }
        }
    }
}
