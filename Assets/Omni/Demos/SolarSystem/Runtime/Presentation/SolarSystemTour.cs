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

        /// <summary>時刻 now（実時間の秒）で呼びます。名場面を切り替えるときは、その番号を返します（切り替えなければ -1）。</summary>
        public int Update(double now,bool activity){
            if(activity){this.m_LastActivity=now;this.m_Running=false;return -1;}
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
