using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 14「スターバースト（M82）」の進め役。円盤の銀河（CosmicScale の銀河の円盤の形、横から見る）の中心部で超新星が続けざまに光り（光点 <see cref="FlashSlots"/> 個を
    /// 決まった順に点滅させる）、円盤の上下へ赤いガスの風（超銀河風、双極の体積）が吹き出して広がります。風の速さは約 1000 km/s（数百万年で約 1 万光年）。
    /// </summary>
    public sealed class CosmicStarburstStage:CosmicEventStage{
        public const double GalaxyRadius=1.85e4*CosmicEventsScript.LightYear,CoreRadius=1500*CosmicEventsScript.LightYear,WindSpeed=1.0e6;
        public const int FlashSlots=5;
        /// <summary>超新星の光点の点滅の周期（実時間の秒）。</summary>
        public const double FlashPeriod=2.3;

        [SerializeField]private L.Transform m_Wind;
        [SerializeField]private L.Transform[] m_Flashes=new L.Transform[FlashSlots];
        [SerializeField]private int m_GalaxyBody=53,m_WindBody=54,m_FirstFlashBody=55;

        public void Configure(L.Transform wind,L.Transform[] flashes){this.m_Wind=wind;this.m_Flashes=flashes;}

        /// <summary>光点 <paramref name="slot"/> の <paramref name="cycle"/> 回目の位置（中心部の円盤の中、決まった擬似乱数）。</summary>
        public static CosmicVector FlashPosition(int slot,long cycle){
            double h(double x)=>x-Math.Floor(x);
            double a=h(Math.Sin(slot*12.9898+cycle*78.233)*43758.5453)*2*Math.PI;
            double r=Math.Sqrt(h(Math.Sin(slot*93.989+cycle*67.345)*24634.6345))*CoreRadius;
            double y=(h(Math.Sin(slot*39.425+cycle*11.135)*14375.85)-0.5)*0.15*CoreRadius;
            return new CosmicVector(Math.Cos(a)*r,y,Math.Sin(a)*r);
        }

        public override void ApplyEvent(CosmicEventContext c){
            double t=c.SceneSeconds+c.EditSeconds;
            c.ShaderSeconds=c.SceneSeconds;
            for(int i=0;i<FlashSlots&&i<this.m_Flashes.Length;i++){
                double phase=t/FlashPeriod+i/(double)FlashSlots;
                long cycle=(long)Math.Floor(phase);
                double f=phase-cycle;
                CosmicEventKit.Move(this.m_Flashes[i],FlashPosition(i,cycle));
                CosmicEventKit.Glow(c,this.m_FirstFlashBody+i,Math.Exp(-f/0.12)*CosmicMath.SmoothStep(0,0.02,f));
            }
            // 風は円盤に垂直（物体の Y）に広がります。大きさは経過時間に比例し、銀河の半径の 1.2 倍で止まります。
            double height=Math.Min(WindSpeed*c.EventTime,1.2*GalaxyRadius);
            CosmicEventKit.Place(this.m_Wind,CosmicVector.Zero,Math.Max(2*height,2*CoreRadius));
            CosmicEventKit.Body(c,this.m_WindBody,CosmicMath.SmoothStep(0,0.3*GalaxyRadius,height));
            CosmicEventKit.Body(c,this.m_GalaxyBody,1);
        }
    }
}
