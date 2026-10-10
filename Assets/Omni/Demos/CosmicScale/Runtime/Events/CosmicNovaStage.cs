using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 8「新星（へびつかい座 RS 星）」の進め役。赤色巨星（CosmicScale の赤色巨星の見た目）からガスが白色矮星（光点、拡大）へ流れ込み、
    /// 表面で核爆発すると（<see cref="ExplosionProgress"/>）白色矮星が一気に輝き、放出された殻が巨星の風にぶつかりながら広がります（双極の形の体積、速さ <see cref="ShellSpeed"/>）。
    /// 殻は巨星の風で減速するので、半径は経過時間の 0.7 乗で広げます（2006 年の観測で衝撃波が減速した流れ）。
    /// </summary>
    public sealed class CosmicNovaStage:CosmicEventStage{
        /// <summary>巨星の半径、2 つの星の間隔（約 1.5 au）、殻の初速（m/s）。</summary>
        public const double GiantRadius=2.1e10,Separation=2.2e11,ShellSpeed=4.0e6;
        public const double ExplosionProgress=0.18;
        public static readonly CosmicVector DwarfPosition=new CosmicVector(Separation,0,0);

        [SerializeField]private L.Transform m_Shell;
        [SerializeField]private int m_GiantBody=53,m_DwarfBody=54,m_FlashBody=55,m_ShellBody=56,m_StreamBody=57;
        private static AudioClip s_Boom;
        private bool m_Boomed;

        public void Configure(L.Transform shell){this.m_Shell=shell;}
        public override CosmicVector Focus=>DwarfPosition*0.5;

        public static double ShellRadius(double seconds){
            if(seconds<=0){return 0;}
            const double day=CosmicEventsScript.Day;
            return ShellSpeed*day*Math.Pow(seconds/day,0.7);
        }

        public override void Enter(CosmicEventContext context){this.m_Boomed=context.Progress>ExplosionProgress;}

        public override void ApplyEvent(CosmicEventContext c){
            double p=c.Progress;
            double since=c.EventTime-CosmicEventsScript.EventTime(c.Scene,ExplosionProgress);
            double flash=CosmicEventKit.Flash(p,ExplosionProgress,0.01,0.012);
            CosmicEventKit.Glow(c,this.m_DwarfBody,1);
            CosmicEventKit.Glow(c,this.m_FlashBody,flash);
            CosmicEventKit.Glow(c,this.m_StreamBody,0.6*(1-0.8*CosmicMath.SmoothStep(ExplosionProgress,ExplosionProgress+0.05,p)));
            double r=ShellRadius(since);
            CosmicEventKit.Place(this.m_Shell,DwarfPosition,2*r);
            CosmicEventKit.Body(c,this.m_ShellBody,since<=0?0:CosmicMath.SmoothStep(0,8*CosmicEventsScript.Day,since)*Math.Exp(-since/(20*CosmicEventsScript.Day)));
            CosmicEventKit.Body(c,this.m_GiantBody,1,1+0.5*flash);
            c.Labels.Add(new CosmicEventLabel(DwarfPosition,CosmicEventsStrings.Get("ev.nova.dwarf"),2e9));
            if(c.Director!=null&&c.Playing&&!this.m_Boomed&&p>=ExplosionProgress){
                this.m_Boomed=true;
                if(s_Boom==null){s_Boom=CosmicEventsAudio.Boom(4);}
                c.Director.PlayCue(s_Boom,0.9f);
            }
        }
    }
}
