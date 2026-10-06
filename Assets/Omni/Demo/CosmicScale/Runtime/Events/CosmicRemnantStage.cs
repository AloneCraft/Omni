using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 13「超新星残骸の一生」の進め役。爆発から約 340 年のカシオペア座 A（明るい繊維の殻。CosmicScale のかに星雲の繊維の形）から時計を速め、
    /// 数万年後のはくちょう座の網状星雲のような淡く細い殻（環の形）へ、1 つの殻として広げながら移し、最後は暗くなって消えます（注記: 1 つの殻を育てて見せる）。
    /// 半径は年齢の <see cref="Expansion"/> 乗（自由膨張から減速する間の目安）で、340 年で約 5 光年。
    /// </summary>
    public sealed class CosmicRemnantStage:CosmicEventStage{
        public const double StartAge=340*CosmicEventsScript.Year,StartRadius=5*CosmicEventsScript.LightYear,Expansion=0.55;
        /// <summary>カシオペア座 A の見た目から網状星雲の見た目へ移る年齢（年）の区間と、消え始める年齢。</summary>
        public const double YoungUntil=2000,OldFrom=8000,FadeFrom=12000;

        [SerializeField]private L.Transform m_Young,m_Old;
        [SerializeField]private int m_YoungBody=53,m_OldBody=54;

        public void Configure(L.Transform young,L.Transform old){this.m_Young=young;this.m_Old=old;}
        public static double Age(double eventTime)=>StartAge+eventTime;
        public static double Radius(double age)=>StartRadius*Math.Pow(age/StartAge,Expansion);

        public override void ApplyEvent(CosmicEventContext c){
            c.ShaderSeconds=c.SceneSeconds;
            // 殻の中心が白く飛んだので、露出を 1.5 EV 下げます。
            c.ExposureEv=-1.5;
            double age=Age(c.EventTime);
            double years=age/CosmicEventsScript.Year;
            double r=Radius(age);
            CosmicEventKit.Place(this.m_Young,CosmicVector.Zero,2*r);
            CosmicEventKit.Place(this.m_Old,CosmicVector.Zero,2*r);
            double old=CosmicMath.SmoothStep(YoungUntil,OldFrom,years);
            double fade=1-0.85*CosmicMath.SmoothStep(FadeFrom,17000,years);
            CosmicEventKit.Body(c,this.m_YoungBody,(1-old)*fade);
            CosmicEventKit.Body(c,this.m_OldBody,old*fade);
        }
    }
}
