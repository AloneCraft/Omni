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
    }
}
