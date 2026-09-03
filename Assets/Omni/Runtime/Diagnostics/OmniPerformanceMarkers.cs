using Unity.Profiling;

namespace Omni.Diagnostics{
    /// <summary>
    /// Logical、Radial、Galaxyのホットパスで共有する低オーバーヘッドのProfilerマーカーです。
    /// </summary>
    /// <remarks>
    /// 利用側では<c>using(OmniPerformanceMarkers.GalaxyDirector.Auto())</c>のように
    /// AutoScopeを使います。AutoScopeは値型のため、Profiler有効時にもGCを発生させません。
    /// </remarks>
    public static class OmniPerformanceMarkers{
        /// <summary>
        /// LogicalTransformのWorld変換・親子合成を計測します。
        /// </summary>
        public static readonly ProfilerMarker LogicalTransformWorld=
            new ProfilerMarker("Omni.Logical.Transform.World");

        /// <summary>
        /// Logical poseから描画姿勢を組み立てる処理を計測します。
        /// </summary>
        public static readonly ProfilerMarker LogicalRenderPose=
            new ProfilerMarker("Omni.Logical.RenderPose");

        /// <summary>
        /// Radial CameraのLogical相対値と描画パラメータの準備を計測します。
        /// </summary>
        public static readonly ProfilerMarker RadialCameraPreparation=
            new ProfilerMarker("Omni.Radial.Camera.Prepare");

        /// <summary>Camera描画前に前viewの一時状態を復元する処理を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraFrameReset=
            new ProfilerMarker("Omni.Radial.Camera.FrameReset");

        /// <summary>Camera、Radial driver、Logical Scene View文脈の解決を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraContextResolve=
            new ProfilerMarker("Omni.Radial.Camera.ContextResolve");

        /// <summary>Camera投影、clip、カリング、camera-relative frame準備を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraProjection=
            new ProfilerMarker("Omni.Radial.Camera.Projection");

        /// <summary>投影開始時のnative状態復元とワープモード確定を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionSetup=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Setup");

        /// <summary>投影・clip・標準／Radialカリング状態の適用を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClip=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip");

        /// <summary>Projection Clip経路でUnity標準culling matrixへ戻す処理を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipReset=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Reset");

        /// <summary>Projection Clip経路で標準culling状態を診断へ記録する処理を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipNote=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Note");

        /// <summary>Projection Clipのnear/far上書き全体を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipUpdate=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Update");

        /// <summary>Projection Clip経路でLegacy culling抑止状態を解除する処理を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipClear=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Clear");

        /// <summary>Projection Clipが必要とするfar距離を常駐キャッシュから解決します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipRequirements=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Update.Requirements");

        /// <summary>論理Nearから安全なhardware nearを解決します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipNear=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Update.Near");

        /// <summary>Projection Clipの確定値を診断キャッシュへ記録します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipDiagnostics=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Update.Diagnostics");

        /// <summary>確定したProjection ClipをCameraへ適用または復元します。</summary>
        public static readonly ProfilerMarker RadialCameraProjectionClipApply=
            new ProfilerMarker("Omni.Radial.Camera.Projection.Clip.Update.Apply");

        /// <summary>Logical eyeからcamera-relative GPU frameを構築する処理を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraRelativeFrame=
            new ProfilerMarker("Omni.Radial.Camera.RelativeFrame");

        /// <summary>dirty対象、fallback分類、Material互換キャッシュの保守を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraTargetMaintenance=
            new ProfilerMarker("Omni.Radial.Camera.TargetMaintenance");

        /// <summary>BRGが参照するCamera別Radial View Snapshot公開を計測します。</summary>
        public static readonly ProfilerMarker RadialViewPublish=
            new ProfilerMarker("Omni.Radial.View.Publish");

        /// <summary>Radial View公開時のCamera EntityId取得を計測します。</summary>
        public static readonly ProfilerMarker RadialViewPublishIdentity=
            new ProfilerMarker("Omni.Radial.View.Publish.Identity");

