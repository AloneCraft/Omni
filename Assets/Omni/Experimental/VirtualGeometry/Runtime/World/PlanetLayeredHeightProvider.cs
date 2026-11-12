using System;
using System.Text;
using System.Security.Cryptography;

namespace VirtualGeometry.World{
    /// <summary>
    /// 基の高さへ掛ける重ね書きの式(基の重み・足す高さ・岩を置く重み)。高さ = <see cref="NaturalWeight"/> × 基の高さ + <see cref="OffsetHeightMeters"/>。
    /// </summary>
    public readonly struct PlanetHeightBlend{
        public readonly double NaturalWeight,OffsetHeightMeters,ScatterWeight;
        public PlanetHeightBlend(double naturalWeight,double offsetHeightMeters,double scatterWeight=1){
            if(!double.IsFinite(naturalWeight)||naturalWeight<0||naturalWeight>1||
                !double.IsFinite(offsetHeightMeters)||!double.IsFinite(scatterWeight)||scatterWeight<0||scatterWeight>1){
                throw new ArgumentOutOfRangeException(nameof(naturalWeight));
            }
            this.NaturalWeight=naturalWeight;this.OffsetHeightMeters=offsetHeightMeters;this.ScatterWeight=scatterWeight;
        }
        public static PlanetHeightBlend Identity=>new PlanetHeightBlend(1,0);
        public double Apply(double naturalHeight)=>this.NaturalWeight*naturalHeight+this.OffsetHeightMeters;
    }

    /// <summary>
    /// 天体の一部だけ高さを書き換える層(局所の実測、施設の地ならし、島など)。内容を変えたら <see cref="CacheIdentity"/> も変えること。
    /// 方向は天体のローカル座標の単位ベクトル。複数のスレッドから同時に呼ばれるので、状態を変えないこと。
    /// </summary>
    public interface IPlanetHeightOverride{
        string CacheIdentity{get;}
        double MaximumAbsoluteHeightMeters{get;}
        PlanetHeightBlend Sample(double unitX,double unitY,double unitZ);
    }

    /// <summary>
    /// 実データの細かさを知らせる層。その範囲では、実データが表せる長い波長の手続きの細部を足さない(<see cref="PlanetDetailBandSuppression"/>)。
    /// </summary>
    public interface IPlanetRealDataRegion{
        /// <summary>範囲の重み(0〜1。範囲の外は 0)と、実データが表せる最短の波長(m)。</summary>
        double SampleRegionWeight(double unitX,double unitY,double unitZ,out double resolvedWavelengthMeters);
    }

    /// <summary>
    /// 中心の方向と東の方向で決まる局所の長方形(東・北の弧長、m)を書き換える層。縁の feather の幅で滑らかに元へ戻す(縁の傾きは 0)。
    /// sample は東・北の弧長(m)からその場所の高さ(m)を返す関数で、寿命中に変わらず、複数のスレッドから同時に呼べること。
    /// </summary>
    public sealed class PlanetLocalHeightOverride:IPlanetHeightOverride,IPlanetRealDataRegion{
        private readonly double radius,halfEast,halfNorth,feather,resolvedWavelength;
        private readonly double cx,cy,cz,ex,ey,ez,nx,ny,nz;
        private readonly Func<double,double,double> sample;
        private readonly bool clearScatter;
        public string CacheIdentity{get;}
        public double MaximumAbsoluteHeightMeters{get;}
        public double RadiusMeters=>this.radius;

