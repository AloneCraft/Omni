using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 12「OJ 287 の二重ブラックホール」の進め役。主のブラックホール（CosmicScale の OJ 287 の見た目: 円盤とジェット）のまわりを、小さい方のブラックホールが
    /// 周期約 12 年の楕円軌道（離心率 <see cref="Eccentricity"/>、円盤に <see cref="Inclination"/> 傾く）で回り、円盤の面を通るたびに閃光が起きます
    /// （光点 CosmicPointGlow の明るさを _CosmicState.w で上げる）。軌道の位置はケプラーの方程式を解いて求めます。小さい方の大きさは見やすく拡大しています（注記）。
    /// </summary>
    public sealed class CosmicOj287Stage:CosmicEventStage{
        /// <summary>公転周期（秒、約 12 年）、離心率、円盤に対する軌道の傾き（rad）、軌道長半径（m、約 0.045 pc）。表示用の概略値です。</summary>
        public const double Period=12*CosmicEventsScript.Year,Eccentricity=0.65,Inclination=0.5,SemiMajorAxis=1.4e15;
        /// <summary>閃光の長さ（イベントの秒、約 4 か月）。</summary>
        public const double FlareSeconds=0.33*CosmicEventsScript.Year;

        [SerializeField]private L.Transform m_Secondary,m_SecondaryGlow,m_Flare;
        [SerializeField]private int m_SecondaryGlowBody=21,m_FlareBody=22;
        private static AudioClip s_Flash;
        private double m_LastCrossing=double.NaN;

        public void Configure(L.Transform secondary,L.Transform secondaryGlow,L.Transform flare,int secondaryGlowBody,int flareBody){
            this.m_Secondary=secondary;this.m_SecondaryGlow=secondaryGlow;this.m_Flare=flare;this.m_SecondaryGlowBody=secondaryGlowBody;this.m_FlareBody=flareBody;
        }

        /// <summary>時刻 t（イベントの秒）の小さい方の位置（主のブラックホールからの相対、m）。軌道面は x 軸のまわりに傾けた面（円盤は y = 0）。</summary>
        public static CosmicVector Position(double t){
            double mean=2*Math.PI*(t/Period-Math.Floor(t/Period));
            double e=Eccentricity,E=mean;
            for(int i=0;i<12;i++){E-=(E-e*Math.Sin(E)-mean)/(1-e*Math.Cos(E));}
            double x=SemiMajorAxis*(Math.Cos(E)-e),y=SemiMajorAxis*Math.Sqrt(1-e*e)*Math.Sin(E);
            return new CosmicVector(x,y*Math.Sin(Inclination),y*Math.Cos(Inclination));
        }

        /// <summary>時刻 t までに円盤の面（y = 0）を通った回数（1 周に 2 回）と、最後に通った時刻。</summary>
        public static int Crossings(double t,out double last){
            // 軌道の y は sin E に比例するので、E が π の倍数のときに面を通ります（近点 E = 0 と遠点 E = π）。
            double half=Period/2;
            // E = π の時刻（平均近点角 π）は周期の半分、E = 0 は周期の倍数。どちらも t / (P/2) の整数で数えられます。
            int n=(int)Math.Floor(t/half);
            last=n*half;
            return n;
        }

        public override void Enter(CosmicEventContext context){this.m_LastCrossing=double.NaN;}

        public override void ApplyEvent(CosmicEventContext c){
            double t=c.EventTime+c.EditSeconds*CosmicEventsScript.Rate(c.Scene,0);
            if(this.m_Secondary!=null&&Application.isPlaying){
                L.Vector3 p=CosmicMath.Vector(Position(t));
                this.m_Secondary.LocalPosition=p;this.m_Secondary.SyncUnityTransform();
                if(this.m_SecondaryGlow!=null){this.m_SecondaryGlow.LocalPosition=p;this.m_SecondaryGlow.SyncUnityTransform();}
            }
            int crossings=Crossings(t,out double last);
            double since=t-last;
            float flare=(float)Math.Exp(-since/FlareSeconds);
            if(this.m_Flare!=null&&Application.isPlaying){
                L.Vector3 at=CosmicMath.Vector(Position(last+1e-3));
                this.m_Flare.LocalPosition=at;this.m_Flare.SyncUnityTransform();
            }
            if(this.m_SecondaryGlowBody>=0&&this.m_SecondaryGlowBody<c.BodyState.Length){c.BodyState[this.m_SecondaryGlowBody]=new Vector4(1,1,0,1);}
            if(this.m_FlareBody>=0&&this.m_FlareBody<c.BodyState.Length){c.BodyState[this.m_FlareBody]=new Vector4(1,1,0,flare);}
            if(c.Director!=null&&c.Playing){
                if(!double.IsNaN(this.m_LastCrossing)&&crossings>this.m_LastCrossing){
                    if(s_Flash==null){s_Flash=CosmicEventsAudio.Flash();}
                    c.Director.PlayCue(s_Flash,0.9f);
                }
                this.m_LastCrossing=crossings;
            }else{this.m_LastCrossing=double.NaN;}
        }
    }
}
