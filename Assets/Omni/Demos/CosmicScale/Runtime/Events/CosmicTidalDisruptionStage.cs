using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 9「引き裂かれる星」（AT2022cmc）の進め役。太陽のような星（拡大して描く）が巨大ブラックホール（太陽の約 300 万倍、円盤とレンズは CosmicScale の部品）へ
    /// 放物線の軌道で落ち、潮汐半径の内側で軌道の方向へ引き伸ばされて消え、残骸の流れが円盤になって輝き（円盤の発光の倍率を上げる）、続いて両極からジェットが伸びます。
    /// 実際に近点を通るのは数時間ですが、1秒 = 1週の時計では一瞬なので、星の動きだけは場面の進みで描きます（注記）。
    /// </summary>
    public sealed class CosmicTidalDisruptionStage:CosmicEventStage{
        /// <summary>ブラックホールの質量（kg）、潮汐半径（m、太陽のような星で R (M/m)^(1/3)）、星の半径と表示の拡大率。</summary>
        public const double HoleMass=3e6*CosmicBinaryBlackHoleStage.SolarMass,TidalRadius=1.0e11,StarRadius=6.957e8,StarExaggeration=15;
        /// <summary>近点を通る進み、軌道の速さ（放物線のパラメーター τ の 1 進みあたりの変化）、円盤が輝き始める区間、ジェットが伸びる区間。</summary>
        public const double PericenterProgress=0.25,OrbitRate=9,DiskFrom=0.3,DiskTo=0.45,JetFrom=0.45,JetTo=0.6;

        [SerializeField]private L.Transform m_Star,m_Corona;
        [SerializeField]private float m_CoronaRatio=1.8f;
        [SerializeField]private int m_StarBody=53,m_HoleBody=54,m_JetBody=55,m_FlareBody=56;
        private static AudioClip s_Boom;
        private bool m_Boomed;

        public void Configure(L.Transform star,L.Transform corona,float coronaRatio){this.m_Star=star;this.m_Corona=corona;this.m_CoronaRatio=coronaRatio;}

        /// <summary>放物線の軌道の位置（τ = tan(ν/2)、近点 = 潮汐半径の半分で星の中心が潮汐半径の内側に入る）。</summary>
        public static CosmicVector Position(double tau){
            double rp=0.5*TidalRadius;
            return new CosmicVector(rp*(1-tau*tau),0,2*rp*tau);
        }
        public static double Tau(double progress)=>(progress-PericenterProgress)*OrbitRate;

        public override void Enter(CosmicEventContext context){this.m_Boomed=context.Progress>DiskFrom;}

        public override void ApplyEvent(CosmicEventContext c){
            double p=c.Progress;
            c.ShaderSeconds=c.SceneSeconds;
            double tau=Tau(p);
            CosmicVector at=Position(tau);
            // 潮汐半径の内側では軌道の方向（物体の Y を進む向きにそろえる）へ引き伸ばし（長さは距離の逆数に応じて）、近点の後で消えます。
            double stretch=1+6*CosmicMath.SmoothStep(PericenterProgress-0.03,PericenterProgress+0.08,p);
            double fade=1-CosmicMath.SmoothStep(PericenterProgress+0.02,PericenterProgress+0.1,p);
            if(this.m_Star!=null&&Application.isPlaying){
                double d=2*StarRadius*StarExaggeration;
                CosmicVector velocity=new CosmicVector(-2*tau,0,2).Normalized;
                CosmicRotation rotation=CosmicRotation.FromAxes(new CosmicVector(0,1,0),velocity);
                foreach(L.Transform pose in new[]{this.m_Star,this.m_Corona}){
                    if(pose==null){continue;}
                    double size=pose==this.m_Corona?d*this.m_CoronaRatio:d;
                    pose.LocalPosition=CosmicMath.Vector(at);
                    pose.LocalRotation=rotation.ToLogical();
                    L.Scalar s=CosmicMath.Number(size),l=CosmicMath.Number(size*stretch);
                    pose.LocalScale=new L.Vector3(s,l,s);
                    pose.SyncUnityTransform();
                }
            }
            CosmicEventKit.Body(c,this.m_StarBody,fade,fade*(1+2*(stretch-1)/6));
            double disk=CosmicMath.SmoothStep(DiskFrom,DiskTo,p);
            CosmicEventKit.Body(c,this.m_HoleBody,1,0.02+1.5*disk);
            CosmicEventKit.Body(c,this.m_JetBody,1,CosmicMath.SmoothStep(JetFrom,JetTo,p));
            CosmicEventKit.Glow(c,this.m_FlareBody,CosmicEventKit.Flash(p,DiskFrom,0.05,0.15));
            if(c.Director!=null&&c.Playing&&!this.m_Boomed&&p>=DiskFrom){
                this.m_Boomed=true;
                if(s_Boom==null){s_Boom=CosmicEventsAudio.Boom(4);}
                c.Director.PlayCue(s_Boom,0.7f);
            }
        }
    }
}
