using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// ビルド済みmeshの頂点を GPU に置くときの圧縮形式(20 byte。元は 32 byte)。位置は asset 全体の境界の中で 21 bit ずつ(約 200 万分割)、法線は八面体で 16 bit ずつ、UV は float のまま。
    /// 簡略化は元の頂点を選ぶだけで新しい位置を作らないので、頂点を 1 回だけ量子化すれば、どの段の cluster でも同じ位置になり、段の境目で割れない。
    /// 変換前の頂点(<see cref="VirtualGeometryPackedVertex"/>)は変換データ・CPU 側でそのまま持ち、GPU へ上げるときだけ圧縮する。
    /// </summary>
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal struct VirtualGeometryCompressedVertex{
        public const int Stride=20;
        /// <summary>位置の x・y・z を 21 bit ずつ並べた 63 bit の下位 32 bit と上位 32 bit。</summary>
        public uint PositionLow,PositionHigh;
        /// <summary>八面体法線の 2 成分を snorm16 で並べたもの(x が下位)。</summary>
        public uint Normal;
        /// <summary>UV の float のビット列。</summary>
        public uint UvX,UvY;
    }

    internal static class VirtualGeometryVertexCompression{
        private const int PositionBits=21;
        private const uint PositionMask=(1u<<PositionBits)-1u;
        private const float PositionMaximum=(float)PositionMask;

        /// <summary>復元に使う位置の下限と幅。幅が 0 の軸は 1 にする(0 割りを避ける)。</summary>
        public static void GetPositionRange(Bounds bounds,out Vector3 minimum,out Vector3 extent){
            // 境界の端の頂点が丸めで外へ出ないよう、少しだけ広げる。
            Vector3 padding=bounds.size*1e-5f+new Vector3(1e-6f,1e-6f,1e-6f);
            minimum=bounds.min-padding;
            extent=bounds.size+padding*2f;
            if(extent.x<=0f){extent.x=1f;}if(extent.y<=0f){extent.y=1f;}if(extent.z<=0f){extent.z=1f;}
        }

        public static VirtualGeometryCompressedVertex Encode(in VirtualGeometryPackedVertex vertex,Vector3 minimum,Vector3 extent){
            ulong x=Quantize((vertex.Position.x-minimum.x)/extent.x);
            ulong y=Quantize((vertex.Position.y-minimum.y)/extent.y);
            ulong z=Quantize((vertex.Position.z-minimum.z)/extent.z);
            ulong packed=x|(y<<PositionBits)|(z<<(PositionBits*2));
            return new VirtualGeometryCompressedVertex{
                PositionLow=(uint)(packed&0xFFFFFFFFul),PositionHigh=(uint)(packed>>32),
                Normal=EncodeNormal(vertex.Normal),
                UvX=unchecked((uint)BitConverter.SingleToInt32Bits(vertex.UV.x)),UvY=unchecked((uint)BitConverter.SingleToInt32Bits(vertex.UV.y))
            };
        }

        public static Vector3 DecodePosition(in VirtualGeometryCompressedVertex vertex,Vector3 minimum,Vector3 extent){
            ulong packed=((ulong)vertex.PositionHigh<<32)|vertex.PositionLow;
            float x=(packed&PositionMask)/PositionMaximum;
            float y=((packed>>PositionBits)&PositionMask)/PositionMaximum;
            float z=((packed>>(PositionBits*2))&PositionMask)/PositionMaximum;
            return new Vector3(minimum.x+extent.x*x,minimum.y+extent.y*y,minimum.z+extent.z*z);
        }

        public static Vector3 DecodeNormal(uint packed){
            float x=Mathf.Max((short)(packed&0xFFFFu)/32767f,-1f);
            float y=Mathf.Max((short)(packed>>16)/32767f,-1f);
            Vector3 normal=new Vector3(x,y,1f-Mathf.Abs(x)-Mathf.Abs(y));
            if(normal.z<0f){
                float nx=(1f-Mathf.Abs(normal.y))*(normal.x>=0f?1f:-1f);
                float ny=(1f-Mathf.Abs(normal.x))*(normal.y>=0f?1f:-1f);
                normal.x=nx;normal.y=ny;
            }
            return normal.normalized;
        }

        /// <summary>vertices の [offset, offset+count) を圧縮して destination の先頭から並べる。</summary>
        public static void Encode(VirtualGeometryPackedVertex[] vertices,int offset,int count,Vector3 minimum,Vector3 extent,VirtualGeometryCompressedVertex[] destination){
            for(int i=0;i<count;i++){destination[i]=Encode(in vertices[offset+i],minimum,extent);}
        }

        private static ulong Quantize(float normalized){
            if(!(normalized>0f)){return 0;}
            if(normalized>=1f){return PositionMask;}
            return (ulong)(normalized*PositionMaximum+0.5f);
        }

        private static uint EncodeNormal(Vector3 normal){
            float length=Mathf.Abs(normal.x)+Mathf.Abs(normal.y)+Mathf.Abs(normal.z);
            if(length<=1e-20f){return Pack(0f,0f);}
            float x=normal.x/length,y=normal.y/length;
            if(normal.z<0f){
                float nx=(1f-Mathf.Abs(y))*(x>=0f?1f:-1f);
                float ny=(1f-Mathf.Abs(x))*(y>=0f?1f:-1f);
                x=nx;y=ny;
            }
            return Pack(x,y);
        }

        private static uint Pack(float x,float y){
            ushort px=(ushort)(short)Mathf.Round(Mathf.Clamp(x,-1f,1f)*32767f);
            ushort py=(ushort)(short)Mathf.Round(Mathf.Clamp(y,-1f,1f)*32767f);
            return px|((uint)py<<16);
        }
    }
}
