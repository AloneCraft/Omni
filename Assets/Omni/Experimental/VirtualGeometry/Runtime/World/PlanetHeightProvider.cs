using System;

namespace VirtualGeometry.World{
    /// <summary>
    /// 惑星の地表の高さ(半径 R の球面からの高さ、m)の正本を CPU で返す。<see cref="PlanetHeightTerrainSource"/> は Cell の頂点をこの値で作り、
    /// 描く頂点と接地の問い合わせ(<see cref="PlanetTerrainContact"/>)が同じ値を使う(GPU に別の式を持たない)。
    /// 方向は惑星のローカル座標の単位ベクトル。spacingMeters はメッシュの間隔(この間隔で表せない短い波長を落とす帯域制限。0 は全帯域)。
    /// 同じ引数には常に同じ値を返すこと(Cell を作り直しても形が変わらない前提)。呼び出しは main thread から。
    /// </summary>
    public interface IPlanetHeightProvider{
        /// <summary>高さの絶対値の上界(m)。Cell の選択の bounds に含める。</summary>
        double MaximumAbsoluteHeightMeters{get;}
        double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters);
    }

    /// <summary>
    /// 頂点の法線に、形とは別の高さを使う供給元(形には入れるが、陰影は画素ごとに別に付ける細部を、法線へ二重に入れないため)。
    /// 実装しない供給元では、法線も形と同じ高さから求める。
    /// </summary>
    public interface IPlanetShadingHeightProvider:IPlanetHeightProvider{
        double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters);
    }

    /// <summary>
    /// 複数のスレッドから同時に呼べる高さの供給元（呼び出しが状態を変えない）。<see cref="PlanetHeightTerrainSource"/> は、これを実装する供給元の Cell をワーカースレッドで作る
    /// （WebGL などスレッドを使えない環境では main thread で、frame の予算内で作る）。
    /// </summary>
    public interface IThreadSafePlanetHeightProvider:IPlanetHeightProvider{
    }

    /// <summary>どこも高さ 0 の球。</summary>
    public sealed class PlanetZeroHeightProvider:IThreadSafePlanetHeightProvider,IPlanetHeightBoundsSource{
        public static readonly PlanetZeroHeightProvider Instance=new PlanetZeroHeightProvider();
        public double MaximumAbsoluteHeightMeters=>0;
        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>0;
        public bool TryGetHeightRange(in PlanetCellFrame frame,double spacing,out double minimum,out double maximum){minimum=maximum=0;return true;}
    }

    /// <summary>
    /// 基の高さ(実データなど)に、その帯域より短い波長の細部を足す(増幅)。細部は 3 次元の gradient noise の octave の和で、
    /// 遮断波長 <see cref="CutoffWavelengthMeters"/> の octave の振幅が <see cref="CutoffAmplitudeMeters"/>、波長が半分になるごとに振幅が 2^−H 倍
    /// (H は Hurst 指数 <see cref="Hurst"/>。月の表面の粗さは 0.8〜0.9 程度)。最も短い波長は <see cref="MinimumWavelengthMeters"/>。
    /// 帯域制限: 波長 λ の octave の重みは、λ がメッシュの間隔の 4 倍以上で 1、2 倍以下で 0、その間は滑らかにつなぐ(細かい Cell ほど octave が増える)。
    /// noise は球面上の点 R·方向 の座標で評価し、格子の番号は 64 ビットの整数で持つ(半径 10^9 m・波長 1 mm でも番号が潰れない)。
    /// </summary>
    public sealed partial class PlanetAmplifiedHeightProvider:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
        private readonly IPlanetHeightProvider basis;
        private readonly double radius;
        private readonly int octaves;
        private readonly double[] wavelengths;
        private readonly double[] amplitudes;
        private readonly uint[] seeds;

        public double CutoffWavelengthMeters{get;}
        public double CutoffAmplitudeMeters{get;}
        public double Hurst{get;}
        public double MinimumWavelengthMeters{get;}
        public int Octaves=>this.octaves;
        /// <summary>noise を評価する球の半径(m)と、octave の seed の元(GPU 版 PlanetGradientNoise.hlsl へ同じ値を渡すため)。</summary>
        public double RadiusMeters=>this.radius;
        public uint Seed{get;}
        /// <summary>増幅前の高さ。形を保ったまま、増幅層の陰影を画素側へ分離するための読み取り口。</summary>
        public IPlanetHeightProvider Basis=>this.basis;
        /// <summary>octave k の波長(m)、振幅(m)、seed。</summary>
        public double OctaveWavelength(int k)=>this.wavelengths[k];
        public double OctaveAmplitude(int k)=>this.amplitudes[k];
        public uint OctaveSeed(int k)=>this.seeds[k];
        /// <summary>複数のスレッドから同時に呼べるか（基の供給元も含めて）。</summary>
        public bool IsThreadSafe=>this.basis is IThreadSafePlanetHeightProvider safe&&(!(safe is PlanetAmplifiedHeightProvider amplified)||amplified.IsThreadSafe);
        /// <summary>細部の項の絶対値の上界(m)。</summary>
        public double DetailMaximumMeters{get;}
        public double MaximumAbsoluteHeightMeters=>this.basis.MaximumAbsoluteHeightMeters+this.DetailMaximumMeters;

        public PlanetAmplifiedHeightProvider(IPlanetHeightProvider basis,double radiusMeters,double cutoffWavelengthMeters,double cutoffAmplitudeMeters,
            double hurst,double minimumWavelengthMeters,uint seed){
            if(basis==null){throw new ArgumentNullException(nameof(basis));}
            if(!(radiusMeters>0)||double.IsInfinity(radiusMeters)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            if(!(cutoffWavelengthMeters>0)||double.IsInfinity(cutoffWavelengthMeters)){throw new ArgumentOutOfRangeException(nameof(cutoffWavelengthMeters));}
            if(!(cutoffAmplitudeMeters>=0)||double.IsInfinity(cutoffAmplitudeMeters)){throw new ArgumentOutOfRangeException(nameof(cutoffAmplitudeMeters));}
            if(!(hurst>0&&hurst<=1.5)){throw new ArgumentOutOfRangeException(nameof(hurst));}
            if(!(minimumWavelengthMeters>0)||minimumWavelengthMeters>cutoffWavelengthMeters){throw new ArgumentOutOfRangeException(nameof(minimumWavelengthMeters));}
            this.basis=basis;this.radius=radiusMeters;this.Seed=seed;
            this.CutoffWavelengthMeters=cutoffWavelengthMeters;this.CutoffAmplitudeMeters=cutoffAmplitudeMeters;this.Hurst=hurst;this.MinimumWavelengthMeters=minimumWavelengthMeters;
            int count=1+(int)Math.Floor(Math.Log(cutoffWavelengthMeters/minimumWavelengthMeters,2.0)+1e-9);
            this.octaves=count;
            this.wavelengths=new double[count];this.amplitudes=new double[count];this.seeds=new uint[count];
            double maximum=0;
            for(int k=0;k<count;k++){
                this.wavelengths[k]=cutoffWavelengthMeters*Math.Pow(2.0,-k);
                this.amplitudes[k]=cutoffAmplitudeMeters*Math.Pow(2.0,-hurst*k);
                this.seeds[k]=PlanetGradientNoise.Mix(seed+0x9e3779b9u*(uint)(k+1));
                maximum+=this.amplitudes[k]*PlanetGradientNoise.MaximumMagnitude;
            }
            this.DetailMaximumMeters=maximum;
        }

        /// <summary>波長 λ の octave の、メッシュの間隔 spacing での重み(0〜1)。spacing が 0 なら 1。</summary>
        public static double BandWeight(double wavelength,double spacing){
            if(!(spacing>0)){return 1;}
            double t=Math.Clamp((wavelength/spacing-2.0)/2.0,0.0,1.0);
            return t*t*(3.0-2.0*t);
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.basis.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters)+this.Detail(unitX,unitY,unitZ,spacingMeters,false);
        }

        /// <summary>法線に使う高さ。基の供給元が陰影用の高さを持てば、それに細部を足す。</summary>
        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double basisHeight=this.basis is IPlanetShadingHeightProvider shading?shading.SampleShadingHeightMeters(unitX,unitY,unitZ,spacingMeters):
                this.basis.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            return basisHeight+this.Detail(unitX,unitY,unitZ,spacingMeters,false);
        }

        /// <summary>細部の項だけ(帯域制限あり)。</summary>
        public double DetailMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>this.Detail(unitX,unitY,unitZ,spacingMeters,false);

        /// <summary>メッシュの間隔より短い波長の細部だけ(<see cref="DetailMeters"/> で落とした残り。画素ごとの陰影用、検証用)。</summary>
        public double ResidualDetailMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>this.Detail(unitX,unitY,unitZ,spacingMeters,true);

        private double Detail(double ux,double uy,double uz,double spacing,bool residual){
            if(!(this.CutoffAmplitudeMeters>0)){return 0;}
            double px=ux*this.radius,py=uy*this.radius,pz=uz*this.radius;
            double sum=0;
            for(int k=0;k<this.octaves;k++){
                double weight=BandWeight(this.wavelengths[k],spacing);
                if(residual){weight=1-weight;}
                if(weight<=0){continue;}
                double inverse=1.0/this.wavelengths[k];
                sum+=weight*this.amplitudes[k]*PlanetGradientNoise.Sample(px*inverse,py*inverse,pz*inverse,this.seeds[k]);
            }
            return sum;
        }
    }

    /// <summary>
    /// 3 次元の gradient noise(Perlin 型、quintic の補間)。格子の番号は 64 ビットの整数(床関数)、端数は double。値の範囲は ±<see cref="MaximumMagnitude"/>。
    /// hash は uint の演算だけ(GPU へ移すときも同じ値になる)。
    /// </summary>
    public static class PlanetGradientNoise{
        /// <summary>|値| の上界(12 方向の gradient で √3/… を超えない保守的な値)。</summary>
        public const double MaximumMagnitude=1.0;

        public static double Sample(double x,double y,double z,uint seed){
            double fx=Math.Floor(x),fy=Math.Floor(y),fz=Math.Floor(z);
            long ix=(long)fx,iy=(long)fy,iz=(long)fz;
            double tx=x-fx,ty=y-fy,tz=z-fz;
            double u=Fade(tx),v=Fade(ty),w=Fade(tz);
            double n000=Corner(ix,iy,iz,seed,tx,ty,tz),n100=Corner(ix+1,iy,iz,seed,tx-1,ty,tz);
            double n010=Corner(ix,iy+1,iz,seed,tx,ty-1,tz),n110=Corner(ix+1,iy+1,iz,seed,tx-1,ty-1,tz);
            double n001=Corner(ix,iy,iz+1,seed,tx,ty,tz-1),n101=Corner(ix+1,iy,iz+1,seed,tx-1,ty,tz-1);
            double n011=Corner(ix,iy+1,iz+1,seed,tx,ty-1,tz-1),n111=Corner(ix+1,iy+1,iz+1,seed,tx-1,ty-1,tz-1);
            double x00=n000+(n100-n000)*u,x10=n010+(n110-n010)*u,x01=n001+(n101-n001)*u,x11=n011+(n111-n011)*u;
            double y0=x00+(x10-x00)*v,y1=x01+(x11-x01)*v;
            // 12 方向の gradient の Perlin noise の最大値は約 1.0 なので、そのまま返す。
            return Math.Clamp(y0+(y1-y0)*w,-MaximumMagnitude,MaximumMagnitude);
        }

        private static double Fade(double t)=>t*t*t*(t*(t*6-15)+10);

        private static double Corner(long ix,long iy,long iz,uint seed,double dx,double dy,double dz){
            uint h=Hash(ix,iy,iz,seed);
            // Perlin の改良版の 12 方向(立方体の辺の中点)。
            switch(h%12u){
                case 0:return dx+dy;
                case 1:return -dx+dy;
                case 2:return dx-dy;
                case 3:return -dx-dy;
                case 4:return dx+dz;
                case 5:return -dx+dz;
                case 6:return dx-dz;
                case 7:return -dx-dz;
                case 8:return dy+dz;
                case 9:return -dy+dz;
                case 10:return dy-dz;
                default:return -dy-dz;
            }
        }

        public static uint Hash(long x,long y,long z,uint seed){
            uint h=seed;
            h=Mix(h^(uint)x);h=Mix(h^(uint)(x>>32));
            h=Mix(h^(uint)y);h=Mix(h^(uint)(y>>32));
            h=Mix(h^(uint)z);h=Mix(h^(uint)(z>>32));
            return h;
        }

        /// <summary>uint の混ぜ合わせ(lowbias32)。</summary>
        public static uint Mix(uint x){
            unchecked{
                x^=x>>16;x*=0x7feb352du;x^=x>>15;x*=0x846ca68bu;x^=x>>16;
                return x;
            }
        }
    }
}
