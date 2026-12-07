using System;

namespace Omni.Asteria{
    /// <summary>
    /// 暗さへの目の順応（自動露出）の計算。Unity の API を使わない純粋な関数と、時間で追従する状態（<see cref="AsteriaAdaptationState"/>）。
    /// いまの場所の明るさを、カメラに最も近い天体（惑星か衛星）の、カメラの真下の地面の水平面照度（主星とブラックホールの和）で見積もり、目標の露出 EV を決めます。
    ///   EV = clamp(k × log2(L_基準 / L_いま), 0, EV_最大)
    /// 見積りは見た目の順応のための近似で、シェーダーの大気の積分（LUT）の値とは数十 % の差がある（設計書 AsteriaBlackHole.md §13 の 62 lx と §17 の 74 lx の差と同じ程度）。
    /// ・直射: 広がった光源の Lambert（AsteriaLighting.hlsl の AsteriaExtendedLambert と同じ式）× 大気の透過率 exp(−τ × 空気塊)。
    ///   空気塊は Kasten–Young（1989）。τ は主星 0.22、ブラックホール 0.18（赤い光は Rayleigh 散乱が弱い）。
    ///   ブラックホールの τ は設計書 §13 の地上の照度（中心の高度 5°・20°・45°・85° で 3.9・62・170・259 lx、法線 309 lx）に合わせた値。
    /// ・薄明: 光源が地平線の下にあるとき、空の散乱光が残る（地球の市民薄明・航海薄明の照度の比。光源の法線照度に対する比の対数を折れ線で補間）。
    /// ・星明かり: 夜の環境光（<see cref="AsteriaBlackHoleLight.StarlightLux"/>）。
    /// ・大気の無い天体（衛星）: 消散も薄明も無く、直射と星明かりだけ。
    /// ・宇宙: 天体の地面から離れると、照度を主星の法線照度（<see cref="SpaceLux"/>）へ移す（<see cref="ViewIlluminance"/>）。宇宙では日の当たる物（リング・衛星・惑星の昼の縁・主星）が視野に入るので、目はそれに順応する。
    ///   惑星の影の中の宇宙（夜側の上空）も同じに扱う（影の判定はしない）。
    /// </summary>
    public static class AsteriaAdaptation{
        /// <summary>主星の大気の消散係数 τ（鉛直。柱の質量は地球の 1.28 倍、エアロゾル 0.10 の仮定）。</summary>
        public const double SunExtinction=0.22;
        /// <summary>ブラックホール（赤橙の光）の大気の消散係数 τ。</summary>
        public const double BlackHoleExtinction=0.18;
        /// <summary>主星の見かけの角半径の sin（直径 0.270° の半分）。</summary>
        public const double SunSinRadius=0.0024;
        /// <summary>1 回の更新で目標の EV がこれ以上動いたら、時間の飛び・瞬間移動とみなして即座に追いつく（EV）。</summary>
        public const double JumpThresholdEv=1.5;
        /// <summary>照度の下限（lx。対数の発散を避ける）。</summary>
        public const double MinimumLux=1e-6;
        /// <summary>宇宙の照度へ移り終える高度 / 移り始める高度（10。惑星では大気の上端 100 km から 1,000 km まで）。</summary>
        public const double SpaceFadeRatio=10.0;

        /// <summary>ブラックホールの光源の角半径の sin（AsteriaLighting.hlsl の AsteriaBlackHoleSinRadius と同じ）。</summary>
        public static double BlackHoleSinRadius=>Math.Sin(AsteriaBlackHoleLight.AngularRadius);

        /// <summary>主星の大気の外・法線入射の照度（lx。約 16,230）。</summary>
        public static double SunNormalLux=>AsteriaBlackHoleLight.UnitIlluminanceLux;

        /// <summary>宇宙で順応する照度（lx）: 主星の法線照度。基準の照度（既定 10,000 lx）より明るいので、宇宙では 0 EV。</summary>
        public static double SpaceLux=>SunNormalLux;

        /// <summary>空気塊（鉛直 1）。Kasten–Young（1989）。高度は度、負は 0° として扱う（0° で約 38）。</summary>
        public static double Airmass(double elevationDeg){
            double h=Math.Max(elevationDeg,0.0);
            return 1.0/(Math.Sin(h*(Math.PI/180))+0.50572*Math.Pow(h+6.07995,-1.6364));
        }

        /// <summary>広がった光源（角半径の sin = sinRadius）の水平面の Lambert 係数（AsteriaLighting.hlsl の AsteriaExtendedLambert と同じ式）。ndl は光源の高度の sin。</summary>
        public static double ExtendedLambert(double ndl,double sinRadius){
            if(ndl>=sinRadius){return ndl;}
            if(ndl<=-sinRadius){return 0.0;}
            double t=ndl+sinRadius;
            return t*t/(4.0*sinRadius);
        }

