using System;

namespace Omni.CosmicScale{
    /// <summary>
    /// 2周目（光速に近い旅）の特殊相対論の式（純関数）。速度は光速比 β、向きはカメラの系（右 +X、上 +Y、前 +Z）か、ワールドの軸のどちらかで揃えます。
    /// 光の向き n は「光の進む向き」（見る向きの逆）。観測者は静止系（銀河の系）に対して β で動きます。
    /// 旅の解釈: 旅行者の固有時は実時間で、1 フレームの変位 Δx から固有速度 w = |Δx| / dt を求めます。物理の速さは w / √(c² + w²) で、
    /// 太陽系より外ではほぼ光速になり、物理どおりに描くと前方は1点、後方は暗闇になります。そこで見た目の β は、ラピディティを上限つきで圧縮します
    /// （2026-10-05 のユーザー判断「見かけの速さを上限付き β へ写す」）。外の時間は物理どおり γ dt = √(dt² + (|Δx| / c)²) 進みます。
    /// </summary>
    public static class CosmicRelativity{
        public const double SpeedOfLight=299792458;
        /// <summary>
        /// 見た目の β の上限と、上限に達する速さ（光速の何倍の固有速度か）と、圧縮の曲がり方（η_d = atanh(上限)·min(η / η_上限, 1)^指数）。
        /// 指数は、月〜地球の場面（固有速度 光速の約 37 倍）で β ≈ 0.15 になる値です。以前の tanh(η / 8) では月の場面で β ≈ 0.6 になり、
        /// 広い画角から集めた空の淡い光で画面がかすんだ（2026-10-05 のユーザー判断「太陽系の場面は効果を弱める」）。天の川より外（光速の 1 億倍以上）は上限。
        /// </summary>
        public const double DisplayBetaMax=0.9,FullSpeedRatio=1e8,DisplayExponent=1.53;
        /// <summary>
        /// 静止系の画面を描く縦の半画角の tan の上限（65°）。前進すると静止系の広い範囲が画面へ縮むので、描く画角を広げます。
        /// これを超える β は、収まる最大の β まで下げます（<see cref="LimitBeta"/>）。
        /// </summary>
        public static readonly double MaxRestTanHalf=Math.Tan(65*Math.PI/180);
        /// <summary>画面の縁の各辺の標本数（静止系の画角の見積もり）と、その余白の割合（標本の間の膨らみと、双線形の読み取りのため）。</summary>
        public const int EdgeSamples=16;
        public const double RestMargin=1.03;

        public static double Gamma(double beta)=>1/Math.Sqrt(Math.Max(1-beta*beta,1e-300));

        /// <summary>観測者の系の光の進む向き <paramref name="n"/> を、静止系へ（観測者は静止系に対して <paramref name="beta"/> で動く）。</summary>
        public static CosmicVector ObserverToRest(CosmicVector n,CosmicVector beta){
            double b2=CosmicVector.Dot(beta,beta);
            if(b2<1e-24){return n;}
            double gamma=1/Math.Sqrt(1-b2);
            CosmicVector bhat=beta/Math.Sqrt(b2);
            // CosmicPlungeShading.hlsl の光行差と同じ式（雨粒の系 → 静止系）。
            return ((n+beta*gamma+bhat*((gamma-1)*CosmicVector.Dot(n,bhat)))/(gamma*(1+CosmicVector.Dot(beta,n)))).Normalized;
        }

        /// <summary>静止系の光の進む向きを観測者の系へ（逆変換 = −β のローレンツ変換）。</summary>
        public static CosmicVector RestToObserver(CosmicVector n,CosmicVector beta)=>ObserverToRest(n,-beta);

