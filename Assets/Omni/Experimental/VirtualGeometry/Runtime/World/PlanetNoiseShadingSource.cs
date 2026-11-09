using System;
using System.Collections.Generic;
using UnityEngine;
using Scalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World{
    /// <summary>形は元の高さを保ち、手続きの細部の陰影を画素側へ分離する。Cell の階層では陰影の帯域を変えない。</summary>
    public partial class PlanetNoiseShadingSource:IPlanetShadingHeightProvider,IPlanetAnchorPropertySource{
        public const int MaximumOctaves=64;
        private readonly IPlanetHeightProvider geometry,basis;
        private readonly List<PlanetAmplifiedHeightProvider> layers=new List<PlanetAmplifiedHeightProvider>();
        private readonly int capacity,count;
        private readonly Scalar radius;
        private readonly Dictionary<PlanetCellKey,LinkedListNode<Entry>> cache=new Dictionary<PlanetCellKey,LinkedListNode<Entry>>();
        private readonly LinkedList<Entry> recent=new LinkedList<Entry>();
        private static readonly int Info=Shader.PropertyToID("_VGNoiseShadingInfo");
        private static readonly int[] Arrays={Shader.PropertyToID("_VGNoiseShadingA"),Shader.PropertyToID("_VGNoiseShadingB"),Shader.PropertyToID("_VGNoiseShadingC"),Shader.PropertyToID("_VGNoiseShadingD")};
        private sealed class Entry{public PlanetCellKey Key;public Vector4[][] Values;}
        private sealed class Safe:PlanetNoiseShadingSource,IThreadSafePlanetHeightProvider{public Safe(IPlanetHeightProvider geometry,int capacity):base(geometry,capacity){}}
        public IPlanetHeightProvider Geometry=>this.geometry;
        public static PlanetNoiseShadingSource Create(IPlanetHeightProvider geometry,int capacity){
            bool safe=geometry is IThreadSafePlanetHeightProvider&&(!(geometry is PlanetAmplifiedHeightProvider amplified)||amplified.IsThreadSafe);
            return safe?new Safe(geometry,capacity):new PlanetNoiseShadingSource(geometry,capacity);
        }
        private PlanetNoiseShadingSource(IPlanetHeightProvider geometry,int capacity){
            this.geometry=geometry??throw new ArgumentNullException(nameof(geometry));this.capacity=Math.Max(1,capacity);
            IPlanetHeightProvider current=geometry;
            while(current is PlanetAmplifiedHeightProvider layer){this.layers.Add(layer);this.count+=layer.Octaves;current=layer.Basis;}
            if(this.layers.Count==0||this.count>MaximumOctaves){throw new NotSupportedException("画素の陰影には 1〜64 octave の増幅層が必要です。");}
            this.basis=current;
            foreach(var layer in this.layers){if(layer.RadiusMeters!=this.layers[0].RadiusMeters){throw new NotSupportedException("陰影の増幅層は同じ半径を使う必要があります。");}}
            if(!Scalar.TryFromDouble(this.layers[0].RadiusMeters,out this.radius)){throw new ArgumentOutOfRangeException(nameof(geometry));}
        }
        public double MaximumAbsoluteHeightMeters=>this.geometry.MaximumAbsoluteHeightMeters;
        public double SampleHeightMeters(double x,double y,double z,double spacing)=>this.geometry.SampleHeightMeters(x,y,z,spacing);
        public double SampleShadingHeightMeters(double x,double y,double z,double spacing)=>this.basis is IPlanetShadingHeightProvider shading?shading.SampleShadingHeightMeters(x,y,z,spacing):this.basis.SampleHeightMeters(x,y,z,spacing);
        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            if(!this.cache.TryGetValue(key,out LinkedListNode<Entry> node)){
                if(!PlanetCellFrame.TryCreate(in key,in this.radius,out PlanetCellFrame frame)){throw new InvalidOperationException("陰影の Cell 原点を作れません。");}
                PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);
                var entry=new Entry{Key=key,Values=new Vector4[4][]};
                for(int a=0;a<4;a++){entry.Values[a]=new Vector4[this.count];}
                int index=0;
                foreach(var layer in this.layers){for(int octave=0;octave<layer.Octaves;octave++){
                    // 指定した octave から符号化し、各 octave を独立した格子原点で保持する。粗い格子の float 端数を何百万倍にも拡大しない。
                    if(!PlanetNoiseLattice.TryEncodeLayer(layer,x,y,z,layer.OctaveWavelength(octave)*0.25,out Vector4 a,out Vector4 b,out Vector4 c,out Vector4 d)){throw new InvalidOperationException("陰影の noise 格子が表現範囲外です。");}
                    b.w=1;entry.Values[0][index]=a;entry.Values[1][index]=b;entry.Values[2][index]=c;entry.Values[3][index]=d;index++;
                }}
                if(this.cache.Count>=this.capacity){var last=this.recent.Last;this.cache.Remove(last.Value.Key);this.recent.RemoveLast();}
                node=this.recent.AddFirst(entry);this.cache.Add(key,node);
            }else{this.recent.Remove(node);this.recent.AddFirst(node);}
            block.SetVector(Info,new Vector4(this.count,(float)this.layers[0].RadiusMeters,0,0));
            for(int a=0;a<4;a++){block.SetVectorArray(Arrays[a],node.Value.Values[a]);}
        }
    }
}
