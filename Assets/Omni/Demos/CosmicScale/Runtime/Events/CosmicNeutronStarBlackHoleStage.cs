using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 4「相手がブラックホールだと」（GW200105）の進め役。太陽の 8.9 倍のブラックホール（CosmicBlackHole、円盤なし。影と重力レンズだけ）と
    /// 1.9 倍の中性子星（mode 3）を、重力波のチャープと同じ式で渦巻かせて合体させ、時空の格子を揺らします。
    /// 質量比が大きいので中性子星は潮汐で引き裂かれる前に地平線へ落ち（丸呑み）、閃光もジェットもキロノバも出しません。合体の後はブラックホールだけが残り、少し大きくなります。
    /// 周波数の式の形と格子のシェーダーとの対応は <see cref="CosmicBinaryBlackHoleStage"/> と同じです。
    /// </summary>
    public sealed class CosmicNeutronStarBlackHoleStage:CosmicEventStage{
        public const double SolarMass=CosmicBinaryBlackHoleStage.SolarMass,GravitationalConstant=CosmicBinaryBlackHoleStage.GravitationalConstant,SpeedOfLight=CosmicBinaryBlackHoleStage.SpeedOfLight;
        /// <summary>GW200105: ブラックホール 8.9 太陽質量、中性子星 1.9 太陽質量（半径は約 12 km）、合体後のブラックホール約 10.4 太陽質量（重力波で約 0.4 太陽質量を失う）。</summary>
        public const double HoleMass=8.9*SolarMass,StarMass=1.9*SolarMass,RemnantMass=10.4*SolarMass,StarRadius=12e3;
        /// <summary>
        /// 周波数の式 f = F × τ^(−3/8) の係数 F（チャープ質量 3.39 太陽質量から、<see cref="CosmicNeutronStarMergerStage.ChirpConstant"/> と同じ式）と、
        /// 合体の瞬間の周波数（Hz、全質量 10.8 太陽質量の最内安定円軌道の周波数 約 400 Hz の少し上）、リングダウンの減衰の時間（秒）。
        /// </summary>
        public const double ChirpConstant=70.4,PeakFrequency=450,RingdownSeconds=0.003;
        /// <summary>合体の時刻（場面の始めからのイベントの秒。15 秒 × 1秒 = 10ミリ秒 = 0.15 秒のうち）。</summary>
        public const double MergeTime=0.12;
        /// <summary>格子の半径（m）。</summary>
        public const double GridRadius=4.0e6;
        /// <summary>ブラックホールの境界の球の半径（シュバルツシルト半径の倍数、<see cref="CosmicBinaryBlackHoleStage.BoundaryRadii"/> と同じ）。</summary>
        public const float BoundaryRadii=CosmicBinaryBlackHoleStage.BoundaryRadii;

        [SerializeField]private L.Transform m_Hole,m_Star;
        [SerializeField]private int m_StarBody=52;
        private static AudioClip s_Chirp;
        private static double s_ChirpSeconds;
        private bool m_ChirpPlayed;

        public void Configure(L.Transform hole,L.Transform star,int starBody){this.m_Hole=hole;this.m_Star=star;this.m_StarBody=starBody;}

        public static double TauMin=>Math.Pow(ChirpConstant/PeakFrequency,8.0/3.0);
        public static double Frequency(double t)=>t<MergeTime?ChirpConstant*Math.Pow(MergeTime-t+TauMin,-0.375):PeakFrequency;
        public static double Phase(double t){
            if(t>=MergeTime){return 2*Math.PI*PeakFrequency*(t-MergeTime);}
            double tau=MergeTime-t+TauMin;
            return -(16*Math.PI/5)*ChirpConstant*(Math.Pow(tau,0.625)-Math.Pow(TauMin,0.625));
        }
        public static double Separation(double t){
            double omega=Math.PI*Frequency(t);
            return Math.Pow(GravitationalConstant*(HoleMass+StarMass)/(omega*omega),1.0/3.0);
        }
        /// <summary>質量 <paramref name="mass"/> のブラックホールの物体の大きさ（境界の球の直径、m）。</summary>
        public static double HoleScale(double mass)=>2*CosmicBinaryBlackHoleStage.SchwarzschildRadius(mass)*BoundaryRadii;

        public override void Enter(CosmicEventContext context){this.m_ChirpPlayed=context.Progress>0.05;}

        public override void ApplyEvent(CosmicEventContext c){
            double t=c.EventTime;
            c.ShaderSeconds=t;
            bool merged=t>=MergeTime;
            if(this.m_Hole!=null&&this.m_Star!=null&&Application.isPlaying){
                double total=HoleMass+StarMass;
                double a=merged?0:Separation(t);
                double psi=Phase(t)/2;
                var axis=new CosmicVector(Math.Cos(psi),0,Math.Sin(psi));
                this.m_Hole.LocalPosition=CosmicMath.Vector(axis*(a*StarMass/total));
                this.m_Star.LocalPosition=CosmicMath.Vector(axis*(-a*HoleMass/total));
                L.Scalar s=CosmicMath.Number(HoleScale(merged?RemnantMass:HoleMass));
                this.m_Hole.LocalScale=new L.Vector3(s,s,s);
                this.m_Hole.SyncUnityTransform();this.m_Star.SyncUnityTransform();
            }
            if(this.m_StarBody>=0&&this.m_StarBody<c.BodyState.Length){c.BodyState[this.m_StarBody]=new Vector4(merged?0:1,1,0,0);}
            if(c.Director!=null&&c.Playing&&!this.m_ChirpPlayed){
                this.m_ChirpPlayed=true;
                double realToMerge=(MergeTime-t)/Math.Max(c.Rate,1e-6);
                if(realToMerge>1){
                    if(s_Chirp==null||Math.Abs(s_ChirpSeconds-realToMerge)>0.25){s_Chirp=CosmicEventsAudio.Chirp(Frequency(t),PeakFrequency,realToMerge,1.2);s_ChirpSeconds=realToMerge;}
                    c.Director.PlayCue(s_Chirp,0.9f);
                }
            }
        }
    }
}