        /// <param name="radius">天体の基準半径(m)。弧長の尺度。</param>
        /// <param name="center">長方形の中心の方向(天体のローカル座標)。</param>
        /// <param name="east">東の方向(中心に直交していなくてよい。直交成分を使う)。</param>
        /// <param name="halfEast">東西の半幅(m)。</param>
        /// <param name="halfNorth">南北の半幅(m)。</param>
        /// <param name="feather">縁で元へ戻す幅(m)。</param>
        /// <param name="sample">東・北の弧長(m)→高さ(m)。</param>
        /// <param name="maximumAbsoluteHeightMeters">sample が返す高さの絶対値の上界(m)。超えたら例外。</param>
        /// <param name="contentHash">sample のデータの内容 hash(キャッシュの識別子へ入れる)。</param>
        /// <param name="clearScatter">true なら、書き換えた範囲に岩などを置かない(ScatterWeight を下げる)。</param>
        /// <param name="resolvedWavelengthMeters">実データが表せる最短の波長(m)。正の値なら、範囲の中ではこれより長い手続きの細部を足さない。0 なら知らせない。</param>
        public PlanetLocalHeightOverride(double radius,PlanetDouble3 center,PlanetDouble3 east,double halfEast,double halfNorth,double feather,
            Func<double,double,double> sample,double maximumAbsoluteHeightMeters,string contentHash,bool clearScatter,double resolvedWavelengthMeters=0){
            if(!double.IsFinite(radius)||radius<=0||!double.IsFinite(halfEast)||halfEast<=0||!double.IsFinite(halfNorth)||halfNorth<=0||
                Math.Max(halfEast,halfNorth)>=radius*Math.PI/2||!double.IsFinite(feather)||feather<=0||feather>Math.Min(halfEast,halfNorth)||
                !double.IsFinite(maximumAbsoluteHeightMeters)||maximumAbsoluteHeightMeters<0||!double.IsFinite(resolvedWavelengthMeters)||resolvedWavelengthMeters<0){
                throw new ArgumentOutOfRangeException(nameof(radius));
            }
            if(string.IsNullOrWhiteSpace(contentHash)){throw new ArgumentException("局所データの内容 hash が必要です。",nameof(contentHash));}
            PlanetDouble3 c=PlanetHeightClearance.Normalize(center);
            PlanetDouble3 e=PlanetHeightClearance.Normalize(east);
            PlanetDouble3 tangent=e-c*PlanetDouble3.Dot(e,c);
            if(Math.Sqrt(PlanetDouble3.Dot(tangent,tangent))<1e-12){throw new ArgumentOutOfRangeException(nameof(east),"中心と東は独立である必要があります。");}
            e=PlanetHeightClearance.Normalize(tangent);
            PlanetDouble3 n=PlanetDouble3.Cross(e,c);
            this.cx=c.X;this.cy=c.Y;this.cz=c.Z;this.ex=e.X;this.ey=e.Y;this.ez=e.Z;this.nx=n.X;this.ny=n.Y;this.nz=n.Z;
            this.radius=radius;this.halfEast=halfEast;this.halfNorth=halfNorth;this.feather=feather;
            this.sample=sample??throw new ArgumentNullException(nameof(sample));
            this.clearScatter=clearScatter;this.resolvedWavelength=resolvedWavelengthMeters;
            this.MaximumAbsoluteHeightMeters=maximumAbsoluteHeightMeters;
            this.CacheIdentity=FormattableString.Invariant($"planet-local-v1|{contentHash.Length}:{contentHash}|r={radius:R}|c={c.X:R},{c.Y:R},{c.Z:R}|e={e.X:R},{e.Y:R},{e.Z:R}|w={halfEast:R}|h={halfNorth:R}|f={feather:R}|max={maximumAbsoluteHeightMeters:R}|clear={clearScatter}|res={resolvedWavelengthMeters:R}");
        }

        /// <summary>方向の東・北の弧長(m)と、長方形の重み(0〜1)。裏側は重み 0。</summary>
        public double Locate(double unitX,double unitY,double unitZ,out double east,out double north){
            double length=Math.Sqrt(unitX*unitX+unitY*unitY+unitZ*unitZ);
            if(!double.IsFinite(length)||length<=0){throw new ArgumentOutOfRangeException(nameof(unitX));}
            unitX/=length;unitY/=length;unitZ/=length;
            double forward=unitX*this.cx+unitY*this.cy+unitZ*this.cz;
            east=north=0;
            if(forward<=0){return 0;}
            double e=unitX*this.ex+unitY*this.ey+unitZ*this.ez,n=unitX*this.nx+unitY*this.ny+unitZ*this.nz;
            east=Math.Atan2(e,forward)*this.radius;
            north=Math.Atan2(n,Math.Sqrt(e*e+forward*forward))*this.radius;
            double t=Math.Clamp(Math.Min(this.halfEast-Math.Abs(east),this.halfNorth-Math.Abs(north))/this.feather,0,1);
            return t*t*(3-2*t);
        }

        public PlanetHeightBlend Sample(double unitX,double unitY,double unitZ){
            double weight=this.Locate(unitX,unitY,unitZ,out double east,out double north);
            if(weight<=0){return PlanetHeightBlend.Identity;}
            double height=this.sample(east,north);
            if(!double.IsFinite(height)||Math.Abs(height)>this.MaximumAbsoluteHeightMeters){
                throw new InvalidOperationException("局所の高さが宣言した有限の範囲を超えています。");
            }
            return new PlanetHeightBlend(1-weight,weight*height,this.clearScatter?1-weight:1);
        }

        public double SampleRegionWeight(double unitX,double unitY,double unitZ,out double resolvedWavelengthMeters){
            resolvedWavelengthMeters=this.resolvedWavelength;
            if(!(this.resolvedWavelength>0)){return 0;}
            return this.Locate(unitX,unitY,unitZ,out _,out _);
        }
    }

