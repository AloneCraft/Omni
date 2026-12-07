using NUnit.Framework;
using VirtualizedGeometry;

namespace VirtualizedGeometry.Tests{
    /// <summary>全 asset を合わせた GPU geometry の上限。pool の大きさを残りで抑え、root にも足りなければ作らない。</summary>
    public sealed class VirtualGeometryGpuBudgetTests{
        [SetUp] public void SetUp(){VirtualGeometryGpuBudget.Reset();}
        [TearDown] public void TearDown(){VirtualGeometryGpuBudget.Reset();}

        [Test]
        public void Reserve_GrantsTheWantedAmountWhileThereIsRoom(){
            VirtualGeometryGpuBudget.LimitBytes=1000;
            Assert.That(VirtualGeometryGpuBudget.TryReserve(400,100,out long granted),Is.True);
            Assert.That(granted,Is.EqualTo(400));
            Assert.That(VirtualGeometryGpuBudget.ReservedBytes,Is.EqualTo(400));
        }

        [Test]
        public void Reserve_ShrinksToTheRemainderButNotBelowTheMinimum(){
            VirtualGeometryGpuBudget.LimitBytes=1000;
            VirtualGeometryGpuBudget.TryReserve(800,800,out long first);
            Assert.That(VirtualGeometryGpuBudget.TryReserve(500,100,out long second),Is.True);
            Assert.That(second,Is.EqualTo(200),"残り 200 だけ確保する");
            Assert.That(VirtualGeometryGpuBudget.TryReserve(500,100,out long third),Is.False,"残り 0 は minimum(100) に足りない");
            Assert.That(third,Is.EqualTo(0));
            Assert.That(VirtualGeometryGpuBudget.ReservedBytes,Is.EqualTo(first+second),"失敗した確保は記録に残らない");
        }

        [Test]
        public void Release_ReturnsTheBytesAndNeverGoesNegative(){
            VirtualGeometryGpuBudget.LimitBytes=1000;
            VirtualGeometryGpuBudget.TryReserve(600,600,out long granted);
            VirtualGeometryGpuBudget.Release(granted);
            Assert.That(VirtualGeometryGpuBudget.ReservedBytes,Is.EqualTo(0));
            VirtualGeometryGpuBudget.Release(100);
            Assert.That(VirtualGeometryGpuBudget.ReservedBytes,Is.EqualTo(0),"二重の解放で負にならない");
            Assert.That(VirtualGeometryGpuBudget.TryReserve(1000,1000,out _),Is.True,"解放した分は再び確保できる");
        }

        [Test]
        public void Reserve_RejectsInvalidArguments(){
            Assert.Throws<System.ArgumentOutOfRangeException>(()=>VirtualGeometryGpuBudget.TryReserve(100,200,out _));
            Assert.Throws<System.ArgumentOutOfRangeException>(()=>VirtualGeometryGpuBudget.TryReserve(-1,0,out _));
        }

        [Test]
        public void DefaultLimit_IsUsedUntilSet(){
            Assert.That(VirtualGeometryGpuBudget.LimitBytes,Is.EqualTo(VirtualGeometryGpuBudget.DefaultLimitBytes));
            VirtualGeometryGpuBudget.LimitBytes=5;
            Assert.That(VirtualGeometryGpuBudget.LimitBytes,Is.EqualTo(5));
            VirtualGeometryGpuBudget.Reset();
            Assert.That(VirtualGeometryGpuBudget.LimitBytes,Is.EqualTo(VirtualGeometryGpuBudget.DefaultLimitBytes));
        }
    }
}
