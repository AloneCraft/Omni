using System;
using System.Collections.Generic;
using System.Collections;
using System.Reflection;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.SolarSystem.Surface;
using UnityEngine;
using Unity.Profiling;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystemLiveCheckの画像なし計測。実Game Cameraの描画終了フレームだけを記録し、
    /// 時刻設定・Cameraの描画先・入力・地形の要求には触れない。
    /// </summary>
    internal sealed class SolarExplorationProfiler{
        [Serializable]internal sealed class Stage{
            public string body,stage;
            public int frames;
            public double startSeconds,endSeconds,wallSeconds,pathSeconds,stoppedSeconds,frameMedianMs,frameP95Ms;
            public bool groundClearanceAvailable;public double groundClearanceMin,groundClearanceMax;
            public bool requiredPreparationAvailable;public double requiredPreparationSeconds,processCpuSeconds;
            public readonly List<double> frameTimes=new List<double>();
        }
        [Serializable]private sealed class Summary{
            public string terrainBackend;public bool asyncFramePreparation;public int framePreparationCompleted,framePreparationFailures,nativeBurstCompleted;
            public string id,requestedBody,reason,unity,graphics,requiredGeometryDiagnosticError,explorationFailure;
            public float cameraFieldOfView;public double altitudeAboveReference;
            public int exitCode,visited,frames,width,height;
            public bool naturalTime=true,imagesSaved=false;
            public bool processCpuAvailable;public double processCpuSeconds,meanProcessCpuCores,peakProcessCpuCores;public int logicalProcessors,jobWorkers;
            public double realSeconds,startupSeconds,measuredSeconds,finalizationSeconds,stoppedSeconds,frameMedianMs,frameP95Ms;
            public long processPrivateStartBytes,processPrivatePeakBytes,processWorkingSetStartBytes,processWorkingSetPeakBytes,managedStartBytes,managedPeakBytes;
            public bool frameTimingAvailable,processMemoryAvailable;
            public Stage[] stages;
        }
        /// <summary>SolarSystemツアー終了時に保持していた必須生成と供給元の読み取り専用スナップショット。</summary>
        [Serializable]private sealed class RequiredGeometryDiagnostic{
            public string id,body,stage,reason,terrainType,sourceType,packedStorageReason,lastError,error;
            public float cameraFieldOfView;public double altitudeAboveReference;
            public int currentSelected,currentRequiredLeafOverlap;public int[] currentSelectionLevels;
            public int gridQuads,builtCells,failedCells,unavailableCells,pendingGeneration,pendingCount,cellsInFlight;
            public int poolCapacity,usedSlots,freeSlots,requiredWantedCount,requiredSelectionCount,predictionOwnedCount,pinnedCount,pinnedPathCount;
            public int terrainExactSlotsUsed,exactTerrainSlots,sourceMaximumLevel,sourcePinnedCount,sourceMaximumPinned,sourcePendingQueries,sourceReadyQueries,sourceUnavailableQueries;
            public double capturedRealSeconds,capturedProgressSeconds;
            public bool available,cachedBeforeCompletion,packedTerrain,packedVertexStorageActive;
            public RequiredGeometryCell[] notReadyRequired;
            public string[] readErrors;
        }
        /// <summary>未readyの必須Cellと、割当・入力・生成待ち・供給元状態の対応。</summary>
        [Serializable]private sealed class RequiredGeometryCell{
            public string key,x,y,sourcePredictionStatus;
            public int face,level,slot,pendingIndex,slotVertexCount,builtVersion,slotVersion;
            public bool keyReady,slotReady,generationInputReady,predictionOwned,pinned,pinnedPath,requiredSelection;
        }
        private readonly string output,id,body;
        private Camera lastCamera;private float lastFov;private double lastAltitude;private string lastExplorationFailure;
        private readonly StreamWriter writer;
        private readonly StreamWriter samples;
        private readonly StreamWriter prewarmEvents;
        private readonly StreamWriter generationTiming;
        private readonly StreamWriter frameTiming;
        private readonly FrameTiming[] frameTimingBuffer=new FrameTiming[1];
        private readonly long ioCompletedStart=Omni.Streaming.LocalIoDispatcher.CompletedOperations,ioFailedStart=Omni.Streaming.LocalIoDispatcher.FailedOperations,ioSkippedStart=Omni.Streaming.LocalIoDispatcher.SkippedCacheWrites;
        private readonly long privateStart,workingStart,managedStart;private long privatePeak,workingPeak,managedPeak;private bool frameTimingAvailable,processMemoryAvailable;
        private double previousCpu,totalCpu,peakCpuCores;private bool previousCpuAvailable,processCpuAvailable;
        private ProfilerRecorder jobRingRecorder,jobAssembleRecorder,jobDetailRecorder;
        private readonly List<ProfilerRecorder> processRecorders=new List<ProfilerRecorder>();
        private readonly List<string> processMarkerNames=new List<string>();
        [Serializable]private sealed class ProcessTiming{public string name,unit;public bool available,wrapped;public long nanoseconds,calls;}
        [Serializable]private sealed class ProcessTimings{public string note="CPU execution totals across threads; nested scopes overlap; waits are in generation-timing.csv. A missing marker is unavailable, not zero cost.";public ProcessTiming[] processes;}
        [Serializable]private sealed class JobTimingSummary{public bool available,wrapped;public long ringNanoseconds,assembleNanoseconds,ringCalls,assembleCalls,detailNanoseconds,detailCalls,nativePeakPayloadBytes;public string unit;}
        private static readonly PropertyInfo MotionSamples=typeof(SolarSurfaceController).GetProperty("MotionSamples");
        private static readonly string[] SampleNames={"Seconds","Required","Missing","ClosureRequired","NewSlots","SelectionLimited","AdmissionLimited","TileRequired","TileMissing","TileCapacityLimited","Ready","RequiredPath"};
        private static MemberInfo[] sampleMembers;
        internal double LastRecordRealSeconds=>this.previousReal;
        internal double ElapsedRealSeconds=>Time.realtimeSinceStartupAsDouble-this.begin;
        private readonly List<Stage> stages=new List<Stage>();
        private readonly List<double> frameTimes=new List<double>();
        private readonly double begin;
        private double previousReal,lastFlush,previousProgress,startupSeconds;
        private int frames;
        private readonly SolarProfileStallClock stall=new SolarProfileStallClock();
        private Stage current;
        private SolarSurfaceController lastSurface;
        private VirtualGeometry.World.PlanetCpuBuildBackend observedBackend;private bool observedAsyncFrames;private int observedPreparedFrames,observedFrameFailures,observedBurstCompleted;
        private RequiredGeometryDiagnostic cachedRequiredGeometry;
        private string diagnosticBody,diagnosticStage;
        private double diagnosticProgress,diagnosticProgressSince;
        private bool diagnosticCaptureAttempted;
        private int width,height;
        private bool completed;

        /// <summary>出力先は既存受付が検査済みの空ディレクトリ。Cameraは現在の実描画解像度の記録だけに使う。</summary>
        internal SolarExplorationProfiler(string output,string id,string body,Camera camera){
            this.output=output;this.id=id;this.body=body;this.width=camera.scaledPixelWidth;this.height=camera.scaledPixelHeight;
            this.begin=this.previousReal=this.lastFlush=Time.realtimeSinceStartupAsDouble;
            this.previousCpuAvailable=this.processCpuAvailable=SolarProcessMemory.TryReadCpu(out this.previousCpu);
            this.processMemoryAvailable=SolarProcessMemory.TryRead(out var privateBytes,out var workingBytes);this.privateStart=this.privatePeak=privateBytes;this.workingStart=this.workingPeak=workingBytes;this.managedStart=this.managedPeak=GC.GetTotalMemory(false);
            this.writer=new StreamWriter(Path.Combine(output,"profile.csv"),false,new UTF8Encoding(false),65536);
            this.writer.WriteLine("frame,realSeconds,wallFrameSeconds,simulationDt,body,stage,progress,progressDelta,rate,readyMotionSeconds,horizonSeconds,motionStatus,navigationReady,settled,drawn,notReady,pending,inFlight,built,evictions,poolCapacity,usedSlots,freeSlots,predictionCapacity,predictionOwned,predictedSelection,buildMs,selectMs,prepareMs,dropped,describeFailed,tileCount,tileUploads,tileEvictions,tilePredictionLimited,observedFrameSeconds,startupSeconds,intervalBody,intervalStage,intervalProgressDelta,requiredMissing,stopwatchTicks,gc0,gc1,gc2");
            this.writer.Flush();
            this.samples=new StreamWriter(Path.Combine(output,"profile-samples.csv"),false,new UTF8Encoding(false),65536);
            this.samples.WriteLine("frame,realSeconds,body,stage,seconds,required,missing,closureRequired,newSlots,selectionLimited,admissionLimited,tileRequired,tileMissing,tileCapacityLimited,ready,requiredPath");
            this.samples.Flush();
            this.prewarmEvents=new StreamWriter(Path.Combine(output,"prewarm-events.csv"),false,new UTF8Encoding(false));
            this.prewarmEvents.WriteLine("ticks,body,event");
            Omni.Streaming.LocalIoDispatcher.ResetPeak();
            if(VirtualGeometry.World.PlanetCellNativeBuild.OwnerCount==0)VirtualGeometry.World.PlanetCellNativeBuild.ResetPeak();
            _=VirtualGeometry.World.PlanetCellBurstKernel.RingMarker;_=VirtualGeometry.World.PlanetCellBurstKernel.AssembleMarker;
            this.jobRingRecorder=ProfilerRecorder.StartNew(ProfilerCategory.Scripts,"Omni.Terrain.Job.Ring",8192);
            this.jobAssembleRecorder=ProfilerRecorder.StartNew(ProfilerCategory.Scripts,"Omni.Terrain.Job.Assemble",8192);
            _=VirtualGeometry.World.PlanetCellBurstKernel.DetailMarker;this.jobDetailRecorder=ProfilerRecorder.StartNew(ProfilerCategory.Scripts,"Omni.Terrain.Job.HeightDetail",8192);
            this.processMarkerNames.AddRange(VirtualGeometry.World.PlanetTerrainGenerationMarkers.Names);this.processMarkerNames.Add("Omni.Streaming.Tick");this.processMarkerNames.AddRange(SolarExecutionMarkers.Names);
            foreach(string name in this.processMarkerNames)this.processRecorders.Add(ProfilerRecorder.StartNew(ProfilerCategory.Scripts,name,8192));
            this.generationTiming=new StreamWriter(Path.Combine(output,"generation-timing.csv"),false,new UTF8Encoding(false));
            this.frameTiming=new StreamWriter(Path.Combine(output,"generation-frame-timing.csv"),false,new UTF8Encoding(false));this.frameTiming.WriteLine("frame,realSeconds,available,cpuFrameMs,gpuFrameMs,processPrivateBytes,processWorkingSetBytes,managedBytes,processCpuAvailable,processCpuDeltaMs,effectiveCpuCores");
            this.generationTiming.WriteLine("frame,realSeconds,body,queries,ready,notProvided,pending,budgetSkipped,mainBuilds,inputReadMs,inputValidationMs,mainMathMs,workerStarts,workerQueueMs,workerSampleMs,workerMathMs,nativeSubmitted,nativeCompleted,nativeDiscarded,nativeBurst,nativeAdmissionWaits,nativeRecoveryMs,nativePayloadBytes,cellBudgetWaitMs,cellDataWaitMs,cellAdmissionWaitMs,cellUnclassifiedWaitMs,cellWaitingCount,uniqueGeneratedCells,repeatedGeneratedCells,queuedWorkerCells,cancelledWorkerCells,nativeProviderSubmitted");
        }

        /// <summary>同じCamera描画終了時の数値を追記する。経路進行または必須不足数の最良値が30秒改善しなければtrue。</summary>
        internal bool Record(SolarSystemDirector director,SolarSurfaceController surface,Camera camera){
            var observedTerrain=surface!=null?surface.Terrain:null;
            if(observedTerrain!=null){this.observedBackend=observedTerrain.CpuBuildBackend;this.observedAsyncFrames=observedTerrain.UseAsyncFramePreparation;this.observedPreparedFrames=Math.Max(this.observedPreparedFrames,observedTerrain.FramePreparationCompleted);this.observedFrameFailures=Math.Max(this.observedFrameFailures,observedTerrain.FramePreparationFailures);this.observedBurstCompleted=Math.Max(this.observedBurstCompleted,observedTerrain.NativeBurstCompleted);}
            this.lastSurface=surface;this.lastCamera=camera;this.lastFov=camera.fieldOfView;this.lastExplorationFailure=director.ExplorationFailure;
            this.lastAltitude=SolarSystemMath.Difference(director.CameraController.Position,director.Position(director.ExplorationBody)).Length-director.Radius(director.ExplorationBody);this.DrainPrewarmEvents();
            double now=Time.realtimeSinceStartupAsDouble,elapsed=now-this.begin,observedDt=now-this.previousReal;
            bool cpuAvailable=SolarProcessMemory.TryReadCpu(out double cpuNow);double cpuDelta=cpuAvailable&&this.previousCpuAvailable?Math.Max(0,cpuNow-this.previousCpu):0,cpuCores=observedDt>0?cpuDelta/observedDt:0;
            this.processCpuAvailable|=cpuAvailable;this.previousCpuAvailable=cpuAvailable;if(cpuAvailable)this.previousCpu=cpuNow;this.totalCpu+=cpuDelta;this.peakCpuCores=Math.Max(this.peakCpuCores,cpuCores);
            string bodyName=director.ExplorationBody.ToString(),stageName=director.ExplorationStage;
            bool same=this.current!=null&&this.current.body==bodyName&&this.current.stage==stageName;
            bool first=this.current==null;
            double dt=first?0:observedDt,progress=director.ExplorationProgressSeconds;
            double advance=same?Math.Max(0,progress-this.previousProgress):0;
            Stage interval=this.current;
            if(first){this.startupSeconds=elapsed;this.width=camera.scaledPixelWidth;this.height=camera.scaledPixelHeight;}
            else if(!same)advance=Math.Max(0,StageDuration(interval.stage)-this.previousProgress);
            // Updateで段階が切り替わったフレームのdtは、完了した前段階へ配る。
            // 最初の描画までの時間はstartupとし、frame percentileと段階時間から除外する。
            if(interval!=null){
                interval.frames++;interval.endSeconds=elapsed;interval.wallSeconds=elapsed-interval.startSeconds;interval.pathSeconds+=advance;interval.processCpuSeconds+=cpuDelta;
                if(advance<=1e-9)interval.stoppedSeconds+=dt;
                if(dt>0){this.frameTimes.Add(dt*1000);interval.frameTimes.Add(dt*1000);}
            }
            if(!same){
                this.current=new Stage{body=bodyName,stage=stageName,startSeconds=elapsed,endSeconds=elapsed};this.stages.Add(this.current);
            }
            var terrain=surface.Terrain;var readiness=surface.Readiness;
            if(surface.RequiredPreparationBody==director.ExplorationBody&&surface.RequiredPreparationLatencySeconds>=0){this.current.requiredPreparationAvailable=true;this.current.requiredPreparationSeconds=surface.RequiredPreparationLatencySeconds;}
            if(stageName=="Observe"&&terrain!=null&&SolarSurfaceCatalog.TryGet(director.ExplorationBody,out var definition)){
                var local=director.BodyToWorld(director.ExplorationBody).Transposed*SolarSystemMath.Difference(director.CameraController.Position,director.Position(director.ExplorationBody));
                var point=SolarSystemMath.Vector(local.Normalized*definition.ReferenceRadiusMeters);
                if(terrain.TrySampleMeshHeight(in point,definition.MaximumLevel,true,out double meshHeight)){
                    double clearance=local.Length-definition.ReferenceRadiusMeters-meshHeight;
                    if(!this.current.groundClearanceAvailable)this.current.groundClearanceMin=this.current.groundClearanceMax=clearance;
                    else{this.current.groundClearanceMin=Math.Min(this.current.groundClearanceMin,clearance);this.current.groundClearanceMax=Math.Max(this.current.groundClearanceMax,clearance);}
                    this.current.groundClearanceAvailable=true;
                }
            }
            uint timings=0;if(FrameTimingManager.IsFeatureEnabled()){FrameTimingManager.CaptureFrameTimings();timings=FrameTimingManager.GetLatestTimings(1,this.frameTimingBuffer);}this.frameTimingAvailable|=timings>0;
            bool memory=SolarProcessMemory.TryRead(out long privateBytes,out long workingBytes);this.processMemoryAvailable|=memory;long managedBytes=GC.GetTotalMemory(false);this.privatePeak=Math.Max(this.privatePeak,privateBytes);this.workingPeak=Math.Max(this.workingPeak,workingBytes);this.managedPeak=Math.Max(this.managedPeak,managedBytes);
            this.frameTiming.WriteLine(FormattableString.Invariant($"{Time.frameCount},{elapsed:R},{timings>0},{(timings>0?this.frameTimingBuffer[0].cpuFrameTime:-1):R},{(timings>0?this.frameTimingBuffer[0].gpuFrameTime:-1):R},{privateBytes},{workingBytes},{managedBytes},{cpuAvailable},{cpuDelta*1000:R},{cpuCores:R}"));
            if(terrain!=null){terrain.GenerationDiagnosticsEnabled=true;this.generationTiming.WriteLine(FormattableString.Invariant($"{Time.frameCount},{elapsed:R},{bodyName},")+terrain.GenerationTimingCsv());}
            int pending=terrain!=null?terrain.PendingGeneration:0,flight=terrain!=null?terrain.CellsInFlight:0,owned=terrain!=null?terrain.PredictionOwnedCells:0,free=terrain!=null?terrain.FreeSlots:0;
            int requiredMissing=this.WriteSamples(surface,elapsed,bodyName,stageName);
            bool stalled=this.stall.Observe(now,bodyName,stageName,progress,requiredMissing,surface.ReadyMotionSeconds);
            this.CacheRequiredGeometryDiagnostic(now,bodyName,stageName,progress,requiredMissing);
            var tiles=terrain!=null?terrain.GetComponent<VirtualGeometry.Streaming.StreamedTerrainConnector>()?.Tiles:null;
            this.writer.WriteLine(FormattableString.Invariant($"{Time.frameCount},{elapsed:R},{dt:R},{director.CameraDeltaSeconds:R},{bodyName},{stageName},{progress:R},{(same?advance:0):R},{surface.Rate:R},{surface.ReadyMotionSeconds:R},{surface.HorizonSeconds:R},{Csv(surface.MotionStatus)},{readiness.NavigationReady},{surface.Settled},{readiness.Drawn},{readiness.Unavailable},{pending},{flight},{(terrain!=null?terrain.BuiltCells:0)},{(terrain!=null?terrain.Evictions:0)},{(terrain!=null?terrain.PoolCapacity:0)},{(terrain!=null?terrain.UsedSlots:0)},{free},{(terrain!=null?terrain.PredictionCapacity:0)},{owned},{(terrain!=null?terrain.PredictedSelection.Count:0)},{(terrain!=null?terrain.LastFrameBuildMilliseconds:0):R},{(terrain!=null?terrain.LastSelectMilliseconds:0):R},{(terrain!=null?terrain.LastPrepareMilliseconds:0):R},{readiness.Dropped},{readiness.DescribeFailed},{(tiles!=null?tiles.Cache.Count:0)},{(tiles!=null?tiles.Cache.Uploads:0)},{(tiles!=null?tiles.Cache.Evictions:0)},{(tiles!=null&&tiles.PredictionBudgetLimited)},{observedDt:R},{(first?elapsed:0):R},{interval?.body??bodyName},{interval?.stage??stageName},{advance:R},{requiredMissing},{System.Diagnostics.Stopwatch.GetTimestamp()},{GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}"));
            this.frames++;this.previousProgress=progress;this.previousReal=now;
            if(now-this.lastFlush>=2){this.writer.Flush();this.samples.Flush();this.generationTiming.Flush();this.lastFlush=now;}
            return stalled;
        }

        /// <summary>成功・失敗・中断を区別してCSVを閉じ、同じRunの段階別集計を保存する。</summary>
        internal void Complete(int code,string reason,int visited){
            if(this.completed)return;this.completed=true;
            // LiveCheckのCancelMotion/Play終了より前に、最後に描画した地表の未完仕事だけを保存する。
            string diagnosticError=null;
            if(code!=0){try{this.WriteRequiredGeometryDiagnostic(reason);}catch(Exception error){diagnosticError=error.ToString();}}
            SolarStreamingTrace.Save(this.output);
            File.WriteAllText(Path.Combine(this.output,"local-io-summary.json"),FormattableString.Invariant($"{{\"completed\":{Omni.Streaming.LocalIoDispatcher.CompletedOperations-this.ioCompletedStart},\"failed\":{Omni.Streaming.LocalIoDispatcher.FailedOperations-this.ioFailedStart},\"skippedCacheWrites\":{Omni.Streaming.LocalIoDispatcher.SkippedCacheWrites-this.ioSkippedStart},\"peakReservedBytes\":{Omni.Streaming.LocalIoDispatcher.PeakReservedBytes},\"pendingBytesAtTourEnd\":{Omni.Streaming.LocalIoDispatcher.ReservedBytes}}}"));
            this.DrainPrewarmEvents();this.prewarmEvents.Dispose();this.generationTiming.Dispose();this.frameTiming.Dispose();
            try{
                var timing=new JobTimingSummary{nativePeakPayloadBytes=VirtualGeometry.World.PlanetCellNativeBuild.PeakPayloadBytes,available=this.jobRingRecorder.Valid&&this.jobAssembleRecorder.Valid,wrapped=this.jobRingRecorder.WrappedAround||this.jobAssembleRecorder.WrappedAround,unit=this.jobRingRecorder.UnitType.ToString()};
                if(timing.available){foreach(var sample in this.jobRingRecorder.ToArray()){timing.ringNanoseconds+=sample.Value;timing.ringCalls+=sample.Count;}foreach(var sample in this.jobAssembleRecorder.ToArray()){timing.assembleNanoseconds+=sample.Value;timing.assembleCalls+=sample.Count;}}
                if(this.jobDetailRecorder.Valid){foreach(var sample in this.jobDetailRecorder.ToArray()){timing.detailNanoseconds+=sample.Value;timing.detailCalls+=sample.Count;}}
                File.WriteAllText(Path.Combine(this.output,"generation-job-markers.json"),JsonUtility.ToJson(timing,true),new UTF8Encoding(false));
            }finally{this.jobRingRecorder.Dispose();this.jobAssembleRecorder.Dispose();this.jobDetailRecorder.Dispose();}
            try{
                var timings=new List<ProcessTiming>();int index=0;
                foreach(var recorder in this.processRecorders){
                    string name=this.processMarkerNames[index++];
                    var timing=new ProcessTiming{name=name,available=recorder.Valid,wrapped=recorder.WrappedAround};
                    if(recorder.Valid){timing.unit=recorder.UnitType.ToString();foreach(var sample in recorder.ToArray()){timing.nanoseconds+=sample.Value;timing.calls+=sample.Count;}}
                    timings.Add(timing);
                }
                File.WriteAllText(Path.Combine(this.output,"generation-process-markers.json"),JsonUtility.ToJson(new ProcessTimings{processes=timings.ToArray()},true),new UTF8Encoding(false));
            }finally{foreach(var recorder in this.processRecorders)recorder.Dispose();this.processRecorders.Clear();}
            if(this.lastSurface!=null&&this.lastSurface.Terrain!=null)this.lastSurface.Terrain.GenerationDiagnosticsEnabled=false;
            this.writer.Dispose();this.samples.Dispose();double stopped=0,measured=0;
            foreach(var stage in this.stages){stage.frameMedianMs=Percentile(stage.frameTimes,.5);stage.frameP95Ms=Percentile(stage.frameTimes,.95);stopped+=stage.stoppedSeconds;measured+=stage.wallSeconds;}
            var summary=new Summary{id=this.id,requestedBody=this.body,reason=reason,exitCode=code,visited=visited,frames=this.frames,width=this.width,height=this.height,
                terrainBackend=this.observedBackend.ToString(),asyncFramePreparation=this.observedAsyncFrames,framePreparationCompleted=this.observedPreparedFrames,framePreparationFailures=this.observedFrameFailures,nativeBurstCompleted=this.observedBurstCompleted,
                processPrivateStartBytes=this.privateStart,processPrivatePeakBytes=this.privatePeak,processWorkingSetStartBytes=this.workingStart,processWorkingSetPeakBytes=this.workingPeak,managedStartBytes=this.managedStart,managedPeakBytes=this.managedPeak,frameTimingAvailable=this.frameTimingAvailable,processMemoryAvailable=this.processMemoryAvailable,
                requiredGeometryDiagnosticError=diagnosticError,explorationFailure=this.lastExplorationFailure,cameraFieldOfView=this.lastFov,altitudeAboveReference=this.lastAltitude,
                processCpuAvailable=this.processCpuAvailable,processCpuSeconds=this.totalCpu,meanProcessCpuCores=this.totalCpu/Math.Max(1e-9,this.previousReal-this.begin),peakProcessCpuCores=this.peakCpuCores,logicalProcessors=Environment.ProcessorCount,jobWorkers=Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount,
                unity=Application.unityVersion,graphics=SystemInfo.graphicsDeviceType+" "+SystemInfo.graphicsDeviceName,realSeconds=Time.realtimeSinceStartupAsDouble-this.begin,
                startupSeconds=this.startupSeconds,measuredSeconds=measured,finalizationSeconds=Math.Max(0,Time.realtimeSinceStartupAsDouble-this.previousReal),
                stoppedSeconds=stopped,frameMedianMs=Percentile(this.frameTimes,.5),frameP95Ms=Percentile(this.frameTimes,.95),stages=this.stages.ToArray()};
            File.WriteAllText(Path.Combine(this.output,"profile-summary.json"),JsonUtility.ToJson(summary,true),new UTF8Encoding(false));
        }
        /// <summary>同じ経路位置で15秒停止した時点を一度保持し、RuntimeのCancelMotionが予約を消しても証跡を残す。</summary>
        private void CacheRequiredGeometryDiagnostic(double now,string body,string stage,double progress,int requiredMissing){
            if(this.diagnosticBody!=body||this.diagnosticStage!=stage||Math.Abs(progress-this.diagnosticProgress)>1e-9){
                this.diagnosticBody=body;this.diagnosticStage=stage;this.diagnosticProgress=progress;this.diagnosticProgressSince=now;
                this.cachedRequiredGeometry=null;this.diagnosticCaptureAttempted=false;
            }
            if(!this.diagnosticCaptureAttempted&&requiredMissing>0&&now-this.diagnosticProgressSince>=15){
                this.diagnosticCaptureAttempted=true;
                this.cachedRequiredGeometry=this.CaptureRequiredGeometryDiagnostic("required path stayed at the same progress for 15 seconds",progress);
                this.cachedRequiredGeometry.cachedBeforeCompletion=true;
            }
        }
        private void DrainPrewarmEvents(){
            if(this.lastSurface==null)return;
            while(this.lastSurface.Prewarm.Events.TryDequeue(out var item))this.prewarmEvents.WriteLine(FormattableString.Invariant($"{item.Ticks},{item.Body},{item.Kind}"));
            this.prewarmEvents.Flush();
        }
        /// <summary>失敗時の一度だけ、停止中のスナップショットを優先して同じRunへ保存する。</summary>
        private void WriteRequiredGeometryDiagnostic(string reason){
            var diagnostic=this.cachedRequiredGeometry??this.CaptureRequiredGeometryDiagnostic(reason,this.previousProgress);
            diagnostic.reason=reason;
            File.WriteAllText(Path.Combine(this.output,"required-geometry-diagnostic.json"),JsonUtility.ToJson(diagnostic,true),new UTF8Encoding(false));
        }
        /// <summary>取得要求やpinを作らない固定名の読み取りだけで、必須生成の状態をメモリへ写す。</summary>
        private RequiredGeometryDiagnostic CaptureRequiredGeometryDiagnostic(string reason,double progress){
            var errors=new List<string>();
            var diagnostic=new RequiredGeometryDiagnostic{id=this.id,body=this.current?.body,stage=this.current?.stage,reason=reason,
                capturedRealSeconds=Time.realtimeSinceStartupAsDouble-this.begin,capturedProgressSeconds=progress,cameraFieldOfView=this.lastFov,altitudeAboveReference=this.lastAltitude};
            var cells=new List<RequiredGeometryCell>();
            try{
                var terrain=this.lastSurface!=null?this.lastSurface.Terrain:null;
                if(terrain==null){errors.Add("last recorded surface terrain is unavailable");}
                else{
                    diagnostic.available=true;
                    object source=terrain.GetComponent<VirtualGeometry.Streaming.StreamedTerrainConnector>()?.Source;
                    diagnostic.terrainType=terrain.GetType().FullName;diagnostic.sourceType=source?.GetType().FullName;
                    diagnostic.gridQuads=DiagnosticInt(terrain,"GridQuads",errors);diagnostic.builtCells=DiagnosticInt(terrain,"BuiltCells",errors);
                    diagnostic.failedCells=DiagnosticInt(terrain,"FailedCells",errors);diagnostic.unavailableCells=DiagnosticInt(terrain,"UnavailableCells",errors);
                    diagnostic.pendingGeneration=DiagnosticInt(terrain,"PendingGeneration",errors);diagnostic.cellsInFlight=DiagnosticInt(terrain,"CellsInFlight",errors);
                    diagnostic.poolCapacity=DiagnosticInt(terrain,"PoolCapacity",errors);diagnostic.usedSlots=DiagnosticInt(terrain,"UsedSlots",errors);diagnostic.freeSlots=DiagnosticInt(terrain,"FreeSlots",errors);
                    diagnostic.packedTerrain=DiagnosticValue(terrain,"PackedTerrain",errors) is bool packed&&packed;
                    diagnostic.packedVertexStorageActive=DiagnosticValue(terrain,"PackedVertexStorageActive",errors) is bool active&&active;
                    diagnostic.packedStorageReason=DiagnosticValue(terrain,"PackedStorageReason",errors) as string;
                    diagnostic.lastError=DiagnosticValue(terrain,"LastError",errors) as string;
                    diagnostic.terrainExactSlotsUsed=DiagnosticInt(terrain,"TerrainExactSlotsUsed",errors);diagnostic.exactTerrainSlots=DiagnosticInt(terrain,"ExactTerrainSlots",errors);
                    diagnostic.sourceMaximumLevel=DiagnosticInt(source,"MaximumLevel",errors);diagnostic.sourcePinnedCount=DiagnosticInt(source,"PinnedCount",errors);
                    diagnostic.sourceMaximumPinned=DiagnosticInt(source,"MaximumPinned",errors);diagnostic.sourcePendingQueries=DiagnosticInt(source,"PendingQueries",errors);
                    diagnostic.sourceReadyQueries=DiagnosticInt(source,"ReadyQueries",errors);diagnostic.sourceUnavailableQueries=DiagnosticInt(source,"UnavailableQueries",errors);
                    object wanted=DiagnosticValue(terrain,"requiredWanted",errors),selection=DiagnosticValue(terrain,"requiredSelection",errors);
                    object owned=DiagnosticValue(terrain,"predictionOwned",errors),pinned=DiagnosticValue(terrain,"pinned",errors),path=DiagnosticValue(terrain,"pinnedPath",errors);
                    object drawSet=DiagnosticValue(terrain,"drawSet",errors);object[] arguments={this.lastCamera,null};
                    if(drawSet!=null&&drawSet.GetType().GetMethod("TryGetExisting").Invoke(drawSet,arguments) is bool found&&found&&DiagnosticValue(arguments[1],"Output",errors) is IEnumerable currentKeys){
                        diagnostic.currentSelectionLevels=new int[63];var leaves=selection as ISet<VirtualGeometry.World.PlanetCellKey>;
                        foreach(object value in currentKeys)if(value is VirtualGeometry.World.PlanetCellKey key){diagnostic.currentSelected++;diagnostic.currentSelectionLevels[key.Level]++;if(leaves!=null&&leaves.Contains(key))diagnostic.currentRequiredLeafOverlap++;}
                    }
                    diagnostic.requiredWantedCount=DiagnosticInt(wanted,"Count",errors);diagnostic.requiredSelectionCount=DiagnosticInt(selection,"Count",errors);
                    diagnostic.predictionOwnedCount=DiagnosticInt(owned,"Count",errors);diagnostic.pinnedCount=DiagnosticInt(pinned,"Count",errors);diagnostic.pinnedPathCount=DiagnosticInt(path,"Count",errors);
                    var slots=DiagnosticValue(terrain,"slotByKey",errors) as IDictionary;
                    var pending=DiagnosticValue(terrain,"pending",errors) as IList;diagnostic.pendingCount=pending?.Count??-1;
                    var vertices=DiagnosticValue(terrain,"slotVertices",errors) as Array;
                    var built=DiagnosticValue(terrain,"builtVersion",errors) as Array;var versions=DiagnosticValue(terrain,"slotVersion",errors) as Array;
                    if(wanted is IEnumerable keys){foreach(object key in keys){
                        int slot=slots!=null&&slots.Contains(key)?Convert.ToInt32(slots[key],CultureInfo.InvariantCulture):-1;
                        bool slotReady=slot>=0&&DiagnosticCall(terrain,"IsReady",typeof(int),slot,errors) is bool ready&&ready;
                        bool keyReady=slot>=0&&DiagnosticCall(terrain,"IsReady",key.GetType().MakeByRefType(),key,errors) is bool complete&&complete;
                        if(keyReady)continue;
                        object vertexArray=DiagnosticArrayValue(vertices,slot);
                        cells.Add(new RequiredGeometryCell{key=key.ToString(),face=DiagnosticInt(key,"Face",errors),level=DiagnosticInt(key,"Level",errors),
                            x=Convert.ToString(DiagnosticValue(key,"X",errors),CultureInfo.InvariantCulture),y=Convert.ToString(DiagnosticValue(key,"Y",errors),CultureInfo.InvariantCulture),
                            slot=slot,pendingIndex=slot>=0?(pending?.IndexOf(slot)??-1):-1,slotReady=slotReady,keyReady=keyReady,
                            generationInputReady=slot>=0&&DiagnosticCall(terrain,"IsGenerationInputReady",typeof(int),slot,errors) is bool input&&input,
                            slotVertexCount=vertexArray is Array array?array.Length:-1,builtVersion=DiagnosticArrayInt(built,slot),slotVersion=DiagnosticArrayInt(versions,slot),
                            predictionOwned=DiagnosticContains(owned,key,errors),pinned=DiagnosticContains(pinned,key,errors),pinnedPath=DiagnosticContains(path,key,errors),requiredSelection=DiagnosticContains(selection,key,errors),
                            sourcePredictionStatus=Convert.ToString(DiagnosticCall(source,"PredictionStatus",key.GetType().MakeByRefType(),key,errors),CultureInfo.InvariantCulture)});
                    }}
                }
            }catch(Exception error){errors.Add(error.ToString());}
            diagnostic.notReadyRequired=cells.ToArray();diagnostic.readErrors=errors.ToArray();
            if(errors.Count>0){diagnostic.available=false;diagnostic.error=string.Join("\n",errors);}
            return diagnostic;
        }
        // 継承元private fieldも固定名でたどる。未知のmemberや呼出し失敗は診断へ残し、生成APIへ代替しない。
        private static object DiagnosticValue(object target,string name,List<string> errors){
            if(target==null)return null;
            try{for(Type type=target.GetType();type!=null;type=type.BaseType){
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
                var field=type.GetField(name,flags);if(field!=null)return field.GetValue(target);
                var property=type.GetProperty(name,flags);if(property!=null)return property.GetValue(target);
            }errors.Add(target.GetType().FullName+"."+name+" missing");}
            catch(Exception error){errors.Add(name+": "+error.GetBaseException().Message);}return null;
        }
        private static int DiagnosticInt(object target,string name,List<string> errors){object value=DiagnosticValue(target,name,errors);return value==null?-1:Convert.ToInt32(value,CultureInfo.InvariantCulture);}
        private static object DiagnosticCall(object target,string name,Type parameter,object argument,List<string> errors){
            if(target==null)return null;
            try{for(Type type=target.GetType();type!=null;type=type.BaseType){
                var method=type.GetMethod(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly,null,new[]{parameter},null);
                if(method!=null)return method.Invoke(target,new[]{argument});
            }errors.Add(target.GetType().FullName+"."+name+" missing");}
            catch(Exception error){errors.Add(name+": "+error.GetBaseException().Message);}return null;
        }
        private static bool DiagnosticContains(object collection,object key,List<string> errors)=>DiagnosticCall(collection,"Contains",key.GetType(),key,errors) is bool contains&&contains;
        private static object DiagnosticArrayValue(Array array,int slot)=>array!=null&&slot>=0&&slot<array.Length?array.GetValue(slot):null;
        private static int DiagnosticArrayInt(Array array,int slot){object value=DiagnosticArrayValue(array,slot);return value==null?-1:Convert.ToInt32(value,CultureInfo.InvariantCulture);}
        // 公開診断が無い旧Runtimeも計測できる。反射対象は固定名に限定し、member探索は一度だけ行う。
        private int WriteSamples(SolarSurfaceController surface,double elapsed,string bodyName,string stageName){
            if(MotionSamples==null||!(MotionSamples.GetValue(surface) is IEnumerable entries))return -1;
            int worstMissing=-1;
            int sampleIndex=0;
            int activeStart=Convert.ToInt32(typeof(SolarSurfaceController).GetProperty("RequiredObservationStart")?.GetValue(surface)??0,CultureInfo.InvariantCulture);
            foreach(var sample in entries){
                if(sample==null)continue;
                if(sampleMembers==null){
                    Type type=sample.GetType();sampleMembers=new MemberInfo[SampleNames.Length];
                    for(int i=0;i<SampleNames.Length;i++)sampleMembers[i]=(MemberInfo)type.GetField(SampleNames[i])??type.GetProperty(SampleNames[i]);
                }
                this.samples.Write(FormattableString.Invariant($"{Time.frameCount},{elapsed:R},{bodyName},{stageName}"));
                foreach(var member in sampleMembers){
                    object value=member is FieldInfo field?field.GetValue(sample):member is PropertyInfo property?property.GetValue(sample):null;
                    this.samples.Write(',');this.samples.Write(Convert.ToString(value,CultureInfo.InvariantCulture));
                }
                this.samples.WriteLine();
                if(sampleIndex++>=activeStart&&ReadSampleMember(sample,11) is bool required&&required){
                    // 地形と色のどちらかの不足が減れば、必須経路の完成へ近づいた証拠になる。
                    int missing=Convert.ToInt32(ReadSampleMember(sample,2)??0,CultureInfo.InvariantCulture)+Convert.ToInt32(ReadSampleMember(sample,8)??0,CultureInfo.InvariantCulture);
                    worstMissing=Math.Max(worstMissing,missing);
                }
            }
            return worstMissing;
        }
        private static object ReadSampleMember(object sample,int index)=>sampleMembers[index] is FieldInfo field?field.GetValue(sample):sampleMembers[index] is PropertyInfo property?property.GetValue(sample):null;
        private static double StageDuration(string stage)=>stage=="Transfer"?SolarSystemDirector.ExplorationTransitSeconds:stage=="Descend"?SolarSystemDirector.ExplorationDescentSeconds:stage=="Depart"?SolarSystemDirector.ExplorationDepartureSeconds:stage=="Observe"?SolarSystemDirector.ExplorationObservationSeconds:
            stage=="SaturnRing"?SolarSystemDirector.ExplorationSaturnRingSeconds:
            // 最後の演出は1本の経路なので、進行秒数は全景・拡大・縮小を通して数える(各段階の終わりの時刻)。
            stage=="Overview"?SolarSystemDirector.ExplorationOverviewSeconds:stage=="Enlarge"?SolarSystemDirector.ExplorationOverviewSeconds+SolarSystemDirector.ExplorationEnlargeSeconds:stage=="Shrink"?SolarSystemDirector.ExplorationFinaleSeconds:0;
        private static string Csv(string value)=>"\""+(value??string.Empty).Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ")+"\"";
        private static double Percentile(List<double> values,double percentile){if(values.Count==0)return -1;values.Sort();return values[Math.Clamp((int)Math.Ceiling(percentile*values.Count)-1,0,values.Count-1)];}
    }
    /// <summary>経路と必須仕事の最良値の改善だけで停止時計を更新する。poolの入替振動には依存しない。</summary>
    internal sealed class SolarProfileStallClock{
        private string body,stage;
        private double progress,lastUseful,bestReady;
        private int bestMissing=int.MaxValue;
        /// <summary>nowは単調な実秒。requiredMissingが負なら旧RuntimeとしてreadySecondsの最良値を使う。</summary>
        internal bool Observe(double now,string body,string stage,double progress,int requiredMissing,double readySeconds){
            bool sameStage=this.body==body&&this.stage==stage;
            if(!sameStage||Math.Abs(progress-this.progress)>1e-9){
                bool advancedWithinStage=sameStage&&this.body!=null;
                this.body=body;this.stage=stage;this.progress=progress;this.lastUseful=now;this.bestMissing=int.MaxValue;this.bestReady=0;
                // 進展した描画rowの不足値は完了した前区間。次の同progress rowで新区間の基準を作る。
                if(advancedWithinStage)return false;
            }
            if(requiredMissing>=0){
                if(requiredMissing<this.bestMissing){this.bestMissing=requiredMissing;this.lastUseful=now;}
            }else if(readySeconds>this.bestReady+1e-9){this.bestReady=readySeconds;this.lastUseful=now;}
            return now-this.lastUseful>=30;
        }
    }

}
