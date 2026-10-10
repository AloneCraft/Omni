using System;
using NUnit.Framework;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// ドラッグとフリックで前後する計算（<see cref="CosmicDragScrub"/>）の外から見える性質:
    /// タップとドラッグの区別、向きと量（横は左へ、縦は上へで先へ、画面の 0.6 で 1 段）、軸の固定、
    /// 速く払うと勢いの先の段で止まり（越えない）、止めてから離すと最寄りの段へ戻る、端で止まる。
    /// </summary>
    public sealed class CosmicDragScrubTests{
        private const float Width=1000f,Height=2000f;
        private const double MaxU=33;

        [Test]
        public void SmallMovementIsATapAndDoesNotMove(){
            var drag=new CosmicDragScrub();
            drag.Press(500,500,4,0);
            Assert.That(drag.Move(505,503,Width,Height,MaxU,0.05),Is.Null);
            Assert.That(drag.Release(4,MaxU,0.1),Is.True);
            Assert.That(drag.Active,Is.False);
        }

        [Test]
        public void LeftOrUpwardDragAdvancesOneStagePerSixTenthsOfTheScreen(){
            var horizontal=new CosmicDragScrub();
            horizontal.Press(900,500,4,0);
            Assert.That(horizontal.Move(900-0.6f*Width,500,Width,Height,MaxU,0.5),Is.EqualTo(5).Within(1e-6));
            var vertical=new CosmicDragScrub();
            vertical.Press(500,200,4,0);
            Assert.That(vertical.Move(500,200+0.6f*Height,Width,Height,MaxU,0.5),Is.EqualTo(5).Within(1e-6));
            var backward=new CosmicDragScrub();
            backward.Press(100,500,4,0);
            Assert.That(backward.Move(100+0.3f*Width,500,Width,Height,MaxU,0.5),Is.EqualTo(3.5).Within(1e-6));
        }

        [Test]
        public void FirstDominantAxisIsKept(){
            var drag=new CosmicDragScrub();
            drag.Press(500,500,4,0);
            drag.Move(440,505,Width,Height,MaxU,0.02);
            // 横に固定した後は、縦の動きで変わりません。
            double? u=drag.Move(440,1500,Width,Height,MaxU,0.04);
            Assert.That(u,Is.EqualTo(4+60/(0.6*Width)).Within(1e-6));
        }

        [Test]
        public void FastFlickCoastsToTheProjectedStageWithoutOvershoot(){
            var drag=new CosmicDragScrub();
            drag.Press(900,500,4,0);
            double u=4;
            // 0.1 秒で 0.24 画面（0.4 段）= 4 段/秒で払って、そのまま離します。
            for(int i=1;i<=6;i++){u=drag.Move(900-i*40f,500,Width,Height,MaxU,i/60.0).Value;}
            Assert.That(drag.Release(u,MaxU,6/60.0),Is.False);
            Assert.That(drag.Coasting,Is.True);
            double target=drag.Target;
            Assert.That(target,Is.EqualTo(Math.Round(u+4*CosmicDragScrub.CoastSeconds)).Within(1e-9));
            Assert.That(target,Is.GreaterThanOrEqualTo(5));
            double previous=u;
            for(int i=0;i<600&&drag.Coasting;i++){
                u=drag.Step(u,1/60.0);
                Assert.That(u,Is.GreaterThanOrEqualTo(previous-1e-9),"戻らない");
                Assert.That(u,Is.LessThanOrEqualTo(target+1e-9),"越えない");
                previous=u;
            }
            Assert.That(drag.Coasting,Is.False);
            Assert.That(u,Is.EqualTo(target));
        }

        [Test]
        public void ShortQuickFlickStillMovesOneStage(){
            // 段に止まっているところから短く払っても、払った向きの隣の段へ進みます。
            Assert.That(CosmicDragScrub.CoastTarget(4.0,1.0,MaxU),Is.EqualTo(5));
            Assert.That(CosmicDragScrub.CoastTarget(4.0,-1.0,MaxU),Is.EqualTo(3));
            // 少し先へ引いてから戻す向きに払うと、元の段へ戻ります。
            Assert.That(CosmicDragScrub.CoastTarget(4.1,-1.0,MaxU),Is.EqualTo(4));
        }

        [Test]
        public void HoldingStillBeforeReleaseReturnsToTheNearestStage(){
            var drag=new CosmicDragScrub();
            drag.Press(900,500,4,0);
            double u=drag.Move(900-0.2f*Width,500,Width,Height,MaxU,0.1).Value;
            // 指を止めて 0.3 秒待ってから離す（その間も毎フレーム同じ位置で動きを報告する）。
            for(int i=1;i<=18;i++){u=drag.Move(900-0.2f*Width,500,Width,Height,MaxU,0.1+i/60.0).Value;}
            drag.Release(u,MaxU,0.4);
            Assert.That(drag.Target,Is.EqualTo(Math.Round(u)));
        }

        [Test]
        public void FlicksStopAtTheEnds(){
            Assert.That(CosmicDragScrub.CoastTarget(0.2,-20,MaxU),Is.EqualTo(0));
            Assert.That(CosmicDragScrub.CoastTarget(MaxU-0.2,20,MaxU),Is.EqualTo(MaxU));
            Assert.That(CosmicDragScrub.CoastTarget(10,100,MaxU),Is.EqualTo(10+CosmicDragScrub.MaxCoastStages));
            var drag=new CosmicDragScrub();
            drag.Press(100,500,0.1,0);
            Assert.That(drag.Move(900,500,Width,Height,MaxU,0.05),Is.EqualTo(0));
        }
    }
}