        /// <summary>Radial View公開草案とCamera identityの検証を計測します。</summary>
        public static readonly ProfilerMarker RadialViewPublishValidation=
            new ProfilerMarker("Omni.Radial.View.Publish.Validation");

        /// <summary>Radial ViewのEntityIdを常駐ulong keyへ正規化します。</summary>
        public static readonly ProfilerMarker RadialViewPublishKeys=
            new ProfilerMarker("Omni.Radial.View.Publish.Keys");

        /// <summary>Radial Viewの常駐Entryと旧Camera mappingを検索します。</summary>
        public static readonly ProfilerMarker RadialViewPublishLookup=
            new ProfilerMarker("Omni.Radial.View.Publish.Lookup");

        /// <summary>Radial View Snapshotのrevision採番と常駐Entry更新を計測します。</summary>
        public static readonly ProfilerMarker RadialViewPublishSnapshot=
            new ProfilerMarker("Omni.Radial.View.Publish.Snapshot");

        /// <summary>Radial View mappingと世代正本のcommitを計測します。</summary>
        public static readonly ProfilerMarker RadialViewPublishCommit=
            new ProfilerMarker("Omni.Radial.View.Publish.Commit");

        /// <summary>LogicalScalar log2変換の最上位bit解決を計測します。</summary>
        public static readonly ProfilerMarker LogicalGetLog2HighestBit=
            new ProfilerMarker("Omni.Logical.GetLog2.HighestBit");

        /// <summary>LogicalScalar log2変換の仮数正規化を計測します。</summary>
        public static readonly ProfilerMarker LogicalGetLog2Scale=
            new ProfilerMarker("Omni.Logical.GetLog2.Scale");

        /// <summary>正規化済みLogicalScalarのfloat変換を計測します。</summary>
        public static readonly ProfilerMarker LogicalGetLog2Convert=
            new ProfilerMarker("Omni.Logical.GetLog2.Convert");

        /// <summary>正規化仮数から最終log2値を確定します。</summary>
        public static readonly ProfilerMarker LogicalGetLog2Finish=
            new ProfilerMarker("Omni.Logical.GetLog2.Finish");

        /// <summary>
        /// Radial描画のLogical AABB判定と可視集合の構築を計測します。
        /// </summary>
        public static readonly ProfilerMarker RadialCulling=
            new ProfilerMarker("Omni.Radial.Culling");

        /// <summary>
        /// Radial描画用のGPUグローバル値・バッファをバインドする処理を計測します。
        /// </summary>
        public static readonly ProfilerMarker RadialGlobalBindings=
            new ProfilerMarker("Omni.Radial.Render.Bindings");

        /// <summary>Radial対象一覧のdirty時再収集を計測します。</summary>
        public static readonly ProfilerMarker RadialTargetRefresh=
            new ProfilerMarker("Omni.Radial.Targets.Refresh");

        /// <summary>Camera別の互換対象判定と非表示化を計測します。</summary>
        public static readonly ProfilerMarker RadialCompatibility=
            new ProfilerMarker("Omni.Radial.Camera.Compatibility");

        /// <summary>Camera別Renderer走査全体を計測します。</summary>
        public static readonly ProfilerMarker RadialRendererTraversal=
            new ProfilerMarker("Omni.Radial.Camera.RendererTraversal");

        /// <summary>GPU変形後を包む保守Bounds構築を計測します。</summary>
        public static readonly ProfilerMarker RadialBoundsBuild=
            new ProfilerMarker("Omni.Radial.Camera.Bounds.Build");

        /// <summary>保守Boundsの厳密一致判定とRenderer適用を計測します。</summary>
        public static readonly ProfilerMarker RadialBoundsApply=
            new ProfilerMarker("Omni.Radial.Camera.Bounds.Apply");

        /// <summary>RendererのMaterialPropertyBlock read-modify-writeを計測します。</summary>
        public static readonly ProfilerMarker RadialPropertyBlock=
            new ProfilerMarker("Omni.Radial.Camera.PropertyBlock");

