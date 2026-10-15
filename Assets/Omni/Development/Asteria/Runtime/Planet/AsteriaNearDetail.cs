using System;

namespace Omni.Asteria{
    /// <summary>
    /// 地面の近接の細部（Virtual Object の R3）の CPU 側の約束と、シェーダー（Shaders/Common/AsteriaNearDetail.hlsl）の式の鏡。
    /// 模様は天体座標の位置の周期的な 3 次元値ノイズで、周期は <see cref="Period"/>。惑星の半径の座標を float にすると 0.5 m 刻みになるので、
    /// カメラの位置を周期で割った余りを倍精度で求めて渡し（<see cref="Offset"/>）、画素のカメラ相対の位置を足して使う。
    /// 周期で繰り返すので、余りが周期の境で変わっても模様は動かない。
    /// </summary>
    public static class AsteriaNearDetail{
        /// <summary>模様の周期（m）。格子の大きさ（256 m から 3.9 mm まで、4 倍ずつ細かくする 9 段）の整数倍で、float の余りが µm 単位で表せる大きさ。</summary>
        public const double Period=4096;

        /// <summary>格子の大きさ（m）。</summary>
        public static readonly double[] Cells={256.0,64.0,16.0,4.0,1.0,0.25,0.0625,0.015625,0.00390625};

        /// <summary>座標を周期で割った余り（0 以上 Period 未満）。</summary>
        public static double Offset(double coordinate){
            double r=coordinate-Math.Floor(coordinate/Period)*Period;
            // 浮動小数の丸めで Period ちょうどになるのを防ぐ
            return r>=Period?0:r;
        }

        /// <summary>
        /// 周期的な値ノイズ [0,1)（シェーダーの AsteriaNearNoise の値と同じ式）。p は周期で繰り返す位置（m）、cell は格子の大きさ（m。Period の約数）。
        /// </summary>
        public static double Noise(double px,double py,double pz,double cell,uint seed){
            double qx=px/cell,qy=py/cell,qz=pz/cell;
            double fx0=Math.Floor(qx),fy0=Math.Floor(qy),fz0=Math.Floor(qz);
            double fx=qx-fx0,fy=qy-fy0,fz=qz-fz0;
            double wx=fx*fx*(3-2*fx),wy=fy*fy*(3-2*fy),wz=fz*fz*(3-2*fz);
            long n=Math.Max((long)Math.Round(Period/cell),1);
            long ix=Wrap((long)fx0,n),iy=Wrap((long)fy0,n),iz=Wrap((long)fz0,n);
            double total=0;
            for(int dz=0;dz<2;dz++){
                for(int dy=0;dy<2;dy++){
                    for(int dx=0;dx<2;dx++){
                        uint h=AsteriaHash.Hash4((uint)((ix+dx)%n),(uint)((iy+dy)%n),(uint)((iz+dz)%n),seed);
                        double w=(dx==1?wx:1-wx)*(dy==1?wy:1-wy)*(dz==1?wz:1-wz);
                        total+=AsteriaHash.Unit(h)*w;
                    }
                }
            }
            return total;
        }

        private static long Wrap(long i,long n)=>((i%n)+n)%n;
    }
}