        // 光源の高度（度）→ 地平線の下の空の散乱光 / 光源の法線照度 の常用対数。地球の主星（法線 1.3×10⁵ lx）で 0° 約 400 lx、−6° 約 3.4 lx、−12° 約 0.008 lx、−18° 約 3×10⁻⁴ lx を比にしたもの。
        private static readonly double[] TwilightDegrees={0,-3,-6,-9,-12,-18};
        private static readonly double[] TwilightLog10={-2.5,-3.5,-4.6,-5.9,-7.2,-8.6};

        /// <summary>光源の高度（度）での、空の散乱光の水平面照度 / 光源の法線照度。0° 以上は 0° の値（10^−2.5）のまま、−18° より下は −18° の値。</summary>
        public static double TwilightRatio(double elevationDeg){
            if(elevationDeg>=TwilightDegrees[0]){return Math.Pow(10.0,TwilightLog10[0]);}
            int last=TwilightDegrees.Length-1;
            if(elevationDeg<=TwilightDegrees[last]){return Math.Pow(10.0,TwilightLog10[last]);}
            for(int i=1;i<=last;i++){
                if(elevationDeg>TwilightDegrees[i]){
                    double t=(elevationDeg-TwilightDegrees[i-1])/(TwilightDegrees[i]-TwilightDegrees[i-1]);
                    return Math.Pow(10.0,TwilightLog10[i-1]+(TwilightLog10[i]-TwilightLog10[i-1])*t);
                }
            }
            return Math.Pow(10.0,TwilightLog10[last]);
        }

        /// <summary>
        /// 1 つの光源が地上の水平面に与える照度（lx）。normalLux は大気の外・法線入射の照度、sinElevation は光源の高度の sin、
        /// sinRadius は光源の角半径の sin、extinction は大気の消散係数 τ。atmosphere が false（大気の無い天体）なら、消散も薄明も無い直射だけ。
        /// </summary>
        public static double SourceIlluminance(double normalLux,double sinElevation,double sinRadius,double extinction,bool atmosphere=true){
            if(!(normalLux>0)){return 0.0;}
            double sin=Math.Clamp(sinElevation,-1.0,1.0);
            if(!atmosphere){return normalLux*ExtendedLambert(sin,sinRadius);}
            double elevationDeg=Math.Asin(sin)*(180.0/Math.PI);
            double direct=ExtendedLambert(sin,sinRadius)*Math.Exp(-extinction*Airmass(elevationDeg));
            return normalLux*(direct+TwilightRatio(elevationDeg));
        }

        /// <summary>
        /// 天体の地上の水平面照度（lx）: 主星とブラックホールの直射と薄明の空の光、と星明かりの和。
        /// sunSinElevation・blackHoleSinElevation は、その地面の天頂（天体の中心から外向き）から見た各光源の高度の sin。
        /// blackHoleNormalLux は大気の外・法線入射のブラックホールの照度（<see cref="AsteriaBlackHoleLight.Lux"/>。無効なら 0）。
        /// atmosphere は天体に大気があるか（惑星 true、衛星 false）。
        /// </summary>
        public static double SceneIlluminance(double sunSinElevation,double blackHoleSinElevation,double blackHoleNormalLux,double starlightLux,bool atmosphere=true){
            double lux=Math.Max(starlightLux,0.0);
            lux+=SourceIlluminance(SunNormalLux,sunSinElevation,SunSinRadius,SunExtinction,atmosphere);
            lux+=SourceIlluminance(blackHoleNormalLux,blackHoleSinElevation,BlackHoleSinRadius,BlackHoleExtinction,atmosphere);
            return lux;
        }

        /// <summary>
        /// 宇宙の照度へ移す割合（0..1）。地面からの高度 altitude（m）が fadeStart 以下なら 0、fadeEnd 以上なら 1、その間は高度の対数で補間する。
        /// 高度が NaN なら 0。fadeStart が 0 以下、または fadeEnd が fadeStart 以下なら、fadeStart を超えた所で 1。
        /// </summary>
        public static double SpaceWeight(double altitude,double fadeStart,double fadeEnd){
            if(!(altitude>fadeStart)){return 0.0;}
            if(!(fadeStart>0)||!(fadeEnd>fadeStart)||altitude>=fadeEnd){return 1.0;}
            return Math.Log(altitude/fadeStart)/Math.Log(fadeEnd/fadeStart);
        }

