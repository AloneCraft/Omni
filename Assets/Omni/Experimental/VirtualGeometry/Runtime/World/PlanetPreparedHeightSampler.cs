using System;
using System.Collections.Generic;

namespace VirtualGeometry.World{
    /// <summary>1 Cell で不変の帯域を一度だけ選び、形と陰影で同じ基底・noise を再評価しない。演算順と採用 octave は元の供給元と同じ。</summary>
    public sealed class PlanetPreparedHeightSampler{
        private readonly IPlanetHeightProvider basis;
        private readonly IPlanetShadingHeightProvider basisShading;
        private readonly Layer[] layers;
        private readonly bool pixelShading;
        private readonly double spacing;
        public bool SupportsNative{get{if(this.layers.Length>128)return false;int count=0;foreach(var layer in this.layers){count+=layer.Octaves.Length;if(count>256)return false;}return true;}}
        private sealed class Layer{
            public readonly double Radius;public readonly PlanetHeightNoiseOctave[] Octaves;
            public Layer(PlanetAmplifiedHeightProvider source,double spacing){
                this.Radius=source.RadiusMeters;var active=new List<PlanetHeightNoiseOctave>();
                if(source.CutoffAmplitudeMeters>0)for(int k=0;k<source.Octaves;k++){
                    double weight=PlanetAmplifiedHeightProvider.BandWeight(source.OctaveWavelength(k),spacing);
                    if(weight>0)active.Add(new PlanetHeightNoiseOctave{Inverse=1.0/source.OctaveWavelength(k),Amplitude=weight*source.OctaveAmplitude(k),Seed=source.OctaveSeed(k)});
                }
                this.Octaves=active.ToArray();
            }
            public double Detail(double x,double y,double z){
                double px=x*this.Radius,py=y*this.Radius,pz=z*this.Radius,sum=0;
                foreach(var octave in this.Octaves)sum+=octave.Amplitude*PlanetGradientNoise.Sample(px*octave.Inverse,py*octave.Inverse,pz*octave.Inverse,octave.Seed);
                return sum;
            }
        }
        private PlanetPreparedHeightSampler(IPlanetHeightProvider source,double spacing){
            this.spacing=spacing;this.pixelShading=source is PlanetNoiseShadingSource;
            IPlanetHeightProvider current=source is PlanetNoiseShadingSource pixels?pixels.Geometry:source;
            var layers=new List<Layer>();
            while(current is PlanetAmplifiedHeightProvider amplified){layers.Add(new Layer(amplified,spacing));current=amplified.Basis;}
            this.layers=layers.ToArray();this.basis=current;this.basisShading=current as IPlanetShadingHeightProvider;
        }
        /// <summary>既知の不変な増幅層だけを展開する。他の供給元には既存の呼出し規約を維持する。</summary>
        public static PlanetPreparedHeightSampler TryCreate(IPlanetHeightProvider source,double spacing){
            using(PlanetTerrainGenerationMarkers.PrepareBands.Auto())return source is PlanetAmplifiedHeightProvider||source is PlanetNoiseShadingSource?new PlanetPreparedHeightSampler(source,spacing):null;
        }
        public void SampleBatch(double[] x,double[] y,double[] z,int count,bool hasShading,double[] height,double[] shading,System.Threading.CancellationToken cancellation=default){
            this.SampleBasisBatch(x,y,z,count,hasShading,height,shading,cancellation);
            using(PlanetTerrainGenerationMarkers.Detail.Auto())for(int layer=this.layers.Length-1;layer>=0;layer--)for(int i=0;i<count;i++){
                if((i&63)==0)cancellation.ThrowIfCancellationRequested();
                double detail=this.layers[layer].Detail(x[i],y[i],z[i]);height[i]+=detail;if(hasShading&&!this.pixelShading)shading[i]+=detail;
            }
        }
        public void SampleBasisBatch(double[] x,double[] y,double[] z,int count,bool hasShading,double[] height,double[] shading,System.Threading.CancellationToken cancellation=default){
            using(PlanetTerrainGenerationMarkers.Basis.Auto())for(int i=0;i<count;i++){if((i&63)==0)cancellation.ThrowIfCancellationRequested();height[i]=this.basis.SampleHeightMeters(x[i],y[i],z[i],this.spacing);}
            if(hasShading)using(PlanetTerrainGenerationMarkers.ShadingBasis.Auto()){
                if(this.basisShading==null)Array.Copy(height,shading,count);
                else for(int i=0;i<count;i++){if((i&63)==0)cancellation.ThrowIfCancellationRequested();shading[i]=this.basisShading.SampleShadingHeightMeters(x[i],y[i],z[i],this.spacing);}
            }
        }
        public PlanetNativeHeightInputs Snapshot(double[] height,double[] shading){
            var layers=new List<PlanetHeightNoiseLayer>();var octaves=new List<PlanetHeightNoiseOctave>();
            for(int i=this.layers.Length-1;i>=0;i--){var layer=this.layers[i];layers.Add(new PlanetHeightNoiseLayer{Radius=layer.Radius,Start=octaves.Count,Count=layer.Octaves.Length,AffectsShading=this.pixelShading?0:1});octaves.AddRange(layer.Octaves);}
            return new PlanetNativeHeightInputs(height,shading,layers.ToArray(),octaves.ToArray());
        }
        public void Sample(double x,double y,double z,bool hasShading,out double height,out double shading){
            height=this.basis.SampleHeightMeters(x,y,z,this.spacing);
            shading=hasShading?(this.basisShading!=null?this.basisShading.SampleShadingHeightMeters(x,y,z,this.spacing):height):0;
            // 再帰的な basis + detail の加算順(内側から外側)を保つ。
            for(int i=this.layers.Length-1;i>=0;i--){double detail=this.layers[i].Detail(x,y,z);height+=detail;if(hasShading&&!this.pixelShading)shading+=detail;}
        }
    }
}
