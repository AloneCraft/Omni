using System;
using System.Diagnostics;
using Unity.Collections;
using Unity.Jobs;

namespace PcgWfc.Pcg{
    /// <summary>
    /// グラフを 1 区画ずつ流す生成器。途中で止めて、次の Step で続けられる(部品 1 つが単位)。
    /// 入れ物は生成器が持ち、区画を変えても使い回す(2 回目以降は確保しない)。使い終わったら Dispose する。
    /// </summary>
    public sealed class PcgGenerator:IDisposable{
        private readonly PcgGraph graph;
        private readonly PcgExecutionMode mode;
        private PcgBuffers buffers;
        private PcgContext context;
        private JobHandle running;
        private bool hasRunning;
        private int next;

        public PcgStatus Status{get;private set;}=PcgStatus.Idle;
        public string FailureReason{get;private set;}
        public PcgContext Context=>context;

        public PcgGenerator(PcgGraph graph,PcgExecutionMode mode,int initialCapacity=1024){
            this.graph=graph??throw new ArgumentNullException(nameof(graph));
            this.mode=mode;
            buffers=new PcgBuffers{
                Points=new PointSet(initialCapacity,Allocator.Persistent),
                Instances=new NativeList<PcgInstance>(initialCapacity,Allocator.Persistent),
                Failures=new NativeReference<int>(Allocator.Persistent),
            };
        }

        /// <summary>区画の生成を始める(前の区画の結果は捨てる)。流している Job があれば、終わるのを待つ。</summary>
        public void Begin(in GenerationKey key,in RegionId region,in RegionBounds bounds){
            CompleteRunning();
            context=new PcgContext{Key=key,Region=region,Bounds=bounds};
            buffers.Points.Clear();buffers.Instances.Clear();buffers.Failures.Value=0;
            next=0;FailureReason=null;Status=PcgStatus.Pending;
        }

        /// <summary>
        /// 予算(ミリ秒)の中で、部品を順に流す。予算を使い切ったら Pending のまま戻り、次の呼び出しで続く。
        /// 部品 1 つは途中で止めないので、1 つの部品が予算を超えることはある。予算が 0 でも、1 回の呼び出しで最低 1 つの部品は進める。
        /// </summary>
        public PcgStatus Step(double budgetMilliseconds=double.PositiveInfinity){
            if(Status!=PcgStatus.Pending){return Status;}
            long started=Stopwatch.GetTimestamp();
            bool advanced=false;
            while(Status==PcgStatus.Pending){
                if(hasRunning){
                    if(!running.IsCompleted){return Status;}
                    running.Complete();hasRunning=false;
                    if(!Finish(graph.Nodes[next])){return Status;}
                    next++;advanced=true;
                }
                if(next>=graph.Nodes.Count){Status=PcgStatus.Ready;break;}
                if(advanced&&Elapsed(started)>=budgetMilliseconds){break;}
                PcgNode node=graph.Nodes[next];
                buffers.Failures.Value=0;
                bool inline=mode==PcgExecutionMode.Inline;
                JobHandle handle;
                try{handle=node.Schedule(in context,buffers,inline);}
                catch(Exception error){Fail(node+": "+error.Message);break;}
                if(inline){
                    if(!Finish(node)){break;}
                    next++;advanced=true;
                }else{
                    running=handle;hasRunning=true;
                    JobHandle.ScheduleBatchedJobs();
                }
            }
            return Status;
        }

        /// <summary>作った置いた記録(Ready のときだけ有効。次の Begin まで)。</summary>
        public NativeArray<PcgInstance>.ReadOnly Instances{
            get{
                if(Status!=PcgStatus.Ready){throw new InvalidOperationException("生成が終わっていません: "+Status);}
                return buffers.Instances.AsArray().AsReadOnly();
            }
        }

        /// <summary>途中の点(調べる表示とテスト用。Ready のときだけ)。</summary>
        public PointSet Points{
            get{
                if(Status!=PcgStatus.Ready){throw new InvalidOperationException("生成が終わっていません: "+Status);}
                return buffers.Points;
            }
        }

        private bool Finish(PcgNode node){
            if(buffers.Failures.Value!=0){Fail(node.FailureReason+"(件数 "+buffers.Failures.Value+")");return false;}
            return true;
        }

        private void Fail(string reason){Status=PcgStatus.Failed;FailureReason=reason;}

        private void CompleteRunning(){
            if(hasRunning){running.Complete();hasRunning=false;}
        }

        private static double Elapsed(long started)=>(Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency;

        public void Dispose(){
            CompleteRunning();
            buffers.Points.Dispose();
            if(buffers.Instances.IsCreated){buffers.Instances.Dispose();}
            if(buffers.Failures.IsCreated){buffers.Failures.Dispose();}
            Status=PcgStatus.Idle;
        }
    }

    /// <summary>一番簡単な使い方: 区画も段も使わず、範囲を 1 回で埋める。</summary>
    public static class PcgSimple{
        /// <summary>この使い方で使う区画の配置の番号(どの配置の型とも重ならない)。</summary>
        public const int SpaceId=-1;
        /// <summary>範囲 [min, max) を 1 つの区画として、すべての段の点で埋めた置いた記録を返す。失敗したら例外。</summary>
        public static PcgInstance[] Generate(PcgGraph graph,Unity.Mathematics.double3 min,Unity.Mathematics.double3 max,ulong seed,uint version=1){
            using var generator=new PcgGenerator(graph,PcgExecutionMode.Inline);
            generator.Begin(new GenerationKey(version,seed),new RegionId(SpaceId,PcgContext.AllLevels,0,0,0),new RegionBounds(min,max));
            if(generator.Step()!=PcgStatus.Ready){throw new InvalidOperationException("生成に失敗しました: "+generator.FailureReason);}
            return generator.Instances.ToArray();
        }
    }
}
