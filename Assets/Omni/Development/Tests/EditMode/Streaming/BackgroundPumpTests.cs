using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Unity;
using UnityEngine;

namespace Omni.Streaming.Tests{
    /// <summary>
    /// 背面タブのポンプ(<see cref="StreamingBehaviour.BackgroundPump"/>)の opt-in と二重 Tick の抑止。JS の Worker 側は WebGPU の実機(Tools/Invoke-StreamingInspectorBrowser.mjs --background)で確かめる。
    /// </summary>
    public sealed class BackgroundPumpTests{
        private GameObject owner;

        [TearDown]
        public void TearDown(){if(this.owner!=null){Object.DestroyImmediate(this.owner);this.owner=null;}}

        private StreamingBehaviour NewBehaviour(){
            this.owner=new GameObject("BackgroundPumpTests");
            return this.owner.AddComponent<StreamingBehaviour>();
        }

        [Test]
        public void IsOffByDefaultAndDoesNothingOutsideTheBrowser(){
            StreamingBehaviour behaviour=this.NewBehaviour();
            Assert.IsFalse(behaviour.BackgroundPump,"opt-in: the default is off");
            long before=WebBackgroundPump.Pumps;
            behaviour.BackgroundPump=true;
            Assert.IsTrue(behaviour.BackgroundPump);
            Assert.IsNull(GameObject.Find(WebBackgroundPump.ObjectName),"no pump object outside a WebGL player");
            behaviour.BackgroundPump=false;
            Assert.AreEqual(before,WebBackgroundPump.Pumps);
        }

        [Test]
        public void PumpFromBackgroundSkipsWhenUpdateJustRan(){
            var world=new TestWorld(4,64);world.Build();
            StreamingBehaviour behaviour=this.NewBehaviour();
            behaviour.Attach(world.Host,FrameBudget.Unlimited);
            MethodInfo update=typeof(StreamingBehaviour).GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic);
            Assert.IsNotNull(update);
            IInterestWriter interest=world.Host.CreateInterest();

            update.Invoke(behaviour,null);                       // 前面のフレーム(Update が Tick する)
            Wanting.Set(interest,world.Keys);
            behaviour.PumpFromBackground();                      // 直後: 二重に Tick しない
            Assert.AreEqual(0,world.Host.GetStats().RequestsStarted,"the pump must not tick right after an Update");

            Thread.Sleep(120);                                   // 隠れて Update が来ないまま時間がたつ
            behaviour.PumpFromBackground();
            Assert.Greater(world.Host.GetStats().RequestsStarted,0,"the pump ticks the host when no Update ran for a while");
            behaviour.Attach(null,FrameBudget.Unlimited);
        }
    }
}
