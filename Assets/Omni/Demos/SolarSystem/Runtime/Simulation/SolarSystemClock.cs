using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem デモのシミュレーション時計。正本は J2000.0 TT からの経過時間を Q63.64 秒で持つ <see cref="Units.Duration"/> で、
    /// 毎フレーム「実時間の差分 × 時間倍率」を固定小数点で足すため、長時間回しても丸め誤差が累積しません。
    /// 時間倍率は固定の段（停止・±1秒/秒〜±1年/秒）から選びます。暦の有効範囲（1900〜2050年。衛星の暦が 1900 年から）を出たら
    /// 範囲の端で止め、<see cref="RangeLimited"/> を立てます（範囲外の外挿は根拠のない配置になるため Fail Closed）。
    /// SolarSystem.unity の SolarSystemDirector が所有し、HUD とキー操作から操作します。
    /// </summary>
    public sealed class SolarSystemClock{
        /// <summary>選べる時間倍率（シミュレーション秒 / 実秒）。0 は停止。</summary>
        public static readonly double[] Steps={1,24,60,600,3600,86400,604800,2629800,31557600};
        private static readonly string[] StepNames={"1 s/s","1 day/h","1 min/s","10 min/s","1 h/s","1 day/s","1 week/s","1 month/s","1 year/s"};
        /// <summary>既定は 24 倍（地球が実時間の 1 時間で 1 回自転する速さ）。</summary>
        public const int DefaultStepIndex=1;
        private Units.Duration m_Elapsed;
        private int m_StepIndex=DefaultStepIndex;
        private bool m_Reverse,m_Paused;
        private readonly Units.Duration m_Minimum,m_Maximum;

        public SolarSystemClock(DateTime startUtc){
            if(!Units.Duration.TryFromSeconds(SolarTime.UtcToTtSeconds(SolarTime.ValidFromUtc),out this.m_Minimum)||
               !Units.Duration.TryFromSeconds(SolarTime.UtcToTtSeconds(SolarTime.ValidToUtc),out this.m_Maximum)){
                throw new InvalidOperationException("暦の有効範囲を Duration に変換できません。");
            }
            this.SetUtc(startUtc);
        }

        /// <summary>J2000.0 TT からの経過秒（暦の評価に渡す倍精度値）。</summary>
        public double TtSeconds{
            get{
                if(!this.m_Elapsed.TryToSeconds(out double seconds)){throw new InvalidOperationException("時計の値を読めません。");}
                return seconds;
            }
        }
        public Units.Duration Elapsed=>this.m_Elapsed;
        public DateTime Utc=>SolarTime.TtSecondsToUtc(this.TtSeconds);
        public int StepIndex=>this.m_StepIndex;
        public bool Reverse=>this.m_Reverse;
        public bool Paused=>this.m_Paused;
        /// <summary>有効範囲の端で止まったとき true。時刻を範囲内へ戻すと false になります。</summary>
        public bool RangeLimited{get;private set;}
        /// <summary>
        /// 時刻を飛ばした回数（<see cref="SetUtc"/> のたびに増える）。<see cref="Advance"/> の普通の進みは、倍率が大きく 1 フレームに何日進んでも数えません。
        /// 露出のなめらかな変化など、「時刻が飛んだ」と「速く進んだ」を区別したい側が使います。
        /// </summary>
        public int JumpCount{get;private set;}
        /// <summary>現在の時間倍率（符号付き、停止中は 0）。</summary>
        public double Scale=>this.m_Paused?0:(this.m_Reverse?-Steps[this.m_StepIndex]:Steps[this.m_StepIndex]);
        public string ScaleLabel=>this.m_Paused?"PAUSED":(this.m_Reverse?"-":"")+StepNames[this.m_StepIndex];

        /// <summary>UTC 日時へ移動します。範囲外なら端に合わせて RangeLimited を立てます。</summary>
        public void SetUtc(DateTime utc){
            if(!Units.Duration.TryFromSeconds(SolarTime.UtcToTtSeconds(utc),out Units.Duration value)){throw new ArgumentOutOfRangeException(nameof(utc));}
            this.m_Elapsed=value;this.RangeLimited=false;this.ClampToRange();
            this.JumpCount++;
        }

        /// <summary>実時間の差分（秒）だけ進めます。</summary>
        public void Advance(double realSeconds){
            if(this.m_Paused||!(realSeconds>0)){return;}
            if(!Units.Duration.TryFromSeconds(realSeconds,out Units.Duration real)||
               !Units.TimeScale.TryFromDouble(this.Scale,out Units.TimeScale scale)||
               !Units.Duration.TryScale(real,scale,out Units.Duration step)||
               !Units.Duration.TryAdd(this.m_Elapsed,step,out Units.Duration next)){
                throw new InvalidOperationException("時計を進められません。");
            }
            this.m_Elapsed=next;this.ClampToRange();
        }

        // 一時停止中の Faster/Slower は、倍率を変えずに再開だけする。Space・逆行と同じく、範囲の止まりも ResumeFromLimit で解く。
        public void Faster(){if(this.m_Paused){this.m_Paused=false;this.ResumeFromLimit();return;}this.m_StepIndex=Math.Min(this.m_StepIndex+1,Steps.Length-1);}
        public void Slower(){if(this.m_Paused){this.m_Paused=false;this.ResumeFromLimit();return;}this.m_StepIndex=Math.Max(this.m_StepIndex-1,0);}
        public void ToggleReverse(){this.m_Reverse=!this.m_Reverse;this.ResumeFromLimit();}
        public void TogglePause(){this.m_Paused=!this.m_Paused;if(!this.m_Paused){this.ResumeFromLimit();}}
        public void SetPaused(bool paused){this.m_Paused=paused;}
        /// <summary>倍率の段を直接指定します（自動化と起動引数用）。</summary>
        public void SetScale(double scale){
            if(scale==0){this.m_Paused=true;return;}
            this.m_Paused=false;this.m_Reverse=scale<0;
            double magnitude=Math.Abs(scale);int best=0;
            for(int i=1;i<Steps.Length;i++){if(Math.Abs(Math.Log(Steps[i]/magnitude))<Math.Abs(Math.Log(Steps[best]/magnitude))){best=i;}}
            this.m_StepIndex=best;
        }

        private void ResumeFromLimit(){
            // 端で止まった後は、範囲の内側へ向かう操作だけ再開できます。
            if(!this.RangeLimited){return;}
            bool atMaximum=this.m_Elapsed>=this.m_Maximum;
            if((atMaximum&&this.m_Reverse)||(!atMaximum&&!this.m_Reverse)){this.RangeLimited=false;this.m_Paused=false;}
        }

        private void ClampToRange(){
            if(this.m_Elapsed<this.m_Minimum){this.m_Elapsed=this.m_Minimum;this.StopAtLimit();}
            else if(this.m_Elapsed>this.m_Maximum){this.m_Elapsed=this.m_Maximum;this.StopAtLimit();}
        }
        private void StopAtLimit(){this.RangeLimited=true;this.m_Paused=true;}
    }
}