        /// <summary>Camera終了時の差分Bounds・可視状態・投影復元を計測します。</summary>
        public static readonly ProfilerMarker RadialCameraCleanup=
            new ProfilerMarker("Omni.Radial.Camera.Cleanup");

        /// <summary>互換警告をUnity Consoleへ通知する同期callbackを計測します。</summary>
        public static readonly ProfilerMarker RadialCompatibilityWarning=
            new ProfilerMarker("Omni.Radial.Compatibility.WarningCallback");

        /// <summary>Scene Viewの論理カメラ状態を正本から物理状態へ反映する処理です。</summary>
        public static readonly ProfilerMarker SceneViewNavigationCommit=
            new ProfilerMarker("Omni.SceneView.Navigation.Commit");

        /// <summary>Scene Viewの統一マウス操作ルーター全体です。</summary>
        public static readonly ProfilerMarker SceneViewNavigationGesture=
            new ProfilerMarker("Omni.SceneView.Navigation.Gesture");

        /// <summary>Navigator Overlayの座標・角度表示更新です。</summary>
        public static readonly ProfilerMarker SceneViewOverlayCoordinateRefresh=
            new ProfilerMarker("Omni.SceneView.Overlay.CoordinateRefresh");

        /// <summary>Navigator Overlayの投影方式表示更新です。</summary>
        public static readonly ProfilerMarker SceneViewOverlayProjectionRefresh=
            new ProfilerMarker("Omni.SceneView.Overlay.ProjectionRefresh");

        /// <summary>Navigator Overlayの選択・設定・外部状態表示更新です。</summary>
        public static readonly ProfilerMarker SceneViewOverlayExternalRefresh=
            new ProfilerMarker("Omni.SceneView.Overlay.ExternalRefresh");

        /// <summary>Profiler上のBounds Record生成数counter名です。</summary>
        public const string RadialBoundsRecordCreationsCounterName=
            "Omni.Radial.Bounds.RecordCreations";
        /// <summary>Profiler上のBounds native write数counter名です。</summary>
        public const string RadialBoundsWritesCounterName="Omni.Radial.Bounds.Writes";
        /// <summary>Profiler上のBounds write省略数counter名です。</summary>
        public const string RadialBoundsWriteSkipsCounterName="Omni.Radial.Bounds.WriteSkips";
        /// <summary>Profiler上のBounds復元数counter名です。</summary>
        public const string RadialBoundsRestoresCounterName="Omni.Radial.Bounds.Restores";
        /// <summary>Profiler上の互換警告callback数counter名です。</summary>
        public const string RadialWarningCallbacksCounterName=
            "Omni.Radial.Compatibility.WarningCallbacks";
        /// <summary>Profiler上のCamera別pose評価数counter名です。</summary>
        public const string RadialPoseEvaluatedCounterName=
            "Omni.Radial.Camera.PoseEvaluated";
        /// <summary>Profiler上のCamera別Renderer走査数counter名です。</summary>
        public const string RadialRendererTraversalCounterName=
            "Omni.Radial.Camera.RendererTraversal.Count";
        /// <summary>Profiler上のMaterialPropertyBlock write数counter名です。</summary>
        public const string RadialMpbWritesCounterName=
            "Omni.Radial.Camera.MpbWrites";
        /// <summary>Profiler上の保守Bounds構築数counter名です。</summary>
        public const string RadialBoundsBuildsCounterName=
            "Omni.Radial.Camera.BoundsBuilds";
        /// <summary>Profiler上の共有Unity Transform fast候補数counter名です。</summary>
        public const string RadialFastCandidatesCounterName=
            "Omni.Radial.Fast.Candidates";
        /// <summary>Profiler上のfast-path初回MPB/Bounds準備数counter名です。</summary>
        public const string RadialFastWarmupWritesCounterName=
            "Omni.Radial.Fast.WarmupWrites";
        /// <summary>Profiler上の精密per-Renderer fallback数counter名です。</summary>
        public const string RadialPreciseFallbackCounterName=
            "Omni.Radial.Camera.PreciseFallbacks";
        /// <summary>Profiler上のcamera共有packet write数counter名です。</summary>
        public const string RadialSharedPacketWritesCounterName=
            "Omni.Radial.Camera.SharedPacketWrites";

