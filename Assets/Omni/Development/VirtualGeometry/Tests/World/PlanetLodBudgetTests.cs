using System;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetLodBudgetTests{
        private static PlanetLodBudgetSample Low()=>new PlanetLodBudgetSample(.5,.5,.5);
        [TestCase(0)] [TestCase(1)] [TestCase(2)]
        public void EachMeasuredBudgetCanRaiseTheThresholdWithoutChangingTheBase(int signal){
            var controller=new PlanetLodBudgetController();var sample=new PlanetLodBudgetSample(signal==0?2:.5,signal==1?2:.5,signal==2?2:.5);
            Assert.That(controller.Step(0,PlanetLodBudgetMode.Adaptive,.25,in sample),Is.GreaterThan(1));
            Assert.That(controller.Multiplier,Is.LessThanOrEqualTo(2));
        }
        // Inspector の「Everything」は -1 を書く。定義の外のビットを落とした値は Step が受け付ける(以前は毎フレーム例外になり、描画が止まった)。
        [Test]
        public void SerializedEverythingMeansAllSignalsAndNothingStaysEmpty(){
            Assert.That(PlanetLodBudgetController.FromSerialized((PlanetLodBudgetSignals)(-1)),Is.EqualTo(PlanetLodBudgetSignals.All));
            Assert.That(PlanetLodBudgetController.FromSerialized(PlanetLodBudgetSignals.Frame|(PlanetLodBudgetSignals)8),Is.EqualTo(PlanetLodBudgetSignals.Frame));
            Assert.That(PlanetLodBudgetController.FromSerialized(PlanetLodBudgetSignals.All),Is.EqualTo(PlanetLodBudgetSignals.All));
            Assert.That(PlanetLodBudgetController.FromSerialized(0),Is.EqualTo((PlanetLodBudgetSignals)0));
            var controller=new PlanetLodBudgetController();var low=Low();
            Assert.That(()=>controller.Step(0,PlanetLodBudgetMode.Adaptive,.1,in low,(PlanetLodBudgetSignals)(-1)),Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(controller.Step(1,PlanetLodBudgetMode.Adaptive,.1,in low,PlanetLodBudgetController.FromSerialized((PlanetLodBudgetSignals)(-1))),Is.EqualTo(1));
        }
        [Test]
        public void FixedModeResetsAnExistingBias(){
            var controller=new PlanetLodBudgetController();var high=new PlanetLodBudgetSample(4,4,4);
            controller.Step(0,PlanetLodBudgetMode.Adaptive,1,in high);
            Assert.That(controller.Step(1,PlanetLodBudgetMode.Fixed,1,in high),Is.EqualTo(1));
        }
        [Test]
        public void MissingSignalHoldsRecoveryButOtherOverloadStillWorks(){
            var controller=new PlanetLodBudgetController();var high=new PlanetLodBudgetSample(4,null,null);
            controller.Step(0,PlanetLodBudgetMode.Adaptive,1,in high);Assert.That(controller.Multiplier,Is.EqualTo(2));
            var incomplete=new PlanetLodBudgetSample(.1,null,.1);controller.Step(1,PlanetLodBudgetMode.Adaptive,10,in incomplete);
            Assert.That(controller.Multiplier,Is.EqualTo(2));
            controller.Step(2,PlanetLodBudgetMode.Adaptive,2,in incomplete,PlanetLodBudgetSignals.Frame|PlanetLodBudgetSignals.Pending);
            Assert.That(controller.Multiplier,Is.EqualTo(1.9).Within(1e-12));
        }
        [Test]
        public void RecoveryWaitsThenFallsOnlyFivePercentPerSecond(){
            var controller=new PlanetLodBudgetController();var high=new PlanetLodBudgetSample(4,4,4);var low=Low();
            controller.Step(0,PlanetLodBudgetMode.Adaptive,1,in high);
            controller.Step(1,PlanetLodBudgetMode.Adaptive,1,in low);Assert.That(controller.Multiplier,Is.EqualTo(2));
            controller.Step(2,PlanetLodBudgetMode.Adaptive,1,in low);Assert.That(controller.Multiplier,Is.EqualTo(1.9).Within(1e-12));
        }
        [Test]
        public void EquivalentElapsedTimeAtThirtyAndOneHundredTwentyFpsAgrees(){
            var low=Low();var high=new PlanetLodBudgetSample(1.5,1.1,.5);var a=new PlanetLodBudgetController();var b=new PlanetLodBudgetController();
            for(int i=0;i<30;i++){a.Step(i,PlanetLodBudgetMode.Adaptive,1.0/30,in high);}
            for(int i=0;i<120;i++){b.Step(i,PlanetLodBudgetMode.Adaptive,1.0/120,in high);}
            for(int i=0;i<120;i++){a.Step(30+i,PlanetLodBudgetMode.Adaptive,1.0/30,in low);}
            for(int i=0;i<480;i++){b.Step(120+i,PlanetLodBudgetMode.Adaptive,1.0/120,in low);}
            Assert.That(a.Multiplier,Is.EqualTo(b.Multiplier).Within(1e-11));
        }
        [Test]
        public void MultipleCamerasCannotChangeTheThresholdTwiceInOneFrame(){
            var controller=new PlanetLodBudgetController();var high=new PlanetLodBudgetSample(2,2,2);var low=Low();
            double first=controller.Step(5,PlanetLodBudgetMode.Adaptive,.1,in high);
            Assert.That(controller.Step(5,PlanetLodBudgetMode.Fixed,10,in low),Is.EqualTo(first));
            Assert.That(controller.Step(6,PlanetLodBudgetMode.Fixed,.1,in low),Is.EqualTo(1));
        }
        [Test]
        public void DeadBandBreaksTheRecoveryDwellAndBoundsAlwaysHold(){
            var controller=new PlanetLodBudgetController();var high=new PlanetLodBudgetSample(100,100,100);var low=Low();var band=new PlanetLodBudgetSample(.9,.9,.9);
            controller.Step(0,PlanetLodBudgetMode.Adaptive,1,in high);
            controller.Step(1,PlanetLodBudgetMode.Adaptive,.75,in low);controller.Step(2,PlanetLodBudgetMode.Adaptive,.5,in band);
            controller.Step(3,PlanetLodBudgetMode.Adaptive,.75,in low);Assert.That(controller.Multiplier,Is.EqualTo(2));
            controller.Step(4,PlanetLodBudgetMode.Adaptive,100,in low);Assert.That(controller.Multiplier,Is.EqualTo(1));
        }
        [Test]
        public void InvalidMeasurementsDoNotAdvanceTheController(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetLodBudgetSample(double.NaN,0,0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new PlanetLodBudgetSample(0,double.PositiveInfinity,0));
            var controller=new PlanetLodBudgetController();var low=Low();
            Assert.Throws<ArgumentOutOfRangeException>(()=>controller.Step(0,PlanetLodBudgetMode.Adaptive,-1,in low));
            Assert.That(controller.Step(0,PlanetLodBudgetMode.Adaptive,1,in low),Is.EqualTo(1));
        }
    }
}
