using System;

namespace Omni.SolarSystem{
    /// <summary>
    /// 放置中の自動ツアーの進行（純粋な状態機械）。入力が <see cref="IdleSeconds"/> 秒なければ名場面を順に流し、
    /// 各場面を <see cref="SecondsPerPreset"/> 秒見せます。入力があれば直ちに止め、また <see cref="IdleSeconds"/> 秒の無入力で再開します。
    /// 起動引数・URL クエリ solar-tour=1 のときだけ有効です（既定は無効）。
    /// </summary>
    public sealed class SolarSystemTour{
        public const double IdleSeconds=60;
        public const double SecondsPerPreset=20;
        private readonly int m_Count;
        private double m_LastActivity;
        private double m_NextChange;
        private int m_Index=-1;
        private bool m_Running;

        public SolarSystemTour(int presetCount,double now){this.m_Count=Math.Max(1,presetCount);this.m_LastActivity=now;}
        public bool Running=>this.m_Running;

        /// <summary>時刻 now（実時間の秒）で呼ぶ。明示探索中は名場面へ割り込まず、探索終了後から無入力時間を数える。切替時は番号、切替なしは -1。</summary>
        public int Update(double now,bool activity,bool exploration=false){
            if(activity||exploration){this.m_LastActivity=now;this.m_Running=false;return -1;}
            if(!this.m_Running){
                if(now-this.m_LastActivity<IdleSeconds){return -1;}
                this.m_Running=true;this.m_NextChange=now;
            }
            if(now<this.m_NextChange){return -1;}
            this.m_Index=(this.m_Index+1)%this.m_Count;
            this.m_NextChange=now+SecondsPerPreset;
            return this.m_Index;
        }
    }
}


namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystemの着陸で、地形準備による速度切替を連続にする純粋な時計。
    /// 目標速度への指数応答を解析的に積分し、30/60/120fpsでも同じ進みを保つ。
    /// </summary>
    public sealed class SolarLandingProgress{
        public const double SlowRate=0;
        public const double BrakingSeconds=0.20,RecoverySeconds=0.75;
        public double Rate{get;private set;}=1;
        public double Elapsed{get;private set;}

        /// <summary>新しい降下の始めに、進みと速度を初期化する。</summary>
        public void Reset(){this.Elapsed=0;this.Rate=1;}

        /// <summary>実時間deltaSecondsと地形準備状態から、今回進める秒数を返す。</summary>
        public double Advance(double deltaSeconds,bool ready){
            if(double.IsNaN(deltaSeconds)||double.IsInfinity(deltaSeconds)||deltaSeconds<0){throw new ArgumentOutOfRangeException(nameof(deltaSeconds));}
            if(deltaSeconds==0){return 0;}
            double target=ready?1:SlowRate;
            double tau=target<this.Rate?BrakingSeconds:RecoverySeconds;
            double decay=Math.Exp(-deltaSeconds/tau);
            double increment=target*deltaSeconds+(this.Rate-target)*tau*(1-decay);
            this.Rate=target+(this.Rate-target)*decay;
            if(!ready)increment=0;
            this.Elapsed+=increment;
            return increment;
        }
    }
}