        private const ProfilerCounterOptions RadialCounterOptions=
            ProfilerCounterOptions.FlushOnEndOfFrame|
            ProfilerCounterOptions.ResetToZeroOnFlush;
        private static ProfilerCounterValue<int> s_RadialBoundsCachedRecords=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,"Omni.Radial.Bounds.CachedRecords",
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialBoundsActiveRecords=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,"Omni.Radial.Bounds.ActiveRecords",
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialBoundsRecordCreations=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialBoundsRecordCreationsCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialBoundsWrites=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialBoundsWritesCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialBoundsWriteSkips=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialBoundsWriteSkipsCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialBoundsRestores=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialBoundsRestoresCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialWarningCallbacks=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialWarningCallbacksCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialPoseEvaluated=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialPoseEvaluatedCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialRendererTraversal=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialRendererTraversalCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialMpbWrites=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialMpbWritesCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialBoundsBuilds=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialBoundsBuildsCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialFastCandidates=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialFastCandidatesCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialFastWarmupWrites=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialFastWarmupWritesCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialPreciseFallbacks=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialPreciseFallbackCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);
        private static ProfilerCounterValue<int> s_RadialSharedPacketWrites=
            new ProfilerCounterValue<int>(
                ProfilerCategory.Render,RadialSharedPacketWritesCounterName,
                ProfilerMarkerDataUnit.Count,RadialCounterOptions);

        /// <summary>1 view分のBounds処理量をProfiler counterへ加算します。</summary>
        internal static void PublishRadialBoundsWork(
            int cachedRecords,int activeRecords,int recordCreations,
            int boundsWrites,int boundsWriteSkips,int restores){
            s_RadialBoundsCachedRecords.Value=cachedRecords;
            s_RadialBoundsActiveRecords.Value=activeRecords;
            s_RadialBoundsRecordCreations.Value+=recordCreations;
            s_RadialBoundsWrites.Value+=boundsWrites;
            s_RadialBoundsWriteSkips.Value+=boundsWriteSkips;
            s_RadialBoundsRestores.Value+=restores;
        }

        /// <summary>Unity Consoleへ同期警告callbackを1回発行したことを記録します。</summary>
        internal static void NoteRadialCompatibilityWarningCallback(){
            s_RadialWarningCallbacks.Value++;
        }

        /// <summary>1 Camera分のRenderer処理量をProfiler counterへ加算します。</summary>
        internal static void PublishRadialCameraWork(
            int poseEvaluated,int materialPropertyBlockWrites,int boundsBuilds,
            int preciseFallbacks=0,int sharedPacketWrites=0){
            s_RadialPoseEvaluated.Value+=poseEvaluated;
            // Cameraごとにprecise対象へ実際に入った数を走査数として記録します。
            // BRGでLegacy対象が空なら0になり、見かけのmarker時間だけではなく
            // 禁止されたRenderer全走査の有無をPlayer測定へ渡せます。
            s_RadialRendererTraversal.Value+=poseEvaluated;
            s_RadialMpbWrites.Value+=materialPropertyBlockWrites;
            s_RadialBoundsBuilds.Value+=boundsBuilds;
            s_RadialPreciseFallbacks.Value+=preciseFallbacks;
            s_RadialSharedPacketWrites.Value+=sharedPacketWrites;
        }

        /// <summary>dirty refreshで確定したfast候補数と初回準備write数を公開します。</summary>
        internal static void PublishRadialFastPathWork(int candidates,int warmupWrites){
            s_RadialFastCandidates.Value=candidates;
            s_RadialFastWarmupWrites.Value+=warmupWrites;
        }


