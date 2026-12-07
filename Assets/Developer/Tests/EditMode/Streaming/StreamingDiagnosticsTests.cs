using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Omni.Streaming;

namespace Omni.Streaming.Tests{
    /// <summary>診断は生成結果と要求数を変えず、threadと入れ子を対応づける。</summary>
    public sealed class StreamingDiagnosticsTests{
        private sealed class Sink:IStreamingDiagnostics{
            public readonly List<StreamingTraceEvent> Events=new List<StreamingTraceEvent>();
            public void Begin(StreamingPhase phase){}
            public void End(in StreamingTraceEvent sample)=>this.Events.Add(sample);
            public void Record(in StreamingTraceEvent sample)=>this.Events.Add(sample);
        }
        [Test]
        public void NestedScopesKeepHostGenerationThreadAndParent(){
            var sink=new Sink();var context=new StreamingTraceContext(sink){Generation=7,Tick=11,Owner=1};
            using(context.Measure(StreamingPhase.Tick))using(context.Measure(StreamingPhase.Decode,bytes:32)){}
            Assert.AreEqual(2,sink.Events.Count);var inner=sink.Events[0];var outer=sink.Events[1];
            Assert.AreEqual(outer.Start,inner.Parent);Assert.AreEqual(1,inner.Depth);Assert.AreEqual(0,outer.Depth);
            Assert.AreEqual(context.HostId,inner.Host);Assert.AreEqual(7,inner.Generation);Assert.AreEqual(11,inner.Tick);
            Assert.AreEqual(Thread.CurrentThread.ManagedThreadId,inner.Thread);Assert.AreEqual(32,inner.Bytes);
            Assert.GreaterOrEqual(inner.End,inner.Start);Assert.GreaterOrEqual(outer.End,inner.End);
            context.RecordInterval(StreamingPhase.IoQueueWait,outer.Start,outer.End,default,0,default);
            Assert.AreEqual(3,sink.Events.Count);Assert.AreEqual(outer.Start,sink.Events[2].Start);Assert.AreEqual(StreamingPhase.IoQueueWait,sink.Events[2].Phase);
        }
        [TestCase(false)][TestCase(true)]
        public void DiagnosticsDoNotChangeAcquiredContentOrRequestCount(bool enabled){
            var world=new TestWorld(3,100);world.Build();
            var sink=new Sink();
            // 同じ取得元・codecを使うHostへ任意の診断だけを渡す。
            world.Host.Dispose();
            using(var host=new StreamingHost(new StreamingHostConfig{Catalog=world.Catalog,Source=world.Source,Clock=world.Clock,Decoders={world.Decoder},Diagnostics=enabled?new StreamingTraceContext(sink):null})){
                Wanting.Set(host.CreateInterest(),world.Keys);
                for(int i=0;i<20;i++){host.Tick(FrameBudget.Unlimited);world.Clock.AdvanceMilliseconds(100);}
                for(int i=0;i<3;i++){Assert.IsTrue(host.TryAcquire(world.Keys[i],out var lease));using(lease){CollectionAssert.AreEqual(world.Contents[i],((TestPayload)lease.Payload).Bytes);}}
                Assert.AreEqual(0,host.GetStats().DecodeFailures);Assert.AreEqual(3,world.Decoder.DecodedCount);
                Assert.AreEqual(3,host.GetStats().Resident);
                Assert.AreEqual(enabled,sink.Events.Any(e=>e.Phase==StreamingPhase.Decode));
                Assert.AreEqual(1,host.GetStats().RequestsStarted);
            }
        }
    }
}
