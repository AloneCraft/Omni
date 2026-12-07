using System;
using NUnit.Framework;
using VirtualGeometry.World;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>重ね書きの層、細部の長い波の除去、地面の上に保つ部品、予備の供給元の契約。</summary>
    public sealed class PlanetLayeredHeightProviderTests{
        private const double Radius=1737400;

        private sealed class Smooth:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>3000;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>1500*Math.Sin(4*x+2*y)+800*Math.Cos(3*z);
            public double SampleShadingHeightMeters(double x,double y,double z,double spacing)=>this.SampleHeightMeters(x,y,z,spacing)-25;
        }

        private sealed class Missing:IThreadSafePlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>100;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>x>0?double.NaN:42;
        }

        private static readonly PlanetDouble3 Center=new PlanetDouble3(1,0,0),East=new PlanetDouble3(0,0,1);

        private static PlanetDouble3 Direction(double eastMeters,double northMeters){
            // 中心 +X、東 +Z、北 = 東×中心 = +Y の近くの方向(弧長が小さい範囲で十分な近似)。
            double e=eastMeters/Radius,n=northMeters/Radius;
            return PlanetHeightClearance.Normalize(new PlanetDouble3(1,Math.Tan(n),Math.Tan(e)));
        }

        private static PlanetLocalHeightOverride Pad(double height,double resolved=0)=>
            new PlanetLocalHeightOverride(Radius,Center,East,100,80,20,(e,n)=>height,1000,"pad|"+height,true,resolved);

        [Test]
        public void InsideTheRectangleTheLayerReplacesTheHeightAndOutsideItKeepsTheNatural(){
            var natural=new Smooth();
            var layered=new PlanetLayeredHeightProvider(natural,Pad(-718.5));
            PlanetDouble3 inside=Direction(10,-5),outside=Direction(500,0);
            Assert.That(layered.SampleHeightMeters(inside.X,inside.Y,inside.Z,0),Is.EqualTo(-718.5).Within(1e-9));
            Assert.That(layered.SampleHeightMeters(outside.X,outside.Y,outside.Z,0),Is.EqualTo(natural.SampleHeightMeters(outside.X,outside.Y,outside.Z,0)).Within(1e-9));
            Assert.That(layered.SampleHeightBlend(inside.X,inside.Y,inside.Z).ScatterWeight,Is.EqualTo(0).Within(1e-12),"岩を置かない範囲");
        }

        [Test]
        public void TheFeatherBlendsContinuouslyWithZeroSlopeAtBothEdges(){
            var natural=new Smooth();
            var layered=new PlanetLayeredHeightProvider(natural,Pad(-718.5));
            const double step=0.25;
            double previous=double.NaN,largestStep=0,largestGap=0;
            for(double east=70;east<=110;east+=step){
                PlanetDouble3 d=Direction(east,0);
                double h=layered.SampleHeightMeters(d.X,d.Y,d.Z,0);
                largestGap=Math.Max(largestGap,Math.Abs(natural.SampleHeightMeters(d.X,d.Y,d.Z,0)+718.5));
                if(!double.IsNaN(previous)){largestStep=Math.Max(largestStep,Math.Abs(h-previous));}
                previous=h;
            }
            // smoothstep の傾きは最大 1.5/幅。段差が無ければ、刻みごとの差は 1.5 × 刻み / 幅 × 高低差 を超えない。
            Assert.That(largestStep,Is.LessThanOrEqualTo(1.5*step/20*largestGap*1.01+1e-6),"縁でも段差が無い");
            PlanetDouble3 inner=Direction(80,0),outer=Direction(100,0);
            Assert.That(layered.SampleHeightMeters(inner.X,inner.Y,inner.Z,0),Is.EqualTo(-718.5).Within(1e-9),"縁の内側の端は層の高さ");
            Assert.That(layered.SampleHeightMeters(outer.X,outer.Y,outer.Z,0),Is.EqualTo(natural.SampleHeightMeters(outer.X,outer.Y,outer.Z,0)).Within(1e-9),"縁の外側の端は元の高さ");
        }

        [Test]
        public void LaterLayersOverwriteEarlierOnes(){
            var low=new PlanetLocalHeightOverride(Radius,Center,East,1000,1000,50,(e,n)=>-500,1000,"low",false);
            var layered=new PlanetLayeredHeightProvider(new Smooth(),low,Pad(-718.5));
            PlanetDouble3 d=Direction(0,0),ring=Direction(300,0);
            Assert.That(layered.SampleHeightMeters(d.X,d.Y,d.Z,0),Is.EqualTo(-718.5).Within(1e-9),"後の層(地ならし)が勝つ");
            Assert.That(layered.SampleHeightMeters(ring.X,ring.Y,ring.Z,0),Is.EqualTo(-500).Within(1e-9),"地ならしの外は前の層");
        }

        [Test]
        public void ShadingHeightsGoThroughTheSameBlend(){
            var natural=new Smooth();
            var layered=new PlanetLayeredHeightProvider(natural,Pad(-718.5));
            PlanetDouble3 outside=Direction(500,0),inside=Direction(0,0);
            Assert.That(layered.SampleShadingHeightMeters(outside.X,outside.Y,outside.Z,0),Is.EqualTo(natural.SampleShadingHeightMeters(outside.X,outside.Y,outside.Z,0)).Within(1e-9));
            Assert.That(layered.SampleShadingHeightMeters(inside.X,inside.Y,inside.Z,0),Is.EqualTo(-718.5).Within(1e-9));
        }

        [Test]
        public void TheBackSideIsNeverTouchedAndTheBoundCoversTheLayers(){
            var layered=new PlanetLayeredHeightProvider(new Smooth(),Pad(-718.5));
            Assert.That(layered.SampleHeightBlend(-1,0,0).NaturalWeight,Is.EqualTo(1));
            Assert.That(layered.MaximumAbsoluteHeightMeters,Is.GreaterThanOrEqualTo(3000));
            Assert.Throws<ArgumentException>(()=>new PlanetLayeredHeightProvider(new NotThreadSafe()));
        }

        private sealed class NotThreadSafe:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>0;
        }

        [Test]
        public void SuppressionRemovesOnlyLongOctavesInsideTheRealDataRegion(){
            var basis=new PlanetLayeredHeightProvider(PlanetZeroHeightProvider.Instance);
            var detail=new PlanetAmplifiedHeightProvider(basis,Radius,5000,30,0.87,0.0026,20261019u);
            var region=new PlanetLocalHeightOverride(Radius,Center,East,9000,9000,500,(e,n)=>0,1000,"sldem",false,118);
            var suppressed=new PlanetDetailBandSuppression(detail,region);

            // 範囲の外は元のまま。
            PlanetDouble3 far=PlanetHeightClearance.Normalize(new PlanetDouble3(0.2,0.9,0.4));
            Assert.That(suppressed.SampleHeightMeters(far.X,far.Y,far.Z,0),Is.EqualTo(detail.SampleHeightMeters(far.X,far.Y,far.Z,0)));

            // 範囲の中では、236 m(実データの波長の 2 倍)より長い octave が全部消え、118 m より短い octave は残る。
            PlanetDouble3 inside=Direction(1234,-2345);
            double expected=0;
            double px=inside.X*Radius,py=inside.Y*Radius,pz=inside.Z*Radius;
            for(int k=0;k<detail.Octaves;k++){
                double wavelength=detail.OctaveWavelength(k);
                double t=Math.Clamp((wavelength-118)/118,0,1),keep=1-t*t*(3-2*t);
                expected+=keep*detail.OctaveAmplitude(k)*PlanetGradientNoise.Sample(px/wavelength,py/wavelength,pz/wavelength,detail.OctaveSeed(k));
            }
            Assert.That(suppressed.SampleHeightMeters(inside.X,inside.Y,inside.Z,0),Is.EqualTo(expected).Within(1e-9));
            Assert.That(Math.Abs(detail.SampleHeightMeters(inside.X,inside.Y,inside.Z,0)-expected),Is.GreaterThan(0.1),"長い波が実際に引かれている");
            Assert.That(suppressed.SuppressedDetailMeters(far.X,far.Y,far.Z,0),Is.EqualTo(0));
        }

        [Test]
        public void SuppressionFollowsTheMeshBandLimit(){
            var detail=new PlanetAmplifiedHeightProvider(new PlanetLayeredHeightProvider(PlanetZeroHeightProvider.Instance),Radius,5000,30,0.87,0.0026,7u);
            var region=new PlanetLocalHeightOverride(Radius,Center,East,9000,9000,500,(e,n)=>0,1000,"sldem",false,118);
            var suppressed=new PlanetDetailBandSuppression(detail,region);
            PlanetDouble3 inside=Direction(0,0);
            // 網目が 1 km なら 2 km より短い波は元々入らないので、範囲の中でも引いた後は ≒ 0。
            Assert.That(Math.Abs(suppressed.SampleHeightMeters(inside.X,inside.Y,inside.Z,1000)),Is.LessThan(1e-9));
        }

        [Test]
        public void ClearanceLiftsBelowGroundPositionsAndKeepsHigherOnes(){
            var natural=new Smooth();
            PlanetDouble3 direction=PlanetHeightClearance.Normalize(new PlanetDouble3(0.3,0.4,0.866));
            double ground=Radius+natural.SampleHeightMeters(direction.X,direction.Y,direction.Z,0);
            PlanetDouble3 below=direction*(ground-5),above=direction*(ground+10);
            PlanetDouble3 lifted=PlanetHeightClearance.ClampRadius(below,natural,Radius,1.7);
            Assert.That(PlanetHeightClearance.GetClearanceMeters(lifted,natural,Radius),Is.EqualTo(1.7).Within(1e-6));
            PlanetDouble3 kept=PlanetHeightClearance.ClampRadius(above,natural,Radius,1.7);
            Assert.That(kept.X,Is.EqualTo(above.X));Assert.That(kept.Y,Is.EqualTo(above.Y));Assert.That(kept.Z,Is.EqualTo(above.Z));
            Assert.Throws<InvalidOperationException>(()=>PlanetHeightClearance.GetClearanceMeters(new PlanetDouble3(Radius,0,0),new Missing(),Radius),"届いていない地面で判定しない");
        }

        [Test]
        public void FallbackAnswersOnlyWhereThePrimaryHasNoData(){
            var fallback=new PlanetFallbackHeightProvider(new Missing(),new Smooth());
            Assert.That(fallback.SampleHeightMeters(-1,0,0,0),Is.EqualTo(42));
            Assert.That(fallback.SampleHeightMeters(1,0,0,0),Is.EqualTo(new Smooth().SampleHeightMeters(1,0,0,0)));
            Assert.That(fallback.UsesFallback(1,0,0,0),Is.True);
            Assert.That(fallback.UsesFallback(-1,0,0,0),Is.False);
        }
    }
}