        /// <summary>
        /// Saturnの純粋なSequenceTime評価とFrameState生成を計測します。
        /// </summary>
        public static readonly ProfilerMarker SaturnSequenceEvaluation=
            new ProfilerMarker("Omni.Saturn.Sequence.Evaluate");

        /// <summary>
        /// Saturnの時間窓epochセル索引の直接再構築を計測します。
        /// </summary>
        public static readonly ProfilerMarker SaturnEpochRebuild=
            new ProfilerMarker("Omni.Saturn.Epoch.Rebuild");

        /// <summary>
        /// Saturn BRGのカメラ別可視粒子判定を計測します。
        /// </summary>
        public static readonly ProfilerMarker SaturnBatchCulling=
            new ProfilerMarker("Omni.Saturn.BRG.Culling");

        /// <summary>
        /// Saturn BRGのinstance data書き込みを計測します。
        /// </summary>
        public static readonly ProfilerMarker SaturnInstanceWrite=
            new ProfilerMarker("Omni.Saturn.BRG.InstanceWrite");

        /// <summary>
        /// Galaxy Directorによるショット評価・カメラ制御を計測します。
        /// </summary>
        public static readonly ProfilerMarker GalaxyDirector=
            new ProfilerMarker("Omni.Galaxy.Director");
        /// <summary>GalaxyのApplyCamera全体を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplyCamera=
            new ProfilerMarker("Omni.Galaxy.Director.ApplyCamera");
        /// <summary>対象天体のLogical位置解決を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplyCameraResolveTarget=
            new ProfilerMarker("Omni.Galaxy.Director.ApplyCamera.ResolveTarget");
        /// <summary>カメラLogical姿勢の構築を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplyCameraBuildLogicalPose=
            new ProfilerMarker("Omni.Galaxy.Director.ApplyCamera.BuildLogicalPose");
        /// <summary>カメラTransform同期を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplyCameraSyncTransform=
            new ProfilerMarker("Omni.Galaxy.Director.ApplyCamera.SyncTransform");
        /// <summary>主光源姿勢更新を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplyCameraApplyKeyLight=
            new ProfilerMarker("Omni.Galaxy.Director.ApplyCamera.ApplyKeyLight");

        /// <summary>ApplySpin全体を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplySpin=
            new ProfilerMarker("Omni.Galaxy.Director.ApplySpin");
        /// <summary>天体自転姿勢の解決を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplySpinResolveRotation=
            new ProfilerMarker("Omni.Galaxy.Director.ApplySpin.ResolveRotation");
        /// <summary>天体Transform同期を計測します。</summary>
        public static readonly ProfilerMarker GalaxyDirectorApplySpinSyncTransform=
            new ProfilerMarker("Omni.Galaxy.Director.ApplySpin.SyncTransform");

        /// <summary>
        /// Galaxy Body Registryの登録・探索・状態同期を計測します。
        /// </summary>
        public static readonly ProfilerMarker GalaxyBodyRegistry=
            new ProfilerMarker("Omni.Galaxy.BodyRegistry");
        /// <summary>Scene Viewの入力サンプルと自由飛行適用を計測します。</summary>
        public static readonly ProfilerMarker SceneViewFreeFlight =
            new ProfilerMarker("Omni.SceneView.FreeFlight");

        /// <summary>Scene View境界のRenderer登録キャッシュ判定を計測します。</summary>
        public static readonly ProfilerMarker SceneViewCameraBoundary =
            new ProfilerMarker("Omni.SceneView.CameraBoundary");

        /// <summary>Scene ViewグリッドPrimitive構築を計測します。</summary>
        public static readonly ProfilerMarker SceneViewGridBuild =
            new ProfilerMarker("Omni.SceneView.Grid.Build");

        /// <summary>Scene ViewグリッドGPU提出と深度描画を計測します。</summary>
        public static readonly ProfilerMarker SceneViewGridGpu =
            new ProfilerMarker("Omni.SceneView.Grid.Gpu");
    }
}