        /// <summary>
        /// ドップラー因子 D = ν_観測 / ν_放射。<paramref name="view"/> は観測者の系の見る向き（光源の方向）。D = 1 / (γ (1 − β·view))。
        /// 進む向きを見ると γ(1 + β)（青方偏移）、反対を見ると γ(1 − β)（赤方偏移）。
        /// </summary>
        public static double Doppler(CosmicVector view,CosmicVector beta){
            double b2=CosmicVector.Dot(beta,beta);
            return 1/(Gamma(Math.Sqrt(b2))*(1-CosmicVector.Dot(beta,view.Normalized)));
        }

        /// <summary>物理の光速比 w / √(c² + w²)（<paramref name="properSpeed"/> = 固有速度 w、m/s）。</summary>
        public static double PhysicalBeta(double properSpeed)=>properSpeed/Math.Sqrt(SpeedOfLight*SpeedOfLight+properSpeed*properSpeed);
        /// <summary>物理のローレンツ因子 √(1 + (w / c)²)。</summary>
        public static double PhysicalGamma(double properSpeed){double x=properSpeed/SpeedOfLight;return Math.Sqrt(1+x*x);}

        /// <summary>見た目の β: ラピディティ η = asinh(w / c) を、上限 atanh(<see cref="DisplayBetaMax"/>) へ圧縮します（<see cref="DisplayExponent"/>）。単調で、物理の値以下。</summary>
        public static double DisplayBeta(double properSpeed){
            double rapidity=Asinh(Math.Max(properSpeed,0)/SpeedOfLight);
            double fraction=Math.Min(rapidity/Asinh(FullSpeedRatio),1);
            return Math.Tanh(Atanh(DisplayBetaMax)*Math.Pow(fraction,DisplayExponent));
        }

        /// <summary>
        /// 見た目の速さ（1 秒に注視点までの距離の何倍動くか）の基準（1/秒）。見た目の β は <see cref="DisplayBeta"/>（速さの圧縮、太陽系の場面は弱い）に
        /// tanh(見た目の速さ / この値) を掛けます。ズームで遠ざかる・近づく区間（場面の間の平均で約 0.15〜0.5/秒）は強く、回り込むだけの場面
        /// （Drift、約 0.01/秒）はほぼ 0 です。速さだけで決めると天の川より外では常に上限に張り付き、色が向きだけで決まって、離れて見えない所で
        /// 赤くなった。折り返しでは向きが一気に反転した（2026-10-06 のユーザー指摘）。
        /// </summary>
        public const double PerceivedRateScale=0.25;

        /// <summary>見た目の速さ（1/秒）から、見た目の β に掛ける倍率（0 以上 1 未満、単調）。</summary>
        public static double PerceivedFactor(double rate)=>Math.Tanh(Math.Max(rate,0)/PerceivedRateScale);

        /// <summary>
        /// 台本の経路の変位 <paramref name="step"/>（m、同じ時刻・同じドラッグで u だけ進めたカメラの位置の差）を <paramref name="seconds"/> 秒で動き、
        /// 注視点までの距離が <paramref name="distance"/>（m）のときの見た目の β（変位と同じ軸）。時間の早送りで天体ごと動く分とドラッグは含めません。
        /// </summary>
        public static CosmicVector TravelBeta(CosmicVector step,double seconds,double distance){
            double length=step.Length;
            if(!(seconds>0)||!(distance>0)||!(length>0)){return CosmicVector.Zero;}
            double speed=length/seconds;
            return step*(DisplayBeta(speed)*PerceivedFactor(speed/distance)/length);
        }

        /// <summary>固有時 <paramref name="properSeconds"/> の間に <paramref name="distance"/>（m）動いたときに外で過ぎる時間 √(dt² + (Δx / c)²)。</summary>
        public static double OutsideSeconds(double properSeconds,double distance){
            double light=distance/SpeedOfLight;
            return Math.Sqrt(properSeconds*properSeconds+light*light);
        }

