using System;
using System.Collections.Generic;

namespace Omni.Editor.Performance{
    /// <summary>
    /// Profilerキャプチャを全体値で見るか、Editor処理を除いたRuntime値で見るかを表します。
    /// </summary>
    internal enum ProfilerCaptureDataScope{
        AllData,
        RuntimeOnly,
    }

    /// <summary>
    /// フレーム時間として集計する対象を表します。
    /// </summary>
    internal enum ProfilerFrameMetric{
        CpuFrameTime,
        GpuFrameTime,
    }

    /// <summary>
    /// 一つのProfilerフレームから取得した、全体値とPlayerLoop限定値を保持します。
    /// </summary>
    internal readonly struct ProfilerFrameTiming{
        /// <summary>
        /// フレームのProfiler上の連番です。
        /// </summary>
        public int FrameIndex{get;}

        /// <summary>
        /// EditorLoopを含むMain ThreadのCPUフレーム時間（ミリ秒）です。
        /// </summary>
        public double AllCpuFrameTimeMs{get;}

        /// <summary>
        /// EditorLoopを含むGPUフレーム時間（ミリ秒）です。
        /// </summary>
        public double AllGpuFrameTimeMs{get;}

        /// <summary>
        /// Main ThreadのPlayerLoopサブツリーから得たCPU時間（ミリ秒）です。
        /// </summary>
        public double RuntimeCpuFrameTimeMs{get;}

        /// <summary>
        /// PlayerLoopが存在するフレームに対応付けたGPU時間（ミリ秒）です。
        /// </summary>
        public double RuntimeGpuFrameTimeMs{get;}

        /// <summary>
        /// このフレームにRuntime限定のPlayerLoopデータが存在するかを示します。
        /// </summary>
        public bool HasRuntimeData{get;}

        /// <summary>
        /// Profilerの一フレーム値を生成します。
        /// </summary>
        /// <param name="frameIndex">Profilerのフレーム番号。</param>
        /// <param name="allCpuFrameTimeMs">全体CPU時間。単位はミリ秒。</param>
        /// <param name="allGpuFrameTimeMs">全体GPU時間。単位はミリ秒。</param>
        /// <param name="runtimeCpuFrameTimeMs">PlayerLoop限定CPU時間。単位はミリ秒。</param>
        /// <param name="runtimeGpuFrameTimeMs">PlayerLoop限定GPU時間。単位はミリ秒。</param>
        /// <param name="hasRuntimeData">PlayerLoopが検出された場合はtrue。</param>
        public ProfilerFrameTiming(
        int frameIndex,
        double allCpuFrameTimeMs,
        double allGpuFrameTimeMs,
        double runtimeCpuFrameTimeMs,
        double runtimeGpuFrameTimeMs,
        bool hasRuntimeData){
            this.FrameIndex=frameIndex;
            this.AllCpuFrameTimeMs=allCpuFrameTimeMs;
            this.AllGpuFrameTimeMs=allGpuFrameTimeMs;
            this.RuntimeCpuFrameTimeMs=runtimeCpuFrameTimeMs;
            this.RuntimeGpuFrameTimeMs=runtimeGpuFrameTimeMs;
            this.HasRuntimeData=hasRuntimeData;
        }
    }