    /// <summary>
    /// 基の高さ(natural)の上に、書き換えの層を順に重ねる。層の式は前から順に合成する(後の層が前の層の結果を書き換える)。
    /// 陰影用の高さ(<see cref="IPlanetShadingHeightProvider"/>)は、基の陰影用の高さへ同じ式を掛ける。
    /// 基は複数のスレッドから同時に呼べること(層も状態を持たないこと)。
    /// </summary>
    public sealed class PlanetLayeredHeightProvider:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
        private readonly IPlanetHeightProvider natural;
        private readonly IPlanetShadingHeightProvider naturalShading;
        private readonly IPlanetHeightOverride[] layers;
        public IPlanetHeightProvider Natural=>this.natural;
        public double MaximumAbsoluteHeightMeters{get;}
        /// <summary>基と層の組の識別子(キャッシュ用)。</summary>
        public string LayerHash{get;}
        public int LayerCount=>this.layers.Length;
        public IPlanetHeightOverride Layer(int index)=>this.layers[index];

        public PlanetLayeredHeightProvider(IPlanetHeightProvider natural,params IPlanetHeightOverride[] layers){
            this.natural=natural??throw new ArgumentNullException(nameof(natural));
            if(!(natural is IThreadSafePlanetHeightProvider)){throw new ArgumentException("基の高さは複数のスレッドから呼べる供給元である必要があります。",nameof(natural));}
            this.naturalShading=natural as IPlanetShadingHeightProvider;
            this.layers=(IPlanetHeightOverride[])(layers??throw new ArgumentNullException(nameof(layers))).Clone();
            var canonical=new StringBuilder("planet-layers-v1|").Append(this.layers.Length).Append('|');
            double bound=natural.MaximumAbsoluteHeightMeters;
            foreach(IPlanetHeightOverride layer in this.layers){
                if(layer==null||string.IsNullOrWhiteSpace(layer.CacheIdentity)||!double.IsFinite(layer.MaximumAbsoluteHeightMeters)||layer.MaximumAbsoluteHeightMeters<0){
                    throw new ArgumentException("層と、変わらない識別子・有限の高さの範囲が必要です。",nameof(layers));
                }
                canonical.Append(layer.CacheIdentity.Length).Append(':').Append(layer.CacheIdentity);
                // 層の式は 重み×下 + (1−重み)×層の高さ なので、絶対値は下と層の上界の大きい方を超えない。
                bound=Math.Max(bound,layer.MaximumAbsoluteHeightMeters);
            }
            this.MaximumAbsoluteHeightMeters=bound;
            using(var sha=SHA256.Create()){
                this.LayerHash=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical.ToString()))).Replace("-","").ToLowerInvariant();
            }
        }

        /// <summary>全ての層を合成した式。</summary>
        public PlanetHeightBlend SampleHeightBlend(double unitX,double unitY,double unitZ){
            double w=1,o=0,s=1;
            foreach(IPlanetHeightOverride layer in this.layers){
                PlanetHeightBlend blend=layer.Sample(unitX,unitY,unitZ);
                w*=blend.NaturalWeight;o=blend.Apply(o);s*=blend.ScatterWeight;
            }
            return new PlanetHeightBlend(w,o,s);
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            PlanetHeightBlend blend=this.SampleHeightBlend(unitX,unitY,unitZ);
            if(blend.NaturalWeight==0){return blend.OffsetHeightMeters;}
            return blend.Apply(this.natural.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters));
        }

        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            PlanetHeightBlend blend=this.SampleHeightBlend(unitX,unitY,unitZ);
            if(blend.NaturalWeight==0){return blend.OffsetHeightMeters;}
            double basis=this.naturalShading!=null?this.naturalShading.SampleShadingHeightMeters(unitX,unitY,unitZ,spacingMeters):
                this.natural.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            return blend.Apply(basis);
        }
    }

    /// <summary>
    /// 実データの範囲(<see cref="IPlanetRealDataRegion"/>)で、増幅の細部(<see cref="PlanetAmplifiedHeightProvider"/> の鎖)のうち、
    /// 実データが表せる長い波長の octave を引く(本物の起伏の上に偽の起伏を二重に足さない)。範囲の外では元の高さそのまま。
    /// 波長 λ の octave を引く割合は、範囲の重み × smoothstep((λ − 実データの波長) / 実データの波長)(λ が実データの波長の 2 倍以上で全部引く)。
    /// 増幅の部品そのものは変えない(GPU 生成と前もって帯域を選ぶ経路は増幅の部品を直接ほどくため)。
    /// </summary>
    public sealed class PlanetDetailBandSuppression:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
        private readonly IPlanetHeightProvider inner;
        private readonly IPlanetShadingHeightProvider innerShading;
        private readonly PlanetAmplifiedHeightProvider[] layers;
        private readonly IPlanetRealDataRegion[] regions;
        public IPlanetHeightProvider Inner=>this.inner;
        public double MaximumAbsoluteHeightMeters=>this.inner.MaximumAbsoluteHeightMeters;

        /// <param name="inner">増幅の部品の鎖(一番外側が増幅でなくてもよい。鎖の中の増幅の部品を全部対象にする)。</param>
        public PlanetDetailBandSuppression(IPlanetHeightProvider inner,params IPlanetRealDataRegion[] regions){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
            if(!(inner is IThreadSafePlanetHeightProvider)){throw new ArgumentException("内側は複数のスレッドから呼べる供給元である必要があります。",nameof(inner));}
            this.innerShading=inner as IPlanetShadingHeightProvider;
            this.regions=(IPlanetRealDataRegion[])(regions??throw new ArgumentNullException(nameof(regions))).Clone();
            var found=new System.Collections.Generic.List<PlanetAmplifiedHeightProvider>();
            for(IPlanetHeightProvider current=inner;current!=null;){
                if(current is PlanetAmplifiedHeightProvider amplified){found.Add(amplified);current=amplified.Basis;}
                else if(current is PlanetLayeredHeightProvider layered){current=layered.Natural;}
                else{break;}
            }
            this.layers=found.ToArray();
        }

        /// <summary>この方向で引く細部の高さ(m)。範囲の外では 0。</summary>
        public double SuppressedDetailMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double weight=0,resolved=0;
            foreach(IPlanetRealDataRegion region in this.regions){
                double w=region.SampleRegionWeight(unitX,unitY,unitZ,out double r);
                if(w>weight){weight=w;resolved=r;}
            }
            if(!(weight>0)||!(resolved>0)){return 0;}
            double sum=0;
            foreach(PlanetAmplifiedHeightProvider layer in this.layers){
                if(!(layer.CutoffAmplitudeMeters>0)){continue;}
                double radius=layer.RadiusMeters,px=unitX*radius,py=unitY*radius,pz=unitZ*radius;
                for(int k=0;k<layer.Octaves;k++){
                    double wavelength=layer.OctaveWavelength(k);
                    double t=Math.Clamp((wavelength-resolved)/resolved,0,1);
                    double share=t*t*(3-2*t);
                    if(!(share>0)){continue;}
                    double band=PlanetAmplifiedHeightProvider.BandWeight(wavelength,spacingMeters);
                    if(!(band>0)){continue;}
                    double inverse=1.0/wavelength;
                    sum+=share*band*layer.OctaveAmplitude(k)*PlanetGradientNoise.Sample(px*inverse,py*inverse,pz*inverse,layer.OctaveSeed(k));
                }
            }
            return weight*sum;
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>
            this.inner.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters)-this.SuppressedDetailMeters(unitX,unitY,unitZ,spacingMeters);

        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double basis=this.innerShading!=null?this.innerShading.SampleShadingHeightMeters(unitX,unitY,unitZ,spacingMeters):
                this.inner.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            return basis-this.SuppressedDetailMeters(unitX,unitY,unitZ,spacingMeters);
        }
    }

    /// <summary>
    /// 主の供給元が答えられない(NaN)方向だけ、予備の供給元で答える(読み込みを待つ間の接地・岩の問い合わせ用)。
    /// VG の Cell を作る供給元には使わないこと(届いていない場所を偽の高さで作らないため)。
    /// </summary>
    public sealed class PlanetFallbackHeightProvider:IThreadSafePlanetHeightProvider{
        private readonly IPlanetHeightProvider primary,fallback;
        public PlanetFallbackHeightProvider(IPlanetHeightProvider primary,IPlanetHeightProvider fallback){
            this.primary=primary??throw new ArgumentNullException(nameof(primary));
            this.fallback=fallback??throw new ArgumentNullException(nameof(fallback));
        }
        public double MaximumAbsoluteHeightMeters=>Math.Max(this.primary.MaximumAbsoluteHeightMeters,this.fallback.MaximumAbsoluteHeightMeters);
        /// <summary>この方向で予備を使うか(主の供給元が NaN を返すか。診断用)。</summary>
        public bool UsesFallback(double unitX,double unitY,double unitZ,double spacingMeters)=>double.IsNaN(this.primary.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters));
        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double height=this.primary.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            return double.IsNaN(height)?this.fallback.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters):height;
        }
    }
}
