using System;

namespace Omni.CosmicScale{
    /// <summary>
    /// ドラッグとフリックで再生位置 u を前後させる計算（マウスの左ボタン・タッチ。入力の読み取りは <see cref="CosmicScaleDirector"/>）。
    /// <para>
    /// 押してから <see cref="TapSlopPixels"/> 以上動くとドラッグになり、最初に大きく動いた軸（横か縦）に固定します。
    /// 横は左へ、縦は上へ払うと先へ（遠くへ）進みます（ホイールを下へ回すのと同じ向き）。画面の幅（縦なら高さ）の
    /// <see cref="ScreenPerStage"/> を動かすと 1 段です。離したときの速さ（直近 <see cref="VelocityWindowSeconds"/> 秒）で慣性を付け、
    /// 勢いの先の段で止まります（速く払うほど先の段まで進む。最大 <see cref="MaxCoastStages"/> 段）。遅く離したときは最寄りの段へ戻ります。
    /// 段へ寄せる動きは臨界減衰のばねで、離した瞬間の速さから途切れずにつながります。
    /// </para>
    /// </summary>
    public sealed class CosmicDragScrub{
        /// <summary>ドラッグとみなす最小の移動（ピクセル）。これより小さい押して離すはタップです。</summary>
        public const float TapSlopPixels=12f;
        /// <summary>1 段に相当するドラッグの長さ（画面の幅、縦なら高さに対する比）。</summary>
        public const double ScreenPerStage=0.6;
        /// <summary>離したときの速さを測る区間（秒）。</summary>
        public const double VelocityWindowSeconds=0.08;
        /// <summary>慣性の時定数（秒）。勢いの先 = 位置 + 速さ × この値。</summary>
        public const double CoastSeconds=0.35;
        /// <summary>これより遅く離したら（段/秒）、最寄りの段へ戻します。</summary>
        public const double FlickMinStagesPerSecond=0.6;
        /// <summary>1 回のフリックで進む最大の段数。</summary>
        public const double MaxCoastStages=4;
        /// <summary>段へ寄せるばねの角振動数（1/秒）。</summary>
        public const double SpringRate=7;

        private const int SampleCount=16;
        private readonly double[] m_SampleTime=new double[SampleCount],m_SampleU=new double[SampleCount];
        private int m_SampleHead,m_Samples;
        private float m_StartX,m_StartY;
        private double m_StartU;
        private int m_Axis=-1;
        private double m_Velocity,m_Target;

        /// <summary>押している間（ドラッグ前のタップ判定中を含む）。</summary>
        public bool Pressed{get;private set;}
        /// <summary>ドラッグ中（u を指に合わせて動かしている）。</summary>
        public bool Dragging{get;private set;}
        /// <summary>離した後、段へ寄せている間。</summary>
        public bool Coasting{get;private set;}
        /// <summary>ドラッグ中か寄せている間（自動再生と前後の移動を止める）。</summary>
        public bool Active=>this.Dragging||this.Coasting;
        /// <summary>寄せている先の段。</summary>
        public double Target=>this.m_Target;

        /// <summary>押した。</summary>
        public void Press(float x,float y,double u,double time){
            this.Pressed=true;this.Dragging=false;this.Coasting=false;this.m_Axis=-1;
            this.m_StartX=x;this.m_StartY=y;this.m_StartU=u;this.m_Samples=0;this.m_SampleHead=0;
            this.Record(time,u);
        }

        /// <summary>押したまま動いた。ドラッグ中なら新しい u を返します（それ以外は null）。</summary>
        public double? Move(float x,float y,float screenWidth,float screenHeight,double maxU,double time){
            if(!this.Pressed){return null;}
            float dx=x-this.m_StartX,dy=y-this.m_StartY;
            if(!this.Dragging){
                if(dx*dx+dy*dy<TapSlopPixels*TapSlopPixels){return null;}
                this.Dragging=true;
                this.m_Axis=Math.Abs(dx)>=Math.Abs(dy)?0:1;
            }
            double u=Math.Clamp(this.m_StartU+StagesFor(dx,dy,this.m_Axis,screenWidth,screenHeight),0,maxU);
            this.Record(time,u);
            return u;
        }

