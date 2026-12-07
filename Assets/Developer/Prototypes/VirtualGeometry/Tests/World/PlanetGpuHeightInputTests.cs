using System;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World.Tests{
    /// <summary>供給元の形・陰影・帯域を変えずにGPU入力へ写す。未知の入力や待機を成功として扱わない。</summary>
    public sealed class PlanetGpuHeightInputTests{
        internal static PlanetCellFrame Frame(){LogicalScalar.TryFromFloat(1737400,out var radius);var key=new PlanetCellKey(4,26,new PlanetCellCoordinate(12345678,0),new PlanetCellCoordinate(34567890,0));Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out var frame),Is.True);return frame;}
        internal static PlanetAmplifiedHeightProvider Layer(IPlanetHeightProvider basis,double radius=1737400,uint seed=17)=>new PlanetAmplifiedHeightProvider(basis,radius,1,.05,.8,.001,seed);
        internal static PlanetGpuHeightInput Prepare(IPlanetHeightProvider provider,int n=8){var frame=Frame();Assert.That(PlanetGpuHeightInput.Prepare(provider,in frame,1737400,n,.005,64,64,out var input,out string reason),Is.EqualTo(PlanetGpuHeightInputStatus.Ready),reason);return input;}
        internal static void CentersMatchCpu(IPlanetHeightProvider provider,PlanetGpuHeightInput input){
            var frame=Frame();PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);
            Assert.That(input.GeometryCenter,Is.EqualTo(provider.SampleHeightMeters(x,y,z,.005)).Within(1e-12));
            double shading=provider is IPlanetShadingHeightProvider value?value.SampleShadingHeightMeters(x,y,z,.005):provider.SampleHeightMeters(x,y,z,.005);
            Assert.That(input.ShadingCenter,Is.EqualTo(shading).Within(1e-12));
        }
        [Test]
        public void ZeroHeightNeedsNoPatchesOrOctaves(){var input=Prepare(PlanetZeroHeightProvider.Instance);Assert.That(input.Octaves.Length,Is.Zero);Assert.That(input.Basis.GeometryPatches.Length,Is.Zero);Assert.That(input.GeometryCenter,Is.Zero);Assert.That(input.ShadingCenter,Is.Zero);}
        [Test]
        public void NestedAmplificationPreservesBothCentersAndBandWeights(){
            var provider=Layer(Layer(PlanetZeroHeightProvider.Instance),seed:29);var input=Prepare(provider);CentersMatchCpu(provider,input);Assert.That(input.Octaves.Length,Is.GreaterThan(0));
            foreach(var octave in input.Octaves){Assert.That(octave.ZSeedFlags.w,Is.EqualTo(3));Assert.That(octave.FractionAmplitude.w,Is.GreaterThan(0));}
        }


        [Test]
        public void DifferentNoiseRadiusScalesDisplacementInsteadOfChangingTheLattice(){
            var input=Prepare(Layer(PlanetZeroHeightProvider.Instance,1737400*.5));var first=input.Octaves[0];Assert.That(first.Parameters.x,Is.EqualTo(.5f));
        }
        private sealed class PendingSource:IPlanetGpuHeightInputSource{
            public double MaximumAbsoluteHeightMeters=>1;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>throw new InvalidOperationException("Pending input must not be sampled");
            public PlanetGpuHeightInputStatus PrepareGpuHeightInput(in PlanetCellFrame frame,int gridQuads,double spacing,int maximumPatches,out PlanetGpuHeightBasis input,out string reason){input=null;reason="stream pending";return PlanetGpuHeightInputStatus.Pending;}
        }
        [Test]
        public void PendingIsNotConvertedToZeroOrToAnUnsupportedProvider(){var frame=Frame();Assert.That(PlanetGpuHeightInput.Prepare(new PendingSource(),in frame,1737400,8,.005,64,64,out var input,out string reason),Is.EqualTo(PlanetGpuHeightInputStatus.Pending));Assert.That(input,Is.Null);Assert.That(reason,Is.EqualTo("stream pending"));}
        [Test]
        public void OctaveBudgetDoesNotPublishAPartialSnapshot(){var frame=Frame();Assert.That(PlanetGpuHeightInput.Prepare(Layer(PlanetZeroHeightProvider.Instance),in frame,1737400,8,.005,64,1,out var input,out _),Is.EqualTo(PlanetGpuHeightInputStatus.Unsupported));Assert.That(input,Is.Null);}
        [Test]
        public void BasisCopiesCoefficientsInsteadOfKeepingTheStreamingArrayAlive(){var patches=new[]{new PlanetGpuCubicPatch{C0=new Vector4(1,2,3,4)}};var basis=new PlanetGpuHeightBasis(9,10,patches);patches[0].C0=Vector4.zero;Assert.That(basis.GeometryPatches[0].C0.x,Is.EqualTo(1));Assert.That(basis.ShadingPatches[0].C0.x,Is.EqualTo(1));}
    }
    /// <summary>供給元の構築がShader APIを使うため、既存Editorで実行する入力契約の試験。</summary>
    public sealed class PlanetGpuHeightInputUnityTests{
        [Test]
        public void PixelShadingRemovesOnlyTheGeometryNoiseFromVertexShading(){
            var provider=PlanetNoiseShadingSource.Create(PlanetGpuHeightInputTests.Layer(PlanetZeroHeightProvider.Instance),8);var input=PlanetGpuHeightInputTests.Prepare(provider);PlanetGpuHeightInputTests.CentersMatchCpu(provider,input);
            Assert.That(input.ShadingCenter,Is.Zero);foreach(var octave in input.Octaves){Assert.That(octave.ZSeedFlags.w,Is.EqualTo(1));}
        }        [Test]
        public void AnOuterAmplificationStillAffectsShadingOutsideAPixelShadingWrapper(){
            var provider=PlanetGpuHeightInputTests.Layer(PlanetNoiseShadingSource.Create(PlanetGpuHeightInputTests.Layer(PlanetZeroHeightProvider.Instance),8),seed:29);var input=PlanetGpuHeightInputTests.Prepare(provider);PlanetGpuHeightInputTests.CentersMatchCpu(provider,input);
            bool geometryOnly=false,both=false;foreach(var octave in input.Octaves){geometryOnly|=octave.ZSeedFlags.w==1;both|=octave.ZSeedFlags.w==3;}Assert.That(geometryOnly&&both,Is.True);
        }
    }
}
