using System;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 空のブラックホールの像の基準モデル（試験専用の CPU 版）。Shaders/Common/AsteriaBlackHole.hlsl の AsteriaBlackHoleSky と同じ流れの式を double で書いたもので、
    /// 円盤の乱流の筋（AsteriaBhPattern の 0.9·turbulence 項）だけを省く。製品の Runtime には置かない。試験が次のために使う。
    /// (1) 表と式が Python の基準実装（仕様/Asteria/blackhole/。git の外）と一致すること、
    /// (2) HLSL を GPU で評価した値がこのモデルと一致すること（AsteriaBlackHoleShaderContractTests。HLSL の式の誤りを検出する）、
    /// (3) 像の全放射の積分 J(el) の表（AsteriaBlackHoleImage.FluxTable）が像と合うこと。
    /// 形状 I_shape は「円盤の最大強度 = 1」の単位（無次元）。円盤の全放射輝度は g⁴ F(r)/F_peak、F(r) = r⁻³ (1 − √(3/r))、g = √(1 − 3/(2r)) / (1 − Ω b cos(el) sin α)。
    /// 面内角の幾何: 光線が円盤面を k 回目に横切る面内角は φ_k = kπ − δ、δ = atan2(sin el, cos el cos α)（α は像の上から右へ測った方位。el &lt; 0 は cos α の符号を反転）。
    /// </summary>
    internal static class AsteriaBlackHoleReference{
        /// <summary>F(r) の最大（r = 49/12 = 4.083）の逆数。HLSL の AsteriaBhFluxPeakInverse と同じ値（試験が HLSL の文字列と比べる）。</summary>
        public static readonly double FluxPeakInverse=1.0/FluxRaw(49.0/12.0);
        /// <summary>コロナ（円盤の最大強度 = 1 の単位）: b = 0 での明るさ、広がり（Rs）、色温度（K。演出の色。物理の色は輝度温度 T_peak × corona^(1/4)）。</summary>
        public const double CoronaGain=0.02;
        public const double CoronaScale=5.0;
        public const double CoronaTemperature=12000.0;
        /// <summary>円盤の見かけの回転（Omega_K に掛ける）と、模様の剛体回転の半径（Rs）。</summary>
        public const double TimeScale=0.33;
        public const double PatternRadius=6.0;
        /// <summary>フレアのホットスポット（半径 Rs、初期の方位 rad、ln r の幅、方位の幅 rad）と、強さ 1 のときの中心の上乗せ（倍）。</summary>
        public static readonly double[][] FlareSpots={new[]{6.0,0.9,0.12,0.28},new[]{9.5,3.9,0.10,0.22}};
        public const double FlareGain=6.0;
        /// <summary>背景の星をずらす範囲（ψ）。25° までは完全に、45° までに滑らかに 0 へ。</summary>
        public static readonly double LensFadeStart=25.0*Math.PI/180.0;
        public static readonly double LensFadeEnd=45.0*Math.PI/180.0;
        /// <summary>放射の上限（HLSL の AsteriaBhOutputLimit）。</summary>
        public const double OutputLimit=30000.0;

        public static double FluxRaw(double r)=>Math.Max(1.0-Math.Sqrt(3.0/r),0.0)/(r*r*r);

        /// <summary>F(r) / F_peak（最大 1）。</summary>
        public static double FluxShape(double r)=>FluxRaw(r)*FluxPeakInverse;

        public static double Smoothstep(double a,double b,double x){
            double t=Math.Clamp((x-a)/(b-a),0.0,1.0);
            return t*t*(3.0-2.0*t);
        }

        /// <summary>円盤の不透明度。内縁（ISCO）と外縁で滑らかに 0 へ落とし、縁の画素のちらつきを防ぐ。</summary>
        public static double DiscOpacity(double r){
            return Smoothstep(AsteriaBlackHoleLens.DiscInnerRadius,AsteriaBlackHoleLens.DiscInnerRadius+0.3,r)
                *(1.0-Smoothstep(AsteriaBlackHoleLens.DiscOuterRadius-0.5,AsteriaBlackHoleLens.DiscOuterRadius+1.0,r));
        }

        /// <summary>円軌道の角速度（c/Rs。GM/c² = 1/2 なので Ω = √(1/(2r³))）。</summary>
        public static double OmegaKepler(double r)=>Math.Sqrt(0.5/(r*r*r));

        /// <summary>見かけの角速度（<see cref="TimeScale"/> × Ω_K）。</summary>
        public static double OmegaVisual(double r)=>TimeScale*OmegaKepler(r);

        /// <summary>
        /// g = ν_obs/ν_em = √(1 − 3/(2r)) / (1 − spin Ω λ)、λ = L_z/E = b cos(el) sin α。spin = +1 なら像の右（sin α &gt; 0）の側が近づく側（g が大きい）。
        /// </summary>
        public static double Redshift(double r,double b,double cosElevation,double sinAlpha,double spin){
            return Math.Sqrt(Math.Max(1.0-1.5/r,1e-6))/Math.Max(1.0-spin*OmegaKepler(r)*b*cosElevation*sinAlpha,0.05);
        }

        /// <summary>コロナ（像の面での淡い霞。影の内側は 0）。</summary>
        public static double Corona(double b){
            double outside=Smoothstep(AsteriaBlackHoleLens.CriticalImpactParameter*0.98,AsteriaBlackHoleLens.CriticalImpactParameter*1.25,b);
            double fade=1.0-Smoothstep(0.6*AsteriaBlackHoleLens.ImpactMax,AsteriaBlackHoleLens.ImpactMax,b);
            double x=b/CoronaScale;
            return CoronaGain*outside*fade/(1.0+x*x*x);
        }

        /// <summary>逆数半径の表の双線形補間（GPU の線形補間と同じ。tb・phi/PhiMax を 0..1 に収め、texel の中心が格子点）。table は行 = φ、列 = b。</summary>
        public static double SampleInverseRadius(float[] table,double tb,double phi){
            int nx=AsteriaBlackHoleLens.ImpactCount,ny=AsteriaBlackHoleLens.PhiCount;
            double x=Math.Clamp(tb,0.0,1.0)*(nx-1);
            double y=Math.Clamp(phi/AsteriaBlackHoleLens.PhiMax,0.0,1.0)*(ny-1);
            int x0=Math.Min((int)Math.Floor(x),nx-2),y0=Math.Min((int)Math.Floor(y),ny-2);
            double fx=x-x0,fy=y-y0;
            double a=table[y0*nx+x0],b=table[y0*nx+x0+1],c=table[(y0+1)*nx+x0],d=table[(y0+1)*nx+x0+1];
            return a*(1-fx)*(1-fy)+b*fx*(1-fy)+c*(1-fx)*fy+d*fx*fy;
        }

        /// <summary>全偏向角の表の補間（HLSL の AsteriaBhDeflection と同じ。b が表の下端（b_c + 5e-4）より内側なら先頭の値）。</summary>
        public static double SampleDeflection(float[] table,double b){
            double s=Math.Asinh((Math.Max(b,AsteriaBlackHoleLens.CriticalImpactParameter+AsteriaBlackHoleLens.DeflectionImpactOffset)-AsteriaBlackHoleLens.CriticalImpactParameter)/AsteriaBlackHoleLens.AxisWidth);
            double d0=AsteriaBlackHoleLens.DeflectionAxisMin,d1=AsteriaBlackHoleLens.DeflectionAxisMax;
            double x=Math.Clamp((s-d0)/(d1-d0),0.0,1.0)*(AsteriaBlackHoleLens.DeflectionCount-1);
            int i0=Math.Min((int)Math.Floor(x),AsteriaBlackHoleLens.DeflectionCount-2);
            double f=x-i0;
            return table[i0]*(1-f)+table[i0+1]*f;
        }

        /// <summary>色の表の補間（HLSL の AsteriaBhChroma と同じ。ln T で一様な表を線形補間。T は 1,000〜40,000 K に収める）。</summary>
        public static void SampleChroma(float[] table,double temperature,out double r,out double g,out double b){
            double lnMin=Math.Log(AsteriaBlackHoleColor.TemperatureMin),lnMax=Math.Log(AsteriaBlackHoleColor.TemperatureMax);
            double x=Math.Clamp((Math.Log(Math.Clamp(temperature,AsteriaBlackHoleColor.TemperatureMin,AsteriaBlackHoleColor.TemperatureMax))-lnMin)/(lnMax-lnMin),0.0,1.0)*(AsteriaBlackHoleColor.Count-1);
            int i0=Math.Min((int)Math.Floor(x),AsteriaBlackHoleColor.Count-2);
            double f=x-i0;
            r=table[i0*3]*(1-f)+table[(i0+1)*3]*f;
            g=table[i0*3+1]*(1-f)+table[(i0+1)*3+1]*f;
            b=table[i0*3+2]*(1-f)+table[(i0+1)*3+2]*f;
        }

        /// <summary>
        /// 物理の色の表の補間（HLSL の AsteriaBhChromaPhysical と同じ）。表は色の 1/8 乗を ln T で一様に格納してあり（300〜40,000 K、512 点）、線形補間してから 8 乗する。T は 1 K 以上にし、表の範囲に収める。
        /// </summary>
        public static void SampleChromaPhysical(float[] table,double temperature,out double r,out double g,out double b){
            double lnMin=Math.Log(AsteriaBlackHoleColor.PhysicalTemperatureMin),lnMax=Math.Log(AsteriaBlackHoleColor.PhysicalTemperatureMax);
            double x=Math.Clamp((Math.Log(Math.Max(temperature,1.0))-lnMin)/(lnMax-lnMin),0.0,1.0)*(AsteriaBlackHoleColor.PhysicalCount-1);
            int i0=Math.Min((int)Math.Floor(x),AsteriaBlackHoleColor.PhysicalCount-2);
            double f=x-i0;
            r=Math.Pow(table[i0*3]*(1-f)+table[(i0+1)*3]*f,AsteriaBlackHoleColor.PhysicalRoot);
            g=Math.Pow(table[i0*3+1]*(1-f)+table[(i0+1)*3+1]*f,AsteriaBlackHoleColor.PhysicalRoot);
            b=Math.Pow(table[i0*3+2]*(1-f)+table[(i0+1)*3+2]*f,AsteriaBlackHoleColor.PhysicalRoot);
        }

        /// <summary>
        /// 画素（衝突径数 b、像の方位 alpha）の光線が円盤面を 1・2・3 回目に横切る半径（Rs）を radii[0..2] へ、面内角を phis[0..2] へ。
        /// 横切らない（呑み込まれる・逃げ去る）は半径 1e4。
        /// </summary>
        public static void CrossingRadii(double b,double alpha,double elevationRad,float[] table,double[] radii,double[] phis){
            double effective=Math.Abs(AsteriaBlackHoleImage.EffectiveElevation(elevationRad));
            double sinEl=Math.Sin(effective);
            double cosEl=Math.Cos(effective);
            double cosAlpha=Math.Cos(alpha)*(elevationRad<0?-1.0:1.0);
            double delta=Math.Atan2(sinEl,cosEl*cosAlpha);
            double tb=AsteriaBlackHoleLens.ImpactToCoordinate(Math.Clamp(b,AsteriaBlackHoleLens.ImpactMin,AsteriaBlackHoleLens.ImpactMax));
            for(int k=1;k<=3;k++){
                double phi=k*Math.PI-delta;
                double u=SampleInverseRadius(table,tb,phi);
                radii[k-1]=u>1e-4?1.0/u:1e4;
                phis[k-1]=phi;
            }
        }

        /// <summary>
        /// 円盤の面放射に掛ける模様（渦巻きと、フレアのホットスポット）。HLSL の AsteriaBhPattern から乱流の筋を除いたもの（乱流が 0 になる画素でだけ HLSL と一致する）。
        /// r は Rs、phiD は円盤面内の方位。
        /// </summary>
        public static double Pattern(double r,double phiD,double time,double flare,double spin){
            double twoPi=2.0*Math.PI;
            double turns=spin*OmegaVisual(PatternRadius)*time/twoPi;
            double ph=phiD-twoPi*(turns-Math.Floor(turns));
            double lnR=Math.Log(r);
            double arm=0.5+0.5*Math.Cos(2.0*(ph-1.8*(lnR-Math.Log(5.0))));
            double multiplier=1.0+0.30*(arm-0.5);
            double spot=0.0;
            foreach(double[] s in FlareSpots){
                double turnsSpot=spin*OmegaVisual(s[0])*time/twoPi;
                double pf=s[1]+twoPi*(turnsSpot-Math.Floor(turnsSpot));
                double dl=(lnR-Math.Log(s[0]))/s[2];
                double dp=WrapPi(phiD-pf)/s[3];
                spot+=Math.Exp(-0.5*(dl*dl+dp*dp));
            }
            return Math.Max(multiplier,0.05)*(1.0+flare*FlareGain*spot);
        }

        private static double WrapPi(double x)=>x-2.0*Math.PI*Math.Floor((x+Math.PI)/(2.0*Math.PI));

        /// <summary>
        /// 可視の帯（偽色）の画素値（HLSL の AsteriaBhBandColor）。radiance は画素値の単位の全放射輝度 B（0 以下なら 0）、temperature は局所の輝度温度 T_loc（K）。
        /// 輝度 L = L_ref (B / B_ref)^γ、色 = 物理の色の表の chroma(clamp(m T_loc, T_min, T_max)) を輝度（Rec.709 の重み）で割ったもの、画素値 = L × 色。
        /// </summary>
        public static void BandColor(float[] chromaPhysical,double radiance,double temperature,out double r,out double g,out double b){
            r=g=b=0.0;
            if(radiance<=0.0){return;}
            double luminance=AsteriaBlackHoleColor.BandLuminance*Math.Pow(radiance/AsteriaBlackHoleColor.BandReference,AsteriaBlackHoleColor.BandExponent);
            double displayTemperature=Math.Clamp(temperature*AsteriaBlackHoleColor.BandTemperatureGain,AsteriaBlackHoleColor.BandTemperatureMin,AsteriaBlackHoleColor.BandTemperatureMax);
            SampleChromaPhysical(chromaPhysical,displayTemperature,out double cr,out double cg,out double cb);
            double[] w=AsteriaBlackHoleColor.BandLuminanceWeights;
            double y=w[0]*cr+w[1]*cg+w[2]*cb;
            r=luminance*cr/y;g=luminance*cg/y;b=luminance*cb/y;
        }

        /// <summary>空の 1 方向の基準モデルの条件（HLSL の global の値に相当）。</summary>
        internal sealed class SkyConditions{
            /// <summary>観測者の円盤面からの仰角（rad。符号つき。大きさ 1° 未満は 1° の像）。</summary>
            public double ElevationRadians=6.0*Math.PI/180.0;
            /// <summary>+1 なら像の右が近づく側。</summary>
            public double Spin=1.0;
            public double TimeSeconds;
            public double Flare;
            /// <summary>画素値の倍率 scale（露出込み）。</summary>
            public double Scale=1.0;
            public double PeakTemperature=8000.0;
            /// <summary>true なら HLSL と同じ模様とフレア（乱流の筋を除く）、false なら模様なし（全放射の形状 I_shape）。</summary>
            public bool Pattern;
            /// <summary>true なら物理の色（HLSL の _AsteriaBlackHole3.w = 1）: 物理の色の表（ChromaPhysical）を引き、コロナの色温度は輝度温度 T_peak × corona^(1/4)。false なら従来の表（Chroma）とコロナ 12,000 K。</summary>
            public bool PhysicalColor;
            /// <summary>
            /// true なら可視の帯（偽色。HLSL の _AsteriaBlackHole3.w = 2）。PhysicalColor も true にする（物理の色の表を引く）。放射は <see cref="BandColor"/>（Scale は全放射輝度 B の換算にだけ使い、出力にはもう一度掛けない）。
            /// </summary>
            public bool VisibleBand;
            /// <summary>
            /// 表（AsteriaBlackHoleTables の配列）。Deflection が null なら背景のずらしを行わない。色（Red・Green・Blue）は、PhysicalColor なら ChromaPhysical、そうでなければ Chroma を引き、
            /// 引く表が null なら色を求めない。
            /// </summary>
            public float[] InverseRadius,Deflection,Chroma,ChromaPhysical;

            internal bool HasChroma{
                get{
                    if(this.PhysicalColor){return this.ChromaPhysical!=null;}
                    return this.Chroma!=null;
                }
            }

            /// <summary>色温度 T の色の表の値（物理の色なら物理の表、そうでなければ従来の表）。</summary>
            internal void SampleColor(double temperature,out double r,out double g,out double b){
                if(this.PhysicalColor){SampleChromaPhysical(this.ChromaPhysical,temperature,out r,out g,out b);}
                else{SampleChroma(this.Chroma,temperature,out r,out g,out b);}
            }
        }

        /// <summary>基準モデルの結果。Right・Up・Forward は背景を引く方向の、ブラックホールの基底（right = cross(up, n)、up、n）の成分。</summary>
        internal struct SkyResult{
            public double Red,Green,Blue;
            /// <summary>全放射の形状 I_shape（色の表を掛ける前。円盤の最大強度 = 1。Scale は掛けない）。</summary>
            public double Shape;
            /// <summary>背景の見える割合（影の内側と円盤の裏は 0）。</summary>
            public double Mask;
            public double Right,Up,Forward;
            /// <summary>円盤の乱流の筋が効く度合い（0 で HLSL と一致する。円盤の画素の大きさが十分大きいと 0）。</summary>
            public double TurbulenceWeight;
        }

        /// <summary>
        /// 空の 1 方向（画素の方向とブラックホールの方向のなす角 psi、像の方位 alpha）のブラックホールの層。HLSL の AsteriaBlackHoleSky と同じ流れ。
        /// pixelAngle は画素 1 つの角度（rad）。影の縁の縁取りと、乱流を平均へ落とす度合いに使う。
        /// </summary>
        public static SkyResult Sky(double psi,double alpha,double pixelAngle,SkyConditions c){
            double sinPsi=Math.Sin(psi),cosPsi=Math.Cos(psi);
            double sinA=Math.Sin(alpha),cosA=Math.Cos(alpha);
            var result=new SkyResult{Mask=1.0,Right=sinPsi*sinA,Up=sinPsi*cosA,Forward=cosPsi};
            if(psi>LensFadeEnd){return result;}
            double observer=AsteriaBlackHoleLens.ObserverDistance;
            double toImpact=observer/Math.Sqrt(1.0-1.0/observer);
            double b=toImpact*sinPsi;
            if(c.Deflection!=null&&b<AsteriaBlackHoleLens.DeflectionImpactMax){
                double phiTotal=Math.PI-psi+SampleDeflection(c.Deflection,b);
                double sPerp=Math.Sin(phiTotal);
                double w=1.0-Smoothstep(LensFadeStart,LensFadeEnd,psi);
                double right=result.Right+(sPerp*sinA-result.Right)*w;
                double up=result.Up+(sPerp*cosA-result.Up)*w;
                double forward=result.Forward+(-Math.Cos(phiTotal)-result.Forward)*w;
                double length=Math.Sqrt(right*right+up*up+forward*forward);
                result.Right=right/length;result.Up=up/length;result.Forward=forward/length;
            }
            if(b>=AsteriaBlackHoleLens.ImpactMax){return result;}
            double footprint=pixelAngle*toImpact;
            double effective=Math.Abs(AsteriaBlackHoleImage.EffectiveElevation(c.ElevationRadians));
            double sEl=Math.Max(Math.Abs(Math.Sin(effective)),1.7e-4),cEl=Math.Cos(effective);
            var radii=new double[3];
            var phis=new double[3];
            CrossingRadii(b,alpha,c.ElevationRadians,c.InverseRadius,radii,phis);
            double cosAe=cosA*(c.ElevationRadians<0?-1.0:1.0);
            double transmittance=1.0,shape=0.0,red=0.0,green=0.0,blue=0.0,turbulence=0.0;
            for(int k=0;k<3;k++){
                if(transmittance<=0.002){break;}
                double r=radii[k];
                double a=DiscOpacity(r);
                if(a>0.0){
                    double phi=phis[k];
                    double sinPhi=Math.Sin(phi),cosPhi=Math.Cos(phi);
                    double phiD=Math.Atan2(cEl*cosPhi-sEl*cosAe*sinPhi,sinA*sinPhi);
                    double g=Redshift(r,b,cEl,sinA,c.Spin);
                    double flux=FluxShape(r);
                    double pattern=1.0;
                    if(c.Pattern){
                        pattern=Pattern(r,phiD,c.TimeSeconds,c.Flare,c.Spin);
                        double sFoot=Math.Max(sEl,0.05);
                        double footprintR=footprint*Math.Sqrt(Math.Cos(phiD)*Math.Cos(phiD)+Math.Sin(phiD)*Math.Sin(phiD)/(sFoot*sFoot));
                        turbulence=Math.Max(turbulence,Math.Clamp(1.0-footprintR*14.0/Math.Max(r,1.0),0.0,1.0));
                    }
                    double intensity=g*g*g*g*flux*pattern;
                    shape+=transmittance*a*intensity;
                    if(c.HasChroma){
                        double temperature=c.PeakTemperature*g*Math.Sqrt(Math.Sqrt(Math.Max(flux*pattern,1e-8)));
                        if(c.VisibleBand){
                            BandColor(c.ChromaPhysical,c.Scale*intensity,temperature,out double br,out double bg,out double bb);
                            red+=transmittance*a*br;green+=transmittance*a*bg;blue+=transmittance*a*bb;
                        }else{
                            c.SampleColor(temperature,out double cr,out double cg,out double cb);
                            red+=transmittance*a*intensity*cr;green+=transmittance*a*intensity*cg;blue+=transmittance*a*intensity*cb;
                        }
                    }
                }
                transmittance*=1.0-a;
            }
            double corona=Corona(b);
            shape+=corona*transmittance;
            if(c.HasChroma){
                // コロナの色温度: 物理の色は輝度温度 T_peak × corona^(1/4)、従来は 12,000 K 固定
                double coronaTemperature=CoronaTemperature;
                if(c.PhysicalColor){coronaTemperature=c.PeakTemperature*Math.Sqrt(Math.Sqrt(corona));}
                if(c.VisibleBand){
                    BandColor(c.ChromaPhysical,c.Scale*corona*AsteriaBlackHoleColor.BandCorona,coronaTemperature,out double br,out double bg,out double bb);
                    red+=transmittance*br;green+=transmittance*bg;blue+=transmittance*bb;
                }else{
                    c.SampleColor(coronaTemperature,out double cr,out double cg,out double cb);
                    red+=corona*transmittance*cr;green+=corona*transmittance*cg;blue+=corona*transmittance*cb;
                }
            }
            double shadow=Smoothstep(-0.5,0.5,(b-AsteriaBlackHoleLens.CriticalImpactParameter)/Math.Max(footprint,1e-6));
            result.Mask=transmittance*shadow;
            result.Shape=shape;
            // 可視の帯（偽色）の rgb は画素値そのもの（Scale は B の換算に使い済み）
            double outputScale=c.VisibleBand?1.0:c.Scale;
            result.Red=Math.Min(red*outputScale,OutputLimit);result.Green=Math.Min(green*outputScale,OutputLimit);result.Blue=Math.Min(blue*outputScale,OutputLimit);
            result.TurbulenceWeight=turbulence;
            return result;
        }

        /// <summary>
        /// 画素の全放射の形状 I_shape（模様なし・フレアなし。円盤の最大強度 = 1）。psi は画素の方向とブラックホールの方向のなす角（rad）。
        /// 手前の像が奥の像を隠し（前から合成）、コロナは円盤を通り抜けた分だけ足します。
        /// </summary>
        public static double ShapeIntensity(double psi,double alpha,double elevationRad,float[] table,double spin=1.0){
            var conditions=new SkyConditions{ElevationRadians=elevationRad,Spin=spin,InverseRadius=table};
            return Sky(psi,alpha,0.0,conditions).Shape;
        }

        /// <summary>J(el) を像から数値積分します（極座標の中点則。視野は ψ &lt; ψ_max = asin(b_max √(1−1/r_o)/r_o)）。</summary>
        public static double FluxIntegralNumeric(double elevationDeg,float[] table,int psiCount,int alphaCount){
            double elevation=elevationDeg*Math.PI/180.0;
            double psiMax=AsteriaBlackHoleLens.AngleFromImpact(AsteriaBlackHoleLens.ImpactMax,AsteriaBlackHoleLens.ObserverDistance);
            double dpsi=psiMax/psiCount,dalpha=2.0*Math.PI/alphaCount;
            double total=0.0;
            for(int i=0;i<psiCount;i++){
                double psi=(i+0.5)*dpsi;
                double ring=0.0;
                for(int j=0;j<alphaCount;j++){
                    ring+=ShapeIntensity(psi,(j+0.5)*dalpha,elevation,table);
                }
                total+=ring*Math.Sin(psi)*dpsi*dalpha;
            }
            return total;
        }
    }
}
