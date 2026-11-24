using Unity.Mathematics;

namespace PcgWfc{
    /// <summary>どこでも同じ値を返す場。</summary>
    public struct ConstantField:IScalarField{
        public float Value;
        public ConstantField(float value){Value=value;}
        public float Sample(double3 world)=>Value;
    }

    /// <summary>
    /// 値ノイズ(XZ 平面)。整数の格子点ごとにハッシュから 0〜1 の値を決め、なめらかにつなぐ。
    /// 格子の番号は double の切り捨てで決めるので、同じ位置なら区画によらず同じ値になる。
    /// </summary>
    public struct ValueNoiseField:IScalarField{
        public ulong Seed;
        /// <summary>格子の間隔(配置の空間の単位)。</summary>
        public double Scale;
        public ValueNoiseField(ulong seed,double scale){Seed=seed;Scale=scale;}
        public float Sample(double3 world){
            double x=world.x/Scale,z=world.z/Scale;
            double fx=math.floor(x),fz=math.floor(z);
            long ix=(long)fx,iz=(long)fz;
            float tx=Smooth((float)(x-fx)),tz=Smooth((float)(z-fz));
            float a=Corner(ix,iz),b=Corner(ix+1,iz),c=Corner(ix,iz+1),d=Corner(ix+1,iz+1);
            return math.lerp(math.lerp(a,b,tx),math.lerp(c,d,tx),tz);
        }
        private float Corner(long x,long z)=>PcgHash.Unit(PcgHash.Hash(Seed,PcgHash.Bits(x),PcgHash.Bits(z)));
        private static float Smooth(float t)=>t*t*(3f-2f*t);
    }

    /// <summary>円の中で 1、外で 0 を返す場(XZ 平面)。「置かない範囲」「上書きの範囲」の見本。</summary>
    public struct CircleMaskField:IScalarField{
        public double2 Center;
        public double Radius;
        public CircleMaskField(double2 center,double radius){Center=center;Radius=radius;}
        public float Sample(double3 world){
            double dx=world.x-Center.x,dz=world.z-Center.y;
            return dx*dx+dz*dz<Radius*Radius?1f:0f;
        }
    }
}
