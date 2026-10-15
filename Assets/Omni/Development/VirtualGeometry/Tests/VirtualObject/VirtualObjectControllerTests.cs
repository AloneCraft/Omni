using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.VirtualObject.Tests{
    /// <summary>
    /// VirtualObjectController が、上がるときは準備できた表現だけ・新しい表現を先に出して古い表現を後で外す・失敗で今の表現を保つ、を守ることを確かめます。
    /// 表現の中身（メッシュ・BRG）には触れず、呼び出しの順序と段の遷移だけを見ます。
    /// </summary>
    public sealed class VirtualObjectControllerTests{
        private sealed class Fake:IVirtualRepresentation{
            private readonly string name;
            private readonly List<string> log;
            public bool Ready=true,Shown,FailShow;
            public int Prepared;
            public Fake(string name,List<string> log){this.name=name;this.log=log;}
            public bool IsReady=>this.Ready;
            public bool IsShown=>this.Shown;
            public void Prepare(){this.Prepared++;this.log.Add("prepare "+this.name);}
            public void Show(){
                if(this.FailShow){throw new InvalidOperationException("show failed "+this.name);}
                this.Shown=true;this.log.Add("show "+this.name);
            }
            public void Hide(){this.Shown=false;this.log.Add("hide "+this.name);}
            public int TriangleCount=>this.name.Length*100;
            public long ByteCount=>this.name.Length*1000L;
        }

        private static VirtualObjectSelector Selector()=>new(new[]{4.0,40.0,400.0},1.25);

        private static (VirtualObjectController controller,Fake[] levels,List<string> log) Make(){
            var log=new List<string>();
            var levels=new[]{new Fake("a",log),new Fake("bb",log),new Fake("ccc",log),new Fake("dddd",log)};
            return (new VirtualObjectController(Selector(),levels),levels,log);
        }

        [Test]
        public void FirstTickShowsTheIdealLevelWhenReady(){
            var (controller,levels,log)=Make();
            controller.Tick(50);
            Assert.That(controller.Level,Is.EqualTo(2));
            Assert.That(levels[2].Shown,Is.True);
            Assert.That(levels[0].Shown,Is.False);
            Assert.That(log,Is.EqualTo(new[]{"show ccc"}));
            Assert.That(controller.Transitions,Is.EqualTo(0),"最初に描き始めた Tick は遷移に数えない");
        }

        /// <summary>理想の段が準備できていなければ、準備できた中でいちばん高い段を描き、準備を進める。</summary>
        [Test]
        public void FirstTickFallsBackToTheHighestReadyLevel(){
            var (controller,levels,log)=Make();
            levels[3].Ready=false;
            controller.Tick(1000);
            Assert.That(controller.DesiredLevel,Is.EqualTo(3));
            Assert.That(controller.Level,Is.EqualTo(2));
            Assert.That(levels[3].Prepared,Is.EqualTo(1));
            Assert.That(log,Is.EqualTo(new[]{"prepare dddd","show ccc"}));
        }

        /// <summary>上がるときは新しい表現を先に出してから古い表現を外す（途中で何も描かれない瞬間を作らない）。</summary>
        [Test]
        public void ClimbShowsTheNewLevelBeforeHidingTheOld(){
            var (controller,levels,log)=Make();
            controller.Tick(2);
            log.Clear();
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(2));
            Assert.That(log,Is.EqualTo(new[]{"show ccc","hide a"}));
            Assert.That(controller.Transitions,Is.EqualTo(1));
        }

        /// <summary>準備できていない上の段へは上がらず、準備ができた時点で上がる。準備は待っている間だけ呼ぶ。</summary>
        [Test]
        public void KeepsTheCurrentLevelUntilTheDesiredOneIsReady(){
            var (controller,levels,log)=Make();
            controller.Tick(2);
            levels[1].Ready=false;
            log.Clear();
            for(int i=0;i<3;i++){controller.Tick(10);}
            Assert.That(controller.Level,Is.EqualTo(0),"1 の準備ができるまで 0 のまま");
            Assert.That(levels[1].Prepared,Is.EqualTo(3));
            Assert.That(levels[0].Shown,Is.True);
            levels[1].Ready=true;
            controller.Tick(10);
            Assert.That(controller.Level,Is.EqualTo(1));
            Assert.That(levels[1].Prepared,Is.EqualTo(3),"準備できた後は Prepare を呼ばない");
        }

        /// <summary>一気に近づいたときは、準備できた中でいちばん高い段へ上がる（途中の段を経由しなくてよい）。</summary>
        [Test]
        public void ClimbSkipsToTheHighestReadyLevel(){
            var (controller,levels,log)=Make();
            controller.Tick(2);
            levels[3].Ready=false;
            controller.Tick(2000);
            Assert.That(controller.Level,Is.EqualTo(2));
            Assert.That(levels[1].Shown,Is.False);
            Assert.That(levels[3].Prepared,Is.GreaterThan(0));
        }

        /// <summary>下がるときは、望まれた段より上の準備できた段のうち最も低いものへ。準備できていなければ今の段のまま。</summary>
        [Test]
        public void DescendWaitsForAReadyLowerLevel(){
            var (controller,levels,log)=Make();
            controller.Tick(1000);
            Assert.That(controller.Level,Is.EqualTo(3));
            levels[0].Ready=false;
            levels[1].Ready=false;
            controller.Tick(0.5);
            Assert.That(controller.DesiredLevel,Is.EqualTo(0));
            Assert.That(controller.Level,Is.EqualTo(2),"望まれた 0・1 は準備できていないので、準備できた 2 へ");
            Assert.That(levels[0].Prepared,Is.GreaterThan(0));
            levels[0].Ready=true;
            controller.Tick(0.5);
            Assert.That(controller.Level,Is.EqualTo(0));
            Assert.That(levels[2].Shown,Is.False);
        }

        /// <summary>Show が例外なら今の表現を描き続け（Fail Closed）、失敗を残す。次の Tick で直れば上がる。</summary>
        [Test]
        public void ShowFailureKeepsTheCurrentRepresentation(){
            var (controller,levels,log)=Make();
            controller.Tick(2);
            levels[1].FailShow=true;
            controller.Tick(10);
            Assert.That(controller.Level,Is.EqualTo(0));
            Assert.That(levels[0].Shown,Is.True);
            Assert.That(controller.LastFailure,Is.Not.Null);
            levels[1].FailShow=false;
            controller.Tick(10);
            Assert.That(controller.Level,Is.EqualTo(1));
            Assert.That(controller.LastFailure,Is.Null);
            Assert.That(levels[0].Shown,Is.False);
        }

        /// <summary>境の近くで大きさが揺れても、段の遷移は 1 回だけ（ヒステリシス）。同じ表現を何度も出し入れしない。</summary>
        [Test]
        public void OscillationAroundABoundaryTransitionsOnce(){
            var (controller,levels,log)=Make();
            controller.Tick(40);
            for(int i=0;i<1000;i++){controller.Tick(40*(1+0.1*Math.Sin(i*0.7)));}
            Assert.That(controller.Transitions,Is.LessThanOrEqualTo(1));
            int shown=0;
            foreach(Fake f in levels){if(f.Shown){shown++;}}
            Assert.That(shown,Is.EqualTo(1),"いつでも描かれている表現は 1 つだけ");
        }

        /// <summary>null の段は「何も描かない」で、準備不要。</summary>
        [Test]
        public void NullLevelMeansNothingIsDrawn(){
            var log=new List<string>();
            var detail=new Fake("dd",log);
            var controller=new VirtualObjectController(new VirtualObjectSelector(new[]{10.0}),new IVirtualRepresentation[]{null,detail});
            controller.Tick(1);
            Assert.That(controller.Level,Is.EqualTo(0));
            Assert.That(controller.ShownTriangleCount,Is.EqualTo(0));
            detail.Ready=false;
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(0),"detail の準備待ちの間は何も描かない段のまま");
            detail.Ready=true;
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(1));
            Assert.That(controller.ShownTriangleCount,Is.EqualTo(200));
            controller.Tick(1);
            Assert.That(controller.Level,Is.EqualTo(0));
            Assert.That(detail.Shown,Is.False);
        }

        [Test]
        public void ReleaseAllHidesEverythingAndRestarts(){
            var (controller,levels,log)=Make();
            controller.Tick(100);
            controller.ReleaseAll();
            foreach(Fake f in levels){Assert.That(f.Shown,Is.False);}
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(2));
            Assert.That(levels[2].Shown,Is.True);
        }

        /// <summary>何も描いていない間（最初の Tick の前、ReleaseAll の後）は、段 0 の表現が三角形を持っていても 0。</summary>
        [Test]
        public void ShownTriangleCountIsZeroWhileNothingIsDrawn(){
            var (controller,levels,log)=Make();
            Assert.That(controller.ShownTriangleCount,Is.EqualTo(0),"Tick の前");
            controller.Tick(2);
            Assert.That(controller.ShownTriangleCount,Is.EqualTo(100),"段 0 を描いている");
            controller.ReleaseAll();
            Assert.That(controller.ShownTriangleCount,Is.EqualTo(0),"ReleaseAll の後");
        }

        [Test]
        public void ResidentBytesSumsAllRepresentations(){
            var (controller,levels,log)=Make();
            Assert.That(controller.ResidentBytes,Is.EqualTo(1000+2000+3000+4000));
        }

        [Test]
        public void ConstructorChecksTheLevelCount(){
            Assert.Throws<ArgumentException>(()=>new VirtualObjectController(Selector(),new IVirtualRepresentation[3]));
            Assert.Throws<ArgumentNullException>(()=>new VirtualObjectController(null,new IVirtualRepresentation[4]));
            Assert.Throws<ArgumentNullException>(()=>new VirtualObjectController(Selector(),null));
        }
    }
}
