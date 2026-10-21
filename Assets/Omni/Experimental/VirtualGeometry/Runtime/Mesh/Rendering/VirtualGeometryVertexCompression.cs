using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// ビルド済みmeshの頂点を GPU に置くときの圧縮形式(元は 32 byte)。位置は asset 全体の境界の中で 21 bit ずつ(約 200 万分割)、法線は八面体で 16 bit ずつ。
    /// UV は asset 全体の UV の範囲(最小と幅)が <see cref="VirtualGeometryVertexCompression.MaximumPackedUvExtent"/> 以下なら、その範囲の中で 16 bit ずつに詰めて頂点を 16 byte にする。
    /// 範囲が広い(タイルしている)か、範囲を持たない archive は float のまま 20 byte。どちらの形かは asset ごとに決まり、GPU の buffer は 1 word ずつの配列(1 頂点が 4 または 5 word)。
    /// 簡略化は元の頂点を選ぶだけで新しい位置を作らないので、頂点を 1 回だけ量子化すれば、どの段の cluster でも同じ位置になり、段の境目で割れない。
    /// 変換前の頂点(<see cref="VirtualGeometryPackedVertex"/>)は変換データ・CPU 側でそのまま持ち、GPU へ上げるときだけ圧縮する。
    /// </summary>
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal struct VirtualGeometryCompressedVertex{
        /// <summary>UV を float のまま持つ形(PositionLow、PositionHigh、Normal、UvX、UvY)の 1 頂点の byte 数。UV を詰めた形は <see cref="VirtualGeometryVertexCompression.VertexBytes"/>。</summary>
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
        public const uint PositionMask=(1u<<PositionBits)-1u;
        private const float PositionMaximum=(float)PositionMask;
        /// <summary>UV を 16 bit ずつに詰めてよい範囲の幅の上限。幅 2 で刻みは 3e-5(8192 の texture で 0.25 texel 未満)。</summary>
        public const float MaximumPackedUvExtent=2f;
        private const float UvMaximum=65535f;

        /// <summary>1 頂点の word 数(UV を詰めた形が 4、float のままが 5)。</summary>
        public static int VertexWords(bool uvPacked)=>uvPacked?4:5;
        public static int VertexBytes(bool uvPacked)=>VertexWords(uvPacked)*4;
        /// <summary>UV の範囲の幅から、詰めた形にしてよいか。幅が 0(範囲を持たない)・非有限・広すぎるなら false。</summary>
        /// <summary>UV の範囲の幅が、16 bit の格子で持ってよい大きさか(archive の UV の持ち方。検証用の固定 <see cref="VirtualGeometryDiagnostics.ForceFloatUv"/> の影響を受けない)。</summary>
        public static bool IsPackableExtent(float uvExtent)=>uvExtent>0f&&uvExtent<=MaximumPackedUvExtent;
        public static bool CanPackUv(float uvExtent)=>IsPackableExtent(uvExtent)&&!VirtualGeometryDiagnostics.ForceFloatUv;

        /// <summary>全頂点の UV を含む正方形の範囲(最小と幅)。UV が非有限なら幅 0(詰めない)。</summary>
        public static void GetUvRange(VirtualGeometryPackedVertex[] vertices,out Vector2 minimum,out float extent){
            minimum=Vector2.zero;extent=0f;
            if(vertices==null||vertices.Length==0){return;}
            Vector2 low=new Vector2(float.PositiveInfinity,float.PositiveInfinity),high=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
            for(int i=0;i<vertices.Length;i++){
                Vector2 uv=vertices[i].UV;
                if(!float.IsFinite(uv.x)||!float.IsFinite(uv.y)){return;}
                low=Vector2.Min(low,uv);high=Vector2.Max(high,uv);
            }
            float width=Mathf.Max(high.x-low.x,high.y-low.y);
            if(!float.IsFinite(width)){return;}
            minimum=low;extent=width;
        }

        public static uint QuantizeUv(float value,float minimum,float extent){
            float normalized=(value-minimum)/extent;
            if(!(normalized>0f)){return 0u;}
            if(normalized>=1f){return (uint)UvMaximum;}
            return (uint)(normalized*UvMaximum+0.5f);
        }

        /// <summary>UV の 1 成分を格子の値から復元する。</summary>
        public static float DequantizeUv(uint quantized,float minimum,float extent)=>minimum+extent*(quantized/UvMaximum);

        /// <summary>位置を asset 共通の 21 bit 格子の整数にする(<see cref="Encode(in VirtualGeometryPackedVertex,Vector3,Vector3)"/> と同じ丸め)。</summary>
        public static void QuantizePosition(Vector3 position,Vector3 minimum,Vector3 extent,out uint x,out uint y,out uint z){
            x=(uint)Quantize((position.x-minimum.x)/extent.x);y=(uint)Quantize((position.y-minimum.y)/extent.y);z=(uint)Quantize((position.z-minimum.z)/extent.z);
        }

        /// <summary><see cref="DecodePosition"/> と同じ式で、格子の整数から位置を復元する。</summary>
        public static Vector3 DequantizePosition(uint x,uint y,uint z,Vector3 minimum,Vector3 extent){
            return new Vector3(minimum.x+extent.x*(x/PositionMaximum),minimum.y+extent.y*(y/PositionMaximum),minimum.z+extent.z*(z/PositionMaximum));
        }

        /// <summary>法線を八面体の 2 成分([-1, 1])にする。長さが 0 なら (0, 0)。</summary>
        public static void EncodeOctahedral(Vector3 normal,out float x,out float y){
            float length=Mathf.Abs(normal.x)+Mathf.Abs(normal.y)+Mathf.Abs(normal.z);
            if(length<=1e-20f){x=0f;y=0f;return;}
            x=normal.x/length;y=normal.y/length;
            if(normal.z<0f){
                float nx=(1f-Mathf.Abs(y))*(x>=0f?1f:-1f);
                float ny=(1f-Mathf.Abs(x))*(y>=0f?1f:-1f);
                x=nx;y=ny;
            }
        }

        public static Vector3 DecodeOctahedral(float x,float y){
            Vector3 normal=new Vector3(x,y,1f-Mathf.Abs(x)-Mathf.Abs(y));
            if(normal.z<0f){
                float nx=(1f-Mathf.Abs(normal.y))*(normal.x>=0f?1f:-1f);
                float ny=(1f-Mathf.Abs(normal.x))*(normal.y>=0f?1f:-1f);
                normal.x=nx;normal.y=ny;
            }
            return normal.normalized;
        }

        /// <summary>詰めた UV(x が下位 16 bit)を復元する。</summary>
        public static Vector2 DecodeUv(uint packed,Vector2 minimum,float extent){
            return new Vector2(minimum.x+extent*((packed&0xFFFFu)/UvMaximum),minimum.y+extent*((packed>>16)/UvMaximum));
        }

        /// <summary>
        /// vertices の [offset, offset+count) を圧縮し、destination の先頭から 1 頂点 <see cref="VertexWords"/> word ずつ並べる。
        /// uvPacked なら UV は uvMinimum からの幅 uvExtent の中で 16 bit ずつ(x が下位)、そうでなければ float の bit 列。
        /// </summary>
        public static void EncodeWords(VirtualGeometryPackedVertex[] vertices,int offset,int count,Vector3 minimum,Vector3 extent,bool uvPacked,Vector2 uvMinimum,float uvExtent,uint[] destination){
            int words=VertexWords(uvPacked);
            for(int i=0;i<count;i++){
                VirtualGeometryCompressedVertex vertex=Encode(in vertices[offset+i],minimum,extent);
                int at=i*words;
                destination[at]=vertex.PositionLow;destination[at+1]=vertex.PositionHigh;destination[at+2]=vertex.Normal;
                if(uvPacked){
                    Vector2 uv=vertices[offset+i].UV;
                    destination[at+3]=QuantizeUv(uv.x,uvMinimum.x,uvExtent)|(QuantizeUv(uv.y,uvMinimum.y,uvExtent)<<16);
                }else{
                    destination[at+3]=vertex.UvX;destination[at+4]=vertex.UvY;
                }
            }
        }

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
