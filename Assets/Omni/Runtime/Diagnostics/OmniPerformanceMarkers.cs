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
    }
}
