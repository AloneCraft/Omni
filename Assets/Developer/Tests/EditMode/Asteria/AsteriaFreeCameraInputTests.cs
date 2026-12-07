using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using L=Omni.Logical;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 自由カメラのキー入力（AsteriaFreeCamera.ProcessInput。Update が今の機器で呼ぶのと同じ経路）を、Input System の試験用の機器の状態で確かめる:
    /// キー 3 で夜の通りの歩行へ入り、W で水平に歩き、上の入力は効かず、キー 1 で飛行へ戻る（上の入力が効き、高さに比例した速さに戻る）。
    /// 内部状態を書き換えず、キーの押下だけで操作する（AGENTS.md のユーザー操作の回帰）。カメラの位置は Logical の姿勢から読む。
    /// </summary>
    public sealed class AsteriaFreeCameraInputTests:InputTestFixture{
        private Keyboard keyboard;
        private Mouse mouse;
        private GameObject center;

        public override void Setup(){
            base.Setup();
            this.keyboard=InputSystem.AddDevice<Keyboard>();
            this.mouse=InputSystem.AddDevice<Mouse>();
        }

        public override void TearDown(){
            if(this.center!=null){UnityEngine.Object.DestroyImmediate(this.center);}
            this.center=null;
            base.TearDown();
        }

        /// <summary>カメラ（惑星の中心の子の視点）の位置を、通りの局所 (x, y, s) で読む。</summary>
        private static void EyeLocal(AsteriaStreetFrame frame,GameObject eye,GameObject center,out double x,out double y,out double s){
            Assert.IsTrue(AsteriaMath.TryGetWorldPosition(eye.transform,out L.Position3 e),"視点の位置が取れる");
            Assert.IsTrue(AsteriaMath.TryGetWorldPosition(center.transform,out L.Position3 c),"中心の位置が取れる");
            Assert.IsTrue(AsteriaMath.TryDifference(e,c,out double bx,out double by,out double bz),"差が取れる");
            frame.ToLocal(bx,by,bz,out x,out y,out s);
        }

        private void Tap(UnityEngine.InputSystem.Controls.KeyControl key,AsteriaFreeCamera free,double dt){
            this.Press(key);
            free.ProcessInput(this.keyboard,this.mouse,dt);
            this.Release(key);
        }

        /// <summary>惑星の中心の子に視点を置き、通りの範囲と「通りが置かれているか」の問い合わせを与えた自由カメラを作る。</summary>
        private AsteriaFreeCamera CreateFree(Func<bool> streetPresence,out AsteriaStreetFrame frame,out GameObject eye,out AsteriaFreeCameraModel model,out double ground){
            AsteriaWorld world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            frame=AsteriaWalkTests.RealFrame(world,out ground);
            this.center=new GameObject("AsteriaFreeCameraInputCenter");
            L.Transform centerPose=this.center.AddComponent<L.Transform>();
            centerPose.LocalPosition=AsteriaMath.Vector(0.0,0.0,0.0);
            centerPose.LocalRotation=L.Quaternion.Identity;
            centerPose.LocalScale=L.Vector3.One;
            eye=new GameObject("AsteriaFreeCameraInputEye");
            L.Transform eyePose=eye.AddComponent<L.Transform>();
            eyePose.LocalRotation=L.Quaternion.Identity;
            eyePose.LocalScale=L.Vector3.One;
            eye.transform.SetParent(this.center.transform,false);
            AsteriaFreeCamera free=this.center.AddComponent<AsteriaFreeCamera>();
            double g=ground;
            model=new AsteriaFreeCameraModel(world.PlanetRadius,AsteriaLayout.CentralCityRadius,(x,y,z)=>g,(x,y,z)=>0);
            free.ConfigureForTests(model,eyePose,AsteriaWalkArea.ForStreet(frame),streetPresence);
            return free;
        }

        /// <summary>
        /// 夜の通りが置かれていないとき（置いていない・片付けた）は、キー 3 で歩行に入らず（見えない障害物で止まらない）、理由を残す。通りを置けば入れる。
        /// 歩行中に通りが無くなれば、次の入力で飛行へ戻る。
        /// </summary>
        [Test]
        public void KeyThreeDoesNotWalkWithoutTheStreetAndWalkingEndsWhenItIsRemoved(){
            bool street=false;
            AsteriaFreeCamera free=this.CreateFree(()=>street,out AsteriaStreetFrame frame,out GameObject eye,out AsteriaFreeCameraModel model,out _);
            this.Tap(this.keyboard.digit3Key,free,1.0/60);
            Assert.That(free.Walking,Is.False,"通りが無いときは歩行に入らない");
            Assert.That(free.LastWalkRefusal,Is.Not.Null.And.Not.Empty,"入れなかった理由を残す");
            Assert.That(free.EnterWalk(0,0,0),Is.False,"API でも入らない（物語・walk:on と同じ経路）");

            street=true;
            this.Tap(this.keyboard.digit3Key,free,1.0/60);
            Assert.That(free.Walking,Is.True,"通りを置けば入れる");
            Assert.That(free.LastWalkRefusal,Is.Null,"入れたら理由は消える");

            street=false;
            this.Press(this.keyboard.wKey);
            free.ProcessInput(this.keyboard,this.mouse,1.0);
            this.Release(this.keyboard.wKey);
            Assert.That(free.Walking,Is.False,"通りが片付けられたら飛行へ戻る（見えない障害物で止めない）");
            Assert.That(free.LastWalkRefusal,Is.Not.Null.And.Not.Empty,"やめた理由を残す");
        }

        [Test]
        public void KeyThreeWalksAndKeyOneReturnsToFlight(){
            AsteriaWorld world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            AsteriaStreetFrame frame=AsteriaWalkTests.RealFrame(world,out double ground);
            this.center=new GameObject("AsteriaFreeCameraInputCenter");
            L.Transform centerPose=this.center.AddComponent<L.Transform>();
            centerPose.LocalPosition=AsteriaMath.Vector(0.0,0.0,0.0);
            centerPose.LocalRotation=L.Quaternion.Identity;
            centerPose.LocalScale=L.Vector3.One;
            var eye=new GameObject("AsteriaFreeCameraInputEye");
            L.Transform eyePose=eye.AddComponent<L.Transform>();
            eyePose.LocalRotation=L.Quaternion.Identity;
            eyePose.LocalScale=L.Vector3.One;
            eye.transform.SetParent(this.center.transform,false);
            var free=this.center.AddComponent<AsteriaFreeCamera>();
            var model=new AsteriaFreeCameraModel(world.PlanetRadius,AsteriaLayout.CentralCityRadius,(x,y,z)=>ground,(x,y,z)=>0);
            free.ConfigureForTests(model,eyePose,AsteriaWalkArea.ForStreet(frame),()=>true);   // 夜の通りが置かれている

            // 3: 通りの原点（s = 0、x = 0）の目の高さに北向きで立つ
            this.Tap(this.keyboard.digit3Key,free,1.0/60);
            Assert.That(free.Walking,Is.True,"キー 3 で歩行");
            EyeLocal(frame,eye,this.center,out double x0,out double y0,out double s0);
            Assert.That(x0,Is.EqualTo(0).Within(1e-3));Assert.That(s0,Is.EqualTo(0).Within(1e-3));
            Assert.That(y0,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-3),"目の高さは床 + 1.7 m");

            // W を 1 秒: 北へ 1.3 m（水平）
            this.Tap(this.keyboard.wKey,free,1.0);
            EyeLocal(frame,eye,this.center,out _,out double y1,out double s1);
            Assert.That(s1,Is.EqualTo(AsteriaWalkArea.WalkSpeed).Within(1e-3));
            Assert.That(y1,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-3));

            // E（上）は歩行では効かない
            this.Tap(this.keyboard.eKey,free,1.0);
            EyeLocal(frame,eye,this.center,out _,out double y2,out double s2);
            Assert.That(y2,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-3),"上の入力で浮かない");
            Assert.That(s2,Is.EqualTo(s1).Within(1e-6));

            // 1: 歩行をやめる（空中通路は Scene が無いので移れないが、歩行はやめる）
            this.Tap(this.keyboard.digit1Key,free,1.0/60);
            Assert.That(free.Walking,Is.False,"キー 1 で飛行へ戻る");

            // E（上）を 1 秒: 飛行の速さ（高さ × 0.8、最小 2 m/s）で昇る
            double before=model.HeightAboveGround;
            this.Tap(this.keyboard.eKey,free,1.0);
            EyeLocal(frame,eye,this.center,out _,out double y3,out _);
            Assert.That(model.HeightAboveGround-before,Is.EqualTo(model.Speed(before)).Within(1e-3),"飛行の速さで昇る");
            Assert.That(y3-y2,Is.GreaterThan(1.9),"視点も昇る");
        }
    }
}
