using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 5「マグネターの巨大フレア」（SGR 1806-20、2004 年 12 月 27 日）の進め役。中性子星（CosmicScale の中性子星の見た目、磁力線つき）の磁力線が明るさを増し、
    /// 繋ぎ直る瞬間（<see cref="FlareProgress"/>）に画面を白く飛ばす閃光を出し、その後は熱い火の玉が自転（周期 <see cref="SpinPeriod"/> 秒）に合わせて脈打ちます。
    /// 最後はカメラが地球へ移り（主役の点を地球へ滑らかに移す）、閃光が届いた瞬間に夜側の電離層が光ります（強調表現）。地球の位置は表示用で、実際は約 5 万光年先です。
    /// </summary>
    public sealed class CosmicMagnetarStage:CosmicEventStage{
        public const double SpinPeriod=7.6;
        /// <summary>磁力線のねじれの最大角（rad）。</summary>
        public const double MaxTwist=3.2;
        /// <summary>閃光の場面の進み、地球へ移る区間、電離層が光る進み。</summary>
        public const double FlareProgress=0.3,EarthFrom=0.8,EarthTo=0.9,IonosphereProgress=0.93;
        /// <summary>地球を置く位置（表示用、m）。</summary>
        public static readonly CosmicVector EarthPosition=new CosmicVector(0,0,-3.0e8);

        [SerializeField]private int m_StarBody=53,m_FieldBody=54,m_FlashBody=55,m_FireballBody=56,m_IonosphereBody=57;
        private static AudioClip s_Boom;
        private bool m_Boomed;
        private double m_Progress;

        public override CosmicVector Focus=>CosmicEventKit.Lerp(CosmicVector.Zero,EarthPosition,CosmicMath.SmoothStep(EarthFrom,EarthTo,this.m_Progress));

        public override void Enter(CosmicEventContext context){this.m_Boomed=context.Progress>FlareProgress;}

        public override void ApplyEvent(CosmicEventContext c){
            this.m_Progress=c.Progress;
            double p=c.Progress;
            c.ShaderSeconds=c.EventTime;
            // 磁力線は閃光の前にだんだん明るく（ねじれてエネルギーをためる）、閃光の後は落ち着きます。
            double build=CosmicMath.SmoothStep(0.05,FlareProgress,p);
            double relax=p<FlareProgress?1:Math.Exp(-(p-FlareProgress)/0.05);
            // ねじれ: ためている間にだんだん巻き、繋ぎ直る瞬間にほどける（ほどけるのは閃光より速い）。
            double twist=MaxTwist*build*build*(p<FlareProgress?1:Math.Exp(-(p-FlareProgress)/0.012));
            CosmicEventKit.FieldLines(c,this.m_FieldBody,1,0.6+2.4*build*build*relax,twist);
            double flash=CosmicEventKit.Flash(p,FlareProgress,0.01,0.04);
            CosmicEventKit.Glow(c,this.m_FlashBody,flash);
            // 火の玉: 閃光の後、自転に合わせて脈打ちながら弱まる。
            double after=Math.Max(c.EventTime-CosmicEventsScript.EventTime(c.Scene,FlareProgress),0);
            double pulse=0.5+0.5*Math.Cos(2*Math.PI*after/SpinPeriod);
            double fireball=p<FlareProgress?0:(0.25+0.75*pulse*pulse)*Math.Exp(-after/120);
            CosmicEventKit.Glow(c,this.m_FireballBody,fireball*(1-CosmicMath.SmoothStep(EarthFrom,EarthTo,p)));
            CosmicEventKit.Body(c,this.m_StarBody,1,1+4*flash);
            CosmicEventKit.Glow(c,this.m_IonosphereBody,CosmicEventKit.Flash(p,IonosphereProgress,0.005,0.02));
            if(c.Director!=null&&c.Playing){
                if(!this.m_Boomed&&p>=FlareProgress){
                    this.m_Boomed=true;
                    if(s_Boom==null){s_Boom=CosmicEventsAudio.Boom(4);}
                    c.Director.PlayCue(s_Boom,1f);
                }
            }
        }
    }
}