        /// <summary>
        /// 観測者の画面（縦の半画角の tan = <paramref name="tanHalf"/>、縦横比 <paramref name="aspect"/>、カメラの系の β）を覆う、静止系の対称な画面の縦の半画角の tan。
        /// 画面の縁と中心の向きを静止系へ移し、接平面で囲みます（光行差は球面の同相写像なので、縁の像で囲めば内側も入ります）。
        /// 像が静止系のカメラの横か後ろへ回るなら +∞。
        /// </summary>
        public static double RestTanHalf(CosmicVector beta,double tanHalf,double aspect){
            double need=0;
            for(int edge=0;edge<4;edge++){
                for(int i=0;i<=EdgeSamples;i++){
                    double s=-1+2.0*i/EdgeSamples;
                    double x=edge<2?s:(edge==2?-1:1),y=edge<2?(edge==0?-1:1):s;
                    double t=RestTan(beta,x,y,tanHalf,aspect);
                    if(double.IsInfinity(t)){return double.PositiveInfinity;}
                    need=Math.Max(need,t);
                }
            }
            if(double.IsInfinity(RestTan(beta,0,0,tanHalf,aspect))){return double.PositiveInfinity;}
            return need*RestMargin;
        }

        private static double RestTan(CosmicVector beta,double x,double y,double tanHalf,double aspect){
            CosmicVector view=new CosmicVector(x*tanHalf*aspect,y*tanHalf,1).Normalized;
            CosmicVector rest=-ObserverToRest(-view,beta);
            if(rest.Z<=1e-6){return double.PositiveInfinity;}
            return Math.Max(Math.Abs(rest.Y/rest.Z),Math.Abs(rest.X/rest.Z)/aspect);
        }

        /// <summary>
        /// 静止系の画面が <paramref name="maxTan"/> に収まる最大の β（向きはそのまま、大きさだけ二分法で下げる）と、そのときの静止系の縦の半画角の tan。
        /// </summary>
        public static CosmicVector LimitBeta(CosmicVector beta,double tanHalf,double aspect,double maxTan,out double restTan){
            restTan=RestTanHalf(beta,tanHalf,aspect);
            if(restTan<=maxTan){return beta;}
            double lo=0,hi=1;
            for(int i=0;i<30;i++){
                double mid=0.5*(lo+hi);
                if(RestTanHalf(beta*mid,tanHalf,aspect)<=maxTan){lo=mid;}else{hi=mid;}
            }
            restTan=RestTanHalf(beta*lo,tanHalf,aspect);
            return beta*lo;
        }

        /// <summary>
        /// 色の変え方（CosmicRelativity.shader と同じ）: 画素の R・B から色温度を Wien 近似で推定し、チャンネルごとに exp((hν/kT)(1 − 1/D)) を掛けます。
        /// 黒体なら「温度 D·T の黒体」に一致します（I_ν / ν³ の不変性）。チャンネルの代表波長は 610・550・465 nm。
        /// </summary>
        public static readonly double[] ChannelKelvin={0.014388/610e-9,0.014388/550e-9,0.014388/465e-9};
        public const double MinKelvin=1500,MaxKelvin=40000,MaxGain=16;
        /// <summary>
        /// 明るさの変化の表示用の圧縮（輝度の比を この乗 にする。色の変わり方はそのまま）。β と同じく、物理どおりの明るさの変化（最大 16 倍）のままだと、
        /// 接近では光行差で集めた光が白く飛び、後退では真っ暗になった（2026-10-05 の撮影）。0.4 乗（1/3〜3 倍）でも銀河が明るすぎた
        /// ので、明るくなる分を半分（対数で半分、0.2 乗で 1/1.7〜1.7 倍）にしました（2026-10-05 のユーザー指示）。
        /// </summary>
        public const double BrightnessExponent=0.2;
        /// <summary>輝度の重み（線形 sRGB）。</summary>
        public static readonly double[] Luminance={0.2126,0.7152,0.0722};
        /// <summary>
        /// 紫の演出: 青方偏移の強さ v = smoothstep(<see cref="VioletStart"/>, <see cref="VioletFull"/>, D) で、色に lerp(1, <see cref="VioletTint"/>, v) を掛け、
        /// 輝度は保ちます（線形 sRGB）。熱放射（黒体）の色は物理ではどれだけ速くても青白で止まり紫にはならないので、これは演出です
        /// （2026-10-06 のユーザー判断「人間の目には紫もあるので入れては」→「演出として紫を足す」）。後退（D &lt; 1）には掛けません。
        /// CosmicRelativity.shader の CosmicVioletStart・CosmicVioletFull・CosmicVioletTint と同じ値です。
        /// </summary>
        public const double VioletStart=1.1,VioletFull=2.0;
        public static readonly double[] VioletTint={0.75,0.45,1.0};

