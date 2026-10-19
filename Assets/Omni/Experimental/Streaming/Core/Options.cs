using System;

namespace Omni.Streaming{
    /// <summary>
    /// host の値で決める設定。ランタイムの定数にしない: 既定値は <see cref="Default"/> が出し、すべて上書きできる
    /// (プラットフォームごとの既定は、Unity 側がプラットフォームの能力から作って渡す)。
    /// </summary>
    public sealed class StreamingOptions{
        /// <summary>同時に進める取得の数(取得元の希望と小さい方を使う)。</summary>
        public int MaximumInFlightRequests=8;
        /// <summary>取得中のバイト数の上限(0 は無制限)。1件も進んでいないときは、1件が上限を超えても始める。</summary>
        public long MaximumInFlightBytes=64L*1024*1024;
        /// <summary>展開済みの中身の合計バイト数の予算。使われていないものを古い順に追い出す。</summary>
        public long DecodedMemoryBudget=256L*1024*1024;
        /// <summary>隣り合う範囲を1回の取得にまとめる許容の隙間(byte)。0 は隙間なしだけ。まとめるのは範囲取得ができる取得元だけ。</summary>
        public int MaximumCoalesceGap=4096;
        /// <summary>1回にまとめる取得の最大バイト数。</summary>
        public int MaximumCoalescedBytes=4*1024*1024;
        /// <summary>1回の Tick が取得を始めるために見る、優先度の高い候補の数の上限。</summary>
        public int MaximumCandidatesPerTick=512;
        /// <summary>取得の失敗を再試行する回数(最初の1回を除く)。</summary>
        public int MaximumRetries=3;
        public double RetryInitialSeconds=0.5;
        public double RetryMaximumSeconds=30.0;
        /// <summary>カタログが Unavailable のキーを問い合わせ直す間隔。</summary>
        public double UnavailableRecheckSeconds=2.0;
        /// <summary>取得した中身の ID を計算して照合する(I4)。</summary>
        public bool VerifyIntegrity=true;
        /// <summary>関心から外れた取得中の要求を取り消すまでの Tick 数(関心の一瞬の揺れで取り消さないため)。</summary>
        public int CancelGraceTicks=8;
        /// <summary>この Tick 数、関心にも常駐にも無い記録(Absent・Failed・Unavailable・Unknown)を捨てる。</summary>
        public int RecordRetentionTicks=600;

        public static StreamingOptions Default=>new StreamingOptions();

        public StreamingOptions Clone()=>(StreamingOptions)this.MemberwiseClone();

        public void Validate(){
            if(this.MaximumInFlightRequests<1){throw new ArgumentOutOfRangeException(nameof(this.MaximumInFlightRequests));}
            if(this.MaximumInFlightBytes<0){throw new ArgumentOutOfRangeException(nameof(this.MaximumInFlightBytes));}
            if(this.DecodedMemoryBudget<0){throw new ArgumentOutOfRangeException(nameof(this.DecodedMemoryBudget));}
            if(this.MaximumCoalesceGap<0){throw new ArgumentOutOfRangeException(nameof(this.MaximumCoalesceGap));}
            if(this.MaximumCoalescedBytes<1){throw new ArgumentOutOfRangeException(nameof(this.MaximumCoalescedBytes));}
            if(this.MaximumCandidatesPerTick<1){throw new ArgumentOutOfRangeException(nameof(this.MaximumCandidatesPerTick));}
            if(this.MaximumRetries<0){throw new ArgumentOutOfRangeException(nameof(this.MaximumRetries));}
            if(!(this.RetryInitialSeconds>=0)||!(this.RetryMaximumSeconds>=this.RetryInitialSeconds)){throw new ArgumentOutOfRangeException(nameof(this.RetryInitialSeconds));}
            if(!(this.UnavailableRecheckSeconds>=0)){throw new ArgumentOutOfRangeException(nameof(this.UnavailableRecheckSeconds));}
            if(this.CancelGraceTicks<0){throw new ArgumentOutOfRangeException(nameof(this.CancelGraceTicks));}
            if(this.RecordRetentionTicks<1){throw new ArgumentOutOfRangeException(nameof(this.RecordRetentionTicks));}
        }
    }

    /// <summary>host の累計と現在の数(診断・HUD・テスト用)。</summary>
    public struct StreamingStats{
        public long Tick;
        public int Wanted;
        public int Resident;
        public int Pending;
        public int Failed;
        public int Absent;
        public int Unavailable;
        public int InFlightRequests;
        public long InFlightBytes;
        public long DecodedBytes;
        public long RequestsStarted;
        public long RequestsCompleted;
        public long RequestsFailed;
        public long RequestsCanceled;
        public long BytesReceived;
        public long StoreHits;
        public long IntegrityFailures;
        public long DecodeFailures;
        public long Evictions;
        public long Coalesced;
        public long Delivered;
    }
}
