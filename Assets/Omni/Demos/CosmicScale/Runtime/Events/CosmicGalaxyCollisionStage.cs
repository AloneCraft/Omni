using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 15「天の川とアンドロメダの衝突」（約 45 億年後の予測）の進め役。2 つの円盤の銀河（CosmicScale の天の川の見た目と、その模様を変えたアンドロメダ）が
    /// 近づき、一度すれ違って離れ、戻って重なり（<see cref="MergeProgress"/>）、最後は 1 つの楕円銀河（CosmicScale の楕円銀河の見た目）になります。
    /// 軌道は表示用の曲線で、多体計算ではありません（注記）。
    /// </summary>
    public sealed class CosmicGalaxyCollisionStage:CosmicEventStage{
        public const double LightYear=CosmicEventsScript.LightYear;
        public const double MilkyWayRadius=5.0e4*LightYear,AndromedaRadius=7.0e4*LightYear,EllipticalRadius=9.0e4*LightYear;
        public const double StartSeparation=1.2e6*LightYear;
        /// <summary>最初にすれ違う進み、重なる進み、楕円銀河になり終える進み。</summary>
        public const double PassProgress=0.35,MergeProgress=0.7,SettledProgress=0.9;

        [SerializeField]private L.Transform m_MilkyWay,m_Andromeda,m_Elliptical;
        [SerializeField]private int m_MilkyWayBody=53,m_AndromedaBody=54,m_EllipticalBody=55;

        public void Configure(L.Transform milkyWay,L.Transform andromeda,L.Transform elliptical){this.m_MilkyWay=milkyWay;this.m_Andromeda=andromeda;this.m_Elliptical=elliptical;}

        /// <summary>アンドロメダから見た天の川の相対位置（m）: 遠くから近づき、すれ違って離れ、戻って重なる曲線。</summary>
        public static CosmicVector Relative(double p){
            if(p>=MergeProgress){return CosmicVector.Zero;}
            double approach=Math.Pow(Math.Max(PassProgress-p,0)/PassProgress,1.5);
            double after=CosmicEventKit.Window(p,PassProgress,0.5,0.5,MergeProgress);
            double d=StartSeparation*approach+0.35*StartSeparation*after+0.6*MilkyWayRadius*(1-CosmicMath.SmoothStep(0.6,MergeProgress,p));
            double angle=2.4*CosmicMath.SmoothStep(0.2,MergeProgress,p);
            return new CosmicVector(Math.Cos(angle)*d,0.15*d*Math.Sin(angle),Math.Sin(angle)*d);
        }

        public override void ApplyEvent(CosmicEventContext c){
            double p=c.Progress;
            c.ShaderSeconds=c.SceneSeconds;
            CosmicVector rel=Relative(p);
            // 質量の比（アンドロメダが約 1.3 倍）で重心を原点に置きます。
            const double wMilky=1/2.3,wAndromeda=1.3/2.3;
            CosmicEventKit.Place(this.m_MilkyWay,rel*wAndromeda,2*MilkyWayRadius);
            CosmicEventKit.Place(this.m_Andromeda,rel*(-wMilky),2*AndromedaRadius);
            CosmicEventKit.Place(this.m_Elliptical,CosmicVector.Zero,2*EllipticalRadius);
            double settled=CosmicMath.SmoothStep(MergeProgress-0.05,SettledProgress,p);
            CosmicEventKit.Body(c,this.m_MilkyWayBody,1-settled);
            CosmicEventKit.Body(c,this.m_AndromedaBody,1-settled);
            CosmicEventKit.Body(c,this.m_EllipticalBody,settled);
            if(p<MergeProgress){
                c.Labels.Add(new CosmicEventLabel(rel*wAndromeda,CosmicEventsStrings.Get("ev.collision.milkyway"),MilkyWayRadius));
                c.Labels.Add(new CosmicEventLabel(rel*(-wMilky),CosmicEventsStrings.Get("ev.collision.andromeda"),AndromedaRadius));
            }
        }
    }
}
