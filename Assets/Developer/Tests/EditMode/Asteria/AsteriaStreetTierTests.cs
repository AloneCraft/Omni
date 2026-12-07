using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.VirtualObject;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 夜の通りの段（画素による選択・ヒステリシス）と層（参照の数・支え）の契約（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「E4 の設計」の 1・2・8）。
    /// 層の登録先は偽物（BRG を使わない）で、層のメッシュは空（項目なし）にして段の切り替えだけを確かめる。
    /// </summary>
    public sealed class AsteriaStreetTierTests{
        /// <summary>登録と解除を記録する偽の登録先。</summary>
        private sealed class FakeHost:IAsteriaStreetLayerHost{
            public readonly List<string> Log=new();
            public readonly HashSet<AsteriaStreetLayer> Shown=new();
            public void ShowLayer(AsteriaStreetLayer layer){Assert.IsTrue(this.Shown.Add(layer),"二重の登録: "+layer);this.Log.Add("+"+layer);}
            public void HideLayer(AsteriaStreetLayer layer){Assert.IsTrue(this.Shown.Remove(layer),"登録していない層の解除: "+layer);this.Log.Add("-"+layer);}
        }

        /// <summary>層の作成の状態（メッシュの作成だけ。GameObject は作らない）。</summary>
        private sealed class BuildSource:IAsteriaStreetLayerSource{
            public readonly AsteriaStreetLayerBuild[] Builds;
            public BuildSource(AsteriaStreetLayerBuild[] builds){this.Builds=builds;}
            public bool IsLayerReady(AsteriaStreetLayer layer)=>this.Builds[(int)layer].Done;
            public void StepLayer(AsteriaStreetLayer layer,AsteriaStreetBudget budget)=>this.Builds[(int)layer].Step(budget);
            public int LayerTriangles(AsteriaStreetLayer layer)=>this.Builds[(int)layer].Triangles;
            public long LayerBytes(AsteriaStreetLayer layer)=>this.Builds[(int)layer].Bytes;
        }

        private sealed class Rig{
            public readonly FakeHost Host=new();
            public readonly AsteriaStreetLayers Layers;
            public readonly AsteriaStreetLayerBuild[] Builds;
            public readonly AsteriaStreetTier[] Tiers;
            public readonly VirtualObjectController Controller;
            public readonly AsteriaStreetBudget Budget=AsteriaStreetBudget.Unlimited();
            public Rig(bool tier0Only=false){
                this.Layers=new AsteriaStreetLayers(this.Host);
                int count=Enum.GetValues(typeof(AsteriaStreetLayer)).Length;
                this.Builds=new AsteriaStreetLayerBuild[count];
                for(int i=0;i<count;i++){this.Builds[i]=new AsteriaStreetLayerBuild((AsteriaStreetLayer)i,Array.Empty<AsteriaStreetItem>());}
                foreach(AsteriaStreetLayer l in AsteriaStreetLayout.TierLayers(0)){this.Builds[(int)l].Complete();}
                if(!tier0Only){foreach(AsteriaStreetLayerBuild b in this.Builds){b.Complete();}}
                this.Tiers=new AsteriaStreetTier[AsteriaStreetLayout.TierCount];
                var source=new BuildSource(this.Builds);
                for(int t=0;t<this.Tiers.Length;t++){this.Tiers[t]=new AsteriaStreetTier(t,this.Layers,source,()=>this.Budget);}
                this.Controller=new VirtualObjectController(new VirtualObjectSelector(AsteriaStreet.EnterPixels,AsteriaStreet.Hysteresis),this.Tiers);
            }
        }

        private const double Fov=70,Height=1080;

        /// <summary>画素 = 2,000 m を外接直方体までの距離で割った大きさ。視野角 70°・1,080 画素で、上がる・下がる距離が計画書の表（± 1 m）。</summary>
        [Test]
        public void ThresholdDistancesMatchThePlan(){
            double Distance(double pixels){
                double lo=1,hi=1e6;
                for(int i=0;i<200;i++){double mid=0.5*(lo+hi);if(AsteriaStreet.PixelsAt(mid,Fov,Height)>pixels){lo=mid;}else{hi=mid;}}
                return 0.5*(lo+hi);
            }
            Assert.That(Distance(1000*AsteriaStreet.Hysteresis),Is.EqualTo(1234).Within(1),"段 1 へ上がる");
            Assert.That(Distance(1000/AsteriaStreet.Hysteresis),Is.EqualTo(1928).Within(1),"段 1 から下がる");
            Assert.That(Distance(4000*AsteriaStreet.Hysteresis),Is.EqualTo(308).Within(1),"段 2 へ上がる");
            Assert.That(Distance(4000/AsteriaStreet.Hysteresis),Is.EqualTo(482).Within(1),"段 2 から下がる");
            Assert.AreEqual(double.MaxValue,AsteriaStreet.PixelsAt(0,Fov,Height),"内側（距離 0）は最も細かい段");
            var bounds=new UnityEngine.Bounds(UnityEngine.Vector3.zero,UnityEngine.Vector3.one*2);
            Assert.AreEqual(0,AsteriaStreet.DistanceToBounds(bounds,0.5,0.5,0.5));
            Assert.That(AsteriaStreet.DistanceToBounds(bounds,4,5,1),Is.EqualTo(5).Within(1e-9),"最も近い点まで");
        }

        /// <summary>上空 3 km から目の高さへ降りる合成の経路で、段は 0 → 1 → 2 と単調に 2 回替わり、逆の上昇も 2 回。段 2 の境の ±15% の揺らぎでは 0 回。</summary>
        [Test]
        public void DescentChangesTiersMonotonicallyAndBoundaryWobbleDoesNot(){
            var rig=new Rig();
            const double top=170;   // 外接直方体の上端（建物の高さの最大の目安）
            double Pixels(double eye)=>AsteriaStreet.PixelsAt(Math.Max(0,eye-top),Fov,Height);
            int last=-1,changes=0;
            for(int i=0;i<=3000;i++){
                double eye=3000-i*(3000-1.7)/3000;
                rig.Controller.Tick(Pixels(eye));
                int level=rig.Controller.Level;
                if(last>=0&&level!=last){Assert.That(level,Is.EqualTo(last+1),"降りる間は上がるだけ");changes++;}
                last=level;
            }
            Assert.AreEqual(2,changes,"0 → 1 → 2");
            Assert.AreEqual(2,rig.Controller.Level);
            changes=0;
            for(int i=0;i<=3000;i++){
                double eye=1.7+i*(3000-1.7)/3000;
                rig.Controller.Tick(Pixels(eye));
                if(rig.Controller.Level!=last){Assert.That(rig.Controller.Level,Is.EqualTo(last-1),"上る間は下がるだけ");changes++;}
                last=rig.Controller.Level;
            }
            Assert.AreEqual(2,changes,"2 → 1 → 0");
            // 段 2 の入口（4,000 画素）の ±15% を 20 往復: 段 2 にいても段 1 にいても替わらない
            rig.Controller.Tick(1e9);
            Assert.AreEqual(2,rig.Controller.Level);
            int before=rig.Controller.Transitions;
            for(int k=0;k<40;k++){rig.Controller.Tick(4000*(k%2==0?1.15:0.85));}
            Assert.AreEqual(before,rig.Controller.Transitions,"段 2 で境の ±15% の揺らぎは 0 回");
            rig.Controller.Tick(2000);
            Assert.AreEqual(1,rig.Controller.Level);
            before=rig.Controller.Transitions;
            for(int k=0;k<40;k++){rig.Controller.Tick(4000*(k%2==0?1.15:0.85));}
            Assert.AreEqual(before,rig.Controller.Transitions,"段 1 で境の ±15% の揺らぎは 0 回");
        }

        /// <summary>
        /// 段は積み増し: 0 → 1 → 2 → 1 → 2 → 0 と往復しても、共有の層（段 0 の床・箱・線）は 1 度だけ登録され外れない。段 1 の層は 1 → 0 のときだけ外れる。
        /// どの時点でも、登録している層の支えは登録されている。
        /// </summary>
        [Test]
        public void SharedLayersAreNeverReRegisteredAcrossTierChanges(){
            var rig=new Rig();
            foreach(double pixels in new[]{0.0,2000,1e9,2000,1e9,0}){
                rig.Controller.Tick(pixels);
                Assert.IsTrue(rig.Layers.SupportsHold(),"支えが欠けない（画素 "+pixels+"）");
            }
            Assert.AreEqual(0,rig.Controller.Level);
            int floorShows=rig.Host.Log.FindAll(e=>e=="+"+AsteriaStreetLayer.Floor).Count;
            Assert.AreEqual(1,floorShows,"床は 1 度だけ登録");
            CollectionAssert.DoesNotContain(rig.Host.Log,"-"+AsteriaStreetLayer.Floor,"床は外れない");
            Assert.AreEqual(1,rig.Host.Log.FindAll(e=>e=="+"+AsteriaStreetLayer.Facade).Count,"外装は 1 度だけ登録（1 → 2 → 1 → 2 で外れない）");
            Assert.AreEqual(1,rig.Host.Log.FindAll(e=>e=="-"+AsteriaStreetLayer.Facade).Count,"外装は段 0 へ下がるときだけ外れる");
            Assert.AreEqual(2,rig.Host.Log.FindAll(e=>e=="+"+AsteriaStreetLayer.Machines).Count,"段 2 の層は段 2 へ上がるたび");
            // 新しい段を登録してから古い段を外す: 1 → 2 の間、段 1 の層は解除されない
            int up=rig.Host.Log.IndexOf("+"+AsteriaStreetLayer.Catwalk);
            Assert.That(rig.Host.Log.GetRange(0,up).Contains("-"+AsteriaStreetLayer.Facade),Is.False,"段 2 へ上がる前に外装を外さない");
            CollectionAssert.AreEquivalent(new[]{AsteriaStreetLayer.Floor,AsteriaStreetLayer.Boxes,AsteriaStreetLayer.Lines},rig.Host.Shown,"段 0 では段 0 の層だけ");
        }

        /// <summary>最初の Tick は段 0（作ってある）を描き、上の段は作り終えてから上がる（準備待ちの間は下の段を描き続ける）。</summary>
        [Test]
        public void FirstTickDrawsTierZeroWhileUpperTiersArePrepared(){
            var rig=new Rig(tier0Only:true);
            // Rig は項目を入れていない: 段 0 の層だけ作り終えてあり、上の段の層は項目が空のまま未完了（tier0Only）。Prepare の Step を数回受けると作り終わる
            rig.Controller.Tick(1e9);
            Assert.AreEqual(0,rig.Controller.Level,"最初の Tick は段 0");
            Assert.IsTrue(rig.Tiers[0].IsShown);
            CollectionAssert.IsSupersetOf(rig.Host.Shown,new[]{AsteriaStreetLayer.Floor,AsteriaStreetLayer.Boxes,AsteriaStreetLayer.Lines});
            for(int i=0;i<20&&rig.Controller.Level<2;i++){rig.Controller.Tick(1e9);}
            Assert.AreEqual(2,rig.Controller.Level,"空の層は Prepare の数回で作り終わり、段 2 へ");
        }

        /// <summary>支える層が描かれていない層は登録しない（Fail Closed。例外で知らせ、参照の数は戻す）。</summary>
        [Test]
        public void LayerWithoutItsSupportIsNotRegistered(){
            var host=new FakeHost();
            var layers=new AsteriaStreetLayers(host);
            Assert.Throws<InvalidOperationException>(()=>layers.Acquire(AsteriaStreetLayer.Catwalk),"外装・箱が無いキャットウォーク");
            Assert.AreEqual(0,layers.References(AsteriaStreetLayer.Catwalk));
            Assert.IsEmpty(host.Shown);
            layers.Acquire(AsteriaStreetLayer.Floor);layers.Acquire(AsteriaStreetLayer.Boxes);
            Assert.Throws<InvalidOperationException>(()=>layers.Acquire(AsteriaStreetLayer.Catwalk),"外装が無い");
            layers.Acquire(AsteriaStreetLayer.Facade);layers.Acquire(AsteriaStreetLayer.Catwalk);
            Assert.IsTrue(layers.SupportsHold());
            Assert.Throws<InvalidOperationException>(()=>layers.Release(AsteriaStreetLayer.Rail),"登録していない層は外せない");
        }

    }
}
