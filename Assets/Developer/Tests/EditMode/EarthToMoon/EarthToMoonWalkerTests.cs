using System;
using NUnit.Framework;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// 歩行モード(P10)の上下の動き(接地、段差、落下、ジャンプ、月面の跳躍)を検証します。
    /// </summary>
    public sealed class EarthToMoonWalkerTests{
        private const double Dt=1d/60;

        /// <summary>着地するまで進め、経過時間と最高点を返します。</summary>
        private static double Fly(ref double feet,ref double speed,ref bool grounded,double top,double gravity,out double peak){
            double time=0;peak=feet;
            for(int i=0;i<100000;i++){
                EarthToMoonWalker.StepVertical(ref feet,ref speed,ref grounded,top,gravity,Dt);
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
                EarthToMoonWalker.StepVertical(ref feet,ref speed,ref grounded,0,EarthToMoonWalker.EarthGravity,Dt);
                Assert.That(feet,Is.EqualTo(0));Assert.That(grounded,Is.True);
            }
            {
                //段差(0.4m)は接地したまま上がる
                double feet=0,speed=0;bool grounded=true;
                EarthToMoonWalker.StepVertical(ref feet,ref speed,ref grounded,0.4,EarthToMoonWalker.EarthGravity,Dt);
                Assert.That(feet,Is.EqualTo(0.4));Assert.That(grounded,Is.True);
            }
            {
                //上段テラス(17m)から下段(9m)へは重力で落ち、約1.28秒で着地する
                double feet=17,speed=0;bool grounded=true;
                double time=Fly(ref feet,ref speed,ref grounded,9,EarthToMoonWalker.EarthGravity,out double _);
                Assert.That(feet,Is.EqualTo(9));Assert.That(speed,Is.EqualTo(0));
                Assert.That(time,Is.EqualTo(System.Math.Sqrt(2*8/EarthToMoonWalker.EarthGravity)).Within(2*Dt));
            }
            {
                //地球のジャンプは最高約0.34mで約0.53秒後に着地する
                double feet=0,speed=EarthToMoonWalker.JumpSpeed;bool grounded=false;
                double time=Fly(ref feet,ref speed,ref grounded,0,EarthToMoonWalker.EarthGravity,out double peak);
                double g=EarthToMoonWalker.EarthGravity,v=EarthToMoonWalker.JumpSpeed;
                Assert.That(peak,Is.EqualTo(v*v/(2*g)).Within(0.03));
                Assert.That(time,Is.EqualTo(2*v/g).Within(2*Dt));
            }
            {
                //月面の跳躍は同じ初速でも地球より長く浮く(重力が約1/6)
                double feet=0,speed=EarthToMoonWalker.MoonHopSpeed;bool grounded=false;
                double time=Fly(ref feet,ref speed,ref grounded,0,EarthToMoonWalker.MoonGravity,out double _);
                Assert.That(time,Is.EqualTo(2*EarthToMoonWalker.MoonHopSpeed/EarthToMoonWalker.MoonGravity).Within(2*Dt));
                double earthFeet=0,earthSpeed=EarthToMoonWalker.MoonHopSpeed;bool earthGrounded=false;
                double earthTime=Fly(ref earthFeet,ref earthSpeed,ref earthGrounded,0,EarthToMoonWalker.EarthGravity,out double _);
                Assert.That(time,Is.GreaterThan(earthTime*5));
            }
        }

        /// <summary>
        /// 施設の上を乱歩で歩き、毎歩、足元が歩行面より下にならず、乗れない塊(塔・フィン・テザー)に入らず、目線が地形から1.7m以上あることを確かめます。
        /// 戻り値は歩数です。
        /// </summary>
        private static int RandomWalk(EarthToMoonWalkSurface facility,double x,double z,int steps,int seed,bool moon){
            var random=new Random(seed);
            double feet=facility.TopAt(x,z),speed=0,heading=0;bool grounded=true;
            double gravity=EarthToMoonWalker.EarthGravity;if(moon){gravity=EarthToMoonWalker.MoonGravity;}
            for(int i=0;i<steps;i++){
                if(i%40==0){heading=random.NextDouble()*Math.PI*2;}
                double stride=EarthToMoonWalker.WalkSpeed*Dt;if(random.Next(3)==0){stride=EarthToMoonWalker.RunSpeed*Dt;}
                double cx=x+Math.Cos(heading)*stride,cz=z+Math.Sin(heading)*stride;
                bool jump=random.Next(90)==0;
                bool moved=EarthToMoonWalker.StepFeet(facility.TopAt(x,z),facility.TopAt(cx,cz),false,ref feet,ref speed,ref grounded,gravity,Dt,jump,moon);
                if(moved){x=cx;z=cz;}else{heading+=Math.PI*(0.5+random.NextDouble());}
                double top=facility.TopAt(x,z);
                Assert.That(feet,Is.GreaterThanOrEqualTo(top-1e-9),$"seed={seed} step={i} ({x:F2},{z:F2})");
                Assert.That(top,Is.LessThan(EarthToMoonWalkSurface.SolidHeightMeters),$"seed={seed} step={i} ({x:F2},{z:F2})");
                Assert.That(feet+EarthToMoonWalker.EyeHeight,Is.GreaterThanOrEqualTo(EarthToMoonWalker.EyeHeight));
            }
            return steps;
        }

        [Test]
        public void StepFeet(){
            {
                //一歩先が段差(0.5m)より高ければ動かず、海なら動かない
                double feet=0,speed=0;bool grounded=true;
                Assert.That(EarthToMoonWalker.StepFeet(0,0.6,false,ref feet,ref speed,ref grounded,EarthToMoonWalker.EarthGravity,Dt,false,false),Is.False);
                Assert.That(feet,Is.EqualTo(0));
                Assert.That(EarthToMoonWalker.StepFeet(0,0,true,ref feet,ref speed,ref grounded,EarthToMoonWalker.EarthGravity,Dt,false,false),Is.False);
            }
            {
                //月面では動いた一歩で小さく跳ね、止まっていれば跳ねない
                double feet=0,speed=0;bool grounded=true;
                EarthToMoonWalker.StepFeet(0,0,false,ref feet,ref speed,ref grounded,EarthToMoonWalker.MoonGravity,Dt,false,true);
                Assert.That(grounded,Is.False);
                Assert.That(feet,Is.GreaterThan(0));
            }
            {
                //歩行1万点(P10の受入): 地球の施設(乗降台、搭乗路の端、段状テラス、腕の橋脚の上、エプロン)と月面の到着施設から乱歩で歩き、
                //毎歩、足元が歩行面より下にならず、乗れない塊に入らず、目線が地形から1.7m以上ある
                var earth=EarthToMoonWalkSurface.EarthAnchor();
                var moon=EarthToMoonWalkSurface.MoonArrival();
                double a=22.5*Math.PI/180;
                int steps=0;
                steps+=RandomWalk(earth,EarthToMoonRideModel.CabinOffset,-4,1500,1,false);
                steps+=RandomWalk(earth,EarthToMoonRideModel.CabinOffset,-80,1500,2,false);
                steps+=RandomWalk(earth,300,0,1500,3,false);
                steps+=RandomWalk(earth,Math.Cos(a)*562,Math.Sin(a)*562,1500,4,false);
                steps+=RandomWalk(earth,0,-700,1500,5,false);
                steps+=RandomWalk(moon,EarthToMoonRideModel.CabinOffset,-2,1500,6,true);
                steps+=RandomWalk(moon,10,10,1500,7,true);
                Assert.That(steps,Is.GreaterThanOrEqualTo(10000));
            }
        }
    }
}
