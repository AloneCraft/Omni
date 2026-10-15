using System;

namespace Omni.Asteria{
    /// <summary>
    /// 語りの時計と、いま流す台詞の状態（Unity にも音声にも依存しない純粋な部分）。時計は秒で、Advance で進め、Seek で飛ぶ。
    /// 台詞が変わったとき（始まった、シークで別の台詞になった、終わった）は <see cref="LineChanged"/> が立つので、呼び出し側が音声を切り替える。
    /// シークでは、時刻が台詞の途中ならその台詞を途中（Offset 秒）から流す。逆向きのシークでも同じ台詞を二重に始めない（時計が台詞の中にいる間は同じ台詞）。
    /// </summary>
    public sealed class AsteriaNarrationTimeline{
        private readonly AsteriaVoiceManifest manifest;

        public AsteriaNarrationTimeline(AsteriaVoiceManifest manifest){
            this.manifest=manifest??throw new ArgumentNullException(nameof(manifest));
        }

        /// <summary>時計（物語の開始からの秒）。</summary>
        public double Time{get;private set;}
        /// <summary>いま流す台詞（無ければ null）。</summary>
        public AsteriaVoiceLine Current{get;private set;}
        /// <summary>直近の Advance・Seek で、いま流す台詞が変わったか。</summary>
        public bool LineChanged{get;private set;}
        /// <summary>いまの台詞の頭から数えた時計の位置（秒。台詞が無ければ 0）。</summary>
        public double Offset=>this.Current==null?0:this.Time-this.Current.Start;
        /// <summary>最後の台詞が終わったあとか。</summary>
        public bool Finished=>this.Time>=this.manifest.Duration;

        /// <summary>時計を dt 秒進める（0 以下・非有限は何もしない）。</summary>
        public void Advance(double dt){
            if(!(dt>0)||!double.IsFinite(dt)){this.LineChanged=false;return;}
            this.Set(this.Time+dt);
        }

        /// <summary>時計を time 秒へ飛ばす（負は 0）。</summary>
        public void Seek(double time){
            if(!double.IsFinite(time)){throw new ArgumentOutOfRangeException(nameof(time));}
            this.Set(Math.Max(0,time));
        }

        private void Set(double time){
            this.Time=time;
            AsteriaVoiceLine next=this.manifest.ActiveAt(time);
            this.LineChanged=!ReferenceEquals(next,this.Current);
            this.Current=next;
        }
    }
}
