using System;
using Omni.Streaming;

namespace Omni.StreamingInspector{
    public readonly struct Rgba:IEquatable<Rgba>{
        public readonly byte R,G,B,A;
        public Rgba(byte r,byte g,byte b,byte a=255){this.R=r;this.G=g;this.B=b;this.A=a;}
        public bool Equals(Rgba other)=>this.R==other.R&&this.G==other.G&&this.B==other.B&&this.A==other.A;
        public override bool Equals(object obj)=>obj is Rgba other&&this.Equals(other);
        public override int GetHashCode()=>(this.R<<24)|(this.G<<16)|(this.B<<8)|this.A;
        public override string ToString()=>"#"+this.R.ToString("X2")+this.G.ToString("X2")+this.B.ToString("X2");
    }

    /// <summary>キーの状態 → 試験台の格子の色。キーごとに 1 画素なので、状態は色だけで判別できること(隣り合う状態の色は離す)。</summary>
    public static class StateColors{
        public static readonly Rgba Unknown=new Rgba(58,58,66);
        public static readonly Rgba Absent=new Rgba(14,14,20);
        /// <summary>取得は始まっていない(順番待ち・目録の答え待ち)。</summary>
        public static readonly Rgba PendingQueued=new Rgba(236,176,40);
        public static readonly Rgba PendingInFlight=new Rgba(56,150,255);
        public static readonly Rgba PendingDecoding=new Rgba(168,112,255);
        public static readonly Rgba ResidentWanted=new Rgba(70,224,110);
        /// <summary>常駐しているが、いまは誰にも欲しがられていない(キャッシュとして残っている)。</summary>
        public static readonly Rgba ResidentCached=new Rgba(30,110,56);
        public static readonly Rgba Failed=new Rgba(230,56,56);
        public static readonly Rgba Unavailable=new Rgba(224,64,208);

        public static Rgba For(in KeyInfo info){
            switch(info.State){
                case PayloadState.Absent:return Absent;
                case PayloadState.Pending:
                    if(info.InFlight){return PendingInFlight;}
                    return info.Decoding?PendingDecoding:PendingQueued;
                case PayloadState.Resident:return info.Wanted?ResidentWanted:ResidentCached;
                case PayloadState.Failed:return Failed;
                case PayloadState.Unavailable:return Unavailable;
                default:return Unknown;
            }
        }

        public static string Describe(PayloadState state){
            switch(state){
                case PayloadState.Absent:return "Absent (the catalog says there is none)";
                case PayloadState.Pending:return "Pending (queued, in flight or decoding)";
                case PayloadState.Resident:return "Resident (ready to use)";
                case PayloadState.Failed:return "Failed (retries used up; Invalidate to retry)";
                case PayloadState.Unavailable:return "Unavailable (no way to fetch / catalog unreadable)";
                default:return "Unknown (nobody asked, or the record was dropped)";
            }
        }
    }
}
