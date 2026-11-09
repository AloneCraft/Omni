using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Omni.Streaming{
    /// <summary>キーごとの状態。利用者は Absent(存在の表で「無い」)と Unavailable(取得手段が無い・まだ答えられない)を区別して扱う。</summary>
    public enum PayloadState{
        /// <summary>まだ誰も要求していない(または、使われなくなって記録を捨てた)。</summary>
        Unknown=0,
        /// <summary>カタログが「このキーの中身は無い」と答えた(取得も再試行もしない)。</summary>
        Absent=1,
        /// <summary>取得・展開の途中、または順番待ち。</summary>
        Pending=2,
        /// <summary>展開済みで、<see cref="StreamingHost.TryAcquire"/> で使える。</summary>
        Resident=3,
        /// <summary>取得または展開に失敗した。取得の失敗は再試行の上限まで自動で再試行する。上限に達したら <see cref="StreamingHost.Invalidate"/> まで止まる。</summary>
        Failed=4,
        /// <summary>カタログが答えられない(読み込めない)。取得手段が無い。一定時間ごとに問い合わせ直す。</summary>
        Unavailable=5,
    }

    /// <summary>コンテナ内の範囲。Container は取得元が解釈する番号(ファイル、URL の配列の番号など)。</summary>
    public readonly struct ByteLocation:IEquatable<ByteLocation>{
        public readonly int Container;
        public readonly long Offset;
        public readonly int Length;

        public ByteLocation(int container,long offset,int length){
            if(offset<0){throw new ArgumentOutOfRangeException(nameof(offset));}
            if(length<0){throw new ArgumentOutOfRangeException(nameof(length));}
            this.Container=container;this.Offset=offset;this.Length=length;
        }

        public long End=>this.Offset+this.Length;
        public bool Equals(ByteLocation other)=>this.Container==other.Container&&this.Offset==other.Offset&&this.Length==other.Length;
        public override bool Equals(object obj)=>obj is ByteLocation other&&this.Equals(other);
        public override int GetHashCode()=>HashCode.Combine(this.Container,this.Offset,this.Length);
        public override string ToString()=>"#"+this.Container+"["+this.Offset+","+this.End+")";
    }

    public readonly struct ByteSourceInfo{
        public readonly string Name;
        /// <summary>範囲だけを取れるか。false の取得元には、範囲の結合をせず、キーごとに1回ずつ要求する(取得元は位置を目印として使う)。</summary>
        public readonly bool SupportsRange;
        /// <summary>取得元が望む同時要求数の上限(host の設定と小さい方を使う)。0 は指定なし。</summary>
        public readonly int PreferredConcurrency;

        public ByteSourceInfo(string name,bool supportsRange,int preferredConcurrency=0){
            this.Name=name;this.SupportsRange=supportsRange;this.PreferredConcurrency=preferredConcurrency;
        }
    }

    /// <summary>
    /// 進行中の1回の取得。完了の通知は <see cref="IsDone"/> のポーリング(host の Tick が見る)。別スレッドや別の仕組みで完了する実装は、
    /// 結果を書いてから IsDone を立てる(他のスレッドから安全に公開する)こと。
    /// </summary>
    public interface IByteRequest{
        bool IsDone{get;}
        bool IsSuccess{get;}
        string Error{get;}
        /// <summary>これまでに受け取ったバイト数(進捗の表示用)。</summary>
        long ReceivedBytes{get;}
        /// <summary>完了(成功)後に1回だけ呼べる。結果のバッファの所有権(参照1つ)が呼び手へ移る。</summary>
        PooledBuffer TakeResult();
        /// <summary>取り消す。まだ完了していなければ以後 <see cref="IsDone"/> が true になる(IsSuccess は false)。完了済みで結果が未回収なら捨てる。</summary>
        void Cancel();
    }

    /// <summary>バイト列の取得元(HTTP、ファイル、メモリ、WebSocket、独自 socket など)。</summary>
    public interface IByteSource{
        ByteSourceInfo Info{get;}
        /// <summary>location の範囲の取得を始める。結果のバッファは pool から借りる。始められないときは例外ではなく、完了済みの失敗を返してもよい。</summary>
        IByteRequest Begin(in ByteLocation location,BufferPool pool);
    }

    /// <summary>
    /// 取得元が、host の関心(いま欲しいキー)の変化を知りたいときに実装する(サーバーが送り込む型の取得元)。
    /// 受け取った中身は <see cref="StreamingHost.DeliverContent"/> で渡す。host の Tick の中から呼ばれる。
    /// </summary>
    public interface IInterestObserver{
        void InterestChanged(IReadOnlyCollection<StreamKey> wanted);
    }

    public enum CatalogLookup{
        /// <summary>entry が有効。</summary>
        Found=0,
        /// <summary>存在の表で「無い」。</summary>
        Absent=1,
        /// <summary>答えに必要な目録をまだ読んでいる。後で問い合わせ直す。</summary>
        Pending=2,
        /// <summary>答えられない(目録を読めなかった)。</summary>
        Unavailable=3,
    }

    public readonly struct CatalogEntry{
        public readonly ContentId Id;
        public readonly ByteLocation Location;
        /// <summary>展開器の種別(<see cref="IPayloadDecoder.Kind"/>)。</summary>
        public readonly ushort Kind;
        public readonly uint Flags;

        public CatalogEntry(ContentId id,ByteLocation location,ushort kind,uint flags=0){
            this.Id=id;this.Location=location;this.Kind=kind;this.Flags=flags;
        }
    }

    /// <summary>キー → 中身の ID・場所・種別・存在を引く。目録を遅延して読む実装は、<see cref="Pump"/> で進める。</summary>
    public interface ICatalog{
        CatalogLookup Lookup(in StreamKey key,out CatalogEntry entry);
        /// <summary>host の Tick ごとに1回。目録の読み込みを進める(何もしない実装でもよい)。</summary>
        void Pump();
    }

    /// <summary>内容 ID でバイト列を保存・取得する(メモリ、ファイルなど)。段を重ねられる(<see cref="TieredStore"/>)。</summary>
    public interface IContentStore{
        /// <summary>あれば true。buffer は呼び手が <see cref="PooledBuffer.Release"/> する(参照が1つ増えている)。</summary>
        bool TryGet(in ContentId id,out PooledBuffer buffer);
        /// <summary>保存する。buffer の参照は呼び手のもので、ストア自身が必要なら Retain する。失敗(容量など)は黙って捨ててよい(キャッシュなので)。</summary>
        void Put(in ContentId id,PooledBuffer buffer);
        bool Contains(in ContentId id);
        /// <summary>消す(壊れた中身の除去など)。無ければ false。取り出し済みのバッファは、持ち主が戻すまで生きる。</summary>
        bool Remove(in ContentId id);
        long UsedBytes{get;}
        /// <summary>
        /// 取り出した中身を host が内容 ID で照合する必要があるか(ディスクなど、書き込み後に壊れうる保存先は true)。
        /// host が検証してから入れたデータだけを持つメモリ上のストアは false。照合に失敗した中身は <see cref="Remove"/> して取り直す。
        /// </summary>
        bool RequiresVerification{get;}
    }

    /// <summary>展開済みの中身。<see cref="IDisposable.Dispose"/> は、host が追い出したとき、かつ利用者の lease が全部戻ったときに1回だけ呼ぶ。</summary>
    public interface IDecodedPayload:IDisposable{
        long ByteSize{get;}
    }

    /// <summary>種別ごとの展開器(バイト列 → 利用できる形)。Decode は host の Tick の中(主 thread、frame の予算内)から呼ばれる。</summary>
    public interface IPayloadDecoder{
        ushort Kind{get;}
        /// <summary>展開後の大きさの見積もり(メモリ予算の判断に使う。厳密でなくてよい)。</summary>
        long EstimateDecodedSize(int encodedLength);
        /// <summary>encoded は展開の間だけ有効(保持しない)。失敗は例外で知らせる(その中身は再試行しても同じ結果なので、host は再試行しない)。</summary>
        IDecodedPayload Decode(ReadOnlyMemory<byte> encoded,in StreamKey key);
    }

    /// <summary>時刻の供給元(テストでは仮想時計に替える)。</summary>
    public interface IClock{
        long Ticks{get;}
        long TicksPerSecond{get;}
    }

    public sealed class SystemClock:IClock{
        public static readonly SystemClock Instance=new SystemClock();
        public long Ticks=>Stopwatch.GetTimestamp();
        public long TicksPerSecond=>Stopwatch.Frequency;
    }

    /// <summary>テスト・再現用の手動の時計。</summary>
    public sealed class ManualClock:IClock{
        public long Ticks{get;private set;}
        public long TicksPerSecond=>1000000;
        public void AdvanceMilliseconds(double milliseconds){this.Ticks+=(long)(milliseconds*1000.0);}
        public void AdvanceSeconds(double seconds){this.Ticks+=(long)(seconds*1000000.0);}
    }

    /// <summary>1回のTickでデコードを追加開始するCPU時間と件数の目安。開始済み1件は中断しない。取得・検証・store・関心処理を含むTick全体の上限ではない。</summary>
    public readonly struct FrameBudget{
        public readonly double CpuMilliseconds;
        public readonly int MaximumDecodes;

        public FrameBudget(double cpuMilliseconds,int maximumDecodes=int.MaxValue){
            this.CpuMilliseconds=cpuMilliseconds;this.MaximumDecodes=maximumDecodes;
        }

        public static FrameBudget Unlimited=>new FrameBudget(double.PositiveInfinity);
    }
}
