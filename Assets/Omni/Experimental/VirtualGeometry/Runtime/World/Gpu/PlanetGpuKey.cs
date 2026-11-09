using System;
using System.Runtime.InteropServices;

namespace VirtualGeometry.World{
    /// <summary>structured buffer用の96 bit×2座標。演算は32 bit wordで行い、floatへ変換しない。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct PlanetGpuKey:IEquatable<PlanetGpuKey>{
        public const int Stride=32;
        public readonly uint X0,X1,X2,Y0,Y1,Y2,Meta,Reserved;
        public int Face=>(int)(Meta&7);
        public int Level=>(int)((Meta>>3)&127);
        public PlanetGpuKey(uint x0,uint x1,uint x2,uint y0,uint y1,uint y2,uint meta,uint reserved=0){
            X0=x0;X1=x1;X2=x2;Y0=y0;Y1=y1;Y2=y2;Meta=meta;Reserved=reserved;
        }
        public static PlanetGpuKey FromKey(PlanetCellKey key)=>new PlanetGpuKey((uint)key.X.Low,(uint)(key.X.Low>>32),key.X.High,(uint)key.Y.Low,(uint)(key.Y.Low>>32),key.Y.High,(uint)(key.Face|(key.Level<<3)));
        public bool IsCanonical=>Reserved==0&&(Meta&~1023u)==0&&Face<6&&Level<=96&&Within(X0,X1,X2,Level)&&Within(Y0,Y1,Y2,Level);
        private static bool Within(uint a,uint b,uint c,int level){
            if(level==96){return true;}
            if(level>=64){return c<(1u<<(level-64));}
            if(level>=32){return c==0&&b<(1u<<(level-32));}
            return c==0&&b==0&&a<(1u<<level);
        }
        public PlanetCellKey ToKey(){
            if(!IsCanonical){throw new InvalidOperationException("Noncanonical GPU key.");}
            return new PlanetCellKey(Face,Level,new PlanetCellCoordinate(((ulong)X1<<32)|X0,X2),new PlanetCellCoordinate(((ulong)Y1<<32)|Y0,Y2));
        }
        public PlanetGpuKey Child(int quadrant){
            if(!IsCanonical||Level==96){throw new InvalidOperationException("Cannot subdivide this GPU key.");}
            if((uint)quadrant>3){throw new ArgumentOutOfRangeException(nameof(quadrant));}
            return new PlanetGpuKey((X0<<1)|(uint)(quadrant&1),(X1<<1)|(X0>>31),(X2<<1)|(X1>>31),
                (Y0<<1)|(uint)(quadrant>>1),(Y1<<1)|(Y0>>31),(Y2<<1)|(Y1>>31),(uint)(Face|((Level+1)<<3)));
        }
        public PlanetGpuKey Parent(){
            if(!IsCanonical||Level==0){throw new InvalidOperationException("This GPU key has no parent.");}
            return new PlanetGpuKey((X0>>1)|(X1<<31),(X1>>1)|(X2<<31),X2>>1,(Y0>>1)|(Y1<<31),(Y1>>1)|(Y2<<31),Y2>>1,(uint)(Face|((Level-1)<<3)));
        }
        private static void Shift(uint a,uint b,uint c,int amount,out uint x,out uint y,out uint z){
            int words=amount>>5,bits=amount&31;
            uint p=words==0?a:words==1?b:words==2?c:0,q=words==0?b:words==1?c:0,r=words==0?c:0;
            if(bits==0){x=p;y=q;z=r;return;}
            x=(p>>bits)|(q<<(32-bits));y=(q>>bits)|(r<<(32-bits));z=r>>bits;
        }
        public bool Contains(PlanetGpuKey other){
            if(!IsCanonical||!other.IsCanonical||Face!=other.Face||Level>other.Level){return false;}
            Shift(other.X0,other.X1,other.X2,other.Level-Level,out uint x0,out uint x1,out uint x2);
            Shift(other.Y0,other.Y1,other.Y2,other.Level-Level,out uint y0,out uint y1,out uint y2);
            return X0==x0&&X1==x1&&X2==x2&&Y0==y0&&Y1==y1&&Y2==y2;
        }
        public uint Hash32(){
            unchecked{
                uint h=2166136261u;
                h=(h^X0)*16777619u;h=(h^X1)*16777619u;h=(h^X2)*16777619u;
                h=(h^Y0)*16777619u;h=(h^Y1)*16777619u;h=(h^Y2)*16777619u;h=(h^Meta)*16777619u;
                h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;return h^(h>>16);
            }
        }
        public bool Equals(PlanetGpuKey other)=>X0==other.X0&&X1==other.X1&&X2==other.X2&&Y0==other.Y0&&Y1==other.Y1&&Y2==other.Y2&&Meta==other.Meta&&Reserved==other.Reserved;
        public override bool Equals(object other)=>other is PlanetGpuKey key&&Equals(key);
        public override int GetHashCode()=>unchecked((int)Hash32());
    }
}
