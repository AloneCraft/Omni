using System;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 1「パルサー（かに星雲）」の進め役。かに星雲の体積の中心に中性子星（CosmicBlackHole の mode 3、磁極の光点）と灯台のビーム（mode 4）を置き、
    /// 自転をイベントの時刻（周期 33.7 ms）で回します。中性子星とビームの材質の自転の周期は <see cref="DisplayPeriod"/>（表示上の秒）で、
    /// シェーダーの時間を「自転の回数 × 表示上の周期」にして回転を合わせます（スロー中は約 1.7 秒で 1 回転、最後の実時間では 1 秒に 30 回転）。
    /// ビームがカメラの方位を横切るたびにクリック（スロー中）、実時間に近づくとクリックの連なり（約 30 Hz の唸り）に変えます。
    /// 星雲の体積は自前の時間で動かさない（材質の P2.w = 0）ので、シェーダーの時間を速めても揺れません。
    /// </summary>
    public sealed class CosmicPulsarStage:CosmicEventStage{
        /// <summary>かに星雲のパルサーの自転周期（秒）。</summary>
        public const double Period=0.0337;
        /// <summary>中性子星とビームの材質の、自転の表示上の周期（秒、Scene の生成器が P1.w と ビームの P3.z に入れる値）。</summary>
        public const float DisplayPeriod=2f;
        /// <summary>
        /// 磁軸の傾き（rad、Scene の生成器が P2.x とビームの P3.x に入れる値）。カメラの仰角 15°（台本）から見て、磁軸が 1 回転に 1 度カメラの方を向く角
        /// （90° − 15°）。ドラッグで仰角を変えると、ビームはカメラを外れます。
        /// </summary>
        public const float MagneticTilt=(float)(75*Math.PI/180);
        /// <summary>クリックから唸りへ移る時計の倍率（1 実秒あたりのイベントの秒）。</summary>
        public const double ClickToBuzzStart=0.08,ClickToBuzzEnd=0.6;

        /// <summary>
        /// 遠くから見たときの光点（CosmicPointGlow）の _CosmicState の添字。中性子星が画面で数画素より小さい間だけ見え、ビームがカメラを向くたびに光ります
        /// （遠くからは点滅する星に見える）。閃光の角の幅はシェーダーの COSMIC_PULSAR_FLASH_WIDTH と同じ程度。
        /// </summary>
        [SerializeField]private int m_GlowBody=4;
        /// <summary>
        /// かに星雲の体積の _CosmicState の添字と半径（m）。カメラが星雲の奥へ入るほど体積を薄くします（中では画面全体が星雲の霧になり、中性子星とビームが見えなかった）。
        /// 外から星雲の全体を見るときは露出を下げます（白く飛んだため）。
        /// </summary>
        [SerializeField]private int m_NebulaBody=1;
        [SerializeField]private double m_NebulaRadius=5.2e16;
        public const double NebulaFarExposure=-1.5;

        public void Configure(int nebulaBody,double nebulaRadius){this.m_NebulaBody=nebulaBody;this.m_NebulaRadius=nebulaRadius;}
        public const double FlashWidth=0.12;
        private static AudioClip s_Click,s_Buzz;
        private double m_LastCrossings=double.NaN;

        public override void Enter(CosmicEventContext context){this.m_LastCrossings=double.NaN;}
        public override void Exit(CosmicEventContext context){if(context.Director!=null){context.Director.SetLoop(null,0);}}

        public override void ApplyEvent(CosmicEventContext c){
            // 自転の回数。Edit Mode では場面の時間が止まっているので、Editor が進めた秒をスローの速さ（場面の始めの時計）で足します。
            double eventTime=c.EventTime+c.EditSeconds*CosmicEventsScript.Rate(c.Scene,0);
            double turns=eventTime/Period;
            c.ShaderSeconds=turns*DisplayPeriod;
            CosmicVector outward=c.Director!=null?c.Director.CameraOutward:new CosmicVector(0,0,1);
            double distance=c.Director!=null?c.Director.CameraDistance:this.m_NebulaRadius*3;
            // 星雲は奥まで残し、中性子星が画面で見え始める距離（星雲の半径の 1/1000 程度）で消します。途中で消すと画面が空になった。
            double outside=CosmicMath.SmoothStep(2e-4*this.m_NebulaRadius,0.05*this.m_NebulaRadius,distance);
            if(this.m_NebulaBody>=0&&this.m_NebulaBody<c.BodyState.Length){c.BodyState[this.m_NebulaBody]=new Vector4((float)outside,1,0,0);}
            c.ExposureEv=NebulaFarExposure*outside;
            // 磁軸（CosmicMagneticAxis と同じ式）とカメラの向きの角から、光点の明るさ（両極）。
            double spin=2*Math.PI*turns;
            var axis=new CosmicVector(Math.Sin(MagneticTilt)*Math.Cos(spin),Math.Cos(MagneticTilt),Math.Sin(MagneticTilt)*Math.Sin(spin));
            double angle=Math.Acos(Math.Min(1,Math.Abs(CosmicVector.Dot(axis,outward))));
            float pulse=(float)(0.15+0.85*Math.Exp(-(angle/FlashWidth)*(angle/FlashWidth)));
            if(this.m_GlowBody>=0&&this.m_GlowBody<c.BodyState.Length){c.BodyState[this.m_GlowBody]=new Vector4(1,1,0,pulse);}
            if(c.Director==null||!c.Playing){this.m_LastCrossings=double.NaN;return;}
            // ビームがカメラの方位を横切った回数（磁軸の方位は CosmicMagneticAxis と同じく、物体の x から z へ 2π × 回数）。
            double azimuth=Math.Atan2(outward.Z,outward.X)/(2*Math.PI);
            double crossings=Math.Floor(turns-azimuth);
            double buzz=CosmicMath.SmoothStep(ClickToBuzzStart,ClickToBuzzEnd,c.Rate);
            if(s_Click==null){s_Click=CosmicEventsAudio.Click();}
            if(s_Buzz==null){s_Buzz=CosmicEventsAudio.PulseTrain(Period);}
            if(!double.IsNaN(this.m_LastCrossings)&&crossings>this.m_LastCrossings&&buzz<0.5){c.Director.PlayCue(s_Click,(float)(1-buzz));}
            this.m_LastCrossings=crossings;
            c.Director.SetLoop(s_Buzz,(float)(0.7*buzz));
        }
    }
}
