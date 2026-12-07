using System;
using NUnit.Framework;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>値の差をdecimalの独立なPerlin参照と比較する。大きな整数を浮動小数点座標へ変換しない。</summary>
    public sealed class PlanetGpuNoiseDeltaTests{
        private static decimal Fade(decimal t)=>t*t*t*(t*(t*6-15)+10);
        private static decimal Dot(uint hash,decimal x,decimal y,decimal z){
            switch(hash%12){case 0:return x+y;case 1:return -x+y;case 2:return x-y;case 3:return -x-y;case 4:return x+z;case 5:return -x+z;case 6:return x-z;case 7:return -x-z;case 8:return y+z;case 9:return -y+z;case 10:return y-z;default:return -y-z;}
        }
        internal static decimal Reference(long ix,long iy,long iz,uint seed,decimal x,decimal y,decimal z){
            int cx=(int)decimal.Floor(x),cy=(int)decimal.Floor(y),cz=(int)decimal.Floor(z);x-=cx;y-=cy;z-=cz;
            decimal u=Fade(x),v=Fade(y),w=Fade(z),value=0;
            for(int a=0;a<2;a++){for(int b=0;b<2;b++){for(int c=0;c<2;c++){
                uint h=PlanetGradientNoise.Hash(unchecked(ix+cx+a),unchecked(iy+cy+b),unchecked(iz+cz+c),seed);
                value+=(a==0?1-u:u)*(b==0?1-v:v)*(c==0?1-w:w)*Dot(h,x-a,y-b,z-c);
            }}}
            return Math.Min(1,Math.Max(-1,value));
        }
        internal static double Expected(long ix,long iy,long iz,uint seed,Vector3 f,Vector3 d){
            decimal x=(decimal)(double)f.x,y=(decimal)(double)f.y,z=(decimal)(double)f.z;
            return (double)(Reference(ix,iy,iz,seed,x+(decimal)(double)d.x,y+(decimal)(double)d.y,z+(decimal)(double)d.z)-Reference(ix,iy,iz,seed,x,y,z));
        }
        private static float Component(System.Random random,float scale)=>(float)(random.NextDouble()*2-1)*scale;
        [TestCase(.0001f)] [TestCase(.00000001f)] [TestCase(.000000000001f)]
        public void TinyChangesRetainTheirSlope(float magnitude){
            var random=new System.Random(1803);double maximum=0;
            for(int i=0;i<300;i++){
                var f=new Vector3(.1f+(float)random.NextDouble()*.8f,.1f+(float)random.NextDouble()*.8f,.1f+(float)random.NextDouble()*.8f);
                var d=new Vector3(magnitude,Component(random,magnitude),Component(random,magnitude));uint seed=(uint)random.Next();long ix=(1L<<40)+i,iy=-(1L<<43)+i,iz=-i-1;
                Assert.That(PlanetGpuNoiseDelta.TryEvaluate(ix,iy,iz,seed,f,d,out float actual),Is.True);
                double expected=Expected(ix,iy,iz,seed,f,d);maximum=Math.Max(maximum,Math.Abs(actual-expected)/magnitude);
            }
            Console.WriteLine("noise delta magnitude="+magnitude.ToString("R")+" maxNormalizedError="+maximum.ToString("R"));Assert.That(maximum,Is.LessThan(.00002));
        }
        [TestCase(1f)] [TestCase(8f)] [TestCase(16f)]
        public void CrossingManyLatticeBoxesMatchesTheIndependentValueDifference(float magnitude){
            var random=new System.Random(213);double maximum=0;
            for(int i=0;i<250;i++){
                var f=new Vector3((float)random.NextDouble(),(float)random.NextDouble(),(float)random.NextDouble());
                var d=new Vector3(Component(random,magnitude),Component(random,magnitude),Component(random,magnitude));
                Assert.That(PlanetGpuNoiseDelta.TryEvaluate(-1,(1L<<32)-1,-(1L<<48),19,f,d,out float actual),Is.True);
                double expected=Expected(-1,(1L<<32)-1,-(1L<<48),19,f,d);maximum=Math.Max(maximum,Math.Abs(actual-expected));
            }
            Console.WriteLine("noise lattice crossing maxDelta="+magnitude+" maxAbsoluteError="+maximum.ToString("R"));Assert.That(maximum,Is.LessThan(.0001));
        }
        [Test]
        public void NegativeAndPositiveTinyCrossingsAtFacesEdgesAndCornersRemainContinuous(){
            var fractions=new[]{new Vector3(0,0,0),new Vector3(1f-1f/16777216,0,.5f),new Vector3(.5f,.5f,.5f)};double maximum=0;
            foreach(var f in fractions){foreach(float sign in new[]{-1f,1f}){foreach(float size in new[]{1e-9f,1e-6f,.5f,16f}){
                var d=new Vector3(sign*size,sign*size,-sign*size);Assert.That(PlanetGpuNoiseDelta.TryEvaluate(-1,0,(1L<<32)-1,331,f,d,out float actual),Is.True);
                maximum=Math.Max(maximum,Math.Abs(actual-Expected(-1,0,(1L<<32)-1,331,f,d))/size);
            }}}
            Console.WriteLine("noise boundary maxNormalizedError="+maximum.ToString("R"));Assert.That(maximum,Is.LessThan(.00002));
        }
        [Test]
        public void ZeroDeltaIsExactlyZeroAndInvalidInputsDoNotPublish(){
            Assert.That(PlanetGpuNoiseDelta.TryEvaluate(0,0,0,1,new Vector3(.4f,.7f,.8f),Vector3.zero,out float result),Is.True);Assert.That(result,Is.Zero);
            Assert.That(PlanetGpuNoiseDelta.TryEvaluate(0,0,0,1,Vector3.zero,new Vector3(17,0,0),out result),Is.False);Assert.That(result,Is.Zero);
            Assert.That(PlanetGpuNoiseDelta.TryEvaluate(0,0,0,1,Vector3.one,Vector3.zero,out result),Is.False);Assert.That(result,Is.Zero);
            Assert.That(PlanetGpuNoiseDelta.TryEvaluate(0,0,0,1,Vector3.zero,new Vector3(float.NaN,0,0),out result),Is.False);Assert.That(result,Is.Zero);
        }
        [TestCase(1.1f,-.01f,0f)] [TestCase(1.1f,-.2f,-.1f)] [TestCase(-1.1f,.2f,.1f)] [TestCase(.9f,1f,.1f)]
        public void ClampingUsesTheChangeWithoutSubtractingNearlyEqualValues(float raw,float change,float expected){
            Assert.That(PlanetGpuNoiseDelta.ClampDifference(raw,change),Is.EqualTo(expected).Within(.000001));
        }
    }
}
