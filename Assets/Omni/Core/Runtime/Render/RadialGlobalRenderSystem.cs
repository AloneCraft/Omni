using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    /// <summary>
    /// Scene Viewの高精度（仮想）ビューポートを使えない理由の種類です。
    /// UIはこの種類から利用者へ対処（対数レンダリングへの切替など）を案内します。
    /// </summary>
    public enum ViewportVetoKind
    {
        /// <summary>拒否はありません。</summary>
        None = 0,

        /// <summary>対象の収集・判定が未完了、または破棄済みの対象を収集した一時状態です。</summary>
        Pending = 1,

        /// <summary>読み込み中のSceneに対数(Radial)で描ける物体が1つもありません。</summary>
        NoRadialTargets = 2,

        /// <summary>LogicalTransform外のRenderer／Terrainが標準マテリアルのままです。</summary>
        StandardMaterial = 3,
    }

    /// <summary>
    /// RadialGlobal対数ワープのcamera共有packetと、Logical/特殊Renderer用の精密
    /// MaterialPropertyBlockを配布する描画システムです。ordinary opaque MeshRendererは
    /// unity_ObjectToWorldを使う共有経路へ移し、CameraごとのRenderer走査を行いません。
    ///
    /// 対象 Renderer は「RadialGlobal シェーダーのマテリアルを持つ Renderer」を
    /// 自動収集します（マーカーコンポーネント不要）。シーン読み込み・Hierarchy 変更・
    /// 初回に再スキャンし、通常フレームでは既存の収集結果を使い回します。
    ///
    /// <see cref="Terrain"/> は <see cref="Renderer"/> ではなく <see cref="Behaviour"/> 派生の
    /// ため上記の走査には原理的に掛かりません。そこで Terrain だけは別に収集し、
    /// <see cref="Terrain.SetSplatMaterialPropertyBlock"/>（Terrain 版の MPB API）へ
    /// まったく同じ値を書き込みます。判定は Renderer と共通の <see cref="IsRadialMaterial"/> です。
    ///
    /// かつては <see cref="RadialCamera"/> / RadialGlobalEditorDriver が
    /// Shader.SetGlobal* でグローバル設定していましたが、当該 uniform が
    /// UnityPerMaterial CBUFFER 内にあると SRP Batcher がマテリアル値を優先して
    /// 無視され、かつグローバルは複数カメラ（Game/Scene 同時）で「最後に書いた
    /// カメラが勝つ」共有状態になります。MaterialPropertyBlock は Unity が
    /// beginCameraRendering → DrawRenderers のカメラごとの記録時に読み取るため、
    /// カメラごとに正しくスコープされます。
    /// </summary>
    public static class RadialGlobalRenderSystem
    {
        // SubShader タグ名。手書き Radial フォークが "OmniRadial"="True" を付けて自己申告する。
        private const string RadialTag = "OmniRadial";

        // SubShader タグ名。TMP の SDF テキストのように「形を保つべき」手書きフォークが
        // "OmniRadialRigidAnchor"="True" を付けて自己申告する
        // （Omni Manager生成のTMP Radial sidecar等）。
        // per-vertex ワープはSDFのAA/アウトライン尺度を壊すため、剛体アンカーが必須の
        // シェーダーだけがこのタグを持つ。Renderer単位ではIRadialRigidAnchorProviderを使う。
        private const string RigidAnchorTag = "OmniRadialRigidAnchor";

        // カメラの位置はGPUへ絶対floatとして渡さない。各RendererのLogical相対姿勢と、
        // このcamera-relative frameだけで、objectMapped - eyeMapped を投影する。
        private static readonly int s_ModeId = Shader.PropertyToID("_RadialGlobal_Mode");
        private static readonly int s_Log2ViewScaleId = Shader.PropertyToID("_RadialGlobal_Log2ViewScale");
        private static readonly int s_EyeRelativeId = Shader.PropertyToID("_RadialGlobal_EyeRelative");
        private static readonly int s_EyeRelativeExponentId =
            Shader.PropertyToID("_RadialGlobal_EyeRelativeExponent");
        private static readonly int s_ViewRow0Id = Shader.PropertyToID("_RadialGlobal_ViewRow0");
        private static readonly int s_ViewRow1Id = Shader.PropertyToID("_RadialGlobal_ViewRow1");
        private static readonly int s_ViewRow2Id = Shader.PropertyToID("_RadialGlobal_ViewRow2");
        private static readonly int s_UseRadialTransformId =
            Shader.PropertyToID("_RadialGlobal_UseRadialTransform");
        private static readonly int s_RadialTransformRelativeId =
            Shader.PropertyToID("_RadialGlobal_RadialTransformRelative");
        private static readonly int s_RadialTransformExponentsId =
            Shader.PropertyToID("_RadialGlobal_RadialTransformExponents");
        private static readonly int s_RadialTransformBasisRow0Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow0");
        private static readonly int s_RadialTransformBasisRow1Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow1");
        private static readonly int s_RadialTransformBasisRow2Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow2");
        private static readonly int s_RadialTransformNormalRow0Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow0");
        private static readonly int s_RadialTransformNormalRow1Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow1");
        private static readonly int s_RadialTransformNormalRow2Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow2");
        private static readonly int s_PreviousRadialTransformRelativeId =
            Shader.PropertyToID("_RadialGlobal_PreviousRadialTransformRelative");
        private static readonly int s_PreviousRadialTransformExponentsId =
            Shader.PropertyToID("_RadialGlobal_PreviousRadialTransformExponents");
        private static readonly int s_PreviousRadialTransformBasisRow0Id =
            Shader.PropertyToID("_RadialGlobal_PreviousRadialTransformBasisRow0");
        private static readonly int s_PreviousRadialTransformBasisRow1Id =
            Shader.PropertyToID("_RadialGlobal_PreviousRadialTransformBasisRow1");
        private static readonly int s_PreviousRadialTransformBasisRow2Id =
            Shader.PropertyToID("_RadialGlobal_PreviousRadialTransformBasisRow2");
        private static readonly int s_UseRigidAnchorId =
            Shader.PropertyToID("_RadialGlobal_UseRigidAnchor");
        private static readonly int s_SpeedTreeNativeBillboardVerticesId =
            Shader.PropertyToID("_OmniSpeedTree7NativeBillboardVertices");
        private static readonly int s_LabelVisibleId =
            Shader.PropertyToID("_RadialGlobal_LabelVisible");
        // Native Renderer上のMPBはDomain Reloadを跨ぐ一方、staticな所有集合は失われます。
        // 所有・競合をMPB自身へ記録し、Reload後も外部overrideをOmni由来と誤認しません。
        private const float OmniMpbOwnershipToken = 17321.625f;
        private const float OmniMpbConflictToken = -17321.625f;
        private static readonly int s_OmniMpbOwnershipId =
            Shader.PropertyToID("_OmniRadial_MpbOwnership");
        private static readonly int s_OmniMpbConflictId =
            Shader.PropertyToID("_OmniRadial_MpbConflict");
        private static readonly int s_SplitProjectionId = Shader.PropertyToID("_RadialGlobal_SplitProjection");
        private static readonly int s_LinearDepthRangeId = Shader.PropertyToID("_RadialGlobal_LinearDepthRange");
        private static readonly int s_AuthoredClipRangeId = Shader.PropertyToID("_OmniRadialCamera_AuthoredClipRange");
        private static readonly int s_LogicalNearClipId = Shader.PropertyToID("_RadialGlobal_LogicalNearClip");
        private static readonly int s_FacePlaneEyeHighId = Shader.PropertyToID("_RadialGlobal_FacePlaneEyeObjectHigh");
        private static readonly int s_FacePlaneEyeLowId = Shader.PropertyToID("_RadialGlobal_FacePlaneEyeObjectLow");
        // 論理の Far Clip(m)。Fullscreen Graph が Scene の深度を物理の基準で読むとき、何も描かれていない画素の距離にします
        // (RadialScenePhysicalDepth.hlsl。標準の「空はカメラの far」に当たる)。Radial でない Camera では 0。
        private static readonly int s_LogicalFarClipId = Shader.PropertyToID("_RadialGlobal_LogicalFarClip");
        private static readonly int s_PreviousSplitProjectionId = Shader.PropertyToID("_RadialGlobal_PreviousSplitProjection");
        private static readonly GlobalKeyword s_GraphFacePlane = GlobalKeyword.Create("OMNI_GRAPH_FACE_PLANE");
        private static readonly int s_SharedStateId =
            Shader.PropertyToID("_OmniRadialCamera_State");
        private static readonly int s_SharedCurveId =
            Shader.PropertyToID("_OmniRadialCamera_Curve");
        private static readonly int s_SharedEyeRelativeId =
            Shader.PropertyToID("_OmniRadialCamera_EyeRelative");
        private static readonly int s_SharedOriginRelativeId =
            Shader.PropertyToID("_OmniRadialCamera_OriginRelative");
        private static readonly int s_SharedViewRow0Id =
            Shader.PropertyToID("_OmniRadialCamera_ViewRow0");
        private static readonly int s_SharedViewRow1Id =
            Shader.PropertyToID("_OmniRadialCamera_ViewRow1");
        private static readonly int s_SharedViewRow2Id =
            Shader.PropertyToID("_OmniRadialCamera_ViewRow2");
        private static readonly int s_SharedPreviousStateId =
            Shader.PropertyToID("_OmniRadialCamera_PreviousState");
        private static readonly int s_SharedPreviousCurveId =
            Shader.PropertyToID("_OmniRadialCamera_PreviousCurve");
        private static readonly int s_SharedPreviousEyeRelativeId =
            Shader.PropertyToID("_OmniRadialCamera_PreviousEyeRelative");
        private static readonly int s_SharedPreviousCenterShiftId =
            Shader.PropertyToID("_OmniRadialCamera_PreviousCenterShift");
        private static readonly int s_SharedPreviousViewRow0Id =
            Shader.PropertyToID("_OmniRadialCamera_PreviousViewRow0");
        private static readonly int s_SharedPreviousViewRow1Id =
            Shader.PropertyToID("_OmniRadialCamera_PreviousViewRow1");
        private static readonly int s_SharedPreviousViewRow2Id =
            Shader.PropertyToID("_OmniRadialCamera_PreviousViewRow2");
        private readonly struct CameraSortState
        {
            internal readonly OpaqueSortMode OpaqueSortMode;
            internal readonly TransparencySortMode TransparencySortMode;
            internal readonly Vector3 TransparencySortAxis;

            internal CameraSortState(Camera camera)
            {
                this.OpaqueSortMode=camera.opaqueSortMode;
                this.TransparencySortMode=camera.transparencySortMode;
                this.TransparencySortAxis=camera.transparencySortAxis;
            }
        }

        [Flags]
        internal enum SharedCameraPacketTargetRequirements : byte
        {
            None = 0,
            GlobalShaderPacket = 1 << 0,
            SceneViewViewportContent = 1 << 1,
            CameraRelativeInstanceData = 1 << 2,
        }

        internal readonly struct SharedCameraPacket : IEquatable<SharedCameraPacket>
        {
            internal readonly Vector4 State;
            internal readonly Vector4 Curve;
            internal readonly Vector4 EyeRelative;
            internal readonly Vector4 OriginRelative;
            internal readonly Vector4 ViewRow0;
            internal readonly Vector4 ViewRow1;
            internal readonly Vector4 ViewRow2;
            internal readonly Vector4 SplitProjection;
            internal readonly Vector4 LinearDepthRange;
            internal readonly Vector4 AuthoredClipRange;
            internal readonly float LogicalNearClip;
            internal readonly float LogicalFarClip;
            internal readonly Vector4 PreviousSplitProjection;
            internal readonly Vector4 PreviousState;
            internal readonly Vector4 PreviousCurve;
            internal readonly Vector4 PreviousEyeRelative;
            // 前回warp centerから見た現在warp centerの位置（現在center - 前回center）です。
            // 現在center基準の位置にこれを1回足すと前回center基準になります。巨大なOriginRelativeを
            // 引いて足し戻すとfloat仮数で近い物体の位置が消えるため（原点1.7e21 mで静止カメラの
            // Motion Blurが破綻した、2026-10-07）、差はLogical精度で求めてから符号化します。
            internal readonly Vector4 PreviousCenterShift;
            internal readonly Vector4 PreviousViewRow0;
            internal readonly Vector4 PreviousViewRow1;
            internal readonly Vector4 PreviousViewRow2;
            // GPU用に符号化したOriginRelativeから復元せず、BRGがLogical空間で
            // instance相対位置を作るための正本を保持します。
            internal readonly Omni.Logical.Position3 LogicalCenter;
            internal readonly bool HasLogicalCenter;
            // GPU packetへは送らず、同じcamera packet slotのBRG cullingだけが参照します。
            internal readonly bool SuppressRadialComparisonTargets;

            internal SharedCameraPacket(
                bool enabled, bool labelVisible,
                in WarpParameters parameters, in Vector4 originRelative)
                : this(
                    enabled,
                    labelVisible,
                    usesCameraRelativeInstanceData: false,
                    hasLogicalCenter: false,
                    in Omni.Logical.Position3.Zero,
                    in parameters,
                    in originRelative,
                    suppressRadialComparisonTargets: false)
            {
            }

            internal SharedCameraPacket(
                bool enabled,
                bool labelVisible,
                bool usesCameraRelativeInstanceData,
                bool hasLogicalCenter,
                in Omni.Logical.Position3 logicalCenter,
                in WarpParameters parameters,
                in Vector4 originRelative)
                : this(
                    enabled,
                    labelVisible,
                    usesCameraRelativeInstanceData,
                    hasLogicalCenter,
                    in logicalCenter,
                    in parameters,
                    in originRelative,
                    suppressRadialComparisonTargets: false)
            {
            }

            internal SharedCameraPacket(
                bool enabled,
                bool labelVisible,
                bool usesCameraRelativeInstanceData,
                bool hasLogicalCenter,
                in Omni.Logical.Position3 logicalCenter,
                in WarpParameters parameters,
                in Vector4 originRelative,
                bool suppressRadialComparisonTargets,
                Vector4 splitProjection = default,
                Vector4 linearDepthRange = default)
            {
                this.SplitProjection = enabled ? splitProjection : Vector4.zero;
                this.LinearDepthRange = enabled ? linearDepthRange : Vector4.zero;
                this.AuthoredClipRange = enabled ? parameters.AuthoredClipRange : Vector4.zero;
                this.LogicalNearClip = enabled ? parameters.LogicalNearClip : 0f;
                this.LogicalFarClip = enabled ? parameters.LogicalFarClip : 0f;
                this.PreviousSplitProjection = this.SplitProjection;
                this.State = new Vector4(
                    enabled ? 1.0f : 0.0f,
                    labelVisible ? 1.0f : 0.0f,
                    parameters.EyeRelative.w,
                    usesCameraRelativeInstanceData ? 1.0f : 0.0f);
                this.Curve = new Vector4(
                    0f, parameters.Mode, 0f, parameters.Log2ViewScale);
                this.EyeRelative = new Vector4(
                    parameters.EyeRelative.x, parameters.EyeRelative.y,
                    parameters.EyeRelative.z, parameters.EyeRelativeExponent);
                this.OriginRelative = originRelative;
                this.ViewRow0 = parameters.ViewRow0;
                this.ViewRow1 = parameters.ViewRow1;
                this.ViewRow2 = parameters.ViewRow2;
                // 初回描画は current=previous とし、未初期化履歴による巨大 velocity を防ぎます。
                this.PreviousState = this.State;
                this.PreviousCurve = this.Curve;
                this.PreviousEyeRelative = this.EyeRelative;
                this.PreviousCenterShift = Vector4.zero;
                this.PreviousViewRow0 = this.ViewRow0;
                this.PreviousViewRow1 = this.ViewRow1;
                this.PreviousViewRow2 = this.ViewRow2;
                this.LogicalCenter = logicalCenter;
                this.HasLogicalCenter = hasLogicalCenter;
                this.SuppressRadialComparisonTargets = suppressRadialComparisonTargets;
            }

            private SharedCameraPacket(
                in SharedCameraPacket current,
                in SharedCameraPacket previous)
            {
                this.State = current.State;
                this.Curve = current.Curve;
                this.EyeRelative = current.EyeRelative;
                this.OriginRelative = current.OriginRelative;
                this.ViewRow0 = current.ViewRow0;
                this.ViewRow1 = current.ViewRow1;
                this.ViewRow2 = current.ViewRow2;
                this.SplitProjection = current.SplitProjection;
                this.LinearDepthRange = current.LinearDepthRange;
                this.AuthoredClipRange = current.AuthoredClipRange;
                this.LogicalNearClip = current.LogicalNearClip;
                this.LogicalFarClip = current.LogicalFarClip;
                this.PreviousSplitProjection = previous.SplitProjection;
                this.PreviousState = previous.State;
                this.PreviousCurve = previous.Curve;
                this.PreviousEyeRelative = previous.EyeRelative;
                this.PreviousCenterShift = CenterShift(in current, in previous);
                this.PreviousViewRow0 = previous.ViewRow0;
                this.PreviousViewRow1 = previous.ViewRow1;
                this.PreviousViewRow2 = previous.ViewRow2;
                this.LogicalCenter = current.LogicalCenter;
                this.HasLogicalCenter = current.HasLogicalCenter;
                this.SuppressRadialComparisonTargets =
                    current.SuppressRadialComparisonTargets;
            }

            /// <summary>現在center - 前回centerをLogical精度で求めて符号化します。どちらかにcenterが無いか符号化できなければ0です。</summary>
            private static Vector4 CenterShift(
                in SharedCameraPacket current,
                in SharedCameraPacket previous)
            {
                if (!current.HasLogicalCenter || !previous.HasLogicalCenter ||
                    !Omni.Logical.Position3.TryDifference(
                        current.LogicalCenter, previous.LogicalCenter,
                        out Omni.Logical.Vector3 shift) ||
                    !Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(
                        shift, out Vector3 mantissa, out float exponent))
                {
                    return Vector4.zero;
                }

                return new Vector4(mantissa.x, mantissa.y, mantissa.z, exponent);
            }

            internal SharedCameraPacket WithPrevious(in SharedCameraPacket previous) =>
                new SharedCameraPacket(in this, in previous);

            internal bool Enabled => this.State.x > 0.5f;
            internal bool UsesCameraRelativeInstanceData => this.State.w > 0.5f;

            public bool Equals(SharedCameraPacket other) =>
                this.State.Equals(other.State) && this.Curve.Equals(other.Curve) &&
                this.EyeRelative.Equals(other.EyeRelative) &&
                this.OriginRelative.Equals(other.OriginRelative) &&
                this.ViewRow0.Equals(other.ViewRow0) &&
                this.ViewRow1.Equals(other.ViewRow1) &&
                this.ViewRow2.Equals(other.ViewRow2) &&
                this.SplitProjection.Equals(other.SplitProjection) &&
                this.LinearDepthRange.Equals(other.LinearDepthRange) &&
                this.AuthoredClipRange.Equals(other.AuthoredClipRange) &&
                this.LogicalNearClip.Equals(other.LogicalNearClip) &&
                this.LogicalFarClip.Equals(other.LogicalFarClip) &&
                this.PreviousSplitProjection.Equals(other.PreviousSplitProjection) &&
                this.PreviousState.Equals(other.PreviousState) &&
                this.PreviousCurve.Equals(other.PreviousCurve) &&
                this.PreviousEyeRelative.Equals(other.PreviousEyeRelative) &&
                this.PreviousCenterShift.Equals(other.PreviousCenterShift) &&
                this.PreviousViewRow0.Equals(other.PreviousViewRow0) &&
                this.PreviousViewRow1.Equals(other.PreviousViewRow1) &&
                this.PreviousViewRow2.Equals(other.PreviousViewRow2) &&
                this.LogicalCenter.Equals(other.LogicalCenter) &&
                this.HasLogicalCenter == other.HasLogicalCenter &&
                this.SuppressRadialComparisonTargets ==
                    other.SuppressRadialComparisonTargets;

            public override bool Equals(object obj) =>
                obj is SharedCameraPacket other && this.Equals(other);

            public override int GetHashCode() => HashCode.Combine(
                HashCode.Combine(this.State, this.Curve, this.EyeRelative, this.OriginRelative),
                HashCode.Combine(this.ViewRow0, this.ViewRow1, this.ViewRow2),
                HashCode.Combine(
                    this.PreviousState, this.PreviousCurve,
                    this.PreviousEyeRelative, this.PreviousCenterShift,
                    this.PreviousViewRow0, this.PreviousViewRow1,
                    this.PreviousViewRow2),
                this.LogicalCenter,
                HashCode.Combine(
                    this.HasLogicalCenter,
                    this.SuppressRadialComparisonTargets,
                    this.SplitProjection,
                    this.LogicalNearClip,
                    this.PreviousSplitProjection,
                    HashCode.Combine(this.LogicalFarClip, this.AuthoredClipRange, this.LinearDepthRange)));
        }
        private static readonly Dictionary<Camera,CameraSortState> s_CameraSortStates=new();

        private static readonly List<Renderer> s_Targets = new List<Renderer>();
        // Camera hot-pathはこのprecise小集合だけを走査します。ordinary MeshRendererはdirty時に
        // shared packet経路へ移し、cameraごとのMPB処理を行いません。
        private static readonly List<Renderer> s_PreciseTargets = new();
        private static readonly List<Renderer> s_FastUnityTransformTargets = new();
        private static readonly HashSet<Renderer> s_FastUnityTransformSet = new();
        // 透明ordinary MeshRendererとLocal Particleはshared camera packetで頂点変換し、
        // GPU写像後中心を使う軽量なCamera別world Boundsだけを更新します。Opaqueの永続
        // fail-open Boundsとは所有権を分離し、透明sortingとParticle自動Boundsを保持します。
        private static readonly List<Renderer> s_SharedUnityTransformBoundsTargets = new();
        private static readonly HashSet<Renderer> s_SharedUnityTransformBoundsSet = new();
        // BVHへ接続できないopaque fast対象だけがCamera非依存の有限fail-open world Boundsを
        // 所有します。indexed staticはtight候補Boundsを維持するため含めません。
        private static readonly HashSet<Renderer> s_SharedFailOpenSet = new();
        // UseRadialTransform=-1をone-time配布済みのordinary Rendererです。opaque fastと
        // 透明/Particle共有Boundsの両経路で共有し、相互遷移時にnative MPBを書き直しません。
        private static readonly HashSet<Renderer> s_SharedUnityTransformPreparedTargets = new();
        // 外部MPB変更の通知を受けた対象だけをdirty refreshで再保証します。
        // 一般的なHierarchy dirtyで全fast RendererのGetPropertyBlockを走らせません。
        private static readonly HashSet<Renderer> s_SharedUnityTransformMpbRevalidationTargets = new();
        // world-space Line/Trail/Particleは現行仕様ではRadialTransformを使わずnative float表示へ
        // fail-openします。UseRadialTransform=0は分類変更時に一度だけ保証します。
        private static readonly HashSet<Renderer> s_NativeFallbackPreparedTargets = new();
        private static readonly HashSet<Renderer> s_NativeFallbackMpbRevalidationTargets = new();
        // Warpキルスイッチ中のtrue precise対象はUseRadialTransform=0を一度だけ受け取ります。
        private static readonly HashSet<Renderer> s_PreciseIdentityPreparedTargets = new();
        private static readonly HashSet<Renderer> s_PreciseIdentityMpbRevalidationTargets = new();
        private static readonly List<Renderer> s_FastTargetScratch = new();
        private static readonly HashSet<Renderer> s_CollectedSources=new();
        private static readonly List<Renderer> s_FiniteSkinnedTargetScratch = new();
        private static readonly Dictionary<Renderer,Omni.Logical.IRenderPoseProvider> s_PoseProviders=new();
        private static readonly HashSet<Renderer> s_NoPoseProviderTargets = new();
        private static readonly List<MonoBehaviour> s_PoseProviderScratch = new();
        private static long s_PoseProviderSearchCount;
        // Logical poseと物理安全性はRenderer固有であり、通常はCameraに依存しません。
        // CameraCombinationVerificationのような複数Camera構成で同じ多倍長演算をCamera数ぶん
        // 繰り返さないよう、Authoring状態をキーに結果を常駐させます。Camera依存providerは対象外です。
        private readonly struct CameraIndependentRenderState
        {
            internal readonly ulong Generation;
            internal readonly Transform Parent;
            internal readonly Matrix4x4 LocalToWorld;
            internal readonly bool HasLocalBounds;
            internal readonly Bounds LocalBounds;
            internal readonly float SafetyLimit;
            internal readonly Omni.Logical.PhysicalSafetyMode SafetyMode;
            internal readonly bool PoseResolved;
            internal readonly Omni.Logical.RenderPose Pose;
            internal readonly Omni.Logical.PhysicalSafetyResult Safety;

            internal CameraIndependentRenderState(
                ulong logicalGeneration,Transform parent,in Matrix4x4 localToWorld,
                bool hasLocalBounds,in Bounds localBounds,float safetyLimit,
                Omni.Logical.PhysicalSafetyMode safetyMode,bool poseResolved,
                in Omni.Logical.RenderPose pose,in Omni.Logical.PhysicalSafetyResult safety)
            {
                Generation=logicalGeneration;
                Parent=parent;
                LocalToWorld=localToWorld;
                HasLocalBounds=hasLocalBounds;
                LocalBounds=localBounds;
                SafetyLimit=safetyLimit;
                SafetyMode=safetyMode;
                PoseResolved=poseResolved;
                Pose=pose;
                Safety=safety;
            }
        }
        private static readonly Dictionary<Renderer,CameraIndependentRenderState>
            s_CameraIndependentRenderStates=new();
        private static long s_CameraIndependentRenderStateHitCount;
        private static long s_CameraIndependentRenderStateMissCount;
        private readonly struct RadialBasisResident
        {
            internal readonly Omni.Logical.Matrix3x3 Basis;
            internal readonly Omni.Rendering.Radial.BasisPacket Packet;

            internal RadialBasisResident(
                in Omni.Logical.Matrix3x3 basis,
                in Omni.Rendering.Radial.BasisPacket packet)
            {
                Basis = basis;
                Packet = packet;
            }
        }
        private static readonly Dictionary<Renderer, RadialBasisResident>
            s_RadialBasisResidents = new();
        private readonly struct PreciseHistoryKey : IEquatable<PreciseHistoryKey>
        {
            internal PreciseHistoryKey(ulong rendererId, ulong cameraId)
            {
                RendererId = rendererId;
                CameraId = cameraId;
            }

            private ulong RendererId { get; }
            private ulong CameraId { get; }
            public bool Equals(PreciseHistoryKey other) =>
                RendererId == other.RendererId && CameraId == other.CameraId;
            public override bool Equals(object obj) =>
                obj is PreciseHistoryKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(RendererId, CameraId);
        }
        private struct PreciseHistory
        {
            internal int UnityFrame;
            internal bool HasPreviousFrame;
            internal Omni.Rendering.Radial.DrawTransform Current;
            internal Omni.Rendering.Radial.DrawTransform Previous;
        }
        private static readonly Dictionary<PreciseHistoryKey, PreciseHistory>
            s_PreciseHistories = new();
        private static readonly List<Renderer> s_RadialBasisRemovalScratch = new();
        private static bool s_PreciseBasisResidentCacheEnabledForDebug = true;
        private static long s_RadialBasisResidentHitCount;
        private static long s_RadialBasisResidentMissCount;
        private static readonly List<Terrain> s_TerrainTargets = new List<Terrain>();
        // Terrain patch backendのRendererをカメラごとに取り出す再利用リストです。
        private static readonly List<Renderer> s_TerrainPatchRenderers = new();
        private static readonly List<Renderer> s_NonRadialTargets = new();
        private static readonly List<Terrain> s_NonRadialTerrainTargets = new();
        private static readonly List<Renderer> s_CameraHiddenRenderers = new();
        private static readonly List<(Terrain Terrain, bool Heightmap, bool Foliage)>
            s_CameraHiddenTerrains = new();
        private static readonly List<(Terrain Terrain, bool Foliage)> s_CameraTerrainFoliage = new();
        // 遠景用の Base Pass を止めたTerrainと、元の Base Map Distance です。
        private static readonly List<(Terrain Terrain, float Distance)> s_CameraTerrainBaseMaps = new();
        // 写像しないCameraが描く間だけ、patchを隠して元の地形を描いているTerrainです。
        private static readonly List<Terrain> s_CameraHiddenTerrainPatches = new();
        private static readonly HashSet<EntityId> s_CompatibilityWarnings = new();
        private static readonly HashSet<CompatibilityWarningKind> s_CompatibilityWarningKinds = new();
        // Camera callback内で型判定・警告整形を繰り返さないため、dirty時に分類した小集合です。
        private static readonly HashSet<Renderer> s_DedicatedWorldSpaceFallbackTargets = new();
        private static readonly HashSet<EntityId> s_DedicatedWorldSpaceWarned = new();
        private static readonly List<Renderer> s_DynamicWorldSpaceFallbackCandidates = new();
        private static readonly List<Renderer> s_RadialCompatibleTargets = new();
        private static readonly List<Renderer> s_RadialIncompatibleTargets = new();
        private static readonly List<Material> s_SharedMaterialScratch = new();
        private static int s_CompatibilityWarningCallbackCount;
        // Scene Viewの座標tickは同一tick内に複数回この判定を問い合わせます。判定結果と理由は
        // target/material/hierarchy revisionの収集時に固定し、問い合わせ側では一切走査しません。
        private const string ViewportVetoPendingReason =
            "Radial target compatibility refresh is pending";
        private static bool s_ViewportVetoCacheValid;
        private static bool s_HasViewportVeto = true;
        private static string s_ViewportVetoReason = ViewportVetoPendingReason;
        private static ViewportVetoKind s_ViewportVetoKind = ViewportVetoKind.Pending;
        private static UnityEngine.Object s_ViewportVetoCulprit;
        private static long s_ViewportVetoRefreshCount;
        private static long s_ViewportVetoRendererScanCount;
        private static long s_ViewportVetoMaterialReadCount;

        /// <summary>
        /// 仮想ビューポートのveto cacheを無効化したときに通知します。
        /// Scene BRGの所有権確定などでvetoの答えが変わっても、Scene Viewの再描画要求だけでは
        /// Overlayの状態欄は再計算されません。購読側はdirtyを立て、次の描画で最新値を読み直します。
        /// </summary>
        internal static event Action ViewportVetoInvalidated;

        // 収集から明示的に外す Renderer（SetWarpExcluded 参照）。
        private static readonly HashSet<Renderer> s_WarpExcluded = new HashSet<Renderer>();

        // 剛体アンカーワープを使う Renderer（SetRigidAnchorWarp 参照）。
        // s_WarpExcluded とは<b>排他</b>です。除外すると WriteCameraScopedRadialTransform が
        // 走らず、剛体パラメータが一度も書かれません。
        private static readonly HashSet<Renderer> s_RigidAnchor = new HashSet<Renderer>();

        // RadialIdentityWarp の印を持つ Renderer です。RefreshTargets が毎回作り直します。
        // Camera がワープしていても、この Renderer だけは恒等写像・実Transform・native Bounds で描きます。
        private static readonly HashSet<Renderer> s_IdentityWarp = new HashSet<Renderer>();
        private static readonly HashSet<Terrain> s_IdentityWarpTerrains = new HashSet<Terrain>();

        // Radialマテリアルを使っていない（＝Unityレンダリング設定の）Renderer/Terrainの実座標
        // バウンズです。UpdateClipPlaneOverrideが、実距離のUnityコンテンツをGPUのFarClipで
        // 誤ってクリップしないための必要距離を求めるのに使います。RefreshTargets()と同じ
        // タイミング（dirty時のみ）で再集計します。
        private static Bounds s_UnityBounds;
        private static bool s_HasUnityBounds;
        // Radial対応Materialは通常s_UnityBoundsへ入りませんが、driverを持たない恒等表示では
        // 頂点が実座標のまま描かれます。全表示診断時のFar Clip要求をcold pathで保持します。
        private static Bounds s_RadialIdentityBounds;
        private static bool s_HasRadialIdentityBounds;

        private static readonly Dictionary<Renderer, Material[]> s_RuntimeOriginalMaterials = new();

        // 元Material（sharedMaterial）ごとに1つだけランタイムインスタンスを共有する。
        // 配布する WarpParameters は同一カメラ内の全 Renderer で完全に同一のため、
        // Renderer ごとに複製すると値が同じインスタンスを対象数だけ無駄に増やし、
        // SRP Batcher / GPU Instancing のバッチ判定（Material インスタンス単位）を
        // 必要以上に分断してしまう。
        private static readonly RadialRuntimeMaterialCopies s_RuntimeMaterialInstances = new(" (Omni Runtime)");
        // 恒等の Renderer 用です。Material に直接書く値が対数の Renderer と混ざらないよう、別の複製を使います。
        private static readonly RadialRuntimeMaterialCopies s_RuntimeIdentityMaterialInstances =
            new(" (Omni Runtime Identity)");
        private static MaterialPropertyBlock s_Block;
        private static MaterialPropertyBlock s_OwnershipProbeBlock;
        private static CommandBuffer s_SharedPacketCommandBuffer;
        private static SharedCameraPacket s_LastSharedCameraPacket;
        private static EntityId s_LastSharedPacketCameraId;
        // Shared globalは「直近のCamera」で上書きされるため、診断とEditorの
        // camera境界検証ではCamera単位の公開済みpacketも保持します。GPUへ渡す
        // plain global自体の寿命は従来どおり描画callback内ですが、ここで別Cameraの
        // packetをScene Viewの値と取り違えないようにします。
        private static readonly Dictionary<EntityId, SharedCameraPacket>
            s_SharedCameraPackets = new();
        private static readonly List<AdditionalSharedCameraPacketTargetRegistration>
            s_AdditionalSharedCameraPacketTargetRegistrations = new();
        private static int s_LastCameraPoseEvaluatedCount;
        private static int s_LastCameraMpbWriteCount;
        private static int s_LastCameraBoundsBuildCount;
        private static int s_LastCameraPreciseFallbackCount;
        private static bool s_Subscribed;
        private static bool s_Dirty = true;
        private static OmniRenderCacheStamp s_TargetCacheStamp;
        private static bool s_HasTargetCacheStamp;

        private sealed class AdditionalSharedCameraPacketTargetRegistration : IDisposable
        {
            internal readonly Func<SharedCameraPacketTargetRequirements> Provider;
            private bool m_Disposed;

            internal AdditionalSharedCameraPacketTargetRegistration(
                Func<SharedCameraPacketTargetRequirements> provider)
            {
                Provider = provider;
            }

            public void Dispose()
            {
                if (m_Disposed)
                {
                    return;
                }

                m_Disposed = true;
                if (s_AdditionalSharedCameraPacketTargetRegistrations.Remove(this))
                {
                    MarkDirty();
                }
            }
        }
        private const OmniRenderCacheDomain TargetCacheDependencies =
            OmniRenderCacheDomain.SceneTopology |
            OmniRenderCacheDomain.RendererCompatibility |
            OmniRenderCacheDomain.PersistentOwnership |
            OmniRenderCacheDomain.BackendOwnership;

        private const float FastMinimumUniformScale = 1.0e-4f;
        private const float FastMaximumUniformScale = 1.0e4f;
        private const float FastFailOpenMargin = 8.0f;
        private const float MaximumSharedFailOpenExtent = 1.0e18f;
        private static float s_SharedFailOpenCoverageExtent =
            Omni.Logical.PhysicalSafety.Limit + FastFailOpenMargin;

        /// <summary>
        /// RadialCamera を自身に持たないカメラ（Scene View 等）へワープ元の
        /// <see cref="RadialWarpSource"/> を供給するオプションのフックです。
        /// Driver が無い（<see cref="RadialWarpSource.HasDriver"/> が false の）場合は
        /// ワープ設定を行いません。Editor 側（RadialGlobalEditorDriver）から設定されます。
        /// <para>
        /// <see cref="RadialWarpSource.ApplyCullingMatrixOverride"/> は、位置が一致する場合に
        /// Owner相当のnear/far補正を許可します。位置が異なる場合は、この許可の有無にかかわらず
        /// 変形後の描画錐台を包む保守的なObserverカリングへフォールバックします。
        /// 基準カメラを切り替えて別カメラのRadialCameraを借りる場合も、見える物体を欠落させない
        /// 代わりに広めのカリングボリュームを使います。ただしScene Viewの基準カメラ比較は
        /// 実物URP描画の欠落を避けるため、Observerカリングを適用せず標準のカリングへ戻します。
        /// </para>
        /// <para>
        /// <see cref="RadialWarpSource.ApplyShellCulling"/> はさらに厳しい条件です。
        /// <see cref="Renderer.forceRenderingOff"/> はカメラ非依存のグローバルなフラグなので、
        /// Play モード中のように Game カメラと Scene View が同一フレーム内で両方描画される状況では、
        /// Scene View 側がこれを true にしてはいけません（Game カメラのシェルカリング結果を
        /// 毎フレーム打ち消してしまいます）。Play 中の Scene View はシェルカリングを実カメラへ
        /// 譲り、Owner相当または保守的ObserverのcullingMatrixだけを行ってください。
        /// </para>
        /// </summary>
        public static Func<Camera, RadialWarpSource> SceneViewDriverProvider;

        /// <summary>
        /// Editorの仮想論理Scene View状態を描画カメラへ供給します。Runtimeはこの値を
        /// 読み取るだけで、Scene Viewの選択状態を変更しません。
        /// </summary>
        public static Func<Camera, Omni.Logical.SceneViewRenderContext> SceneViewContextProvider;

        /// <summary>
        /// Editor補助描画など、Renderer集合には属さないCamera別のfar要求です。
        /// Runtimeは数値を共通投影へ統合するだけで、Editor型や補助描画の存在を知りません。
        /// nullまたは非有限/0以下は要求なしとして扱います。
        /// </summary>
        internal static Func<Camera, float> AdditionalProjectionFarRequirementProvider;

        /// <summary>
        /// Camera描画で実際に使用した投影状態を、Cameraを復元する直前に通知します。
        /// EditorのScene View補助描画が同じ描画の深度規約を引き継ぐための一時フックであり、
        /// 受信側はCameraとRepaintを照合して一回だけ消費する必要があります。
        /// </summary>
        internal static Action<Camera, Matrix4x4, float, float> EffectiveProjectionSink;

        /// <summary>
        /// 既存の単独backendが、共有camera packetを必要とする常駐対象の有無を通知します。
        /// 新しい外部描画経路は <see cref="RegisterAdditionalSharedCameraPacketTargetProvider"/> を使い、
        /// この互換フックの所有権を上書きしません。
        /// </summary>
        internal static Func<bool> AdditionalSharedCameraPacketTargetProvider;

        /// <summary>
        /// Renderer収集外の描画経路を共有camera packetへ参加させます。
        /// Shader global、Scene View実描画、BRG camera-relative dataの要件を別々に登録し、
        /// 各Cameraの正規packetを通常Rendererと同じbeginCameraRendering境界で生成します。
        /// </summary>
        internal static IDisposable RegisterAdditionalSharedCameraPacketTargetProvider(
            Func<SharedCameraPacketTargetRequirements> provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            var registration =
                new AdditionalSharedCameraPacketTargetRegistration(provider);
            s_AdditionalSharedCameraPacketTargetRegistrations.Add(registration);
            MarkDirty();
            return registration;
        }

        /// <summary>
        /// 互換providerと複数登録providerの要件を合成します。互換providerはScene BRG専用の
        /// 既存契約なので、3要件すべてを要求するものとして扱います。
        /// </summary>
        internal static SharedCameraPacketTargetRequirements
            GetAdditionalSharedCameraPacketTargetRequirements()
        {
            SharedCameraPacketTargetRequirements requirements =
                SharedCameraPacketTargetRequirements.None;
            if (AdditionalSharedCameraPacketTargetProvider?.Invoke() ?? false)
            {
                requirements =
                    SharedCameraPacketTargetRequirements.GlobalShaderPacket |
                    SharedCameraPacketTargetRequirements.SceneViewViewportContent |
                    SharedCameraPacketTargetRequirements.CameraRelativeInstanceData;
            }

            for (int index =
                     s_AdditionalSharedCameraPacketTargetRegistrations.Count - 1;
                 index >= 0;
                 index--)
            {
                AdditionalSharedCameraPacketTargetRegistration registration =
                    s_AdditionalSharedCameraPacketTargetRegistrations[index];
                try
                {
                    requirements |= registration.Provider.Invoke();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    registration.Dispose();
                }
            }

            if ((requirements &
                 SharedCameraPacketTargetRequirements.GlobalShaderPacket) == 0)
            {
                requirements &=
                    ~(SharedCameraPacketTargetRequirements.SceneViewViewportContent |
                      SharedCameraPacketTargetRequirements.CameraRelativeInstanceData);
            }

            return requirements;
        }

        /// <summary>
        /// 別asmdefのScene BRGが、beginCameraRenderingで確定したcamera packetを
        /// 自身のcamera別GPU領域へ転送するためのsinkです。
        /// </summary>
        internal static Action<Camera, SharedCameraPacket> SharedCameraPacketSink;

        /// <summary>
        /// 現在の変形対象 Renderer 一覧（自動収集結果）です。
        /// 未収集（dirty）なら参照時に収集します。
        /// </summary>
        public static IReadOnlyList<Renderer> Targets
        {
            get
            {
                EnsureTargetsCollected();
                return s_Targets;
            }
        }

        /// <summary>
        /// 現在の変形対象 Terrain 一覧（自動収集結果）です。
        /// 未収集（dirty）なら参照時に収集します。
        /// </summary>
        public static IReadOnlyList<Terrain> TerrainTargets
        {
            get
            {
                EnsureTargetsCollected();
                return s_TerrainTargets;
            }
        }

        /// <summary>専用頂点変換を持たずfloat経路へ倒すworld-space Renderer数です。</summary>
        public static int DedicatedWorldSpaceFallbackCount
        {
            get
            {
                EnsureTargetsCollected();
                return s_DedicatedWorldSpaceFallbackTargets.Count;
            }
        }

        /// <summary>指定Rendererが事前分類済みworld-space fallback対象かを返します。</summary>
        public static bool IsDedicatedWorldSpaceFallback(Renderer renderer)
        {
            EnsureTargetsCollected();
            return renderer != null && s_DedicatedWorldSpaceFallbackTargets.Contains(renderer);
        }

        /// <summary>起動後にUnity Consoleへ同期発行した互換警告callback数です。</summary>
        internal static int CompatibilityWarningCallbackCount => s_CompatibilityWarningCallbackCount;

        /// <summary>dirty refreshで確定したordinary Unity Transform fast候補数です。</summary>
        internal static int FastUnityTransformTargetCount => s_FastUnityTransformTargets.Count;

        /// <summary>Camera hot-pathで走査するprecise fallback数です。</summary>
        internal static int PreciseTargetCount => s_PreciseTargets.Count;

        /// <summary>Camera hot-pathに残るTextMeshProラベルRenderer数です。</summary>
        /// <remarks>
        /// TMProへのRuntime assembly参照を増やさず、診断要求時だけComponent名で判定します。
        /// 通常描画フレームからは呼び出しません。
        /// </remarks>
        internal static int PreciseTextMeshProTargetCount
        {
            get
            {
                int count = 0;
                foreach (Renderer renderer in s_PreciseTargets)
                {
                    if (renderer != null &&
                        renderer.gameObject.GetComponent("TextMeshPro") != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>BRG等から明示的にLegacy warp対象外へ指定されたRenderer数です。</summary>
        internal static int WarpExcludedTargetCount => s_WarpExcluded.Count;

        /// <summary>Legacy warpの除外対象です。物理ベイクは恒久抑止の有無も照合します。</summary>
        internal static IReadOnlyCollection<Renderer> WarpExcludedRenderers => s_WarpExcluded;

        /// <summary>除外集合とLegacy対象集合へ同時に残る不正なRenderer数です。</summary>
        internal static int WarpExcludedLegacyOverlapCount
        {
            get
            {
                int count = 0;
                foreach (Renderer renderer in s_WarpExcluded)
                {
                    if (renderer != null &&
                        (s_Targets.Contains(renderer) || s_PreciseTargets.Contains(renderer) ||
                         s_FastUnityTransformSet.Contains(renderer)))
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>Camera hot-pathに残るprecise対象のRenderer型別内訳です。</summary>
        internal static (int Mesh, int Skinned, int Line, int Particle, int Other)
            PreciseTargetTypeCounts
        {
            get
            {
                int mesh = 0;
                int skinned = 0;
                int line = 0;
                int particle = 0;
                int other = 0;
                foreach (Renderer renderer in s_PreciseTargets)
                {
                    switch (renderer)
                    {
                        case MeshRenderer:
                            mesh++;
                            break;
                        case SkinnedMeshRenderer:
                            skinned++;
                            break;
                        case LineRenderer:
                            line++;
                            break;
                        case ParticleSystemRenderer:
                            particle++;
                            break;
                        default:
                            other++;
                            break;
                    }
                }

                return (mesh, skinned, line, particle, other);
            }
        }

        /// <summary>precise MeshRendererのうち実際に描画可能なMeshを持つ件数です。</summary>
        internal static (int Drawable, int MissingFilter, int MissingMesh, int EmptyMesh)
            PreciseMeshDrawableCounts
        {
            get
            {
                int drawable = 0;
                int missingFilter = 0;
                int missingMesh = 0;
                int emptyMesh = 0;
                foreach (Renderer target in s_PreciseTargets)
                {
                    if (target is not MeshRenderer renderer)
                    {
                        continue;
                    }

                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null)
                    {
                        missingFilter++;
                    }
                    else if (filter.sharedMesh == null)
                    {
                        missingMesh++;
                    }
                    else if (filter.sharedMesh.subMeshCount <= 0)
                    {
                        emptyMesh++;
                    }
                    else
                    {
                        drawable++;
                    }
                }

                return (drawable, missingFilter, missingMesh, emptyMesh);
            }
        }

        /// <summary>precise対象の派生・表示状態の内訳です。</summary>
        internal static (int HiddenHierarchy, int RigidAnchor, int ForceOff,
            int Disabled, int Inactive) PreciseTargetStateCounts
        {
            get
            {
                int hiddenHierarchy = 0;
                int rigidAnchor = 0;
                int forceOff = 0;
                int disabled = 0;
                int inactive = 0;
                foreach (Renderer renderer in s_PreciseTargets)
                {
                    if (renderer == null)
                    {
                        continue;
                    }

                    if (s_RigidAnchor.Contains(renderer))
                    {
                        rigidAnchor++;
                    }
                    if (renderer.forceRenderingOff)
                    {
                        forceOff++;
                    }
                    if (!renderer.enabled)
                    {
                        disabled++;
                    }
                    if (!renderer.gameObject.activeInHierarchy)
                    {
                        inactive++;
                    }

                    for (Transform current = renderer.transform;
                         current != null;
                         current = current.parent)
                    {
                        HideFlags flags = current.gameObject.hideFlags | current.hideFlags;
                        if ((flags & (HideFlags.DontSaveInEditor |
                                      HideFlags.HideAndDontSave)) == 0)
                        {
                            continue;
                        }

                        hiddenHierarchy++;
                        break;
                    }
                }

                return (hiddenHierarchy, rigidAnchor, forceOff, disabled, inactive);
            }
        }

        /// <summary>指定RendererがCamera hot-pathのprecise対象かを返します。</summary>
        internal static bool IsPreciseTarget(Renderer renderer) =>
            renderer != null && s_PreciseTargets.Contains(renderer);

        /// <summary>共有の頂点変換と Camera ごとの一時 Bounds を使う対象数です。</summary>
        internal static int SharedUnityTransformBoundsTargetCount =>
            s_SharedUnityTransformBoundsTargets.Count;

        /// <summary>指定 Renderer が共有の頂点変換と一時 Bounds を使うかを返します。</summary>
        internal static bool IsSharedUnityTransformBoundsTarget(Renderer renderer) =>
            renderer != null && s_SharedUnityTransformBoundsSet.Contains(renderer);

        // 骨格の分類は対象収集時の判定を使い、ソートに影響する材質は描画時に全スロットを確認する。
        internal static bool IsOpaqueSharedSkin(SkinnedMeshRenderer skin) =>
            IsSharedUnityTransformBoundsTarget(skin) && AreOpaqueSharedFastMaterials(skin);

        /// <summary>実際にHierarchyへpose providerを探索した累積回数です。</summary>
        internal static long PoseProviderSearchCount => s_PoseProviderSearchCount;

        /// <summary>provider不在を負キャッシュしたRenderer数です。</summary>
        internal static int NegativePoseProviderTargetCount => s_NoPoseProviderTargets.Count;

        /// <summary>Camera非依存Logical render state cacheのhit、miss、常駐数です。</summary>
        internal static (long Hits,long Misses,int Count) CameraIndependentRenderStateCacheWork =>
            (s_CameraIndependentRenderStateHitCount,
             s_CameraIndependentRenderStateMissCount,
             s_CameraIndependentRenderStates.Count);

        internal static bool PreciseBasisResidentCacheEnabledForDebug =>
            s_PreciseBasisResidentCacheEnabledForDebug;

        internal static (long Hits, long Misses, int Count) RadialBasisResidentCacheWork =>
            (s_RadialBasisResidentHitCount,
             s_RadialBasisResidentMissCount,
             s_RadialBasisResidents.Count);

        internal static void SetPreciseBasisResidentCacheEnabledForDebug(bool enabled)
        {
            if (s_PreciseBasisResidentCacheEnabledForDebug == enabled)
            {
                return;
            }

            s_PreciseBasisResidentCacheEnabledForDebug = enabled;
            s_RadialBasisResidents.Clear();
            s_PreciseHistories.Clear();
            s_RadialBasisRemovalScratch.Clear();
            s_RadialBasisResidentHitCount = 0;
            s_RadialBasisResidentMissCount = 0;
        }

        /// <summary>直近Cameraのpose評価、MPB、Bounds、precise件数です。</summary>
        internal static (int Pose, int Mpb, int Bounds, int Precise) LastCameraWork =>
            (s_LastCameraPoseEvaluatedCount, s_LastCameraMpbWriteCount,
             s_LastCameraBoundsBuildCount, s_LastCameraPreciseFallbackCount);

        /// <summary>直近Cameraへ記録した共有packetとCamera IDです。</summary>
        internal static SharedCameraPacket LastSharedCameraPacket => s_LastSharedCameraPacket;
        internal static EntityId LastSharedPacketCameraId => s_LastSharedPacketCameraId;

        /// <summary>
        /// 指定Cameraへ最後に公開した共有packetを取得します。GPU globalの現在値ではなく、
        /// Camera callbackでそのCameraへ書き込んだ値を返すため、複数Cameraが同一Editor
        /// frameに描画される場合の診断に使用できます。
        /// </summary>
        internal static bool TryGetSharedCameraPacket(
            EntityId cameraId, out SharedCameraPacket packet)
        {
            packet = default;
            return cameraId != EntityId.None &&
                s_SharedCameraPackets.TryGetValue(cameraId, out packet);
        }

        /// <summary>論理Viewport veto cacheの再計算・走査・Material取得の累積回数です。</summary>
        internal static (long Refreshes, long RendererScans, long MaterialReads)
            ViewportVetoCacheWork =>
                (s_ViewportVetoRefreshCount,
                 s_ViewportVetoRendererScanCount,
                 s_ViewportVetoMaterialReadCount);

        /// <summary>指定Rendererが現在fast集合に属するかを返します。</summary>
        internal static bool IsFastUnityTransformTarget(Renderer renderer) =>
            renderer != null && s_FastUnityTransformSet.Contains(renderer);

        /// <summary>
        /// 対象一覧が未収集なら収集します。
        /// <para>
        /// 収集はもともとカメラ描画（beginCameraRendering）のタイミングでしか走らないため、
        /// 「まだ一度も描画していない」状態で一覧を読むと空が返ります。Editor の UI は
        /// 描画とは無関係に一覧を参照する（例: シーンが System A 構成かどうかの判定）ので、
        /// 参照側から見て常に正しい内容になるよう、ここで必要なら収集します。
        /// </para>
        /// </summary>
        public static void EnsureTargetsCollected()
        {
            // 初期化callbackより先に公開queryが来ても、収集後の変更通知を取り逃しません。
            EnsureSubscribed();
            if (IsTargetCacheStale())
            {
                RefreshTargets();
            }
        }

        /// <summary>
        /// 現在収集されている「実際に描かれる」Radial対象が、Scene View用の高精度オブジェクト
        /// 相対座標を解釈できるかを返します。未対応シェーダーが1つでもあれば仮想原点へ移行せず、
        /// 従来のfloat描画を維持します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>この経路で必ず隠される対象は拒否権を持ちません。</b>
        /// <see cref="ApplyMaterialCompatibility"/>は、LogicalTransform配下で
        /// <c>SupportsLogicalRadialMaterial</c>がfalseのRendererを
        /// <see cref="Renderer.forceRenderingOff"/>で必ず隠します。仮想ビューポートを使うのは
        /// 対数(Radial)・比較モードのScene View、つまりその隠蔽が働く非identity経路だけなので、
        /// 隠される対象が誤配置されることは原理的にありません。
        /// </para>
        /// <para>
        /// 以前はこの除外が無く、<b>一度も描かれない1個のRenderer</b>（実機では非Radialマテリアルの
        /// <c>Cube</c>）が仮想ビューポート全体を拒否していました。その結果Scene Viewは
        /// 安全域(<c>LogicalPhysicalSafety.Limit</c>)の外を表現する手段を失い、
        /// 論理ピボットが安全域外へ出た瞬間に物理ピボットが原点へピン留めされて
        /// 「飛行するとワールド原点が画面中央へ吸い寄せられ、いくら速度を上げても進まない」という
        /// 症状になっていました（実機のEditor.logで確定済み）。
        /// </para>
        /// <para>
        /// LogicalTransform配下<b>でない</b>未対応Rendererは素のfloat座標でそのまま描かれるため、
        /// 従来どおり拒否権を持ちます。仮想原点へ移ると位置が破綻するのはこちらです。
        /// </para>
        /// </remarks>
        public static bool SupportsSceneViewViewport()
        {
            return !TryGetViewportVeto(out string _);
        }

        /// <summary>
        /// 仮想ビューポートを拒否している対象があれば、その名前とともにtrueを返します。
        /// 拒否理由をUIへ名指しで出すための診断APIです。
        /// </summary>
        /// <param name="reason">拒否理由。拒否が無い場合は<c>null</c>です。</param>
        public static bool TryGetViewportVeto(out string reason)
        {
            EnsureTargetsCollected();
            reason = s_ViewportVetoReason;
            return s_ViewportVetoCacheValid
                ? s_HasViewportVeto
                : true;
        }

        /// <summary>
        /// 仮想ビューポートを拒否している理由を、UIが対処を案内できる種類と対象で返します。
        /// </summary>
        /// <param name="kind">拒否の種類。拒否が無い場合は<see cref="ViewportVetoKind.None"/>です。</param>
        /// <param name="culprit">原因のRenderer／Terrain。特定できない場合は<c>null</c>です。</param>
        public static bool TryGetViewportVeto(out ViewportVetoKind kind, out UnityEngine.Object culprit)
        {
            EnsureTargetsCollected();
            if (!s_ViewportVetoCacheValid)
            {
                kind = ViewportVetoKind.Pending;
                culprit = null;
                return true;
            }

            kind = s_HasViewportVeto ? s_ViewportVetoKind : ViewportVetoKind.None;
            culprit = s_HasViewportVeto ? s_ViewportVetoCulprit : null;
            return s_HasViewportVeto;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetAdditionalSharedCameraPacketTargetRegistrations()
        {
            s_AdditionalSharedCameraPacketTargetRegistrations.Clear();
            AdditionalSharedCameraPacketTargetProvider = null;
            s_Dirty = true;
            s_HasTargetCacheStamp = false;
            InvalidateViewportVetoCache();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RuntimeInit()
        {
            EnsureSubscribed();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void EditorInit()
        {
            EnsureSubscribed();
        }
#endif

        /// <summary>
        /// <c>RadialWarp.hlsl</c> の恒等センチネル（<c>OMNI_RADIAL_MODE_IDENTITY</c>）です。
        /// 写像を行わない描画（ワープ無効・RadialCamera 無し・正投影）にだけ配る値で、
        /// 写像する描画は <see cref="SmoothLogModeValue"/> です。曲線の選択はありません。
        /// </summary>
        private const float IdentityModeValue = -1f;

        /// <summary>
        /// <c>RadialWarp.hlsl</c> の Smooth Log（<c>OMNI_RADIAL_MODE_SMOOTHLOG</c>）です。写像する描画は常にこの値です。
        /// </summary>
        private const float SmoothLogModeValue = 0f;

        private static bool s_WarpEnabled = true;

        /// <summary>
        /// ワープ全体のキルスイッチです。false の間は<b>マテリアルを一切触らずに</b>
        /// 恒等パラメータを配布し、見た目を圧縮なしへ戻します。
        /// <para>
        /// ビューごとに切ることはできません。<c>Shader.SetGlobal*</c> と共有ランタイム
        /// インスタンスは構造的にグローバルなので、per-view の恒等は原理的に嘘になります。
        /// Game View も含めて全部止まる、という前提で使ってください。
        /// </para>
        /// <para>
        /// 素の static なので、ドメインリロードやビルドされたプレイヤーでは常に true に戻ります。
        /// 常設の製品GUIには公開しません。テストコード、またはFunctions検証Scene限定の
        /// Editor比較セッションで一時的に使用し、終了・Scene切替・Reload時に復元します。
        /// 対象Shaderだけを元URP版へ戻す機能ではなく、全Camera共通の診断スイッチです。
        /// </para>
        /// </summary>
        public static bool WarpEnabled
        {
            get => s_WarpEnabled;
            set
            {
                if (s_WarpEnabled == value) return;
                s_WarpEnabled = value;
                if (!value)
                {
                    RestoreCameraScopedBounds();
                    RestoreAllFastUnityTransformState();
                }
                else
                {
                    // 次のRadial Cameraがprecise値を上書きするため、OFF時の準備記録だけ破棄します。
                    s_PreciseIdentityPreparedTargets.Clear();
                    s_PreciseIdentityMpbRevalidationTargets.Clear();
                }

                // 遠景キャッシュは「カメラが動かなければ書かない」ので、
                // 明示的に無効化しないと切替が遠景へ届きません。
                RadialFarFieldCache.InvalidateAll();
                MarkDirty();
            }
        }

        /// <summary>
        /// 指定 Renderer を対象収集から除外するかどうかを設定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="RefreshTargets"/> は<b>シーン中の全 Renderer を走査してマテリアルだけで</b>
        /// 判定するため、Radial マテリアルを載せた一時オブジェクトは作った瞬間に対象へ入ります。
        /// Scene View の比較表示が置く「ワープ前の位置のプロキシ」は、まさに元マテリアルを
        /// そのまま使うのでこれに該当し、除外しないとワープ値を書き込まれて実物と重なります。
        /// </para>
        /// <para>
        /// 除外は<b>その場で</b>効かせます（再収集を待ちません）。待つと1フレームだけワープ値を
        /// 書かれ、プロキシが実物へ吸い寄せられて見えるためです。
        /// </para>
        /// </remarks>
        public static void SetWarpExcluded(Renderer renderer, bool excluded)
        {
            if (renderer == null)
            {
                return;
            }

            bool changed = excluded
                ? s_WarpExcluded.Add(renderer)
                : s_WarpExcluded.Remove(renderer);
            if (!changed)
            {
                return;
            }

            if (excluded)
            {
                // fast-pathはCamera loopで触らないため、除外時だけはここでone-time状態を即時解除する。
                // 通常対象は従来どおり一覧から外し、Hierarchy由来のdirtyへ委ねます。
                DeactivateFastUnityTransformTarget(renderer);
                s_Targets.Remove(renderer);
                s_PreciseTargets.Remove(renderer);
                // hierarchyChangedに依存せず、直接のtarget遷移でも次の問い合わせ前に再収集します。
                InvalidateTargetCache(
                    OmniRenderCacheDomain.RendererCompatibility |
                    OmniRenderCacheDomain.PersistentOwnership,
                    OmniRenderCacheChangeReason.RendererStateChanged,
                    requestRepaint: false);
                return;
            }

            // 解除側は「次の収集で対象へ戻す」しかないので、ここでは再収集を予約します。
            InvalidateTargetCache(
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.PersistentOwnership,
                OmniRenderCacheChangeReason.RendererStateChanged,
                requestRepaint: false);
        }

        /// <summary>
        /// この Renderer を「アンカー1点だけ写像し、局所形状は剛体＋等方スケールで運ぶ」
        /// 対象にします。
        /// </summary>
        /// <param name="renderer">対象。null は無視します。</param>
        /// <param name="rigid">剛体アンカーにするなら true。</param>
        /// <remarks>
        /// <para>
        /// <b>アンカーから見て狭い距離比・立体角に収まる対象（ラベル・UI・小さな構造物）用です。</b>
        /// 地形のように広がる対象には使いません。
        /// <c>RadialWarp</c> は非線形写像なので、per-vertex に任せると頂点ごとに圧縮率が変わって
        /// 形が変わります。球のような実体ではその変形こそが見せたい絵ですが、文字は読めなくなります。
        /// </para>
        /// <para>
        /// 崩れ量を決めるのはメッシュの絶対サイズではなく、ワープ中心から見た<b>距離比と立体角</b>です。
        /// 半径方向の局所倍率は対数域で <c>S/(d*ln2)</c> なので d1〜d2 を跨ぐと比 <c>d2/d1</c> だけ
        /// 厚みの縮み方が変わり、接線方向は実寸倍率 <c>mapped(d)/d</c> が d 依存なので広い立体角の
        /// 平面は球殻へ曲がります。
        /// </para>
        /// <para>
        /// これは順序の入れ替えではなく<b>近似</b>です（<c>warp(S*p) != S*warp(p)</c>）。アンカー点に
        /// おける写像の線形化を局所形状全体へ適用しているだけなので、対象がアンカーから見て狭い
        /// 距離比・立体角に収まっているときだけ妥当です。
        /// </para>
        /// <para>
        /// <see cref="SetWarpExcluded"/> と<b>併用しないでください</b>。除外された Renderer は
        /// <c>s_Targets</c> に載らず、剛体パラメータを書く経路
        /// （<c>WriteCameraScopedRadialTransform</c>）自体が走りません。
        /// </para>
        /// <para>
        /// ShaderGraph 経路は非対応です（<c>_RadialGlobal_UseRadialTransform</c> と同じ制約。
        /// ShaderGraph は <c>OmniRadialObjectToWarpedWorld</c> を経由しません）。
        /// 手書き／パッチ済みシェーダーでは、CBUFFER 宣言が共有 include の
        /// <c>RadialInject.hlsl</c> 側にあるため再パッチ不要で有効になります。
        /// </para>
        /// <para>
        /// <b>一時的な指定です。</b>マテリアルの SubShader タグ
        /// （<c>"OmniRadialRigidAnchor" = "True"</c>、Manager生成TMP sidecar等）が
        /// 唯一の真実であり、次回の <see cref="RefreshTargets"/>（Hierarchy 変更・シーン読込等で
        /// dirty になったとき）で正式契約どおりに上書きされます。恒常的に剛体アンカーへ
        /// したい場合は、Rendererと同じGameObjectへ
        /// <see cref="Omni.Logical.IRadialRigidAnchorProvider"/>を実装するComponentを付けるか、
        /// マテリアルへタグを持つ手書きシェーダーを割り当ててください。
        /// このメソッドは診断・テスト用です。
        /// </para>
        /// </remarks>
        public static void SetRigidAnchorWarp(Renderer renderer, bool rigid)
        {
            if (renderer == null)
            {
                return;
            }

            if (rigid)
            {
                if (!s_RigidAnchor.Add(renderer))
                {
                    return;
                }

                // 手動overrideは次の明示dirtyまで有効です。global refreshを予約すると、
                // shader tagを正本とするRefreshTargetsが同じCamera開始時にoverrideを即座に消します。
                // fast対象だけをその場でprecise小集合へ移し、次Cameraでrigid packetを書きます。
                DeactivateFastUnityTransformTarget(renderer);
                if (s_Targets.Contains(renderer) && !s_PreciseTargets.Contains(renderer))
                {
                    s_PreciseTargets.Add(renderer);
                }

                return;
            }

            // 解除後も現在のprecise集合に残せば、次CameraでUseRigidAnchor=0を確実に配布できます。
            // fastへの再分類は既存の次回dirty refreshへ委ね、Camera hot-pathへ全件走査を戻しません。
            s_RigidAnchor.Remove(renderer);
        }
        /// <summary>この Renderer が剛体アンカーワープ対象かを返します。</summary>
        public static bool IsRigidAnchorWarp(Renderer renderer)
        {
            return renderer != null && s_RigidAnchor.Contains(renderer);
        }

        /// <summary>
        /// この Renderer が <see cref="SetWarpExcluded"/> によって対象収集から除外されているかを
        /// 返します。除外された Renderer は <see cref="s_Targets"/> に載らず、ワープ値を
        /// 一切書き込まれません（診断・テスト用の読み取り専用アクセサです）。
        /// </summary>
        public static bool IsWarpExcluded(Renderer renderer)
        {
            return renderer != null && s_WarpExcluded.Contains(renderer);
        }

        /// <summary>
        /// RuntimeコードがRenderer.sharedMaterials/renderQueue、またはfast対象のscale階層を差し替えた後に呼び、
        /// 互換分類を次Cameraで再構築します。位置・回転はunity_ObjectToWorldから直接読むため通知不要です。
        /// Inspector/Scene変更は既存Editor hookが検知しますが、任意のRuntime代入はこの通知が正本です。
        /// </summary>
        public static void NotifyRendererCompatibilityChanged(Renderer renderer)
        {
            if (renderer != null)
            {
                s_SharedUnityTransformMpbRevalidationTargets.Add(renderer);
                s_NativeFallbackMpbRevalidationTargets.Add(renderer);
                s_PreciseIdentityMpbRevalidationTargets.Add(renderer);
                EnsureSubscribed();
                InvalidateTargetCache(
                    OmniRenderCacheDomain.RendererCompatibility,
                    OmniRenderCacheChangeReason.MaterialReferenceChanged,
                    requestRepaint: true);
            }
        }

        /// <summary>対象一覧を次回カメラ描画時に再スキャンさせます。</summary>
        public static void MarkDirty()
        {
            EnsureSubscribed();
            InvalidateTargetCache(
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.RendererState,
                OmniRenderCacheChangeReason.ManualRefresh,
                requestRepaint: true);
        }

        /// <summary>指定正本の世代だけを進め、target派生値を次のcold refreshへ送ります。</summary>
        private static void InvalidateTargetCache(
            OmniRenderCacheDomain domains,
            OmniRenderCacheChangeReason reason,
            bool requestRepaint)
        {
            OmniRenderCacheCoherency.Invalidate(domains, reason);
            s_Dirty = true;
            InvalidateViewportVetoCache();
            if (requestRepaint)
            {
                RepaintSceneViewsInEditMode();
            }
        }

        private static bool IsTargetCacheStale()
        {
            return s_Dirty || !s_HasTargetCacheStamp ||
                   !OmniRenderCacheCoherency.IsCurrent(
                       s_TargetCacheStamp,
                       TargetCacheDependencies);
        }

        /// <summary>次のtarget refreshが完了するまで、古いveto結果を利用不能にします。</summary>
        private static void InvalidateViewportVetoCache()
        {
            s_ViewportVetoCacheValid = false;
            s_HasViewportVeto = true;
            s_ViewportVetoReason = ViewportVetoPendingReason;
            s_ViewportVetoKind = ViewportVetoKind.Pending;
            s_ViewportVetoCulprit = null;
            ViewportVetoInvalidated?.Invoke();
        }

        /// <summary>収集済み対象を破棄します（テスト用）。</summary>
        public static void ClearAll()
        {
            RadialLightPresentation.ClearAll();
            RadialCameraPhysicalOrigin.ClearAll();
            RadialLodGroupPresentation.ClearAll();
            RadialVfxRendererRegistry.Clear();
            RadialVfxAnchorTable.Clear();
            // 非保存Terrain patchを先に解除し、Native Terrain表示を必ず復元します。
            RadialTerrainPatchRegistry.ReleaseAll();
            s_TerrainPatchRenderers.Clear();
            Omni.Logical.RenderProxyRegistry.RestoreAll();
            RestoreCameraScopedBounds();
            RadialIndexedRendererCulling.ClearAll();
            RestoreAllFastUnityTransformState();
            RestoreAllCameraSortModes();
            RestoreRuntimeMaterialInstances();
            RadialCullingSystem.ClearAll();
            RadialFarFieldCache.ClearAll();
            RadialViewRegistry.ClearAll();
            RestoreAllCameraOverrides();
            s_Targets.Clear();
            s_PreciseTargets.Clear();
            s_FastUnityTransformTargets.Clear();
            s_FastUnityTransformSet.Clear();
            s_SharedUnityTransformBoundsTargets.Clear();
            s_SharedUnityTransformBoundsSet.Clear();
            s_SharedFailOpenSet.Clear();
            s_SharedUnityTransformPreparedTargets.Clear();
            s_SharedUnityTransformMpbRevalidationTargets.Clear();
            s_NativeFallbackPreparedTargets.Clear();
            s_NativeFallbackMpbRevalidationTargets.Clear();
            s_PreciseIdentityPreparedTargets.Clear();
            s_PreciseIdentityMpbRevalidationTargets.Clear();
            s_TerrainTargets.Clear();
            s_NonRadialTargets.Clear();
            s_NonRadialTerrainTargets.Clear();
            s_RadialCompatibleTargets.Clear();
            s_RadialIncompatibleTargets.Clear();
            s_DedicatedWorldSpaceFallbackTargets.Clear();
            s_DynamicWorldSpaceFallbackCandidates.Clear();
            s_DedicatedWorldSpaceWarned.Clear();
            s_CompatibilityWarnings.Clear();
            s_CompatibilityWarningKinds.Clear();
            s_PoseProviders.Clear();
            s_NoPoseProviderTargets.Clear();
            s_PoseProviderScratch.Clear();
            s_PoseProviderSearchCount = 0;
            s_CameraIndependentRenderStates.Clear();
            s_PreciseHistories.Clear();
            s_CameraIndependentRenderStateHitCount = 0;
            s_CameraIndependentRenderStateMissCount = 0;
            s_RadialBasisResidents.Clear();
            s_RadialBasisRemovalScratch.Clear();
            s_RadialBasisResidentHitCount = 0;
            s_RadialBasisResidentMissCount = 0;
            s_CompatibilityWarningCallbackCount = 0;
            s_ViewportVetoRefreshCount = 0;
            s_ViewportVetoRendererScanCount = 0;
            s_ViewportVetoMaterialReadCount = 0;
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.AllPersistent,
                OmniRenderCacheChangeReason.CacheReset);
            s_Dirty = true;
            s_HasTargetCacheStamp = false;
            InvalidateViewportVetoCache();
        }

        /// <summary>
        /// <see cref="Camera.cullingMatrix"/> / <see cref="Camera.projectionMatrix"/> の上書きが
        /// 残っている全カメラを復元します。これらは非シリアライズのネイティブ実行時プロパティなので、
        /// 明示的に解除しない限り、上書きしたカメラが二度と描画されなくても残り続けます。
        /// </summary>
        public static void RestoreAllCameraOverrides()
        {
            RadialVfxAnchorTable.RestoreCameraTags();
            RadialIndexedRendererCulling.AbortActiveCamera();
            RadialRendererBoundsRegistry.AbortScope();
            RestoreAllFastUnityTransformState();
            // Material互換性判定がこのCameraだけ一時的に隠したRendererも、Domain Reload・
            // Scene切替・検証中断ではendCameraRenderingが来ないことがあります。追跡Listが
            // static消失する前に必ず戻さないと、所有者の無いforceRenderingOff=trueが残ります。
            RestoreCameraScopedVisibility();
            InvalidateTargetCache(
                OmniRenderCacheDomain.RendererState |
                OmniRenderCacheDomain.View,
                OmniRenderCacheChangeReason.CacheReset,
                requestRepaint: false);
            RadialCullingSystem.ClearAll();
            if (s_CullingOverridden.Count > 0)
            {
                var cullingSnapshot = new List<Camera>(s_CullingOverridden);
                foreach (Camera cam in cullingSnapshot) RestoreCullingMatrix(cam);
            }

            RadialCameraProjectionOverrides.RestoreAll();


        }

        /// <summary>
        /// 指定カメラの <see cref="Camera.cullingMatrix"/> / <see cref="Camera.projectionMatrix"/> の
        /// 上書きを復元します。
        /// 上書きされていなければ何もしません（no-op）。
        /// </summary>
        public static void RestoreCameraOverrides(Camera camera)
        {
            if (camera == null) return;
            RadialVfxAnchorTable.RestoreCameraTags(camera);
            RestoreCameraScopedBounds();
            RestoreCameraScopedVisibility();
            RadialCullingSystem.ClearAll();
            RestoreSafeSortMode(camera);
            RadialCameraProjectionOverrides.Restore(camera);
            ResetStandardCullingMatrix(camera);
        }

        private static void EnsureSubscribed()
        {
            if (s_Subscribed)
            {
                return;
            }

            RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
            RenderPipelineManager.endContextRendering += OnEndContextRendering;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            Camera.onPreCull += OnCameraPreCull;
            Camera.onPostRender += OnCameraPostRender;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += OnSceneUnloaded;
            // veto理由もキャッシュされるため、locale revisionをtarget revisionと同様に再評価します。
            OmniL10n.Changed += MarkDirty;
            // 階層やproxy分類の変更に伴う収集結果とvetoの失効を、収集側が所有します。
            Omni.Logical.Transform.CollectionsChanged += MarkDirty;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.hierarchyChanged += OnEditorHierarchyChanged;

            // hierarchyChanged はシーンオープンに直結したタイミング保証を持たない汎用シグナル
            // です。SceneManager.sceneLoaded は Editor の「シーンを開く」操作では発火しない
            // （ランタイムのシーンロード専用）ため、これが無いと「シーンを開いてから最初に
            // 対象が収集されるまで」に不定のタイムラグが生じます。その間、対象RendererはMPBが
            // 一度も書かれず、シェーダーProperties既定値（Mode=2の原点中心ワープ。恒等ではない）
            // のまま描画され、画角の外へ飛んで実質的に見えなくなります。姉妹システム
            // （OrthoScenePreviewRenderer、Omni.Logical.LinearReferenceMeshRenderer）は既にこの
            // イベントを購読しており、ここも同じパターンで揃えます。
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += OnEditorSceneOpened;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing += OnEditorSceneClosing;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += OnEditorSceneClosed;

            // ── ランタイムインスタンスがディスクや境界を跨がないようにする ──
            //
            // EnsureRuntimeMaterialInstances は renderer.sharedMaterials を
            // 「(Omni Runtime)」という *アセットではない* クローンへ差し替えます。
            // 元の配列は static 辞書 s_RuntimeOriginalMaterials にしか無いので、
            // 差し替え中に下のいずれかが起きると元へ戻す手段が消え、
            // シーンに非永続オブジェクトの参照が焼き付いて fake-null になります。
            //
            //   - ドメインリロード（C# 保存・再コンパイル）→ static 辞書が消滅
            //   - シーン保存                                → クローン参照がディスクへ
            //   - Play モード入り                           → 状態を持ち越さない
            //   - Editor 終了                               → 同上
            //
            // 2026-08-01 に TerminalScene で約 120 箇所がダングリングした事故と同じ形です。
            // 特に sceneSaving が重要で、これがあれば「クローン参照がディスクに書かれる」
            // ことが原理的になくなります。
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreCameraScopedBounds;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreAllFastUnityTransformState;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreAllCameraSortModes;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreRuntimeMaterialInstances;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreAllCameraOverrides;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Omni.Logical.RenderProxyRegistry.RestoreAll;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RadialViewRegistry.ClearAll;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEditor.EditorApplication.quitting += RestoreCameraScopedBounds;
            UnityEditor.EditorApplication.quitting += RestoreAllFastUnityTransformState;
            UnityEditor.EditorApplication.quitting += RestoreAllCameraSortModes;
            UnityEditor.EditorApplication.quitting += RestoreRuntimeMaterialInstances;
            UnityEditor.EditorApplication.quitting += RestoreAllCameraOverrides;
            UnityEditor.EditorApplication.quitting += Omni.Logical.RenderProxyRegistry.RestoreAll;
            UnityEditor.EditorApplication.quitting += RadialViewRegistry.ClearAll;
#endif
            s_Subscribed = true;
            MarkDirty();
        }

#if UNITY_EDITOR
        private static void OnEditorSceneOpened(
            UnityEngine.SceneManagement.Scene scene,
            UnityEditor.SceneManagement.OpenSceneMode mode)
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology,
                OmniRenderCacheChangeReason.SceneTopologyChanged);
            ResetForSceneTopologyChange();
        }

        // Rendererが残っていてもsceneClosedではTransform hierarchyを参照できない場合があるため、
        // Boundsと描画用の一時状態は破棄前に返却します。
        private static void OnEditorSceneClosing(UnityEngine.SceneManagement.Scene scene, bool removingScene)
        {
            ResetForSceneTopologyChange();
        }
        private static void OnEditorSceneClosed(UnityEngine.SceneManagement.Scene scene)
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology,
                OmniRenderCacheChangeReason.SceneTopologyChanged);
            ResetForSceneTopologyChange();
        }

        private static void OnEditorHierarchyChanged()
        {
            InvalidateTargetCache(
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.RendererState,
                OmniRenderCacheChangeReason.HierarchyMembershipChanged,
                requestRepaint: true);
        }

        private static void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
        {
            RestoreAllCameraOverrides();
            Omni.Logical.RenderProxyRegistry.RestoreAll();
            RestoreCameraScopedBounds();
            RestoreAllFastUnityTransformState();
            InvalidateTargetCache(
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.RendererState,
                OmniRenderCacheChangeReason.CacheReset,
                requestRepaint: false);
            RestoreRuntimeMaterialInstances();
        }

        private static void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange change)
        {
            if (change == UnityEditor.PlayModeStateChange.ExitingEditMode ||
                change == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                // Terrainパッチの一時非表示をPlay切替時のScene状態へ持ち込まない。
                RadialTerrainPatchRegistry.ReleaseAll();
                RestoreAllCameraOverrides();
                Omni.Logical.RenderProxyRegistry.RestoreAll();
                RestoreCameraScopedBounds();
                RestoreAllFastUnityTransformState();
                InvalidateTargetCache(
                    OmniRenderCacheDomain.SceneTopology |
                    OmniRenderCacheDomain.RendererCompatibility |
                    OmniRenderCacheDomain.View,
                    OmniRenderCacheChangeReason.CacheReset,
                    requestRepaint: false);
                RestoreRuntimeMaterialInstances();
                RadialViewRegistry.ClearAll();
            }
        }
#endif

        private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene,
            UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology,
                OmniRenderCacheChangeReason.SceneTopologyChanged);
            ResetForSceneTopologyChange();
        }

        private static void OnSceneUnloaded(UnityEngine.SceneManagement.Scene scene)
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.SceneTopology,
                OmniRenderCacheChangeReason.SceneTopologyChanged);
            ResetForSceneTopologyChange();
        }

        /// <summary>
        /// Scene構成が変わる境界で、前SceneのCamera依存状態と共有fail-open Boundsを
        /// Authoring状態へ戻します。通常Repaintでは呼ばず、Scene load/open/close/unloadの
        /// cold pathだけで実行します。前Sceneの遠距離Cameraが拡張したcoverageを次Sceneへ
        /// 引き継ぐと、Unity標準カリングのAABB精度が失われるため、対象分類も全て再構築します。
        /// </summary>
        private static void ResetForSceneTopologyChange()
        {
            OmniDecalEntityGuard.InvalidateProjectors();
            ClearAll();
        }

        /// <summary>Scene境界の完全復元契約を描画なしで検証するテスト接合点です。</summary>
        internal static void ResetForSceneTopologyChangeForTesting()
        {
            ResetForSceneTopologyChange();
        }

        // 「RadialGlobal シェーダーのマテリアルを持つ Renderer / Terrain」を全走査で収集します。
        // dirty 時（シーン読込・Hierarchy 変更・初回）のみ実行し、毎フレームは走らせません。
        // internal なのは、収集条件だけを実描画なしで検証できるようにするためです（テストの接合点）。
        internal static void RefreshTargets()
        {
            RadialLodGroupPresentation.Refresh();
            using var refreshScope = OmniPerformanceMarkers.RadialTargetRefresh.Auto();
            RadialVfxRendererRegistry.Clear();
            RadialVfxAnchorTable.BeginRefresh();
            RestoreCameraScopedBounds();
            // LogicalProxyのcamera追従Boundsは分類入力ではなく、前Cameraの一時出力です。
            // これを残したままIsFastUnityTransformCandidateを評価すると、opaque MeshRendererが
            // 永久にpreciseへ張り付くため、dirty再収集の境界でnative Boundsへ戻します。
            // RefreshTargets自体がcold pathなので、通常RepaintやCameraごとの走査は増えません。
            Omni.Logical.RenderProxyRegistry.RestoreAll();
            s_Dirty = false;
            // 対象・Bindingの対応が変わったフレームは、旧Renderer→group逆引きを使わない。
            // 次の配布で各groupの初回値を全Rendererへ改めて届ける。
            RadialFarFieldCache.ClearAll();
            s_Targets.Clear();
            s_PreciseTargets.Clear();
            s_FastUnityTransformTargets.Clear();
            s_FastUnityTransformSet.Clear();
            s_SharedUnityTransformBoundsTargets.Clear();
            s_SharedUnityTransformBoundsSet.Clear();
            s_SharedFailOpenSet.Clear();
            s_CollectedSources.Clear();
            s_PoseProviders.Clear();
            s_NoPoseProviderTargets.Clear();
            s_PoseProviderScratch.Clear();
            s_CameraIndependentRenderStates.Clear();
            s_TerrainTargets.Clear();

            // 非Radialの収集先もここで空にします。以前は全体teardown（DisableAll）でしか
            // クリアしておらず、Hierarchy変更やシーン読込のたびに走るこの再収集で同じ
            // Rendererが際限なく重複蓄積していました。
            s_NonRadialTargets.Clear();
            s_NonRadialTerrainTargets.Clear();
            s_RadialCompatibleTargets.Clear();
            s_RadialIncompatibleTargets.Clear();
            s_DedicatedWorldSpaceFallbackTargets.Clear();
            s_DynamicWorldSpaceFallbackCandidates.Clear();
            s_UnityBounds = default;
            s_HasUnityBounds = false;
            s_RadialIdentityBounds = default;
            s_HasRadialIdentityBounds = false;

            // 破棄済みの除外指定を掃除します。Destroy された Renderer は Contains に
            // 引っかからなくなるだけで集合からは消えないため、放置すると比較表示を
            // 開き閉じするたびに無制限に増えます。
            s_WarpExcluded.RemoveWhere(static r => r == null);

            // 剛体アンカー指定も同じ理由で掃除します。ラベルは球を再生成するたびに
            // 作り直されるため、放置すると Count を変えるたびに集合が無制限に増えます。
            s_RigidAnchor.RemoveWhere(static r => r == null);
            s_IdentityWarp.Clear();
            RadialMaterialContract.ClearCache();
            s_IdentityWarpTerrains.Clear();

            Renderer[] renderers =
                AppendNearPatchRenderers(UnityEngine.Object.FindObjectsByType<Renderer>());
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                // 除外指定された Renderer は s_UnityBounds にも入れません。比較表示のプロキシは
                // ワープ前の位置に置いた「実物の複製」なので、Unity レンダリング設定の実距離
                // コンテンツとして FarClip の必要距離を押し広げる対象ではありません。
                if (s_WarpExcluded.Contains(r))
                {
                    continue;
                }

                // 実行中に作られ、まだ元の資産のままの VFX を、登録の前に対数用の写しへ替えます（編集中は何もしません）。
                OmniVfxCopyTable.SwapRegistered(r);

                // VFX Graph owns transient runtime materials. Even when its externalized
                // presentation shader contains the Omni properties, Renderer.sharedMaterials
                // does not expose that contract reliably. Register the dedicated VFX path
                // before the ordinary material probe so a generated VFX does not get placed
                // in the non-Radial fail-closed list.
                bool usesRadialPath = RadialVfxRendererRegistry.TryRegister(r) ||
                    UsesRadialShader(r);
                if (usesRadialPath)
                {
                    TryEncapsulateRadialIdentityBounds(r);
                    s_Targets.Add(r);
                    s_CollectedSources.Add(r);
                    RegisterPoseProvider(r);
                    EnableObjectMotionVectors(r);
                    CacheRadialTargetClassification(r);

                    // ShaderLabタグに加え、生成元Componentの明示契約も正本にする。
                    // ShaderGraphは任意SubShaderタグを安定して保持できないため、タグだけへ
                    // 同期すると公式TMP Graphへ移行したラベルが次回収集で解除される。
                    if (UsesRigidAnchorShader(r) || UsesRigidAnchorProvider(r))
                    {
                        s_RigidAnchor.Add(r);
                    }
                    else
                    {
                        s_RigidAnchor.Remove(r);
                    }

                    if (RadialIdentityWarp.IsApplied(r))
                    {
                        // 恒等の Renderer は実距離に描くため、Unity表示の実座標と同じく
                        // FarClip の必要距離に含めます。
                        s_IdentityWarp.Add(r);
                        TryEncapsulateUnityRendererBounds(r);
                    }

                    ClassifyRadialTargetPath(r);
                }
                else
                {
                    TryEncapsulateUnityRendererBounds(r);
                    if (r.GetComponentInParent<Omni.Logical.Transform>(true) != null)
                    {
                        s_NonRadialTargets.Add(r);
                    }
                }
            }

            // SphereLabelBillboard が生成する TMP ラベルは、再生成可能な派生データとして
            // DontSaveInEditor を持ちます。FindObjectsByType はそのような隠し Scene Object を
            // 返さないため、既に剛体アンカーとして登録済みのものだけをここで補完する。
            // 通常走査に載る Renderer は上でタグ同期済みなので、この経路は通常の手動指定の
            // 意味を変えず、走査外のラベルだけを描画対象へ戻します。
            foreach (Renderer r in s_RigidAnchor)
            {
                if (r == null || s_WarpExcluded.Contains(r) ||
                    !UsesRadialShader(r) || s_Targets.Contains(r))
                {
                    continue;
                }

                s_Targets.Add(r);
                s_CollectedSources.Add(r);
                RegisterPoseProvider(r);
                EnableObjectMotionVectors(r);
                CacheRadialTargetClassification(r);
                ClassifyRadialTargetPath(r);
            }

            // DontSaveの専用runtime actorだけを明示登録から補完します。一般Skinnedは変更しません。
            s_FiniteSkinnedTargetScratch.Clear();
            Omni.Logical.FiniteSkinnedPresentation.AppendRenderers(s_FiniteSkinnedTargetScratch);
            foreach (Renderer r in s_FiniteSkinnedTargetScratch)
            {
                if (r == null || !r.gameObject.activeInHierarchy || s_WarpExcluded.Contains(r) ||
                    !UsesRadialShader(r) || s_Targets.Contains(r)) continue;
                s_Targets.Add(r);
                s_CollectedSources.Add(r);
                RegisterPoseProvider(r);
                EnableObjectMotionVectors(r);
                CacheRadialTargetClassification(r);
                ClassifyRadialTargetPath(r);
            }
            s_FiniteSkinnedTargetScratch.Clear();

            // 今回の収集で精密な経路に残らなかった VFX の番号を外し、代理の値を通常へ戻します。
            RadialVfxAnchorTable.EndRefresh();
            RadialIndexedRendererCulling.Rebuild(s_FastUnityTransformTargets);
            ReconcileFastUnityTransformTargets();
            ReconcileNativeFallbackTargets();
            ReconcilePreciseIdentityTargets();
            // dirty refreshで対象外へ遷移したRendererへ、前viewのcamera Boundsを残さない。
            // s_CollectedSourcesはcold pathで構築済みのHashSetなので追加割当は発生しません。
            RadialRendererBoundsRegistry.RestoreMissing(s_CollectedSources);
            Omni.Logical.RenderProxyRegistry.RestoreMissing(s_CollectedSources);

            // Terrain は Renderer 派生ではないので上の走査には掛からない（別途収集する）。
            // マテリアルは Terrain.materialTemplate ただ 1 枚で、判定は Renderer と共通。
            Terrain[] terrains =
                UnityEngine.Object.FindObjectsByType<Terrain>();
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain t = terrains[i];
                if (t == null)
                {
                    continue;
                }

                if (t.materialTemplate != null && IsRadialMaterial(t.materialTemplate))
                {
                    s_TerrainTargets.Add(t);
                    if (RadialIdentityWarp.IsApplied(t))
                    {
                        // 恒等のTerrainは実距離に描くため、FarClipの必要距離に含めます。
                        s_IdentityWarpTerrains.Add(t);
                        EncapsulateUnityBounds(GetTerrainWorldBounds(t));
                    }
                }
                else
                {
                    EncapsulateUnityBounds(GetTerrainWorldBounds(t));
                    if (t.GetComponentInParent<Omni.Logical.Transform>(true) != null)
                    {
                        s_NonRadialTerrainTargets.Add(t);
                    }
                }
            }

            RefreshViewportVetoCache();

            WarnDedicatedWorldSpaceFallbacks();
            WarnIfOcclusionCullingIncompatible();
            PruneRadialBasisResidents();
            s_TargetCacheStamp = OmniRenderCacheCoherency.Capture();
            s_HasTargetCacheStamp = true;
        }

        /// <summary>
        /// Scene Viewの仮想Viewport互換性をtarget revisionごとに一度だけ評価します。
        /// Gardenの座標tickは結果を複数回読むため、問い合わせ経路からRenderer/Material走査と
        /// 理由文字列生成を完全に外します。
        /// </summary>
        private static void RefreshViewportVetoCache()
        {
            s_ViewportVetoRefreshCount++;
            s_HasViewportVeto = true;
            s_ViewportVetoReason = null;
            s_ViewportVetoKind = ViewportVetoKind.Pending;
            s_ViewportVetoCulprit = null;

            // Scene MeshをBRGやEntities Graphicsが所有すると、元MeshRendererはLegacy収集対象から
            // 外れます。そのSceneを「Radial対象なし」と判定すると描画は正常なのに高精度Scene View
            // だけが無効となり、Fフォーカスや論理移動まで止まります。dirty refresh時に
            // SceneViewViewportContent要件だけを読み、実際にScene Viewへ提出する対象がどの経路にも
            // 無い場合だけ空Sceneとして拒否します。定常問い合わせは従来どおりキャッシュ参照です。
            SharedCameraPacketTargetRequirements additionalRequirements =
                GetAdditionalSharedCameraPacketTargetRequirements();
            bool hasAdditionalTargets =
                (additionalRequirements &
                 SharedCameraPacketTargetRequirements.SceneViewViewportContent) != 0;
            if (s_Targets.Count == 0 && s_TerrainTargets.Count == 0 &&
                !hasAdditionalTargets)
            {
                SetViewportVeto(
                    OmniL10n.Tr("There are no Radial targets"), ViewportVetoKind.NoRadialTargets, null);
                return;
            }

            for (int i = 0; i < s_Targets.Count; i++)
            {
                s_ViewportVetoRendererScanCount++;
                Renderer renderer = s_Targets[i];
                if (renderer == null)
                {
                    SetViewportVeto(
                        OmniL10n.Tr("A destroyed Renderer was collected"), ViewportVetoKind.Pending, null);
                    return;
                }

                s_ViewportVetoMaterialReadCount++;
                if (SupportsRadialMaterialNonAlloc(renderer))
                {
                    continue;
                }

                // この経路で必ず隠される対象は、描かれない以上、誤配置しようがない。
                if (renderer.GetComponentInParent<Omni.Logical.Transform>(true) != null)
                {
                    continue;
                }

                SetViewportVeto(OmniL10n.Tr(
                    "'{0}''s material does not support high-precision object-relative coordinates",
                    renderer.name), ViewportVetoKind.StandardMaterial, renderer);
                return;
            }

            for (int i = 0; i < s_TerrainTargets.Count; i++)
            {
                Terrain terrain = s_TerrainTargets[i];
                if (terrain == null)
                {
                    SetViewportVeto(
                        OmniL10n.Tr("A destroyed Terrain was collected"), ViewportVetoKind.Pending, null);
                    return;
                }

                if (terrain.materialTemplate != null &&
                    RadialMaterialContract.DeclaresRadialTransform(terrain.materialTemplate))
                {
                    continue;
                }

                if (terrain.GetComponentInParent<Omni.Logical.Transform>(true) != null)
                {
                    continue;
                }

                SetViewportVeto(OmniL10n.Tr(
                    "'{0}''s Terrain material does not support high-precision object-relative coordinates",
                    terrain.name), ViewportVetoKind.StandardMaterial, terrain);
                return;
            }

            s_HasViewportVeto = false;
            s_ViewportVetoReason = null;
            s_ViewportVetoKind = ViewportVetoKind.None;
            s_ViewportVetoCulprit = null;
            s_ViewportVetoCacheValid = true;
        }

        /// <summary>再計算済みのfail-open vetoと理由文字列を同時に確定します。</summary>
        private static void SetViewportVeto(
            string reason, ViewportVetoKind kind, UnityEngine.Object culprit)
        {
            s_HasViewportVeto = true;
            s_ViewportVetoReason = reason;
            s_ViewportVetoKind = kind;
            s_ViewportVetoCulprit = culprit;
            s_ViewportVetoCacheValid = true;
        }

        private static void CacheRadialTargetClassification(Renderer renderer)
        {
            if (renderer == null)
            {
                return;
            }

            if (renderer.GetComponentInParent<Omni.Logical.Transform>(true) != null)
            {
                if (SupportsRadialMaterialNonAlloc(renderer))
                {
                    s_RadialCompatibleTargets.Add(renderer);
                }
                else
                {
                    s_RadialIncompatibleTargets.Add(renderer);
                }
            }

            // Line/Particleのworld-space設定はRuntimeに変化できるため、全Rendererではなく
            // この型小集合だけをCameraごとに非割当で再検証します。Trailは常にworld-spaceです。
            if (renderer is LineRenderer || renderer is ParticleSystemRenderer)
            {
                s_DynamicWorldSpaceFallbackCandidates.Add(renderer);
            }

            if (RequiresDedicatedWorldSpaceConversion(renderer))
            {
                s_DedicatedWorldSpaceFallbackTargets.Add(renderer);
            }
        }

        private static void ClassifyRadialTargetPath(Renderer renderer)
        {
            // world-space Line/Trail/Particleは現行Shader契約ではRadialTransformを適用せず、
            // native float表示へfail-openします。毎Cameraのprecise loopへ入れる必要はありません。
            if (s_DedicatedWorldSpaceFallbackTargets.Contains(renderer))
            {
                return;
            }

            if (RadialVfxRendererRegistry.TryRegister(renderer))
            {
                // 安全域外の Logical Transform を持つ VFX は、カメラごとの精密な位置の表（RadialVfxAnchorTable）で描きます。
                // 代理の Transform の world 位置は表の番号の印なので、共有の経路（Unity の座標を絶対の Logical として読む）へ入れません。
                if (RadialVfxAnchorTable.TryAssign(renderer))
                {
                    return;
                }

                // VFXはsimulationを変えず、最新native world BoundsをCamera別に写像します。
                // precise local Boundsキャッシュへ入れると動的Boundsを取り逃すため、
                // shared packetのtransient world Bounds経路へ固定します。
                s_SharedUnityTransformBoundsTargets.Add(renderer);
                s_SharedUnityTransformBoundsSet.Add(renderer);
                return;
            }

            if (IsFastUnityTransformCandidate(renderer))
            {
                s_FastUnityTransformTargets.Add(renderer);
                s_FastUnityTransformSet.Add(renderer);
            }
            else if (IsSharedUnityTransformCandidate(renderer))
            {
                // 頂点変換はopaqueと同じshared camera packetへ統一します。透明sorting用の
                // mapped中心と保守BoundsだけをCamera別の軽量float演算で一時適用します。
                s_SharedUnityTransformBoundsTargets.Add(renderer);
                s_SharedUnityTransformBoundsSet.Add(renderer);
            }
            else
            {
                s_PreciseTargets.Add(renderer);
            }
        }

        /// <summary>
        /// cameraごとのpose/MPB/bounds処理を省略できるordinary opaque MeshRendererかを判定します。
        /// 非一様scale/shearもworld Bounds overrideなら安全に扱えるためfast側へ含めます。
        /// 透明物とLocal Particleはmapped sorting中心を持つCamera別の一時経路へ分離します。
        /// 影・Light viewは候補数が増えるだけで、ShadowCasterの頂点・clip・depthは変更しないため
        /// pixelは変えません。
        /// </summary>
        internal static bool IsFastUnityTransformCandidate(Renderer renderer)
        {
            return renderer is MeshRenderer &&
                IsSharedUnityTransformCandidate(renderer) &&
                HasSupportedSharedTransformHierarchy(renderer.transform) &&
                AreOpaqueSharedFastMaterials(renderer);
        }

        /// <summary>
        /// unity_ObjectToWorldとcamera共有packetだけで頂点変換できるordinary MeshRenderer、
        /// 通常階層の骨だけを持つSkinnedMeshRenderer、またはLocal simulation ParticleSystemRendererかを判定します。
        /// Camera 非依存の Bounds を使えるかは IsFastUnityTransformCandidate で別途判定します。
        /// </summary>
        internal static bool IsSharedUnityTransformCandidate(Renderer renderer)
        {
            if (renderer == null ||
                (renderer is not MeshRenderer && renderer is not ParticleSystemRenderer &&
                 renderer is not SkinnedMeshRenderer) ||
                s_RigidAnchor.Contains(renderer) ||
                s_IdentityWarp.Contains(renderer) ||
                s_DedicatedWorldSpaceFallbackTargets.Contains(renderer) ||
                RequiresDedicatedWorldSpaceConversion(renderer) ||
                s_PoseProviders.ContainsKey(renderer) ||
                renderer.GetComponentInParent<Omni.Logical.Transform>(true) != null ||
                Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer))
            {
                return false;
            }

            if (renderer is MeshRenderer meshRenderer)
            {
                MeshFilter filter = meshRenderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                {
                    return false;
                }
            }

            // 骨格は Unity の骨格計算をそのまま使い、頂点の写像だけを共有のカメラ情報で行う。
            // 骨と rootBone がすべて通常の有限な階層にある場合だけ受け入れる。
            // Logical Transform の下の骨は Unity 座標で表せないので、精密経路に残す。
            if (renderer is SkinnedMeshRenderer skin)
            {
                if (skin.sharedMesh == null || skin.rootBone == null ||
                    skin.rootBone.GetComponentInParent<Omni.Logical.Transform>(true) != null ||
                    !HasSupportedSharedTransformHierarchy(skin.rootBone))
                {
                    return false;
                }

                Transform[] bones = skin.bones;
                if (bones == null || bones.Length == 0)
                {
                    return false;
                }

                foreach (Transform bone in bones)
                {
                    if (bone == null ||
                        bone.GetComponentInParent<Omni.Logical.Transform>(true) != null ||
                        !HasSupportedSharedTransformHierarchy(bone))
                    {
                        return false;
                    }
                }
            }

            if (!HasSupportedSharedTransformHierarchy(renderer.transform) ||
                !Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose))
            {
                return false;
            }

            if (!RadialRendererBoundsRegistry.TryGetSharedFailOpenSourceLocalBounds(
                    renderer, out Bounds sourceLocalBounds))
            {
                return false;
            }

            Omni.Logical.PhysicalSafetyResult safety =
                Omni.Logical.PhysicalSafety.Evaluate(in pose, in sourceLocalBounds);
            if (!safety.IsSafe || !AreSharedUnityTransformMaterials(renderer))
            {
                return false;
            }

            return true;
        }

        private static bool AreSharedUnityTransformMaterials(Renderer renderer)
        {
            s_SharedMaterialScratch.Clear();
            renderer.GetSharedMaterials(s_SharedMaterialScratch);
            bool supported = s_SharedMaterialScratch.Count > 0;
            for (int i = 0; supported && i < s_SharedMaterialScratch.Count; i++)
            {
                Material material = s_SharedMaterialScratch[i];
                supported = material != null && IsRadialMaterial(material) &&
                    RadialMaterialContract.DeclaresRadialTransform(material);
            }

            s_SharedMaterialScratch.Clear();
            return supported;
        }

        private static bool HasSupportedSharedTransformHierarchy(Transform transform)
        {
            if (transform == null || !IsFinite(transform.position))
            {
                return false;
            }

            // GPUのunity_ObjectToWorldと共有fail-open Boundsは非一様scale/shearを扱えます。
            // ここでは指数化不能な退化・非有限・極端値だけを拒否します。
            Vector3 lossyScale = transform.lossyScale;
            float minimum = Mathf.Min(
                Mathf.Abs(lossyScale.x), Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z));
            float maximum = Mathf.Max(
                Mathf.Abs(lossyScale.x), Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z));
            if (!float.IsFinite(minimum) || !float.IsFinite(maximum) ||
                minimum < FastMinimumUniformScale || maximum > FastMaximumUniformScale)
            {
                return false;
            }

            Matrix4x4 matrix = transform.localToWorldMatrix;
            for (int i = 0; i < 16; i++)
            {
                if (!float.IsFinite(matrix[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool AreOpaqueSharedFastMaterials(Renderer renderer)
        {
            s_SharedMaterialScratch.Clear();
            renderer.GetSharedMaterials(s_SharedMaterialScratch);
            bool supported = s_SharedMaterialScratch.Count > 0;
            for (int i = 0; supported && i < s_SharedMaterialScratch.Count; i++)
            {
                Material material = s_SharedMaterialScratch[i];
                supported = material != null && IsRadialMaterial(material) &&
                    RadialMaterialContract.DeclaresRadialTransform(material) &&
                    material.renderQueue <= (int)RenderQueue.GeometryLast &&
                    !string.Equals(
                        material.GetTag("RenderType", false, string.Empty),
                        "Transparent", StringComparison.OrdinalIgnoreCase);
            }

            s_SharedMaterialScratch.Clear();
            return supported;
        }

        /// <summary>
        /// Camera非依存のopaque fail-open world Boundsを構築します。原点中心AABBが現在までに
        /// 観測した全Camera位置を含むため、Transformや非一様scaleに依存せずfalse negativeを防ぎます。
        /// </summary>
        internal static bool TryBuildSharedFailOpenWorldBounds(
            float coverageExtent, out Bounds worldBounds)
        {
            worldBounds = default;
            if (!float.IsFinite(coverageExtent) ||
                coverageExtent <= FastFailOpenMargin ||
                coverageExtent > MaximumSharedFailOpenExtent)
            {
                return false;
            }

            Vector3 extents = Vector3.one * coverageExtent;
            worldBounds = new Bounds(Vector3.zero, extents * 2.0f);
            return IsFinite(worldBounds.center) && IsFinite(worldBounds.extents);
        }

        internal static bool TryBuildCurrentSharedFailOpenWorldBounds(out Bounds worldBounds)
        {
            return TryBuildSharedFailOpenWorldBounds(
                s_SharedFailOpenCoverageExtent,
                out worldBounds);
        }

        /// <summary>
        /// HLSLのRadialAddExponentVectorsと同じ順序で2つのmantissa/exponent vectorを加算します。
        /// shared ordinary Rendererは絶対Logical値を再構成せず、このfloat境界をGPUと共有します。
        /// </summary>
        private static bool TryAddSharedExponentVectors(
            Vector3 leftMantissa,
            float leftExponent,
            Vector3 rightMantissa,
            float rightExponent,
            out Vector3 resultMantissa,
            out float resultExponent)
        {
            resultMantissa = Vector3.zero;
            resultExponent = 0.0f;
            if (!IsFinite(leftMantissa) || !IsFinite(rightMantissa) ||
                !float.IsFinite(leftExponent) || !float.IsFinite(rightExponent))
            {
                return false;
            }

            // ゼロに指数を合わせると、極小ベクトルの長さが丸めで失われます。
            resultExponent = leftMantissa.Equals(Vector3.zero)
                ? rightExponent
                : rightMantissa.Equals(Vector3.zero)
                    ? leftExponent
                    : Mathf.Max(leftExponent, rightExponent);
            float leftShift = Mathf.Clamp(leftExponent - resultExponent, -126.0f, 0.0f);
            float rightShift = Mathf.Clamp(rightExponent - resultExponent, -126.0f, 0.0f);
            resultMantissa =
                leftMantissa * Mathf.Pow(2.0f, leftShift) +
                rightMantissa * Mathf.Pow(2.0f, rightShift);
            return IsFinite(resultMantissa) && float.IsFinite(resultExponent);
        }

        private static bool TryMapSharedRelative(
            Vector3 relativeMantissa,
            float relativeExponent,
            in SharedCameraPacket packet,
            out Vector3 mappedRelative,
            out float log2Distance)
        {
            mappedRelative = Vector3.zero;
            log2Distance = float.NegativeInfinity;
            if (!IsFinite(relativeMantissa) || !float.IsFinite(relativeExponent))
            {
                return false;
            }

            float mantissaDistance = relativeMantissa.magnitude;
            if (mantissaDistance <= 0.0f)
            {
                return true;
            }

            log2Distance = Mathf.Log(mantissaDistance, 2.0f) + relativeExponent;
            if (!TryMapSharedLog2Distance(log2Distance, in packet, out float mappedDistance))
            {
                return false;
            }

            mappedRelative = relativeMantissa * (mappedDistance / mantissaDistance);
            return IsFinite(mappedRelative);
        }

        private static bool TryMapSharedLog2Distance(
            float log2Distance,
            in SharedCameraPacket packet,
            out float mappedDistance)
        {
            mappedDistance = 0.0f;
            if (float.IsNegativeInfinity(log2Distance))
            {
                return true;
            }
            if (!float.IsFinite(log2Distance))
            {
                return false;
            }

            // 写像は Smooth Log（S = 1）だけです: F = log2(1 + q)、q = d·M。packet の S・線形半径の位置は読みません。
            float scaledLog2Distance = log2Distance + packet.Curve.w;
            if (!float.IsFinite(scaledLog2Distance))
            {
                return false;
            }

            mappedDistance =
                Mathf.Max(scaledLog2Distance, 0.0f) +
                Mathf.Log(1.0f + Mathf.Pow(2.0f, -Mathf.Abs(scaledLog2Distance)), 2.0f);
            return float.IsFinite(mappedDistance) && mappedDistance >= 0.0f;
        }

        private static bool TryLog2Sum(float leftLog2, float rightLog2, out float sumLog2)
        {
            sumLog2 = float.NegativeInfinity;
            if (float.IsNegativeInfinity(leftLog2))
            {
                sumLog2 = rightLog2;
                return float.IsFinite(rightLog2) || float.IsNegativeInfinity(rightLog2);
            }
            if (float.IsNegativeInfinity(rightLog2))
            {
                sumLog2 = leftLog2;
                return float.IsFinite(leftLog2);
            }
            if (!float.IsFinite(leftLog2) || !float.IsFinite(rightLog2))
            {
                return false;
            }

            float dominant = Mathf.Max(leftLog2, rightLog2);
            float delta = Mathf.Abs(leftLog2 - rightLog2);
            sumLog2 = dominant + Mathf.Log(1.0f + Mathf.Pow(2.0f, -delta), 2.0f);
            return float.IsFinite(sumLog2);
        }

        /// <summary>
        /// 透明Mesh/Local ParticleのGPU写像後sorting中心と保守world Boundsをfloatだけで構築します。
        /// extentはg(d+rho)+g(d)で全頂点を包み、さらにCameraを内包して必ず可視側へ倒します。
        /// </summary>
        internal static bool TryBuildSharedTransientWorldBounds(
            Renderer renderer,
            Camera camera,
            in SharedCameraPacket packet,
            out Bounds worldBounds)
        {
            Vector3 cameraPosition = camera != null ? camera.transform.position : Vector3.zero;
            worldBounds = new Bounds(
                IsFinite(cameraPosition) ? cameraPosition : Vector3.zero,
                Vector3.one * (FastFailOpenMargin * 2.0f));
            if (renderer == null || camera == null || !packet.Enabled ||
                !IsFinite(cameraPosition))
            {
                return false;
            }

            Bounds sourceWorldBounds = renderer.bounds;
            if (!IsFinite(sourceWorldBounds.center) || !IsFinite(sourceWorldBounds.extents) ||
                sourceWorldBounds.extents.x < 0.0f ||
                sourceWorldBounds.extents.y < 0.0f ||
                sourceWorldBounds.extents.z < 0.0f)
            {
                return false;
            }

            Vector3 originMantissa = new(
                packet.OriginRelative.x, packet.OriginRelative.y, packet.OriginRelative.z);
            if (!TryAddSharedExponentVectors(
                    originMantissa,
                    packet.OriginRelative.w,
                    sourceWorldBounds.center,
                    0.0f,
                    out Vector3 objectMantissa,
                    out float objectExponent))
            {
                return false;
            }

            // GPUと同じ表示Eyeを基準にboundsを写像し、透明物のsorting中心も一致させます。
            Vector3 eyeMantissa = new(
                packet.EyeRelative.x, packet.EyeRelative.y, packet.EyeRelative.z);
            bool usesPresentationEye = packet.State.z > 0.5f;
            bool keepsComparisonEyePhysical = packet.State.z < -0.5f;
            if (usesPresentationEye && !TryAddSharedExponentVectors(
                    objectMantissa, objectExponent, -eyeMantissa, packet.EyeRelative.w,
                    out objectMantissa, out objectExponent))
            {
                return false;
            }
            if (!TryMapSharedRelative(
                    objectMantissa,
                    objectExponent,
                    in packet,
                    out Vector3 mappedObject,
                    out float objectLog2Distance))
            {
                return false;
            }

            Vector3 mappedEye = Vector3.zero;
            if (keepsComparisonEyePhysical)
            {
                mappedEye = eyeMantissa * Mathf.Pow(
                    2.0f,
                    Mathf.Clamp(packet.EyeRelative.w, -126.0f, 126.0f));
                if (!IsFinite(mappedEye))
                {
                    return false;
                }
            }
            else if (!usesPresentationEye && !TryMapSharedRelative(
                         eyeMantissa,
                         packet.EyeRelative.w,
                         in packet,
                         out mappedEye,
                         out _))
            {
                return false;
            }

            Vector3 cameraRelativeCenter = mappedObject - mappedEye;
            Vector3 mappedWorldCenter = cameraPosition + cameraRelativeCenter;
            float sourceRadius = sourceWorldBounds.extents.magnitude;
            float radiusLog2 = sourceRadius > 0.0f
                ? Mathf.Log(sourceRadius, 2.0f)
                : float.NegativeInfinity;
            if (!TryLog2Sum(
                    objectLog2Distance,
                    radiusLog2,
                    out float outerLog2Distance) ||
                !TryMapSharedLog2Distance(
                    outerLog2Distance,
                    in packet,
                    out float mappedOuterDistance))
            {
                return false;
            }

            float conservativeRadius = mappedOuterDistance + mappedObject.magnitude;
            float cameraContainmentRadius = cameraRelativeCenter.magnitude;
            float extent = Mathf.Max(conservativeRadius, cameraContainmentRadius);
            extent = extent * 1.0001f + FastFailOpenMargin;
            if (!IsFinite(mappedWorldCenter) || !float.IsFinite(extent) ||
                extent <= 0.0f || extent > MaximumSharedFailOpenExtent)
            {
                return false;
            }

            worldBounds = new Bounds(mappedWorldCenter, Vector3.one * (extent * 2.0f));
            return IsFinite(worldBounds.center) && IsFinite(worldBounds.extents);
        }
        private static void ReconcileFastUnityTransformTargets()
        {
            s_SharedFailOpenSet.Clear();
            // WarpのON/OFFはcamera packetの実行状態であり、Rendererの構造的な
            // fast-path適格性ではありません。OFF中もordinary集合を保持することで、
            // それらをper-camera precise処理へ落としません。通常はWarpEnabled setterが
            // native MPB/boundsへ一度だけ復元済みですが、lifecycle境界でprepared stateが
            // 残った場合だけ防御的に復元します。
            if (!WarpEnabled)
            {
                if (s_SharedUnityTransformPreparedTargets.Count > 0)
                {
                    RestoreAllFastUnityTransformState();
                }

                s_SharedUnityTransformMpbRevalidationTargets.Clear();
                OmniPerformanceMarkers.PublishRadialFastPathWork(
                    s_FastUnityTransformTargets.Count, 0);
                return;
            }

            int warmupWrites = 0;
            bool hasSharedFailOpenWorldBounds =
                TryBuildSharedFailOpenWorldBounds(
                    s_SharedFailOpenCoverageExtent,
                    out Bounds sharedFailOpenWorldBounds);
            for (int i = s_FastUnityTransformTargets.Count - 1; i >= 0; i--)
            {
                Renderer renderer = s_FastUnityTransformTargets[i];
                bool indexed = RadialIndexedRendererCulling.IsIndexedStatic(renderer);
                bool useIndexedBounds = indexed && Omni.Logical.OmniCullingDebug.UseCulling;
                bool boundsReady = useIndexedBounds;
                if (useIndexedBounds)
                {
                    // 旧fallbackからindexedへ移ったRendererは、Camera候補のtight/broad差分を
                    // Unity標準カリングへ渡すためAuthoring Boundsへ戻します。
                    RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
                    RadialIndexedRendererCulling.NotifySharedBoundsRestored(renderer);
                }
                else if (renderer != null &&
                         hasSharedFailOpenWorldBounds &&
                         RadialRendererBoundsRegistry.TryApplySharedFailOpen(
                             renderer, in sharedFailOpenWorldBounds))
                {
                    s_SharedFailOpenSet.Add(renderer);
                    boundsReady = true;
                }

                if (renderer == null || !boundsReady)
                {
                    if (renderer != null)
                    {
                        s_FastUnityTransformSet.Remove(renderer);
                        s_PreciseTargets.Add(renderer);
                    }
                    s_FastUnityTransformTargets.RemoveAt(i);
                    continue;
                }

                bool newlyPrepared = s_SharedUnityTransformPreparedTargets.Add(renderer);
                bool explicitlyInvalidated =
                    s_SharedUnityTransformMpbRevalidationTargets.Remove(renderer);
                if (newlyPrepared || explicitlyInvalidated)
                {
                    WriteFastUnityTransformMode(renderer, enabled: true);
                    // 初回はworld Bounds+MPB、明示通知時は外部上書きされたMPBだけを数えます。
                    warmupWrites += newlyPrepared ? (useIndexedBounds ? 1 : 2) : 1;
                }
            }

            for (int i = s_SharedUnityTransformBoundsTargets.Count - 1; i >= 0; i--)
            {
                Renderer renderer = s_SharedUnityTransformBoundsTargets[i];
                if (renderer == null)
                {
                    s_SharedUnityTransformBoundsTargets.RemoveAt(i);
                    s_SharedUnityTransformBoundsSet.Remove(renderer);
                    continue;
                }

                bool newlyPrepared = s_SharedUnityTransformPreparedTargets.Add(renderer);
                bool explicitlyInvalidated =
                    s_SharedUnityTransformMpbRevalidationTargets.Remove(renderer);
                if (newlyPrepared || explicitlyInvalidated)
                {
                    WriteFastUnityTransformMode(renderer, enabled: true);
                    warmupWrites++;
                }
            }

            s_FastTargetScratch.Clear();
            foreach (Renderer prepared in s_SharedUnityTransformPreparedTargets)
            {
                if (prepared == null ||
                    (!s_FastUnityTransformSet.Contains(prepared) &&
                     !s_SharedUnityTransformBoundsSet.Contains(prepared)))
                {
                    s_FastTargetScratch.Add(prepared);
                }
            }

            for (int i = 0; i < s_FastTargetScratch.Count; i++)
            {
                DeactivateFastUnityTransformTarget(s_FastTargetScratch[i]);
            }
            s_FastTargetScratch.Clear();

            RadialRendererBoundsRegistry.RestoreMissingSharedFailOpen(s_SharedFailOpenSet);
            // preciseへ遷移した対象や破棄済み対象の通知を次refreshへ持ち越しません。
            s_SharedUnityTransformMpbRevalidationTargets.Clear();
            OmniPerformanceMarkers.PublishRadialFastPathWork(
                s_FastUnityTransformTargets.Count +
                s_SharedUnityTransformBoundsTargets.Count,
                warmupWrites);
        }

        /// <summary>
        /// Opaque persistent world Boundsが現在Cameraを含むよう、観測範囲を単調に拡張します。
        /// 通常のCamera移動ではO(1)で、既存範囲を初めて越えたフレームだけ対象を書き直します。
        /// </summary>
        private static void EnsureSharedFailOpenCameraCoverage(Camera camera)
        {
            if (camera == null)
            {
                return;
            }

            Vector3 position = camera.transform.position;
            if (!IsFinite(position))
            {
                return;
            }

            float requiredExtent =
                Mathf.Max(Mathf.Abs(position.x), Mathf.Max(Mathf.Abs(position.y), Mathf.Abs(position.z))) +
                FastFailOpenMargin;
            if (requiredExtent <= s_SharedFailOpenCoverageExtent)
            {
                return;
            }

            float doubled = Mathf.Min(
                MaximumSharedFailOpenExtent,
                s_SharedFailOpenCoverageExtent * 2.0f);
            float expandedExtent = Mathf.Max(requiredExtent, doubled);
            bool hasExpandedBounds = TryBuildSharedFailOpenWorldBounds(
                expandedExtent,
                out Bounds expandedWorldBounds);

            s_FastTargetScratch.Clear();
            foreach (Renderer renderer in s_SharedFailOpenSet)
            {
                if (renderer == null ||
                    !hasExpandedBounds ||
                    !RadialRendererBoundsRegistry.TryApplySharedFailOpen(
                        renderer,
                        in expandedWorldBounds))
                {
                    s_FastTargetScratch.Add(renderer);
                }
            }

            if (hasExpandedBounds)
            {
                s_SharedFailOpenCoverageExtent = expandedExtent;
            }

            // 適用を保証できないRendererは同じCameraのprecise loopへ即時移し、
            // 古いBoundsやshared MPBを次の描画へ持ち越しません。
            for (int i = 0; i < s_FastTargetScratch.Count; i++)
            {
                Renderer renderer = s_FastTargetScratch[i];
                if (renderer == null)
                {
                    continue;
                }

                RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
                s_SharedFailOpenSet.Remove(renderer);
                s_FastUnityTransformSet.Remove(renderer);
                s_FastUnityTransformTargets.Remove(renderer);
                s_SharedUnityTransformPreparedTargets.Remove(renderer);
                if (!s_PreciseTargets.Contains(renderer))
                {
                    s_PreciseTargets.Add(renderer);
                }
            }
            s_FastTargetScratch.Clear();
        }

        private static void ReconcileNativeFallbackTargets()
        {
            foreach (Renderer renderer in s_DedicatedWorldSpaceFallbackTargets)
            {
                if (renderer == null)
                {
                    continue;
                }

                bool newlyPrepared = s_NativeFallbackPreparedTargets.Add(renderer);
                bool explicitlyInvalidated =
                    s_NativeFallbackMpbRevalidationTargets.Remove(renderer);
                if (newlyPrepared || explicitlyInvalidated)
                {
                    WriteFastUnityTransformMode(renderer, enabled: false);
                }
            }

            s_FastTargetScratch.Clear();
            foreach (Renderer prepared in s_NativeFallbackPreparedTargets)
            {
                if (prepared == null ||
                    !s_DedicatedWorldSpaceFallbackTargets.Contains(prepared))
                {
                    s_FastTargetScratch.Add(prepared);
                }
            }

            for (int i = 0; i < s_FastTargetScratch.Count; i++)
            {
                s_NativeFallbackPreparedTargets.Remove(s_FastTargetScratch[i]);
            }
            s_FastTargetScratch.Clear();
            s_NativeFallbackMpbRevalidationTargets.Clear();
        }

        private static void ReconcilePreciseIdentityTargets()
        {
            if (WarpEnabled)
            {
                s_PreciseIdentityPreparedTargets.Clear();
                s_PreciseIdentityMpbRevalidationTargets.Clear();
                return;
            }

            for (int i = 0; i < s_PreciseTargets.Count; i++)
            {
                Renderer renderer = s_PreciseTargets[i];
                if (renderer == null)
                {
                    continue;
                }

                bool newlyPrepared = s_PreciseIdentityPreparedTargets.Add(renderer);
                bool explicitlyInvalidated =
                    s_PreciseIdentityMpbRevalidationTargets.Remove(renderer);
                if (newlyPrepared || explicitlyInvalidated)
                {
                    WriteFastUnityTransformMode(renderer, enabled: false);
                }
            }

            s_FastTargetScratch.Clear();
            foreach (Renderer prepared in s_PreciseIdentityPreparedTargets)
            {
                if (prepared == null || !s_PreciseTargets.Contains(prepared))
                {
                    s_FastTargetScratch.Add(prepared);
                }
            }

            for (int i = 0; i < s_FastTargetScratch.Count; i++)
            {
                s_PreciseIdentityPreparedTargets.Remove(s_FastTargetScratch[i]);
            }
            s_FastTargetScratch.Clear();
            s_PreciseIdentityMpbRevalidationTargets.Clear();
        }

        private static void WriteFastUnityTransformMode(Renderer renderer, bool enabled)
        {
            if (renderer == null)
            {
                return;
            }

            s_Block ??= new MaterialPropertyBlock();
            s_Block.Clear();
            renderer.GetPropertyBlock(s_Block);
            PrepareOmniPropertyBlock(s_Block);
            WriteFastUnityTransformMode(s_Block, enabled);
            renderer.SetPropertyBlock(s_Block);
        }

        private static void WriteFastUnityTransformMode(MaterialPropertyBlock block, bool enabled)
        {
            block.SetFloat(s_UseRadialTransformId, enabled ? -1.0f : 0.0f);
            block.SetVector(s_RadialTransformRelativeId, Vector4.zero);
            block.SetVector(s_RadialTransformExponentsId, Vector4.zero);
            block.SetVector(s_RadialTransformBasisRow0Id, Vector4.zero);
            block.SetVector(s_RadialTransformBasisRow1Id, Vector4.zero);
            block.SetVector(s_RadialTransformBasisRow2Id, Vector4.zero);
            block.SetVector(s_RadialTransformNormalRow0Id, Vector4.zero);
            block.SetVector(s_RadialTransformNormalRow1Id, Vector4.zero);
            block.SetVector(s_RadialTransformNormalRow2Id, Vector4.zero);
            block.SetFloat(s_UseRigidAnchorId, 0.0f);
            block.SetFloat(s_LabelVisibleId, 1.0f);
        }

        private static void DeactivateFastUnityTransformTarget(Renderer renderer)
        {
            if (ReferenceEquals(renderer, null))
            {
                return;
            }

            s_FastUnityTransformSet.Remove(renderer);
            s_FastUnityTransformTargets.Remove(renderer);
            s_SharedUnityTransformBoundsSet.Remove(renderer);
            s_SharedUnityTransformBoundsTargets.Remove(renderer);
            if (renderer != null && s_SharedUnityTransformPreparedTargets.Remove(renderer))
            {
                WriteFastUnityTransformMode(renderer, enabled: false);
                RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            }
            else
            {
                s_SharedUnityTransformPreparedTargets.Remove(renderer);
            }
        }

        private static void RestoreAllFastUnityTransformState()
        {
            s_FastTargetScratch.Clear();
            foreach (Renderer renderer in s_SharedUnityTransformPreparedTargets)
            {
                s_FastTargetScratch.Add(renderer);
            }
            for (int i = 0; i < s_FastTargetScratch.Count; i++)
            {
                Renderer renderer = s_FastTargetScratch[i];
                if (renderer != null)
                {
                    WriteFastUnityTransformMode(renderer, enabled: false);
                }
            }
            s_FastTargetScratch.Clear();
            s_SharedUnityTransformPreparedTargets.Clear();
            s_SharedUnityTransformMpbRevalidationTargets.Clear();
            s_SharedFailOpenSet.Clear();
            RadialRendererBoundsRegistry.RestoreAllSharedFailOpen();
            s_SharedFailOpenCoverageExtent =
                Omni.Logical.PhysicalSafety.Limit + FastFailOpenMargin;
            ReleaseSharedPacketCommandBuffer();
        }
        private static void RefreshDynamicWorldSpaceFallbackClassification()
        {
            bool changed = false;
            for (int i = 0; i < s_DynamicWorldSpaceFallbackCandidates.Count; i++)
            {
                Renderer renderer = s_DynamicWorldSpaceFallbackCandidates[i];
                if (renderer == null)
                {
                    continue;
                }

                bool requiresFallback = RequiresDedicatedWorldSpaceConversion(renderer);
                bool classifiedFallback = s_DedicatedWorldSpaceFallbackTargets.Contains(renderer);
                if (requiresFallback == classifiedFallback)
                {
                    continue;
                }

                changed = true;
                if (requiresFallback)
                {
                    s_DedicatedWorldSpaceFallbackTargets.Add(renderer);
                    // Local particleのshared packetをこのCameraへ持ち越すとworld-space頂点を
                    // objectToWorldで二重変換します。現在frameからnative fail-openへ即時退避します。
                    DeactivateFastUnityTransformTarget(renderer);
                    s_NativeFallbackPreparedTargets.Add(renderer);
                }
                else
                {
                    s_DedicatedWorldSpaceFallbackTargets.Remove(renderer);
                }
            }

            if (changed)
            {
                // path membershipもworld-space状態へ追従させます。現在frameは既存状態を
                // fail-openで維持し、次Cameraのcold refreshで一覧を原子的に入れ替えます。
                InvalidateTargetCache(
                    OmniRenderCacheDomain.RendererCompatibility |
                    OmniRenderCacheDomain.RendererState,
                    OmniRenderCacheChangeReason.RendererStateChanged,
                    requestRepaint: false);
                WarnDedicatedWorldSpaceFallbacks();
            }
        }

        private static void WarnDedicatedWorldSpaceFallbacks()
        {
            int newlyDetected = 0;
            Renderer firstNew = null;
            foreach (Renderer renderer in s_DedicatedWorldSpaceFallbackTargets)
            {
                if (renderer == null || !s_DedicatedWorldSpaceWarned.Add(renderer.GetEntityId()))
                {
                    continue;
                }

                firstNew ??= renderer;
                newlyDetected++;
            }

            if (newlyDetected == 0)
            {
                return;
            }

            using (OmniPerformanceMarkers.RadialCompatibilityWarning.Auto())
            {
                s_CompatibilityWarningCallbackCount++;
                OmniPerformanceMarkers.NoteRadialCompatibilityWarningCallback();
                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[Omni] {0} world-space Renderer(s) require dedicated Radial vertex conversion and " +
                        "use the normal float fallback. Current fallback targets: {1}. Use Omni diagnostics " +
                        "to inspect individual targets.",
                        newlyDetected,
                        s_DedicatedWorldSpaceFallbackTargets.Count),
                    firstNew);
            }
        }

        private static void RegisterPoseProvider(Renderer renderer)
        {
            if (renderer == null || s_PoseProviders.ContainsKey(renderer) ||
                s_NoPoseProviderTargets.Contains(renderer))
            {
                return;
            }

            s_PoseProviderScratch.Clear();
            renderer.GetComponentsInParent<MonoBehaviour>(true, s_PoseProviderScratch);
            s_PoseProviderSearchCount++;
            for (int i = 0; i < s_PoseProviderScratch.Count; i++)
            {
                MonoBehaviour behaviour = s_PoseProviderScratch[i];
                if (behaviour is Omni.Logical.IRenderPoseProvider provider && behaviour.isActiveAndEnabled)
                {
                    s_PoseProviders[renderer] = provider;
                    s_PoseProviderScratch.Clear();
                    return;
                }
            }

            s_PoseProviderScratch.Clear();
            s_NoPoseProviderTargets.Add(renderer);
        }
        /// <summary>GPU本体、TMP、Editor補助描画が共有する論理描画姿勢を解決します。</summary>
        public static bool TryResolveRenderPose(
            Renderer renderer,Camera camera,in Omni.Logical.SceneViewRenderContext context,
            out Omni.Logical.RenderPose pose)
        {
            pose=default;
            if(renderer==null||camera==null)
            {
                return false;
            }

            if (!s_PoseProviders.TryGetValue(renderer, out Omni.Logical.IRenderPoseProvider provider) &&
                !s_NoPoseProviderTargets.Contains(renderer))
            {
                RegisterPoseProvider(renderer);
                s_PoseProviders.TryGetValue(renderer, out provider);
            }

            if(provider is MonoBehaviour behaviour&&behaviour!=null&&behaviour.isActiveAndEnabled&&
                provider.TryGetRenderPose(camera,in context,out pose))
            {
                return true;
            }

            return Omni.Logical.RenderPose.TryResolve(renderer.transform,out pose);
        }

        /// <summary>
        /// Cameraに依存しないRenderer姿勢と安全性を解決します。Camera依存providerが有効な場合は
        /// 永続cacheへ入れず、従来どおりCameraごとに評価します。
        /// </summary>
        internal static bool TryResolveRenderState(
            Renderer renderer,Camera camera,in Omni.Logical.SceneViewRenderContext context,
            out Omni.Logical.RenderPose pose,out Omni.Logical.PhysicalSafetyResult safety,
            out bool hasPrecomputedSafety)
        {
            pose=default;
            safety=default;
            hasPrecomputedSafety=false;
            if(renderer==null||camera==null)
            {
                return false;
            }

            // opt-in骨格はproviderの成功/失敗に関係なくrootBone Boundsを毎回評価する。
            // 併用はFiniteSkinnedPresentationが明示拒否し、default safetyを渡さない。
            if (renderer is SkinnedMeshRenderer finiteSkin &&
                Omni.Logical.FiniteSkinnedPresentation.TryGetOwner(renderer, out var finiteOwner))
            {
                bool resolved = finiteOwner.TryResolveState(finiteSkin, out pose, out safety);
                hasPrecomputedSafety = resolved;
                if (!resolved) Omni.Logical.RenderProxyRegistry.RejectFiniteSkinned(
                    finiteSkin, "The opted-in skin could not resolve draw pose and rootBone Bounds.");
                return resolved;
            }

            if (!s_PoseProviders.TryGetValue(renderer, out Omni.Logical.IRenderPoseProvider provider) &&
                !s_NoPoseProviderTargets.Contains(renderer))
            {
                RegisterPoseProvider(renderer);
                s_PoseProviders.TryGetValue(renderer, out provider);
            }

            if(provider is MonoBehaviour behaviour&&behaviour!=null&&behaviour.isActiveAndEnabled)
            {
                // providerはCamera別billboard等を返し得るため、成功/失敗のどちらも共有しません。
                if(provider.TryGetRenderPose(camera,in context,out pose))
                {
                    return true;
                }

                return Omni.Logical.RenderPose.TryResolve(renderer.transform,out pose);
            }

            Transform target=renderer.transform;
            Transform parent=target.parent;
            Matrix4x4 localToWorld=target.localToWorldMatrix;
            bool hasLocalBounds=
                Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds);
            ulong logicalGeneration=Omni.Logical.Transform.Generation;
            float safetyLimit=Omni.Logical.PhysicalSafety.Limit;
            Omni.Logical.PhysicalSafetyMode safetyMode=Omni.Logical.PhysicalSafety.Mode;

            if(s_CameraIndependentRenderStates.TryGetValue(
                   renderer,out CameraIndependentRenderState cached)&&
               cached.Generation==logicalGeneration&&
               cached.Parent==parent&&
               cached.LocalToWorld.Equals(localToWorld)&&
               cached.HasLocalBounds==hasLocalBounds&&
               (!hasLocalBounds||cached.LocalBounds.Equals(localBounds))&&
               cached.SafetyLimit.Equals(safetyLimit)&&
               cached.SafetyMode==safetyMode)
            {
                s_CameraIndependentRenderStateHitCount++;
                pose=cached.Pose;
                safety=cached.Safety;
                hasPrecomputedSafety=cached.PoseResolved&&cached.HasLocalBounds;
                return cached.PoseResolved;
            }

            s_CameraIndependentRenderStateMissCount++;
            bool poseResolved=Omni.Logical.RenderPose.TryResolve(target,out pose);
            if(poseResolved&&hasLocalBounds)
            {
                safety=Omni.Logical.PhysicalSafety.Evaluate(in pose,in localBounds);
                hasPrecomputedSafety=true;
            }

            s_CameraIndependentRenderStates[renderer]=new CameraIndependentRenderState(
                logicalGeneration,parent,in localToWorld,hasLocalBounds,in localBounds,
                safetyLimit,safetyMode,poseResolved,in pose,in safety);
            return poseResolved;
        }

        private static void TryEncapsulateUnityRendererBounds(Renderer renderer)
        {
            if(renderer==null||
                !Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds)||
                !Omni.Logical.RenderPose.TryResolve(renderer.transform,out Omni.Logical.RenderPose pose))
            {
                return;
            }

            Omni.Logical.PhysicalSafetyResult safety=
                Omni.Logical.PhysicalSafety.Evaluate(in pose,in localBounds);
            if(!safety.IsSafe)
            {
                return;
            }

            float3 center=(safety.Minimum+safety.Maximum)*0.5f;
            float3 size=safety.Maximum-safety.Minimum;
            var bounds=new Bounds(
                new Vector3(center.x,center.y,center.z),
                new Vector3(size.x,size.y,size.z));
            if(IsFinite(bounds.center)&&IsFinite(bounds.extents))
            {
                EncapsulateUnityBounds(bounds);
            }
        }

        /// <summary>
        /// Radialマテリアルを使っていないコンテンツの実座標バウンズへ、指定バウンズを合算します。
        /// <see cref="UpdateClipPlaneOverride"/>がカメラの実Far Clip Planeを必要な分だけ拡張する際の
        /// 「どこまで拡張すれば足りるか」の根拠になります。
        /// </summary>
        private static void EncapsulateUnityBounds(Bounds bounds)
        {
            if (!s_HasUnityBounds)
            {
                s_UnityBounds = bounds;
                s_HasUnityBounds = true;
                return;
            }

            s_UnityBounds.Encapsulate(bounds);
        }

        private static void TryEncapsulateRadialIdentityBounds(Renderer renderer)
        {
            if (renderer == null ||
                renderer.GetComponentInParent<Omni.Logical.Transform>(true) is Omni.Logical.Transform logical &&
                logical.IsUnityTransformPlaceholder ||
                !Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds localBounds))
            {
                return;
            }

            Matrix4x4 matrix = renderer.localToWorldMatrix;
            Bounds bounds = RadialRendererBoundsRegistry.TransformLocalBounds(in matrix, in localBounds);
            Vector3 center = bounds.center;
            Vector3 extent = bounds.extents;
            if (!IsFinite(center) || !IsFinite(extent) ||
                Mathf.Max(
                    Mathf.Abs(center.x) + extent.x,
                    Mathf.Abs(center.y) + extent.y,
                    Mathf.Abs(center.z) + extent.z) > MaxFarClipPlane)
            {
                return;
            }

            if (!s_HasRadialIdentityBounds)
            {
                s_RadialIdentityBounds = bounds;
                s_HasRadialIdentityBounds = true;
                return;
            }
            s_RadialIdentityBounds.Encapsulate(bounds);
        }

        /// <summary>
        /// TerrainDataのローカルBoundsをLogical正本で評価し、patch群が共有する保守Bounds入力を返します。
        /// Terrainのnative surfaceを止める前にこの解決が失敗した場合は、呼び出し側が有限fail-openへ倒します。
        /// </summary>
        private static bool TryGetTerrainSafety(
            Terrain terrain,
            out Omni.Logical.PhysicalSafetyResult safety)
        {
            safety = default;
            if (terrain == null || terrain.terrainData == null ||
                !Omni.Logical.RenderPose.TryResolve(terrain.transform, out Omni.Logical.RenderPose pose))
            {
                return false;
            }

            Bounds localBounds = terrain.terrainData.bounds;
            safety = Omni.Logical.PhysicalSafety.Evaluate(
                in pose,
                in localBounds);
            return safety.Bounds.TryGetMinimum(out Omni.Logical.Position3 _) &&
                safety.Bounds.TryGetMaximum(out Omni.Logical.Position3 _);
        }
        /// <summary>TerrainDataのローカルバウンズをワールド空間へ変換します。</summary>
        private static Bounds GetTerrainWorldBounds(Terrain terrain)
        {
            if (terrain.terrainData == null)
            {
                return new Bounds(terrain.transform.position, Vector3.zero);
            }

            Bounds local = terrain.terrainData.bounds;
            return new Bounds(terrain.transform.position + local.center, local.size);
        }

        private static bool IsRadialTerrainGraph(Material material)
        {
            return material != null && RadialMaterialContract.DeclaresRadialTransform(material) &&
                material.GetTag("ShaderGraphTargetId", false) == "UniversalTerrainLitSubTarget";
        }

        private static bool CanUseInstancedTerrainSurface(Terrain terrain)
        {
            return terrain.drawInstanced && terrain.terrainData != null &&
                terrain.terrainData.treeInstanceCount == 0 &&
                terrain.terrainData.detailPrototypes.Length == 0;
        }

        private static float GetTerrainFarthestViewDepth(
            in Matrix4x4 physicalView, in Omni.Logical.PhysicalSafetyResult safety)
        {
            Vector3 center = (safety.Minimum + safety.Maximum) * 0.5f;
            Vector3 extents = (safety.Maximum - safety.Minimum) * 0.5f;
            return -physicalView.MultiplyPoint3x4(center).z +
                Mathf.Abs(physicalView.m20) * extents.x +
                Mathf.Abs(physicalView.m21) * extents.y +
                Mathf.Abs(physicalView.m22) * extents.z;
        }

        private static bool TryPrepareNativeTerrainGraphCulling(
            Camera camera, in WarpParameters parameters, float mainShadowDistance)
        {
            var view = camera.worldToCameraMatrix;
            float requiredFar = 0f;
            foreach (Terrain terrain in s_TerrainTargets)
            {
                if (!terrain || !terrain.isActiveAndEnabled || s_IdentityWarpTerrains.Contains(terrain) ||
                    (camera.cullingMask & (1 << terrain.gameObject.layer)) == 0 ||
                    !IsRadialTerrainGraph(terrain.materialTemplate) ||
                    !CanUseInstancedTerrainSurface(terrain) ||
                    !TryGetTerrainSafety(terrain, out var safety) || !safety.IsSafe)
                    continue;

                float farthestDepth = GetTerrainFarthestViewDepth(in view, in safety);
                if (float.IsFinite(farthestDepth))
                {
                    // A point inside the logical sphere cannot need a greater eye depth than its radius.
                    requiredFar = Mathf.Max(requiredFar, parameters.LogicalFarClip > 0f
                        ? Mathf.Min(farthestDepth, parameters.LogicalFarClip)
                        : farthestDepth);
                }
            }
            return requiredFar > 0f &&
                RadialCameraProjectionOverrides.TryUseNativeTerrainGraphCulling(
                    camera, requiredFar, parameters.LogicalFarClip, mainShadowDistance);
        }

        private static bool CanUseNativeTerrainSurface(
            Camera camera, Terrain terrain, in SharedCameraPacket packet, bool nativeGraphCulling)
        {
            // The native Terrain LOD culls in physical space, so require the
            // existing self-centered physical-raster projection contract.
            if (!packet.Enabled || packet.SplitProjection.x <= 0.5f || packet.SplitProjection.y <= 0.5f ||
                !packet.EyeRelative.Equals(Vector4.zero) ||
                !CanUseInstancedTerrainSurface(terrain) || terrain.materialTemplate == null ||
                terrain.materialTemplate.shader == null ||
                camera.nearClipPlane > packet.LogicalNearClip ||
                !TryGetTerrainSafety(terrain, out var safety) || !safety.IsSafe)
            {
                return false;
            }

            Matrix4x4 physicalView = camera.worldToCameraMatrix;
            float farthestDepth = GetTerrainFarthestViewDepth(in physicalView, in safety);
            if (IsRadialTerrainGraph(terrain.materialTemplate))
            {
                float requiredDepth = packet.LogicalFarClip > 0f
                    ? Mathf.Min(farthestDepth, packet.LogicalFarClip)
                    : farthestDepth;
                return nativeGraphCulling && float.IsFinite(requiredDepth) && requiredDepth <= camera.farClipPlane;
            }
            if (terrain.materialTemplate.shader.name !=
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit")
                return false;

            return float.IsFinite(farthestDepth) && farthestDepth < camera.farClipPlane &&
                (camera.cullingMatrix.Equals(camera.projectionMatrix * physicalView) ||
                 RadialCameraProjectionOverrides.TryUseAuthoredCullingForNativeTerrain(camera) ||
                 RadialCameraProjectionOverrides.HasContainingCullingOverride(camera));
        }


        private static bool s_OcclusionWarningShown;

        /// <summary>
        /// GPU オクルージョンカリングとの非互換を検知して一度だけ警告します。
        /// <para>
        /// GPU Resident Drawer のオクルージョンカリングは、オブジェクトの境界ボックスを
        /// <b>実座標</b>で投影し、前フレームの深度バッファと比較して「隠れている」と判定します。
        /// しかし本手法の深度バッファは<b>ワープ後</b>（カメラ近傍へ圧縮された）値で埋まっているため、
        /// 境界ボックスと深度バッファを異なる空間で比較するため、見えているはずの物が
        /// 「隠れている」と誤判定され、消えることがあります。
        /// </para>
        /// <para>
        /// カリング側にワープを教える手段が無いため、Radial を使う場合は無効化してください。
        /// </para>
        /// </summary>
        private static void WarnIfOcclusionCullingIncompatible()
        {
            if (s_OcclusionWarningShown || (s_Targets.Count == 0 && s_TerrainTargets.Count == 0))
            {
                return;
            }

            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp ||
                !urp.gpuResidentDrawerEnableOcclusionCullingInCameras)
            {
                return;
            }

            s_OcclusionWarningShown = true;
            Debug.LogWarning(
                OmniL10n.Tr(
                    "[Omni] GPU occlusion culling is enabled, but it cannot be used together with " +
                    "Radial warping. Culling is judged against real-coordinate bounding boxes, while the " +
                    "depth buffer holds post-warp values, so visible objects can be misjudged as " +
                    "\"hidden\" and disappear. " +
                    "Disable GPU occlusion culling on the URP asset \"{0}\".", urp.name),
                urp);
        }

        /// <summary>
        /// Radial 対象を MotionVectors パスへ乗せます。
        /// 静的メッシュの既定は <see cref="MotionVectorGenerationMode.Camera"/> で、URP は
        /// 深度とカメラ行列から動きを復元します。しかし本手法は頂点を非線形にワープするため、
        /// 復元される動きが画面上の実際の動きと一致せず、STP/TAA の再投影が破綻します。
        /// Object モードにして、ワープを織り込んだ MotionVectors パスを必ず通します。
        /// <para>
        /// Play Mode 限定です。<see cref="Renderer.motionVectorGenerationMode"/> はシリアライズ
        /// される値のため、Edit Mode で書き換えるとシーンを不用意に dirty 化してしまいます。
        /// 時間的手法が問題になるのは Game View なので、実害はありません。
        /// </para>
        /// </summary>
        private static void EnableObjectMotionVectors(Renderer r)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (r.motionVectorGenerationMode == MotionVectorGenerationMode.Camera)
            {
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            }
        }

        /// <summary>
        /// 指定Rendererが現在Radialマテリアルを使っているかどうかです。
        /// <see cref="RadialCullingSystem"/>がベイク済みEntryの陳腐化（Radial→Unityへ戻された
        /// レンダラーに古い判定を適用してしまう）を検出するために参照するので、internalにしています。
        /// </summary>
        internal static bool UsesRadialShader(Renderer renderer)
        {
            // BillboardRenderer draws with BillboardAsset.material even when its renderer slots are empty.
            if (renderer is BillboardRenderer billboard)
            {
                Material material = billboard.billboard != null ? billboard.billboard.material : null;
                return material != null && IsRadialMaterial(material);
            }

            Material[] mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && IsRadialMaterial(m))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// RendererのMPBがOmni所有で、BRGへ安全に所有移管できるかを判定します。
        /// </summary>
        /// <remarks>
        /// MPBはDomain Reload後もnative側へ残るため、Active対象一覧のstatic状態には依存しません。
        /// 現行マーカーを優先し、導入前のMPBはRadial Shaderと既知値の組合せだけを移行対象にします。
        /// </remarks>
        internal static bool IsOmniOwnedPropertyBlock(Renderer renderer)
        {
            if (renderer == null || !renderer.HasPropertyBlock())
            {
                return false;
            }

            s_OwnershipProbeBlock ??= new MaterialPropertyBlock();
            s_OwnershipProbeBlock.Clear();
            renderer.GetPropertyBlock(s_OwnershipProbeBlock);
            if (s_OwnershipProbeBlock.GetFloat(s_OmniMpbConflictId) ==
                OmniMpbConflictToken)
            {
                return false;
            }

            if (s_OwnershipProbeBlock.GetFloat(s_OmniMpbOwnershipId) ==
                OmniMpbOwnershipToken)
            {
                return true;
            }

            return UsesRadialShader(renderer) &&
                LooksLikeLegacyOmniPropertyBlock(s_OwnershipProbeBlock);
        }

        /// <summary>
        /// OmniがMPBへ最初に書く時だけ所有を刻み、既存の未知MPBは競合として永続化します。
        /// </summary>
        private static void PrepareOmniPropertyBlock(MaterialPropertyBlock block)
        {
            if (block == null ||
                block.GetFloat(s_OmniMpbOwnershipId) == OmniMpbOwnershipToken)
            {
                return;
            }

            bool hasExternalValues =
                !block.isEmpty && !LooksLikeLegacyOmniPropertyBlock(block);
            block.SetFloat(s_OmniMpbOwnershipId, OmniMpbOwnershipToken);
            if (hasExternalValues)
            {
                block.SetFloat(s_OmniMpbConflictId, OmniMpbConflictToken);
            }
        }

        /// <summary>所有マーカー導入前にOmniが書いた最小共通値だけを認識します。</summary>
        private static bool LooksLikeLegacyOmniPropertyBlock(
            MaterialPropertyBlock block)
        {
            if (block == null || block.GetFloat(s_LabelVisibleId) != 1.0f)
            {
                return false;
            }

            float useRadialTransform = block.GetFloat(s_UseRadialTransformId);
            float useRigidAnchor = block.GetFloat(s_UseRigidAnchorId);
            bool knownTransformMode =
                useRadialTransform == -1.0f ||
                useRadialTransform == 0.0f ||
                useRadialTransform == 1.0f;
            return knownTransformMode &&
                (useRigidAnchor == 0.0f || useRigidAnchor == 1.0f);
        }

        /// <summary>
        /// 指定Rendererが現在、剛体アンカーが必須のマテリアル（RigidAnchorTag自己申告）を
        /// 使っているかどうかです。<see cref="RefreshTargets"/>が<see cref="s_RigidAnchor"/>を
        /// このタグへ同期させるために参照します。
        /// </summary>
        internal static bool UsesRigidAnchorShader(Renderer renderer)
        {
            Material[] mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && IsRigidAnchorMaterial(m))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool UsesRigidAnchorProvider(Renderer renderer)
        {
            Omni.Logical.IRadialRigidAnchorProvider provider =
                renderer.GetComponent<Omni.Logical.IRadialRigidAnchorProvider>();
            return provider != null &&
                (!(provider is Behaviour behaviour) || behaviour.isActiveAndEnabled);
        }

        // タグ認識方式のコア。シェーダー名の完全一致に依存しないため、新しい Radial
        // シェーダー（手書きフォークでも ShaderGraph でも）を足してもこの C# は無改修で済む
        // （＝直交）。判定は 2 系統:
        //   (1) 手書き .shader: SubShader タグ "OmniRadial"="True"
        //       （GetTag 第2引数 false = 継承を辿らない。未設定時は既定値 "" を返す）
        //   (2) ShaderGraph: タグを付けにくいので、公開したRadialTransform契約プロパティの有無で判定
        //
        // ★ 比較は必ず大文字小文字を無視すること。Unity はシェーダータグの「値」を小文字化
        //    して保持するため、.shader に "True" と書いても GetTag は "true" を返す。
        //    以前は序数比較していたため (1) は一度も成立しておらず、RadialGlobal.shader が
        //    収集されていたのは (2)（Properties に _RadialGlobal_* を持つ）のおかげだった。
        //    Properties を持たないフォーク（RadialTerrainLit 等）はこれで静かに収集漏れする。
        private static bool IsRadialMaterial(Material m)
        {
            if (m.shader == null)
            {
                return false;
            }

            if (string.Equals(
                    m.GetTag(RadialTag, false, string.Empty), "True",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return RadialMaterialContract.DeclaresRadialTransform(m);
        }

        // RigidAnchorTag はタグでのみ自己申告する（ShaderGraph の代替経路は無い。
        // ShaderGraph は OmniRadialObjectToWarpedWorld を経由しないため、
        // どのみち剛体アンカー分岐へ到達できない）。
        private static bool IsRigidAnchorMaterial(Material m)
        {
            if (m == null || m.shader == null)
            {
                return false;
            }

            return string.Equals(
                m.GetTag(RigidAnchorTag, false, string.Empty), "True",
                StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>明示的なCamera.Render経路でもカメラごとのRadial値を適用します。</summary>
        public static void ApplyForCamera(Camera camera)
        {
            if (camera == null)
                return;
            EnsureSubscribed();
            PrepareCamera(default, camera, useOrderedCommandBuffer: false);
        }

        private static void OnCameraPreCull(Camera camera)
        {
            if (!ShouldUseCameraPreCullFallback(
                    GraphicsSettings.currentRenderPipeline != null))
            {
                return;
            }

            PrepareCamera(default, camera, useOrderedCommandBuffer: false);
        }

        /// <summary>
        /// Built-in Render Pipelineの描画完了後に一時Radial状態を復元します。
        /// SRPではendCameraRenderingが同じ責務を持つため、二重実行しません。
        /// </summary>
        private static void OnCameraPostRender(Camera camera)
        {
            if (ShouldUseCameraPreCullFallback(
                    GraphicsSettings.currentRenderPipeline != null))
            {
                OnEndCameraRendering(default, camera);
            }
        }

        /// <summary>
        /// SRPではbeginCameraRenderingだけがカメラ準備の正本です。Built-in Render Pipelineだけは
        /// 互換用のonPreCull経路を使います。
        /// </summary>
        internal static bool ShouldUseCameraPreCullFallback(bool hasScriptableRenderPipeline)
        {
            return !hasScriptableRenderPipeline;
        }

        /// <summary>
        /// 影を落とす追加ライトの判定はフレーム単位でキャッシュしますが、Edit Mode（Scene View の再描画）では
        /// <see cref="Time.frameCount"/> が進まず、ライトを置く前の判定が残り続けます。描画のたびに捨てて作り直します。
        /// </summary>
        private static void OnBeginContextRendering(ScriptableRenderContext context, System.Collections.Generic.List<Camera> cameras)
        {
            OmniDecalEntityGuard.BeginContext();
            SyncRuntimeMaterialInstances();
            RadialCameraPhysicalOrigin.BeginContext(cameras);
            RadialLightPresentation.BeginContext();
            s_AdditionalShadowLightFrame = -1;
            s_ReflectionProbes = null;
        }

        private static void OnEndContextRendering(ScriptableRenderContext context, System.Collections.Generic.List<Camera> cameras)
        {
            RadialVfxAnchorTable.RestoreCameraTags();
            RadialLightPresentation.EndContext();
            RadialCameraPhysicalOrigin.EndContext();
        }

        /// <summary>
        /// <see cref="OmniNearPatchSystem"/> が視点の近くを切り出す時の、この Camera の視点(Logical の世界の位置)。
        /// Logical の姿勢を持つ Camera はその位置。持たない Scene View・観察カメラは、描く時と同じ Logical の視点
        /// (<see cref="RadialGlobalWarpSourceRegistry"/> か <see cref="SceneViewContextProvider"/> の文脈)を使う。
        /// </summary>
        internal static bool TryResolveNearPatchEye(Camera camera, out Omni.Logical.Position3 eye)
        {
            eye = default;
            if (camera == null) return false;
            if (Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose pose) &&
                pose.PrecisionGuaranteed && pose.TryGetPosition(out eye))
                return true;
            Omni.Logical.SceneViewRenderContext context = Omni.Logical.SceneViewRenderContext.None;
            if (!RadialGlobalWarpSourceRegistry.TryResolve(camera, out _, out context) && SceneViewContextProvider != null)
                context = SceneViewContextProvider(camera);
            return context.IsActive && context.TryGetCameraPosition(camera.transform, out eye);
        }

        /// <summary>
        /// 隠れた物(<see cref="OmniNearPatchSystem"/> の Patch)は FindObjectsByType で集まらないことがあるので、足します(重複は足さない)。
        /// </summary>
        private static Renderer[] AppendNearPatchRenderers(Renderer[] found)
        {
            System.Collections.Generic.IReadOnlyList<Renderer> patches = OmniNearPatchSystem.Renderers;
            if (patches.Count == 0) return found;
            var list = new System.Collections.Generic.List<Renderer>(found);
            var seen = new System.Collections.Generic.HashSet<Renderer>(found);
            for (int i = 0; i < patches.Count; i++)
                if (patches[i] != null && seen.Add(patches[i])) list.Add(patches[i]);
            return list.ToArray();
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            OmniDecalEntityGuard.BeginCamera(camera);
            OmniCameraDepthSampling.BeginCamera(camera);
            RadialCameraPhysicalOrigin.Prepare(camera);
            // 遠い場所の Point／Spot を、この Camera の近くへ置く（Camera の元の位置を決めた後、culling の前）。
            RadialLightPresentation.Prepare(camera, PositionalLights());
            // とても長い三角形の、この Camera の視点の近くの部分を CPU で切り出して描く(culling の前)。
            OmniNearPatchSystem.Prepare(camera);
            PrepareCamera(context, camera, useOrderedCommandBuffer: true);
        }

        private static void PrepareCamera(
            ScriptableRenderContext context, Camera camera, bool useOrderedCommandBuffer)
        {
            using (OmniPerformanceMarkers.RadialCameraPreparation.Auto())
            {
                try
                {
                    RadialRendererBoundsRegistry.RestoreForwardPhysicalBounds();
                    OnBeginCameraRenderingCore(context, camera, useOrderedCommandBuffer);
                }
                catch
                {
                    RadialVfxAnchorTable.RestoreCameraTags(camera);
                    Omni.Logical.FiniteSkinnedPresentation.RestoreDefaultSuppression();
                    // callback途中の例外ではcamera別/共有Boundsとpacketを残さずAuthoring値へ戻します。
                    RestoreCameraScopedBounds();
                    RestoreAllFastUnityTransformState();
                    InvalidateTargetCache(
                        OmniRenderCacheDomain.RendererCompatibility |
                        OmniRenderCacheDomain.RendererState,
                        OmniRenderCacheChangeReason.CacheReset,
                        requestRepaint: false);
                    WriteSharedCameraPacket(
                        context, useOrderedCommandBuffer, camera,
                        CreateDisabledSharedCameraPacket(camera));
                    RestoreCameraScopedVisibility();
                    RestoreSafeSortMode(camera);
                    RadialCameraProjectionOverrides.Restore(camera);
                    throw;
                }
            }
        }

        private static void OnBeginCameraRenderingCore(
            ScriptableRenderContext context, Camera camera, bool useOrderedCommandBuffer)
        {
            RadialLodGroupPresentation.RestoreAll();
            Omni.Logical.FiniteSkinnedPresentation.RestoreDefaultSuppression();
            // 「どの層が何件消したか」の集計をフレーム境界で確定させます。Preview/Reflection
            // カメラで早期returnする前に呼ぶことで、描画されるフレームでは必ず1回通ります。
            using (OmniPerformanceMarkers.RadialCameraFrameReset.Auto())
            {
                Omni.Logical.OmniCullingDebug.BeginFrame();
                // 旧active-view scratchを破棄します。camera Bounds自体は次の差分scopeで
                // missingだけをUnity cull開始前に復元し、同一viewのnative writeを省略します。
                RadialIndexedRendererCulling.AbortActiveCamera();
                // 透明物・骨格・Local Particleの一時world BoundsはCamera固有です。遅延endや明示ApplyForCameraで
                // 前viewが残っていても、次Cameraのsource Boundsを読む前に必ず元ownershipへ戻します。
                RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds();
                RestoreCameraScopedVisibility();
                RestoreSafeSortMode(camera);
            }
            if (camera == null ||
                camera.cameraType == CameraType.Preview ||
                camera.cameraType == CameraType.Reflection)
            {
                // 非Radial viewへCamera別Boundsを持ち越さず、共有packetも明示的にnativeへ戻す。
                RadialRendererBoundsRegistry.RestoreActiveBounds();
                if (camera != null)
                {
                    WriteSharedCameraPacket(
                        context, useOrderedCommandBuffer, camera,
                        CreateDisabledSharedCameraPacket(camera));
                }
                PublishCameraWork(0, 0, 0, 0, camera != null ? 1 : 0);
                return;
            }

            int poseEvaluatedCount = 0;
            int materialPropertyBlockWriteCount = 0;
            int boundsBuildCount = 0;
            int preciseFallbackCount = 0;
            int sharedPacketWriteCount = 0;

            // このカメラのワープ元を解決します。優先順位は
            //   1. カメラ自身の RadialCamera（Game 等）
            //   2. RadialGlobalWarpSourceRegistry（観察カメラ。「カメラAの投影を適用した
            //      世界をカメラBから観察する」ための対応付け。仮想論理視点も一緒に供給される）
            //   3. Editor が供給する Scene View 用ドライバ（ActiveScaleCamera）
            // いずれも無ければ何もしません（干渉しない）。
            RadialCamera ownDriver;
            RadialWarpSource source;
            Omni.Logical.SceneViewRenderContext logicalContext;
            using (OmniPerformanceMarkers.RadialCameraContextResolve.Auto())
            {
                ownDriver = camera.GetComponent<RadialCamera>();
                source = ownDriver != null && ownDriver.enabled
                    ? RadialWarpSource.Owner(ownDriver)
                    : RadialWarpSource.None;

                bool resolvedFromRegistry = false;
                logicalContext = Omni.Logical.SceneViewRenderContext.None;
                if (!source.HasDriver)
                {
                    resolvedFromRegistry = RadialGlobalWarpSourceRegistry.TryResolve(
                        camera, out source, out logicalContext);
                    if (!resolvedFromRegistry)
                    {
                        source = SceneViewDriverProvider != null
                            ? SceneViewDriverProvider(camera)
                            : RadialWarpSource.None;
                    }
                }

                // 登録経由の観察カメラは、登録時の供給元だけが仮想論理視点を決めます。
                // Editor の Scene View 用供給元をGame／Playerのカメラへ重ねません。
                if (!resolvedFromRegistry)
                {
                    logicalContext = SceneViewContextProvider != null
                        ? SceneViewContextProvider(camera)
                        : Omni.Logical.SceneViewRenderContext.None;
                }
            }
            // 論理Scene ViewのCPUカリングはUnity標準行列へ委ねます。論理座標は頂点側で
            // camera-relativeへ圧縮され、Renderer側の代理Boundsもカメラ中心へ同期されるため、
            // 論理near/farをCamera.cullingMatrixへ写すとCPUとGPUの責務が混ざります。
            bool useUnityStandardCulling = true;

            // Scene Viewではドメインリロードや前フレームの描画失敗後もネイティブ側の
            // 非シリアライズのカリング行列が残ることがあります。標準経路と論理経路の
            // 開始時にだけ一時カリング上書きを復元します。投影行列は、既存の保存状態が
            // あればRadialCameraProjectionOverrides.Restoreで戻し、未保存のカスタム投影を勝手に破棄しません。
            bool identity;
            bool nativeIdentity;
            WarpParameters parameters;
            bool legacyShellCullingRequested = false;
            bool hasCameraRelativeFrame;
            bool canRetainConservativeBounds;
            using (OmniPerformanceMarkers.RadialCameraProjection.Auto())
            {
                using (OmniPerformanceMarkers.RadialCameraProjectionSetup.Auto())
                {
                    RadialCameraProjectionOverrides.Restore(camera);
                    ResetStandardCullingMatrix(camera);

            // ── 恒等（ワープ無効）か通常かを決める ──────────────────────
            //
            // ここで早期 return してはいけません。生成シェーダーの Properties 既定値は
            // Mode=2（恒等の -1 ではない）なので、「一度も書き込まれていないマテリアル」は
            // 既定値のままワープします。さらに MPB と Shader.SetGlobal* に前回書いた値は
            // 誰も消してくれません。したがって無効化は「書かない」では実現できず、
            // 恒等値を能動的に配布するしかありません。
            //
            // 平行投影は恒等にします（near は下で論理 Near に合わせます）。
                    identity = !WarpEnabled || !source.HasDriver || camera.orthographic;
                    nativeIdentity = identity && !source.HasDriver && !logicalContext.IsActive;

            // 恒等を選んだ判断材料を「決めた時点で」記録します。3条件はどれも描画後に
            // 読み直しても当時の値を復元できないため、Omni Debug Overlay は
            // 「どの層が隠したか」は言えても「なぜ恒等になったか」を言えませんでした。
            // 恒等分岐でもRadial対応対象はidentity写像で表示します。ここでは表示抑制の
            // 理由ではなく、どのワープ経路を選んだかを診断へ残します。
                    Omni.Logical.OmniCullingDebug.NoteWarpMode(
                        camera, identity, WarpEnabled, source.HasDriver, camera.orthographic);

                    if (!identity||logicalContext.IsActive)
                    {
                        ApplySafeSortMode(camera);
                    }
                }

                using (OmniPerformanceMarkers.RadialCameraProjectionClip.Auto())
                {
                    if (identity)
            {
                if (Omni.Logical.OmniCullingDebug.DisableCulling && !useUnityStandardCulling)
                {
                    // 「シーンビュー(標準)」や平行投影でも全表示にします。恒等ワープでも
                    // 論理ピボット相対で描かれる対象があり、標準カリングは実座標を見るためです。
                    ResetStandardCullingMatrix(camera);
                    UpdateClipPlaneOverride(
                        camera,
                        source.Driver,
                        synchronizeCameraClipPlanes: true,
                        includeRadialIdentityBounds: nativeIdentity);
                }
                else
                {
                    if (useUnityStandardCulling)
                    {
                        ResetStandardCullingMatrix(camera);
                    }
                    else
                    {
                        RestoreCullingMatrix(camera);
                    }
                    NoteStandardCullingMatrix(camera);

                    // 平行投影は放射ワープが恒等なので、描画座標＝実座標です。写像を挟まない分
                    // 論理 Near 平面をそのまま投影行列の near にでき、中央も四隅も厳密に一致します。
                    // それ以外の恒等（ワープ無効・ドライバ未解決）は従来どおり復元します。
                    if (camera.orthographic&&WarpEnabled&&source.HasDriver)
                    {
                        UpdateOrthographicNearClipOverride(
                            camera, source.Driver, synchronizeCameraClipPlanes: useUnityStandardCulling);
                    }
                    else if (Omni.Logical.OmniCullingDebug.DisableCulling && useUnityStandardCulling)
                    {
                        UpdateClipPlaneOverride(
                            camera,
                            source.Driver,
                            synchronizeCameraClipPlanes: true,
                            includeRadialIdentityBounds: nativeIdentity);
                    }
                    else if (AdditionalProjectionFarRequirementProvider != null)
                    {
                        // Unity標準表示でも安全域面・線などRenderer集合に属さないEditor補助描画は
                        // Cameraの実投影範囲を必要とします。Scene RendererのBoundsは標準表示の
                        // 見え方を変えないよう統合せず、補助描画が明示したO(1)要件だけを使います。
                        UpdateClipPlaneOverride(
                            camera,
                            source.Driver,
                            synchronizeCameraClipPlanes: true,
                            includeRadialIdentityBounds: false,
                            includeSceneContentRequirements: false);
                    }
                    else
                    {
                        NoteUnresolvedNearClip(camera, camera.orthographic);
                        RadialCameraProjectionOverrides.Restore(camera);
                    }
                }

                // ClearAll は forceRenderingOff = false しか書かない fail-open な操作です。
                // シェルカリング権限を持たないカメラも含め、ここは常に呼びます。呼ぶのをやめる
                // だけだと、最後に true を書かれた Renderer が消えたまま永久に残ります。
                ResetStandardCullingMatrix(camera);
                NoteStandardCullingMatrix(camera);
                RadialCullingSystem.ClearAll();
            }
            else
            {
                RadialCamera driver = source.Driver;

                // Observerの目の差分は、後段でLogical mantissa/exponentとしてGPUへ渡します。
                // 描画cameraのworldToCameraMatrixは一切上書きしません。
                // cullingMatrix は camera.cullingMatrix でカメラごとにスコープされるため、
                // ワープ中心が描画中カメラ自身の位置と一致してさえいれば上書きしてよい。
                //
                // Scene View が基準カメラを借りる場合（Observer経路）は、ワープ中心と描画カメラの
                // 位置が異なります。ここで標準のカリングへ戻してはいけません。標準のカリングは
                // **ワープ前の実座標**を描画カメラ自身の錐台と比べるのに対し、実際の描画は
                // **ワープ後の座標**で行われるため、判定と描画が食い違い「視点を少し回すまで
                // オブジェクトが出てこない」取りこぼしになります。
                //
                // 代わりにカメラ別の保守Boundsを使います。includeUnwarpedCullingVolume
                // を立てると、ワープ後の逆写像ボリュームに加えて非ワープの錐台も和集合へ含めた
                // 保守的な箱を作るので（RadialObserverCulling.TryBuildCullingMatrix 参照）、
                // 標準カリングより落とす対象が必ず少ない fail-open 側になります。
                // Scene View 用ドライバ（RadialGlobalEditorDriver）は、まさにこれを期待して
                // includeUnwarpedCullingVolume: true を渡しています。
                bool centersAligned = AreCullingCentersAligned(camera, driver);
                if (useUnityStandardCulling)
                {
                    // 論理Scene Viewでは、通常・Observer・fail-openを含む全ての独自
                    // cullingMatrixを使わない。圧縮後の描画座標は代理Boundsで候補に入る。
                    using (OmniPerformanceMarkers.RadialCameraProjectionClipReset.Auto())
                    {
                        ResetStandardCullingMatrix(camera);
                    }
                    using (OmniPerformanceMarkers.RadialCameraProjectionClipNote.Auto())
                    {
                        NoteStandardCullingMatrix(camera);
                    }
                    if (useUnityStandardCulling ||
                        (centersAligned &&
                         (source.ApplyCullingMatrixOverride || source.ApplyConservativeObserverCulling)))
                    {
                        using (OmniPerformanceMarkers.RadialCameraProjectionClipUpdate.Auto())
                        {
                            UpdateClipPlaneOverride(
                                camera, driver, synchronizeCameraClipPlanes: true, useLogicalFar: true);
                        }
                    }
                    else
                    {
                        RadialCameraProjectionOverrides.Restore(camera);
                    }
                    using (OmniPerformanceMarkers.RadialCameraProjectionClipReset.Auto())
                    {
                        ResetStandardCullingMatrix(camera);
                    }
                    using (OmniPerformanceMarkers.RadialCameraProjectionClipNote.Auto())
                    {
                        NoteStandardCullingMatrix(camera);
                    }
                }
                else if (source.ApplyCullingMatrixOverride && centersAligned)
                {
                    ResetStandardCullingMatrix(camera);
                    UpdateClipPlaneOverride(camera,driver, synchronizeCameraClipPlanes: false, useLogicalFar: true);
                }
                else if (source.ApplyConservativeObserverCulling)
                {
                    // Observerは中心一致時だけOwnerと同じnear/far補正を使います。
                    // 中心が異なる場合は基準カメラ中心の保守的なボリュームを使います。
                    if (centersAligned)
                    {
                        ResetStandardCullingMatrix(camera);
                        UpdateClipPlaneOverride(camera,driver, synchronizeCameraClipPlanes: false, useLogicalFar: true);
                    }
                    else
                    {
                        // Observerも保守Boundsへ候補を渡し、Unity標準行列のまま描画します。
                        ResetStandardCullingMatrix(camera);
                        NoteStandardCullingMatrix(camera);
                        RadialCameraProjectionOverrides.Restore(camera);
                    }
                }
                else
                {
                    RestoreCullingMatrix(camera);

                    RadialCameraProjectionOverrides.Restore(camera);
                }


                // forceRenderingOff はカメラ非依存のグローバルなので、権限を持つカメラだけが
                // true を適用する。権限の無いカメラは「隠さない」側（fail-open）へ倒す。
                // false を書くことは他カメラの描画欠損を絶対に生まない（次に権限を持つカメラが
                // 自分の描画直前に再適用するため）。
                // RadialCullingSystemは平行投影を対象にせず即returnします。
                // そのまま呼ぶと、直前の透視Scene Viewが書いたforceRenderingOffが残り、
                // 平行投影のScene Viewでは球本体だけが永続的に消えます。平行投影と
                // シェルカリング権限のない観察カメラは、どちらもfail-openで解除します。
                // OmniCullingDebug.DisableCullingも同じくfail-open側（ClearAll）へ倒します。
                // 実行判断は検証済みBVH membershipとLogical eye/centerが揃う後段へ移す。
                // ここで従来scanを開始すると、Gardenの4,000 Rendererをindexed経路と
                // 二重走査してしまいます。
                legacyShellCullingRequested =
                    source.ApplyShellCulling && !camera.orthographic &&
                    !Omni.Logical.OmniCullingDebug.DisableCulling;
                using (OmniPerformanceMarkers.RadialCameraProjectionClipClear.Auto())
                {
                    RadialCullingSystem.ClearAll();
                }

                    }
                }

            // Logical中心・目の差分をGPU用frameへ符号化する。失敗時もframeはゼロeyeの
            // fail-open値を持つため、絶対float座標へ戻して補正しない。
                using (OmniPerformanceMarkers.RadialCameraRelativeFrame.Auto())
                {
                    hasCameraRelativeFrame = TryCreateCameraRelativeWarpParameters(
                        camera, in source, in logicalContext, identity, out parameters);
                    if (!hasCameraRelativeFrame)
                    {
                        // ObserverのLogical eye差分を符号化できない状態でゼロeyeを使うと、
                        // 実際の視点と異なる投影になり画面全体が壊れます。packetを止め、
                        // Unityの標準頂点経路へ倒して可視性を優先します。
                        RadialCameraProjectionOverrides.Restore(camera);
                        ResetStandardCullingMatrix(camera);
                        RadialCullingSystem.ClearAll();
                    }
                    // 保守BoundsはCameraの物理位置を中心に置きます。Logicalの位置を持つCameraは、Unityの位置が
                    // 有限でなくても相対frameを作れますが、そのときは箱を置く位置の根拠がありません。
                    // 原点などの代わりの位置へ置かず、保守Boundsを使わない側（元Bounds）へ倒します。
                    canRetainConservativeBounds =
                        !identity && hasCameraRelativeFrame && source.HasDriver &&
                        IsFinite(camera.transform.position);
                    if (!canRetainConservativeBounds)
                    {
                        // identity／非Radial／位置が有限でないCameraへの遷移は元Boundsへ完全復元する。Record容量は再利用する。
                        RadialRendererBoundsRegistry.RestoreActiveBounds();
                    }
                }
            }

            bool rigidLabelsVisible;
            using (OmniPerformanceMarkers.RadialCameraTargetMaintenance.Auto())
            {
                if (IsTargetCacheStale())
                {
                    RefreshTargets();
                }

                RefreshDynamicWorldSpaceFallbackClassification();
                if (canRetainConservativeBounds)
                {
                    EnsureSharedFailOpenCameraCoverage(camera);
                }
                if (WarpEnabled && (identity || !hasCameraRelativeFrame))
                {
                    // 互換性の非表示がdrawHeightmapを控える前に、元の地形の表示へ戻しておきます。
                    HideTerrainPatchesForCamera();
                }
                ApplyMaterialCompatibility(identity, camera, in logicalContext);

            // Scene Viewの論理文脈と相対frame符号化失敗は、通常カメラ用のMPBと互換ではない。
            // これらの経路ではキャッシュを使わず、次に通常経路へ戻るときも必ず再配布する。
                if (logicalContext.IsActive || !hasCameraRelativeFrame)
                {
                    RadialFarFieldCache.InvalidateAll();
                }

            // TMPラベルは剛体アンカーで形を保ちますが、論理カメラがUnityの物理安全域を
            // 大きく外れると注釈の投影が画面全体を覆うことがあります。カメラ単位のMPB
            // フラグでラベルだけを抑制し、球本体や他のRadial Rendererは描画し続けます。
                rigidLabelsVisible = IsLabelViewportStable(camera, in logicalContext);
            }

            using (OmniPerformanceMarkers.RadialViewPublish.Auto())
            {
                PublishRadialViewSnapshot(
                    camera,in source,in logicalContext,identity,hasCameraRelativeFrame,
                    in parameters);
            }

            // グローバルは対象 Renderer の有無に関わらず必ず出します。
            // フルスクリーンパスや Renderer Feature は s_Targets に載らず、
            // plain global 経路（RadialInject.hlsl）からしか値を受け取れません。
            Vector4 linearDepthRange = Vector4.zero;
            UnityEngine.Rendering.Universal.ScriptableRenderer linearDepthRenderer = null;
            var h2Attachment = UnityEngine.Experimental.Rendering.GraphicsFormat.None;
            bool linearDepthPrepared = useOrderedCommandBuffer && !identity && hasCameraRelativeFrame &&
                ownDriver != null && source.Driver == ownDriver && OmniCameraDepthSampling.TryPrepareCamera(
                    camera, out linearDepthRenderer, out linearDepthRange, out h2Attachment);
            if (linearDepthPrepared && h2Attachment != UnityEngine.Experimental.Rendering.GraphicsFormat.None)
            {
                bool d24 = OmniCameraDepthSampling.IsLinearAttachmentFormat(h2Attachment);
                if (AreCullingCentersAligned(camera, source.Driver) &&
                    OmniCameraDepthSampling.TryH2Range(parameters.LogicalNearClip, parameters.LogicalFarClip,
                        parameters.Log2ViewScale, h2Attachment, out var h2Range))
                    linearDepthRange = h2Range;
                else if (!d24)
                    linearDepthPrepared = false;
            }
            Vector4 splitProjection=Vector4.zero;
            bool nativeGraphTerrainCulling = false;
            if(!identity&&hasCameraRelativeFrame&&source.HasDriver&&
                AreCullingCentersAligned(camera,source.Driver)&&
                UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is
                    UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urpAsset)
            {
                float mainShadowDistance = urpAsset.supportsMainLightShadows ? urpAsset.shadowDistance : 0f;
                if (RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(
                    camera, out splitProjection, mainShadowDistance) &&
                    camera.cameraType == CameraType.Game && source.ApplyCullingMatrixOverride &&
                    parameters.EyeRelative.Equals(Vector4.zero) && !logicalContext.IsActive &&
                    OmniCameraRenderingPath.TryGetUniversalRenderer(camera, out _, out RenderingMode mode) &&
                    mode is RenderingMode.Forward or RenderingMode.ForwardPlus)
                {
                    nativeGraphTerrainCulling = TryPrepareNativeTerrainGraphCulling(camera, in parameters, mainShadowDistance);
                }
            }

            SharedCameraPacket sharedPacket;
            using (OmniPerformanceMarkers.RadialGlobalBindings.Auto())
            {
                WriteGlobalWarpParameters(in parameters);
                TryCreateSharedCameraPacket(
                    camera, in source, in logicalContext, identity,
                    hasCameraRelativeFrame, rigidLabelsVisible, in parameters,
                    out sharedPacket,splitProjection, linearDepthPrepared ? linearDepthRange : Vector4.zero);
                WriteSharedCameraPacket(
                    context, useOrderedCommandBuffer, camera, in sharedPacket);
                sharedPacketWriteCount = 1;
                if (sharedPacket.LinearDepthRange.w > 0f)
                    OmniCameraDepthSampling.ScheduleCameraCopies(linearDepthRenderer, camera, sharedPacket.LinearDepthRange.z);

                // 原点から遠い VFX（RadialVfxAnchorTable）の表を、このカメラの写像の中心で配ります。
                // 下の早期 return より前に置き、写像の無いカメラでも前のカメラの表を残しません。
                if (RadialVfxAnchorTable.AssignedCount > 0)
                {
                    bool hasAnchorCenter = TryResolveWarpCenter(
                        camera, in source, in logicalContext, out Omni.Logical.Position3 anchorCenter);
                    bool hasAnchorEye = TryResolveEyePosition(
                        camera, in logicalContext, out Omni.Logical.Position3 anchorEye);
                    RadialVfxAnchorTable.PublishForCamera(
                        context, useOrderedCommandBuffer, camera,
                        WarpEnabled && sharedPacket.Enabled && hasCameraRelativeFrame && hasAnchorCenter,
                        in anchorCenter, hasAnchorEye, in anchorEye);
                }
            }

            // Warpキルスイッチはglobal状態です。RefreshTargetsでtrue precise対象を一度だけ
            // UseRadialTransform=0へ戻した後は、Scene Viewの再描画ごとにRenderer MPBを
            // read-modify-writeする必要がありません。TerrainはUnity固有MPBとpatch teardownを
            // 持つため、既存の明示経路へ残します。
            if (!WarpEnabled && s_TerrainTargets.Count == 0)
            {
                WriteMaterialParametersForCachedInstances(in parameters, in parameters);
                PublishCameraWork(0, 0, 0, 0, sharedPacketWriteCount);
                return;
            }

            preciseFallbackCount = s_PreciseTargets.Count + s_TerrainTargets.Count;
            if (s_Targets.Count == 0 && s_TerrainTargets.Count == 0)
            {
                PublishCameraWork(
                    poseEvaluatedCount, materialPropertyBlockWriteCount, boundsBuildCount,
                    preciseFallbackCount, sharedPacketWriteCount);
                return;
            }

            s_Block ??= new MaterialPropertyBlock();
            WarpParameters identityParameters = CreateIdentityParameters(camera);

            // 遠景キャッシュ用のキー。位置は無効化半径の判定が担当するので、
            // ここでは「どのカメラか」と「カーブ形状」だけを見ます。
            int curveKey = RadialFarFieldCache.MakeCurveKey(
                parameters.Mode, parameters.Log2ViewScale);
            bool hasCacheCenter = TryResolveWarpCenter(
                camera, in source, in logicalContext, out Omni.Logical.Position3 logicalCacheCenter);
            bool hasEye = TryResolveEyePosition(
                camera, in logicalContext, out Omni.Logical.Position3 logicalEye);
            bool useConservativeRadialBounds = canRetainConservativeBounds;
            RadialSettings cullingBoundsSettings = useConservativeRadialBounds
                ? RadialSettings.FromDriver(source.Driver)
                : RadialSettings.Default;
            float mappedEyeDistance = 0.0f;
            bool hasMappedEyeDistance = useConservativeRadialBounds &&
                hasCacheCenter &&
                hasEye &&
                RadialCullingBoundsBuilder.TryGetMappedEyeDistance(
                    in logicalCacheCenter,
                    in logicalEye,
                    in cullingBoundsSettings,
                    out mappedEyeDistance);
            // GPUは最終的にcamera-relativeのmapped空間を投影するため、Unity標準カリングへ渡す
            // Boundsの中心は常に描画中Cameraの物理位置に置きます。Observerのdriver位置へ置くと、
            // 別Cameraの錐台で正しく描画される物をCPU側で取りこぼします。位置が有限でないCameraは
            // canRetainConservativeBoundsがfalseなので、保守Boundsの経路はこの値を使いません。
            Vector3 physicalWarpCenter = camera.transform.position;
            ulong cameraBoundsRevision = EntityId.ToULong(camera.GetEntityId());
            // Forward（Forward+ ではない）の追加ライトは、Unity が Renderer の Bounds とライトの範囲の重なりで決める
            // 物体ごとの一覧で渡ります。Bounds がワープ後のカメラ近傍だけだと、物理位置のライトと重ならず一覧が空になるので、
            // Forward のカメラでは非ワープ（物理）の範囲も Bounds へ含めます（RENDER-FWD-LIGHT-001）。
            bool includeUnwarpedVolume =
                ResolveIncludeUnwarpedCullingVolume(source.IncludeUnwarpedCullingVolume, camera);
            if (useConservativeRadialBounds)
            {
                // indexed staticとprecise fallbackを同じrevisionへ記録する。適用完了直後に
                // EndScopeし、前view missingだけをUnity cull開始前に差分復元する。
                RadialRendererBoundsRegistry.BeginScope();
            }

            bool canUseIndexedStaticCulling = ShouldUseIndexedStaticCulling(
                useConservativeRadialBounds,
                hasCacheCenter,
                in logicalCacheCenter,
                hasEye,
                in logicalEye);
            RadialIndexedCullingResult indexedCullingResult =
                RadialIndexedCullingResult.NotApplicable;
            if (canUseIndexedStaticCulling)
            {
                indexedCullingResult = RadialIndexedRendererCulling.ApplyForCamera(
                    camera,
                    in logicalCacheCenter,
                    in logicalEye,
                    physicalWarpCenter,
                    in cullingBoundsSettings,
                    includeUnwarpedVolume,
                    cameraBoundsRevision);
                boundsBuildCount += RadialIndexedRendererCulling.LastCandidateCount;
            }

            if (indexedCullingResult != RadialIndexedCullingResult.NotApplicable)
            {
                // indexed staticはRenderer.forceRenderingOffを使わない。dynamic/非indexedも
                // 可視側へ残し、複数Cameraでグローバルvisibilityを共有しません。
                RadialCullingSystem.ClearAll();
            }
            else if (legacyShellCullingRequested)
            {
                RadialCullingSystem.ApplyShellCulling(camera, source.Driver);
            }
            else
            {
                RadialCullingSystem.ClearAll();
            }

            // beginCameraRendering はカメラ描画の直前に発火するため、ここで書いた
            // MaterialPropertyBlock はこのカメラの不透明描画で読み取られます。
            // カメラ順次描画のため、カメラごとに正しい値が反映されます。
            using (OmniPerformanceMarkers.RadialRendererTraversal.Auto())
            {
            // 透明物・骨格・Local Particle は GPU と同じ shared packet で一時 Bounds を計算します。
            // Forward で物理範囲を使える不透明な骨格はカリング前に元の Bounds に戻します。
            if (useConservativeRadialBounds && sharedPacket.Enabled)
            {
                bool nativeVfxSort = false;
                for (int i = s_SharedUnityTransformBoundsTargets.Count - 1; i >= 0; i--)
                {
                    Renderer sharedRenderer = s_SharedUnityTransformBoundsTargets[i];
                    if (sharedRenderer == null)
                    {
                        s_SharedUnityTransformBoundsTargets.RemoveAt(i);
                        s_SharedUnityTransformBoundsSet.Remove(sharedRenderer);
                        continue;
                    }

                    // Unity標準カリングと同様に、Cameraが描画しないLayerは
                    // 高精度Bounds構築より前に除外する。
                    if (!IsRendererLayerVisibleToCamera(camera, sharedRenderer))
                        continue;

                    Bounds transientWorldBounds;
                    using (OmniPerformanceMarkers.RadialBoundsBuild.Auto())
                    {
                        // falseでもcamera中心の有限fail-open Boundsが返るため、その値を適用します。
                        if (RadialVfxRendererRegistry.Contains(sharedRenderer))
                        {
                            RadialVfxRendererRegistry.TryBuildForCamera(
                                sharedRenderer, camera, in sharedPacket, out transientWorldBounds);
                        }
                        else
                        {
                            TryBuildSharedTransientWorldBounds(
                                sharedRenderer, camera, in sharedPacket, out transientWorldBounds);
                        }
                    }

                    using (OmniPerformanceMarkers.RadialBoundsApply.Auto())
                    {
                        bool applied = RadialRendererBoundsRegistry.TryApplyTransientWorld(
                            sharedRenderer,
                            in transientWorldBounds);
                        // VFX が world Bounds を受け付けないと、ソート中心は物理位置のまま残る。
                        if (!applied && RadialVfxRendererRegistry.Contains(sharedRenderer) &&
                            sharedRenderer.enabled && !sharedRenderer.forceRenderingOff &&
                            sharedRenderer.gameObject.activeInHierarchy)
                            nativeVfxSort = true;
                    }
                    boundsBuildCount++;
                }

                if (nativeVfxSort && useOrderedCommandBuffer && !logicalContext.IsActive &&
                    IsEyeAtWarpCenter(camera, in source) && camera.cameraType == CameraType.Game)
                    RadialRendererBoundsRegistry.RestorePhysicalMeshBoundsForVfx(camera);
            }

            for (int i = s_PreciseTargets.Count - 1; i >= 0; i--)
            {
                Renderer r = s_PreciseTargets[i];
                if (r == null)
                {
                    s_PreciseTargets.RemoveAt(i);
                    s_Targets.Remove(r);
                    continue;
                }

                // Layer不一致のRendererへ任意精度姿勢解決、Material複製、
                // PropertyBlock更新を行わない。
                if (!IsRendererLayerVisibleToCamera(camera, r))
                    continue;

                EnsureRuntimeMaterialInstances(r);
                bool rendererIdentity = s_IdentityWarp.Contains(r);
                bool finiteSkinned = Omni.Logical.FiniteSkinnedPresentation.TryGetOwner(r, out var finiteOwner);
                // Logical姿勢の合成と有限Bounds準備より先に、完全に配布済みの遠景だけを止める。
                // 既にProxyを使っている対象はカメラ追従Boundsを更新する必要があるため省略しない。
                bool canUseFarFieldCache =
                    !finiteSkinned && !rendererIdentity &&
                    !useConservativeRadialBounds &&
                    !logicalContext.IsActive && hasCameraRelativeFrame && hasCacheCenter;
                if (canUseFarFieldCache &&
                    !Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(r) &&
                    RadialFarFieldCache.ShouldSkipUpdate(
                        r, in logicalCacheCenter, camera, source.Driver, curveKey))
                {
                    continue;
                }

                poseEvaluatedCount++;
                bool poseResolved=TryResolveRenderState(
                    r,camera,in logicalContext,out Omni.Logical.RenderPose pose,
                    out Omni.Logical.PhysicalSafetyResult cachedSafety,
                    out bool hasPrecomputedSafety);
                if(!poseResolved)
                {
                    continue;
                }
                Renderer renderTarget;
                Omni.Logical.PhysicalSafetyResult safetyResult;
                bool prepared;
                bool usesCachedSafeResult=false;
                if (finiteSkinned && !identity && !rendererIdentity &&
                    sharedPacket.Enabled && hasCameraRelativeFrame && hasCacheCenter)
                {
                    prepared = Omni.Logical.RenderProxyRegistry.TryPrepareFiniteSkinned(
                        (SkinnedMeshRenderer)r, camera, in cachedSafety, out renderTarget);
                    safetyResult = cachedSafety;
                    if (prepared)
                    {
                        finiteOwner.RevealForRadialCamera((SkinnedMeshRenderer)r);
                        finiteOwner.PlaceForAdditionalLightShadows(camera);
                    }
                }
                else if (finiteSkinned && finiteOwner.RequiresFinitePresentation)
                {
                    // Standard/恒等のnative描画へ原点presentationをそのまま見せません。
                    Omni.Logical.RenderProxyRegistry.RejectFiniteSkinned((SkinnedMeshRenderer)r,
                        "The opted-in far skin requires a Radial camera and cannot use native identity rendering.");
                    prepared = false;
                    renderTarget = r;
                    safetyResult = cachedSafety;
                }
                else if (nativeIdentity || rendererIdentity)
                {
                    // driverを持たないUnity標準表示と恒等の印を持つRendererでは、GPU頂点も実Transformのままです。
                    // Radial表示が残したカメラ追従custom Boundsを使うと、Far要求と選択が
                    // 実位置から外れるため、元Rendererのnative Boundsへ戻します。
                    Omni.Logical.RenderProxyRegistry.Restore(r);
                    renderTarget = r;
                    safetyResult = default;
                    prepared=true;
                }
                else if(hasPrecomputedSafety&&cachedSafety.IsSafe)
                {
                    prepared=Omni.Logical.RenderProxyRegistry.PrepareKnownSafe(
                        r,in pose,in cachedSafety,warnIfNeutralizedButSafe:true);
                    renderTarget=r;
                    safetyResult=default;
                    usesCachedSafeResult=prepared;
                }
                else
                {
                    prepared=hasPrecomputedSafety
                    ? Omni.Logical.RenderProxyRegistry.TryPrepare(
                        r,camera,in pose,in cachedSafety,out renderTarget,out safetyResult)
                    : Omni.Logical.RenderProxyRegistry.TryPrepareCameraDependentPose(
                        r,camera,in pose,out renderTarget,out safetyResult);
                }
                if(!prepared)
                {
                    continue;
                }
                if (useConservativeRadialBounds && rendererIdentity)
                {
                    // 恒等のRendererは実位置に描くので、写像後の保守Boundsではなくnative Boundsで
                    // カリングします（URPの列と同じ判定）。
                    RadialRendererBoundsRegistry.Restore(r);
                }
                else if (useConservativeRadialBounds)
                {
                    // Logical proxyは既に有限なCamera追従Boundsを所有するため、二重適用しません。
                    if (Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(r))
                    {
                        // TryPrepareが今Camera用proxy Boundsを同期済みなので、前Cameraの復元値を書かない。
                        RadialRendererBoundsRegistry.RelinquishPreservingCurrent(renderTarget);
                    }
                    else
                    {
                        boundsBuildCount++;
                        if(usesCachedSafeResult)
                        {
                            ApplyConservativeRadialCullingBounds(
                                renderTarget, in cachedSafety, hasCacheCenter,
                                in logicalCacheCenter, hasMappedEyeDistance, mappedEyeDistance,
                                physicalWarpCenter,
                                in cullingBoundsSettings, includeUnwarpedVolume,
                                cameraBoundsRevision, EntityId.ToULong(r.GetEntityId()));
                        }
                        else
                        {
                            ApplyConservativeRadialCullingBounds(
                                renderTarget, in safetyResult, hasCacheCenter,
                                in logicalCacheCenter, hasMappedEyeDistance, mappedEyeDistance,
                                physicalWarpCenter,
                                in cullingBoundsSettings, includeUnwarpedVolume,
                                cameraBoundsRevision, EntityId.ToULong(r.GetEntityId()));
                        }
                    }
                }
                using (OmniPerformanceMarkers.RadialPropertyBlock.Auto())
                {
                    r.GetPropertyBlock(s_Block);
                    if (rendererIdentity)
                    {
                        WriteWarpParameters(s_Block, in identityParameters);
                    }
                    else
                    {
                        WriteWarpParameters(s_Block, in parameters);
                    }
                    if (nativeIdentity ||
                        rendererIdentity ||
                        !hasCameraRelativeFrame ||
                        !hasCacheCenter ||
                        s_DedicatedWorldSpaceFallbackTargets.Contains(r))
                    {
                        // driverなしUnity標準表示では、元Rendererの実Transformとnative Boundsを
                        // そのまま使う。前Cameraが残したRadial頂点変換まで恒等パケットで再構成
                        // すると、CPUの実座標とGPU頂点経路が分離して遠方対象が消える。
                        ClearRadialTransformParameters(s_Block);
                    }
                    else
                    {
                        WriteCameraScopedRadialTransform(
                            s_Block,r,camera,in logicalCacheCenter,in pose,identity,
                            s_RigidAnchor.Contains(r), linearDepthPrepared && linearDepthRange.z == -2f);
                    }
                    WriteLabelVisibility(
                        s_Block,
                        !s_RigidAnchor.Contains(r) || rigidLabelsVisible);
                    // BillboardRenderer supplies the instance centre in POSITION. MeshRenderer supplies actual vertices.
                    if (r is BillboardRenderer)
                        s_Block.SetFloat(s_SpeedTreeNativeBillboardVerticesId, 1.0f);
                    renderTarget.SetPropertyBlock(s_Block);
                    materialPropertyBlockWriteCount++;
                }
                if (canUseFarFieldCache)
                {
                    RadialFarFieldCache.MarkApplied(r);
                }
            }
            }

            // 元Material単位で共有しているランタイムインスタンスへ、Rendererの数によらず
            // カメラ1つにつき1回だけ書く（対象数ではなく distinct Material 数に比例させる）。
            WriteMaterialParametersForCachedInstances(in parameters, in identityParameters);

            // Terrain も同じ値を同じタイミングで配布します。GetSplatMaterialPropertyBlock は利用者が
            // 設定した値だけを返すため（Terrain自身の制御テクスチャ等は描画時に別途渡される）、
            // Renderer と同様に get → 追記 → set の read-modify-write で利用者の値を壊さないようにします。
            for (int i = s_TerrainTargets.Count - 1; i >= 0; i--)
            {
                Terrain t = s_TerrainTargets[i];
                if (t == null)
                {
                    s_TerrainTargets.RemoveAt(i);
                    continue;
                }

                bool terrainIdentity = s_IdentityWarpTerrains.Contains(t);
                using (OmniPerformanceMarkers.RadialPropertyBlock.Auto())
                {
                    t.GetSplatMaterialPropertyBlock(s_Block);
                    if (terrainIdentity)
                    {
                        WriteWarpParameters(s_Block, in identityParameters);
                    }
                    else
                    {
                        WriteWarpParameters(s_Block, in parameters);
                    }
                    // Terrain は地形そのもの（実体）なので剛体アンカーの対象外です。
                    // 恒等のTerrainは実Transformで描きます。
                    if (!terrainIdentity &&
                        hasCameraRelativeFrame &&
                        hasCacheCenter &&
                        Omni.Logical.RenderPose.TryResolve(
                            t.transform, out Omni.Logical.RenderPose terrainPose))
                    {
                        WriteCameraScopedRadialTransform(
                            s_Block, null, in logicalCacheCenter, in terrainPose, identity,
                            rigidAnchor: false);
                    }
                    else
                    {
                        ClearRadialTransformParameters(s_Block);
                    }
                    t.SetSplatMaterialPropertyBlock(s_Block);
                    materialPropertyBlockWriteCount++;
                }
                if (!terrainIdentity && !identity && hasCameraRelativeFrame &&
                    t.basemapDistance < float.MaxValue && IsRadialTerrainGraph(t.materialTemplate))
                {
                    // URP のグラフは、Base Map Distance より遠い区画を描くシェーダーを固定の名前で指します。
                    // それは写像しないため、このCameraの間は全区画を変換したグラフで描きます。
                    s_CameraTerrainBaseMaps.Add((t, t.basemapDistance));
                    t.basemapDistance = float.MaxValue;
                }
                if (!terrainIdentity && !identity && hasCameraRelativeFrame && !logicalContext.IsActive &&
                    CanUseNativeTerrainSurface(camera, t, in sharedPacket, nativeGraphTerrainCulling))
                {
                    if (RadialTerrainPatchRegistry.HideForCamera(t))
                    {
                        s_CameraHiddenTerrainPatches.Add(t);
                    }
                    continue;
                }


                bool authoredTerrainFoliage = t.drawTreesAndFoliage;
                bool hideNativeFoliage = !identity && !terrainIdentity && authoredTerrainFoliage;
                if (hideNativeFoliage)
                {
                    s_CameraTerrainFoliage.Add((t, true));
                    t.drawTreesAndFoliage = false;
                }

                void ReportMissingFoliage()
                {
                    if (hideNativeFoliage && t.terrainData != null &&
                        (t.terrainData.treeInstanceCount > 0 || t.terrainData.detailPrototypes.Length > 0))
                        WarnCompatibilityOnce(t, CompatibilityWarningKind.TerrainFoliageHidden);
                }

                // TerrainはURP native surfaceが頂点ワープを解釈できないため、RadialTransform契約を
                // 持つ生成materialだけを非保存MeshRenderer patch backendへ切り替えます。shaderまたは
                // mesh構築が失敗した場合はRegistryがNative surfaceを復元するので、ここで強制しません。
                bool terrainSupportsPatchBackend =
                    !terrainIdentity &&
                    t.materialTemplate != null &&
                    RadialMaterialContract.DeclaresRadialTransform(t.materialTemplate);
                if (!WarpEnabled || !terrainSupportsPatchBackend)
                {
                    // Warpの停止とTerrain側の理由は、どのCameraでも変わりません。patchを破棄します。
                    RadialTerrainPatchRegistry.Release(t);
                    ReportMissingFoliage();
                    continue;
                }

                if (identity || !hasCameraRelativeFrame)
                {
                    // このCameraだけが写像しない場合は、patchを壊しません。HideTerrainPatchesForCameraが
                    // このCameraの間だけ隠して元の地形を描き、描画の後で表示へ戻します。写像するCameraと
                    // 交互に描くたびに全patchを作り直さないためです。
                    ReportMissingFoliage();
                    continue;
                }

                if (!RadialTerrainPatchRegistry.TryActivate(
                        t,
                        out RadialTerrainPatchDiagnostics _))
                {
                    // Readyになる前はNative Terrainを描き続ける原子的なfail-open経路です。
                    ReportMissingFoliage();
                    continue;
                }

                s_TerrainPatchRenderers.Clear();
                if (!RadialTerrainPatchRegistry.TryGetAllPatchRenderers(
                        t,
                        s_TerrainPatchRenderers, out bool vegetationReady))
                {
                    RadialTerrainPatchRegistry.Release(t);
                    ReportMissingFoliage();
                    continue;
                }

                if (!vegetationReady) ReportMissingFoliage();
                RadialTerrainVegetationBackend.SetCameraVisibility(t, camera, authoredTerrainFoliage);

                bool hasTerrainSafety = TryGetTerrainSafety(
                    t,
                    out Omni.Logical.PhysicalSafetyResult terrainSafety);
                for (int patchIndex = 0; patchIndex < s_TerrainPatchRenderers.Count; patchIndex++)
                {
                    Renderer patchRenderer = s_TerrainPatchRenderers[patchIndex];
                    if (patchRenderer == null)
                    {
                        continue;
                    }

                    Transform terrainPatchPoseSource =
                        RadialTerrainVegetationBackend.TryGetPoseSource(patchRenderer, out Transform vegetationPoseSource)
                            ? vegetationPoseSource : t.transform;
                    Omni.Logical.PhysicalSafetyResult patchSafety = terrainSafety;
                    bool hasPatchSafety = hasTerrainSafety;
                    if (vegetationPoseSource != null &&
                        (RadialTerrainVegetationBackend.TryGetBillboardLocalBounds(patchRenderer, out Bounds vegetationBounds) ||
                         Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(patchRenderer, out vegetationBounds)) &&
                        Omni.Logical.RenderPose.TryResolve(terrainPatchPoseSource, out Omni.Logical.RenderPose vegetationPose))
                    {
                        patchSafety = Omni.Logical.PhysicalSafety.Evaluate(in vegetationPose, in vegetationBounds);
                        hasPatchSafety = true;
                    }
                    using (OmniPerformanceMarkers.RadialPropertyBlock.Auto())
                    {
                        patchRenderer.GetPropertyBlock(s_Block);
                        WriteWarpParameters(s_Block, in parameters);
                        if (hasCacheCenter &&
                            Omni.Logical.RenderPose.TryResolve(
                                terrainPatchPoseSource, out Omni.Logical.RenderPose patchPose))
                        {
                            WriteCameraScopedRadialTransform(
                                s_Block,
                                patchRenderer,
                                camera,
                                in logicalCacheCenter,
                                in patchPose,
                                identity,
                                rigidAnchor: false);
                        }
                        else
                        {
                            ClearRadialTransformParameters(s_Block);
                        }
                        if (patchRenderer is BillboardRenderer)
                            s_Block.SetFloat(s_SpeedTreeNativeBillboardVerticesId, 1.0f);
                        patchRenderer.SetPropertyBlock(s_Block);
                        materialPropertyBlockWriteCount++;
                    }
                    EnableObjectMotionVectors(patchRenderer);

                    if (useConservativeRadialBounds)
                    {
                        boundsBuildCount++;
                        ApplyConservativeRadialCullingBounds(
                            patchRenderer,
                            in patchSafety,
                            hasPatchSafety && hasCacheCenter,
                            in logicalCacheCenter,
                            hasMappedEyeDistance,
                            mappedEyeDistance,
                            physicalWarpCenter,
                            in cullingBoundsSettings,
                            includeUnwarpedVolume,
                            cameraBoundsRevision,
                            EntityId.ToULong(patchRenderer.GetEntityId()));
                    }

                    // Unityの行列がfloatで正しい範囲だけです。超える場合と仮想の視点では、精密な値を持つまとめたmeshで描きます。
                    if (sharedPacket.Enabled && !logicalContext.IsActive && useConservativeRadialBounds &&
                        hasTerrainSafety && terrainSafety.IsSafe &&
                        RadialTerrainVegetationBackend.HasDetailInstances(patchRenderer))
                    {
                        patchRenderer.GetPropertyBlock(s_Block);
                        WriteFastUnityTransformMode(s_Block, enabled: true);
                        RadialTerrainVegetationBackend.DrawDetailInstances(patchRenderer, camera, s_Block);
                    }
                }

                s_TerrainPatchRenderers.Clear();
            }

            // 影用の代理は親子の準備順に依存してずれるため、culling前に階層順で確定させます。
            Omni.Logical.RenderProxyRegistry.ReassertShadowPlaceholders();

            if(sharedPacket.Enabled){
                RadialLodGroupPresentation.Apply(camera);
            }

            if (useConservativeRadialBounds)
            {
                // 現view候補は次viewまで保持し、missingだけをここで元Boundsへ戻す。
                // A連続はTryApplyのbit一致skip、A→BはBのbegin内でA-onlyを復元する。
                RadialRendererBoundsRegistry.EndScope();
            }

            // 即時 Apply には描画終了通知がない。実際の描画スコープだけ Bounds を借りる。
            if (useOrderedCommandBuffer && canRetainConservativeBounds && !logicalContext.IsActive &&
                IsEyeAtWarpCenter(camera, in source) && OmniCameraRenderingPath.UsesForwardPerObjectLights(camera))
                RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
            PublishCameraWork(
                poseEvaluatedCount, materialPropertyBlockWriteCount, boundsBuildCount,
                preciseFallbackCount, sharedPacketWriteCount);
        }

        /// <summary>
        /// ordinary static BVHを使える自己中心viewかを判定します。旧forceRenderingOff shellの
        /// 権限とは独立しており、Play中Scene Viewでもeyeとwarp centerが一致すれば使用できます。
        /// </summary>
        /// <summary>
        /// Unity 標準カリングへ渡す Renderer Bounds に、非ワープ（物理）の範囲も和集合で含めるかを返します。
        /// Observer など要求したソースに加え、Forward（Forward+ ではない）の Camera では常に含めます。Forward の追加ライトは
        /// Unity が Bounds とライトの範囲の重なりで決める物体ごとの一覧で渡るため、ワープ後の Bounds だけだと物理位置のライトと
        /// 重ならず、一覧が空になって追加ライトが当たりません（RENDER-FWD-LIGHT-001）。
        /// Directional Lightのcascadeも物理位置のcaster Boundsで選別するため、影付きの太陽がある場合も含めます。
        /// </summary>
        internal static bool ResolveIncludeUnwarpedCullingVolume(bool requestedBySource, Camera camera) =>
            requestedBySource || OmniCameraRenderingPath.UsesForwardPerObjectLights(camera) ||
            HasShadowedAdditionalLight() || HasShadowedDirectionalLight();

        private static int s_AdditionalShadowLightFrame = -1;
        private static bool s_HasShadowedAdditionalLight;
        private static bool s_HasShadowedDirectionalLight;
        private static readonly System.Collections.Generic.List<Light> s_ShadowedAdditionalLights = new();
        private static readonly System.Collections.Generic.List<Light> s_PositionalLights = new();
        private static ReflectionProbe[] s_ReflectionProbes;
        private static readonly System.Collections.Generic.List<Camera> s_DepthSharingCameras = new();
        private static readonly Plane[] s_ReflectionProbeFrustum = new Plane[6];
        private static readonly Plane[] s_DecalProjectorFrustum = new Plane[6];

        /// <summary>
        /// URP の <c>DecalUpdateCullingGroupSystem</c> は物理座標の境界球をカメラの投影錐台でカリングします。
        /// 対数表示で Far を写像空間の Far へ短縮すると、物理距離が写像 Far より遠い有効な
        /// <see cref="DecalProjector"/> がカリングで消えるため、元の Far の範囲内で必要な距離まで引き上げます。
        /// 既に <paramref name="renderFar"/> の内側にある投影体だけでは値を変えません。
        /// </summary>
        internal static float ResolveDecalProjectorFar(
            Camera camera, float renderFar, IReadOnlyList<DecalProjector> projectors)
        {
            if (camera == null || projectors == null || projectors.Count == 0) return renderFar;

            GeometryUtility.CalculateFrustumPlanes(camera.cullingMatrix, s_DecalProjectorFrustum);
            Matrix4x4 view = camera.worldToCameraMatrix;
            Vector3 forward = new Vector3(-view.m20, -view.m21, -view.m22);
            Vector3 cameraPosition = camera.transform.position;
            float authoredFar = camera.farClipPlane;
            float originalRenderFar = renderFar;
            int cullingMask = camera.cullingMask;

            for (int i = 0; i < projectors.Count; i++)
            {
                DecalProjector projector = projectors[i];
                if (!projector || !projector.isActiveAndEnabled) continue;
                if ((cullingMask & (1 << projector.gameObject.layer)) == 0) continue;

                float drawDistance = projector.drawDistance;
                if (!(drawDistance > 0f) || !float.IsFinite(drawDistance)) continue;

                Transform t = projector.transform;
                Matrix4x4 localToWorld = projector.scaleMode == DecalScaleMode.InheritFromHierarchy
                    ? t.localToWorldMatrix
                    : Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                Matrix4x4 decalToWorld = localToWorld *
                    Matrix4x4.Translate(projector.pivot) * Matrix4x4.Scale(projector.size);
                Vector3 cornerMin = decalToWorld.MultiplyPoint3x4(new Vector3(-0.5f, -0.5f, -0.5f));
                Vector3 cornerMax = decalToWorld.MultiplyPoint3x4(new Vector3(0.5f, 0.5f, 0.5f));
                Vector3 center = (cornerMin + cornerMax) * 0.5f;
                float radius = (cornerMax - cornerMin).magnitude * 0.5f;
                if (!float.IsFinite(radius)) continue;

                if ((cameraPosition - center).magnitude > drawDistance + radius) continue;

                float centerDepth = Vector3.Dot(forward, center) - view.m23;
                float depth = centerDepth + radius;
                if (!float.IsFinite(depth) || depth <= originalRenderFar || depth <= renderFar ||
                    centerDepth - radius > authoredFar) continue;

                Bounds sphereBounds = new Bounds(center, Vector3.one * (radius * 2f));
                if (!GeometryUtility.TestPlanesAABB(s_DecalProjectorFrustum, sphereBounds)) continue;

                renderFar = Mathf.Min(authoredFar, depth * FarClipMarginFactor);
                if (renderFar >= authoredFar) break;
            }

            return renderFar;
        }

        internal static float ResolveReflectionProbeFar(
            Camera camera, float renderFar, IReadOnlyList<ReflectionProbe> probes)
        {
            if (probes.Count == 0) return renderFar;

            GeometryUtility.CalculateFrustumPlanes(camera.cullingMatrix, s_ReflectionProbeFrustum);
            Matrix4x4 view = camera.worldToCameraMatrix;
            Vector3 forward = new Vector3(-view.m20, -view.m21, -view.m22);
            Vector3 absoluteForward = new Vector3(Mathf.Abs(forward.x), Mathf.Abs(forward.y), Mathf.Abs(forward.z));
            float authoredFar = camera.farClipPlane;
            float originalRenderFar = renderFar;
            foreach (ReflectionProbe probe in probes)
            {
                if (!probe || !probe.isActiveAndEnabled) continue;

                Bounds bounds = probe.bounds;
                float centerDepth = Vector3.Dot(forward, bounds.center) - view.m23;
                float extentDepth = Vector3.Dot(absoluteForward, bounds.extents);
                float depth = centerDepth + extentDepth;
                if (!float.IsFinite(depth) || centerDepth - extentDepth <= originalRenderFar || depth <= renderFar ||
                    !GeometryUtility.TestPlanesAABB(s_ReflectionProbeFrustum, bounds)) continue;

                renderFar = Mathf.Min(authoredFar, depth * FarClipMarginFactor);
                if (renderFar >= authoredFar) break;
            }

            return renderFar;
        }

        /// <summary>
        /// 有効な Point／Spot Light の球の奥の端までの、Camera の向きの奥行き(Unity の座標。光は <see cref="RadialLightPresentation"/> が
        /// Camera の近くへ置いた後の位置)。Camera の Culling Mask と光の Culling Mask が重ならない光、Camera の後ろだけを照らす光は除きます。
        /// </summary>
        internal static bool TryGetPositionalLightFarRequirement(Camera camera,out float neededFar) =>
            TryGetPositionalLightFarRequirement(camera,PositionalLights(),out neededFar);

        /// <summary>
        /// 写像して描く Camera で、far を広げて照らせる光の奥行きの上限(m)。far は near との比の上限(<see cref="RadialProjectionContract"/>)と
        /// <see cref="MaxFarClipPlane"/> で縮められるので、これより遠くだけを照らす光は照らしません(診断 <c>OmniValidator</c> が使う)。
        /// </summary>
        internal static float MaxPositionalLightFar(Camera camera,RadialCamera driver)
        {
            if(camera==null) return 0f;
            float near=ResolvePerspectiveSafeRenderNear(camera,driver);
            float limit=near*RadialProjectionContract.MaxSafeLightFarNearRatio;
            return float.IsFinite(limit)&&limit>0f ? Mathf.Min(limit,MaxFarClipPlane) : camera.farClipPlane;
        }

        /// <summary><paramref name="lights"/> の Point／Spot について <see cref="TryGetPositionalLightFarRequirement(Camera,out float)"/> を求めます(試験用の入口)。</summary>
        internal static bool TryGetPositionalLightFarRequirement(
            Camera camera,System.Collections.Generic.IReadOnlyList<Light> lights,out float neededFar)
        {
            neededFar=0f;
            if(camera==null||lights==null) return false;
            Vector3 eye=camera.transform.position;
            Vector3 forward=camera.transform.forward;
            for(int i=0;i<lights.Count;i++)
            {
                Light light=lights[i];
                if(light==null||!light.isActiveAndEnabled||(light.type!=LightType.Point&&light.type!=LightType.Spot)||
                   (light.cullingMask&camera.cullingMask)==0) continue;
                float depth=Vector3.Dot(light.transform.position-eye,forward)+light.range;
                if(float.IsFinite(depth)&&depth>neededFar) neededFar=depth;
            }
            if(!(neededFar>0f)) return false;
            neededFar=Mathf.Min(neededFar*FarClipMarginFactor,MaxFarClipPlane);
            return true;
        }

        /// <summary>有効な Point／Spot Light の一覧（影の有無によらない）。影の判定と同じフレーム単位の走査を共用します。</summary>
        internal static System.Collections.Generic.IReadOnlyList<Light> PositionalLights()
        {
            HasShadowedAdditionalLight();
            return s_PositionalLights;
        }

        /// <summary>
        /// 影を落とすSpot／Point Lightの物理的な影響範囲を<paramref name="bounds"/>へ含めます。BRGのgroup-levelの
        /// Boundsがcamera近傍だけだと、光の錐台と交わらずcasterのLight viewが呼ばれません。
        /// </summary>
        internal static void EncapsulateShadowedAdditionalLights(ref Bounds bounds, Camera camera)
        {
            if (camera == null || !HasShadowedAdditionalLight()) return;
            for (int i = 0; i < s_ShadowedAdditionalLights.Count; i++)
            {
                Light light = s_ShadowedAdditionalLights[i];
                if (light == null || !RadialLightProxy.TryGetPhysicalPosition(light.transform, camera, out Vector3 position)) continue;
                float range = light.range;
                if (!float.IsFinite(range) || range <= 0.0f || range > 1.0e6f) continue;
                bounds.Encapsulate(new Bounds(position, Vector3.one * (range * 2.0f)));
            }
        }

        /// <summary>
        /// 影を落とすSpot／Point Lightがあるかを、フレームごとに一度だけ調べます。追加ライトの影は光の錐台で
        /// casterをカリングするため、Rendererのboundsがワープ後（camera近傍）だけだと実位置のcasterが落ちます
        /// （SHADOW-HUGE-001）。該当時は非ワープの実位置範囲もboundsへ含めます。
        /// </summary>
        internal static bool HasShadowedAdditionalLightForBounds() => HasShadowedAdditionalLight();

        /// <summary>フレーム単位の判定キャッシュを捨てます（同じフレーム内でLightを足し外しするテストの接合点）。</summary>
        internal static void InvalidateShadowedAdditionalLightCache()
        {
            s_AdditionalShadowLightFrame = -1;
            s_ShadowedAdditionalLights.Clear();
            s_PositionalLights.Clear();
        }

        private static bool HasShadowedDirectionalLight()
        {
            HasShadowedAdditionalLight();
            return s_HasShadowedDirectionalLight;
        }

        private static bool HasShadowedAdditionalLight()
        {
            int frame = Time.frameCount;
            if (s_AdditionalShadowLightFrame == frame) return s_HasShadowedAdditionalLight;
            s_AdditionalShadowLightFrame = frame;
            s_HasShadowedAdditionalLight = false;
            s_HasShadowedDirectionalLight = false;
            s_ShadowedAdditionalLights.Clear();
            s_PositionalLights.Clear();
            Light[] lights = UnityEngine.Object.FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if (light != null && light.enabled && (light.type == LightType.Spot || light.type == LightType.Point))
                {
                    s_PositionalLights.Add(light);
                }
                if (light != null && light.enabled && light.shadows != LightShadows.None &&
                    light.type == LightType.Directional)
                {
                    s_HasShadowedDirectionalLight = true;
                }
                if (light != null && light.enabled && light.shadows != LightShadows.None &&
                    (light.type == LightType.Spot || light.type == LightType.Point))
                {
                    s_HasShadowedAdditionalLight = true;
                    s_ShadowedAdditionalLights.Add(light);
                }
            }
            return s_HasShadowedAdditionalLight;
        }

        internal static bool IsRendererLayerVisibleToCamera(Camera camera, Renderer renderer)
        {
            if (camera == null || renderer == null)
                return false;

            int layer = renderer.gameObject.layer;
            return (uint)layer < 32u && (camera.cullingMask & (1 << layer)) != 0;
        }

        internal static bool ShouldUseIndexedStaticCulling(
            bool useConservativeRadialBounds,
            bool hasWarpCenter,
            in Omni.Logical.Position3 logicalWarpCenter,
            bool hasEye,
            in Omni.Logical.Position3 logicalEye)
        {
            return useConservativeRadialBounds &&
                hasWarpCenter &&
                hasEye &&
                logicalEye.Equals(logicalWarpCenter) &&
                Omni.Logical.OmniCullingDebug.UseCulling;
        }

        private static void ApplyMaterialCompatibility(
            bool identity,
            Camera camera,
            in Omni.Logical.SceneViewRenderContext logicalContext)
        {
            using var compatibilityScope = OmniPerformanceMarkers.RadialCompatibility.Auto();
            if (logicalContext.SuppressRadialComparisonTargets)
            {
                SuppressComparisonTargetsForCamera(camera);
            }

            if (identity)
            {
                if (Application.isPlaying)
                {
                    for (int i = 0; i < s_NonRadialTargets.Count; i++)
                    {
                        Renderer renderer = s_NonRadialTargets[i];
                        if (!IsRendererLayerVisibleToCamera(camera, renderer))
                            continue;

                        WarnCompatibilityOnce(
                            renderer, CompatibilityWarningKind.NonRadialRuntimeSnapshot);
                    }
                }

                // Unity標準表示は比較機能ではありません。Radial対応Renderer/Terrainも
                // identity写像で通常どおり描き、表示所有権を奪いません。比較表示の
                // 意図的な片側非表示は、上でSceneViewRenderContextが要求した場合だけ
                // begin/end camera renderingへ閉じた状態として適用します。

                return;
            }

            // 以前はScene Viewカメラだけここで早期returnし、Radial非対応マテリアルの
            // 非表示化・警告を素通ししていた。対数(Radial) Scene Viewで見えているのに
            // 実はワープしていない（マテリアルが未対応のまま）というユーザーから見て
            // 気付きようのない状態を生んでいたため、Game View/実行時カメラと同じ扱いへ揃える。
            // 「カリング全オフ」（OmniCullingDebug.DisableCulling）はHideLogicalRendererForCamera
            // 側で見ているので、Scene Viewでも従来通りいつでも強制全表示へ戻せる。

            // Radialタグだけを持ち、Logical Radial packetを受け取れない生成シェーダーは、ワープ自体は
            // できても新しいカメラ単位RadialTransformを解釈できません。Logical対象を
            // Transformスナップショット位置で誤表示しないよう、明示対応プロパティが無ければ
            // このカメラだけ非表示にします。
            for (int i = 0; i < s_RadialIncompatibleTargets.Count; i++)
            {
                Renderer renderer = s_RadialIncompatibleTargets[i];
                if (renderer == null)
                {
                    continue;
                }

                if (SupportsRadialMaterialNonAlloc(renderer))
                {
                    // incompatible→compatibleを旧分類のまま隠すとfalse negativeになるため、
                    // 現在frameは表示側へ倒し、次Cameraでdirty refreshします。
                    InvalidateTargetCache(
                        OmniRenderCacheDomain.RendererCompatibility,
                        OmniRenderCacheChangeReason.MaterialReferenceChanged,
                        requestRepaint: false);
                    continue;
                }

                HideRendererForCamera(
                    camera, renderer,
                    CompatibilityWarningKind.RadialTransformUnsupportedRendererHidden);
            }

            for (int i = 0; i < s_TerrainTargets.Count; i++)
            {
                Terrain terrain = s_TerrainTargets[i];
                if (terrain == null || terrain.materialTemplate == null ||
                    terrain.GetComponentInParent<Omni.Logical.Transform>(true) == null ||
                    RadialMaterialContract.DeclaresRadialTransform(terrain.materialTemplate))
                {
                    continue;
                }

                HideTerrainForCamera(
                    camera, terrain,
                    CompatibilityWarningKind.RadialTransformUnsupportedTerrainHidden);
            }

            // ここから下は「Radialシェーダーを一切使っていない」対象です。上の2ループは
            // s_Targets／s_TerrainTargetsを見ますが、RefreshTargetsはRadialシェーダーを使う
            // ものだけをそちらへ入れるため、URP/Litのような完全非対応マテリアルは
            // s_LogicalNonRadial*側にしか現れません。上のループだけでは1件も拾えず、
            // 「対数モードなのに素の位置で描かれ続ける」状態を検知できませんでした。
            for (int i = 0; i < s_NonRadialTargets.Count; i++)
            {
                HideRendererForCamera(
                    camera, s_NonRadialTargets[i],
                    CompatibilityWarningKind.NonRadialRendererHidden);
            }

            for (int i = 0; i < s_NonRadialTerrainTargets.Count; i++)
            {
                HideTerrainForCamera(
                    camera, s_NonRadialTerrainTargets[i],
                    CompatibilityWarningKind.NonRadialTerrainHidden);
            }
        }

        /// <summary>
        /// Radial=Wireframe/None の比較Scene Viewだけで、Legacy RendererとTerrainの実物を
        /// begin/end camera rendering間に限定して抑止します。BRG所有Rendererは永続抑止済みで、
        /// 実際のBRG draw commandはcamera packet slot側で止めます。
        /// </summary>
        private static void SuppressComparisonTargetsForCamera(Camera camera)
        {
            for (int index = 0; index < s_Targets.Count; index++)
            {
                Renderer renderer = s_Targets[index];
                if (!IsRendererLayerVisibleToCamera(camera, renderer) ||
                    renderer.forceRenderingOff ||
                    Omni.Logical.OmniCullingDebug.DisableCulling)
                {
                    continue;
                }

                renderer.forceRenderingOff = true;
                s_CameraHiddenRenderers.Add(renderer);
                Omni.Logical.OmniCullingDebug.NoteHidden(
                    renderer,
                    Omni.Logical.OmniHideLayer.MaterialCompatibility);
            }

            for (int index = 0; index < s_TerrainTargets.Count; index++)
            {
                Terrain terrain = s_TerrainTargets[index];
                if (!IsTerrainLayerVisibleToCamera(camera, terrain) ||
                    Omni.Logical.OmniCullingDebug.DisableCulling)
                {
                    continue;
                }

                s_CameraHiddenTerrains.Add(
                    (terrain, terrain.drawHeightmap, terrain.drawTreesAndFoliage));
                terrain.drawHeightmap = false;
                terrain.drawTreesAndFoliage = false;
            }
        }

        private static bool HideRendererForCamera(
            Camera camera, Renderer renderer, CompatibilityWarningKind warningKind)
        {
            if (!IsRendererLayerVisibleToCamera(camera, renderer) || renderer.forceRenderingOff ||
                Omni.Logical.OmniCullingDebug.DisableCulling)
            {
                return false;
            }

            renderer.forceRenderingOff = true;
            s_CameraHiddenRenderers.Add(renderer);
            Omni.Logical.OmniCullingDebug.NoteHidden(renderer, Omni.Logical.OmniHideLayer.MaterialCompatibility);
            WarnCompatibilityOnce(renderer, warningKind);
            return true;
        }

        /// <summary>
        /// 写像しないCameraでは、Radial用のTerrain patchを壊さずにこのCameraの間だけ隠し、元の地形を描きます。
        /// <see cref="RestoreCameraScopedVisibility"/>が描画の後で表示へ戻します。
        /// </summary>
        private static void HideTerrainPatchesForCamera()
        {
            for (int i = 0; i < s_TerrainTargets.Count; i++)
            {
                Terrain terrain = s_TerrainTargets[i];
                if (RadialTerrainPatchRegistry.HideForCamera(terrain))
                {
                    s_CameraHiddenTerrainPatches.Add(terrain);
                }
            }
        }

        private static bool HideTerrainForCamera(
            Camera camera, Terrain terrain, CompatibilityWarningKind warningKind)
        {
            if (!IsTerrainLayerVisibleToCamera(camera, terrain) || Omni.Logical.OmniCullingDebug.DisableCulling)
            {
                return false;
            }

            s_CameraHiddenTerrains.Add(
                (terrain, terrain.drawHeightmap, terrain.drawTreesAndFoliage));
            terrain.drawHeightmap = false;
            terrain.drawTreesAndFoliage = false;
            WarnCompatibilityOnce(terrain, warningKind);
            return true;
        }

        private static bool IsTerrainLayerVisibleToCamera(Camera camera, Terrain terrain)
        {
            if (camera == null || terrain == null)
                return false;

            int layer = terrain.gameObject.layer;
            return (uint)layer < 32u && (camera.cullingMask & (1 << layer)) != 0;
        }

        private static bool RequiresDedicatedWorldSpaceConversion(Renderer renderer)
        {
            if (renderer is LineRenderer line && line.useWorldSpace)
            {
                return true;
            }

            if (renderer is TrailRenderer)
            {
                return true;
            }

            if (renderer is ParticleSystemRenderer particleRenderer &&
                particleRenderer.TryGetComponent(out ParticleSystem particleSystem))
            {
                ParticleSystem.MainModule main = particleSystem.main;
                return main.simulationSpace != ParticleSystemSimulationSpace.Local;
            }

            return false;
        }

        private enum CompatibilityWarningKind
        {
            TerrainFoliageHidden,
            NonRadialRuntimeSnapshot,
            RadialTransformUnsupportedRendererHidden,
            RadialTransformUnsupportedTerrainHidden,
            NonRadialRendererHidden,
            NonRadialTerrainHidden,
        }

        private static void WarnCompatibilityOnce(
            UnityEngine.Object context, CompatibilityWarningKind warningKind)
        {
            // 個体は診断用に記録しますが、Console出力は種類ごとの最初の1件だけにします。
            // Asset ImportやRadial生成の途中ではMaterial/Shader参照が一時的にnullまたは
            // 未対応へ見えることがあります。この時点でonce-only状態を消費すると、生成完了後の
            // 再評価を妨げるため、記録する前に延期します。描画のfail-safe非表示は維持します。
            if (RadialMaterialPreparationState.IsPending)
            {
                return;
            }

            // 大規模Sceneで対象ごとにstack traceを作ると初回Repaintが分単位で停止するためです。
            if (context == null)
            {
                return;
            }

            s_CompatibilityWarnings.Add(context.GetEntityId());
            if (!s_CompatibilityWarningKinds.Add(warningKind))
            {
                return;
            }

            string message = BuildCompatibilityWarningMessage(context, warningKind);
            using (OmniPerformanceMarkers.RadialCompatibilityWarning.Auto())
            {
                s_CompatibilityWarningCallbackCount++;
                OmniPerformanceMarkers.NoteRadialCompatibilityWarningCallback();
                Debug.LogFormat(LogType.Warning,LogOption.NoStacktrace,context,"{0}",message);
            }
        }

        /// <summary>非Radial Rendererの一度限り診断をテストから発行します。</summary>
        internal static void WarnNonRadialRendererCompatibilityForTests(
            Renderer renderer)
        {
            WarnCompatibilityOnce(
                renderer,
                CompatibilityWarningKind.NonRadialRendererHidden);
        }

        private static string BuildCompatibilityWarningMessage(
            UnityEngine.Object context, CompatibilityWarningKind warningKind)
        {
            string objectName = context.name;
            return warningKind switch
            {
                CompatibilityWarningKind.TerrainFoliageHidden => OmniL10n.Tr(
                    "[Omni] '{0}'s Terrain surface renders in Radial mode, but tree/detail lacks " +
                    "dedicated transform support, so they are hidden on this camera.", objectName),
                CompatibilityWarningKind.NonRadialRuntimeSnapshot => OmniL10n.Tr(
                    "[Omni] '{0}' is under a LogicalTransform but uses a non-Radial material. " +
                    "The standard Camera shows the Transform snapshot from when Play started, " +
                    "and does not follow Logical movement at runtime.", objectName),
                CompatibilityWarningKind.RadialTransformUnsupportedRendererHidden => OmniL10n.Tr(
                    "[Omni] '{0}' is under a LogicalTransform, but its material does not support " +
                    "RadialTransform, so it is hidden on the Radial camera. Change it to a shader that " +
                    "supports _RadialGlobal_UseRadialTransform.", objectName),
                CompatibilityWarningKind.RadialTransformUnsupportedTerrainHidden => OmniL10n.Tr(
                    "[Omni] '{0}' is under a LogicalTransform, but its Terrain material does not " +
                    "support RadialTransform, so it is hidden on the Radial camera.", objectName),
                CompatibilityWarningKind.NonRadialRendererHidden => OmniL10n.Tr(
                    "[Omni] '{0}' is under a LogicalTransform, but its material does not support " +
                    "Radial, so it is hidden on the Radial camera. Generate and apply one via Omni " +
                    "Manager's \"Materials\"/\"Shaders\" tabs.", objectName),
                CompatibilityWarningKind.NonRadialTerrainHidden => OmniL10n.Tr(
                    "[Omni] '{0}' is under a LogicalTransform, but its Terrain material does not " +
                    "support Radial, so it is hidden on the Radial camera.", objectName),
                _ => string.Empty,
            };
        }
        /// <summary>
        /// 1 フレーム・1 カメラ分のワープ設定です。Renderer 用ループと Terrain 用ループが
        /// まったく同じ値を書くことを型で保証するために切り出しています。
        /// </summary>
        /// <summary>
        /// 1フレーム・1カメラのcamera-relative Radial frameです。位置はLogical差分を
        /// 仮数・指数へ符号化したEyeRelativeだけで、絶対float座標は持ちません。
        /// </summary>
        internal struct WarpParameters
        {
            /// <summary><see cref="SmoothLogModeValue"/>（写像する）か <see cref="IdentityModeValue"/>（写像しない）。</summary>
            public float Mode;
            /// <summary>View Scale の 2 を底とする対数です。</summary>
            public float Log2ViewScale;
            public Vector4 AuthoredClipRange;
            public float LogicalNearClip;
            public float LogicalFarClip;
            public Vector4 EyeRelative;
            public float EyeRelativeExponent;
            public Vector4 ViewRow0;
            public Vector4 ViewRow1;
            public Vector4 ViewRow2;
        }
        /// <summary>
        /// Renderer の sharedMaterials 中の Radial マテリアルを、元Materialごとに共有する
        /// ランタイムインスタンスへ差し替えます（初回のみ。以降は早期returnで素通り）。
        /// 値の書き込みは行いません（<see cref="WriteMaterialParametersForCachedInstances"/> が担当）。
        /// </summary>
        private static void EnsureRuntimeMaterialInstances(Renderer renderer)
        {
            // ── エディットモードでは差し替えない ──
            //
            // この差し替えは「一部の URP バリアントが MPB を尊重しない」場合の保険ですが、
            // その用途は既に二重化されています。WriteWarpParameters が同じ値を
            // Shader.SetGlobal* にも書いており、手書き経路（RadialInject.hlsl の plain global）は
            // そちらを読みます。ShaderGraph 経路（UnityPerMaterial）は MPB が正規の経路で、
            // MPB を持つ Renderer は SRP Batcher から外れるだけで値は正しく効きます。
            //
            // 一方で、SceneView は常時再描画されるため、この差し替えと復元は
            // エディタで毎フレーム走ります。上の EnsureSubscribed のコメントにあるとおり
            // これが本コードベース最大のマテリアル参照破壊リスクなので、
            // 得るものが無いエディットモードでは走らせません。
            if (!Application.isPlaying)
                return;

            if (renderer == null || OmniNearPatchSystem.IsPatchRenderer(renderer) ||
                s_RuntimeOriginalMaterials.ContainsKey(renderer))
                return;

            Material[] originals = renderer.sharedMaterials;
            if (originals == null || originals.Length == 0)
                return;

            Material[] runtime = (Material[])originals.Clone();
            bool changed = false;
            for (int i = 0; i < originals.Length; i++)
            {
                Material original = originals[i];
                if (original == null || !IsRadialMaterial(original) || !RadialMaterialContract.DeclaresRadialTransform(original))
                    continue;

                runtime[i] = (s_IdentityWarp.Contains(renderer)
                    ? s_RuntimeIdentityMaterialInstances
                    : s_RuntimeMaterialInstances).GetOrCreate(original);
                changed = true;
            }

            if (!changed)
                return;

            s_RuntimeOriginalMaterials[renderer] = originals;
            renderer.sharedMaterials = runtime;
        }

        /// <summary>
        /// Play中に元Materialへ書かれた値を、ランタイムインスタンスへ写します。無ければ何もしません。
        /// </summary>
        internal static void SyncRuntimeMaterialInstances()
        {
            s_RuntimeMaterialInstances.Sync();
            s_RuntimeIdentityMaterialInstances.Sync();
        }

        /// <summary>ランタイムインスタンスの元Materialを返します。それ以外のMaterialは、そのまま返します。</summary>
        internal static Material GetRuntimeMaterialSource(Material material)
        {
            return s_RuntimeMaterialInstances.TryGetSource(material, out Material source) ||
                s_RuntimeIdentityMaterialInstances.TryGetSource(material, out source)
                    ? source
                    : material;
        }

        /// <summary>
        /// Play中に共有runtime Materialへ差し替えたRendererについて、
        /// 指定slotのAuthoring正本Materialを返します。参照の書き換えは行いません。
        /// </summary>
        public static bool TryGetRuntimeOriginalMaterial(
            Renderer renderer,
            int materialIndex,
            out Material original)
        {
            original = null;
            if (renderer == null || materialIndex < 0 ||
                !s_RuntimeOriginalMaterials.TryGetValue(
                    renderer, out Material[] originals) ||
                originals == null || materialIndex >= originals.Length)
                return false;
            original = originals[materialIndex];
            return original != null;
        }

        /// <summary>
        /// キャッシュ済みの全ランタイムインスタンスへ、カメラ1つにつき1回だけパラメータを書きます。
        /// </summary>
        private static void WriteMaterialParametersForCachedInstances(
            in WarpParameters parameters, in WarpParameters identityParameters)
        {
            WriteMaterialParametersForCachedInstances(s_RuntimeMaterialInstances, in parameters);
            WriteMaterialParametersForCachedInstances(
                s_RuntimeIdentityMaterialInstances, in identityParameters);
            // Near Patch のスロットは既にパッチが単独所有する描画用複製。
            if (Application.isPlaying && OmniNearPatchSystem.Count != 0)
            {
                foreach (Renderer renderer in OmniNearPatchSystem.Renderers)
                {
                    renderer.GetSharedMaterials(s_SharedMaterialScratch);
                    WarpParameters current = s_IdentityWarp.Contains(renderer) ? identityParameters : parameters;
                    foreach (Material material in s_SharedMaterialScratch)
                        WriteRuntimeMaterialParameters(material, in current);
                }
                s_SharedMaterialScratch.Clear();
            }
        }

        private static void WriteMaterialParametersForCachedInstances(
            RadialRuntimeMaterialCopies copies, in WarpParameters parameters)
        {
            for (int i = 0; i < copies.Count; i++)
                WriteRuntimeMaterialParameters(copies[i], in parameters);
        }

        private static void WriteRuntimeMaterialParameters(Material instance, in WarpParameters parameters)
        {
            if (instance == null || !RadialMaterialContract.DeclaresRadialTransform(instance))
                return;
            instance.SetFloat(s_ModeId, parameters.Mode);
            instance.SetFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
            instance.SetVector(s_EyeRelativeId, parameters.EyeRelative);
            instance.SetFloat(s_EyeRelativeExponentId, parameters.EyeRelativeExponent);
            instance.SetVector(s_ViewRow0Id, parameters.ViewRow0);
            instance.SetVector(s_ViewRow1Id, parameters.ViewRow1);
            instance.SetVector(s_ViewRow2Id, parameters.ViewRow2);
        }

        private static void RestoreRuntimeMaterialInstances()
        {
            foreach (KeyValuePair<Renderer, Material[]> pair in s_RuntimeOriginalMaterials)
            {
                if (pair.Key != null)
                    pair.Key.sharedMaterials = pair.Value;
            }

            s_RuntimeMaterialInstances.DestroyAll();
            s_RuntimeIdentityMaterialInstances.DestroyAll();
            s_RuntimeOriginalMaterials.Clear();
        }

        private static void OnEndCameraRendering(
            ScriptableRenderContext context, Camera camera)
        {
            RadialVfxAnchorTable.RestoreCameraTags(camera);
            RadialLodGroupPresentation.RestoreAll();
            OmniDecalEntityGuard.EndCamera(camera);
            using var cleanupScope = OmniPerformanceMarkers.RadialCameraCleanup.Auto();
            Omni.Logical.FiniteSkinnedPresentation.RestoreDefaultSuppression();
            RadialRendererBoundsRegistry.RestoreForwardPhysicalBounds();
            RadialIndexedRendererCulling.EndCamera(camera);
            // 透明/Local ParticleのBoundsはsorting中心もCamera固有で、Particleの自動Boundsを
            // 描画間に止めてはいけないため、通常の差分scopeと違って毎Camera終了時に戻します。
            RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds();
            // Bounds差分scopeはbegin callback内の適用完了直後に確定済みです。
            // ここでは現view候補を復元せず、次viewのbit一致skipへ保持します。
            RestoreCameraScopedVisibility();
            RadialCullingSystem.ClearAll();
            RestoreSafeSortMode(camera);

            // Omniが描画中だけ所有したprojection/culling状態を追跡集合から復元します。
            // 外部systemが設定した未追跡cullingMatrixはそのsystemの正本なので、Camera終了を
            // 観測しただけのOmniがResetしてはいけません。RestoreCullingMatrixは追跡なしならno-opです。
            try
            {
                EffectiveProjectionSink?.Invoke(
                    camera, camera.projectionMatrix,
                    camera.nearClipPlane, camera.farClipPlane);
            }
            catch (Exception exception)
            {
                // Editor補助描画の受信失敗でCamera復元を妨げてはいけません。
                Debug.LogException(exception);
            }
            RadialCameraProjectionOverrides.Restore(camera);
            RestoreCullingMatrix(camera);

            RadialLightPresentation.RestoreOutsideContext();
            RadialCameraPhysicalOrigin.RestoreOutsideContext();

            if (!Application.isPlaying)
                RestoreRuntimeMaterialInstances();
        }

        private static void RestoreCameraScopedVisibility()
        {
            for (int i = 0; i < s_CameraHiddenRenderers.Count; i++)
            {
                Renderer renderer = s_CameraHiddenRenderers[i];
                if (renderer != null)
                {
                    if(!Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(renderer))
                    {
                        if(renderer.forceRenderingOff)
                        {
                            RadialRendererSuppressionRegistry.RestoreTransient(renderer, false);
                        }
                    }
                }
            }

            s_CameraHiddenRenderers.Clear();
            for (int i = 0; i < s_CameraHiddenTerrains.Count; i++)
            {
                var state = s_CameraHiddenTerrains[i];
                if (state.Terrain != null)
                {
                    state.Terrain.drawHeightmap = state.Heightmap;
                    state.Terrain.drawTreesAndFoliage = state.Foliage;
                }
            }

            s_CameraHiddenTerrains.Clear();
            // 上で戻したdrawHeightmapは元の地形の表示です。patchを表示へ戻し、元の地形を再び止めます。
            for (int i = 0; i < s_CameraHiddenTerrainPatches.Count; i++)
            {
                RadialTerrainPatchRegistry.ShowAfterCamera(s_CameraHiddenTerrainPatches[i]);
            }

            s_CameraHiddenTerrainPatches.Clear();
            for (int i = 0; i < s_CameraTerrainFoliage.Count; i++)
            {
                var state = s_CameraTerrainFoliage[i];
                if (state.Terrain != null)
                {
                    state.Terrain.drawTreesAndFoliage = state.Foliage;
                }
            }

            s_CameraTerrainFoliage.Clear();

            foreach (var (terrain, distance) in s_CameraTerrainBaseMaps)
            {
                if (terrain != null) terrain.basemapDistance = distance;
            }

            s_CameraTerrainBaseMaps.Clear();
        }

        internal static void TrackCameraHiddenRendererForTests(Renderer renderer)
        {
            if (renderer != null) s_CameraHiddenRenderers.Add(renderer);
        }

        /// <summary>
        /// BRGが恒久所有権を得る瞬間にCamera互換性の一時抑止と重なった場合、現在のtrueを
        /// Authoring正本として取り込ませません。Camera一時抑止はfalseからtrueへ変更した対象だけを
        /// 追跡するため、追跡中の下層値は必ずfalseです。
        /// </summary>
        internal static bool ResolveCameraScopedBaseForceRenderingOff(
            Renderer renderer,
            bool fallback)
        {
            return renderer != null && s_CameraHiddenRenderers.Contains(renderer)
                ? false
                : fallback;
        }

        internal static void RestoreCameraScopedVisibilityForTests() =>
            RestoreCameraScopedVisibility();

        /// <summary>
        /// 巨大な論理Renderer用に、Unityネイティブのソート距離が有限となる代理Boundsを作ります。
        /// 通常のfloat安全域に収まるRendererではfalseを返し、標準Boundsを維持します。
        /// </summary>
        internal static bool TryBuildSafeSortBounds(
            Camera camera,in Omni.Rendering.Radial.DrawTransform radialTransform,in Bounds localBounds,out Bounds safeBounds)
        {
            safeBounds=default;
            if (camera==null||!IsFinite(camera.transform.position)||
                !IsFinite(localBounds.center)||!IsFinite(localBounds.extents))
            {
                return false;
            }

            Vector3 relative=radialTransform.RelativePositionMantissa;
            Vector4 row0=radialTransform.BasisRow0;
            Vector4 row1=radialTransform.BasisRow1;
            Vector4 row2=radialTransform.BasisRow2;
            Vector3 center=localBounds.center;
            Vector3 extents=localBounds.extents;

            float relativeMaximum=Mathf.Max(
                Mathf.Abs(relative.x),
                Mathf.Max(Mathf.Abs(relative.y),Mathf.Abs(relative.z)));
            float basisMaximum=Mathf.Max(
                AxisBound(row0,center,extents),
                Mathf.Max(
                    AxisBound(row1,center,extents),
                    AxisBound(row2,center,extents)));
            if (!TryGetLog2Sum(
                    relativeMaximum,
                    radialTransform.RelativePositionExponent,
                    basisMaximum,
                    radialTransform.BasisExponent,
                    out float maximumLog2) ||
                maximumLog2<=MaxSafeSortComponentLog2)
            {
                return false;
            }

            Vector3 safeCenter=Vector3.zero;

            safeBounds=new Bounds(
                safeCenter,Vector3.one*(MaxFarClipPlane*2.0f));
            return IsFinite(safeBounds.center)&&IsFinite(safeBounds.extents)&&
                float.IsFinite(safeBounds.extents.sqrMagnitude);
        }

        private static float AxisBound(
            Vector4 row,Vector3 center,Vector3 extents)
        {
            float transformedCenter=
                row.x*center.x+row.y*center.y+row.z*center.z;
            return Mathf.Abs(transformedCenter)+
                Mathf.Abs(row.x)*extents.x+
                Mathf.Abs(row.y)*extents.y+
                Mathf.Abs(row.z)*extents.z;
        }

        private static bool TryGetLog2Sum(
            float leftMantissa,
            float leftExponent,
            float rightMantissa,
            float rightExponent,
            out float sumLog2)
        {
            sumLog2=0.0f;
            if (!float.IsFinite(leftMantissa)||leftMantissa<0.0f||
                !float.IsFinite(leftExponent)||
                !float.IsFinite(rightMantissa)||rightMantissa<0.0f||
                !float.IsFinite(rightExponent))
            {
                return false;
            }

            float leftLog2=leftMantissa>0.0f
                ? Mathf.Log(leftMantissa,2.0f)+leftExponent
                : float.NegativeInfinity;
            float rightLog2=rightMantissa>0.0f
                ? Mathf.Log(rightMantissa,2.0f)+rightExponent
                : float.NegativeInfinity;
            if (float.IsNegativeInfinity(leftLog2))
            {
                sumLog2=rightLog2;
                return !float.IsNaN(sumLog2);
            }
            if (float.IsNegativeInfinity(rightLog2))
            {
                sumLog2=leftLog2;
                return !float.IsNaN(sumLog2);
            }

            float maximum=Mathf.Max(leftLog2,rightLog2);
            float minimum=Mathf.Min(leftLog2,rightLog2);
            sumLog2=maximum+
                Mathf.Log(1.0f+Mathf.Pow(2.0f,minimum-maximum),2.0f);
            return float.IsFinite(sumLog2);
        }

        /// <summary>
        /// GPU の Radial 頂点変形後を包む有限Boundsを一時適用します。
        /// Camera.cullingMatrixを拡張せず、Unity標準カリングへ候補を渡す唯一の通常経路です。
        /// </summary>
        private static void ApplyConservativeRadialCullingBounds(
            Renderer renderTarget,
            in Omni.Logical.PhysicalSafetyResult safetyResult,
            bool hasWarpCenter,
            in Omni.Logical.Position3 logicalWarpCenter,
            bool hasMappedEyeDistance,
            float mappedEyeDistance,
            Vector3 physicalWarpCenter,
            in RadialSettings settings,
            bool includeUnwarpedCullingVolume,
            ulong cameraRevision,
            ulong contentRevision)
        {
            if (renderTarget == null)
            {
                return;
            }

            using var boundsBuildScope = OmniPerformanceMarkers.RadialBoundsBuild.Auto();
            RadialCullingBoundsResult result;
            if (!Omni.Logical.OmniCullingDebug.UseCulling)
            {
                result = RadialCullingBoundsBuilder.CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.CullingDisabled,
                    cameraRevision,
                    contentRevision);
            }
            else if (!hasWarpCenter)
            {
                result = RadialCullingBoundsBuilder.CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.InvalidBounds,
                    cameraRevision,
                    contentRevision);
            }
            else if (!hasMappedEyeDistance)
            {
                result = RadialCullingBoundsBuilder.CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.EyeDistanceUnavailable,
                    cameraRevision,
                    contentRevision);
            }
            else
            {
                RadialCullingBoundsBuilder.TryBuildWithMappedEyeDistance(
                    in safetyResult.Bounds,
                    in logicalWarpCenter,
                    mappedEyeDistance,
                    physicalWarpCenter,
                    in settings,
                    includeUnwarpedCullingVolume,
                    cameraRevision,
                    contentRevision,
                    out result);
            }

            using (OmniPerformanceMarkers.RadialBoundsApply.Auto())
            {
                if (result.IsVisibleCandidate)
                {
                    if (!RadialRendererBoundsRegistry.TryApply(renderTarget, in result.WorldBounds))
                    {
                        // 極小TransformではUnityの逆変換から有効なlocalBoundsを作れない場合があります。
                        // 失敗を無視して元のnm Boundsへ戻すと、拡大前のCPUカリングで面が消えます。
                        // 既存のCamera単位world Bounds所有権で、要求した描画範囲を直接保証します。
                        RadialRendererBoundsRegistry.TryApplyTransientWorld(renderTarget, in result.WorldBounds);
                    }
                }
                else
                {
                    RadialRendererBoundsRegistry.Restore(renderTarget);
                }
            }
        }
        private static void RestoreCameraScopedBounds()
        {
            RadialIndexedRendererCulling.AbortActiveCamera();
            RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds();
            RadialRendererBoundsRegistry.AbortScope();
        }

        /// <summary>
        /// Radial描画ではワープ前の巨大Transform距離によるソートを避けます。
        /// 不透明は距離順を使わず、透明は距離二乗ではなく前方軸への射影を使います。
        /// </summary>
        internal static void ApplySafeSortMode(Camera camera)
        {
            if (camera==null||s_CameraSortStates.ContainsKey(camera))
            {
                return;
            }

            s_CameraSortStates.Add(camera,new CameraSortState(camera));
            camera.opaqueSortMode=OpaqueSortMode.NoDistanceSort;
            camera.transparencySortMode=TransparencySortMode.CustomAxis;
            camera.transparencySortAxis=camera.transform.forward;
        }

        /// <summary>描画前に退避したカメラの標準ソート設定を復元します。</summary>
        internal static void RestoreSafeSortMode(Camera camera)
        {
            if (camera==null||!s_CameraSortStates.Remove(camera,out CameraSortState state))
            {
                return;
            }

            camera.opaqueSortMode=state.OpaqueSortMode;
            camera.transparencySortMode=state.TransparencySortMode;
            camera.transparencySortAxis=state.TransparencySortAxis;
        }

        private static void RestoreAllCameraSortModes()
        {
            if (s_CameraSortStates.Count==0)
            {
                return;
            }

            var cameras=new List<Camera>(s_CameraSortStates.Keys);
            for (int i=0;i<cameras.Count;i++)
            {
                RestoreSafeSortMode(cameras[i]);
            }
        }

        /// <summary>
        /// 確定済みのカメラ別Radial状態をBRG向け不変Snapshotとして公開します。
        /// Shader.SetGlobal*は既存Renderer互換の出力に留め、BRGの正本には使いません。
        /// SaturnシーンのMesoリングBRGが<see cref="RadialViewRegistry"/>から参照します。
        /// </summary>
        private static void PublishRadialViewSnapshot(
            Camera camera,in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,bool identity,
            bool hasCameraRelativeFrame,in WarpParameters parameters){
            if(camera==null){
                return;
            }

            // 実BRG Camera callbackのviewIDは対象Camera componentのEntityIdと一致します。
            // SceneView/Game/Previewが同じframeで混在するため、最後のviewではなく
            // CameraごとのIDでSnapshotを分離します。
            EntityId viewId=camera.GetEntityId();
            if(viewId==EntityId.None){
                return;
            }

            Omni.Logical.Position3 warpCenter=Omni.Logical.Position3.Zero;
            bool hasWarpCenter=TryResolveWarpCenter(
                camera,in source,in logicalContext,out warpCenter);
            Omni.Logical.Position3 logicalEye=Omni.Logical.Position3.Zero;
            bool hasEye=TryResolveEyePosition(
                camera,in logicalContext,out logicalEye);
            Omni.Rendering.Radial.Frustum logicalFrustum;
            bool hasFrustum=false;
            if(hasEye){
                hasFrustum=Omni.Rendering.Radial.Frustum.TryCreate(
                    camera,in logicalEye,out logicalFrustum);
            }else{
                logicalFrustum=Omni.Rendering.Radial.Frustum.CreateFailOpen(in logicalEye);
            }

            RadialCamera driver=null;
            RadialSettings settings=RadialSettings.Default;
            Omni.Logical.Scalar logicalNear=RadialCamera.DefaultNearClip;
            Omni.Logical.Scalar logicalFar=RadialCamera.DefaultFarClip;
            if(source.HasDriver){
                driver=source.Driver;
                settings=RadialSettings.FromDriver(driver);
                logicalNear=driver.EffectiveNearClip;
                logicalFar=driver.EffectiveFarClip;
            }
            logicalNear=Omni.Logical.NearClipMath.ConservativeCullingNear(logicalNear);

            var gpuFrame=new Omni.Rendering.Radial.GpuFrame(
                parameters.Mode,parameters.Log2ViewScale,parameters.EyeRelative,
                parameters.EyeRelativeExponent,parameters.ViewRow0,
                parameters.ViewRow1,parameters.ViewRow2);
            bool isFailOpen=!hasCameraRelativeFrame||!hasWarpCenter||!hasEye||
                !hasFrustum||!gpuFrame.IsUsable||
                !float.IsFinite(camera.nearClipPlane)||camera.nearClipPlane<=0.0f||
                !float.IsFinite(camera.farClipPlane)||camera.farClipPlane<=0.0f;
            bool isRadialActive=!identity&&driver!=null&&hasCameraRelativeFrame;
            bool isEyeAtWarpCenter=IsEyeAtWarpCenter(camera,in source);
            var snapshot=new Omni.Rendering.Radial.ViewSnapshot(
                camera.GetEntityId(),viewId,ResolveRadialViewKind(camera),
                in warpCenter,in logicalFrustum,in logicalNear,in logicalFar,
                camera.nearClipPlane,camera.farClipPlane,in settings,in gpuFrame,
                isRadialActive,isEyeAtWarpCenter,isFailOpen);
            RadialViewRegistry.Publish(
                camera,viewId,in snapshot,out Omni.Rendering.Radial.ViewSnapshot _);
        }

        /// <summary>
        /// Unity CameraTypeをRadial公開契約のビュー種別へ正規化します。
        /// Saturn v1のBRGは<see cref="Omni.Rendering.Radial.ViewKind.Camera"/>だけを正確カリングの対象にします。
        /// </summary>
        private static Omni.Rendering.Radial.ViewKind ResolveRadialViewKind(Camera camera){
            if(camera==null){
                return Omni.Rendering.Radial.ViewKind.Other;
            }

            if(camera.cameraType==CameraType.Game){
                return Omni.Rendering.Radial.ViewKind.Camera;
            }

            if(camera.cameraType==CameraType.SceneView){
                return Omni.Rendering.Radial.ViewKind.SceneView;
            }

            if(camera.cameraType==CameraType.Preview){
                return Omni.Rendering.Radial.ViewKind.Preview;
            }

            if(camera.cameraType==CameraType.Reflection){
                return Omni.Rendering.Radial.ViewKind.Reflection;
            }

            return Omni.Rendering.Radial.ViewKind.Other;
        }

        /// <summary>
        /// ワープを行わないときに配布するcamera-relative frameを組み立てます。
        /// 恒等時もview rotationを明示して、絶対camera位置を頂点シェーダーへ渡しません。
        /// </summary>
        private static WarpParameters CreateIdentityParameters(Camera camera)
        {
            CreateViewRotationRows(
                camera, out Vector4 viewRow0, out Vector4 viewRow1, out Vector4 viewRow2);
            return new WarpParameters
            {
                Mode = IdentityModeValue,
                Log2ViewScale = 0f,
                EyeRelative = Vector4.zero,
                EyeRelativeExponent = 0f,
                ViewRow0 = viewRow0,
                ViewRow1 = viewRow1,
                ViewRow2 = viewRow2,
            };
        }

        /// <summary>
        /// 指定カメラのLogical中心・目の差分と、平行移動を持たないworld-to-view回転を
        /// GPU用frameへ書き出します。Observerのeye差分に加え、自己中心Orbitは写像前表示残差を持ちます。
        /// </summary>
        internal static bool TryCreateCameraRelativeWarpParameters(
            Camera camera,
            in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,
            bool identity,
            out WarpParameters parameters)
        {
            parameters = CreateIdentityParameters(camera);
            if (camera == null)
            {
                return false;
            }

            if (!identity && source.HasDriver)
            {
                RadialCamera driver = source.Driver;
                parameters.AuthoredClipRange = RadialCameraProjectionOverrides.GetAuthoredClipRange(camera);
                parameters.Mode = SmoothLogModeValue;
                parameters.Log2ViewScale = Mathf.Clamp(
                    driver.EffectiveLog2ViewScale, -1.0e6f, 1.0e6f);
                if (driver.EffectiveNearClip.TryToFloat(out float logicalNear) &&
                    float.IsFinite(logicalNear) && logicalNear > 0f)
                {
                    parameters.LogicalNearClip = logicalNear;
                }
                if (driver.EffectiveFarClip.TryToFloat(out float logicalFar) &&
                    float.IsFinite(logicalFar) && logicalFar > 0f)
                {
                    parameters.LogicalFarClip = logicalFar;
                }
            }

            if (!TryResolveWarpCenter(
                    camera, in source, in logicalContext, out Omni.Logical.Position3 center))
            {
                return false;
            }

            // Ownerと自己中心Scene Viewは、物理Transformの参照同一性ではなく意味として
            // 目=中心です。巨大な絶対float座標を一切復元せず、ゼロをそのまま送ります。
            if (IsEyeAtWarpCenter(camera, in source))
            {
                // 自己中心Orbitの表示残差は写像前に差し引く。wは既存packetの未使用成分です。
                if (source.IsSelfCentered && !identity && !camera.orthographic &&
                    logicalContext.IsActive && !logicalContext.IsComparisonMode &&
                    math.any(logicalContext.EyePresentationResidual != double3.zero))
                {
                    if (!logicalContext.TryEncodeEyePresentationResidual(out float3 residual, out float exponent))
                        return false;
                    parameters.EyeRelative = new Vector4(residual.x, residual.y, residual.z, 1f);
                    parameters.EyeRelativeExponent = exponent;
                }
                return true;
            }

            if (!TryResolveEyePosition(
                    camera, in logicalContext, out Omni.Logical.Position3 eye) ||
                !Omni.Logical.Position3.TryDifference(
                    eye, center, out Omni.Logical.Vector3 eyeRelative) ||
                !Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(
                    eyeRelative, out Vector3 eyeMantissa, out float eyeExponent))
            {
                return false;
            }

            // 設定元Camera基準のScene View比較では、対象だけをC+F(P-C)へ圧縮し、
            // 観測Eyeは物理位置Eのまま保持します。w=-1はGPUへ送る内部markerで、
            // 通常ObserverのF(P-C)-F(E-C)と混同しません。
            bool keepsComparisonEyePhysical =
                logicalContext.IsComparisonMode &&
                source.ApplyConservativeObserverCulling;
            parameters.EyeRelative = new Vector4(
                eyeMantissa.x,
                eyeMantissa.y,
                eyeMantissa.z,
                keepsComparisonEyePhysical ? -1.0f : 0.0f);
            parameters.EyeRelativeExponent = eyeExponent;
            return true;
        }

        private static bool IsEyeAtWarpCenter(
            Camera camera, in RadialWarpSource source)
        {
            return camera != null &&
                (source.IsSelfCentered ||
                 (source.HasDriver && source.Driver != null &&
                  source.Driver.transform == camera.transform));
        }

        private static bool TryResolveEyePosition(
            Camera camera,
            in Omni.Logical.SceneViewRenderContext logicalContext,
            out Omni.Logical.Position3 eyePosition)
        {
            eyePosition = Omni.Logical.Position3.Zero;
            if (camera == null)
            {
                return false;
            }

            if (logicalContext.IsActive &&
                logicalContext.TryGetCameraPosition(
                    camera.transform, out eyePosition))
            {
                return true;
            }

            return Omni.Logical.RenderPose.TryResolve(
                    camera.transform, out Omni.Logical.RenderPose eyePose) &&
                eyePose.TryGetPosition(out eyePosition);
        }

        /// <summary>
        /// Unityのworld-to-cameraと同じZ反転を持つ、位置を含まない3x3回転を作ります。
        /// 頂点シェーダーはこの行列の後に投影行列だけを掛けるため、巨大平行移動は混入しません。
        /// </summary>
        private static void CreateViewRotationRows(
            Camera camera,
            out Vector4 row0,
            out Vector4 row1,
            out Vector4 row2)
        {
            Matrix4x4 rotationOnly = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            if (camera != null)
            {
                rotationOnly *= Matrix4x4.Rotate(
                    Quaternion.Inverse(camera.transform.rotation));
            }

            row0 = new Vector4(rotationOnly.m00, rotationOnly.m01, rotationOnly.m02, 0.0f);
            row1 = new Vector4(rotationOnly.m10, rotationOnly.m11, rotationOnly.m12, 0.0f);
            row2 = new Vector4(rotationOnly.m20, rotationOnly.m21, rotationOnly.m22, 0.0f);
        }
        /// <summary>
        /// 恒等ワープのパラメータを <see cref="MaterialPropertyBlock"/> へ書き出します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Radial マテリアルを載せたまま<b>ワープさせたくない</b> Renderer のための入口です。
        /// Scene View の比較表示が、ワープ前の位置に実物と同じマテリアルでプロキシを置くために
        /// 使います（<c>LogicalLinearReferenceMeshRenderer.EnsureStandardProxy</c>）。
        /// </para>
        /// <para>
        /// <see cref="IdentityModeValue"/> のとき <c>RadialWarp.hlsl</c> は入力座標をそのまま
        /// 返すため、ワープ中心の指定には意味がありません。呼び出し側が中心を知らなくても
        /// 正しく恒等になるよう、引数は取りません。
        /// </para>
        /// <para>
        /// この呼び出しは <see cref="SetWarpExcluded"/> と対で使ってください。除外していないと、
        /// 次の収集で <c>s_Targets</c> に載って <c>beginCameraRendering</c> がワープ値で
        /// 上書きします。
        /// </para>
        /// </remarks>
        public static void WriteIdentityWarpParameters(MaterialPropertyBlock block)
        {
            if (block == null)
            {
                return;
            }

            WriteWarpParameters(block, CreateIdentityParameters(null));
        }

        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,
            Camera camera,
            in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,
            Transform target,
            bool identity,
            bool rigidAnchor)
        {
            if(block==null||target==null||
                !Omni.Logical.RenderPose.TryResolve(target,out Omni.Logical.RenderPose pose))
            {
                ClearRadialTransformParameters(block);
                return;
            }

            WriteCameraScopedRadialTransform(
                block,camera,source,in logicalContext,in pose,identity,rigidAnchor);
        }

        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,Camera camera,in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,in Omni.Logical.RenderPose pose,
            bool identity,bool rigidAnchor)
        {
            if(block==null)
            {
                return;
            }

            if (TryCreateCameraScopedRadialTransform(
                    camera,source,in logicalContext,in pose,out Omni.Rendering.Radial.DrawTransform radialTransform))
            {
                WriteRadialTransformParameters(block, in radialTransform);
                // Rigid anchorの中心と局所log2倍率はGPUが同じ相対Radial写像から求める。
                // CPUは絶対座標も写像結果も復元しない。
                if (rigidAnchor && !identity)
                {
                    block.SetFloat(s_UseRigidAnchorId, 1.0f);
                }
            }
            else
            {
                ClearRadialTransformParameters(block);
            }
        }

        /// <summary>
        /// 同一Camera内で一度だけ解決した論理ワープ中心からRenderer固有packetを生成します。
        /// Camera／Scene View文脈の探索をRenderer数だけ繰り返さないための描画hot pathです。
        /// </summary>
        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,
            Renderer renderer,
            in Omni.Logical.Position3 logicalCenter,
            in Omni.Logical.RenderPose pose,
            bool identity,
            bool rigidAnchor)
        {
            WriteCameraScopedRadialTransform(
                block, renderer, null, in logicalCenter, in pose, identity, rigidAnchor);
        }

        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,
            Renderer renderer,
            Camera camera,
            in Omni.Logical.Position3 logicalCenter,
            in Omni.Logical.RenderPose pose,
            bool identity,
            bool rigidAnchor,
            bool retainDepthResidual = false)
        {
            if (block == null)
            {
                return;
            }

            // Local simulation の Billboard 頂点は Unity がワールド座標で組み立てます。
            // 通常の MeshRenderer と同じ姿勢を使うと、ParticleSystem の位置が二重に適用されます。
            Omni.Logical.RenderPose drawPose = pose;
            if (!identity && renderer is ParticleSystemRenderer particle && particle.renderMode == ParticleSystemRenderMode.Billboard &&
                pose.TryForUnityWorldVertices(particle.transform, out Omni.Logical.RenderPose particlePose))
                drawPose = particlePose;

            if (!TryGetRadialBasisResident(
                    renderer, in drawPose, out Omni.Rendering.Radial.BasisPacket basisPacket) ||
                !Omni.Rendering.Radial.DrawTransform.TryCreate(
                    logicalCenter, in drawPose, in basisPacket, out Omni.Rendering.Radial.DrawTransform radialTransform,
                    retainDepthResidual && !identity && !rigidAnchor && renderer is MeshRenderer))
            {
                ClearRadialTransformParameters(block);
                return;
            }

            if (renderer == null)
            {
                WriteRadialTransformParameters(block, in radialTransform);
                if (rigidAnchor && !identity)
                {
                    block.SetFloat(s_UseRigidAnchorId, 1.0f);
                }
                return;
            }

            ulong rendererId = EntityId.ToULong(renderer.GetEntityId());
            ulong cameraId = camera == null
                ? 0UL : EntityId.ToULong(camera.GetEntityId());
            var historyKey = new PreciseHistoryKey(rendererId, cameraId);
            int unityFrame = Time.frameCount;
            if (!s_PreciseHistories.TryGetValue(historyKey, out PreciseHistory history))
            {
                history = new PreciseHistory
                {
                    UnityFrame = unityFrame,
                    Current = radialTransform,
                    Previous = radialTransform,
                };
            }
            else if (history.UnityFrame != unityFrame)
            {
                history.HasPreviousFrame = history.UnityFrame == unityFrame - 1;
                history.Previous = history.Current;
                history.Current = radialTransform;
                history.UnityFrame = unityFrame;
            }
            else
            {
                history.Current = radialTransform;
            }
            s_PreciseHistories[historyKey] = history;
            WriteRadialTransformParameters(
                block, in radialTransform, in history.Previous, history.HasPreviousFrame);

            bool usesNearPatch = renderer.TryGetComponent(out OmniNearPatch nearPatch) && nearPatch.isActiveAndEnabled;
            if (usesNearPatch || block.GetVector(s_FacePlaneEyeHighId).w > 0f)
            {
                Vector4 eyeHigh = Vector4.zero, eyeLow = Vector4.zero;
                if (usesNearPatch && !identity && !rigidAnchor &&
                    pose.TryGetRelative(logicalCenter, out Omni.Logical.Vector3 relative))
                    Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(in pose.Basis, in relative, out eyeHigh, out eyeLow);
                block.SetVector(s_FacePlaneEyeHighId, eyeHigh);
                block.SetVector(s_FacePlaneEyeLowId, eyeLow);
            }

            if (rigidAnchor && !identity)
            {
                block.SetFloat(s_UseRigidAnchorId, 1.0f);
            }
        }

        internal static bool TryGetRadialBasisResident(
            Renderer renderer,
            in Omni.Logical.RenderPose pose,
            out Omni.Rendering.Radial.BasisPacket packet)
        {
            packet = default;
            if (s_PreciseBasisResidentCacheEnabledForDebug &&
                renderer != null &&
                s_RadialBasisResidents.TryGetValue(
                    renderer, out RadialBasisResident resident) &&
                resident.Basis.Equals(pose.Basis))
            {
                s_RadialBasisResidentHitCount++;
                packet = resident.Packet;
                return true;
            }

            s_RadialBasisResidentMissCount++;
            if (!Omni.Rendering.Radial.DrawTransform.TryCreateBasisPacket(pose.Basis, out packet))
            {
                return false;
            }

            if (s_PreciseBasisResidentCacheEnabledForDebug && renderer != null)
            {
                s_RadialBasisResidents[renderer] =
                    new RadialBasisResident(pose.Basis, packet);
            }

            return true;
        }

        private static void PruneRadialBasisResidents()
        {
            if (s_RadialBasisResidents.Count == 0)
            {
                return;
            }

            s_RadialBasisRemovalScratch.Clear();
            foreach (KeyValuePair<Renderer, RadialBasisResident> pair
                     in s_RadialBasisResidents)
            {
                if (pair.Key == null || !s_CollectedSources.Contains(pair.Key))
                {
                    s_RadialBasisRemovalScratch.Add(pair.Key);
                }
            }

            for (int i = 0; i < s_RadialBasisRemovalScratch.Count; i++)
            {
                s_RadialBasisResidents.Remove(s_RadialBasisRemovalScratch[i]);
            }
            s_RadialBasisRemovalScratch.Clear();
        }

        internal static bool TryCreateCameraScopedRadialTransform(
            Camera camera,in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,Transform target,
            out Omni.Rendering.Radial.DrawTransform radialTransform)
        {
            radialTransform=default;
            if (camera==null||target==null)
            {
                return false;
            }

            if(!Omni.Logical.RenderPose.TryResolve(target,out Omni.Logical.RenderPose pose))
            {
                return false;
            }

            return TryCreateCameraScopedRadialTransform(
                camera,source,in logicalContext,in pose,out radialTransform);
        }

        internal static bool TryCreateCameraScopedRadialTransform(
            Camera camera,in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,in Omni.Logical.RenderPose pose,
            out Omni.Rendering.Radial.DrawTransform radialTransform)
        {
            radialTransform=default;
            return TryResolveWarpCenter(
                    camera,in source,in logicalContext,out Omni.Logical.Position3 logicalCenter) &&
                Omni.Rendering.Radial.DrawTransform.TryCreate(logicalCenter,in pose,out radialTransform);
        }

        /// <summary>
        /// 描画中カメラに対するRadial中心をLogical位置で解決します。
        /// GPU用のfloat中心とは別のキャッシュ正本で、巨大な絶対float座標を経由しません。
        /// </summary>
        private static bool TryResolveWarpCenter(
            Camera camera,
            in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,
            out Omni.Logical.Position3 logicalCenter)
        {
            logicalCenter=Omni.Logical.Position3.Zero;
            if(camera==null)
            {
                return false;
            }

            if(source.IsSelfCentered&&logicalContext.IsActive&&
                !logicalContext.IsComparisonMode&&
                logicalContext.TryGetCameraPosition(
                    camera.transform,out logicalCenter))
            {
                return true;
            }

            if(source.HasDriver&&source.Driver!=null)
            {
                return Omni.Logical.RenderPose.TryResolve(
                        source.Driver.transform,out Omni.Logical.RenderPose centerPose) &&
                    centerPose.TryGetPosition(out logicalCenter);
            }

            if(logicalContext.IsActive&&
                logicalContext.TryGetCameraPosition(
                    camera.transform,out logicalCenter))
            {
                return true;
            }

            return Omni.Logical.RenderPose.TryResolve(
                    camera.transform,out Omni.Logical.RenderPose cameraPose) &&
                cameraPose.TryGetPosition(out logicalCenter);
        }

        /// <summary>
        /// カスタムRenderer向けに、カメラ単位の一時RadialTransformをMPBへ書き込みます。
        /// </summary>
        public static void WriteRadialTransformParameters(
            MaterialPropertyBlock block, in Omni.Rendering.Radial.DrawTransform radialTransform)
        {
            if (block == null)
            {
                return;
            }

            block.SetFloat(s_UseRadialTransformId, 1.0f);
            Vector3 relative = radialTransform.RelativePositionMantissa;
            block.SetVector(
                s_RadialTransformRelativeId,
                new Vector4(relative.x, relative.y, relative.z, 0.0f));
            block.SetVector(
                s_RadialTransformExponentsId,
                new Vector4(
                    radialTransform.RelativePositionExponent,
                    radialTransform.BasisExponent,
                    0.0f,
                    radialTransform.PrecisionGuaranteed ? 1.0f : 0.0f));
            block.SetVector(s_RadialTransformBasisRow0Id, radialTransform.BasisRow0);
            block.SetVector(s_RadialTransformBasisRow1Id, radialTransform.BasisRow1);
            block.SetVector(s_RadialTransformBasisRow2Id, radialTransform.BasisRow2);
            block.SetVector(s_RadialTransformNormalRow0Id, radialTransform.NormalRow0);
            block.SetVector(s_RadialTransformNormalRow1Id, radialTransform.NormalRow1);
            block.SetVector(s_RadialTransformNormalRow2Id, radialTransform.NormalRow2);
            WritePreviousRadialTransformParameters(block, in radialTransform);

            // 剛体アンカーは既定でOFF。camera-relative packetの書込み側だけが有効化します。
            // ここで毎回0を書かないと、前フレーム/前カメラで立てたフラグがMPBに居座り、
            // 剛体指定を外したはずのRendererが剛体のまま描かれます。
            block.SetFloat(s_UseRigidAnchorId, 0.0f);
            block.SetFloat(s_LabelVisibleId, 1.0f);
        }

        private static void WriteRadialTransformParameters(
            MaterialPropertyBlock block,
            in Omni.Rendering.Radial.DrawTransform current,
            in Omni.Rendering.Radial.DrawTransform previous,
            bool hasPreviousFrame)
        {
            WriteRadialTransformParameters(block, in current);
            WritePreviousRadialTransformParameters(block, in previous, hasPreviousFrame);
        }

        private static void WritePreviousRadialTransformParameters(
            MaterialPropertyBlock block,
            in Omni.Rendering.Radial.DrawTransform value,
            bool hasPreviousFrame = false)
        {
            Vector3 relative = value.RelativePositionMantissa;
            block.SetVector(s_PreviousRadialTransformRelativeId,
                new Vector4(relative.x, relative.y, relative.z, 0f));
            block.SetVector(s_PreviousRadialTransformExponentsId,
                new Vector4(value.RelativePositionExponent, value.BasisExponent, hasPreviousFrame ? 1f : 0f,
                    value.PrecisionGuaranteed ? 1f : 0f));
            block.SetVector(s_PreviousRadialTransformBasisRow0Id, value.BasisRow0);
            block.SetVector(s_PreviousRadialTransformBasisRow1Id, value.BasisRow1);
            block.SetVector(s_PreviousRadialTransformBasisRow2Id, value.BasisRow2);
        }

        /// <summary>
        /// Editor の自己中心 Radial GPU Picking と検証の撮影へ、描画と同じ camera-relative frame を
        /// MaterialPropertyBlock へ書き込みます。検証アセンブリが内部メンバーを参照しないよう公開しています。
        /// </summary>
        /// <param name="block">値を書き込む一時 MaterialPropertyBlock。null は無視します。</param>
        /// <param name="frame">直近の描画で確定した有限な Radial GPU frame。</param>
        public static void WriteGpuFrameParameters(
            MaterialPropertyBlock block, in Omni.Rendering.Radial.GpuFrame frame)
        {
            if (block == null)
            {
                return;
            }

            block.SetFloat(s_ModeId, frame.Mode);
            block.SetFloat(s_Log2ViewScaleId, frame.Log2ViewScale);
            block.SetVector(s_EyeRelativeId, frame.EyeRelative);
            block.SetFloat(s_EyeRelativeExponentId, frame.EyeRelativeExponent);
            block.SetVector(s_ViewRow0Id, frame.ViewRow0);
            block.SetVector(s_ViewRow1Id, frame.ViewRow1);
            block.SetVector(s_ViewRow2Id, frame.ViewRow2);
        }

        /// <summary>
        /// Editor の GPU Picking 用に RadialTransform と剛体アンカー指定を書き込みます。
        /// </summary>
        /// <param name="block">値を書き込む一時 MaterialPropertyBlock。</param>
        /// <param name="radialTransform">対象 Renderer の論理姿勢から作った変換。</param>
        /// <param name="rigidAnchor">剛体アンカー用シェーダーなら true。</param>
        public static void WriteRadialTransformParametersForPicking(
            MaterialPropertyBlock block,
            in Omni.Rendering.Radial.DrawTransform radialTransform,
            bool rigidAnchor)
        {
            WriteRadialTransformParameters(block, in radialTransform);
            if (block != null && rigidAnchor)
            {
                block.SetFloat(s_UseRigidAnchorId, 1.0f);
            }
        }

        /// <summary>
        /// 論理Scene ViewでTMPラベルを表示できるカメラ状態かを判定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// ラベルは注釈であり、球本体の遠景表示とは異なります。論理カメラが
        /// <see cref="Omni.Logical.PhysicalSafety.Limit"/>の外へ出ると、Unityの物理Scene View
        /// 位置は原点へピン留めされ、剛体アンカー後のラベル矩形を安定して読めません。
        /// その状態ではラベルだけを隠し、論理座標の移動・球本体の描画は維持します。
        /// </para>
        /// <para>
        /// 通常のGameカメラ、または論理コンテキストを使わないScene Viewでは常に表示可です。
        /// </para>
        /// </remarks>
        /// <param name="camera">判定対象カメラ。nullなら表示不可です。</param>
        /// <param name="context">カメラへ供給されている論理Scene Viewコンテキスト。</param>
        /// <returns>ラベルを描画可能ならtrueです。</returns>
        internal static bool IsLabelViewportStable(
            Camera camera, in Omni.Logical.SceneViewRenderContext context)
        {
            if (!context.IsActive)
            {
                return true;
            }

            if (camera == null ||
                !context.TryGetCameraPosition(
                    camera.transform, out Omni.Logical.Position3 logicalCameraPosition))
            {
                return false;
            }

            if (!Omni.Logical.Scalar.TryFromFloat(
                    Omni.Logical.PhysicalSafety.Limit,
                    out Omni.Logical.Scalar limit) ||
                !Omni.Logical.Scalar.TryNegate(
                    limit,out Omni.Logical.Scalar negativeLimit))
            {
                return false;
            }

            Omni.Logical.Vector3 value=logicalCameraPosition.Value;
            return value.X>=negativeLimit&&value.X<=limit&&
                value.Y>=negativeLimit&&value.Y<=limit&&
                value.Z>=negativeLimit&&value.Z<=limit;
        }

        /// <summary>カメラ単位のTMPラベル表示フラグをMPBへ書き込みます。</summary>
        /// <param name="block">対象RendererのMPB。nullなら何もしません。</param>
        /// <param name="visible">ラベルを表示するかどうか。</param>
        private static void WriteLabelVisibility(MaterialPropertyBlock block, bool visible)
        {
            block?.SetFloat(s_LabelVisibleId, visible ? 1.0f : 0.0f);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }

        /// <summary>MPBから一時RadialTransformの使用フラグを解除します。</summary>
        /// <remarks>
        /// 剛体アンカーは<c>_RadialGlobal_RadialTransform*</c>のサブモードなので、ここで
        /// 一緒に解除します。片方だけ残すと、恒等化したカメラで剛体指定が居座ります。
        /// </remarks>
        public static void ClearRadialTransformParameters(MaterialPropertyBlock block)
        {
            block?.SetFloat(s_UseRadialTransformId, 0.0f);
            if (block != null && block.GetVector(s_FacePlaneEyeHighId).w > 0f)
            {
                block.SetVector(s_FacePlaneEyeHighId, Vector4.zero);
                block.SetVector(s_FacePlaneEyeLowId, Vector4.zero);
            }
            block?.SetVector(s_PreviousRadialTransformRelativeId, Vector4.zero);
            block?.SetVector(s_PreviousRadialTransformExponentsId, Vector4.zero);
            block?.SetVector(s_PreviousRadialTransformBasisRow0Id, Vector4.zero);
            block?.SetVector(s_PreviousRadialTransformBasisRow1Id, Vector4.zero);
            block?.SetVector(s_PreviousRadialTransformBasisRow2Id, Vector4.zero);
            block?.SetFloat(s_UseRigidAnchorId, 0.0f);
            block?.SetFloat(s_LabelVisibleId, 1.0f);
        }
        private static bool SupportsRadialMaterialNonAlloc(Renderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            if (RadialVfxRendererRegistry.Contains(renderer))
            {
                return true;
            }

            if (renderer is BillboardRenderer billboard)
            {
                BillboardAsset asset = billboard.billboard;
                return asset != null && RadialMaterialContract.DeclaresRadialTransform(asset.material);
            }

            s_SharedMaterialScratch.Clear();
            renderer.GetSharedMaterials(s_SharedMaterialScratch);
            bool supports = s_SharedMaterialScratch.Count > 0;
            for (int i = 0; supports && i < s_SharedMaterialScratch.Count; i++)
            {
                Material material = s_SharedMaterialScratch[i];
                supports = material != null && RadialMaterialContract.DeclaresRadialTransform(material);
            }

            s_SharedMaterialScratch.Clear();
            return supports;
        }

        internal static void WriteWarpParameters(
            MaterialPropertyBlock block, in WarpParameters parameters)
        {
            PrepareOmniPropertyBlock(block);
            block.SetFloat(s_ModeId, parameters.Mode);
            block.SetFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
            block.SetVector(s_EyeRelativeId, parameters.EyeRelative);
            block.SetFloat(s_EyeRelativeExponentId, parameters.EyeRelativeExponent);
            block.SetVector(s_ViewRow0Id, parameters.ViewRow0);
            block.SetVector(s_ViewRow1Id, parameters.ViewRow1);
            block.SetVector(s_ViewRow2Id, parameters.ViewRow2);

        }

        internal static bool TryCreateSharedCameraPacket(
            Camera camera,
            in RadialWarpSource source,
            in Omni.Logical.SceneViewRenderContext logicalContext,
            bool identity,
            bool hasCameraRelativeFrame,
            bool labelVisible,
            in WarpParameters parameters,
            out SharedCameraPacket packet,
            Vector4 splitProjection = default,
            Vector4 linearDepthRange = default)
        {
            Vector4 originRelative = Vector4.zero;
            Omni.Logical.Position3 logicalCenter = Omni.Logical.Position3.Zero;
            bool hasLogicalCenter = false;
            SharedCameraPacketTargetRequirements additionalRequirements =
                GetAdditionalSharedCameraPacketTargetRequirements();
            bool hasAdditionalTargets =
                (additionalRequirements &
                 SharedCameraPacketTargetRequirements.GlobalShaderPacket) != 0;
            bool usesCameraRelativeInstanceData =
                (additionalRequirements &
                 SharedCameraPacketTargetRequirements.CameraRelativeInstanceData) != 0;
            // 原点から遠い VFX（RadialVfxAnchorTable）も、このpacketの曲線と眼で写像します。
            bool enabled = !identity && hasCameraRelativeFrame &&
                (s_FastUnityTransformTargets.Count > 0 ||
                  s_SharedUnityTransformBoundsTargets.Count > 0 ||
                  s_PreciseTargets.Count > 0 ||
                  // 地形だけの場面でも、深度の番号をほかの描画と同じ方式にします。
                  s_TerrainTargets.Count > 0 ||
                  RadialVfxAnchorTable.AssignedCount > 0 ||
                  hasAdditionalTargets);
            if (enabled)
            {
                Vector3 originMantissa = Vector3.zero;
                float originExponent = 0.0f;
                hasLogicalCenter = TryResolveWarpCenter(
                    camera, in source, in logicalContext, out logicalCenter);
                enabled = hasLogicalCenter &&
                    Omni.Logical.Position3.TryDifference(
                        Omni.Logical.Position3.Zero, logicalCenter,
                        out Omni.Logical.Vector3 originToCenter) &&
                    Omni.Rendering.Radial.DrawTransform.TryEncodeRelativeVector(
                        originToCenter, out originMantissa,
                        out originExponent);
                if (enabled)
                {
                    originRelative = new Vector4(
                        originMantissa.x, originMantissa.y, originMantissa.z,
                        originExponent);
                }
            }

            SharedCameraPacket current = new SharedCameraPacket(
                enabled,
                labelVisible,
                enabled && usesCameraRelativeInstanceData,
                hasLogicalCenter,
                in logicalCenter,
                in parameters,
                in originRelative,
                logicalContext.SuppressRadialComparisonTargets,
                splitProjection,
                linearDepthRange);
            EntityId cameraId = camera != null ? camera.GetEntityId() : EntityId.None;
            packet = cameraId != EntityId.None &&
                s_SharedCameraPackets.TryGetValue(cameraId, out SharedCameraPacket previous)
                    ? current.WithPrevious(in previous)
                    : current;
            return enabled;
        }

        private static SharedCameraPacket CreateDisabledSharedCameraPacket(Camera camera)
        {
            WarpParameters parameters = CreateIdentityParameters(camera);
            Vector4 originRelative = Vector4.zero;
            return new SharedCameraPacket(
                false, true, in parameters, in originRelative);
        }

        private static void WriteSharedCameraPacket(
            ScriptableRenderContext context,
            bool useOrderedCommandBuffer,
            Camera camera,
            in SharedCameraPacket packet)
        {
            if (camera == null)
            {
                return;
            }

            // Scene Color を同じ面に重ねる Unlit Graph は、対応するカメラだけ Lit と同じ交点深度を使う。
            bool graphFacePlane = packet.State.x > 0.5f && OmniFacePlaneCapability.Supported;
            if (useOrderedCommandBuffer)
            {
                s_SharedPacketCommandBuffer ??= new CommandBuffer
                {
                    name = "Omni Radial Shared Camera Packet",
                };
                s_SharedPacketCommandBuffer.Clear();
                s_SharedPacketCommandBuffer.SetKeyword(s_GraphFacePlane, graphFacePlane);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_SharedStateId, packet.State);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_SplitProjectionId, packet.SplitProjection);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_LinearDepthRangeId, packet.LinearDepthRange);
                OmniCameraDepthSampling.BindH2(s_SharedPacketCommandBuffer, packet.LogicalNearClip,
                    packet.LogicalFarClip, packet.LinearDepthRange);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_AuthoredClipRangeId, packet.AuthoredClipRange);
                s_SharedPacketCommandBuffer.SetGlobalFloat(s_LogicalNearClipId, packet.LogicalNearClip);
                s_SharedPacketCommandBuffer.SetGlobalFloat(s_LogicalFarClipId, packet.LogicalFarClip);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_PreviousSplitProjectionId, packet.PreviousSplitProjection);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_SharedCurveId, packet.Curve);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedEyeRelativeId, packet.EyeRelative);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedOriginRelativeId, packet.OriginRelative);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_SharedViewRow0Id, packet.ViewRow0);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_SharedViewRow1Id, packet.ViewRow1);
                s_SharedPacketCommandBuffer.SetGlobalVector(s_SharedViewRow2Id, packet.ViewRow2);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedPreviousStateId, packet.PreviousState);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedPreviousCurveId, packet.PreviousCurve);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedPreviousEyeRelativeId, packet.PreviousEyeRelative);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedPreviousCenterShiftId, packet.PreviousCenterShift);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedPreviousViewRow0Id, packet.PreviousViewRow0);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedPreviousViewRow1Id, packet.PreviousViewRow1);
                s_SharedPacketCommandBuffer.SetGlobalVector(
                    s_SharedPreviousViewRow2Id, packet.PreviousViewRow2);
                context.ExecuteCommandBuffer(s_SharedPacketCommandBuffer);
                s_SharedPacketCommandBuffer.Clear();
            }
            else
            {
                // Built-in preCullと明示Applyは即時実行です。SRP callbackだけが上の順序付き経路を使います。
                Shader.SetKeyword(s_GraphFacePlane, graphFacePlane);
                Shader.SetGlobalVector(s_SharedStateId, packet.State);
                Shader.SetGlobalVector(s_SplitProjectionId, packet.SplitProjection);
                Shader.SetGlobalVector(s_LinearDepthRangeId, packet.LinearDepthRange);
                Shader.SetGlobalVector(s_AuthoredClipRangeId, packet.AuthoredClipRange);
                Shader.SetGlobalFloat(s_LogicalNearClipId, packet.LogicalNearClip);
                Shader.SetGlobalFloat(s_LogicalFarClipId, packet.LogicalFarClip);
                Shader.SetGlobalVector(s_PreviousSplitProjectionId, packet.PreviousSplitProjection);
                Shader.SetGlobalVector(s_SharedCurveId, packet.Curve);
                Shader.SetGlobalVector(s_SharedEyeRelativeId, packet.EyeRelative);
                Shader.SetGlobalVector(s_SharedOriginRelativeId, packet.OriginRelative);
                Shader.SetGlobalVector(s_SharedViewRow0Id, packet.ViewRow0);
                Shader.SetGlobalVector(s_SharedViewRow1Id, packet.ViewRow1);
                Shader.SetGlobalVector(s_SharedViewRow2Id, packet.ViewRow2);
                Shader.SetGlobalVector(s_SharedPreviousStateId, packet.PreviousState);
                Shader.SetGlobalVector(s_SharedPreviousCurveId, packet.PreviousCurve);
                Shader.SetGlobalVector(
                    s_SharedPreviousEyeRelativeId, packet.PreviousEyeRelative);
                Shader.SetGlobalVector(
                    s_SharedPreviousCenterShiftId, packet.PreviousCenterShift);
                Shader.SetGlobalVector(
                    s_SharedPreviousViewRow0Id, packet.PreviousViewRow0);
                Shader.SetGlobalVector(
                    s_SharedPreviousViewRow1Id, packet.PreviousViewRow1);
                Shader.SetGlobalVector(
                    s_SharedPreviousViewRow2Id, packet.PreviousViewRow2);
            }

            s_LastSharedCameraPacket = packet;
            s_LastSharedPacketCameraId = camera.GetEntityId();
            s_SharedCameraPackets[s_LastSharedPacketCameraId] = packet;
            SharedCameraPacketSink?.Invoke(camera, packet);
        }

        private static void ReleaseSharedPacketCommandBuffer()
        {
            Shader.SetKeyword(s_GraphFacePlane, false);
            Shader.SetGlobalVector(s_SharedStateId, Vector4.zero);
            Shader.SetGlobalVector(s_SplitProjectionId, Vector4.zero);
            Shader.SetGlobalVector(s_LinearDepthRangeId, Vector4.zero);
            Shader.SetGlobalVector(s_AuthoredClipRangeId, Vector4.zero);
            Shader.SetGlobalFloat(s_LogicalNearClipId, 0f);
            Shader.SetGlobalFloat(s_LogicalFarClipId, 0f);
            Shader.SetGlobalVector(s_PreviousSplitProjectionId, Vector4.zero);
            Shader.SetGlobalVector(s_SharedPreviousStateId, Vector4.zero);
            if (s_SharedPacketCommandBuffer != null)
            {
                s_SharedPacketCommandBuffer.Release();
                s_SharedPacketCommandBuffer = null;
            }
            s_LastSharedCameraPacket = default;
            s_LastSharedPacketCameraId = EntityId.None;
            s_SharedCameraPackets.Clear();
        }

        private static void PublishCameraWork(
            int poseEvaluated,
            int materialPropertyBlockWrites,
            int boundsBuilds,
            int preciseFallbacks,
            int sharedPacketWrites)
        {
            s_LastCameraPoseEvaluatedCount = poseEvaluated;
            s_LastCameraMpbWriteCount = materialPropertyBlockWrites;
            s_LastCameraBoundsBuildCount = boundsBuilds;
            s_LastCameraPreciseFallbackCount = preciseFallbacks;
            OmniPerformanceMarkers.PublishRadialFastPathWork(
                s_FastUnityTransformTargets.Count, 0);
            OmniPerformanceMarkers.PublishRadialCameraWork(
                poseEvaluated, materialPropertyBlockWrites, boundsBuilds,
                preciseFallbacks, sharedPacketWrites);
        }
        /// <summary>
        /// グローバル uniform 側へ書きます。
        /// <para>
        /// 非 DOTS 版の <c>RadialInject.hlsl</c> は <c>_RadialGlobal_*</c> を独自の CBUFFER
        /// （<c>RadialGlobalPerMaterial</c>。<c>UnityPerMaterial</c> ではない。CurrentWork の
        /// RENDER-SRPB-001）に置いています。MPB とは別に、ここでグローバルへも書きます。
        /// </para>
        /// <para>
        /// <b>対象 Renderer が 0 件でも呼びます。</b>フルスクリーンパスや Renderer Feature は
        /// <c>s_Targets</c> に載らず、この経路からしか値を受け取れないためです。
        /// </para>
        /// </summary>
        internal static void WriteGlobalWarpParameters(in WarpParameters parameters)
        {
            Shader.SetGlobalFloat(s_ModeId, parameters.Mode);
            Shader.SetGlobalFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
            Shader.SetGlobalVector(s_EyeRelativeId, parameters.EyeRelative);
            Shader.SetGlobalFloat(s_EyeRelativeExponentId, parameters.EyeRelativeExponent);
            Shader.SetGlobalVector(s_ViewRow0Id, parameters.ViewRow0);
            Shader.SetGlobalVector(s_ViewRow1Id, parameters.ViewRow1);
            Shader.SetGlobalVector(s_ViewRow2Id, parameters.ViewRow2);
        }

        // OmniCullingDebugへ渡すカリング行列の出所です。Omni Debug Overlayがそのまま表示します。
        private static string RadialCullingMatrixSource => OmniL10n.Tr("Layer 1 (real-distance frustum)");
        private static string ObserverCullingMatrixSource => OmniL10n.Tr("Observer conservative volume");
        private static string FailOpenCullingMatrixSource => OmniL10n.Tr("Show all (fail-open)");
        private static string StandardCullingMatrixSource => OmniL10n.Tr("Unity standard");

        // カリング行列を上書きしたカメラ。ドライバが外れたときに元へ戻すために覚えておきます。
        private static readonly HashSet<Camera> s_CullingOverridden = new();

        // s_UnityBoundsのカバー範囲に対する上乗せ（キャッシュの陳腐化・丸め誤差を吸収する）。
        private const float FarClipMarginFactor = 1.05f;

        // UpdateClipPlaneOverrideが拡張できるFar Clip Planeの絶対上限。深度バッファ精度が
        // 壊れない範囲に留めるための最終防波堤（放射カーブの理論上限である1e12は使わない）。
        private const float MaxFarClipPlane = 1_000_000f;

        // Vector3の距離計算は各成分をfloatで二乗するため、sqrt(float.MaxValue)より
        // 十分手前で代理Boundsへ切り替えます。これを超える実TransformはGPUの
        // RadialTransformだけを正本とし、Unityネイティブのソートへ直接渡しません。
        private static readonly float MaxSafeSortComponentLog2=
            Mathf.Log(1.0e18f,2.0f);

        // cullingMatrixへ渡す物理FarのUnityソート安全上限です。巨大Rendererはワープ後の
        // 代理Boundsを使うため、この値は論理Farを制限しません。
        private const float MaxCullingFarClip=1.0e18f;

        // cullingMatrixへ渡す物理Farの下限です。論理Nearが極小（ナノ以下）のとき
        // cullNear*1.001 だけでは far が 0 に潰れて錐台が退化するため、独立した床を置きます。
        // カリングの far を大きめに取るのは常に安全側（落とす対象が減るだけ）です。
        private const float MinimumCullingFarClip=1.0e-6f;

        // Matrix4x4.Perspective(fov,aspect,near,far)へ渡せる、float32で安全なfar/near比の上限です。
        // near/farの符号でm22=-(far+near)/(far-near)を計算するとき、near/far <= 2^-24
        // （float32の仮数23bit+暗黙1bit）になった時点でfar+nearとfar-nearが丸めでどちらも
        // 厳密にfarへ潰れ、m22が厳密に-1.0fになります。そこからnative側（Unityの
        // Camera.TryGetCullingParameters）がnearやfarを復元しようとする式は0除算相当になり、
        // Consoleへ"Screen position out of view frustum"が毎フレーム出続けます
        // （実機で確認済み。理論上の崩壊点2^24に対し2^4=16倍のマージンを確保）。
        //
        // cullNear（論理Nearをほぼそのまま通す。ナノスケールの手前消え(D2)修正のため下限
        // クランプを撤廃済み）とcullFar（MaxCullingFarClip=1e18の天井に張り付き得る）の
        // 組み合わせでは、この比が容易に理論上の崩壊点を19桁超えます
        // （Scale.unityのGame Camera既定設定だけで再現）。
        // 既存の内部利用者向けの互換名です。数値契約の正本はRadialProjectionContractです。
        internal const float MaxSafeCullingFarNearRatio =
            RadialProjectionContract.MaxSafeCullingFarNearRatio;

        /// <summary>
        /// 正の有限なnear/farが順序を満たし、far/near比が保守的な上限内かを返す互換窓口です。
        /// </summary>
        internal static bool IsCullingPerspectiveRatioSafe(float cullNear, float cullFar)
        {
            return RadialProjectionContract.IsWellConditioned(cullNear, cullFar);
        }

        /// <summary>
        /// カリング専用の錐台を、ワープ後ではなく<b>実距離</b>の範囲で与えます。
        /// <para>
        /// Unity の視錐台カリングは CPU 側で<b>ワープ前の実座標</b>のバウンディングボックスを
        /// カメラの near/far と比較します。しかし本手法は頂点シェーダーで距離を圧縮するため、
        /// 「描画すれば near〜far に収まるはずの物」が実距離では範囲外と判定されて消えます。
        /// 例: near=0.1 / far=300 のとき、実距離 0.08m の物も 8000m の物も
        /// 描画距離は 122 と 237 で画面内なのに、どちらもカリングされてしまいます。
        /// </para>
        /// <para>
        /// そこで <see cref="Camera.cullingMatrix"/> で「カリングにだけ使う錐台」を差し替えます。
        /// 写像は単調なので、描画範囲 [near, far] を逆写像した実距離範囲がそのまま
        /// 正しいカリング範囲になります。カリングを無効化するのではなく<b>正しい範囲で効かせる</b>ため、
        /// 遠方の除去は引き続き働きます。
        /// </para>
        /// <para>
        /// <b>錐台の側面4平面はワープしても崩れません。</b> RadialWarp はカメラ（＝ワープ中心）
        /// からのレイ上で距離だけを動かすため、レイの角度（＝側面の内外判定）は不変です。
        /// 影響するのは near/far だけで、しかもズレ方は非対称です。ワープ後の視線方向Z深度
        /// <c>z</c> と放射距離 <c>d</c> は常に <c>d &gt;= z</c>（<c>z = d・cos(theta)</c>、theta は
        /// 光軸からの角度）なので:
        /// <list type="bullet">
        /// <item>far側: <c>unmap(far)</c> をそのまま使っても過剰カリングは起きない
        /// （<c>d &lt;= unmap(far)</c> なら <c>z &lt;= d &lt;= unmap(far)</c> で必ず残る）。</item>
        /// <item>near側: <c>unmap(near)</c> をそのまま使うと、画面周辺（theta が大きい）の物体で
        /// <c>z &lt; unmap(near)</c> でも <c>d &gt;= unmap(near)</c> になり得るため、可視のはずの
        /// 物体を誤って除外し得る。そこで near には逆写像を使わず、論理 Near Clip
        /// （<see cref="RadialCamera.nearClip"/>）そのものを
        /// <see cref="Omni.Logical.NearClipMath.ConservativeCullingNear"/> 経由で入れる。可視点は必ず
        /// <c>d &gt;= z &gt;= N</c> を満たすので、これは定義上いかなる可視物も消さない
        /// （near境界ぎりぎりの物体をわずかに長く残すことはある）。</item>
        /// </list>
        /// </para>
        /// </summary>
        internal static bool AreCullingCentersAligned(Camera camera, RadialCamera driver)
        {
            if (camera == null || driver == null)
            {
                return false;
            }

            if (!Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose cameraPose) ||
                !Omni.Logical.RenderPose.TryResolve(driver.transform, out Omni.Logical.RenderPose driverPose) ||
                !Omni.Logical.Position3.TryDifference(
                    cameraPose.Position, driverPose.Position, out Omni.Logical.Vector3 delta))
            {
                // 解決不能をOwner扱いすると、Observerを狭いOwner錐台で誤って落とし得る。
                return false;
            }

            // 近似epsilonでなく、Logical座標が完全に一致するときだけOwner経路を使う。
            // それ以外はObserverの保守的cullingへ倒す。
            return delta.X.IsZero && delta.Y.IsZero && delta.Z.IsZero;
        }

        /// <summary>
        /// このフレームはカリング行列を上書きせずUnity標準のまま描くことを記録します。
        /// 「上書きが無かった」ことも診断の答えなので、描画直前の判断として明示的に残します。
        /// </summary>
        private static void NoteStandardCullingMatrix(Camera camera)
        {
            if (camera == null)
            {
                return;
            }

            Matrix4x4 standard = camera.cullingMatrix;
            Omni.Logical.OmniCullingDebug.NoteCullingMatrix(camera, in standard, StandardCullingMatrixSource);
        }

        /// <summary>
        /// 旧カリング行列の数値診断を組み立てます。Runtimeはこの行列をCameraへ適用せず、
        /// 回帰テストと診断だけが共有する純粋な入口です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>near は論理 Near Clip そのものが正本です。</b>この行列は「実（論理）座標空間」で
        /// 組まれるため、その near 平面はそのまま論理 Near 平面になります。可視点は必ず
        /// <c>d &gt;= d·cosθ &gt;= N</c> を満たすので、N をそのまま入れれば保守的であることが
        /// 定義から保証されます（逆写像を挟む必要がありません）。
        /// </para>
        /// <para>
        /// 以前はここで <c>unmap(camera.nearClipPlane) × cos(対角半画角)</c> と逆写像経由で
        /// 再導出していましたが、(1) 論理 Near という正本があるのに近似を挟んでいた、
        /// (2) 逆写像失敗時に <c>1.0e-9</c> というハードコードへ落ちていた、
        /// (3) <c>Clamp</c> の下限 <c>1.0e-9</c> が 1nm 未満の論理 Near を<b>切り上げて</b>いた、
        /// という3点があり、特に (3) はナノ用途で直接「手前が消える」不具合になっていました。
        /// </para>
        /// <para>
        /// テストが式を書き写す（＝production と静かにズレる）ことを避けるため、
        /// クランプまで含めてここに閉じ込めています。
        /// </para>
        /// </remarks>
        internal static Matrix4x4 BuildRadialCullingMatrix(
            Camera camera, RadialCamera driver,
            out float cullNear, out float cullFar, out bool unmapFailed)
        {
            RadialSettings settings = RadialSettings.FromDriver(driver);
            Omni.Logical.Scalar logicalFar=settings.FarClip;

            Omni.Logical.Scalar logicalCullNear=
                Omni.Logical.NearClipMath.ConservativeCullingNear(
                driver!=null?driver.EffectiveNearClip:RadialCamera.DefaultNearClip);
            cullNear=logicalCullNear.TryToFloat(out float finiteNear)
                ? finiteNear
                : camera.nearClipPlane;

            unmapFailed=false;
            if (!settings.TryUnmapDistance(
                    camera.farClipPlane,out Omni.Logical.Scalar logicalCullFar))
            {
                // 逆写像できない設定では、取りこぼしを避けるため
                // 実質カリング無しの広い錐台にします。
                logicalCullFar=logicalFar;
                unmapFailed=true;
            }

            // far 側だけを、退化しない範囲へ収めます。near 側はこの時点で
            // 「N 以下（＝落とす対象が増えない側）」であることが保証されているので触りません。
            // Logical値を比較してから、行列へ渡す最後の境界だけfloat化します。
            Omni.Logical.Scalar boundedFar=logicalCullFar<logicalFar
                ? logicalCullFar
                : logicalFar;
            cullFar=boundedFar.TryToFloat(out float finiteFar)
                ? Mathf.Min(finiteFar,MaxCullingFarClip)
                : MaxCullingFarClip;
            float farLower=Mathf.Max(
                cullNear*1.001f,MinimumCullingFarClip);
            float farUpper=Mathf.Max(farLower,MaxCullingFarClip);
            cullFar=Mathf.Clamp(cullFar,farLower,farUpper);

            if (!IsCullingPerspectiveRatioSafe(cullNear,cullFar))
            {
                // near/far比がfloat32のMatrix4x4.Perspectiveでは表現できない
                // （m22が-1.0fへ潰れ、native側のfar復元が0除算相当になる）。退化した行列を
                // 作らず、既存のfail-open（実質カリング無しの広い直交ボックス。常に有限）へ
                // 倒す。cullNear/cullFarは診断用の意図値のまま返す（Overlay表示は変えない）。
                unmapFailed=true; // 既存の「fail-openへ倒した」フラグを意味的に流用する
                return RadialObserverCulling.BuildFailOpenCullingMatrix(camera,driver);
            }

            return Matrix4x4.Perspective(
                    camera.fieldOfView, camera.aspect, cullNear, cullFar) *
                BuildPhysicalWorldToCameraMatrix(camera);
        }

        /// <summary>
        /// カメラの物理Transformから、<see cref="Camera.worldToCameraMatrix"/>が上書きされて
        /// いない場合と厳密に等しいworldToCamera行列を明示的に組み立てます。
        /// </summary>
        /// <remarks>
        /// 境界キューブ修正の<c>BuildTrueWorldToCameraMatrix</c>（別アセンブリ）と同じ式
        /// （Matrix4x4.Scale(1,1,-1) *
        /// Matrix4x4.TRS(位置,回転,1).inverse、<see cref="RadialObserverCulling.BuildBoxCullingMatrix"/>と
        /// 同一）ですが、こちらは常に<c>camera.transform.position</c>（物理、上書きの影響を
        /// 受けない）を使います。カリング判定のように「上書き前提が崩れると困る」箇所専用です。
        /// </remarks>
        internal static Matrix4x4 BuildPhysicalWorldToCameraMatrix(Camera camera)
        {
            return Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(
                    camera.transform.position, camera.transform.rotation, Vector3.one).inverse;
        }

        /// <summary>
        /// 論理Scene View開始時に、非シリアライズのカリング行列をUnity標準へ戻します。
        /// </summary>
        private static void ResetStandardCullingMatrix(Camera camera)
        {
            if (camera == null)
            {
                return;
            }

            s_CullingOverridden.Remove(camera);
            camera.ResetCullingMatrix();
        }

        private static void RestoreCullingMatrix(Camera camera)
        {
            if (!s_CullingOverridden.Remove(camera))
            {
                return;
            }

            // ここでは記録しません。このメソッドは endCameraRendering の後片付けからも呼ばれるため、
            // 記録すると描画直前に適用した行列を毎フレーム「Unity標準」で上書きしてしまい、
            // 診断が「実際に使われた行列」を指さなくなります（この診断が直そうとしている不具合そのもの）。
            // 上書きしないことが答えである場合は、呼び出し側が NoteStandardCullingMatrix を明示的に呼びます。
            if (camera != null)
            {
                camera.ResetCullingMatrix();
            }
        }

        /// <summary>
        /// カメラの実GPU投影行列（<see cref="Camera.projectionMatrix"/>）だけを、near/far の両方向へ
        /// 必要な分だけ差し替えます。
        /// <para>
        /// <b>far 側</b>: 対数表示では論理 Far を写した距離を基準に、光源や補助描画の必要距離を含めます。
        /// </para>
        /// <para>
        /// <b>near 側</b>: 論理 Near 平面（<see cref="RadialCamera.nearClip"/>）より奥の点を、
        /// ハードウェア Near が画面端・四隅で先に切らない安全な値へ差し替えます
        /// （<see cref="ResolvePerspectiveSafeRenderNear"/>）。中央方向の <c>map(N)</c> だけを使うと
        /// 四隅で過剰クリップになるため、視錐台の対角で評価した解析解を使います。
        /// 恒等領域では Camera の値と解析的に一致するので、その場合は<b>何も上書きしません</b>
        /// （既存シーンの見え方を1ビットも動かさないため）。
        /// </para>
        /// <para>
        /// CPU側は、GPU変形後を包むカメラ別の保守BoundsをUnity標準カリングへ渡します。
        /// 一方GPU側の実際のクリップ空間near/farは<see cref="Camera.nearClipPlane"/>/
        /// <see cref="Camera.farClipPlane"/>から計算される投影行列が決めます。Radialマテリアルの
        /// 頂点シェーダーは距離を圧縮してこの範囲内へ収めますが、Radialではない（変換されていない）
        /// マテリアルは何も圧縮しないため、実距離がカメラの本来のfarを超えた時点でGPUに無条件に
        /// クリップされます。保守Boundsだけを広げても、このGPUクリップは素通りできません。
        /// </para>
        /// <para>
        /// <see cref="Camera.projectionMatrix"/>は<see cref="Camera.cullingMatrix"/>と同じくシリアライズ
        /// されないランタイム専用プロパティです。論理Scene Viewではnear/farも一時同期し、
        /// UnityのCPUカリングがプロパティから作る錐台とGPU投影を一致させます。非論理カメラでは
        /// 従来どおりnear/farプロパティを変更せず、投影行列だけを一時上書きします。
        /// </para>
        /// </summary>
        private static void UpdateClipPlaneOverride(
            Camera camera,
            RadialCamera driver,
            bool synchronizeCameraClipPlanes=false,
            bool includeRadialIdentityBounds=false,
            bool includeSceneContentRequirements=true,
            bool useLogicalFar=false)
        {
            if (camera.orthographic)
            {
                UpdateOrthographicNearClipOverride(
                    camera,
                    driver,
                    synchronizeCameraClipPlanes,
                    includeRadialIdentityBounds,
                    includeSceneContentRequirements);
                return;
            }

            float neededFar;
            bool hasLogicalFar;
            using (OmniPerformanceMarkers.RadialCameraProjectionClipRequirements.Auto())
            {
                neededFar=ResolveProjectionFarRequirement(
                    camera,
                    driver,
                    includeRadialIdentityBounds,
                    includeSceneContentRequirements,
                    out hasLogicalFar);
            }

            float far = camera.farClipPlane;
            float newFar = ResolvePerspectiveRenderFar(camera, driver, neededFar, useLogicalFar && hasLogicalFar);
            if (useLogicalFar && hasLogicalFar)
            {
                newFar = ResolveDepthSharingFar(camera, newFar);
            }

            float newNear;
            using (OmniPerformanceMarkers.RadialCameraProjectionClipNear.Auto())
            {
                newNear = ResolvePerspectiveSafeRenderNear(camera,driver);
            }

            // near/far比がfloat32のMatrix4x4.Perspectiveで退化しない範囲かの最終防波堤です。
            // driverが実際にこのカメラをワープしている（Radial有効）ときだけ適用します。
            // 論理 Far や AdditionalProjectionFarRequirementProvider 由来の値でも比は壊れ得ます。
            // nearを正本として維持し、farだけを縮めます。壊れた投影
            // 行列をUnity/BRGへ渡すと、その1フレームのカリングが両方とも崩れます
            // （near=0.01/far=1,000,000でFar平面法線がゼロベクトルへ丸まりNaN/Infinityになる実測済みの不具合）。
            // driverなしの恒等表示（driverless identity）は写像を挟まないため、この退化は起きません。
            // 実座標頂点を包むために意図的に大きなfarへ拡張する既存の経路（
            // TryGetRadialIdentityFarRequirement等）があり、そちらはRadial用の比制限を受けません。
            bool driverActive = driver != null && driver.enabled;
            // 遠い Point／Spot の照らす範囲のためだけに far が足りない時は、比の上限を光用(2^22)まで緩める。
            // 光以外の理由で far が広がらないよう、far は光の要る奥行きまでに抑える。
            float farNearRatioLimit = RadialProjectionContract.MaxSafeCullingFarNearRatio;
            if (driverActive &&
                TryGetPositionalLightFarRequirement(camera, out float lightFar) &&
                lightFar > newNear * RadialProjectionContract.MaxSafeCullingFarNearRatio)
            {
                farNearRatioLimit = RadialProjectionContract.MaxSafeLightFarNearRatio;
                newFar = Mathf.Min(newFar,
                    Mathf.Max(lightFar, newNear * RadialProjectionContract.MaxSafeCullingFarNearRatio));
            }
            if (driverActive &&
                !RadialProjectionContract.TryCondition(newNear, ref newFar, farNearRatioLimit))
            {
                RadialCameraProjectionOverrides.Restore(camera);
                return;
            }

            // 明示投影は外部の所有物なので、物理カメラのレンズ値で置換しない。
            bool projectionOverrideRequired =
                (newNear!=camera.nearClipPlane||newFar!=far) &&
                (!camera.usePhysicalProperties || RadialCameraProjectionOverrides.HasAutomaticProjection(camera));
            using (OmniPerformanceMarkers.RadialCameraProjectionClipDiagnostics.Auto())
            {
                Omni.Logical.OmniCullingDebug.NoteProjectionClip(
                    camera,neededFar,far,newFar,
                    includeRadialIdentityBounds,s_HasRadialIdentityBounds,
                    projectionOverrideRequired);
            }

            if (!projectionOverrideRequired)
            {
                // near も far も既定の投影行列で足りている。上書きしない。
                using (OmniPerformanceMarkers.RadialCameraProjectionClipApply.Auto())
                {
                    RadialCameraProjectionOverrides.Restore(camera);
                }
                return;
            }

            Matrix4x4 projection = BuildPerspectiveProjection(camera, newNear, newFar);
            using (OmniPerformanceMarkers.RadialCameraProjectionClipApply.Auto())
            {
                if (synchronizeCameraClipPlanes)
                {
                    RadialCameraProjectionOverrides.ApplySynchronized(camera,newNear,newFar,projection);
                }
                else
                {
                    RadialCameraProjectionOverrides.ApplyMatrixOnly(camera,projection);
                }
            }
        }

        /// <summary>1 台の Camera が必要とする、描画用の Far を返します。</summary>
        private static float ResolvePerspectiveRenderFar(
            Camera camera, RadialCamera driver, float neededFar, bool replaceAuthoredFar)
        {
            float far = camera.farClipPlane;
            if (replaceAuthoredFar)
            {
                // URP は投影の錐台を使って影を描く範囲を決めるため、写像後の論理 Far だけでは影が途切れます。
                neededFar = Mathf.Max(neededFar, ResolveUrpShadowFarRequirement(camera));
            }
            float newFar = far;
            if (neededFar>0f&&!float.IsNaN(neededFar)&&!float.IsInfinity(neededFar))
            {
                float requiredFar = Mathf.Min(neededFar, MaxFarClipPlane);
                newFar = replaceAuthoredFar ? requiredFar : Mathf.Max(far, requiredFar);
            }

            // URP は写像前の反射範囲をカメラの錐台で選び、クラスタに登録します。
            // Far の短縮で登録から外れるプローブだけを取り戻します。既に登録される
            // プローブの奥端まで広げると、Oasis のように主光源の影の計算も変わり得ます。
            if (newFar < far && driver != null && driver.enabled &&
                GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline &&
                pipeline.reflectionProbeBlending && pipeline.reflectionProbeAtlas &&
                OmniCameraRenderingPath.TryGetUniversalRenderer(camera, out _, out RenderingMode mode) &&
                mode == RenderingMode.ForwardPlus)
            {
                s_ReflectionProbes ??= UnityEngine.Object.FindObjectsByType<ReflectionProbe>();
                newFar = ResolveReflectionProbeFar(camera, newFar, s_ReflectionProbes);
            }

            // URP の Decal CullingGroup は物理座標の境界球をカメラ投影錐台でカリングします。
            // Far 短縮で画面内の遠距離 DecalProjector が消えないよう、必要な距離だけ戻します。
            if (newFar < far && driver != null && driver.enabled && OmniDecalEntityGuard.DrawsDecals(camera))
            {
                newFar = ResolveDecalProjectorFar(camera, newFar, OmniDecalEntityGuard.CollectProjectors());
            }

            return newFar;
        }

        /// <summary>
        /// 深度を引き継いで比べる Camera どうしで、Far をいちばん遠い値へそろえます。
        /// 深度の値は Far で変わるため、影を描く Camera だけが Far を広げると、同じ位置の面でも前後が入れ替わります。
        /// </summary>
        private static float ResolveDepthSharingFar(Camera camera, float renderFar)
        {
            OmniCameraDepthSampling.CollectDepthSharingCameras(camera, s_DepthSharingCameras);
            foreach (Camera other in s_DepthSharingCameras)
            {
                if (other.orthographic || !other.TryGetComponent(out RadialCamera driver) || !driver.isActiveAndEnabled)
                    continue;

                float neededFar = ResolveProjectionFarRequirement(other, driver, false, true, out bool hasLogicalFar);
                if (hasLogicalFar)
                    renderFar = Mathf.Max(renderFar, ResolvePerspectiveRenderFar(other, driver, neededFar, true));
            }
            s_DepthSharingCameras.Clear();
            return renderFar;
        }

        private static float ResolveUrpShadowFarRequirement(Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline ||
                !(pipeline.supportsMainLightShadows || pipeline.supportsAdditionalLightShadows) ||
                (camera.cameraType != CameraType.SceneView &&
                 camera.TryGetComponent(out UniversalAdditionalCameraData cameraData) && !cameraData.renderShadows))
                return 0f;

            // URP が保存済みの Camera 設定から求める影の有効距離を使います。
            float distance = Mathf.Min(pipeline.shadowDistance, camera.farClipPlane);
            return float.IsFinite(distance) && distance >= camera.nearClipPlane ? distance : 0f;
        }

        /// <summary>
        /// Cameraのfarを必要とする全正本を一度だけ統合します。Scene Renderer由来の集合Boundsは
        /// dirty時にだけ再構築され、Editor補助描画由来の要件は固定個数の純計算です。
        /// </summary>
        private static float ResolveProjectionFarRequirement(
            Camera camera,
            RadialCamera driver,
            bool includeRadialIdentityBounds,
            bool includeSceneContentRequirements,
            out bool hasLogicalFar)
        {
            float neededFar=0.0f;
            // s_UnityBoundsはRadial非対応（未ワープ）コンテンツの実座標バウンドです。driverが
            // 実際にこのカメラをワープしている間、その種のコンテンツはRadialカメラ上で常に
            // 非表示にされる（WarnCompatibilityOnce/NonRadialRendererHidden）ため、混ぜても
            // 救えるものがなく、実距離スケール（1e6m級）の値がnear（写像後の極小値）と組んで
            // Matrix4x4.PerspectiveのF32計算を退化させるだけです。ワープ中は参照しません。
            bool driverActive=driver!=null&&driver.enabled;
            if(includeSceneContentRequirements&&!driverActive)
            {
                EnsureTargetsCollected();
                if(s_HasUnityBounds)
                {
                    Vector3 position=camera.transform.position;
                    neededFar=Mathf.Max(
                        neededFar,
                        (Vector3.Distance(position,s_UnityBounds.center)+
                         s_UnityBounds.extents.magnitude)*FarClipMarginFactor);
                }
            }

            if(includeRadialIdentityBounds &&
               TryGetRadialIdentityFarRequirement(camera,out float identityNeededFar))
            {
                neededFar=Mathf.Max(neededFar,identityNeededFar);
            }

            hasLogicalFar = TryGetRadialFarRequirement(driver, out float radialNeededFar);
            if (hasLogicalFar)
            {
                neededFar=Mathf.Max(neededFar,radialNeededFar);
            }

            // 写像して描く Camera では、Point／Spot の照らす範囲も far に含める。Unity は far より遠い光を culling で捨て、
            // Forward+ の区分けも far までしか作らないので、物理の距離で far より遠い光が照らさなかった(LIGHT-FAR-001)。
            // 物は写像で縮めて far の内側へ描くので、far を広げても物の見え方は変わらない。far は near との比の上限
            // (RadialProjectionContract。光のためだけなら 2^22 まで緩める)で縮められるので、それより遠い光は照らさない
            // (Camera が光の範囲の中なら RadialLightPresentation が平行光として見せる。そうでなければ OmniValidator が警告する)。
            if(driverActive&&TryGetPositionalLightFarRequirement(camera,out float lightNeededFar))
            {
                neededFar=Mathf.Max(neededFar,lightNeededFar);
            }

            float additionalNeededFar=
                AdditionalProjectionFarRequirementProvider?.Invoke(camera) ?? 0.0f;
            if(float.IsFinite(additionalNeededFar)&&additionalNeededFar>0.0f)
            {
                neededFar=Mathf.Max(neededFar,additionalNeededFar);
            }

            return neededFar;
        }

        /// <summary>
        /// driverなしUnity標準表示で、Radial対応Rendererを実Transformのまま描くために必要な
        /// 物理Far Clipを返します。対象全走査はdirty時の既存収集だけで、通常呼出しは
        /// キャッシュ済み集合BoundsからのO(1)計算です。
        /// </summary>
        internal static bool TryGetRadialIdentityFarRequirement(
            Camera camera,out float neededFar)
        {
            neededFar=0.0f;
            if(camera==null||camera.orthographic)
            {
                return false;
            }

            EnsureTargetsCollected();
            if(!s_HasRadialIdentityBounds)
            {
                return false;
            }

            Vector3 cameraPosition=camera.transform.position;
            float candidate=
                (Vector3.Distance(cameraPosition,s_RadialIdentityBounds.center)+
                 s_RadialIdentityBounds.extents.magnitude)*FarClipMarginFactor;
            if(!float.IsFinite(candidate)||!(candidate>0.0f))
            {
                return false;
            }

            neededFar=Mathf.Min(candidate,MaxFarClipPlane);
            return true;
        }

        /// <summary>
        /// 透視投影で、論理 Near 平面より奥の点をハードウェア Near が先に切らない
        /// 描画空間 near を返します。決められない場合は Camera の値をそのまま返します。
        /// </summary>
        /// <remarks>
        /// Smooth Log の写像は Near 近傍でも恒等ではないため、常に解析解を使います。
        /// <see cref="RadialCamera.nearClip"/> が示す論理距離より奥を、四隅でも切らない値です
        /// （画面中央は手前がわずかに切られる方向にずれます）。
        /// </remarks>
        private static float ResolvePerspectiveSafeRenderNear(Camera camera,RadialCamera driver)
        {
            float fallback = camera.nearClipPlane;
            if (driver==null||!driver.enabled)
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            float cosMinAngle;
            bool hasCornerAngle = camera.usePhysicalProperties
                ? TryGetPhysicalPerspectiveCosMinAngle(camera, out cosMinAngle)
                : Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                    camera.fieldOfView, camera.aspect, out cosMinAngle);
            if (!hasCornerAngle)
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            Omni.Logical.Scalar logicalNear = driver.EffectiveNearClip;
            if (!Omni.Logical.NearClipMath.TryGetSafeRenderNear(
                    in settings,logicalNear,cosMinAngle,out float safeRenderNear))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            float candidate=safeRenderNear;
            if (!(candidate>0f)||float.IsNaN(candidate)||float.IsInfinity(candidate))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            // 画面中央の過小クリップ量を測ります（Inspector の Center Under-clip）。
            if (!Omni.Logical.NearClipMath.TryGetCenterUnderClipRatio(
                    in settings,logicalNear,cosMinAngle,out float underClipRatio))
            {
                underClipRatio=0.0f;
            }

            Omni.Logical.OmniCullingDebug.NoteNearClip(
                camera,resolved:true,hardwarePlaneMatches:false,orthographic:false,logicalNear,
                candidate,camera.nearClipPlane,cosMinAngle,underClipRatio);
            return candidate;
        }

        internal static Matrix4x4 BuildPerspectiveProjection(Camera camera, float near, float far)
        {
            if (!camera.usePhysicalProperties)
            {
                return Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, near, far);
            }

            Camera.CalculateProjectionMatrixFromPhysicalProperties(
                out Matrix4x4 projection, camera.focalLength, camera.sensorSize, camera.lensShift,
                near, far, new Camera.GateFitParameters(camera.gateFit, camera.aspect));
            return projection;
        }

        internal static bool TryGetPhysicalPerspectiveCosMinAngle(Camera camera, out float cosMinAngle)
        {
            Matrix4x4 projection = BuildPerspectiveProjection(camera, camera.nearClipPlane, camera.farClipPlane);
            // NDC の両端を視線の傾きへ戻し、光軸から最も離れる非対称錐台の隅を求める。
            float horizontal = (1f + Mathf.Abs(projection.m02)) / Mathf.Abs(projection.m00);
            float vertical = (1f + Mathf.Abs(projection.m12)) / Mathf.Abs(projection.m11);
            cosMinAngle = 1f / Mathf.Sqrt(1f + horizontal * horizontal + vertical * vertical);
            return float.IsFinite(cosMinAngle) && cosMinAngle > 0f && cosMinAngle <= 1f;
        }

        /// <summary>論理 Near Clip を解決できなかったことを記録します。</summary>
        private static void NoteUnresolvedNearClip(Camera camera,bool orthographic)
        {
            Omni.Logical.OmniCullingDebug.NoteNearClip(
                camera,resolved:false,hardwarePlaneMatches:false,orthographic,
                logicalNear:Omni.Logical.Scalar.Zero,
                renderNear:camera!=null?camera.nearClipPlane:0.0f,
                cameraNear:camera!=null?camera.nearClipPlane:0.0f,
                cosMinAngle:0.0f,centerUnderClipRatio:0.0f);
        }

        /// <summary>
        /// 平行投影カメラへ論理 Near 平面を適用します。
        /// </summary>
        /// <remarks>
        /// 平行投影では放射ワープが恒等（<c>identity</c> 分岐）なので、描画座標＝実座標です。
        /// したがって論理 Near 平面はそのまま投影行列の near になります。写像を挟まないため
        /// 中央も四隅も厳密に同一平面で、安全 near の補正も要りません。
        /// <para>
        /// 論理Scene Viewでは <see cref="Camera.nearClipPlane"/> / farClipPlane も一時同期し、
        /// 描画後に元の値へ戻します。非論理カメラは従来どおりプロパティを変更しません。
        /// </para>
        /// </remarks>
        private static void UpdateOrthographicNearClipOverride(
            Camera camera,
            RadialCamera driver,
            bool synchronizeCameraClipPlanes=false,
            bool includeRadialIdentityBounds=false,
            bool includeSceneContentRequirements=true)
        {
            float near=camera.nearClipPlane;
            bool resolvedNear=false;
            if(driver!=null&&driver.enabled&&!camera.usePhysicalProperties)
            {
                Omni.Logical.Scalar logicalNear=driver.EffectiveNearClip;
                if(logicalNear.TryToFloat(out float candidateNear)&&
                   candidateNear>0.0f&&float.IsFinite(candidateNear))
                {
                    near=candidateNear;
                    resolvedNear=true;
                    // 平行投影は写像を挟まないので、四隅でも中央でも同じ平面です。
                    Omni.Logical.NearClipMath.TryGetOrthographicCosMinAngle(
                        logicalNear,camera.orthographicSize,camera.aspect,out float cosMinAngle);
                    Omni.Logical.OmniCullingDebug.NoteNearClip(
                        camera,resolved:true,hardwarePlaneMatches:true,orthographic:true,
                        logicalNear,near,camera.nearClipPlane,cosMinAngle,
                        centerUnderClipRatio:0.0f);
                }
            }

            if(!resolvedNear)
            {
                NoteUnresolvedNearClip(camera,orthographic:true);
            }

            float neededFar;
            using(OmniPerformanceMarkers.RadialCameraProjectionClipRequirements.Auto())
            {
                neededFar=ResolveProjectionFarRequirement(
                    camera,
                    driver,
                    includeRadialIdentityBounds,
                    includeSceneContentRequirements,
                    out _);
            }

            float far=camera.farClipPlane;
            float newFar=far;
            if(neededFar>0.0f&&float.IsFinite(neededFar))
            {
                newFar=Mathf.Max(far,Mathf.Min(neededFar,MaxFarClipPlane));
            }

            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight*camera.aspect;
            if (!(near>0f)||float.IsNaN(near)||float.IsInfinity(near)||
                !(newFar>near)||!(halfHeight>0f)||!(halfWidth>0f))
            {
                RadialCameraProjectionOverrides.Restore(camera);
                return;
            }

            bool projectionOverrideRequired=
                near!=camera.nearClipPlane||newFar>far;
            Omni.Logical.OmniCullingDebug.NoteProjectionClip(
                camera,neededFar,far,newFar,
                includeRadialIdentityBounds,s_HasRadialIdentityBounds,
                projectionOverrideRequired);
            if(!projectionOverrideRequired)
            {
                RadialCameraProjectionOverrides.Restore(camera);
                return;
            }

            Matrix4x4 projection = Matrix4x4.Ortho(
                -halfWidth,halfWidth,-halfHeight,halfHeight,near,newFar);
            if (synchronizeCameraClipPlanes)
            {
                RadialCameraProjectionOverrides.ApplySynchronized(camera,near,newFar,projection);
            }
            else
            {
                RadialCameraProjectionOverrides.ApplyMatrixOnly(camera,projection);
            }
        }

        /// <summary>論理Far Clipを描画空間へ写した実クリップfar要求を返します。</summary>
        public static bool TryGetRadialFarRequirement(RadialCamera driver,out float neededFar)
        {
            neededFar=0f;
            if (driver==null||!driver.enabled)
            {
                return false;
            }

            RadialSettings settings=RadialSettings.FromDriver(driver);
            if (!settings.TryMapDistance(
                    settings.FarClip,out float mappedFar))
            {
                return false;
            }

            float candidate=mappedFar*FarClipMarginFactor;
            if (!float.IsFinite(candidate)||candidate<=0.0f)
            {
                return false;
            }

            neededFar=Mathf.Min(candidate,MaxFarClipPlane);
            return true;
        }

        // Scene View は Edit Mode 中トリガーがあったときだけ再描画されるため、dirty 化の
        // たびに（初回スキャン結果を含め）明示的に再描画要求して表示反映を保証します。
        private static void RepaintSceneViewsInEditMode()
        {
#if UNITY_EDITOR
            if (UnityEditor.EditorApplication.isPlaying)
            {
                return;
            }

            ScheduleDeferredRepaint();
#endif
        }

        /// <summary>別描画backendの所有権遷移をScene Viewへ反映します。</summary>
        internal static void RequestSceneViewRepaint() => RepaintSceneViewsInEditMode();

#if UNITY_EDITOR
        private static bool s_DeferredRepaintPending;

        // 連続する dirty 化（シーン読込中の hierarchyChanged 連発等）を 1 回の再描画へ束ね、
        // 読み込み完了後（次の Editor 更新）に確実に再描画要求します。
        private static void ScheduleDeferredRepaint()
        {
            if (s_DeferredRepaintPending)
            {
                return;
            }

            s_DeferredRepaintPending = true;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                s_DeferredRepaintPending = false;
                UnityEditor.SceneView.RepaintAll();
            };
        }
#endif
    }
}
