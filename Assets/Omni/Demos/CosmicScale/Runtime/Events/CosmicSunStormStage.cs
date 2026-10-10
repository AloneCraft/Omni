using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 7「太陽の嵐」（2003 年 10 月のハロウィーンの太陽嵐）の進め役。太陽（CosmicScale の太陽の表面とコロナ。縁のプロミネンスはコロナの見た目に含まれる）の
    /// 黒点の上でフレアの閃光（<see cref="FlareProgress"/>）が起き、プラズマの雲（CME、膨らむ殻）が地球の方向（+x）へ進み、約 19 時間で届きます（ふつうは 1〜3 日）。
    /// 届くとカメラは地球へ移り（主役の点を滑らかに移す）、極にオーロラが光ります。CME の速さは「19 時間で 1 au」から決めています。
    /// </summary>
    public sealed class CosmicSunStormStage:CosmicEventStage{
        public const double SunRadius=6.957e8,AstronomicalUnit=1.495978707e11,EarthRadius=6.371e6;
        /// <summary>フレアの進み、CME が届くまでの時間（秒）、カメラが地球へ移る区間。</summary>
        public const double FlareProgress=0.38,TravelSeconds=19*CosmicEventsScript.Hour,EarthFrom=0.6,EarthTo=0.85;
        public static readonly CosmicVector EarthPosition=new CosmicVector(AstronomicalUnit,0,0);
        /// <summary>太陽風の体積（太陽を中心にした球）の半径（m）。CME の前面（最大 1.15 au）より外まで。</summary>
        public const double WindRadius=1.6*AstronomicalUnit;
        public const double WindFadeFrom=0.38,WindFadeTo=0.5,CmeFadeFrom=0.58,CmeFadeTo=0.68;
        /// <summary>フレアの位置（太陽の表面、地球の側から少し北）。</summary>
        public static readonly CosmicVector FlareOffset=new CosmicVector(0.82,0.35,0.45)*SunRadius;

        [SerializeField]private L.Transform m_Cme;
        [SerializeField]private int m_SunBody=53,m_FlareBody=54,m_CmeBody=55,m_EarthBody=56,m_AuroraNorthBody=57,m_AuroraSouthBody=58,m_WindBody=59;
        private static AudioClip s_Flash;
        private bool m_Flashed;
        private double m_Progress;

        public void Configure(L.Transform cme){this.m_Cme=cme;}
        public override CosmicVector Focus=>CosmicEventKit.Lerp(CosmicVector.Zero,EarthPosition,CosmicMath.SmoothStep(EarthFrom,EarthTo,this.m_Progress));
        public static double Speed=>(AstronomicalUnit-SunRadius)/TravelSeconds;

        public override void Enter(CosmicEventContext context){this.m_Flashed=context.Progress>FlareProgress;}

        public override void ApplyEvent(CosmicEventContext c){
            this.m_Progress=c.Progress;
            double p=c.Progress;
            double flare=CosmicEventKit.Flash(p,FlareProgress,0.008,0.05);
            CosmicEventKit.Glow(c,this.m_FlareBody,flare);
            CosmicEventKit.Body(c,this.m_SunBody,1,1+0.6*flare);
            // CME: フレアの時刻から光の速さではなく Speed で進む殻。殻の中心は太陽からの距離の 0.6 倍、直径は距離の 0.9 倍（円錐状に広がる）。
            double launch=CosmicEventsScript.EventTime(c.Scene,FlareProgress);
            double flight=c.EventTime-launch;
            double front=SunRadius+Math.Max(flight,0)*Speed;
            bool flying=flight>0&&front<AstronomicalUnit*1.15;
            CosmicEventKit.Place(this.m_Cme,new CosmicVector(1,0.05,0)*(front*0.6),front*0.9);
            double cmeFade=flight<=0?0:CosmicMath.SmoothStep(0,0.4*CosmicEventsScript.Hour,flight)*(1-CosmicMath.SmoothStep(AstronomicalUnit*0.9,AstronomicalUnit*1.15,front));
            // カメラが地球へ着く区間（EarthFrom〜）では、雲の内側に入って画面全体がもやになるので、通り過ぎたものとして薄く消す。
            CosmicEventKit.Body(c,this.m_CmeBody,flying?cmeFade*(1-CosmicMath.SmoothStep(CmeFadeFrom,CmeFadeTo,p)):0);
            // オーロラ: CME の前面が地球へ届いた後に光ります（磁気嵐）。
            double arrived=c.EventTime-(launch+TravelSeconds);
            double aurora=arrived<=0?0:CosmicMath.SmoothStep(0,1.5*CosmicEventsScript.Hour,arrived)*(0.75+0.25*Math.Sin(arrived/600));
            CosmicEventKit.Glow(c,this.m_AuroraNorthBody,aurora);
            CosmicEventKit.Glow(c,this.m_AuroraSouthBody,aurora*0.8);
            CosmicEventKit.Body(c,this.m_EarthBody,1);
            // 太陽風: ふだんから弱く流れ、フレアで強くなり、CME が通る間は強いまま、その後ゆっくり落ち着く。
            // カメラが太陽から離れると体積の内側に入って画面全体がもやになるので、離れる前（進み WindFadeFrom〜To）に薄くして消す。
            double windFade=1-CosmicMath.SmoothStep(WindFadeFrom,WindFadeTo,p);
            CosmicEventKit.Body(c,this.m_WindBody,windFade,0.5+2.5*flare);
            if(p>EarthFrom){c.Labels.Add(new CosmicEventLabel(EarthPosition,CosmicEventsStrings.Get("ev.sun.earth"),EarthRadius));}
            if(c.Director!=null&&c.Playing&&!this.m_Flashed&&p>=FlareProgress){
                this.m_Flashed=true;
                if(s_Flash==null){s_Flash=CosmicEventsAudio.Flash();}
                c.Director.PlayCue(s_Flash,0.8f);
            }
        }
    }
}
