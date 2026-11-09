using System;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace VirtualGeometry.World.Tests{
    /// <summary>GPU入力へ変えた補間を、sourceのCatmull-Rom式で独立に照合する。</summary>
    public sealed class PlanetGpuCubicHeightTests{
        private const int Side=67;
        private static double Cubic(double a,double b,double c,double d,double t)=>.5*(2*b+(-a+c)*t+(2*a-5*b+4*c-d)*t*t+(-a+3*b-3*c+d)*t*t*t);
        private static double Reference(short[] h,int side,float step,double u,double v){
            int n=side-3,x=(int)Math.Clamp(Math.Floor(u),-1,n),y=(int)Math.Clamp(Math.Floor(v),-1,n);var rows=new double[4];
            for(int j=0;j<4;j++){
                double Get(int i)=>h[(Math.Clamp(y-1+j,-1,n+1)+1)*side+Math.Clamp(x-1+i,-1,n+1)+1]*(double)step;
                rows[j]=Cubic(Get(0),Get(1),Get(2),Get(3),u-x);
            }
            return Cubic(rows[0],rows[1],rows[2],rows[3],v-y);
        }
        private static float Evaluate(PlanetGpuCubicPatch[] patches,int n,int i,int j){
            int hits=0;float value=0;foreach(var patch in patches){if(patch.Contains(i,j)){hits++;value=patch.Evaluate(i-n*.5f,j-n*.5f);}}
            Assert.That(hits,Is.EqualTo(1),"haloを含む各点は、ちょうど1つのpatchに属する");return value;
        }
        [TestCase(8)] [TestCase(16)] [TestCase(64)]
        public void EveryHaloSampleMatchesCatmullRomAcrossInteriorAndClampedEdges(int n){
            var random=new Random(331);var heights=new short[Side*Side];for(int i=0;i<heights.Length;i++){heights[i]=(short)random.Next(-100,101);}
            double maximum=0;int points=0;
            foreach(double center in new[]{-.75,0,1,31.9,32,63.99,64.75}){
                double step=.2/(n*.5+1),reference=Reference(heights,Side,.5f,center,center)-.00001;
                Assert.That(PlanetGpuCubicHeight.TryBuild(heights,Side,.5f,n,center,center,step,reference,16,out var patches),Is.True);
                for(int j=-1;j<=n+1;j++){for(int i=-1;i<=n+1;i++){
                    double expected=Reference(heights,Side,.5f,center+(i-n*.5)*step,center+(j-n*.5)*step)-reference;
                    maximum=Math.Max(maximum,Math.Abs(Evaluate(patches,n,i,j)-expected));points++;
                }}
            }
            Console.WriteLine("cubic n="+n+" points="+points+" maxResidualErrorM="+maximum.ToString("R"));Assert.That(maximum,Is.LessThan(.00002));
        }
        [Test]
        public void LargeBaseHeightPreservesMicrometerChangesInsteadOfSubtractingFloats(){
            var heights=new short[Side*Side];for(int j=0;j<Side;j++){for(int i=0;i<Side;i++){heights[j*Side+i]=(short)(2000+i-1);}}
            const double center=32.25,step=1e-9;double reference=Reference(heights,Side,500,center,20.25)-.00001;
            Assert.That(PlanetGpuCubicHeight.TryBuild(heights,Side,500,8,center,20.25,step,reference,16,out var patches),Is.True);
            double maximum=0,naive=0;
            for(int i=-1;i<=9;i++){
                double height=Reference(heights,Side,500,center+(i-4)*step,20.25),expected=height-reference;
                maximum=Math.Max(maximum,Math.Abs(Evaluate(patches,8,i,4)-expected));naive=Math.Max(naive,Math.Abs(((float)height-(float)reference)-expected));
            }
            Console.WriteLine("large base maxCenteredErrorM="+maximum.ToString("R")+" naiveFloatErrorM="+naive.ToString("R"));
            Assert.That(maximum,Is.LessThan(2e-9));Assert.That(naive,Is.GreaterThan(9e-6));
        }
        [Test]
        public void SnapshotIsIndependentOfLaterSourceReuse(){
            var heights=new short[Side*Side];for(int i=0;i<heights.Length;i++){heights[i]=25;}
            Assert.That(PlanetGpuCubicHeight.TryBuild(heights,Side,1,8,20,20,.01,24.99,16,out var patches),Is.True);
            Array.Clear(heights,0,heights.Length);Assert.That(Evaluate(patches,8,4,4),Is.EqualTo(.01f).Within(1e-8));
        }
        [Test]
        public void InvalidOrUnavailableInputNeverPublishesAPartialSnapshot(){
            var h=new short[Side*Side];
            Assert.That(PlanetGpuCubicHeight.TryBuild(h,Side,1,8,32,32,.1,0,1,out var patches),Is.False);Assert.That(patches,Is.Null);
            Assert.That(PlanetGpuCubicHeight.TryBuild(h,Side,1,8,-1,32,.1,0,16,out patches),Is.False);Assert.That(patches,Is.Null);
            Assert.That(PlanetGpuCubicHeight.TryBuild(h,Side,float.NaN,8,32,32,.1,0,16,out patches),Is.False);Assert.That(patches,Is.Null);
            Assert.That(PlanetGpuCubicHeight.TryBuild(h,Side,1,32,32,32,.1,0,16,out patches),Is.False);Assert.That(patches,Is.Null);
        }
        [Test]
        public void GpuRecordHasAnIntegerDomainAndFourCoefficientRows(){
            Assert.That(Marshal.SizeOf<PlanetGpuCubicPatch>(),Is.EqualTo(80));Assert.That(Marshal.OffsetOf<PlanetGpuCubicPatch>(nameof(PlanetGpuCubicPatch.C0)).ToInt32(),Is.EqualTo(16));
        }
    }
}
