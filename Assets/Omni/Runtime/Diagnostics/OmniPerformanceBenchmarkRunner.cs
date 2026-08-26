using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Diagnostics{
    /// <summary>
    /// コマンドラインで明示したPlayerだけで動作し、フレーム時間とOmniマーカーをJSONへ保存します。
    /// </summary>
    /// <remarks>
    /// 通常のPlayerでは<c>-omni-benchmark</c>がないためGameObject、Recorder、ファイル出力を
    /// 一切作りません。計測を有効にする例は
    /// <c>-omni-benchmark -omni-benchmark-scene Galaxy -omni-benchmark-warmup 120 -omni-benchmark-frames 600 -omni-benchmark-quit</c>です。
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class OmniPerformanceBenchmarkRunner:MonoBehaviour{
        private const string EnableArgument="-omni-benchmark";
        private const string BenchmarkSceneArgument="-omni-benchmark-scene";
        private const string QuitArgument="-omni-benchmark-quit";
        private const string WarmupArgument="-omni-benchmark-warmup";
        private const string FrameCountArgument="-omni-benchmark-frames";
        private const string OutputArgument="-omni-benchmark-output";
        private const int DefaultWarmupFrames=120;
        private const int DefaultSampleFrames=600;
        private const string ExpectedQualityName="PC High";
        private const int ExpectedScreenWidth=1920;
        private const int ExpectedScreenHeight=1080;
        private const int ExpectedVSyncCount=0;
        private const float GateP95LimitMs=16.67f;
        private const float GateMaximumLimitMs=33.3f;

        private BenchmarkOptions m_Options;
        private int m_WarmupFramesRemaining;
        private bool m_Initialized;
        private bool m_RecordersStarted;
        private bool m_FrameTimingFeatureEnabled;
        private bool m_FrameTimingPrimed;
        private readonly List<BenchmarkFrame> m_Frames=new List<BenchmarkFrame>();
        private readonly FrameTiming[] m_LatestTimings=new FrameTiming[1];

        private ProfilerRecorder m_LogicalTransformWorldRecorder;
        private ProfilerRecorder m_LogicalRenderPoseRecorder;
        private ProfilerRecorder m_RadialCameraPreparationRecorder;
        private ProfilerRecorder m_RadialCullingRecorder;
        private ProfilerRecorder m_RadialGlobalBindingsRecorder;
        private ProfilerRecorder m_GalaxyDirectorRecorder;
        private ProfilerRecorder m_GalaxyBodyRegistryRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraResolveTargetRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraSyncTransformRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraApplyKeyLightRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplySpinRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplySpinResolveRotationRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplySpinSyncTransformRecorder;
        /// <summary>
        /// Player起動時に一度だけコマンドラインを確認し、有効な場合だけ計測用GameObjectを生成します。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateFromCommandLineIfRequested(){
            if(Application.isEditor){
                return;
            }

            string[] arguments=Environment.GetCommandLineArgs();
            if(!IsBenchmarkRequested(arguments)){
                return;
            }

            GameObject gameObject=new GameObject("Omni Performance Benchmark Runner");
            DontDestroyOnLoad(gameObject);
            OmniPerformanceBenchmarkRunner runner=gameObject.AddComponent<OmniPerformanceBenchmarkRunner>();
            runner.Initialize(ParseOptions(arguments));
        }

        /// <summary>
        /// 自動終了スイッチがあるかを返します。
        /// </summary>
        /// <param name="arguments">実行ファイル名を含むコマンドライン引数。nullならfalse。</param>
        /// <returns><c>-omni-benchmark-quit</c>が完全一致で含まれる場合のみtrue。</returns>
        public static bool IsAutoQuitRequested(IReadOnlyList<string> arguments){
            if(arguments==null){
                return false;
            }

            for(int index=0;index<arguments.Count;index++){
                if(string.Equals(arguments[index],QuitArgument,StringComparison.Ordinal)){
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// コマンドラインに性能計測の明示スイッチがあるかを返します。
        /// </summary>
        /// <param name="arguments">実行ファイル名を含むコマンドライン引数。nullならfalse。</param>
        /// <returns><c>-omni-benchmark</c>が完全一致で含まれる場合のみtrue。</returns>
        public static bool IsBenchmarkRequested(IReadOnlyList<string> arguments){
            if(arguments==null){
                return false;
            }

            for(int index=0;index<arguments.Count;index++){
                if(string.Equals(arguments[index],EnableArgument,StringComparison.Ordinal)){
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 描画後の採取条件を満たすかを返します。
        /// </summary>
        /// <param name="initialized">Runnerが初期化済みならtrue。</param>
        /// <param name="warmupFramesRemaining">残りウォームアップフレーム数。</param>
        /// <param name="recordersStarted">Profiler Recorderを開始済みならtrue。</param>
        /// <returns>描画後に一件採取してよい場合はtrue。</returns>
        public static bool ShouldCaptureAtEndOfFrame(
            bool initialized,int warmupFramesRemaining,bool recordersStarted){
            return initialized&&warmupFramesRemaining==0&&recordersStarted;
        }
        /// <summary>
        /// FrameTimingの初回要求を採取に使わず、前フレームの計測結果を待つべきかを返します。
        /// </summary>
        /// <param name="frameTimingFeatureEnabled">FrameTiming機能が有効ならtrue。</param>
        /// <param name="wasFrameTimingPrimed">このEOFより前にFrameTiming要求済みならtrue。</param>
        /// <returns>初回要求をプライミングだけに使う場合はtrue。</returns>
        internal static bool RequiresFrameTimingPrime(
            bool frameTimingFeatureEnabled,bool wasFrameTimingPrimed){
            return frameTimingFeatureEnabled&&!wasFrameTimingPrimed;
        }

        /// <summary>
        /// サンプル、FrameTiming、Recorder、実行品質の必須条件を満たす場合だけ完走と判定します。
        /// </summary>
        public static bool IsBenchmarkComplete(
            int requestedSampleFrames,
            int collectedSampleFrames,
            bool hasRequiredFrameTiming,
            bool hasRequiredRecorders,
            bool hasExpectedRuntimeConfiguration){
            return requestedSampleFrames>0&&
                collectedSampleFrames==requestedSampleFrames&&
                hasRequiredFrameTiming&&
                hasRequiredRecorders&&
                hasExpectedRuntimeConfiguration;
        }
        private void Initialize(BenchmarkOptions options){
            this.m_Options=options;
            this.m_WarmupFramesRemaining=options.WarmupFrames;
            this.m_Frames.Capacity=options.SampleFrames;
            this.m_FrameTimingFeatureEnabled=FrameTimingManager.IsFeatureEnabled();
            this.m_Initialized=true;
            this.StartCoroutine(this.CaptureAtEndOfFrame());
            Debug.Log(
                $"[Omni] Performance benchmark started: warmup={options.WarmupFrames},"+
                $"samples={options.SampleFrames},scene={options.RequestedScene},quit={options.QuitWhenComplete},frameTiming={this.m_FrameTimingFeatureEnabled}.");
        }

        private void Update(){
            if(!this.m_Initialized){
                return;
            }

            if(this.m_WarmupFramesRemaining>0){
                this.m_WarmupFramesRemaining--;
                return;
            }

            if(!this.m_RecordersStarted){
                this.StartRecorders();
            }
        }

        private IEnumerator CaptureAtEndOfFrame(){
            WaitForEndOfFrame waitForEndOfFrame=new WaitForEndOfFrame();
            while(this.m_Initialized){
                yield return waitForEndOfFrame;
                bool wasFrameTimingPrimed=this.m_FrameTimingPrimed;
                if(this.m_FrameTimingFeatureEnabled){
                    //ウォームアップ中から次フレームのGPU/CPU timingを要求しておく。
                    FrameTimingManager.CaptureFrameTimings();
                    this.m_FrameTimingPrimed=true;
                }

                if(!ShouldCaptureAtEndOfFrame(
                    this.m_Initialized,
                    this.m_WarmupFramesRemaining,
                    this.m_RecordersStarted)){
                    continue;
                }

                if(RequiresFrameTimingPrime(
                    this.m_FrameTimingFeatureEnabled,wasFrameTimingPrimed)){
                    continue;
                }

                this.m_Frames.Add(this.CreateFrame());
                if(this.m_Frames.Count>=this.m_Options.SampleFrames){
                    this.CompleteBenchmark();
                    yield break;
                }
            }
        }
        private void OnDestroy(){
            this.DisposeRecorders();
        }

        private void StartRecorders(){
            this.m_LogicalTransformWorldRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.LogicalTransformWorld);
            this.m_LogicalRenderPoseRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.LogicalRenderPose);
            this.m_RadialCameraPreparationRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.RadialCameraPreparation);
            this.m_RadialCullingRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.RadialCulling);
            this.m_RadialGlobalBindingsRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.RadialGlobalBindings);
            this.m_GalaxyDirectorRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.GalaxyDirector);
            this.m_GalaxyBodyRegistryRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.GalaxyBodyRegistry);
            this.m_GalaxyDirectorApplyCameraRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCamera);
            this.m_GalaxyDirectorApplyCameraResolveTargetRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraResolveTarget);
            this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraBuildLogicalPose);
            this.m_GalaxyDirectorApplyCameraSyncTransformRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraSyncTransform);
            this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraApplyKeyLight);
            this.m_GalaxyDirectorApplySpinRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplySpin);
            this.m_GalaxyDirectorApplySpinResolveRotationRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplySpinResolveRotation);
            this.m_GalaxyDirectorApplySpinSyncTransformRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplySpinSyncTransform);
            this.m_RecordersStarted=true;
        }

        private BenchmarkFrame CreateFrame(){
            BenchmarkFrame frame=new BenchmarkFrame{
                frameNumber=Time.frameCount,
                logicalTransformWorldNanoseconds=ReadRecorderValue(this.m_LogicalTransformWorldRecorder),
                logicalRenderPoseNanoseconds=ReadRecorderValue(this.m_LogicalRenderPoseRecorder),
                radialCameraPreparationNanoseconds=ReadRecorderValue(this.m_RadialCameraPreparationRecorder),
                radialCullingNanoseconds=ReadRecorderValue(this.m_RadialCullingRecorder),
                radialGlobalBindingsNanoseconds=ReadRecorderValue(this.m_RadialGlobalBindingsRecorder),
                galaxyDirectorNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorRecorder),
                galaxyBodyRegistryNanoseconds=ReadRecorderValue(this.m_GalaxyBodyRegistryRecorder),
                galaxyDirectorApplyCameraNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraRecorder),
                galaxyDirectorApplyCameraResolveTargetNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraResolveTargetRecorder),
                galaxyDirectorApplyCameraBuildLogicalPoseNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder),
                galaxyDirectorApplyCameraSyncTransformNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraSyncTransformRecorder),
                galaxyDirectorApplyCameraApplyKeyLightNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder),
                galaxyDirectorApplySpinNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplySpinRecorder),
                galaxyDirectorApplySpinResolveRotationNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplySpinResolveRotationRecorder),
                galaxyDirectorApplySpinSyncTransformNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplySpinSyncTransformRecorder),            };
            if(!this.m_FrameTimingFeatureEnabled){
                return frame;
            }

            uint timingCount=FrameTimingManager.GetLatestTimings(1,this.m_LatestTimings);
            if(timingCount==0){
                return frame;
            }

            FrameTiming timing=this.m_LatestTimings[0];
            frame.hasFrameTiming=true;
            frame.cpuFrameTimeMs=(float)timing.cpuFrameTime;
            frame.cpuMainThreadFrameTimeMs=(float)timing.cpuMainThreadFrameTime;
            frame.cpuRenderThreadFrameTimeMs=(float)timing.cpuRenderThreadFrameTime;
            frame.cpuPresentWaitTimeMs=(float)timing.cpuMainThreadPresentWaitTime;
            frame.gpuFrameTimeMs=(float)timing.gpuFrameTime;
            frame.frameStartTimestamp=timing.frameStartTimestamp;
            return frame;
        }

        private void CompleteBenchmark(){
            if(!this.m_Initialized){
                return;
            }

            this.m_Initialized=false;
            try{
                string outputPath=this.WriteReport();
                Debug.Log($"[Omni] Performance benchmark written: {outputPath}");
            }catch(Exception exception){
                Debug.LogException(exception);
            }finally{
                this.DisposeRecorders();
                if(this.m_Options.QuitWhenComplete){
                    Application.Quit();
                }else{
                    Destroy(this.gameObject);
                }
            }
        }

        private string WriteReport(){
            Directory.CreateDirectory(this.m_Options.OutputDirectory);
            string fileName="omni-benchmark-"+
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+
                "-"+Time.frameCount.ToString(CultureInfo.InvariantCulture)+".json";
            string outputPath=Path.Combine(this.m_Options.OutputDirectory,fileName);
            Scene activeScene=SceneManager.GetActiveScene();
            string qualityName=GetActiveQualityName();
            int frameTimingSampleCount=CountFrameTimingSamples(this.m_Frames);
            BenchmarkTimingStatistics cpuFrameTiming=BuildFrameTimingStatistics(
                this.m_Frames,true);
            BenchmarkTimingStatistics gpuFrameTiming=BuildFrameTimingStatistics(
                this.m_Frames,false);
            BenchmarkMarkerStatistics[] galaxyInternalMarkerStatistics=BuildGalaxyInternalMarkerStatistics(this.m_Frames);
            bool hasRequiredFrameTiming=this.m_FrameTimingFeatureEnabled&&
                frameTimingSampleCount==this.m_Frames.Count&&
                cpuFrameTiming.sampleCount==this.m_Frames.Count&&
                gpuFrameTiming.sampleCount==this.m_Frames.Count;
            RecorderStatus[] recorderStatuses=this.CreateRecorderStatuses();
            bool hasRequiredRecorders=HasRequiredRecorders(recorderStatuses);
            bool hasExpectedQuality=string.Equals(
                qualityName,ExpectedQualityName,StringComparison.Ordinal);
            bool hasExpectedScreenResolution=Screen.width==ExpectedScreenWidth&&
                Screen.height==ExpectedScreenHeight;
            bool hasExpectedVSync=QualitySettings.vSyncCount==ExpectedVSyncCount;
            bool hasExpectedRuntimeConfiguration=hasExpectedQuality&&
                hasExpectedScreenResolution&&
                hasExpectedVSync;
            bool isBenchmarkComplete=IsBenchmarkComplete(
                this.m_Options.SampleFrames,
                this.m_Frames.Count,
                hasRequiredFrameTiming,
                hasRequiredRecorders,
                hasExpectedRuntimeConfiguration);
            string benchmarkStatus;
            if(isBenchmarkComplete){
                benchmarkStatus="completed";
            }else{
                benchmarkStatus="incomplete";
            }

            bool gatePassed=IsTimingGatePassed(
                isBenchmarkComplete,cpuFrameTiming,gpuFrameTiming);
            string[] incompleteReasons=BuildIncompleteReasons(
                this.m_Options.SampleFrames,
                this.m_Frames.Count,
                hasRequiredFrameTiming,
                hasRequiredRecorders,
                hasExpectedQuality,
                hasExpectedScreenResolution,
                hasExpectedVSync);
            BenchmarkReport report=new BenchmarkReport{
                schemaVersion=3,
                generatedUtc=DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture),
                unityVersion=Application.unityVersion,
                productName=Application.productName,
                platform=Application.platform.ToString(),
                developmentBuild=Debug.isDebugBuild,
                qualityName=qualityName,
                screenWidth=Screen.width,
                screenHeight=Screen.height,
                vSyncCount=QualitySettings.vSyncCount,
                expectedQualityName=ExpectedQualityName,
                expectedScreenWidth=ExpectedScreenWidth,
                expectedScreenHeight=ExpectedScreenHeight,
                expectedVSyncCount=ExpectedVSyncCount,
                hasExpectedQuality=hasExpectedQuality,
                hasExpectedScreenResolution=hasExpectedScreenResolution,
                hasExpectedVSync=hasExpectedVSync,
                hasExpectedRuntimeConfiguration=hasExpectedRuntimeConfiguration,
                requestedBenchmarkScene=this.m_Options.RequestedScene,
                activeSceneName=activeScene.name,
                activeScenePath=activeScene.path,
                warmupFrames=this.m_Options.WarmupFrames,
                requestedSampleFrames=this.m_Options.SampleFrames,
                collectedSampleFrames=this.m_Frames.Count,
                frameTimingFeatureEnabled=this.m_FrameTimingFeatureEnabled,
                frameTimingSampleCount=frameTimingSampleCount,
                hasRequiredFrameTiming=hasRequiredFrameTiming,
                hasRequiredRecorders=hasRequiredRecorders,
                recorderStatuses=recorderStatuses,
                postWarmupCpuFrameTiming=cpuFrameTiming,
                postWarmupGpuFrameTiming=gpuFrameTiming,
                galaxyInternalMarkerStatistics=galaxyInternalMarkerStatistics,
                gateP95LimitMs=GateP95LimitMs,
                gateMaximumLimitMs=GateMaximumLimitMs,
                gatePassed=gatePassed,
                benchmarkStatus=benchmarkStatus,
                incompleteReasons=incompleteReasons,
                profilerRecorderTimeUnit="nanoseconds",
                frames=this.m_Frames.ToArray(),
            };
            File.WriteAllText(outputPath,JsonUtility.ToJson(report,true),new UTF8Encoding(false));
            return outputPath;
        }
        private static BenchmarkMarkerStatistics[] BuildGalaxyInternalMarkerStatistics(IReadOnlyList<BenchmarkFrame>frames){
            return new[]{
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera",frames,static frame=>frame.galaxyDirectorApplyCameraNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.ResolveTarget",frames,static frame=>frame.galaxyDirectorApplyCameraResolveTargetNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.BuildLogicalPose",frames,static frame=>frame.galaxyDirectorApplyCameraBuildLogicalPoseNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.SyncTransform",frames,static frame=>frame.galaxyDirectorApplyCameraSyncTransformNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.ApplyKeyLight",frames,static frame=>frame.galaxyDirectorApplyCameraApplyKeyLightNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin",frames,static frame=>frame.galaxyDirectorApplySpinNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin.ResolveRotation",frames,static frame=>frame.galaxyDirectorApplySpinResolveRotationNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin.SyncTransform",frames,static frame=>frame.galaxyDirectorApplySpinSyncTransformNanoseconds),
            };
        }

        private static BenchmarkMarkerStatistics BuildMarkerStatistics(string markerName,IReadOnlyList<BenchmarkFrame>frames,Func<BenchmarkFrame,long>selector){
            List<float> values=new List<float>(frames.Count);
            for(int index=0;index<frames.Count;index++){
                long nanoseconds=selector(frames[index]);
                if(nanoseconds>0){ values.Add(nanoseconds/1000000.0f); }
            }
            values.Sort();
            if(values.Count==0){ return new BenchmarkMarkerStatistics{markerName=markerName}; }
            int p95Index=Mathf.Clamp(Mathf.CeilToInt(values.Count*0.95f)-1,0,values.Count-1);
            float total=0.0f;
            for(int index=0;index<values.Count;index++){ total+=values[index]; }
            return new BenchmarkMarkerStatistics{markerName=markerName,hasData=true,sampleCount=values.Count,meanMs=total/values.Count,p95Ms=values[p95Index],maximumMs=values[values.Count-1]};
        }
        private static int CountFrameTimingSamples(IReadOnlyList<BenchmarkFrame>frames){
            int count=0;
            for(int index=0;index<frames.Count;index++){
                if(frames[index].hasFrameTiming){
                    count++;
                }
            }

            return count;
        }

        private static BenchmarkTimingStatistics BuildFrameTimingStatistics(
            IReadOnlyList<BenchmarkFrame>frames,bool useCpuFrameTime){
            var values=new List<float>(frames.Count);
            for(int index=0;index<frames.Count;index++){
                BenchmarkFrame frame=frames[index];
                if(!frame.hasFrameTiming){
                    continue;
                }

                float value;
                if(useCpuFrameTime){
                    value=frame.cpuFrameTimeMs;
                }else{
                    value=frame.gpuFrameTimeMs;
                }

                if(IsValidFrameTimingValue(value)){
                    values.Add(value);
                }
            }

            if(values.Count==0){
                return new BenchmarkTimingStatistics{
                    hasData=false,
                    sampleCount=0,
                    p95Ms=0.0f,
                    maximumMs=0.0f,
                };
            }

            values.Sort();
            int p95Index=(int)Math.Ceiling(values.Count*0.95)-1;
            if(p95Index<0){
                p95Index=0;
            }else if(p95Index>=values.Count){
                p95Index=values.Count-1;
            }

            return new BenchmarkTimingStatistics{
                hasData=true,
                sampleCount=values.Count,
                p95Ms=values[p95Index],
                maximumMs=values[values.Count-1],
            };
        }

        /// <summary>
        /// PlayerのFrameTiming値が正の有限ミリ秒かを返します。GPUの0msは未対応値として除外します。
        /// </summary>
        internal static bool IsValidFrameTimingValue(float value){
            return value>0.0f&&!float.IsNaN(value)&&!float.IsInfinity(value);
        }

        private static bool IsTimingGatePassed(
            bool isBenchmarkComplete,
            BenchmarkTimingStatistics cpuFrameTiming,
            BenchmarkTimingStatistics gpuFrameTiming){
            if(!isBenchmarkComplete){
                return false;
            }

            if(!cpuFrameTiming.hasData||!gpuFrameTiming.hasData){
                return false;
            }

            return cpuFrameTiming.p95Ms<=GateP95LimitMs&&
                cpuFrameTiming.maximumMs<=GateMaximumLimitMs&&
                gpuFrameTiming.p95Ms<=GateP95LimitMs&&
                gpuFrameTiming.maximumMs<=GateMaximumLimitMs;
        }

        private RecorderStatus[] CreateRecorderStatuses(){
            return new[]{
                CreateRecorderStatus(
                    "Omni.Logical.Transform.World",
                    this.m_LogicalTransformWorldRecorder),
                CreateRecorderStatus(
                    "Omni.Logical.RenderPose",
                    this.m_LogicalRenderPoseRecorder),
                CreateRecorderStatus(
                    "Omni.Radial.Camera.Prepare",
                    this.m_RadialCameraPreparationRecorder),
                CreateRecorderStatus(
                    "Omni.Radial.Culling",
                    this.m_RadialCullingRecorder),
                CreateRecorderStatus(
                    "Omni.Radial.Render.Bindings",
                    this.m_RadialGlobalBindingsRecorder),
                CreateRecorderStatus(
                    "Omni.Galaxy.Director",
                    this.m_GalaxyDirectorRecorder),
                CreateRecorderStatus(
                    "Omni.Galaxy.BodyRegistry",
                    this.m_GalaxyBodyRegistryRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera",this.m_GalaxyDirectorApplyCameraRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.ResolveTarget",this.m_GalaxyDirectorApplyCameraResolveTargetRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.BuildLogicalPose",this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.SyncTransform",this.m_GalaxyDirectorApplyCameraSyncTransformRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.ApplyKeyLight",this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplySpin",this.m_GalaxyDirectorApplySpinRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplySpin.ResolveRotation",this.m_GalaxyDirectorApplySpinResolveRotationRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplySpin.SyncTransform",this.m_GalaxyDirectorApplySpinSyncTransformRecorder),            };
        }

        private static RecorderStatus CreateRecorderStatus(
            string markerName,ProfilerRecorder recorder){
            bool valid=recorder.Valid;
            string unitType=ProfilerMarkerDataUnit.Undefined.ToString();
            bool hasRequiredTimeUnit=false;
            if(valid){
                ProfilerMarkerDataUnit dataUnit=recorder.UnitType;
                unitType=dataUnit.ToString();
                if(dataUnit==ProfilerMarkerDataUnit.TimeNanoseconds){
                    hasRequiredTimeUnit=true;
                }
            }

            return new RecorderStatus{
                markerName=markerName,
                valid=valid,
                unitType=unitType,
                hasRequiredTimeUnit=hasRequiredTimeUnit,
            };
        }

        private static bool HasRequiredRecorders(IReadOnlyList<RecorderStatus>recorderStatuses){
            for(int index=0;index<recorderStatuses.Count;index++){
                if(!recorderStatuses[index].valid||
                    !recorderStatuses[index].hasRequiredTimeUnit){
                    return false;
                }
            }

            return recorderStatuses.Count>0;
        }

        private static string[] BuildIncompleteReasons(
            int requestedSampleFrames,
            int collectedSampleFrames,
            bool hasRequiredFrameTiming,
            bool hasRequiredRecorders,
            bool hasExpectedQuality,
            bool hasExpectedScreenResolution,
            bool hasExpectedVSync){
            var reasons=new List<string>();
            if(collectedSampleFrames!=requestedSampleFrames){
                reasons.Add("sample_count_mismatch");
            }

            if(!hasRequiredFrameTiming){
                reasons.Add("frame_timing_missing");
            }

            if(!hasRequiredRecorders){
                reasons.Add("recorder_missing_or_non_time_unit");
            }

            if(!hasExpectedQuality){
                reasons.Add("quality_mismatch");
            }

            if(!hasExpectedScreenResolution){
                reasons.Add("resolution_mismatch");
            }

            if(!hasExpectedVSync){
                reasons.Add("vsync_mismatch");
            }

            return reasons.ToArray();
        }
        private void DisposeRecorders(){
            if(!this.m_RecordersStarted){
                return;
            }

            this.m_LogicalTransformWorldRecorder.Dispose();
            this.m_LogicalRenderPoseRecorder.Dispose();
            this.m_RadialCameraPreparationRecorder.Dispose();
            this.m_RadialCullingRecorder.Dispose();
            this.m_RadialGlobalBindingsRecorder.Dispose();
            this.m_GalaxyDirectorRecorder.Dispose();
            this.m_GalaxyBodyRegistryRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraResolveTargetRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraSyncTransformRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder.Dispose();
            this.m_GalaxyDirectorApplySpinRecorder.Dispose();
            this.m_GalaxyDirectorApplySpinResolveRotationRecorder.Dispose();
            this.m_GalaxyDirectorApplySpinSyncTransformRecorder.Dispose();
            this.m_RecordersStarted=false;
        }

        private static long ReadRecorderValue(ProfilerRecorder recorder){
            if(recorder.Valid){
                return recorder.LastValue;
            }

            return 0L;
        }

        private static BenchmarkOptions ParseOptions(IReadOnlyList<string> arguments){
            int warmupFrames=ReadPositiveIntArgument(
                arguments,WarmupArgument,DefaultWarmupFrames);
            int sampleFrames=ReadPositiveIntArgument(
                arguments,FrameCountArgument,DefaultSampleFrames);
            string outputDirectory=ReadStringArgument(arguments,OutputArgument);
            if(string.IsNullOrWhiteSpace(outputDirectory)){
                outputDirectory=Path.Combine(Application.persistentDataPath,"OmniPerformance");
            }

            string requestedScene=ReadStringArgument(arguments,BenchmarkSceneArgument);
            bool quitWhenComplete=IsAutoQuitRequested(arguments);
            return new BenchmarkOptions(
                warmupFrames,sampleFrames,Path.GetFullPath(outputDirectory),requestedScene,quitWhenComplete);
        }

        private static int ReadPositiveIntArgument(
            IReadOnlyList<string> arguments,string argumentName,int fallback){
            string value=ReadStringArgument(arguments,argumentName);
            int parsed;
            if(int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out parsed)&&parsed>0){
                return parsed;
            }

            return fallback;
        }

        private static string GetActiveQualityName(){
            int qualityIndex=QualitySettings.GetQualityLevel();
            string[] qualityNames=QualitySettings.names;
            if(qualityNames==null||qualityIndex<0||qualityIndex>=qualityNames.Length){
                return null;
            }

            return qualityNames[qualityIndex];
        }

        private static string ReadStringArgument(IReadOnlyList<string> arguments,string argumentName){
            if(arguments==null){
                return null;
            }

            for(int index=0;index+1<arguments.Count;index++){
                if(string.Equals(arguments[index],argumentName,StringComparison.Ordinal)){
                    return arguments[index+1];
                }
            }

            return null;
        }

        private readonly struct BenchmarkOptions{
            public int WarmupFrames{get;}
            public int SampleFrames{get;}
            public string OutputDirectory{get;}
            public string RequestedScene{get;}
            public bool QuitWhenComplete{get;}

            public BenchmarkOptions(int warmupFrames,int sampleFrames,string outputDirectory,string requestedScene,bool quitWhenComplete){
                this.WarmupFrames=warmupFrames;
                this.SampleFrames=sampleFrames;
                this.OutputDirectory=outputDirectory;
                this.RequestedScene=requestedScene;
                this.QuitWhenComplete=quitWhenComplete;
            }
        }

        [Serializable]
        private struct RecorderStatus{
            public string markerName;
            public bool valid;
            public string unitType;
            public bool hasRequiredTimeUnit;
        }

        [Serializable]
        private struct BenchmarkMarkerStatistics{
            public string markerName;
            public bool hasData;
            public int sampleCount;
            public float meanMs;
            public float p95Ms;
            public float maximumMs;
        }
        [Serializable]
        private struct BenchmarkTimingStatistics{
            public bool hasData;
            public int sampleCount;
            public float p95Ms;
            public float maximumMs;
        }
        [Serializable]
        private sealed class BenchmarkReport{
            public int schemaVersion;
            public string generatedUtc;
            public string unityVersion;
            public string productName;
            public string platform;
            public bool developmentBuild;
            public string qualityName;
            public int screenWidth;
            public int screenHeight;
            public int vSyncCount;
            public string expectedQualityName;
            public int expectedScreenWidth;
            public int expectedScreenHeight;
            public int expectedVSyncCount;
            public bool hasExpectedQuality;
            public bool hasExpectedScreenResolution;
            public bool hasExpectedVSync;
            public bool hasExpectedRuntimeConfiguration;
            public string requestedBenchmarkScene;
            public string activeSceneName;
            public string activeScenePath;
            public int warmupFrames;
            public int requestedSampleFrames;
            public int collectedSampleFrames;
            public bool frameTimingFeatureEnabled;
            public int frameTimingSampleCount;
            public bool hasRequiredFrameTiming;
            public bool hasRequiredRecorders;
            public RecorderStatus[] recorderStatuses;
            public BenchmarkTimingStatistics postWarmupCpuFrameTiming;
            public BenchmarkTimingStatistics postWarmupGpuFrameTiming;
            public BenchmarkMarkerStatistics[] galaxyInternalMarkerStatistics;
            public float gateP95LimitMs;
            public float gateMaximumLimitMs;
            public bool gatePassed;
            public string benchmarkStatus;
            public string[] incompleteReasons;
            public string profilerRecorderTimeUnit;
            public BenchmarkFrame[] frames;
        }

        [Serializable]
        private struct BenchmarkFrame{
            public int frameNumber;
            public bool hasFrameTiming;
            public float cpuFrameTimeMs;
            public float cpuMainThreadFrameTimeMs;
            public float cpuRenderThreadFrameTimeMs;
            public float cpuPresentWaitTimeMs;
            public float gpuFrameTimeMs;
            public ulong frameStartTimestamp;
            public long logicalTransformWorldNanoseconds;
            public long logicalRenderPoseNanoseconds;
            public long radialCameraPreparationNanoseconds;
            public long radialCullingNanoseconds;
            public long radialGlobalBindingsNanoseconds;
            public long galaxyDirectorNanoseconds;
            public long galaxyBodyRegistryNanoseconds;
            public long galaxyDirectorApplyCameraNanoseconds;
            public long galaxyDirectorApplyCameraResolveTargetNanoseconds;
            public long galaxyDirectorApplyCameraBuildLogicalPoseNanoseconds;
            public long galaxyDirectorApplyCameraSyncTransformNanoseconds;
            public long galaxyDirectorApplyCameraApplyKeyLightNanoseconds;
            public long galaxyDirectorApplySpinNanoseconds;
            public long galaxyDirectorApplySpinResolveRotationNanoseconds;
            public long galaxyDirectorApplySpinSyncTransformNanoseconds;
        }
    }
}
