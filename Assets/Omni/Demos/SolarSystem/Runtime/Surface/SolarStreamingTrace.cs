using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Omni.Streaming;
using Omni.SolarSystem.Ephemeris;
using Unity.Profiling;

namespace Omni.SolarSystem.Surface{
    /// <summary>任意の診断runだけで有効。Tick中は固定配列へ記録し、終了後にCSVへ出力する。</summary>
    public sealed class SolarStreamingTrace:IStreamingDiagnostics{
        private static SolarStreamingTrace current;
        private readonly StreamingTraceEvent[] events=new StreamingTraceEvent[131072];
        private readonly Dictionary<long,SolarBody> bodies=new Dictionary<long,SolarBody>();
        private readonly ProfilerMarker[] markers;
        private readonly object gate=new object();
        private int count,active;private long dropped;
        private SolarStreamingTrace(){
            this.markers=new ProfilerMarker[Enum.GetValues(typeof(StreamingPhase)).Length];
            for(int i=0;i<this.markers.Length;i++)this.markers[i]=new ProfilerMarker("Omni.Streaming.Host."+((StreamingPhase)i));
        }
        public static void Start(){Volatile.Write(ref current,new SolarStreamingTrace());}
        public static StreamingTraceContext Create(SolarBody body){
            var session=Volatile.Read(ref current);if(session==null)return null;
            var context=new StreamingTraceContext(session);lock(session.gate)session.bodies.Add(context.HostId,body);return context;
        }
        public void Begin(StreamingPhase phase){Interlocked.Increment(ref this.active);this.markers[(int)phase].Begin();}
        public void End(in StreamingTraceEvent sample){
            this.markers[(int)sample.Phase].End();Interlocked.Decrement(ref this.active);
            this.Record(in sample);
        }
        public void Record(in StreamingTraceEvent sample){lock(this.gate){if(this.count<this.events.Length)this.events[this.count++]=sample;else this.dropped++;}}
        /// <summary>所有runの後始末で呼ぶ。workerの遅延完了は閉じたsessionへだけ届く。</summary>
        public static void Save(string directory){
            var session=Interlocked.Exchange(ref current,null);if(session==null)return;
            lock(session.gate){
                using var writer=new StreamWriter(Path.Combine(directory,"streaming-trace.csv"),false,new System.Text.UTF8Encoding(false));
                writer.WriteLine("host,generation,tick,body,owner,thread,phase,depth,parentTicks,startTicks,endTicks,milliseconds,bytes,key,content,container,offset");
                for(int i=0;i<session.count;i++){
                    var e=session.events[i];session.bodies.TryGetValue(e.Host,out var body);
                    writer.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11:R},{12},\"{13}\",{14},{15},{16}",e.Host,e.Generation,e.Tick,body,e.Owner,e.Thread,e.Phase,e.Depth,e.Parent,e.Start,e.End,(e.End-e.Start)*1000.0/Stopwatch.Frequency,e.Bytes,e.Key,e.Content,e.Container,e.Offset));
                }
                File.WriteAllText(Path.Combine(directory,"streaming-trace-status.json"),"{\"events\":"+session.count+",\"dropped\":"+session.dropped+",\"capacity\":"+session.events.Length+",\"stopwatchFrequency\":"+Stopwatch.Frequency+",\"complete\":"+(session.dropped==0&&session.active==0?"true":"false")+"}");
            }
        }
    }
}