        /// <summary>R・B の比から色温度（K）。</summary>
        public static double Temperature(double red,double blue){
            double denominator=3*Math.Log(610.0/465.0)-Math.Log(Math.Max(blue,1e-8)/Math.Max(red,1e-8));
            double kelvin=denominator>1e-6?(ChannelKelvin[2]-ChannelKelvin[0])/denominator:MaxKelvin;
            return Math.Clamp(kelvin,MinKelvin,MaxKelvin);
        }

        /// <summary>
        /// 線形の RGB をドップラー因子 D で変えます。輝度の倍率は 1/<see cref="MaxGain"/>〜<see cref="MaxGain"/> に制限してから
        /// <see cref="BrightnessExponent"/> 乗に圧縮します（チャンネルの比 = 色は式どおり）。
        /// </summary>
        public static (double r,double g,double b) Shift(double r,double g,double b,double doppler){
            double kelvin=Temperature(r,b);
            double k=1-1/Math.Max(doppler,1e-6);
            double gr=Math.Exp(ChannelKelvin[0]/kelvin*k),gg=Math.Exp(ChannelKelvin[1]/kelvin*k),gb=Math.Exp(ChannelKelvin[2]/kelvin*k);
            double before=Luminance[0]*r+Luminance[1]*g+Luminance[2]*b;
            double after=Luminance[0]*r*gr+Luminance[1]*g*gg+Luminance[2]*b*gb;
            double scale=1;
            if(before>1e-12){
                double gain=after/before;
                double limited=Math.Clamp(gain,1/MaxGain,MaxGain);
                scale=Math.Pow(limited,BrightnessExponent)/gain;
            }
            return Violet(r*gr*scale,g*gg*scale,b*gb*scale,doppler);
        }

        /// <summary>紫の演出（<see cref="VioletTint"/>）。輝度を保って色合いだけを紫へ寄せます。</summary>
        public static (double r,double g,double b) Violet(double r,double g,double b,double doppler){
            double t=Math.Clamp((doppler-VioletStart)/(VioletFull-VioletStart),0,1);
            double v=t*t*(3-2*t);
            if(v<=0){return (r,g,b);}
            double tr=r*(1+(VioletTint[0]-1)*v),tg=g*(1+(VioletTint[1]-1)*v),tb=b*(1+(VioletTint[2]-1)*v);
            double before=Luminance[0]*r+Luminance[1]*g+Luminance[2]*b,after=Luminance[0]*tr+Luminance[1]*tg+Luminance[2]*tb;
            if(after<=1e-20){return (r,g,b);}
            double scale=before/after;
            return (tr*scale,tg*scale,tb*scale);
        }

        /// <summary>白（R = G = B）の画素の輝度の倍率（圧縮の後）。</summary>
        public static double NeutralGain(double doppler){
            (double r,double g,double b)=Shift(1,1,1,doppler);
            return Luminance[0]*r+Luminance[1]*g+Luminance[2]*b;
        }

        public static double Asinh(double x)=>Math.Log(x+Math.Sqrt(x*x+1));
        public static double Atanh(double x)=>0.5*Math.Log((1+x)/(1-x));
    }
}
