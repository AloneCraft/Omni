using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 2「ブラックホールの合体と重力波」（GW150914）の進め役。2 つのブラックホール（CosmicBlackHole、円盤なし。重力レンズで背景の星空を曲げる）を
    /// 重力波のチャープと同じ式で渦巻かせて合体させ、下の時空の格子（CosmicSpacetimeGrid、波は光速で外へ広がる）を揺らします。
    /// 周波数は f = F × τ^(−3/8)（τ = 合体までの時間）、公転の角振動数は π f、間隔はケプラーの法則 a = (G M / ω²)^(1/3)。合体の後は 1 つの大きなブラックホール。
    /// 格子のシェーダーと同じ式・同じ値（<see cref="ChirpConstant"/> など、Scene の生成器が材質へ入れる）を使い、格子の渦巻きと公転の位相を合わせます。
    /// 音は実際の重力波と同じ周波数のチャープを、スローの長さに引き伸ばして鳴らします（LIGO の信号を音にした表現と同じ考え方）。
    /// </summary>
    public sealed class CosmicBinaryBlackHoleStage:CosmicEventStage{
        public const double SolarMass=1.98847e30,GravitationalConstant=6.6743e-11,SpeedOfLight=299792458;
        /// <summary>GW150914: 太陽の 36 倍と 29 倍 → 62 倍。</summary>
        public const double PrimaryMass=36*SolarMass,SecondaryMass=29*SolarMass,RemnantMass=62*SolarMass;
        /// <summary>重力波の周波数の式の係数 F（f(0.2 秒前) = 35 Hz）と、合体の瞬間の周波数（Hz）、リングダウンの減衰の時間（秒）。</summary>
        public const double ChirpConstant=19.14,PeakFrequency=250,RingdownSeconds=0.004;
        /// <summary>合体の時刻（場面の始めからのイベントの秒。場面 30 秒 × 1秒 = 10ミリ秒 = 0.3 秒のうち）。</summary>
        public const double MergeTime=0.21;
        /// <summary>格子の半径（m）。波は光速なので、スロー（1秒 = 10ミリ秒）では毎秒約 3000 km 広がって見えます。</summary>
        public const double GridRadius=4.0e7;

        [SerializeField]private L.Transform m_Primary,m_Secondary;
        [Tooltip("ブラックホールの本体の _CosmicState の添字（合体の後、2 つ目を消す）。")]
        [SerializeField]private int m_SecondaryBody=12;
        private static AudioClip s_Chirp;
        private static double s_ChirpSeconds;
        private bool m_ChirpPlayed;

        public void Configure(L.Transform primary,L.Transform secondary,int secondaryBody){this.m_Primary=primary;this.m_Secondary=secondary;this.m_SecondaryBody=secondaryBody;}

        /// <summary>合体までの時間 τ の時刻 t（イベントの秒）。τ_min（周波数が f_peak になる τ）で合体とします。</summary>
        public static double TauMin=>Math.Pow(ChirpConstant/PeakFrequency,8.0/3.0);
        public static double Frequency(double t)=>t<MergeTime?ChirpConstant*Math.Pow(MergeTime-t+TauMin,-0.375):PeakFrequency;
        /// <summary>重力波の位相（rad、合体の瞬間に 0。格子のシェーダーの CosmicGravitationalWave と同じ）。</summary>
        public static double Phase(double t){
            if(t>=MergeTime){return 2*Math.PI*PeakFrequency*(t-MergeTime);}
            double tau=MergeTime-t+TauMin;
            return -(16*Math.PI/5)*ChirpConstant*(Math.Pow(tau,0.625)-Math.Pow(TauMin,0.625));
        }
        /// <summary>時刻 t の 2 つのブラックホールの間隔（m、ケプラーの法則）。</summary>
        public static double Separation(double t){
            double omega=Math.PI*Frequency(t);
            return Math.Pow(GravitationalConstant*(PrimaryMass+SecondaryMass)/(omega*omega),1.0/3.0);
        }

        public override void Enter(CosmicEventContext context){this.m_ChirpPlayed=context.Progress>0.05;}

        public override void ApplyEvent(CosmicEventContext c){
            double t=c.EventTime;
            c.ShaderSeconds=t;
            bool merged=t>=MergeTime;
            if(this.m_Primary!=null&&this.m_Secondary!=null&&Application.isPlaying){
                double total=PrimaryMass+SecondaryMass;
                double a=merged?0:Separation(t);
                // 公転の位相は重力波の位相の半分（四重極の渦巻きの腕が 2 つのブラックホールを結ぶ向きにそろう）。
                double psi=Phase(t)/2;
                var axis=new CosmicVector(Math.Cos(psi),0,Math.Sin(psi));
                this.m_Primary.LocalPosition=CosmicMath.Vector(axis*(a*SecondaryMass/total));
                this.m_Secondary.LocalPosition=CosmicMath.Vector(axis*(-a*PrimaryMass/total));
                // 合体の後は 1 つ目を合体後の質量の大きさにします（大きさは質量に比例）。
                double scale=Scale(merged?RemnantMass:PrimaryMass);
                L.Scalar s=CosmicMath.Number(scale);
                this.m_Primary.LocalScale=new L.Vector3(s,s,s);
                this.m_Primary.SyncUnityTransform();this.m_Secondary.SyncUnityTransform();
            }
            if(merged&&this.m_SecondaryBody>=0&&this.m_SecondaryBody<c.BodyState.Length){c.BodyState[this.m_SecondaryBody]=new Vector4(0,1,0,0);}
            if(c.Director!=null&&c.Playing&&!this.m_ChirpPlayed){
                this.m_ChirpPlayed=true;
                // 再生の残りの実時間で合体まで鳴らします（場面の始めから見たときに合う）。
                double realToMerge=(MergeTime-t)/Math.Max(c.Rate,1e-6);
                if(realToMerge>1){
                    // 長さは合体までの実時間（途中から見たときは短い）。前に作った長さと違うときだけ作り直します。
                    if(s_Chirp==null||Math.Abs(s_ChirpSeconds-realToMerge)>0.25){s_Chirp=CosmicEventsAudio.Chirp(Frequency(t),PeakFrequency,realToMerge,1.2);s_ChirpSeconds=realToMerge;}
                    c.Director.PlayCue(s_Chirp,0.9f);
                }
            }
        }

        /// <summary>質量 <paramref name="mass"/> のブラックホールの物体の大きさ（境界の球の直径、m。Scene の生成器と同じ）。</summary>
        public static double Scale(double mass)=>2*SchwarzschildRadius(mass)*BoundaryRadii;
        public static double SchwarzschildRadius(double mass)=>2*GravitationalConstant*mass/(SpeedOfLight*SpeedOfLight);
        /// <summary>
        /// 重力レンズで曲げる境界の球の半径（シュバルツシルト半径の倍数）。2 つが近づいても殻が大きく重ならないよう小さめにします。
        /// 境界の球の中は背景の星空だけを曲げて描き、手前の格子を隠すので、影（約 2.6 倍）より少し大きい 3.2 倍にします（5 倍では影の 2 倍の黒い円になった）。
        /// </summary>
        public const float BoundaryRadii=6f;
        /// <summary>
        /// 演出の淡い降着円盤の内縁・外縁（シュバルツシルト半径の倍数）と明るさ。実際の GW150914 には円盤はありませんが、黒い丸だけではブラックホールに見えなかったので
        /// （2026-10-06 のユーザー指摘「ブラックホールっぽくない。少なくとも重力レンズは必要」）、淡い円盤を足し、境界の球を 3.2 → 6 倍に広げて円盤と星の像が曲がって見えるようにします。
        /// </summary>
        public const float DiskInnerRadii=3f,DiskOuterRadii=5f,DiskBrightness=0.35f;
    }
}