    /// <summary>
    /// フレーム時間の統計値です。値がない場合はHasDataがfalseになります。
    /// </summary>
    internal readonly struct ProfilerTimingStatistics{
        /// <summary>
        /// 有効な時間サンプルが存在するかを示します。
        /// </summary>
        public bool HasData{get;}

        /// <summary>
        /// 集計へ採用したサンプル数です。
        /// </summary>
        public int SampleCount{get;}

        /// <summary>
        /// 最小時間。単位はミリ秒です。
        /// </summary>
        public double MinimumMs{get;}

        /// <summary>
        /// 平均時間。単位はミリ秒です。
        /// </summary>
        public double MeanMs{get;}

        /// <summary>
        /// 中央値。単位はミリ秒です。
        /// </summary>
        public double MedianMs{get;}

        /// <summary>
        /// nearest-rank法で求めたP95。単位はミリ秒です。
        /// </summary>
        public double P95Ms{get;}

        /// <summary>
        /// nearest-rank法で求めたP99。単位はミリ秒です。
        /// </summary>
        public double P99Ms{get;}

        /// <summary>
        /// 最大時間。単位はミリ秒です。
        /// </summary>
        public double MaximumMs{get;}

        /// <summary>
        /// 統計値を生成します。
        /// </summary>
        internal ProfilerTimingStatistics(
        bool hasData,
        int sampleCount,
        double minimumMs,
        double meanMs,
        double medianMs,
        double p95Ms,
        double p99Ms,
        double maximumMs){
            this.HasData=hasData;
            this.SampleCount=sampleCount;
            this.MinimumMs=minimumMs;
            this.MeanMs=meanMs;
            this.MedianMs=medianMs;
            this.P95Ms=p95Ms;
            this.P99Ms=p99Ms;
            this.MaximumMs=maximumMs;
        }
    }

    /// <summary>
    /// 同名Profilerマーカーのinclusive時間を集約した一行です。
    /// </summary>
    internal sealed class ProfilerMarkerStatistics{
        /// <summary>
        /// Profilerに記録されたマーカー名です。
        /// </summary>
        public string Name{get;}

        /// <summary>
        /// 同名マーカーが出現した回数です。
        /// </summary>
        public int SampleCount{get;}

        /// <summary>
        /// inclusive時間の合計。単位はミリ秒です。
        /// </summary>
        public double TotalTimeMs{get;}

        /// <summary>
        /// 一回当たりの平均inclusive時間。単位はミリ秒です。
        /// </summary>
        public double MeanTimeMs{get;}

        /// <summary>一回当たりの中央値（P50）。単位はミリ秒です。</summary>
        public double MedianTimeMs{get;}

        /// <summary>一回当たりのnearest-rank P95。単位はミリ秒です。</summary>
        public double P95TimeMs{get;}

        /// <summary>一回当たりのnearest-rank P99。単位はミリ秒です。</summary>
        public double P99TimeMs{get;}

        /// <summary>
        /// 一回当たりの最大inclusive時間。単位はミリ秒です。
        /// </summary>
        public double MaximumTimeMs{get;}

        /// <summary>
        /// マーカー集計値を生成します。
        /// </summary>
        internal ProfilerMarkerStatistics(
        string name,
        int sampleCount,
        double totalTimeMs,
        double meanTimeMs,
        double medianTimeMs,
        double p95TimeMs,
        double p99TimeMs,
        double maximumTimeMs){
            this.Name=name;
            this.SampleCount=sampleCount;
            this.TotalTimeMs=totalTimeMs;
            this.MeanTimeMs=meanTimeMs;
            this.MedianTimeMs=medianTimeMs;
            this.P95TimeMs=p95TimeMs;
            this.P99TimeMs=p99TimeMs;
            this.MaximumTimeMs=maximumTimeMs;
        }
    }

    /// <summary>
    /// 全データとRuntime限定データを同時に保持する、Profilerマーカーのストリーミング集計器です。
    /// </summary>
    internal sealed class ProfilerMarkerAggregator{
        private readonly Dictionary<string,MutableMarkerStatistics>m_AllMarkers=
        new Dictionary<string,MutableMarkerStatistics>(StringComparer.Ordinal);
        private readonly Dictionary<string,MutableMarkerStatistics>m_RuntimeMarkers=
        new Dictionary<string,MutableMarkerStatistics>(StringComparer.Ordinal);

