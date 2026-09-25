using System;
using NUnit.Framework;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 歩行モード(P10)の上下の動き(接地、段差、落下、ジャンプ、月面の跳躍)を検証します。
    /// </summary>
    public sealed class EarthToMoon2WalkerTests{
        private const double Dt=1d/60;

        /// <summary>着地するまで進め、経過時間と最高点を返します。</summary>
        private static double Fly(ref double feet,ref double speed,ref bool grounded,double top,double gravity,out double peak){
            double time=0;peak=feet;
            for(int i=0;i<100000;i++){
                EarthToMoon2Walker.StepVertical(ref feet,ref speed,ref grounded,top,gravity,Dt);
                time+=Dt;
                if(feet>peak){peak=feet;}
                if(grounded){return time;}
            }
            Assert.Fail("着地しません。");
            return time;
        }

        [Test]
        public void StepVertical(){
            {
                //平らな面で接地したままなら動かない
                double feet=0,speed=0;bool grounded=true;
                EarthToMoon2Walker.StepVertical(ref feet,ref speed,ref grounded,0,EarthToMoon2Walker.EarthGravity,Dt);
                Assert.That(feet,Is.EqualTo(0));Assert.That(grounded,Is.True);
            }
            {
                //段差(0.4m)は接地したまま上がる
                double feet=0,speed=0;bool grounded=true;
                EarthToMoon2Walker.StepVertical(ref feet,ref speed,ref grounded,0.4,EarthToMoon2Walker.EarthGravity,Dt);
                Assert.That(feet,Is.EqualTo(0.4));Assert.That(grounded,Is.True);
            }
            {
                //上段テラス(17m)から下段(9m)へは重力で落ち、約1.28秒で着地する
                double feet=17,speed=0;bool grounded=true;
                double time=Fly(ref feet,ref speed,ref grounded,9,EarthToMoon2Walker.EarthGravity,out double _);
                Assert.That(feet,Is.EqualTo(9));Assert.That(speed,Is.EqualTo(0));
                Assert.That(time,Is.EqualTo(System.Math.Sqrt(2*8/EarthToMoon2Walker.EarthGravity)).Within(2*Dt));
            }
            {
                //地球のジャンプは最高約0.34mで約0.53秒後に着地する
                double feet=0,speed=EarthToMoon2Walker.JumpSpeed;bool grounded=false;
                double time=Fly(ref feet,ref speed,ref grounded,0,EarthToMoon2Walker.EarthGravity,out double peak);
                double g=EarthToMoon2Walker.EarthGravity,v=EarthToMoon2Walker.JumpSpeed;
                Assert.That(peak,Is.EqualTo(v*v/(2*g)).Within(0.03));
                Assert.That(time,Is.EqualTo(2*v/g).Within(2*Dt));
            }
            {
                //月面の跳躍は同じ初速でも地球より長く浮く(重力が約1/6)
                double feet=0,speed=EarthToMoon2Walker.MoonHopSpeed;bool grounded=false;
                double time=Fly(ref feet,ref speed,ref grounded,0,EarthToMoon2Walker.MoonGravity,out double _);
                Assert.That(time,Is.EqualTo(2*EarthToMoon2Walker.MoonHopSpeed/EarthToMoon2Walker.MoonGravity).Within(2*Dt));
                double earthFeet=0,earthSpeed=EarthToMoon2Walker.MoonHopSpeed;bool earthGrounded=false;
                double earthTime=Fly(ref earthFeet,ref earthSpeed,ref earthGrounded,0,EarthToMoon2Walker.EarthGravity,out double _);
                Assert.That(time,Is.GreaterThan(earthTime*5));
            }
        }

        /// <summary>
        /// 施設の上を乱歩で歩き、毎歩、足元が歩行面より下にならず、乗れない塊(塔・フィン・テザー)に入らず、目線が地形から1.7m以上あることを確かめます。
        /// 戻り値は歩数です。
        /// </summary>
        private static int RandomWalk(EarthToMoon2WalkSurface facility,double x,double z,int steps,int seed,bool moon){
            var random=new Random(seed);
            double feet=facility.TopAt(x,z),speed=0,heading=0;bool grounded=true;
            double gravity=EarthToMoon2Walker.EarthGravity;if(moon){gravity=EarthToMoon2Walker.MoonGravity;}
            for(int i=0;i<steps;i++){
                if(i%40==0){heading=random.NextDouble()*Math.PI*2;}
                double stride=EarthToMoon2Walker.WalkSpeed*Dt;if(random.Next(3)==0){stride=EarthToMoon2Walker.RunSpeed*Dt;}
                double cx=x+Math.Cos(heading)*stride,cz=z+Math.Sin(heading)*stride;
                bool jump=random.Next(90)==0;
                bool moved=EarthToMoon2Walker.StepFeet(facility.TopAt(x,z),facility.TopAt(cx,cz),false,ref feet,ref speed,ref grounded,gravity,Dt,jump,moon);
                if(moved){x=cx;z=cz;}else{heading+=Math.PI*(0.5+random.NextDouble());}
                double top=facility.TopAt(x,z);
                Assert.That(feet,Is.GreaterThanOrEqualTo(top-1e-9),$"seed={seed} step={i} ({x:F2},{z:F2})");
                Assert.That(top,Is.LessThan(EarthToMoon2WalkSurface.SolidHeightMeters),$"seed={seed} step={i} ({x:F2},{z:F2})");
                Assert.That(feet+EarthToMoon2Walker.EyeHeight,Is.GreaterThanOrEqualTo(EarthToMoon2Walker.EyeHeight));
            }
            return steps;
        }

        [Test]
        public void StepFeet(){
            {
                //一歩先が段差(0.5m)より高ければ動かず、海なら動かない
                double feet=0,speed=0;bool grounded=true;
                Assert.That(EarthToMoon2Walker.StepFeet(0,0.6,false,ref feet,ref speed,ref grounded,EarthToMoon2Walker.EarthGravity,Dt,false,false),Is.False);
                Assert.That(feet,Is.EqualTo(0));
                Assert.That(EarthToMoon2Walker.StepFeet(0,0,true,ref feet,ref speed,ref grounded,EarthToMoon2Walker.EarthGravity,Dt,false,false),Is.False);
            }
            {
                //月面では動いた一歩で小さく跳ね、止まっていれば跳ねない
                double feet=0,speed=0;bool grounded=true;
                EarthToMoon2Walker.StepFeet(0,0,false,ref feet,ref speed,ref grounded,EarthToMoon2Walker.MoonGravity,Dt,false,true);
                Assert.That(grounded,Is.False);
                Assert.That(feet,Is.GreaterThan(0));
            }
            {
                //歩行1万点(P10の受入): 地球の施設(乗降台、搭乗路の端、段状テラス、腕の橋脚の上、エプロン)と月面の到着施設から乱歩で歩き、
                //毎歩、足元が歩行面より下にならず、乗れない塊に入らず、目線が地形から1.7m以上ある
                var earth=EarthToMoon2WalkSurface.EarthAnchor();
                var moon=EarthToMoon2WalkSurface.MoonArrival();
                double a=22.5*Math.PI/180;
                int steps=0;
                steps+=RandomWalk(earth,EarthToMoon2RideModel.CabinOffset,-4,1500,1,false);
                steps+=RandomWalk(earth,EarthToMoon2RideModel.CabinOffset,-80,1500,2,false);
                steps+=RandomWalk(earth,300,0,1500,3,false);
                steps+=RandomWalk(earth,Math.Cos(a)*562,Math.Sin(a)*562,1500,4,false);
                steps+=RandomWalk(earth,0,-700,1500,5,false);
                steps+=RandomWalk(moon,EarthToMoon2RideModel.CabinOffset,-2,1500,6,true);
                steps+=RandomWalk(moon,10,10,1500,7,true);
                Assert.That(steps,Is.GreaterThanOrEqualTo(10000));
            }
        }
    }
}
