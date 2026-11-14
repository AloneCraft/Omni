using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>位置unorm16×3、八面体法線unorm16×2、補助flag16 bit。UVは格子から復元する。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetPackedTerrainVertex{
        public const int Stride=12;
        public uint A,B,C;
        public ushort Flags=>(ushort)(C>>16);
    }
    /// <summary>slot相対の量子化領域。絶対惑星座標には使わない。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetPackedTerrainBounds{
        public const int Stride=32;
        public Vector4 Minimum,Extent;
        public bool IsValid=>Finite(Minimum)&&Finite(Extent)&&Extent.x>=0&&Extent.y>=0&&Extent.z>=0&&Minimum.w==0&&Extent.w==0&&
            Finite(new Vector4(Minimum.x+Extent.x,Minimum.y+Extent.y,Minimum.z+Extent.z,0));
        private static bool Finite(Vector4 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z)&&float.IsFinite(v.w);
    }
    /// <summary>12 Bの形式を検証するCPU参照。GPU pool/生成への接続は別途行う。</summary>
    public static class PlanetPackedTerrainCodec{
        private static uint Quantize(float value)=>(uint)MathF.Floor(MathF.Min(1,MathF.Max(0,value))*65535f+.5f);
        private static float Sign(float value)=>value<0?-1f:1f;
        private static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        public static bool TryPack(Vector3 position,Vector3 normal,in PlanetPackedTerrainBounds bounds,ushort flags,out PlanetPackedTerrainVertex vertex){
            vertex=default;if(!bounds.IsValid||!Finite(position)||!Finite(normal)){return false;}
            Vector3 minimum=bounds.Minimum,extent=bounds.Extent,maximum=minimum+extent;
            if(position.x<minimum.x||position.y<minimum.y||position.z<minimum.z||position.x>maximum.x||position.y>maximum.y||position.z>maximum.z){return false;}
            float largest=MathF.Max(MathF.Abs(normal.x),MathF.Max(MathF.Abs(normal.y),MathF.Abs(normal.z)));if(!(largest>0)){return false;}
            normal/=largest;float inv=1f/(MathF.Abs(normal.x)+MathF.Abs(normal.y)+MathF.Abs(normal.z));Vector2 oct=new Vector2(normal.x*inv,normal.y*inv);
            if(normal.z<0){float x=oct.x,y=oct.y;oct=new Vector2((1-MathF.Abs(y))*Sign(x),(1-MathF.Abs(x))*Sign(y));}
            uint xq=Quantize(extent.x==0?0:(position.x-minimum.x)/extent.x),yq=Quantize(extent.y==0?0:(position.y-minimum.y)/extent.y),zq=Quantize(extent.z==0?0:(position.z-minimum.z)/extent.z);
            uint nx=Quantize(oct.x*.5f+.5f),ny=Quantize(oct.y*.5f+.5f);
            vertex=new PlanetPackedTerrainVertex{A=xq|(yq<<16),B=zq|(nx<<16),C=ny|((uint)flags<<16)};return true;
        }
        public static bool TryUnpack(in PlanetPackedTerrainVertex vertex,in PlanetPackedTerrainBounds bounds,out Vector3 position,out Vector3 normal){
            position=default;normal=default;if(!bounds.IsValid){return false;}
            const float inverse=1f/65535f;
            Vector3 minimum=bounds.Minimum,extent=bounds.Extent;
            position=minimum+Vector3.Scale(extent,new Vector3((vertex.A&65535u)*inverse,(vertex.A>>16)*inverse,(vertex.B&65535u)*inverse));
            float x=(vertex.B>>16)*inverse*2-1,y=(vertex.C&65535u)*inverse*2-1;normal=new Vector3(x,y,1-MathF.Abs(x)-MathF.Abs(y));
            if(normal.z<0){normal.x=(1-MathF.Abs(y))*Sign(x);normal.y=(1-MathF.Abs(x))*Sign(y);}
            normal/=MathF.Sqrt(Vector3.Dot(normal,normal));return Finite(position)&&Finite(normal);
        }
    }
}