        /// <summary>
        /// 一つのProfilerサンプルを追加します。Runtimeサンプルは全体値とRuntime値の双方へ入ります。
        /// </summary>
        /// <param name="markerName">Profilerマーカー名。空文字は無視します。</param>
        /// <param name="inclusiveTimeMs">inclusive時間。単位はミリ秒。負値・非有限値は無視します。</param>
        /// <param name="isRuntimeData">PlayerLoopまたは非Editorワーカースレッドのデータならtrue。</param>
        public void Add(string markerName,double inclusiveTimeMs,bool isRuntimeData){
            if(string.IsNullOrEmpty(markerName)||!ProfilerCaptureStatistics.IsValidTiming(inclusiveTimeMs)){
                return;
            }

            Add(this.m_AllMarkers,markerName,inclusiveTimeMs);
            if(isRuntimeData){
                Add(this.m_RuntimeMarkers,markerName,inclusiveTimeMs);
            }
        }

        /// <summary>
        /// 指定スコープのマーカーをinclusive時間降順、同値なら名前順で返します。
        /// </summary>
        /// <param name="scope">全体またはRuntime限定の集計範囲。</param>
        /// <param name="maximumCount">0以下なら全件、それ以外は上位件数。</param>
        public IReadOnlyList<ProfilerMarkerStatistics>Build(
        ProfilerCaptureDataScope scope,
        int maximumCount){
            Dictionary<string,MutableMarkerStatistics>source;
            if(scope==ProfilerCaptureDataScope.AllData){
                source=this.m_AllMarkers;
            }else{
                source=this.m_RuntimeMarkers;
            }
            var statistics=new List<ProfilerMarkerStatistics>(source.Count);
            foreach(KeyValuePair<string,MutableMarkerStatistics>pair in source){
                MutableMarkerStatistics value=pair.Value;
                ProfilerTimingStatistics distribution=value.Summarize();
                statistics.Add(new ProfilerMarkerStatistics(
                pair.Key,
                value.SampleCount,
                value.TotalTimeMs,
                value.TotalTimeMs/value.SampleCount,
                distribution.MedianMs,
                distribution.P95Ms,
                distribution.P99Ms,
                value.MaximumTimeMs));
            }

            statistics.Sort(CompareMarkerStatistics);
            if(maximumCount>0&&statistics.Count>maximumCount){
                statistics.RemoveRange(maximumCount,statistics.Count-maximumCount);
            }

            return statistics;
        }

        private static void Add(
        Dictionary<string,MutableMarkerStatistics>destination,
        string markerName,
        double inclusiveTimeMs){
            if(!destination.TryGetValue(markerName,out MutableMarkerStatistics statistics)){
                statistics=new MutableMarkerStatistics();
                destination.Add(markerName,statistics);
            }

            statistics.Add(inclusiveTimeMs);
        }

        private static int CompareMarkerStatistics(
        ProfilerMarkerStatistics left,
        ProfilerMarkerStatistics right){
            int timeComparison=right.TotalTimeMs.CompareTo(left.TotalTimeMs);
            if(timeComparison!=0){
                return timeComparison;
            }
            return string.CompareOrdinal(left.Name,right.Name);
        }

        private sealed class MutableMarkerStatistics{
            private readonly List<double>m_Values=new List<double>();

            public int SampleCount{get;private set;}
            public double TotalTimeMs{get;private set;}
            public double MaximumTimeMs{get;private set;}

            public void Add(double inclusiveTimeMs){
                this.SampleCount++;
                this.TotalTimeMs+=inclusiveTimeMs;
                this.m_Values.Add(inclusiveTimeMs);
                if(inclusiveTimeMs>this.MaximumTimeMs){
                    this.MaximumTimeMs=inclusiveTimeMs;
                }
            }

            public ProfilerTimingStatistics Summarize(){
                return ProfilerCaptureStatistics.SummarizeValues(this.m_Values);
            }
        }
    }

