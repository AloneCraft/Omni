using System;

namespace Omni.Sequencer.Path{
    /// <summary>再生位置が終わりに着いたときの扱い。</summary>
    public enum LogicalTimelineWrap{
        /// <summary>終わりで止まる。</summary>
        Hold,
        /// <summary>終わりから最初へ戻る。</summary>
        Loop,
    }

    /// <summary>
    /// Timeline の再生位置(double 秒)。Unity に依存しない。時刻を進める唯一の所有者で、
    /// デモの監督クラスは「どの時刻を評価するか」をここから受け取る。
    /// 進める量は実時間×速さで、ゲートがあれば許可された秒数までに制限する(経路のある移動の「粗くても進む」)。
    /// フレーム時間に依存する積み上げを持たないので、同じ時刻へ通しで着いても Seek で飛んでも同じ時刻になる。
    /// </summary>
    public sealed class LogicalTimelineClock{
        private double m_Speed=1;

        public LogicalTimelineClock(double duration,LogicalTimelineWrap wrap=LogicalTimelineWrap.Hold){
            if(!double.IsFinite(duration)||duration<=0)throw new ArgumentOutOfRangeException(nameof(duration));
            this.Duration=duration;this.Wrap=wrap;
        }

        public double Duration{get;}
        public LogicalTimelineWrap Wrap{get;}
        /// <summary>再生位置(秒)。0 以上 <see cref="Duration"/> 以下。</summary>
        public double Seconds{get;private set;}
        public bool Playing{get;set;}=true;
        /// <summary>実時間1秒あたりに進める再生位置の秒数。0 以上。</summary>
        public double Speed{
            get=>this.m_Speed;
            set{if(!double.IsFinite(value)||value<0)throw new ArgumentOutOfRangeException(nameof(value));this.m_Speed=value;}
        }
        /// <summary>終わりで止まる時計が終わりに着いた。</summary>
        public bool Finished=>this.Wrap==LogicalTimelineWrap.Hold&&this.Seconds>=this.Duration;
        /// <summary>ゲートが返した失敗の理由。値がある間は進めない(有限に終える)。</summary>
        public string Failure{get;private set;}
        /// <summary>最初へ戻った回数。</summary>
        public int Loops{get;private set;}

        /// <summary>
        /// 実時間 <paramref name="realSeconds"/> 分を進め、実際に進んだ再生位置の秒数を返す。
        /// <paramref name="gate"/> があれば、要求した秒数のうち許可された分だけ進める。止まっている・失敗済み・終わりでは 0。
        /// </summary>
        public double Advance(double realSeconds,ILogicalPathGate gate=null,ILogicalPath path=null){
            if(!double.IsFinite(realSeconds)||realSeconds<0)throw new ArgumentOutOfRangeException(nameof(realSeconds));
            if(!this.Playing||this.Failure!=null||this.Finished)return 0;
            double requested=realSeconds*this.m_Speed;
            if(this.Wrap==LogicalTimelineWrap.Hold)requested=Math.Min(requested,this.Duration-this.Seconds);
            if(requested<=0)return 0;
            double step=requested;
            if(gate!=null){
                var permit=gate.Request(path,this.Seconds,requested);
                if(permit.Failure!=null){this.Failure=permit.Failure;return 0;}
                step=Math.Min(permit.AllowedSeconds,requested);
            }
            double next=this.Seconds+step;
            if(this.Wrap==LogicalTimelineWrap.Hold){this.Seconds=Math.Min(next,this.Duration);}
            else{
                while(next>=this.Duration){next-=this.Duration;this.Loops++;}
                this.Seconds=next;
            }
            return step;
        }

        /// <summary>再生位置を移す。終わりで止まる時計は範囲へ収め、戻る時計は周期で折り返す。失敗は解除しない。</summary>
        public void Seek(double seconds){
            if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            if(this.Wrap==LogicalTimelineWrap.Hold){this.Seconds=Math.Clamp(seconds,0,this.Duration);return;}
            double wrapped=seconds%this.Duration;
            this.Seconds=wrapped<0?wrapped+this.Duration:wrapped;
        }

        /// <summary>外から止める(操作による中断など)。最初の理由を残す。</summary>
        public void Abort(string reason){if(this.Failure==null)this.Failure=string.IsNullOrEmpty(reason)?"aborted":reason;}
    }

    /// <summary>Timeline のミキサーが受け手へ渡す、ある時刻の有効なクリップ。</summary>
    public readonly struct LogicalTimelineSample{
        /// <summary>クリップの識別子(受け手が評価を選ぶ鍵)。</summary>
        public readonly string ClipId;
        /// <summary>Timeline の先頭からの秒。</summary>
        public readonly double SequenceSeconds;
        /// <summary>クリップの先頭からの秒。</summary>
        public readonly double ClipSeconds;
        public readonly double ClipDuration;
        public readonly float Weight;
        public LogicalTimelineSample(string clipId,double sequenceSeconds,double clipSeconds,double clipDuration,float weight){
            this.ClipId=clipId;this.SequenceSeconds=sequenceSeconds;this.ClipSeconds=clipSeconds;this.ClipDuration=clipDuration;this.Weight=weight;
        }
    }

    /// <summary>
    /// Timeline の評価の受け手。ミキサーは書き込み先を直接書かず、ここへ時刻を渡すだけにする。
    /// 書くのは受け手(各デモの監督クラス)で、今の書き手を変えない。
    /// </summary>
    public interface ILogicalTimelineSink{
        /// <summary>有効なクリップの時刻を受け取る。</summary>
        void Present(in LogicalTimelineSample sample);
        /// <summary>有効なクリップが無い時刻(クリップの間や範囲外)。</summary>
        void PresentNone(double sequenceSeconds);
    }
}
