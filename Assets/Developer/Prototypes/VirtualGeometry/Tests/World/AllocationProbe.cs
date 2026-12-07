using System;
using Unity.Profiling;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 主スレッドの GC.Alloc の回数を数える。Unity の Mono では GC.GetAllocatedBytesForCurrentThread が常に 0 を返し、
    /// 「割り当て 0」を確かめたことにならないので、Unity 自身の GC.Alloc 計測器を使う。
    /// 数える前に、実際の確保を 1 回検出できることを確かめる(無効な計測器の 0 を合格にしない)。
    /// </summary>
    internal static class AllocationProbe{
        private static byte[] controlSink;
        /// <summary>計測を始める。<see cref="Count"/> を読む前に Stop する。</summary>
        internal static ProfilerRecorder Start(){
            var recorder=new ProfilerRecorder(ProfilerCategory.Memory,"GC.Alloc",1,
                ProfilerRecorderOptions.WrapAroundWhenCapacityReached|ProfilerRecorderOptions.SumAllSamplesInFrame|ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            if(!recorder.Valid){recorder.Dispose();throw new InvalidOperationException("GC.Alloc recorder is unavailable.");}
            recorder.Start();controlSink=new byte[1024];recorder.Stop();
            if(Count(recorder)<=0){recorder.Dispose();throw new InvalidOperationException("GC.Alloc recorder did not detect the positive-control allocation.");}
            controlSink=null;recorder.Reset();recorder.Start();return recorder;
        }
        /// <summary>サンプルの Count を確保の回数として読む(Value はバイト数とは限らない)。</summary>
        internal static long Count(ProfilerRecorder recorder)=>recorder.Count==0?0:recorder.GetSample(0).Count;
    }
}