        /// <summary>離した。タップ（ドラッグにならなかった）なら true を返します。ドラッグなら勢いの先の段へ寄せ始めます。</summary>
        public bool Release(double u,double maxU,double time){
            if(!this.Pressed){return false;}
            this.Pressed=false;
            if(!this.Dragging){return true;}
            this.Dragging=false;
            this.Record(time,u);
            this.m_Velocity=this.ReleaseVelocity(time);
            this.m_Target=CoastTarget(u,this.m_Velocity,maxU);
            this.Coasting=true;
            return false;
        }

        /// <summary>寄せている途中を止めます（キー・ホイール・自動化の操作が来たとき）。</summary>
        public void Cancel(){this.Pressed=false;this.Dragging=false;this.Coasting=false;this.m_Velocity=0;}

        /// <summary>寄せる動きを dt 秒進めた u を返します。着いたら <see cref="Coasting"/> が false になります。</summary>
        public double Step(double u,double dt){
            if(!this.Coasting){return u;}
            // 臨界減衰のばね x(t) = (A + B t) e^{−ωt}（x = u − 目標）を厳密に dt 進めます（刻みの大きさで振動しない）。
            double w=SpringRate,a=u-this.m_Target,b=this.m_Velocity+w*a,e=Math.Exp(-w*dt);
            double x=(a+b*dt)*e;
            this.m_Velocity=(b-w*(a+b*dt))*e;
            // 目標を越えたら（初速が大きい場合）そこで止めます。
            if(Math.Abs(x)<1e-4&&Math.Abs(this.m_Velocity)<1e-3||a!=0&&Math.Sign(x)!=Math.Sign(a)){
                this.Coasting=false;this.m_Velocity=0;
                return this.m_Target;
            }
            return this.m_Target+x;
        }

        /// <summary>ドラッグの移動量（ピクセル）を段数へ直します。横は左へ、縦は上へ動かすと正（先へ進む）。</summary>
        public static double StagesFor(float dx,float dy,int axis,float screenWidth,float screenHeight){
            return axis==0?-dx/(Math.Max(screenWidth,1f)*ScreenPerStage):dy/(Math.Max(screenHeight,1f)*ScreenPerStage);
        }

        /// <summary>離したときの位置と速さ（段/秒）から、止まる段を決めます。</summary>
        public static double CoastTarget(double u,double velocity,double maxU){
            double target;
            if(Math.Abs(velocity)<FlickMinStagesPerSecond){
                target=Math.Round(u);
            }else{
                // 払った向きへ、少なくとも次の段まで進みます（短く速いフリックでも 1 段進む）。
                double projected=Math.Round(u+velocity*CoastSeconds);
                target=velocity>0?Math.Max(projected,Math.Floor(u)+1):Math.Min(projected,Math.Ceiling(u)-1);
                target=Math.Clamp(target,Math.Round(u)-MaxCoastStages,Math.Round(u)+MaxCoastStages);
            }
            return Math.Clamp(target,0,Math.Floor(maxU));
        }

        private void Record(double time,double u){
            this.m_SampleTime[this.m_SampleHead]=time;this.m_SampleU[this.m_SampleHead]=u;
            this.m_SampleHead=(this.m_SampleHead+1)%SampleCount;
            this.m_Samples=Math.Min(this.m_Samples+1,SampleCount);
        }

        // 直近の区間の平均の速さ。区間より前の最後の標本を起点にします（指を止めてから離したら 0 に近い）。
        private double ReleaseVelocity(double now){
            if(this.m_Samples<2){return 0;}
            int newest=(this.m_SampleHead-1+SampleCount)%SampleCount;
            int oldest=newest;
            for(int i=1;i<this.m_Samples;i++){
                int index=(newest-i+SampleCount)%SampleCount;
                oldest=index;
                if(now-this.m_SampleTime[index]>=VelocityWindowSeconds){break;}
            }
            double span=this.m_SampleTime[newest]-this.m_SampleTime[oldest];
            // 最後の動きから時間が経って離した（指を止めた）なら、その分も区間に含めます。
            span=Math.Max(span,now-this.m_SampleTime[oldest]);
            return span>1e-4?(this.m_SampleU[newest]-this.m_SampleU[oldest])/span:0;
        }
    }
}
