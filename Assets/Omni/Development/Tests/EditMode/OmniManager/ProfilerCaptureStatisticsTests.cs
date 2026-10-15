using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Diagnostics;
using Unity.Profiling;
using Omni.Editor.Performance;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// Profilerキャプチャを全体値とRuntime値へ分けて集計する純粋ロジックを検証します。
    /// </summary>
    [TestFixture]
    public sealed class ProfilerCaptureStatisticsTests{
        /// <summary>
        /// 全データではフレーム時間を昇順に集計し、中央値とnearest-rankの高パーセンタイルを返します。
        /// </summary>
        [Test]
        public void SummarizeFrames_AllData_CalculatesMedianAndPercentiles(){
            ProfilerFrameTiming[] frames={
                new ProfilerFrameTiming(10,1.0,0.1,0.5,0.1,true),
                new ProfilerFrameTiming(11,2.0,0.2,1.0,0.2,true),
                new ProfilerFrameTiming(12,3.0,0.3,1.5,0.3,true),
                new ProfilerFrameTiming(13,4.0,0.4,2.0,0.4,true),
                new ProfilerFrameTiming(14,5.0,0.5,2.5,0.5,true),
            };

            ProfilerTimingStatistics statistics=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.AllData,
                ProfilerFrameMetric.CpuFrameTime);

            Assert.That(statistics.HasData,Is.True);
            Assert.That(statistics.SampleCount,Is.EqualTo(5));
            Assert.That(statistics.MinimumMs,Is.EqualTo(1.0));
            Assert.That(statistics.MeanMs,Is.EqualTo(3.0));
            Assert.That(statistics.MedianMs,Is.EqualTo(3.0));
            Assert.That(statistics.P95Ms,Is.EqualTo(5.0));
            Assert.That(statistics.P99Ms,Is.EqualTo(5.0));
            Assert.That(statistics.MaximumMs,Is.EqualTo(5.0));
        }

        /// <summary>
        /// Runtime限定値はPlayerLoopを持つフレームだけを使い、Editor-onlyフレームを混在させません。
        /// </summary>
        [Test]
        public void SummarizeFrames_RuntimeOnly_ExcludesEditorOnlyFrames(){
            ProfilerFrameTiming[] frames={
                new ProfilerFrameTiming(20,100.0,10.0,10.0,8.0,true),
                new ProfilerFrameTiming(21,200.0,20.0,double.NaN,double.NaN,false),
                new ProfilerFrameTiming(22,30.0,3.0,20.0,2.0,true),
            };

            ProfilerTimingStatistics all=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.AllData,
                ProfilerFrameMetric.CpuFrameTime);
            ProfilerTimingStatistics runtime=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.RuntimeOnly,
                ProfilerFrameMetric.CpuFrameTime);

            Assert.That(all.SampleCount,Is.EqualTo(3));
            Assert.That(all.MeanMs,Is.EqualTo(110.0));
            Assert.That(runtime.SampleCount,Is.EqualTo(2));
            Assert.That(runtime.MinimumMs,Is.EqualTo(10.0));
            Assert.That(runtime.MaximumMs,Is.EqualTo(20.0));
            Assert.That(runtime.MeanMs,Is.EqualTo(15.0));
        }

        /// <summary>
        /// マーカー集計は全データを保持しつつ、Runtime限定ビューからEditor-onlyマーカーを除外します。
        /// </summary>
        [Test]
        public void MarkerAggregator_RuntimeOnly_HidesEditorOnlySamples(){
            ProfilerMarkerAggregator aggregator=new ProfilerMarkerAggregator();
            aggregator.Add("EditorLoop",100.0,false);
            aggregator.Add("PlayerLoop",5.0,true);
            aggregator.Add("PlayerLoop",7.0,true);
            aggregator.Add("Job.Worker",3.0,true);

            IReadOnlyList<ProfilerMarkerStatistics> all=aggregator.Build(
                ProfilerCaptureDataScope.AllData,0);
            IReadOnlyList<ProfilerMarkerStatistics> runtime=aggregator.Build(
                ProfilerCaptureDataScope.RuntimeOnly,0);

            Assert.That(all[0].Name,Is.EqualTo("EditorLoop"));
            Assert.That(all[0].TotalTimeMs,Is.EqualTo(100.0));
            Assert.That(ContainsMarker(runtime,"EditorLoop"),Is.False);
            ProfilerMarkerStatistics playerLoop=Find(runtime,"PlayerLoop");
            Assert.That(playerLoop.SampleCount,Is.EqualTo(2));
            Assert.That(playerLoop.TotalTimeMs,Is.EqualTo(12.0));
            Assert.That(playerLoop.MaximumTimeMs,Is.EqualTo(7.0));
        }

        /// <summary>専用markerも一回ごとのP50/P95/P99を保持します。</summary>
        [Test]
        public void MarkerAggregator_CalculatesMedianAndPercentiles(){
            ProfilerMarkerAggregator aggregator=new ProfilerMarkerAggregator();
            aggregator.Add("Omni.SceneView.Hover.Refresh",1.0,false);
            aggregator.Add("Omni.SceneView.Hover.Refresh",2.0,false);
            aggregator.Add("Omni.SceneView.Hover.Refresh",3.0,false);
            aggregator.Add("Omni.SceneView.Hover.Refresh",4.0,false);
            aggregator.Add("Omni.SceneView.Hover.Refresh",50.0,false);

            ProfilerMarkerStatistics marker=Find(
                aggregator.Build(ProfilerCaptureDataScope.AllData,0),
                "Omni.SceneView.Hover.Refresh");

            Assert.That(marker.MedianTimeMs,Is.EqualTo(3.0));
            Assert.That(marker.P95TimeMs,Is.EqualTo(50.0));
            Assert.That(marker.P99TimeMs,Is.EqualTo(50.0));
        }

        /// <summary>
        /// 異常値は出力へ混ぜず、利用可能な正の計測値だけを集計します。
        /// </summary>
        [Test]
        public void SummarizeFrames_InvalidValues_AreIgnored(){
            ProfilerFrameTiming[] frames={
                new ProfilerFrameTiming(30,double.NaN,0.0,double.NaN,0.0,false),
                new ProfilerFrameTiming(31,double.PositiveInfinity,0.0,1.0,0.0,true),
                new ProfilerFrameTiming(32,-1.0,0.0,2.0,0.0,true),
            };

            ProfilerTimingStatistics all=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.AllData,
                ProfilerFrameMetric.CpuFrameTime);
            ProfilerTimingStatistics runtime=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.RuntimeOnly,
                ProfilerFrameMetric.CpuFrameTime);

            Assert.That(all.HasData,Is.False);
            Assert.That(runtime.SampleCount,Is.EqualTo(2));
            Assert.That(runtime.MedianMs,Is.EqualTo(1.5));
        }

        /// <summary>
        /// GPU時間が0ms・負値・非有限値だけのキャプチャは、GPU計測を取得できていないものとして扱います。
        /// </summary>
        [Test]
        public void SummarizeFrames_GpuUnavailableValuesOnly_ReturnsEmptyStatistics(){
            ProfilerFrameTiming[] frames={
                new ProfilerFrameTiming(40,5.0,0.0,4.0,0.0,true),
                new ProfilerFrameTiming(41,5.0,-0.1,4.0,-0.1,true),
                new ProfilerFrameTiming(42,5.0,double.NaN,4.0,double.NaN,true),
                new ProfilerFrameTiming(43,5.0,double.PositiveInfinity,4.0,double.PositiveInfinity,true),
            };

            ProfilerTimingStatistics all=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.AllData,
                ProfilerFrameMetric.GpuFrameTime);
            ProfilerTimingStatistics runtime=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.RuntimeOnly,
                ProfilerFrameMetric.GpuFrameTime);

            Assert.That(all.HasData,Is.False);
            Assert.That(all.SampleCount,Is.EqualTo(0));
            Assert.That(runtime.HasData,Is.False);
            Assert.That(runtime.SampleCount,Is.EqualTo(0));
        }

        /// <summary>
        /// GPU時間の0msは未取得値として除外し、正の有限値だけを統計へ採用します。
        /// </summary>
        [Test]
        public void SummarizeFrames_GpuZeroValues_AreExcludedFromPositiveSamples(){
            ProfilerFrameTiming[] frames={
                new ProfilerFrameTiming(50,5.0,0.0,4.0,0.0,true),
                new ProfilerFrameTiming(51,5.0,2.5,4.0,3.5,true),
                new ProfilerFrameTiming(52,5.0,0.0,4.0,0.0,true),
            };

            ProfilerTimingStatistics all=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.AllData,
                ProfilerFrameMetric.GpuFrameTime);
            ProfilerTimingStatistics runtime=ProfilerCaptureStatistics.SummarizeFrames(
                frames,
                ProfilerCaptureDataScope.RuntimeOnly,
                ProfilerFrameMetric.GpuFrameTime);

            Assert.That(all.HasData,Is.True);
            Assert.That(all.SampleCount,Is.EqualTo(1));
            Assert.That(all.MeanMs,Is.EqualTo(2.5));
            Assert.That(runtime.HasData,Is.True);
            Assert.That(runtime.SampleCount,Is.EqualTo(1));
            Assert.That(runtime.MeanMs,Is.EqualTo(3.5));
        }

        /// <summary>
        /// Galaxyの内部計測マーカーがProfilerRecorderへ登録でき、計測値を生成できることを確認します。
        /// </summary>
        [Test]
        public void GalaxyDirectorInternalMarkers_RegisterAndRecordSamples(){
            ProfilerMarker[] markers={
                OmniPerformanceMarkers.GalaxyDirectorApplyCamera,
                OmniPerformanceMarkers.GalaxyDirectorApplyCameraResolveTarget,
                OmniPerformanceMarkers.GalaxyDirectorApplyCameraBuildPose,
                OmniPerformanceMarkers.GalaxyDirectorApplyCameraSyncTransform,
                OmniPerformanceMarkers.GalaxyDirectorApplyCameraApplyKeyLight,
                OmniPerformanceMarkers.GalaxyDirectorApplySpin,
                OmniPerformanceMarkers.GalaxyDirectorApplySpinResolveRotation,
                OmniPerformanceMarkers.GalaxyDirectorApplySpinSyncTransform,
            };

            for(int index=0;index<markers.Length;index++){
                using(ProfilerRecorder recorder=ProfilerRecorder.StartNew(markers[index])){
                    using(markers[index].Auto()){
                    }

                    Assert.That(recorder.Valid,Is.True);
                    Assert.That(recorder.LastValue,Is.GreaterThanOrEqualTo(0));
                }
            }
        }
        /// <summary>
        /// Radial Cameraの詳細計測マーカーがProfilerRecorderへ登録できることを確認します。
        /// </summary>
        [Test]
        public void RadialCameraHotPathMarkers_RegisterAndRecordSamples(){
            ProfilerMarker[] markers={
                OmniPerformanceMarkers.RadialTargetRefresh,
                OmniPerformanceMarkers.RadialCompatibility,
                OmniPerformanceMarkers.RadialRendererTraversal,
                OmniPerformanceMarkers.RadialBoundsBuild,
                OmniPerformanceMarkers.RadialBoundsApply,
                OmniPerformanceMarkers.RadialPropertyBlock,
                OmniPerformanceMarkers.RadialCameraCleanup,
                OmniPerformanceMarkers.RadialCompatibilityWarning,
            };

            for(int index=0;index<markers.Length;index++){
                using(ProfilerRecorder recorder=ProfilerRecorder.StartNew(markers[index])){
                    using(markers[index].Auto()){
                    }

                    Assert.That(recorder.Valid,Is.True);
                    Assert.That(recorder.LastValue,Is.GreaterThanOrEqualTo(0));
                }
            }
        }

        /// <summary>
        /// Radial Cameraの処理量counterがRenderカテゴリへ登録されることを確認します。
        /// </summary>
        [Test]
        public void RadialCameraHotPathCounters_RegisterWithRenderCategory(){
            _=OmniPerformanceMarkers.RadialBoundsBuild;
            string[] counterNames={
                OmniPerformanceMarkers.RadialBoundsRecordCreationsCounterName,
                OmniPerformanceMarkers.RadialBoundsWritesCounterName,
                OmniPerformanceMarkers.RadialBoundsWriteSkipsCounterName,
                OmniPerformanceMarkers.RadialBoundsRestoresCounterName,
                OmniPerformanceMarkers.RadialWarningCallbacksCounterName,
                OmniPerformanceMarkers.RadialPoseEvaluatedCounterName,
                OmniPerformanceMarkers.RadialMpbWritesCounterName,
                OmniPerformanceMarkers.RadialBoundsBuildsCounterName,
            };

            for(int index=0;index<counterNames.Length;index++){
                using ProfilerRecorder recorder=ProfilerRecorder.StartNew(
                    ProfilerCategory.Render,counterNames[index]);
                Assert.That(recorder.Valid,Is.True,counterNames[index]);
            }
        }

        private static bool ContainsMarker(
            IReadOnlyList<ProfilerMarkerStatistics> markers,string name){
            for(int index=0;index<markers.Count;index++){
                if(markers[index].Name==name){
                    return true;
                }
            }

            return false;
        }

        private static ProfilerMarkerStatistics Find(
            IReadOnlyList<ProfilerMarkerStatistics> markers,string name){
            for(int index=0;index<markers.Count;index++){
                if(markers[index].Name==name){
                    return markers[index];
                }
            }

            Assert.Fail($"Marker was not found:{name}");
            return null;
        }
    }
}
