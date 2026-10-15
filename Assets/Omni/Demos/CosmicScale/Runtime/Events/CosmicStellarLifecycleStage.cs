using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面「星の一生」の進め役（2026-10-06 のユーザー指示「パルサー、恒星、超新星爆発、マグネター」。日本科学情報「宇宙最強の磁力 マグネターの正体」を参考）。
    /// 分子雲の中で原始星が灯り（細いジェット）→ 雲が晴れて青白い大質量星（約 20 太陽質量）が輝き → 赤色超巨星へ膨らみ → 中心核が崩壊して超新星爆発、殻が広がり →
    /// 中心に生まれた中性子星がパルサーとしてビームを回し → 最後に磁場の特に強い中性子星（マグネター）として、磁力線が強く光ってねじれが解ける閃光を出す、までを一続きに見せます。
    /// 数百万年を大きく縮めて見せ、見た目の切り替えは場面の進み（<see cref="CosmicEventContext.Progress"/>）で決めます。最後の 2 段は「生まれた中性子星のうち磁場の強いものがマグネター」
    /// という対比で、1 つの星がパルサーからマグネターへ変わるわけではありません（注記）。
    /// </summary>
    public sealed class CosmicStellarLifecycleStage:CosmicEventStage{
        /// <summary>主系列の星の半径（太陽の約 10 倍）、赤色超巨星の半径（太陽の約 1000 倍）、放出物の速さ（m/s）。</summary>
        public const double MainSequenceRadius=7.0e9,SupergiantRadius=7.0e11,ShellSpeed=5.0e6;
        /// <summary>各段の進み: 原始星、主系列、超巨星へ膨らむ区間、崩壊（超新星）、パルサー、マグネターの閃光。</summary>
        public const double ProtostarFrom=0.05,MainSequenceFrom=0.16,SwellFrom=0.36,SwellTo=0.46,CollapseProgress=0.48,PulsarFrom=0.7,MagnetarFrom=0.9,MagnetarFlare=0.93;
        /// <summary>中性子星の自転周期（秒、かに星雲のパルサーと同じ）と、材質の表示上の周期（秒）、マグネターの火の玉の脈動の周期（秒）。</summary>
        public const double SpinPeriod=CosmicPulsarStage.Period,MagnetarPulse=7.6;
        public const float DisplayPeriod=CosmicPulsarStage.DisplayPeriod;
        /// <summary>磁軸の傾き（rad）。場面の最後のカメラの仰角 15° から見て、磁軸が 1 回転に 1 度カメラを向く角（90° − 15°）。</summary>
        public const float MagneticTilt=(float)(75*Math.PI/180);

        [SerializeField]private L.Transform m_Star,m_StarCorona,m_Supergiant,m_SupergiantCorona,m_Shell;
        [SerializeField]private float m_StarCoronaRatio=2.2f,m_SupergiantCoronaRatio=2.3f;
        [SerializeField]private int m_CloudBody=53,m_ProtostarBody=54,m_ProtoJetBody=55,m_StarBody=56,m_SupergiantBody=57,m_FlashBody=58,m_ShellBody=59,
            m_NeutronStarBody=60,m_BeamBody=61,m_FieldBody=62,m_MagnetarBody=63;
        private static AudioClip s_Boom,s_Flare;
        private bool m_Boomed,m_Flared;

        public void Configure(L.Transform star,L.Transform starCorona,float starCoronaRatio,L.Transform supergiant,L.Transform supergiantCorona,float coronaRatio,L.Transform shell){
            this.m_Star=star;this.m_StarCorona=starCorona;this.m_StarCoronaRatio=starCoronaRatio;
            this.m_Supergiant=supergiant;this.m_SupergiantCorona=supergiantCorona;this.m_SupergiantCoronaRatio=coronaRatio;this.m_Shell=shell;
        }

        /// <summary>
        /// 恒星の表面は不透明（表示の重みでは消えない）ので、見せない間は大きさを 1 m にして隠します。
        /// 重みだけ 0 にすると、膨らむ前の赤色超巨星が同じ位置の黒い球として主系列の星を隠した（2026-10-06 の撮影）。
        /// </summary>
        private static void PlaceStar(L.Transform surface,L.Transform corona,float coronaRatio,double radius,bool visible){
            CosmicEventKit.Place(surface,CosmicVector.Zero,visible?2*radius:1);
            CosmicEventKit.Place(corona,CosmicVector.Zero,visible?2*radius*coronaRatio:1);
        }

        /// <summary>赤色超巨星の半径（m）: 主系列の半径から超巨星の半径へ、膨らむ区間で対数的に。</summary>
        public static double SupergiantRadiusAt(double p){
            double s=CosmicMath.SmoothStep(SwellFrom,SwellTo,p);
            return Math.Exp(Math.Log(MainSequenceRadius)+(Math.Log(SupergiantRadius)-Math.Log(MainSequenceRadius))*s);
        }

        public override void Enter(CosmicEventContext context){this.m_Boomed=context.Progress>CollapseProgress;this.m_Flared=context.Progress>MagnetarFlare;}

        public override void ApplyEvent(CosmicEventContext c){
            double p=c.Progress;
            double since=c.EventTime-CosmicEventsScript.EventTime(c.Scene,CollapseProgress);
            // 中性子星の自転: 場面の実時間 × 時計の倍率で進めます。イベントの時刻は数百万年が積もった後なので、double ではミリ秒が分解できない（増分が丸めに埋もれる）。
            double spin=(c.SceneSeconds+c.EditSeconds)*Math.Min(c.Rate,1);
            c.ShaderSeconds=p<CollapseProgress?c.SceneSeconds:spin/SpinPeriod*DisplayPeriod;
            // 分子雲と原始星。
            CosmicEventKit.Body(c,this.m_CloudBody,1-CosmicMath.SmoothStep(0.1,0.26,p));
            CosmicEventKit.Glow(c,this.m_ProtostarBody,CosmicEventKit.Window(p,ProtostarFrom,0.12,0.2,0.26));
            CosmicEventKit.Body(c,this.m_ProtoJetBody,1,CosmicEventKit.Window(p,0.08,0.14,0.2,0.26));
            // 主系列の星 → 赤色超巨星（同じ位置で見た目を入れ替え、超巨星の大きさは膨らむ区間で広げる）。
            double star=CosmicEventKit.Window(p,MainSequenceFrom,0.24,SwellFrom,SwellFrom+0.05);
            CosmicEventKit.Body(c,this.m_StarBody,star,star);
            double giant=CosmicEventKit.Window(p,SwellFrom,SwellFrom+0.05,CollapseProgress,CollapseProgress+0.02);
            double r=SupergiantRadiusAt(p);
            PlaceStar(this.m_Star,this.m_StarCorona,this.m_StarCoronaRatio,MainSequenceRadius,star>0);
            PlaceStar(this.m_Supergiant,this.m_SupergiantCorona,this.m_SupergiantCoronaRatio,r,giant>0);
            CosmicEventKit.Body(c,this.m_SupergiantBody,giant,giant*(1+3*CosmicMath.SmoothStep(CollapseProgress-0.02,CollapseProgress,p)));
            // 超新星: 閃光と広がる殻。
            CosmicEventKit.Glow(c,this.m_FlashBody,CosmicEventKit.Flash(p,CollapseProgress,0.005,0.012));
            CosmicEventKit.Place(this.m_Shell,CosmicVector.Zero,2*(SupergiantRadius+Math.Max(since,0)*ShellSpeed));
            CosmicEventKit.Body(c,this.m_ShellBody,since<=0?0:CosmicEventKit.Window(p,CollapseProgress,CollapseProgress+0.04,0.74,0.84));
            // 中性子星（崩壊の後に現れる）、パルサーのビーム、磁力線。マグネターの段ではビームを消し、磁力線を強く光らせます。
            double born=CosmicMath.SmoothStep(CollapseProgress+0.02,CollapseProgress+0.08,p);
            double magnetar=CosmicMath.SmoothStep(MagnetarFrom,MagnetarFrom+0.02,p);
            double afterFlare=Math.Max(c.SceneSeconds-CosmicEventsScript.Scenes[c.Scene].Seconds*MagnetarFlare,0);
            double pulse=0.5+0.5*Math.Cos(2*Math.PI*afterFlare/MagnetarPulse);
            // マグネターの火の玉は中性子星の発光の脈動で表します（画面全体の光点で脈動させると白く飛んだ）。
            CosmicEventKit.Body(c,this.m_NeutronStarBody,born,born*(1+magnetar*(1+3*pulse*pulse)));
            CosmicEventKit.Body(c,this.m_BeamBody,1,born*CosmicEventKit.Window(p,PulsarFrom-0.06,PulsarFrom,MagnetarFrom-0.02,MagnetarFrom));
            // マグネターの磁力線は、ねじれをためて閃光で繋ぎ直る（場面 5 と同じ動き）。
            double twist=CosmicMagnetarStage.MaxTwist*magnetar*CosmicMath.SmoothStep(MagnetarFrom,MagnetarFlare,p)*(p<MagnetarFlare?1:Math.Exp(-(p-MagnetarFlare)/0.01));
            CosmicEventKit.FieldLines(c,this.m_FieldBody,born,born*(1+3*magnetar),twist);
            CosmicEventKit.Glow(c,this.m_MagnetarBody,CosmicEventKit.Flash(p,MagnetarFlare,0.005,0.008));
            if(p>=PulsarFrom&&p<MagnetarFrom){c.Labels.Add(new CosmicEventLabel(CosmicVector.Zero,CosmicEventsStrings.Get("ev.lifecycle.pulsar"),3e4));}
            if(p>=MagnetarFrom){c.Labels.Add(new CosmicEventLabel(CosmicVector.Zero,CosmicEventsStrings.Get("ev.lifecycle.magnetar"),3e4));}
            if(p>=ProtostarFrom+0.03&&p<0.2){c.Labels.Add(new CosmicEventLabel(CosmicVector.Zero,CosmicEventsStrings.Get("ev.lifecycle.protostar"),1e12));}
            if(p>=0.24&&p<SwellFrom){c.Labels.Add(new CosmicEventLabel(CosmicVector.Zero,CosmicEventsStrings.Get("ev.lifecycle.star"),MainSequenceRadius));}
            if(p>=SwellTo-0.04&&p<CollapseProgress){c.Labels.Add(new CosmicEventLabel(CosmicVector.Zero,CosmicEventsStrings.Get("ev.lifecycle.supergiant"),SupergiantRadius));}
            if(c.Director==null||!c.Playing){return;}
            if(!this.m_Boomed&&p>=CollapseProgress){
                this.m_Boomed=true;
                if(s_Boom==null){s_Boom=CosmicEventsAudio.Boom(5);}
                c.Director.PlayCue(s_Boom,1f);
            }
            if(!this.m_Flared&&p>=MagnetarFlare){
                this.m_Flared=true;
                if(s_Flare==null){s_Flare=CosmicEventsAudio.Flash();}
                c.Director.PlayCue(s_Flare,0.9f);
            }
        }
    }
}