    /// <summary>
    /// Unity APIへ依存しないProfiler時間の集計規則です。
    /// </summary>
    internal static class ProfilerCaptureStatistics{
        /// <summary>
        /// フレーム一覧から、全体またはRuntime限定のCPU/GPU時間統計を作ります。
        /// </summary>
        /// <param name="frames">Profilerから抽出済みのフレーム一覧。</param>
        /// <param name="scope">全体またはRuntime限定の集計範囲。</param>
        /// <param name="metric">CPUまたはGPUの時間種別。</param>
        public static ProfilerTimingStatistics SummarizeFrames(
        IReadOnlyList<ProfilerFrameTiming>frames,
        ProfilerCaptureDataScope scope,
        ProfilerFrameMetric metric){
            if(frames==null||frames.Count==0){
                return Empty();
            }

            var values=new List<double>(frames.Count);
            for(int index=0;index<frames.Count;index++){
                ProfilerFrameTiming frame=frames[index];
                if(!TryGetFrameMetric(frame,scope,metric,out double value)||!IsValidFrameMetric(value,metric)){
                    continue;
                }

                values.Add(value);
            }

            return SummarizeValues(values);
        }

        /// <summary>
        /// 有効な時間値をソートし、中央値とnearest-rank P95/P99を求めます。
        /// </summary>
        internal static ProfilerTimingStatistics SummarizeValues(IReadOnlyList<double>values){
            if(values==null||values.Count==0){
                return Empty();
            }

            var sorted=new List<double>(values.Count);
            for(int index=0;index<values.Count;index++){
                if(IsValidTiming(values[index])){
                    sorted.Add(values[index]);
                }
            }

            if(sorted.Count==0){
                return Empty();
            }

            sorted.Sort();
            double total=0.0;
            for(int index=0;index<sorted.Count;index++){
                total+=sorted[index];
            }

            int middle=sorted.Count/2;
            double median;
            if(sorted.Count%2==0){
                median=(sorted[middle-1]+sorted[middle])*0.5;
            }else{
                median=sorted[middle];
            }
            return new ProfilerTimingStatistics(
            true,
            sorted.Count,
            sorted[0],
            total/sorted.Count,
            median,
            GetNearestRank(sorted,0.95),
            GetNearestRank(sorted,0.99),
            sorted[sorted.Count-1]);
        }

        /// <summary>
        /// Profilerから返る時間値として採用可能かを判定します。
        /// </summary>
        internal static bool IsValidTiming(double value){
            return value>=0.0&&!double.IsNaN(value)&&!double.IsInfinity(value);
        }

        /// <summary>
        /// CPU/GPU種別ごとの有効なフレーム時間を判定します。GPUの0msは未取得値として除外します。
        /// </summary>
        private static bool IsValidFrameMetric(double value,ProfilerFrameMetric metric){
            if(metric==ProfilerFrameMetric.GpuFrameTime){
                return value>0.0&&!double.IsNaN(value)&&!double.IsInfinity(value);
            }

            return IsValidTiming(value);
        }

        private static bool TryGetFrameMetric(
        ProfilerFrameTiming frame,
        ProfilerCaptureDataScope scope,
        ProfilerFrameMetric metric,
        out double value){
            if(scope==ProfilerCaptureDataScope.RuntimeOnly&&!frame.HasRuntimeData){
                value=double.NaN;
                return false;
            }

            if(scope==ProfilerCaptureDataScope.AllData){
                if(metric==ProfilerFrameMetric.CpuFrameTime){
                    value=frame.AllCpuFrameTimeMs;
                }else{
                    value=frame.AllGpuFrameTimeMs;
                }
                return true;
            }

            if(metric==ProfilerFrameMetric.CpuFrameTime){
                value=frame.RuntimeCpuFrameTimeMs;
            }else{
                value=frame.RuntimeGpuFrameTimeMs;
            }
            return true;
        }

        private static double GetNearestRank(IReadOnlyList<double>sorted,double percentile){
            int index=(int)Math.Ceiling(percentile*sorted.Count)-1;
            if(index<0){
                index=0;
            }
            else if(index>=sorted.Count){
                index=sorted.Count-1;
            }

            return sorted[index];
        }

        private static ProfilerTimingStatistics Empty(){
            return new ProfilerTimingStatistics(false,0,0.0,0.0,0.0,0.0,0.0,0.0);
        }
    }
}
