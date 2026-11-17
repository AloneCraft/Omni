using System;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>
    /// 侵食されたような起伏(格子より短い波長の、決定論の細部)。ノイズを長い波長から短い波長へ重ねるとき、それまでに重ねた分の傾きを覚えておき、
    /// 急な所ほど次の細かい起伏を小さくする(傾きで細部を弱める重ね方)。急な斜面の細部が削られ、なめらかな谷と鋭い尾根になる。
    /// 振幅の規則は以前の細部(PlanetAmplifiedHeightProvider)と同じ: 遮断波長で <c>amplitude</c>、波長が半分になるごとに 2^−H 倍。
    /// 傾きは、その波長より長い成分だけから求める。メッシュの間隔で短い波長を落としても(粗い Cell)、残る長い波長の形は細かい Cell と同じ。
    /// 同じ引数には常に同じ値を返し、複数のスレッドから呼べる。
    /// </summary>
    public sealed class EarthErodedRelief{
        /// <summary>傾きで細部を弱める強さ(細部の振幅 ÷ (1 + 強さ × 傾き²))。</summary>
        /// 8 なら、傾き 0.35(19 度)で半分、0.58(30 度)で約 4 分の 1。
        public const double ErosionStrength=8.0;

        private readonly double radius;
        private readonly double[] wavelengths,amplitudes;
        private readonly uint[] seeds;

        /// <summary>細部の絶対値の上界(m。振幅の和。弱めた分は含めない)。</summary>
        public double MaximumMeters{get;}

        public EarthErodedRelief(double radiusMeters,double cutoffWavelengthMeters,double cutoffAmplitudeMeters,double hurst,double minimumWavelengthMeters,uint seed){
            if(!(radiusMeters>0)||!(cutoffWavelengthMeters>0)||!(minimumWavelengthMeters>0)){throw new ArgumentOutOfRangeException();}
            this.radius=radiusMeters;
            int count=0;
            for(double l=cutoffWavelengthMeters;l>=minimumWavelengthMeters;l*=0.5){count++;}
            this.wavelengths=new double[count];this.amplitudes=new double[count];this.seeds=new uint[count];
            double wavelength=cutoffWavelengthMeters,maximum=0;
            for(int k=0;k<count;k++){
                this.wavelengths[k]=wavelength;
                this.amplitudes[k]=cutoffAmplitudeMeters*Math.Pow(wavelength/cutoffWavelengthMeters,hurst);
                this.seeds[k]=EarthGroundScatterModel.Mix(seed^(0x9E3779B9u*(uint)(k+1)));
                maximum+=this.amplitudes[k]*MaximumNoise;
                wavelength*=0.5;
            }
            this.MaximumMeters=maximum;
        }

        /// <summary>単位方向の細部(m)。spacingMeters はメッシュの間隔(それより短い波長は落とす。0 なら全部)。</summary>
        public double DetailMeters(double ux,double uy,double uz,double spacingMeters)=>this.DetailMeters(ux,uy,uz,spacingMeters,1,0,0,0);

        /// <summary>
        /// 単位方向の細部(m)。scale は振幅に掛ける強さ(0〜1)。slopeX/Y/Z は、細部を足す前の地形の傾き(m/m、3 次元のベクトル。地面に垂直な成分は無視する)。
        /// 元の地形が急な所では、最初の波長から細部が弱まる。
        /// </summary>
        public double DetailMeters(double ux,double uy,double uz,double spacingMeters,double scale,double slopeX,double slopeY,double slopeZ){
            double px=ux*this.radius,py=uy*this.radius,pz=uz*this.radius;
            double sum=0,gx=slopeX,gy=slopeY,gz=slopeZ;
            for(int k=0;k<this.wavelengths.Length;k++){
                double weight=PlanetAmplifiedHeightProvider.BandWeight(this.wavelengths[k],spacingMeters);
                // 波長は短くなる一方で、重みも減る一方なので、0 になったら後は全部 0
                if(weight<=0){break;}
                double inverse=1.0/this.wavelengths[k];
                double n=Noise(px*inverse,py*inverse,pz*inverse,this.seeds[k],out double dx,out double dy,out double dz);
                double radial=gx*ux+gy*uy+gz*uz;
                double slope2=Math.Max(0,gx*gx+gy*gy+gz*gz-radial*radial);
                double damp=1.0/(1.0+ErosionStrength*slope2);
                double a=scale*weight*this.amplitudes[k]*damp;
                sum+=a*n;
                // 傾き(m/m): 振幅 × ノイズの微分 ÷ 波長
                gx+=a*dx*inverse;gy+=a*dy*inverse;gz+=a*dz*inverse;
            }
            return sum;
        }

        /// <summary>|値| の上界(この gradient の向きの集合と quintic の補間で、1 を超えない)。</summary>
        public const double MaximumNoise=1.0;

        /// <summary>
        /// 3 次元の gradient noise(Perlin 型、quintic の補間)と、その解析的な微分。格子の番号は 64 ビットの整数(床関数)、端数は double。
        /// 角の勾配は 12 方向(立方体の辺の中点)。
        /// </summary>
        public static double Noise(double x,double y,double z,uint seed,out double dx,out double dy,out double dz){
            double fx=Math.Floor(x),fy=Math.Floor(y),fz=Math.Floor(z);
            long ix=(long)fx,iy=(long)fy,iz=(long)fz;
            double tx=x-fx,ty=y-fy,tz=z-fz;
            double ux=Fade(tx),uy=Fade(ty),uz=Fade(tz);
            double dux=FadeDerivative(tx),duy=FadeDerivative(ty),duz=FadeDerivative(tz);
            Gradient(ix,iy,iz,seed,out double gax,out double gay,out double gaz);
            Gradient(ix+1,iy,iz,seed,out double gbx,out double gby,out double gbz);
            Gradient(ix,iy+1,iz,seed,out double gcx,out double gcy,out double gcz);
            Gradient(ix+1,iy+1,iz,seed,out double gdx,out double gdy,out double gdz);
            Gradient(ix,iy,iz+1,seed,out double gex,out double gey,out double gez);
            Gradient(ix+1,iy,iz+1,seed,out double gfx,out double gfy,out double gfz);
            Gradient(ix,iy+1,iz+1,seed,out double ggx,out double ggy,out double ggz);
            Gradient(ix+1,iy+1,iz+1,seed,out double ghx,out double ghy,out double ghz);
            double va=gax*tx+gay*ty+gaz*tz;
            double vb=gbx*(tx-1)+gby*ty+gbz*tz;
            double vc=gcx*tx+gcy*(ty-1)+gcz*tz;
            double vd=gdx*(tx-1)+gdy*(ty-1)+gdz*tz;
            double ve=gex*tx+gey*ty+gez*(tz-1);
            double vf=gfx*(tx-1)+gfy*ty+gfz*(tz-1);
            double vg=ggx*tx+ggy*(ty-1)+ggz*(tz-1);
            double vh=ghx*(tx-1)+ghy*(ty-1)+ghz*(tz-1);
            double k1=vb-va,k2=vc-va,k3=ve-va,k4=va-vb-vc+vd,k5=va-vc-ve+vg,k6=va-vb-ve+vf,k7=-va+vb+vc-vd+ve-vf-vg+vh;
            double value=va+ux*k1+uy*k2+uz*k3+ux*uy*k4+uy*uz*k5+uz*ux*k6+ux*uy*uz*k7;
            // 微分 = 角の勾配の補間 + 補間の重みの微分 × 値の差
            dx=Lerp(gax,gbx,gcx,gdx,gex,gfx,ggx,ghx,ux,uy,uz)+dux*(k1+uy*k4+uz*k6+uy*uz*k7);
            dy=Lerp(gay,gby,gcy,gdy,gey,gfy,ggy,ghy,ux,uy,uz)+duy*(k2+ux*k4+uz*k5+ux*uz*k7);
            dz=Lerp(gaz,gbz,gcz,gdz,gez,gfz,ggz,ghz,ux,uy,uz)+duz*(k3+uy*k5+ux*k6+ux*uy*k7);
            return Math.Clamp(value,-MaximumNoise,MaximumNoise);
        }

        private static double Lerp(double a,double b,double c,double d,double e,double f,double g,double h,double ux,double uy,double uz){
            return a+ux*(b-a)+uy*(c-a)+uz*(e-a)+ux*uy*(a-b-c+d)+uy*uz*(a-c-e+g)+uz*ux*(a-b-e+f)+ux*uy*uz*(-a+b+c-d+e-f-g+h);
        }

        private static double Fade(double t)=>t*t*t*(t*(t*6-15)+10);
        private static double FadeDerivative(double t)=>30*t*t*(t*(t-2)+1);

        private static void Gradient(long ix,long iy,long iz,uint seed,out double x,out double y,out double z){
            uint h=EarthGroundScatterModel.Mix(EarthGroundScatterModel.Mix(EarthGroundScatterModel.Mix(seed^(uint)ix)^(uint)iy)^(uint)iz)%12u;
            switch(h){
                case 0:x=1;y=1;z=0;return;
                case 1:x=-1;y=1;z=0;return;
                case 2:x=1;y=-1;z=0;return;
                case 3:x=-1;y=-1;z=0;return;
                case 4:x=1;y=0;z=1;return;
                case 5:x=-1;y=0;z=1;return;
                case 6:x=1;y=0;z=-1;return;
                case 7:x=-1;y=0;z=-1;return;
                case 8:x=0;y=1;z=1;return;
                case 9:x=0;y=-1;z=1;return;
                case 10:x=0;y=1;z=-1;return;
                default:x=0;y=-1;z=-1;return;
            }
        }
    }
}
