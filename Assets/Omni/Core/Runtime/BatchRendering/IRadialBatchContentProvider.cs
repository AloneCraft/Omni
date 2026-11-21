using Omni;
using Omni.Core;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>
    /// BRG callbackから粒子可視IDをJobとして求めるための安全な入力です。
    /// <para>
    /// この値はUnity Object、Material、GraphicsBuffer、unsafe pointerを含みません。
    /// Saturn Coreはこの入力と不変Simulation Snapshotだけを読み、adapterが確保した出力領域へ
    /// 1始まりのinstance IDを書き込みます。ID 0はBRG direct drawの最小2件制約を満たす
    /// 退化sentinel専用です。
    /// </para>
    /// </summary>
    public readonly struct RadialBatchCullingInput
    {
        /// <summary>入力を構築します。</summary>
        /// <param name="viewKey">現在のCamera viewを表すEntityId由来キー。無効値ではadapterがMacroOnlyへ縮退します。</param>
        /// <param name="frameRevision">Camera SnapshotとGPU headerが一致すべきフレームrevisionです。</param>
        /// <param name="logicalFrustum">RadialViewSnapshot由来の論理錐台。無効値ならproviderは全Resident可視へ倒します。</param>
        /// <param name="logicalNearClip">RadialViewSnapshot由来の論理near clip。0以下ならfail-openです。</param>
        /// <param name="logicalFarClip">RadialViewSnapshot由来の論理far clip。0以下ならfail-openです。</param>
        /// <param name="cullingPlanes">Unityが渡す読み取り専用錐台平面。Jobは返却するJobHandleへ必ず依存させます。</param>
        /// <param name="cullingSplits">Cameraのculling split。v1のCamera viewでは通常1件ですが配列長を仮定しません。</param>
        /// <param name="projectionType">透視・平行投影を表すUnityのview種別です。</param>
        /// <param name="localToWorldMatrix">Unity culling contextの局所→world行列です。粒子のlogical SoTはここへ依存しません。</param>
        /// <param name="forceAllVisible">trueならNaN・stale context等のfail-openとして全Resident可視を返します。</param>
        public RadialBatchCullingInput(
            in RadialBatchViewKey viewKey,
            ulong frameRevision,
            in Omni.Rendering.Radial.Frustum logicalFrustum,
            in Omni.Logical.Scalar logicalNearClip,
            in Omni.Logical.Scalar logicalFarClip,
            NativeArray<Plane> cullingPlanes,
            NativeArray<CullingSplit> cullingSplits,
            BatchCullingProjectionType projectionType,
            Matrix4x4 localToWorldMatrix,
            bool forceAllVisible)
        {
            ViewKey = viewKey;
            FrameRevision = frameRevision;
            Frustum = logicalFrustum;
            NearClip = logicalNearClip;
            FarClip = logicalFarClip;
            CullingPlanes = cullingPlanes;
            CullingSplits = cullingSplits;
            ProjectionType = projectionType;
            LocalToWorldMatrix = localToWorldMatrix;
            ForceAllVisible = forceAllVisible;
        }

        /// <summary>現在のCamera viewキーです。</summary>
        public RadialBatchViewKey ViewKey { get; }

        /// <summary>Camera Snapshotと照合するフレームrevisionです。</summary>
        public ulong FrameRevision { get; }

        /// <summary>RadialViewSnapshot由来の論理錐台です。無効値ならproviderは全Resident可視へ倒します。</summary>
        public Omni.Rendering.Radial.Frustum Frustum { get; }

        /// <summary>RadialViewSnapshot由来の論理near clipです。0以下はfail-openとして扱います。</summary>
        public Omni.Logical.Scalar NearClip { get; }

        /// <summary>RadialViewSnapshot由来の論理far clipです。0以下はfail-openとして扱います。</summary>
        public Omni.Logical.Scalar FarClip { get; }

        /// <summary>Unityが所有する読み取り専用のculling平面です。</summary>
        public NativeArray<Plane> CullingPlanes { get; }

        /// <summary>Unityが所有する読み取り専用のculling splitです。</summary>
        public NativeArray<CullingSplit> CullingSplits { get; }

        /// <summary>Cameraの投影種別です。</summary>
        public BatchCullingProjectionType ProjectionType { get; }

        /// <summary>Unity culling contextの局所→world行列です。</summary>
        public Matrix4x4 LocalToWorldMatrix { get; }

        /// <summary>adapterが精密判定を使わず全Resident表示を要求しているかです。</summary>
        public bool ForceAllVisible { get; }
    }

    /// <summary>
    /// Radial BRGへ安全なJob入力だけを公開するMeso粒子content providerです。
    /// <para>
    /// draw command、TempJob native pointer、GraphicsBuffer、BatchIDの確保・破棄は一切行わず、
    /// <see cref="RadialBatchRendererAdapter"/> が所有します。可視IDは必ず1..ResidentInstanceCountで、
    /// 0はadapterの退化sentinelとして予約されます。
    /// </para>
    /// </summary>
    public interface IRadialBatchContentProvider
    {
        /// <summary>sentinelを除くResident粒子数です。</summary>
        int ResidentInstanceCount { get; }

        /// <summary>
        /// 可視IDを求めるJobをscheduleします。
        /// </summary>
        /// <param name="input">Camera別の安全なculling入力。Unity ObjectやGPU資源は含みません。</param>
        /// <param name="visibleInstanceIndices">adapterが確保した長さResidentInstanceCountの出力配列。1始まりIDだけを書き込みます。</param>
        /// <param name="visibleInstanceCount">adapterが確保した1要素出力。書いた可視ID数を0..ResidentInstanceCountで設定します。</param>
        /// <param name="dependency">既存依存。inputのNativeArrayを読むJobは返却値でこのdependencyへ連結してください。</param>
        /// <returns>出力配列とinputのNativeArrayへの依存をすべて含むJobHandleです。</returns>
        JobHandle ScheduleCulling(
            in RadialBatchCullingInput input,
            NativeArray<int> visibleInstanceIndices,
            NativeReference<int> visibleInstanceCount,
            JobHandle dependency);
    }
}
