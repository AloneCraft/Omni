using System;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystemの着陸で、地形準備による速度切替を連続にする純粋な時計。
    /// 目標速度への指数応答を解析的に積分し、30/60/120fpsでも同じ進みを保つ。
    /// 準備できていない間の目標速度は <see cref="SlowRate"/>=0 で、進みは完全に止まる（準備できるまで再開しない）。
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
