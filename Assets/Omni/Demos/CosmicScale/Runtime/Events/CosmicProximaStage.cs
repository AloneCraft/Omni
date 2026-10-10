using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 6「プロキシマ・ケンタウリのフレア」（2019 年 5 月 1 日）の進め役。小さな赤い恒星（半径は太陽の 0.154 倍）が数秒で白く輝き（遠紫外線で約 1 万 4000 倍。
    /// 画面では恒星の発光の倍率と白い光点で表す）、すぐ外を回る惑星プロキシマ b（約 0.0485 au、公転 11.2 日）を照らします。惑星の大きさは見やすく拡大しています（注記）。
    /// </summary>
    public sealed class CosmicProximaStage:CosmicEventStage{
        public const double StarRadius=1.07e8,PlanetOrbit=7.26e9,PlanetPeriod=11.19*CosmicEventsScript.Day,PlanetRadius=7.0e6,PlanetExaggeration=60;
        /// <summary>フレアの進みと、明るさの立ち上がり・減衰（場面の進みの単位）。</summary>
        public const double FlareProgress=0.42,FlareRise=0.01,FlareDecay=0.08;

        [SerializeField]private L.Transform m_Planet;
        [SerializeField]private int m_StarBody=53,m_FlashBody=54,m_PlanetBody=55;
        private static AudioClip s_Flash;
        private bool m_Flashed;

        public void Configure(L.Transform planet){this.m_Planet=planet;}
        public static CosmicVector PlanetPosition(double t){
            double a=2*Math.PI*t/PlanetPeriod+0.6;
            return new CosmicVector(Math.Cos(a)*PlanetOrbit,0,Math.Sin(a)*PlanetOrbit);
        }

        public override void Enter(CosmicEventContext context){this.m_Flashed=context.Progress>FlareProgress;}

        public override void ApplyEvent(CosmicEventContext c){
            double p=c.Progress;
            double flare=CosmicEventKit.Flash(p,FlareProgress,FlareRise,FlareDecay);
            CosmicEventKit.Body(c,this.m_StarBody,1,1+6*flare);
            CosmicEventKit.Glow(c,this.m_FlashBody,flare);
            CosmicEventKit.Body(c,this.m_PlanetBody,1,1+3*flare);
            CosmicVector planet=PlanetPosition(c.EventTime);
            CosmicEventKit.Place(this.m_Planet,planet,2*PlanetRadius*PlanetExaggeration);
            c.Labels.Add(new CosmicEventLabel(planet,CosmicEventsStrings.Get("ev.proxima.planet"),PlanetRadius*PlanetExaggeration));
            if(c.Director!=null&&c.Playing&&!this.m_Flashed&&p>=FlareProgress){
                this.m_Flashed=true;
                if(s_Flash==null){s_Flash=CosmicEventsAudio.Flash();}
                c.Director.PlayCue(s_Flash,0.9f);
            }
        }
    }
}
