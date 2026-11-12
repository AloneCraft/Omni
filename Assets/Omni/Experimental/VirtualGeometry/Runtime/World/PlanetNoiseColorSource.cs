using System;
using System.Collections.Generic;
using UnityEngine;
using Scalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World{
    /// <summary>
    /// 地表の色のゆらぎ(色画像の 1 画素より細かい帯域の零平均の変動)の、Cell ごとの格子原点を書く(shader は Shaders/PlanetSurfaceColor.hlsl の VGApplyColorNoise)。
    /// 内側の値(色タイルなど)を先に書いてから、_VGColorNoiseInfo と _VGColorNoiseA〜D を書く。各 octave は独立した格子原点を 48bit で符号化する
    /// (粗い格子の float の端数を何百万倍にも拡大しない)。SolarSystem・EarthToMoon が同じ部品を使う。
    /// </summary>
    public sealed class PlanetNoiseColorSource:IPlanetCellPropertySource{
        public const int MaximumOctaves=32;
        /// <summary>色のゆらぎの最短の波長(m)。これより細かい色の変動は作らない。</summary>
        public const double MinimumWavelengthMeters=0.0026;
        /// <summary>octave ごとの振幅の比の指数(Hurst)。</summary>
        public const double Hurst=0.8;
        private readonly IPlanetCellPropertySource inner;
        private readonly PlanetAmplifiedHeightProvider color;
        private readonly Scalar radius;
        private readonly Vector4 info;
        private readonly int capacity;
        private readonly Dictionary<PlanetCellKey,Vector4[][]> cache=new Dictionary<PlanetCellKey,Vector4[][]>();
        private static readonly int Info=Shader.PropertyToID("_VGColorNoiseInfo");
        private static readonly int[] Arrays={Shader.PropertyToID("_VGColorNoiseA"),Shader.PropertyToID("_VGColorNoiseB"),Shader.PropertyToID("_VGColorNoiseC"),Shader.PropertyToID("_VGColorNoiseD")};

        /// <param name="inner">先に書く値(色タイルなど)。無ければ null。</param>
        /// <param name="radiusMeters">球の半径(m)。</param>
        /// <param name="sourceMeters">色画像の 1 画素(m)。ゆらぎはこれより細かい帯域だけに足す(最も長い波長はこの 2 倍)。</param>
        /// <param name="strength">ゆらぎの強さ(色に掛ける 1 ± strength)。</param>
        /// <param name="seed">シード。同じ天体はどのデモでも同じ値にする。</param>
        /// <param name="capacity">格子原点を覚えておく Cell の数。</param>
        public PlanetNoiseColorSource(IPlanetCellPropertySource inner,double radiusMeters,double sourceMeters,float strength,uint seed,int capacity){
            if(!(radiusMeters>0)||!(sourceMeters>0)||!(strength>=0)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            if(!Scalar.TryFromDouble(radiusMeters,out this.radius)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            this.inner=inner;this.capacity=Math.Max(1,capacity);
            this.color=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,radiusMeters,sourceMeters*2,1,Hurst,MinimumWavelengthMeters,seed);
            this.info=new Vector4(Math.Min(MaximumOctaves,this.color.Octaves),(float)sourceMeters,strength,(float)radiusMeters);
        }

        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            this.inner?.WriteProperties(in key,priority,block);
            if(!this.TryGetLayers(in key,out Vector4[][] values)){block.SetVector(Info,Vector4.zero);return;}
            block.SetVector(Info,this.info);
            for(int a=0;a<4;a++){block.SetVectorArray(Arrays[a],values[a]);}
        }

        /// <summary>key の Cell の格子原点(A〜D の 4 つの配列)。Cell の原点を作れなければ false。</summary>
        public bool TryGetLayers(in PlanetCellKey key,out Vector4[][] values){
            if(this.cache.TryGetValue(key,out values)){return true;}
            if(!PlanetCellFrame.TryCreate(in key,in this.radius,out var frame)){values=null;return false;}
            PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);
            int count=(int)this.info.x;
            values=new Vector4[4][];
            for(int a=0;a<4;a++){values[a]=new Vector4[count];}
            for(int i=0;i<count;i++){
                PlanetNoiseLattice.TryEncodeLayer(this.color,x,y,z,this.color.OctaveWavelength(i)*.25,out var a,out var b,out var c,out var d);
                b.w=1;values[0][i]=a;values[1][i]=b;values[2][i]=c;values[3][i]=d;
            }
            if(this.cache.Count>=this.capacity){this.cache.Clear();}
            this.cache.Add(key,values);
            return true;
        }
    }
}
