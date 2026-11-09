using System;
using System.Collections.Generic;

namespace VirtualGeometry.World{
    /// <summary>入力待ちと未対応を区別する。Pendingでは偽の高さや別の供給元へ置き換えない。</summary>
    public enum PlanetGpuHeightInputStatus{Ready,Pending,Unsupported,Invalid}

    /// <summary>ノイズを足す前の高さを、halo付きの三次係数へ写す供給元。Sceneや惑星の種類には依存しない。</summary>
    public interface IPlanetGpuHeightInputSource:IPlanetHeightProvider{
        PlanetGpuHeightInputStatus PrepareGpuHeightInput(in PlanetCellFrame frame,int gridQuads,double spacingMeters,
            int maximumPatches,out PlanetGpuHeightBasis input,out string reason);
    }

    /// <summary>元データの寿命から独立した係数。係数は各々の中心高さとの差を表す。</summary>
    public sealed class PlanetGpuHeightBasis{
        private readonly PlanetGpuCubicPatch[] geometry,shading;
        public double GeometryCenter{get;}
        public double ShadingCenter{get;}
        public ReadOnlySpan<PlanetGpuCubicPatch> GeometryPatches=>geometry;
        public ReadOnlySpan<PlanetGpuCubicPatch> ShadingPatches=>shading;
        public PlanetGpuHeightBasis(double geometryCenter,double shadingCenter,PlanetGpuCubicPatch[] geometryPatches=null,PlanetGpuCubicPatch[] shadingPatches=null){
            if(!double.IsFinite(geometryCenter)||!double.IsFinite(shadingCenter)){throw new ArgumentOutOfRangeException();}
            GeometryCenter=geometryCenter;ShadingCenter=shadingCenter;
            geometry=geometryPatches==null?Array.Empty<PlanetGpuCubicPatch>():(PlanetGpuCubicPatch[])geometryPatches.Clone();
            shading=shadingPatches==null?geometry:(PlanetGpuCubicPatch[])shadingPatches.Clone();
        }
    }

    /// <summary>1 Cellの中心差・係数・octave。CPUの頂点全体を作らず、GPU生成へ入力する。</summary>
    public sealed class PlanetGpuHeightInput{
        private readonly PlanetGpuGenerationOctave[] octaves;
        public PlanetGpuHeightBasis Basis{get;}
        public double GeometryCenter{get;}
        public double ShadingCenter{get;}
        public ReadOnlySpan<PlanetGpuGenerationOctave> Octaves=>octaves;
        private PlanetGpuHeightInput(PlanetGpuHeightBasis basis,PlanetGpuGenerationOctave[] octaves,double geometry,double shading){Basis=basis;this.octaves=octaves;GeometryCenter=geometry;ShadingCenter=shading;}
        private readonly struct Layer{
            public readonly PlanetAmplifiedHeightProvider Provider;
            public readonly uint Flags;
            public Layer(PlanetAmplifiedHeightProvider provider,uint flags){Provider=provider;Flags=flags;}
        }
        /// <summary>形だけのノイズと、陰影にも入るノイズをCPUの供給元と同じ順序で区別する。</summary>
        public static PlanetGpuHeightInputStatus Prepare(IPlanetHeightProvider provider,in PlanetCellFrame frame,float radius,int n,double spacing,
            int maximumPatches,int maximumOctaves,out PlanetGpuHeightInput input,out string reason){
            input=null;reason=null;
            if(provider==null||(n!=8&&n!=16)||!(radius>0)||!float.IsFinite(radius)||!(spacing>0)||!double.IsFinite(spacing)||maximumPatches<1||maximumOctaves<0){reason="invalid GPU height input request";return PlanetGpuHeightInputStatus.Invalid;}
            var layers=new List<Layer>();IPlanetHeightProvider current=provider;uint flags=3;int chain=0;
            while(true){
                if(++chain>128){reason="height provider chain exceeds 128 nodes";return PlanetGpuHeightInputStatus.Unsupported;}
                if(current is PlanetNoiseShadingSource pixel){flags=1;current=pixel.Geometry;continue;}
                if(current is PlanetAmplifiedHeightProvider layer){layers.Add(new Layer(layer,flags));current=layer.Basis;continue;}
                break;
            }
            PlanetGpuHeightBasis basis;
            if(current is PlanetZeroHeightProvider){basis=new PlanetGpuHeightBasis(0,0);}
            else if(current is IPlanetGpuHeightInputSource source){
                var status=source.PrepareGpuHeightInput(in frame,n,spacing,maximumPatches,out basis,out reason);
                if(status!=PlanetGpuHeightInputStatus.Ready){return status;}
                if(basis==null){reason="ready height input has no snapshot";return PlanetGpuHeightInputStatus.Invalid;}
            }else{reason="height provider has no GPU coefficient contract: "+current.GetType().Name;return PlanetGpuHeightInputStatus.Unsupported;}
            if(basis.GeometryPatches.Length>maximumPatches||basis.ShadingPatches.Length>maximumPatches){reason="GPU height patch budget exceeded";return PlanetGpuHeightInputStatus.Unsupported;}
            PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);
            double geometry=basis.GeometryCenter,shading=basis.ShadingCenter;
            var result=new List<PlanetGpuGenerationOctave>();
            // 球面上の経路長でhaloの変位を上から抑える。noise kernelの各軸±16 latticeの契約を超えない。
            double angle=Math.PI*.5*Math.Pow(2,-frame.Key.Level)/n;
            double maximumOffset=2*radius*Math.Sin(Math.Min(Math.PI*.5,(n*.5+1)*angle));
            for(int index=layers.Count-1;index>=0;index--){
                Layer entry=layers[index];var layer=entry.Provider;
                for(int octave=0;octave<layer.Octaves;octave++){
                    double weight=layer.OctaveAmplitude(octave)*PlanetAmplifiedHeightProvider.BandWeight(layer.OctaveWavelength(octave),spacing);
                    if(!(weight>0)){continue;}
                    if(result.Count>=maximumOctaves){reason="GPU height octave budget exceeded";return PlanetGpuHeightInputStatus.Unsupported;}
                    if(!PlanetGpuGenerationOctave.TryCreate(layer,octave,x,y,z,spacing,entry.Flags,out var encoded,out double center)){reason="GPU noise lattice cannot represent an active octave";return PlanetGpuHeightInputStatus.Unsupported;}
                    double scale=layer.RadiusMeters/radius/layer.OctaveWavelength(octave);
                    if(!(scale>0)||!float.IsFinite((float)scale)||maximumOffset*scale>PlanetGpuNoiseDelta.MaximumDisplacement*.99999){reason="GPU noise displacement exceeds its validated range";return PlanetGpuHeightInputStatus.Unsupported;}
                    encoded.Parameters.x=(float)scale;result.Add(encoded);
                    if((entry.Flags&1)!=0){geometry+=center;}if((entry.Flags&2)!=0){shading+=center;}
                }
            }
            if(!double.IsFinite(geometry)||!double.IsFinite(shading)||!float.IsFinite((float)(geometry-frame.HeightShift))||!float.IsFinite((float)(shading-frame.HeightShift))){reason="non-finite GPU center residual";return PlanetGpuHeightInputStatus.Invalid;}
            input=new PlanetGpuHeightInput(basis,result.ToArray(),geometry,shading);return PlanetGpuHeightInputStatus.Ready;
        }
    }
}
