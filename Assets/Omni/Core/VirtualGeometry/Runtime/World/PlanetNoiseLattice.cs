using System;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>
    /// GPU 版の <see cref="PlanetGradientNoise"/>(Shaders/PlanetGradientNoise.hlsl)へ渡す Cell ごとの値を作る。
    /// メッシュは波長が quad の 4 倍より短い octave を落とす(<see cref="PlanetAmplifiedHeightProvider.BandWeight"/>)ので、shader がその分を画素ごとに同じ関数で足す。
    /// 惑星の座標 ÷ 波長は 10^9 周期に達し float では位相が潰れるため、Cell の球面上の原点(R·中心の方向)の格子番号と端数を、
    /// shader が足す最初の octave(波長が quad の <see cref="CoarsestQuads"/> 倍より短いもの)について double で求める。細かい octave は shader が 2 倍を正確に繰り返して作る。
    /// 値の並びは hlsl の冒頭の契約と同じ(1 層 4 つの Vector4)。格子番号は 48 ビットの 2 の補数を 24 ビットずつ float で渡す(float で正確に表せる)。
    /// </summary>
    public static class PlanetNoiseLattice{
        /// <summary>shader が足す最初の octave の波長の上限(quad の何倍より短いか)。これより長い octave はメッシュが表し、頂点の法線が弱める勾配も 3% 未満。</summary>
        public const double CoarsestQuads=8.0;
        /// <summary>格子番号の絶対値の上限(48 ビットの 2 の補数で表せる範囲)。超えたら層を無効にする(Fail Closed)。</summary>
        public const double MaximumLattice=140737488355328.0;

        /// <summary>
        /// 1 層の値。unit は Cell の中心の単位方向(球面上の原点の方向)、quadMeters はこの Cell の quad の弧長。
        /// shader が足す octave が無い、または格子番号が範囲外なら false(値は全部 0 = shader では無効)。
        /// </summary>
        public static bool TryEncodeLayer(PlanetAmplifiedHeightProvider layer,double unitX,double unitY,double unitZ,double quadMeters,
            out Vector4 a,out Vector4 b,out Vector4 c,out Vector4 d){
            a=b=c=d=default;
            if(layer==null||!(quadMeters>0)||!(layer.CutoffAmplitudeMeters>0)){return false;}
            int first=-1;
            for(int k=0;k<layer.Octaves;k++){
                if(layer.OctaveWavelength(k)<CoarsestQuads*quadMeters){first=k;break;}
            }
            if(first<0){return false;}
            double inverse=1.0/layer.OctaveWavelength(first);
            double radius=layer.RadiusMeters;
            if(!TrySplit(unitX*radius*inverse,out long ix,out float fx)||!TrySplit(unitY*radius*inverse,out long iy,out float fy)||
                !TrySplit(unitZ*radius*inverse,out long iz,out float fz)){
                return false;
            }
            uint seed=layer.Seed;
            a=new Vector4(Low(ix),High(ix),Low(iy),High(iy));
            b=new Vector4(Low(iz),High(iz),first,layer.Octaves-first);
            c=new Vector4(fx,fy,fz,seed&0xffffu);
            d=new Vector4((float)layer.OctaveWavelength(first),(float)layer.OctaveAmplitude(first),(float)Math.Pow(2.0,-layer.Hurst),seed>>16);
            return true;
        }

        /// <summary>48 ビットの 2 の補数の 24 ビットずつ(下位、上位)から整数へ(検証用。shader の PlanetNoiseDecode と同じ規則)。</summary>
        public static long Decode(float low,float high){
            long value=(long)(uint)low|((long)(uint)high<<24);
            if((value&(1L<<47))!=0){value|=unchecked((long)0xffff000000000000UL);}
            return value;
        }

        internal static float Low(long value)=>value&0xffffff;
        internal static float High(long value)=>(value>>24)&0xffffff;

        internal static bool TrySplit(double value,out long integer,out float fraction){
            integer=0;fraction=0;
            if(double.IsNaN(value)||double.IsInfinity(value)){return false;}
            double floor=Math.Floor(value);
            if(!(Math.Abs(floor)+1<MaximumLattice)){return false;}
            integer=(long)floor;
            fraction=(float)(value-floor);
            // float への丸めで 1 になったら、次の格子の 0 にする(shader の floor と同じ箱を指すように)。
            if(fraction>=1f){fraction=0f;integer+=1;}
            return true;
        }
    }
}
