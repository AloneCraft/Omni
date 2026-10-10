using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 3「中性子星の合体」（GW170817）の進め役。合体と重力波 → ガンマ線バースト → キロノバを一続きに見せます。
    /// <list type="bullet">
    /// <item>合体: 2 つの中性子星（CosmicBlackHole の mode 3）を重力波のチャープと同じ式（<see cref="CosmicBinaryBlackHoleStage"/> と同じ形、係数はこの連星のチャープ質量から）で
    /// 渦巻かせ、時空の格子（CosmicSpacetimeGrid）を揺らします。合体の瞬間に光点を光らせ、2 つの星を消します。</item>
    /// <item>ガンマ線バースト: 合体の <see cref="GammaRayDelay"/> 秒後から、軌道面に垂直な両極のジェット（mode 2、β = <see cref="JetBeta"/>）を出します。
    /// ビーミングはジェットのシェーダーの式（明るさ ∝ (1 / (γ (1 − β cosθ)))^2.5、横から見た明るさで正規化）で、台本のカメラが斜め → ジェットの軸へ回り込むと
    /// 横の約 1000 倍に明るくなって画面が白く飛びます。実際のバースト（GRB 170817A）は約 2 秒ですが、回り込みを見せるために約 6 秒光らせます（強調）。</item>
    /// <item>キロノバ: 放出物の殻（CosmicVolume の殻の形、青と赤の 2 枚）を速さ × 経過時間の半径で広げます。青い成分（速さ 0.3c、軽い元素）は約 1 日で明るくなって数日で消え、
    /// 赤い成分（0.1c、金やプラチナなどの重い元素で不透明）は 1 週間ほどかけて明るくなり、ゆっくり暗くなります（AT2017gfo の観測の流れ）。</item>
    /// </list>
    /// </summary>
    public sealed class CosmicNeutronStarMergerStage:CosmicEventStage{
        public const double SolarMass=CosmicBinaryBlackHoleStage.SolarMass,GravitationalConstant=CosmicBinaryBlackHoleStage.GravitationalConstant,SpeedOfLight=CosmicBinaryBlackHoleStage.SpeedOfLight;
        /// <summary>GW170817: 太陽の約 1.46 倍と 1.27 倍（チャープ質量 1.188）。半径は約 12 km。</summary>
        public const double PrimaryMass=1.46*SolarMass,SecondaryMass=1.27*SolarMass,StarRadius=12e3;
        /// <summary>
        /// 重力波の周波数の式 f = F × τ^(−3/8) の係数 F（Hz・s^(3/8)）。F = (1/π) (5/256)^(3/8) (G M_c / c³)^(−5/8) をチャープ質量 1.188 太陽質量で求めた値。
        /// 合体の瞬間の周波数は、2 つの星が触れる（間隔が半径の約 2 倍）ころの約 1.5 kHz とします。
        /// </summary>
        public const double ChirpConstant=135.6,PeakFrequency=1500,RingdownSeconds=0.002;
        /// <summary>合体の時刻（場面の始めからのイベントの秒。1秒 = 10ミリ秒の区間の終わりの少し前）。</summary>
        public const double MergeTime=0.105;
        /// <summary>格子の半径（m）。</summary>
        public const double GridRadius=4.0e6;
        /// <summary>ガンマ線バーストが重力波から遅れて届いた時間（秒、GRB 170817A）と、ジェットを光らせる長さ（秒、強調）。</summary>
        public const double GammaRayDelay=1.7,GammaRaySeconds=6.0;
        /// <summary>ジェットの速さ（光速に対する比）と長さ（m、場面のカメラ 30 万 km に収まる表示用の値）。</summary>
        public const double JetBeta=0.95,JetLength=2.0e8;
        /// <summary>キロノバの青い成分・赤い成分の速さ（光速に対する比）、明るさの山の時刻と減衰の時間（秒）。</summary>
        public const double BlueSpeed=0.3,RedSpeed=0.1,BluePeak=1*CosmicEventsScript.Day,BlueDecay=2*CosmicEventsScript.Day,RedPeak=6*CosmicEventsScript.Day,RedDecay=8*CosmicEventsScript.Day;

        [SerializeField]private L.Transform m_Primary,m_Secondary,m_BlueShell,m_RedShell;
        [SerializeField]private int m_PrimaryBody=41,m_SecondaryBody=42,m_JetBody=43,m_BlueBody=44,m_RedBody=45,m_GlowBody=46,m_GridBody=40,m_BeamGlowBody=47;
        private static AudioClip s_Chirp,s_Boom;
        private static double s_ChirpSeconds;
        private bool m_ChirpPlayed,m_BoomPlayed;

        public void Configure(L.Transform primary,L.Transform secondary,L.Transform blueShell,L.Transform redShell){
            this.m_Primary=primary;this.m_Secondary=secondary;this.m_BlueShell=blueShell;this.m_RedShell=redShell;
        }

        public static double TauMin=>Math.Pow(ChirpConstant/PeakFrequency,8.0/3.0);
        public static double Frequency(double t)=>t<MergeTime?ChirpConstant*Math.Pow(MergeTime-t+TauMin,-0.375):PeakFrequency;
        /// <summary>重力波の位相（rad、合体の瞬間に 0。格子のシェーダーの CosmicGravitationalWave と同じ式）。</summary>
        public static double Phase(double t){
            if(t>=MergeTime){return 2*Math.PI*PeakFrequency*(t-MergeTime);}
            double tau=MergeTime-t+TauMin;
            return -(16*Math.PI/5)*ChirpConstant*(Math.Pow(tau,0.625)-Math.Pow(TauMin,0.625));
        }
        public static double Separation(double t){
            double omega=Math.PI*Frequency(t);
            return Math.Pow(GravitationalConstant*(PrimaryMass+SecondaryMass)/(omega*omega),1.0/3.0);
        }
        /// <summary>ガンマ線バーストの重み（0〜1）: 合体の <see cref="GammaRayDelay"/> 秒後に立ち上がり、<see cref="GammaRaySeconds"/> 秒の後に消えます。</summary>
        public static double GammaRayWeight(double t){
            double s=t-MergeTime-GammaRayDelay;
            return CosmicMath.SmoothStep(0,0.3,s)*(1-CosmicMath.SmoothStep(GammaRaySeconds-0.6,GammaRaySeconds,s));
        }
        /// <summary>
        /// 視線とジェットの軸の角の余弦 <paramref name="cosine"/> での、画面を白く飛ばす光の重み（0〜1）。ビーミングの倍率 D = (1 / (1 − β cosθ))^2.5（横で 1）を、
        /// 正面の倍率（β = 0.95 で約 1800）の対数で 0〜1 に写し、横〜斜めでは消えるよう 3 乗します。
        /// </summary>
        public static double BeamGlow(double cosine){
            double d=Math.Pow(1/(1-JetBeta*Math.Clamp(cosine,0,1)),2.5),peak=Math.Pow(1/(1-JetBeta),2.5);
            double x=Math.Log(d)/Math.Log(peak);
            return x*x*x;
        }

        /// <summary>キロノバの成分の明るさ（山で 1）: 山まではなめらかに立ち上がり、その後は指数で暗くなります。</summary>
        public static double KilonovaBrightness(double t,double peak,double decay){
            double s=t-MergeTime;
            if(s<=0){return 0;}
            return s<peak?CosmicMath.SmoothStep(0,peak,s):Math.Exp(-(s-peak)/decay);
        }
        /// <summary>キロノバの成分の殻の半径（m）。</summary>
        public static double ShellRadius(double t,double speed)=>Math.Max(t-MergeTime,0)*speed*SpeedOfLight;

        public override void Enter(CosmicEventContext context){this.m_ChirpPlayed=context.Progress>0.05;this.m_BoomPlayed=context.EventTime>MergeTime;}

        public override void ApplyEvent(CosmicEventContext c){
            double t=c.EventTime;
            c.ShaderSeconds=t;
            bool merged=t>=MergeTime;
            if(Application.isPlaying){
                if(this.m_Primary!=null&&this.m_Secondary!=null){
                    double total=PrimaryMass+SecondaryMass;
                    double a=merged?0:Separation(t);
                    double psi=Phase(t)/2;
                    var axis=new CosmicVector(Math.Cos(psi),0,Math.Sin(psi));
                    this.m_Primary.LocalPosition=CosmicMath.Vector(axis*(a*SecondaryMass/total));
                    this.m_Secondary.LocalPosition=CosmicMath.Vector(axis*(-a*PrimaryMass/total));
                    this.m_Primary.SyncUnityTransform();this.m_Secondary.SyncUnityTransform();
                }
                Scale(this.m_BlueShell,ShellRadius(t,BlueSpeed));
                Scale(this.m_RedShell,ShellRadius(t,RedSpeed));
            }
            double afterMerge=t-MergeTime;
            Set(c,this.m_PrimaryBody,new Vector4(merged?0:1,1,0,0));
            Set(c,this.m_SecondaryBody,new Vector4(merged?0:1,1,0,0));
            // 合体の閃光（光点）: 合体から 0.5 秒で消えます。
            Set(c,this.m_GlowBody,new Vector4(1,1,0,merged?(float)Math.Exp(-afterMerge/0.15):0));
            // 格子は合体の後、ガンマ線バーストの前に消します（カメラが 30 万 km へ引くと点になる）。
            Set(c,this.m_GridBody,new Vector4((float)(1-CosmicMath.SmoothStep(0.3,1.2,afterMerge)),1,0,0));
            Set(c,this.m_JetBody,new Vector4(1,(float)GammaRayWeight(t),0,0));
            // 正面から見たときの眩しさ: ジェットのシェーダーと同じビーミングの倍率（横から見た明るさで正規化）を、カメラの向きとジェットの軸（物体の Y）の角で求め、
            // 画面の中央の大きな光で表します（細いジェットを真正面から見ると画面では点なので、シェーダーの明るさだけでは画面が白く飛ばない）。
            CosmicVector outward=c.Director!=null?c.Director.CameraOutward:new CosmicVector(0,1,0);
            Set(c,this.m_BeamGlowBody,new Vector4(1,1,0,(float)(GammaRayWeight(t)*BeamGlow(Math.Abs(outward.Y)))));
            Set(c,this.m_BlueBody,new Vector4((float)KilonovaBrightness(t,BluePeak,BlueDecay),1,0,0));
            Set(c,this.m_RedBody,new Vector4((float)KilonovaBrightness(t,RedPeak,RedDecay),1,0,0));
            if(c.Director==null||!c.Playing){return;}
            if(!this.m_ChirpPlayed){
                this.m_ChirpPlayed=true;
                double realToMerge=(MergeTime-t)/Math.Max(c.Rate,1e-6);
                if(realToMerge>1){
                    if(s_Chirp==null||Math.Abs(s_ChirpSeconds-realToMerge)>0.25){s_Chirp=CosmicEventsAudio.Chirp(Frequency(t),PeakFrequency,realToMerge,1.2);s_ChirpSeconds=realToMerge;}
                    c.Director.PlayCue(s_Chirp,0.9f);
                }
            }
            if(!this.m_BoomPlayed&&afterMerge>=GammaRayDelay){
                this.m_BoomPlayed=true;
                if(s_Boom==null){s_Boom=CosmicEventsAudio.Flash();}
                c.Director.PlayCue(s_Boom,0.8f);
            }
        }

        private static void Set(CosmicEventContext c,int index,Vector4 value){if(index>=0&&index<c.BodyState.Length){c.BodyState[index]=value;}}
        private static void Scale(L.Transform pose,double radius){
            if(pose==null){return;}
            L.Scalar s=CosmicMath.Number(Math.Max(2*radius,1));
            pose.LocalScale=new L.Vector3(s,s,s);pose.SyncUnityTransform();
        }
    }
}