        /// <summary>
        /// 順応に使う照度（lx）: 天体の地面の照度 groundLux を、カメラの高度 altitude（m）で宇宙の照度（<see cref="SpaceLux"/>）へ移したもの。
        /// 移す割合は <see cref="SpaceWeight"/>（照度の対数で補間）。groundLux が NaN なら NaN。
        /// </summary>
        public static double ViewIlluminance(double groundLux,double altitude,double fadeStart,double fadeEnd){
            if(double.IsNaN(groundLux)){return double.NaN;}
            double w=SpaceWeight(altitude,fadeStart,fadeEnd);
            if(w<=0.0){return groundLux;}
            if(w>=1.0){return SpaceLux;}
            double ground=Math.Max(groundLux,MinimumLux);
            return Math.Exp((1.0-w)*Math.Log(ground)+w*Math.Log(SpaceLux));
        }

        /// <summary>目標の露出 EV = clamp(strength × log2(referenceLux / sceneLux), 0, maxEv)。基準以上の明るさでは 0、暗いほど大きい（単調）。照度が NaN（不明）なら 0。</summary>
        public static double TargetEv(double sceneLux,double referenceLux,double strength,double maxEv){
            if(!(maxEv>0)||!(strength>0)||double.IsNaN(sceneLux)){return 0.0;}
            double lux=Math.Max(sceneLux,MinimumLux);
            double reference=Math.Max(referenceLux,MinimumLux);
            return Math.Clamp(strength*Math.Log(reference/lux)*(1.0/Math.Log(2.0)),0.0,maxEv);
        }

        /// <summary>
        /// 時定数の指数追従を dt 秒進めた EV。目標が現在より大きい（暗くなる = 暗順応）ときは darkSeconds、小さい（明るくなる = 明順応）ときは lightSeconds。
        /// 時定数が 0 以下なら即座に目標へ。dt が 0 以下なら動かない。目標を行き過ぎない。
        /// </summary>
        public static double Step(double current,double target,double dt,double darkSeconds,double lightSeconds){
            if(!(dt>0)){return current;}
            double tau=target>current?darkSeconds:lightSeconds;
            if(!(tau>0)){return target;}
            return current+(target-current)*(1.0-Math.Exp(-dt/tau));
        }
    }

    /// <summary>
    /// 順応の状態（いまの EV）。AsteriaShading が毎フレーム <see cref="Advance"/> を呼ぶ。
    /// 追従は <see cref="AsteriaAdaptation.Step"/>。初回・時刻の飛び（jump）・目標が 1 回の更新で <see cref="AsteriaAdaptation.JumpThresholdEv"/> 以上動いたとき（瞬間移動）は、即座に目標へ収束する。
    /// </summary>
    public sealed class AsteriaAdaptationState{
        private bool m_Initialized;
        private double m_LastAuto;

        /// <summary>いまの露出 EV（後処理へ書く値）。</summary>
        public double CurrentEv{get;private set;}
        /// <summary>目標の EV（固定の EV なら固定の値、自動露出が無効なら 0）。</summary>
        public double TargetEv{get;private set;}
        /// <summary>直近に渡された、順応に使う照度（lx。<see cref="AsteriaAdaptation.ViewIlluminance"/>）。</summary>
        public double SceneLux{get;private set;}
        /// <summary>直近の更新が即座の収束だったか。</summary>
        public bool Snapped{get;private set;}
        /// <summary>いまの EV が目標に追いついたか（差 0.02 EV 未満）。</summary>
        public bool Settled=>Math.Abs(this.CurrentEv-this.TargetEv)<0.02;

        /// <summary>次の更新を初回として扱う（即座に収束する）。</summary>
        public void Reset(){
            this.m_Initialized=false;
        }

        /// <summary>
        /// dt 秒進めた EV を返します。固定の EV（settings.UseFixedEv）が最優先、次に自動露出（settings.AutoExposure）、無効なら 0。
        /// </summary>
        public double Advance(AsteriaAdaptationSettings settings,double sceneLux,double dt,bool jump){
            this.SceneLux=sceneLux;
            double auto=AsteriaAdaptation.TargetEv(sceneLux,settings.ReferenceLux,settings.AdaptationStrength,settings.MaxExposureEv);
            if(settings.UseFixedEv){
                this.TargetEv=settings.FixedEv;
                this.CurrentEv=this.TargetEv;
                this.Snapped=true;
            }else if(!settings.AutoExposure){
                this.TargetEv=0.0;
                this.CurrentEv=0.0;
                this.Snapped=true;
            }else{
                this.TargetEv=auto;
                bool snap=!this.m_Initialized||jump||Math.Abs(auto-this.m_LastAuto)>AsteriaAdaptation.JumpThresholdEv;
                this.CurrentEv=snap?auto:AsteriaAdaptation.Step(this.CurrentEv,auto,dt,settings.DarkAdaptationSeconds,settings.LightAdaptationSeconds);
                this.Snapped=snap;
            }
            this.m_LastAuto=auto;
            this.m_Initialized=true;
            return this.CurrentEv;
        }
    }
}
