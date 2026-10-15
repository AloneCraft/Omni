using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 10「もしベテルギウスが超新星になったら」（仮定）の進め役。赤色超巨星（CosmicScale のベテルギウスの見た目）の中心が崩壊し（<see cref="CollapseProgress"/>）、
    /// 衝撃波が表面を破る閃光の後、星は消え、放出物の殻（体積、速さ <see cref="ShellSpeed"/>）が広がって数年かけて暗くなります。
    /// 最後はカメラが地球の位置へ移り、地球の夜空のオリオン座（主要 7 星を実際の方向に置く）で、ベテルギウスが最も明るい頃の姿で輝きます（<see cref="EarthFrom"/>〜）。
    /// </summary>
    public sealed class CosmicSupernovaStage:CosmicEventStage{
        /// <summary>ベテルギウスの半径（太陽の約 764 倍）、放出物の速さ（m/s）。</summary>
        public const double StarRadius=764*6.957e8,ShellSpeed=5.0e6;
        public const double CollapseProgress=0.15,BreakoutProgress=0.17;
        /// <summary>地球の夜空へ移る区間（光点が現れる区間）。カメラの台本の節（<see cref="CosmicEventsScript"/>）と合わせる。</summary>
        public const double EarthFrom=0.8,EarthTo=0.9;
        /// <summary>地球からベテルギウスまでの距離（約 548 光年）。</summary>
        public const double EarthDistance=548*CosmicEventsScript.LightYear;

        /// <summary>地球の夜空のオリオン座の星（赤経 h、赤緯 °、距離 光年、見かけの等級）。ベテルギウスは Focus（原点）なので含めない。</summary>
        public static readonly (string Name,double Ra,double Dec,double Ly,double Mag,Color Tint)[] Orion={
            ("Rigel",5.2423,-8.2016,860,0.13,new Color(0.75f,0.85f,1f)),
            ("Bellatrix",5.4189,6.3497,250,1.64,new Color(0.8f,0.88f,1f)),
            ("Alnilam",5.6036,-1.2019,1340,1.69,new Color(0.8f,0.88f,1f)),
            ("Alnitak",5.6793,-1.9426,1260,1.74,new Color(0.8f,0.88f,1f)),
            ("Saiph",5.7959,-9.6696,650,2.06,new Color(0.8f,0.88f,1f)),
            ("Mintaka",5.5334,-0.2991,1200,2.23,new Color(0.8f,0.88f,1f)),
            ("Meissa",5.5855,9.9341,1030,3.30,new Color(0.8f,0.88f,1f)),
        };
        /// <summary>ベテルギウスの赤経（h）・赤緯（°）。</summary>
        public const double BetelgeuseRa=5.9195,BetelgeuseDec=7.4071;

        /// <summary>赤道座標の方向（x = cosδ cosα、y = sinδ（天の北）、z = cosδ sinα）。左手系で、北を上にして外を向くと東が左になる。</summary>
        public static CosmicVector SkyDirection(double raHours,double decDegrees){
            double a=raHours*15*Math.PI/180,d=decDegrees*Math.PI/180;
            return new CosmicVector(Math.Cos(d)*Math.Cos(a),Math.Sin(d),Math.Cos(d)*Math.Sin(a));
        }
        /// <summary>地球から見たオリオン座の星 <paramref name="index"/> の、ベテルギウス（原点）に対する位置（m）。</summary>
        public static CosmicVector OrionPosition(int index){
            var s=Orion[index];
            return SkyDirection(s.Ra,s.Dec)*(s.Ly*CosmicEventsScript.LightYear)-SkyDirection(BetelgeuseRa,BetelgeuseDec)*EarthDistance;
        }
        /// <summary>地球の位置から原点を見るカメラの方位・仰角（°。CosmicEventsDirector.WriteCamera の outward の向き）。</summary>
        public static (double yaw,double pitch) EarthView(){
            CosmicVector outward=-SkyDirection(BetelgeuseRa,BetelgeuseDec);
            return (Math.Atan2(outward.X,outward.Z)*180/Math.PI,Math.Asin(outward.Y)*180/Math.PI);
        }
        /// <summary>1 等星の明るさ（Rigel = 1）に対する、等級 <paramref name="mag"/> の星の相対的な明るさ。</summary>
        public static double RelativeBrightness(double mag)=>Math.Pow(10,-0.4*(mag-Orion[0].Mag));

        [SerializeField]private L.Transform m_Shell;
        [SerializeField]private int m_StarBody=53,m_FlashBody=54,m_ShellBody=55,m_GlowBody=56,m_OrionBody=57;
        /// <summary>地球の夜空での、ベテルギウスの光点と周りのにじみの重み。</summary>
        private const double EarthGlow=2.5,EarthHalo=0.008;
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
            double r=StarRadius+Math.Max(since,0)*ShellSpeed;
            CosmicEventKit.Place(this.m_Shell,CosmicVector.Zero,2*r);
            double month=CosmicEventsScript.Month;
            CosmicEventKit.Body(c,this.m_ShellBody,since<=0?0:CosmicMath.SmoothStep(0,0.5*month,since)*(0.3+0.7*Math.Exp(-since/(8*month))));
            // 遠くから見たときの光点（光度曲線: 数か月で暗くなる）は、下の地球の夜空の光点と同じ天体なのでまとめて書く。
            // 地球の夜空: 最も明るい頃のベテルギウス（半月ほど）が、オリオン座の中で輝く。
            double sky=CosmicMath.SmoothStep(EarthFrom,EarthTo,p);
            CosmicEventKit.Glow(c,this.m_GlowBody,Math.Max(since<=0?0:0.4*Math.Exp(-since/(4*month)),EarthGlow*sky));
            CosmicEventKit.Glow(c,this.m_FlashBody,Math.Max(flash,EarthHalo*sky));
            for(int i=0;i<Orion.Length;i++){CosmicEventKit.Glow(c,this.m_OrionBody+i,sky*Math.Sqrt(RelativeBrightness(Orion[i].Mag)));}
            if(sky>0){
                c.Labels.Add(new CosmicEventLabel(CosmicVector.Zero,CosmicEventsStrings.Get("ev.supernova.betelgeuse"),0));
                c.Labels.Add(new CosmicEventLabel(OrionPosition(2),CosmicEventsStrings.Get("ev.supernova.orion"),0));
            }
            if(c.Director!=null&&c.Playing&&!this.m_Boomed&&p>=BreakoutProgress){
                this.m_Boomed=true;
                if(s_Boom==null){s_Boom=CosmicEventsAudio.Boom(5);}
                c.Director.PlayCue(s_Boom,1f);
            }
        }
    }
}
