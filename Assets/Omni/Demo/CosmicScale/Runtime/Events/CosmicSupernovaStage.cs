using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 10「もしベテルギウスが超新星になったら」（仮定）の進め役。赤色超巨星（CosmicScale のベテルギウスの見た目）の中心が崩壊し（<see cref="CollapseProgress"/>）、
    /// 衝撃波が表面を破る閃光の後、星は消え、放出物の殻（体積、速さ <see cref="ShellSpeed"/>）が広がって数年かけて暗くなります。
    /// </summary>
    public sealed class CosmicSupernovaStage:CosmicEventStage{
        /// <summary>ベテルギウスの半径（太陽の約 764 倍）、放出物の速さ（m/s）。</summary>
        public const double StarRadius=764*6.957e8,ShellSpeed=5.0e6;
        public const double CollapseProgress=0.15,BreakoutProgress=0.17;

        [SerializeField]private L.Transform m_Shell;
        [SerializeField]private int m_StarBody=53,m_FlashBody=54,m_ShellBody=55,m_GlowBody=56;
        private static AudioClip s_Boom;
        private bool m_Boomed;

        public void Configure(L.Transform shell){this.m_Shell=shell;}

        public override void Enter(CosmicEventContext context){this.m_Boomed=context.Progress>BreakoutProgress;}

        public override void ApplyEvent(CosmicEventContext c){
            double p=c.Progress;
            double since=c.EventTime-CosmicEventsScript.EventTime(c.Scene,BreakoutProgress);
            double flash=CosmicEventKit.Flash(p,BreakoutProgress,0.01,0.012);
            // 崩壊から破裂まで星はわずかに明るくなり、破裂の後は殻に隠れて消えます。
            double star=1-CosmicMath.SmoothStep(BreakoutProgress,BreakoutProgress+0.06,p);
            CosmicEventKit.Body(c,this.m_StarBody,star,1+3*CosmicMath.SmoothStep(CollapseProgress,BreakoutProgress,p));
            CosmicEventKit.Glow(c,this.m_FlashBody,flash);
            double r=StarRadius+Math.Max(since,0)*ShellSpeed;
            CosmicEventKit.Place(this.m_Shell,CosmicVector.Zero,2*r);
            double month=CosmicEventsScript.Month;
            CosmicEventKit.Body(c,this.m_ShellBody,since<=0?0:CosmicMath.SmoothStep(0,0.5*month,since)*(0.3+0.7*Math.Exp(-since/(8*month))));
            // 遠くから見たときの光点（光度曲線: 数か月で暗くなる）。
            CosmicEventKit.Glow(c,this.m_GlowBody,since<=0?0:0.4*Math.Exp(-since/(4*month)));
            if(c.Director!=null&&c.Playing&&!this.m_Boomed&&p>=BreakoutProgress){
                this.m_Boomed=true;
                if(s_Boom==null){s_Boom=CosmicEventsAudio.Boom(5);}
                c.Director.PlayCue(s_Boom,1f);
            }
        }
    }
}
