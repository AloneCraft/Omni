#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Localization;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace Omni.Editor.Performance{
    /// <summary>
    /// Unity Profilerの.dataを読み込み、全体値とRuntime限定値をJSON/CSVへ分けて出力します。
    /// </summary>
    /// <remarks>
    /// キャプチャ自体へ書き込むことはありません。ただしProfilerDriver.LoadProfileは現在のEditor内
    /// Profilerセッションを置換するため、通常は同じUnityバージョンのbatchmodeプロセスで実行します。
    /// </remarks>
    public static class OmniProfilerCaptureExporter{
        private const string CaptureArgument="-omni-profiler-capture";
        private const string OutputArgument="-omni-profiler-output";
        private const int MaximumThreadCount=512;
        private const int MaximumFrameCount=1_000_000;
        private const int JsonTopMarkerCount=50;
        private static string RuntimeOnlyDefinition=>OmniL10n.Tr(
            "On the Main Thread, only the PlayerLoop subtree; on other threads, inclusive totals " +
            "excluding Editor-related threads.");
        private static string RuntimeGpuFrameTimeDefinition=>OmniL10n.Tr(
            "For frames where PlayerLoop was detected, records the selected Main Thread's total GPU " +
            "frame time. Only positive finite values are tallied as valid measurements; 0ms, negative " +
            "values, and non-finite values are excluded as not captured.");

        /// <summary>
        /// メニューから.dataを選び、プロジェクトのTemp/OmniPerformanceへ集計結果を出力します。
        /// </summary>
        private static void ExportFromMenu(){
            string capturePath=EditorUtility.OpenFilePanel(
                OmniL10n.Tr("Select a Unity Profiler Capture"),
                Application.dataPath,
                "data");
            if(string.IsNullOrEmpty(capturePath)){
                return;
            }

            try{
                string summaryPath=ExportCapture(capturePath,null);
                Debug.Log($"[Omni] Profiler capture exported: {summaryPath}");
            }
            catch(Exception exception){
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// Unityの-executeMethod用入口です。
        /// </summary>
        /// <remarks>
        /// 例: <c>-executeMethod Omni.Editor.Performance.OmniProfilerCaptureExporter.ExportFromCommandLine
        /// -omni-profiler-capture &lt;path&gt; -omni-profiler-output &lt;directory&gt;</c>。
        /// </remarks>
        public static void ExportFromCommandLine(){
            string capturePath=ReadCommandLineValue(CaptureArgument);
            if(string.IsNullOrWhiteSpace(capturePath)){
                throw new ArgumentException(
                    OmniL10n.Tr("Specify the absolute path of the .data to load for {0}.", CaptureArgument));
            }

            string summaryPath=ExportCapture(capturePath,ReadCommandLineValue(OutputArgument));
            Debug.Log($"[Omni] Profiler capture exported: {summaryPath}");
        }

        /// <summary>
        /// 指定.dataを読み込み、summary JSONとframes/markers CSVを出力します。
        /// </summary>
        /// <param name="capturePath">Unity Profilerが保存した.data。読み取り専用で扱います。</param>
        /// <param name="outputDirectory">出力先ディレクトリ。nullならTemp/OmniPerformance。</param>
        /// <returns>生成したsummary JSONの絶対パス。</returns>
        public static string ExportCapture(string capturePath,string outputDirectory){
            string fullCapturePath=ValidateCapturePath(capturePath);
            string fullOutputDirectory=ResolveOutputDirectory(outputDirectory);

            // keepExistingData=falseはキャプチャを変更せず、現在のProfiler履歴だけをメモリ上で置換します。
            if(!ProfilerDriver.LoadProfile(fullCapturePath,false)){
                throw new InvalidOperationException(
                    OmniL10n.Tr("Could not load the Profiler capture: {0}", fullCapturePath));
            }

            try{
                LoadedCapture capture=CollectLoadedCapture();
                Directory.CreateDirectory(fullOutputDirectory);
                string stem=BuildOutputStem(fullCapturePath);
                string summaryPath=Path.Combine(fullOutputDirectory,stem+"-summary.json");
                string framesPath=Path.Combine(fullOutputDirectory,stem+"-frames.csv");
                string markersPath=Path.Combine(fullOutputDirectory,stem+"-markers.csv");
                string allocationsPath=Path.Combine(fullOutputDirectory,stem+"-allocations.csv");

                File.WriteAllText(
                    summaryPath,
                    BuildSummaryJson(fullCapturePath,capture),
                    new UTF8Encoding(false));
                File.WriteAllText(
                    framesPath,
                    BuildFramesCsv(capture.Frames),
                    new UTF8Encoding(false));
                File.WriteAllText(
                    markersPath,
                    BuildMarkersCsv(capture.Markers,capture.Frames.Count),
                    new UTF8Encoding(false));
                File.WriteAllText(
                    allocationsPath,
                    BuildAllocationsCsv(capture.Allocations),
                    new UTF8Encoding(false));

                return summaryPath;
            }
            finally{
                ProfilerDriver.ClearAllFrames();
            }
        }

        /// <summary>
        /// 安全上限で停止したためキャプチャを完走できなかったかを返します。
        /// </summary>
        internal static bool IsFrameCollectionIncomplete(
            int collectedFrameCount,int maximumFrameCount,bool reachedLastFrame){
            return !reachedLastFrame&&collectedFrameCount>=maximumFrameCount;
        }
        private static LoadedCapture CollectLoadedCapture(){
            var frames=new List<ProfilerFrameTiming>();
            var markers=new ProfilerMarkerAggregator();
            var allocations=new ProfilerAllocationPathAggregator();
            int firstFrameIndex=ProfilerDriver.firstFrameIndex;
            int lastFrameIndex=ProfilerDriver.lastFrameIndex;
            if(firstFrameIndex<0||lastFrameIndex<firstFrameIndex){
                return new LoadedCapture(frames,markers,allocations);
            }

            int frameIndex=firstFrameIndex;
            int collectedFrameCount=0;
            bool reachedLastFrame=false;
            while(collectedFrameCount<MaximumFrameCount){
                CollectFrame(frameIndex,frames,markers,allocations);
                collectedFrameCount++;
                if(frameIndex==lastFrameIndex){
                    reachedLastFrame=true;
                    break;
                }

                int nextFrameIndex=ProfilerDriver.GetNextFrameIndex(frameIndex);
                if(nextFrameIndex<=frameIndex){
                    throw new InvalidOperationException(
                        OmniL10n.Tr(
                            "The Profiler frame index did not advance: current={0}, next={1}",
                            frameIndex, nextFrameIndex));
                }

                frameIndex=nextFrameIndex;
            }

            if(IsFrameCollectionIncomplete(
                collectedFrameCount,MaximumFrameCount,reachedLastFrame)){
                throw new InvalidOperationException(
                    OmniL10n.Tr(
                        "The Profiler capture's frame count exceeded the safety limit ({0}).",
                        MaximumFrameCount));
            }

            return new LoadedCapture(frames,markers,allocations);
        }

        private static void CollectFrame(
            int frameIndex,
            List<ProfilerFrameTiming>frames,
            ProfilerMarkerAggregator markers,
            ProfilerAllocationPathAggregator allocations){
            ThreadSnapshot selectedThread=default;
            for(int threadIndex=0;threadIndex<MaximumThreadCount;threadIndex++){
                using(RawFrameDataView view=ProfilerDriver.GetRawFrameDataView(frameIndex,threadIndex)){
                    if(!view.valid){
                        break;
                    }

                    bool isMainThread=IsMainThread(view.threadGroupName,view.threadName);
                    bool isEditorThread=IsEditorThread(view.threadGroupName,view.threadName);
                    int playerLoopRoot=FindLongestPlayerLoopSample(view,out double playerLoopDurationMs);
                    AppendMarkerSamples(
                        view,
                        markers,
                        isMainThread,
                        isEditorThread,
                        playerLoopRoot,
                        allocations);

                    var currentThread=new ThreadSnapshot(
                        true,
                        isMainThread,
                        view.frameTimeMs,
                        view.frameGpuTimeMs,
                        playerLoopDurationMs,
                        playerLoopRoot>=0);
                    if(isMainThread){
                        selectedThread=currentThread;
                    }
                }
            }

            if(!selectedThread.HasData){
                frames.Add(new ProfilerFrameTiming(
                    frameIndex,
                    double.NaN,
                    double.NaN,
                    double.NaN,
                    double.NaN,
                    false));
                return;
            }

            double runtimeGpuFrameTimeMs=double.NaN;
            if(selectedThread.HasPlayerLoop){
                runtimeGpuFrameTimeMs=selectedThread.AllGpuFrameTimeMs;
            }

            frames.Add(new ProfilerFrameTiming(
                frameIndex,
                selectedThread.AllCpuFrameTimeMs,
                selectedThread.AllGpuFrameTimeMs,
                selectedThread.RuntimeCpuFrameTimeMs,
                runtimeGpuFrameTimeMs,
                selectedThread.HasPlayerLoop));
        }

        private static int FindLongestPlayerLoopSample(
            RawFrameDataView view,
            out double playerLoopDurationMs){
            int rootIndex=-1;
            playerLoopDurationMs=double.NaN;
            for(int sampleIndex=0;sampleIndex<view.sampleCount;sampleIndex++){
                if(!string.Equals(view.GetSampleName(sampleIndex),"PlayerLoop",StringComparison.Ordinal)){
                    continue;
                }

                double durationMs=view.GetSampleTimeMs(sampleIndex);
                if(rootIndex<0||durationMs>playerLoopDurationMs){
                    rootIndex=sampleIndex;
                    playerLoopDurationMs=durationMs;
                }
            }

            return rootIndex;
        }

        private static void AppendMarkerSamples(
            RawFrameDataView view,
            ProfilerMarkerAggregator markers,
            bool isMainThread,
            bool isEditorThread,
            int playerLoopRoot,
            ProfilerAllocationPathAggregator allocations){
            int playerLoopLastSample=-1;
            if(playerLoopRoot>=0){
                playerLoopLastSample=Math.Min(
                    view.sampleCount-1,
                    playerLoopRoot+view.GetSampleChildrenCountRecursive(playerLoopRoot));
            }
            var pathTracker=new ProfilerSamplePathTracker();
            var callstack=new List<ulong>(64);
            var callstackBuilder=new StringBuilder(512);
            for(int sampleIndex=0;sampleIndex<view.sampleCount;sampleIndex++){
                bool isRuntimeData=!isEditorThread&&
                    (!isMainThread||
                        (sampleIndex>=playerLoopRoot&&sampleIndex<=playerLoopLastSample));
                string sampleName=view.GetSampleName(sampleIndex);
                markers.Add(
                    sampleName,
                    view.GetSampleTimeMs(sampleIndex),
                    isRuntimeData);
                bool isAllocation=string.Equals(sampleName,"GC.Alloc",StringComparison.Ordinal);
                int recursiveChildCount=0;
                if(view.GetSampleChildrenCount(sampleIndex)>0){
                    recursiveChildCount=view.GetSampleChildrenCountRecursive(sampleIndex);
                }
                string allocationPath=pathTracker.Visit(
                    sampleIndex,
                    sampleName,
                    recursiveChildCount,
                    isAllocation);
                if(isAllocation){
                    allocationPath=AppendResolvedCallstack(
                        view,
                        sampleIndex,
                        allocationPath,
                        callstack,
                        callstackBuilder);
                    allocationPath=AppendSampleMetadata(
                        view,
                        sampleIndex,
                        allocationPath,
                        callstackBuilder);
                    allocations.Add(
                        allocationPath,
                        ReadAllocationBytes(view,sampleIndex),
                        isRuntimeData);
                }
            }
        }

        private static string AppendResolvedCallstack(
            RawFrameDataView view,
            int sampleIndex,
            string allocationPath,
            List<ulong> callstack,
            StringBuilder builder){
            callstack.Clear();
            view.GetSampleCallstack(sampleIndex,callstack);
            if(callstack.Count==0){
                return allocationPath;
            }

            builder.Clear();
            builder.Append(allocationPath);
            int resolvedCount=0;
            for(int index=0;index<callstack.Count;index++){
                FrameDataView.MethodInfo method=view.ResolveMethodInfo(callstack[index]);
                if(string.IsNullOrEmpty(method.methodName)){
                    continue;
                }

                builder.Append(resolvedCount==0?" | callstack: ":" <- ");
                builder.Append(method.methodName);
                if(!string.IsNullOrEmpty(method.sourceFileName)){
                    builder.Append(" (");
                    builder.Append(method.sourceFileName);
                    if(method.sourceFileLine>0){
                        builder.Append(':');
                        builder.Append(method.sourceFileLine.ToString(CultureInfo.InvariantCulture));
                    }
                    builder.Append(')');
                }
                resolvedCount++;
            }

            return resolvedCount>0?builder.ToString():allocationPath;
        }

        private static string AppendSampleMetadata(
            RawFrameDataView view,
            int sampleIndex,
            string allocationPath,
            StringBuilder builder){
            int markerId=view.GetSampleMarkerId(sampleIndex);
            FrameDataView.MarkerMetadataInfo[]metadata=view.GetMarkerMetadataInfo(markerId);
            int count=Math.Min(metadata.Length,view.GetSampleMetadataCount(sampleIndex));
            if(count==0){
                return allocationPath;
            }

            builder.Clear();
            builder.Append(allocationPath);
            builder.Append(" | metadata: ");
            for(int index=0;index<count;index++){
                if(index>0){
                    builder.Append(';');
                }
                builder.Append(metadata[index].name);
                builder.Append('[');
                builder.Append(metadata[index].type);
                builder.Append('/');
                builder.Append(metadata[index].unit);
                builder.Append("]=");
                if(metadata[index].type==
                    Unity.Profiling.LowLevel.ProfilerMarkerDataType.String16){
                    builder.Append(view.GetSampleMetadataAsString(sampleIndex,index));
                }
                else if(metadata[index].type==
                        Unity.Profiling.LowLevel.ProfilerMarkerDataType.Float||
                    metadata[index].type==
                        Unity.Profiling.LowLevel.ProfilerMarkerDataType.Double){
                    builder.Append(
                        view.GetSampleMetadataAsDouble(sampleIndex,index)
                            .ToString("R",CultureInfo.InvariantCulture));
                }
                else{
                    builder.Append(
                        view.GetSampleMetadataAsLong(sampleIndex,index)
                            .ToString(CultureInfo.InvariantCulture));
                }
            }
            return builder.ToString();
        }

        private static long ReadAllocationBytes(RawFrameDataView view,int sampleIndex){
            int markerId=view.GetSampleMarkerId(sampleIndex);
            FrameDataView.MarkerMetadataInfo[]metadata=view.GetMarkerMetadataInfo(markerId);
            int sampleMetadataCount=view.GetSampleMetadataCount(sampleIndex);
            int count=Math.Min(metadata.Length,sampleMetadataCount);
            for(int index=0;index<count;index++){
                if(metadata[index].unit!=ProfilerMarkerDataUnit.Bytes){
                    continue;
                }

                long bytes=view.GetSampleMetadataAsLong(sampleIndex,index);
                return bytes>0?bytes:0;
            }
            return 0;
        }

        private static bool IsMainThread(string threadGroupName,string threadName){
            return string.Equals(threadName,"Main Thread",StringComparison.Ordinal)||
                string.Equals(threadGroupName,"Main Thread",StringComparison.Ordinal);
        }

        private static bool IsEditorThread(string threadGroupName,string threadName){
            return ContainsIgnoreCase(threadGroupName,"Editor")||
                ContainsIgnoreCase(threadName,"Editor")||
                ContainsIgnoreCase(threadGroupName,"AssetImport")||
                ContainsIgnoreCase(threadName,"AssetImport")||
                ContainsIgnoreCase(threadGroupName,"AssetDatabase")||
                ContainsIgnoreCase(threadName,"AssetDatabase")||
                ContainsIgnoreCase(threadGroupName,"UIElements")||
                ContainsIgnoreCase(threadName,"UIElements");
        }

        private static bool ContainsIgnoreCase(string value,string fragment){
            return!string.IsNullOrEmpty(value)&&
                value.IndexOf(fragment,StringComparison.OrdinalIgnoreCase)>=0;
        }

        private static string BuildSummaryJson(string capturePath,LoadedCapture capture){
            ProfilerTimingStatistics allCpu=ProfilerCaptureStatistics.SummarizeFrames(
                capture.Frames,
                ProfilerCaptureDataScope.AllData,
                ProfilerFrameMetric.CpuFrameTime);
            ProfilerTimingStatistics allGpu=ProfilerCaptureStatistics.SummarizeFrames(
                capture.Frames,
                ProfilerCaptureDataScope.AllData,
                ProfilerFrameMetric.GpuFrameTime);
            ProfilerTimingStatistics runtimeCpu=ProfilerCaptureStatistics.SummarizeFrames(
                capture.Frames,
                ProfilerCaptureDataScope.RuntimeOnly,
                ProfilerFrameMetric.CpuFrameTime);
            ProfilerTimingStatistics runtimeGpu=ProfilerCaptureStatistics.SummarizeFrames(
                capture.Frames,
                ProfilerCaptureDataScope.RuntimeOnly,
                ProfilerFrameMetric.GpuFrameTime);
            IReadOnlyList<ProfilerMarkerStatistics>allMarkers=capture.Markers.Build(
                ProfilerCaptureDataScope.AllData,
                JsonTopMarkerCount);
            IReadOnlyList<ProfilerMarkerStatistics>runtimeMarkers=capture.Markers.Build(
                ProfilerCaptureDataScope.RuntimeOnly,
                JsonTopMarkerCount);

            var builder=new StringBuilder(16*1024);
            builder.Append("{\n  \"schemaVersion\": 1,\n  \"sourceCapture\": ");
            AppendJsonString(builder,capturePath);
            builder.Append(",\n  \"unityVersion\": ");
            AppendJsonString(builder,Application.unityVersion);
            builder.Append(",\n  \"exportedUtc\": ");
            AppendJsonString(builder,DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture));
            builder.Append(",\n  \"frameCount\": ");
            builder.Append(capture.Frames.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\n  \"runtimeOnlyDefinition\": ");
            AppendJsonString(builder,RuntimeOnlyDefinition);
            builder.Append(",\n  \"runtimeGpuFrameTimeDefinition\": ");
            AppendJsonString(builder,RuntimeGpuFrameTimeDefinition);
            builder.Append(",\n  \"allData\": ");
            AppendScopeJson(builder,allCpu,allGpu,allMarkers,capture.Frames.Count,2);
            builder.Append(",\n  \"runtimeOnly\": ");
            AppendScopeJson(builder,runtimeCpu,runtimeGpu,runtimeMarkers,capture.Frames.Count,2);
            builder.Append("\n}\n");
            return builder.ToString();
        }

        private static void AppendScopeJson(
            StringBuilder builder,
            ProfilerTimingStatistics cpu,
            ProfilerTimingStatistics gpu,
            IReadOnlyList<ProfilerMarkerStatistics>markers,
            int frameCount,
            int indentation){
            string indent=new string(' ',indentation);
            string nestedIndent=new string(' ',indentation+2);
            builder.Append("{\n");
            builder.Append(nestedIndent).Append("\"cpuFrameTimeMs\": ");
            AppendTimingJson(builder,cpu);
            builder.Append(",\n");
            builder.Append(nestedIndent).Append("\"gpuFrameTimeMs\": ");
            AppendTimingJson(builder,gpu);
            builder.Append(",\n");
            builder.Append(nestedIndent).Append("\"topInclusiveMarkers\": [");
            for(int index=0;index<markers.Count;index++){
                if(index>0){
                    builder.Append(',');
                }

                builder.Append("\n").Append(nestedIndent).Append("  {");
                builder.Append("\"name\": ");
                AppendJsonString(builder,markers[index].Name);
                builder.Append(", \"sampleCount\": ");
                builder.Append(markers[index].SampleCount.ToString(CultureInfo.InvariantCulture));
                builder.Append(", \"totalInclusiveMs\": ");
                AppendJsonNumber(builder,markers[index].TotalTimeMs);
                builder.Append(", \"meanInclusiveMs\": ");
                AppendJsonNumber(builder,markers[index].MeanTimeMs);
                builder.Append(", \"p50InclusiveMs\": ");
                AppendJsonNumber(builder,markers[index].MedianTimeMs);
                builder.Append(", \"p95InclusiveMs\": ");
                AppendJsonNumber(builder,markers[index].P95TimeMs);
                builder.Append(", \"p99InclusiveMs\": ");
                AppendJsonNumber(builder,markers[index].P99TimeMs);
                builder.Append(", \"maxInclusiveMs\": ");
                AppendJsonNumber(builder,markers[index].MaximumTimeMs);
                builder.Append(", \"callsPerFrame\": ");
                AppendJsonNumber(
                    builder,
                    frameCount>0?(double)markers[index].SampleCount/frameCount:0.0);
                builder.Append('}');
            }

            if(markers.Count>0){
                builder.Append('\n').Append(nestedIndent);
            }

            builder.Append("]\n").Append(indent).Append('}');
        }

        private static void AppendTimingJson(StringBuilder builder,ProfilerTimingStatistics statistics){
            builder.Append("{\"hasData\": ");
            if(statistics.HasData){
                builder.Append("true");
            }else{
                builder.Append("false");
            }
            builder.Append(", \"sampleCount\": ");
            builder.Append(statistics.SampleCount.ToString(CultureInfo.InvariantCulture));
            builder.Append(", \"minMs\": ");
            AppendJsonNumber(builder,statistics.MinimumMs);
            builder.Append(", \"meanMs\": ");
            AppendJsonNumber(builder,statistics.MeanMs);
            builder.Append(", \"medianMs\": ");
            AppendJsonNumber(builder,statistics.MedianMs);
            builder.Append(", \"p95Ms\": ");
            AppendJsonNumber(builder,statistics.P95Ms);
            builder.Append(", \"p99Ms\": ");
            AppendJsonNumber(builder,statistics.P99Ms);
            builder.Append(", \"maxMs\": ");
            AppendJsonNumber(builder,statistics.MaximumMs);
            builder.Append('}');
        }

        private static string BuildFramesCsv(IReadOnlyList<ProfilerFrameTiming>frames){
            var builder=new StringBuilder(Math.Max(1024,frames.Count*96));
            builder.AppendLine(
                "frameIndex,allCpuFrameMs,allGpuFrameMs,hasRuntimeData,runtimeCpuFrameMs,runtimeGpuFrameMs");
            for(int index=0;index<frames.Count;index++){
                ProfilerFrameTiming frame=frames[index];
                builder.Append(frame.FrameIndex.ToString(CultureInfo.InvariantCulture)).Append(',');
                AppendCsvNumber(builder,frame.AllCpuFrameTimeMs);
                builder.Append(',');
                AppendCsvNumber(builder,frame.AllGpuFrameTimeMs);
                builder.Append(',');
                if(frame.HasRuntimeData){
                    builder.Append("true");
                }else{
                    builder.Append("false");
                }
                builder.Append(',');
                AppendCsvNumber(builder,frame.RuntimeCpuFrameTimeMs);
                builder.Append(',');
                AppendCsvNumber(builder,frame.RuntimeGpuFrameTimeMs);
                builder.AppendLine();
            }

            return builder.ToString();
        }

        private static string BuildMarkersCsv(ProfilerMarkerAggregator markers,int frameCount){
            var builder=new StringBuilder(16*1024);
            builder.AppendLine(
                "scope,markerName,sampleCount,totalInclusiveMs,meanInclusiveMs,"+
                "p50InclusiveMs,p95InclusiveMs,p99InclusiveMs,maxInclusiveMs,callsPerFrame");
            AppendMarkerRows(builder,ProfilerCaptureDataScope.AllData,markers.Build(
                ProfilerCaptureDataScope.AllData,0),frameCount);
            AppendMarkerRows(builder,ProfilerCaptureDataScope.RuntimeOnly,markers.Build(
                ProfilerCaptureDataScope.RuntimeOnly,0),frameCount);
            return builder.ToString();
        }

        private static string BuildAllocationsCsv(ProfilerAllocationPathAggregator allocations){
            var builder=new StringBuilder(16*1024);
            builder.AppendLine("scope,allocationPath,sampleCount,totalBytes,meanBytes");
            AppendAllocationRows(
                builder,
                ProfilerCaptureDataScope.AllData,
                allocations.Build(ProfilerCaptureDataScope.AllData));
            AppendAllocationRows(
                builder,
                ProfilerCaptureDataScope.RuntimeOnly,
                allocations.Build(ProfilerCaptureDataScope.RuntimeOnly));
            return builder.ToString();
        }

        private static void AppendAllocationRows(
            StringBuilder builder,
            ProfilerCaptureDataScope scope,
            IReadOnlyList<ProfilerAllocationPathStatistics>statistics){
            for(int index=0;index<statistics.Count;index++){
                builder.Append(scope==ProfilerCaptureDataScope.AllData?"all":"runtime");
                builder.Append(',');
                AppendCsvField(builder,statistics[index].Path);
                builder.Append(',');
                builder.Append(statistics[index].SampleCount.ToString(CultureInfo.InvariantCulture));
                builder.Append(',');
                builder.Append(statistics[index].TotalBytes.ToString(CultureInfo.InvariantCulture));
                builder.Append(',');
                builder.Append(((double)statistics[index].TotalBytes/statistics[index].SampleCount)
                    .ToString("R",CultureInfo.InvariantCulture));
                builder.AppendLine();
            }
        }

        private static void AppendMarkerRows(
            StringBuilder builder,
            ProfilerCaptureDataScope scope,
            IReadOnlyList<ProfilerMarkerStatistics>markers,
            int frameCount){
            for(int index=0;index<markers.Count;index++){
                ProfilerMarkerStatistics marker=markers[index];
                if(scope==ProfilerCaptureDataScope.AllData){
                    builder.Append("all");
                }else{
                    builder.Append("runtime");
                }
                builder.Append(',');
                AppendCsvField(builder,marker.Name);
                builder.Append(',').Append(marker.SampleCount.ToString(CultureInfo.InvariantCulture)).Append(',');
                AppendCsvNumber(builder,marker.TotalTimeMs);
                builder.Append(',');
                AppendCsvNumber(builder,marker.MeanTimeMs);
                builder.Append(',');
                AppendCsvNumber(builder,marker.MedianTimeMs);
                builder.Append(',');
                AppendCsvNumber(builder,marker.P95TimeMs);
                builder.Append(',');
                AppendCsvNumber(builder,marker.P99TimeMs);
                builder.Append(',');
                AppendCsvNumber(builder,marker.MaximumTimeMs);
                builder.Append(',');
                AppendCsvNumber(
                    builder,
                    frameCount>0?(double)marker.SampleCount/frameCount:0.0);
                builder.AppendLine();
            }
        }

        private static string ValidateCapturePath(string capturePath){
            if(string.IsNullOrWhiteSpace(capturePath)){
                throw new ArgumentException(
                    OmniL10n.Tr("The Profiler capture path is empty."),nameof(capturePath));
            }

            string fullPath=Path.GetFullPath(capturePath);
            if(!string.Equals(Path.GetExtension(fullPath),".data",StringComparison.OrdinalIgnoreCase)){
                throw new ArgumentException(
                    OmniL10n.Tr("Specify only a Unity Profiler .data file."),nameof(capturePath));
            }

            if(!File.Exists(fullPath)){
                throw new FileNotFoundException(OmniL10n.Tr("The Profiler capture was not found."),fullPath);
            }

            return fullPath;
        }

        private static string ResolveOutputDirectory(string outputDirectory){
            if(string.IsNullOrWhiteSpace(outputDirectory)){
                DirectoryInfo projectDirectory=Directory.GetParent(Application.dataPath);
                string projectRoot;
                if(projectDirectory==null){
                    projectRoot=Application.dataPath;
                }else{
                    projectRoot=projectDirectory.FullName;
                }

                outputDirectory=Path.Combine(projectRoot,"Temp","OmniPerformance");
            }

            return Path.GetFullPath(outputDirectory);
        }

        private static string BuildOutputStem(string capturePath){
            string name=Path.GetFileNameWithoutExtension(capturePath);
            char[]invalidCharacters=Path.GetInvalidFileNameChars();
            for(int index=0;index<invalidCharacters.Length;index++){
                name=name.Replace(invalidCharacters[index],'_');
            }

            return name+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture);
        }

        private static string ReadCommandLineValue(string argumentName){
            string[]arguments=Environment.GetCommandLineArgs();
            for(int index=0;index+1<arguments.Length;index++){
                if(string.Equals(arguments[index],argumentName,StringComparison.Ordinal)){
                    return arguments[index+1];
                }
            }

            return null;
        }

        private static void AppendJsonString(StringBuilder builder,string value){
            builder.Append('"');
            if(value!=null){
                for(int index=0;index<value.Length;index++){
                    char character=value[index];
                    switch(character){
                        case'\\':
                            builder.Append("\\\\");
                            break;
                        case'"':
                            builder.Append("\\\"");
                            break;
                        case'\n':
                            builder.Append("\\n");
                            break;
                        case'\r':
                            builder.Append("\\r");
                            break;
                        case'\t':
                            builder.Append("\\t");
                            break;
                        default:
                            if(character<' '){
                                builder.Append("\\u");
                                builder.Append(((int)character).ToString("X4",CultureInfo.InvariantCulture));
                            }
                            else{
                                builder.Append(character);
                            }

                            break;
                    }
                }
            }

            builder.Append('"');
        }

        private static void AppendJsonNumber(StringBuilder builder,double value){
            if(ProfilerCaptureStatistics.IsValidTiming(value)){
                builder.Append(value.ToString("R",CultureInfo.InvariantCulture));
            }else{
                builder.Append("null");
            }
        }

        private static void AppendCsvField(StringBuilder builder,string value){
            builder.Append('"');
            if(!string.IsNullOrEmpty(value)){
                builder.Append(value.Replace("\"","\"\""));
            }

            builder.Append('"');
        }

        private static void AppendCsvNumber(StringBuilder builder,double value){
            if(ProfilerCaptureStatistics.IsValidTiming(value)){
                builder.Append(value.ToString("R",CultureInfo.InvariantCulture));
            }
        }

        private readonly struct ThreadSnapshot{
            public bool HasData{get;}
            public bool IsMainThread{get;}
            public double AllCpuFrameTimeMs{get;}
            public double AllGpuFrameTimeMs{get;}
            public double RuntimeCpuFrameTimeMs{get;}
            public bool HasPlayerLoop{get;}

            public ThreadSnapshot(
                bool hasData,
                bool isMainThread,
                double allCpuFrameTimeMs,
                double allGpuFrameTimeMs,
                double runtimeCpuFrameTimeMs,
                bool hasPlayerLoop){
                this.HasData=hasData;
                this.IsMainThread=isMainThread;
                this.AllCpuFrameTimeMs=allCpuFrameTimeMs;
                this.AllGpuFrameTimeMs=allGpuFrameTimeMs;
                this.RuntimeCpuFrameTimeMs=runtimeCpuFrameTimeMs;
                this.HasPlayerLoop=hasPlayerLoop;
            }
        }

        private sealed class LoadedCapture{
            public IReadOnlyList<ProfilerFrameTiming>Frames{get;}
            public ProfilerMarkerAggregator Markers{get;}
            public ProfilerAllocationPathAggregator Allocations{get;}

            public LoadedCapture(
                IReadOnlyList<ProfilerFrameTiming>frames,
                ProfilerMarkerAggregator markers,
                ProfilerAllocationPathAggregator allocations){
                this.Frames=frames;
                this.Markers=markers;
                this.Allocations=allocations;
            }
        }
    }

    /// <summary>
    /// RawFrameDataViewのdepth-firstサンプル列から、現在サンプルの親経路を復元します。
    /// </summary>
    internal sealed class ProfilerSamplePathTracker{
        private readonly List<Entry>m_Ancestors=new List<Entry>(64);
        private readonly StringBuilder m_PathBuilder=new StringBuilder(512);

        public string Visit(
            int sampleIndex,
            string sampleName,
            int recursiveChildCount,
            bool buildPath){
            while(this.m_Ancestors.Count>0&&
                sampleIndex>this.m_Ancestors[this.m_Ancestors.Count-1].LastDescendantIndex){
                this.m_Ancestors.RemoveAt(this.m_Ancestors.Count-1);
            }

            string path=null;
            if(buildPath){
                this.m_PathBuilder.Clear();
                for(int index=0;index<this.m_Ancestors.Count;index++){
                    AppendPathSegment(this.m_PathBuilder,this.m_Ancestors[index].Name);
                }
                AppendPathSegment(this.m_PathBuilder,sampleName);
                path=this.m_PathBuilder.ToString();
            }

            if(recursiveChildCount>0){
                this.m_Ancestors.Add(new Entry(
                    sampleName,
                    sampleIndex+recursiveChildCount));
            }
            return path;
        }

        private static void AppendPathSegment(StringBuilder builder,string value){
            if(builder.Length>0){
                builder.Append(" > ");
            }
            builder.Append(value);
        }

        private readonly struct Entry{
            public string Name{get;}
            public int LastDescendantIndex{get;}

            public Entry(string name,int lastDescendantIndex){
                this.Name=name;
                this.LastDescendantIndex=lastDescendantIndex;
            }
        }
    }

    internal readonly struct ProfilerAllocationPathStatistics{
        public string Path{get;}
        public int SampleCount{get;}
        public long TotalBytes{get;}

        public ProfilerAllocationPathStatistics(
            string path,int sampleCount,long totalBytes){
            this.Path=path;
            this.SampleCount=sampleCount;
            this.TotalBytes=totalBytes;
        }
    }

    internal sealed class ProfilerAllocationPathAggregator{
        private readonly Dictionary<string,MutableAllocationStatistics>m_AllPaths=
            new Dictionary<string,MutableAllocationStatistics>(StringComparer.Ordinal);
        private readonly Dictionary<string,MutableAllocationStatistics>m_RuntimePaths=
            new Dictionary<string,MutableAllocationStatistics>(StringComparer.Ordinal);

        public void Add(string path,long allocatedBytes,bool isRuntimeData){
            if(string.IsNullOrEmpty(path)){
                return;
            }
            Add(this.m_AllPaths,path,allocatedBytes);
            if(isRuntimeData){
                Add(this.m_RuntimePaths,path,allocatedBytes);
            }
        }

        public IReadOnlyList<ProfilerAllocationPathStatistics>Build(
            ProfilerCaptureDataScope scope){
            Dictionary<string,MutableAllocationStatistics>source=
                scope==ProfilerCaptureDataScope.AllData?
                this.m_AllPaths:this.m_RuntimePaths;
            var result=new List<ProfilerAllocationPathStatistics>(source.Count);
            foreach(KeyValuePair<string,MutableAllocationStatistics>pair in source){
                result.Add(new ProfilerAllocationPathStatistics(
                    pair.Key,pair.Value.SampleCount,pair.Value.TotalBytes));
            }
            result.Sort(Compare);
            return result;
        }

        private static void Add(
            Dictionary<string,MutableAllocationStatistics>destination,
            string path,
            long allocatedBytes){
            if(!destination.TryGetValue(path,out MutableAllocationStatistics statistics)){
                statistics=new MutableAllocationStatistics();
                destination.Add(path,statistics);
            }
            statistics.SampleCount++;
            if(allocatedBytes>0){
                statistics.TotalBytes+=allocatedBytes;
            }
        }

        private static int Compare(
            ProfilerAllocationPathStatistics left,
            ProfilerAllocationPathStatistics right){
            int byteComparison=right.TotalBytes.CompareTo(left.TotalBytes);
            if(byteComparison!=0){
                return byteComparison;
            }
            int countComparison=right.SampleCount.CompareTo(left.SampleCount);
            if(countComparison!=0){
                return countComparison;
            }
            return string.CompareOrdinal(left.Path,right.Path);
        }

        private sealed class MutableAllocationStatistics{
            public int SampleCount;
            public long TotalBytes;
        }
    }
}
#endif
