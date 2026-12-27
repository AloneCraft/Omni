using System;
using System.Collections.Generic;
using Omni.Rendering.Radial;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;
using Aabb = Omni.Logical.Aabb;
using Position3 = Omni.Logical.Position3;
using RenderPose = Omni.Logical.RenderPose;
using Vector3 = UnityEngine.Vector3;

[assembly: Omni.OmniRuntimeShaderLookup("Hidden/Universal Render Pipeline/CopyDepth", "外部の描画を重ねた後に、深度を写し直す")]

namespace Omni
{
    /// <summary>外部描画が色と深度を提出するカメラ描画段階です。</summary>
    [Flags]
    public enum ExternalDrawStage
    {
        /// <summary>深度と、描画先が利用可能な場合は法線を提出します。</summary>
        DepthNormals = 1,

        /// <summary>不透明な色と、その面の深度を提出します。</summary>
        OpaqueColor = 2,
    }

    /// <summary>外部描画が対応する投影方式です。</summary>
    [Flags]
    public enum ExternalDrawProjection
    {
        /// <summary>対数変形を使わない表示です。</summary>
        Standard = 1,

        /// <summary>Omni の対数変形を使う表示です。</summary>
        Radial = 2,
    }

    /// <summary>外部描画の所有者、位置、カリング範囲と描画能力です。</summary>
    public readonly struct ExternalDrawSettings
    {
        /// <summary>描画を所有する Unity オブジェクトです。</summary>
        public UnityEngine.Object Owner { get; }
        /// <summary>対象の Logical ワールド姿勢です。</summary>
        public RenderPose Pose { get; }
        /// <summary>変位を含む描画範囲の Logical ワールド AABB です。</summary>
        public Aabb Bounds { get; }
        /// <summary>ビューのカリングマスクに使う Unity レイヤー番号です。</summary>
        public int Layer { get; }
        /// <summary>対象が提出するカメラ描画段階です。</summary>
        public ExternalDrawStage Stages { get; }
        /// <summary>対象が正しく描ける投影方式です。</summary>
        public ExternalDrawProjection Projections { get; }

        /// <param name="owner">描画を所有する生存中の Unity オブジェクトです。</param>
        /// <param name="pose">描画対象の Logical ワールド姿勢です。</param>
        /// <param name="bounds">変位後の形全体を含む Logical ワールド AABB です。</param>
        /// <param name="layer">カメラのカリングマスクに使う Unity レイヤー番号です。</param>
        /// <param name="stages">描画を提出する段階です。</param>
        /// <param name="projections">正しく描ける投影方式です。</param>
        public ExternalDrawSettings(
            UnityEngine.Object owner, in RenderPose pose, in Aabb bounds, int layer,
            ExternalDrawStage stages, ExternalDrawProjection projections)
        {
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if ((uint)layer >= 32)
                throw new ArgumentOutOfRangeException(nameof(layer));
            if (stages == 0 || (stages & ~(ExternalDrawStage.DepthNormals | ExternalDrawStage.OpaqueColor)) != 0)
                throw new ArgumentOutOfRangeException(nameof(stages));
            if (projections == 0 || (projections & ~(ExternalDrawProjection.Standard | ExternalDrawProjection.Radial)) != 0)
                throw new ArgumentOutOfRangeException(nameof(projections));
            if (!RenderPose.TryCreate(in pose.Position, in pose.Basis, pose.PrecisionGuaranteed, out _))
                throw new ArgumentOutOfRangeException(nameof(pose));
            if (!bounds.TryGetMinimum(out _) || !bounds.TryGetMaximum(out _))
                throw new ArgumentOutOfRangeException(nameof(bounds));

            Owner = owner;
            Pose = pose;
            Bounds = bounds;
            Layer = layer;
            Stages = stages;
            Projections = projections;
        }
    }

    /// <summary>許可された一回の描画で使用するカメラ・対象・描画先です。</summary>
    public readonly struct ExternalDrawContext
    {
        /// <summary>描画中のカメラです。</summary>
        public Camera Camera { get; }
        /// <summary>カメラの描画準備で確定した Logical と GPU の投影値です。</summary>
        public ViewSnapshot View { get; }
        /// <summary>このビューの描画準備で確定した登録内容です。</summary>
        public ExternalDrawSettings Settings { get; }
        /// <summary>現在の提出段階です。</summary>
        public ExternalDrawStage Stage { get; }
        /// <summary>深度・法線段階で法線の描画先を使える場合は true です。</summary>
        public bool WritesNormals { get; }

        /// <summary>呼び出し中だけ有効な描画命令の提出先です。</summary>
        public RasterCommandBuffer Commands { get; }

        internal ExternalDrawContext(
            Camera camera, in ViewSnapshot view, in ExternalDrawSettings settings,
            ExternalDrawStage stage, bool writesNormals, RasterCommandBuffer commands)
        {
            Camera = camera;
            View = view;
            Settings = settings;
            Stage = stage;
            WritesNormals = writesNormals;
            Commands = commands;
        }
    }

    /// <summary>登録した外部描画を更新・解除します。メインスレッドから使用します。</summary>
    public sealed class ExternalDrawRegistration : IDisposable
    {
        internal ExternalDrawSettings Settings { get; private set; }
        internal Action<ExternalDrawContext> Draw { get; private set; }
        internal bool IsActive => Draw != null && Settings.Owner != null;

        internal ExternalDrawRegistration(in ExternalDrawSettings settings, Action<ExternalDrawContext> draw)
        {
            Settings = settings;
            Draw = draw;
        }

        /// <summary>次のビューの描画準備に使う設定を更新します。所有者は登録時と同じものを渡します。</summary>
        public void Update(in ExternalDrawSettings settings)
        {
            if (!IsActive)
                throw new ObjectDisposedException(nameof(ExternalDrawRegistration));
            if (settings.Owner != Settings.Owner)
                throw new ArgumentException("外部描画の所有者を変更するには再登録してください。", nameof(settings));

            Settings = settings;
        }

        /// <summary>今後の描画を取り消します。すでに GPU が参照する資源は、その使用終了まで保持してください。</summary>
        public void Dispose()
        {
            if (Draw == null)
                return;

            Draw = null;
            ExternalDrawPaths.Unregister(this);
        }
    }

    public static partial class ExternalDrawPaths
    {
        private static readonly List<ExternalDrawRegistration> s_ManagedDraws = new();
        private static IDisposable s_ManagedRequirements;
        private static readonly ManagedPass s_DepthNormals = new(ExternalDrawStage.DepthNormals);
        private static readonly ManagedPass s_OpaqueColor = new(ExternalDrawStage.OpaqueColor);

        /// <summary>Omni がカメラと描画段階を選ぶ外部描画を登録します。</summary>
        /// <param name="settings">所有者、保守的な描画範囲、対応段階と投影方式です。</param>
        /// <param name="draw">許可された描画段階で命令を記録する処理です。null は受け付けません。</param>
        public static ExternalDrawRegistration Register(in ExternalDrawSettings settings, Action<ExternalDrawContext> draw)
        {
            if (settings.Owner == null)
                throw new ArgumentException("外部描画には生存中の所有者が必要です。", nameof(settings));
            if (draw == null)
                throw new ArgumentNullException(nameof(draw));

            var registration = new ExternalDrawRegistration(in settings, draw);
            if (s_ManagedDraws.Count == 0)
            {
                s_ManagedRequirements = Register(() => ExternalDrawRequirements.SceneViewContent);
                RenderPipelineManager.beginCameraRendering += ScheduleManagedDraws;
            }

            s_ManagedDraws.Add(registration);
            return registration;
        }

        internal static void Unregister(ExternalDrawRegistration registration)
        {
            s_ManagedDraws.Remove(registration);
            if (s_ManagedDraws.Count != 0)
                return;

            RenderPipelineManager.beginCameraRendering -= ScheduleManagedDraws;
            s_ManagedRequirements?.Dispose();
            s_ManagedRequirements = null;
        }

        private static void ScheduleManagedDraws(ScriptableRenderContext _, Camera camera)
        {
            if (camera == null || (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) ||
                SuppressesComparisonTargets(camera) ||
                !OmniCameraRenderingPath.TryGetUniversalRenderer(camera, out ScriptableRenderer renderer, out RenderingMode mode) ||
                (mode != RenderingMode.Forward && mode != RenderingMode.ForwardPlus))
            {
                return;
            }

            ExternalDrawStage stages = 0;
            for (int index = s_ManagedDraws.Count - 1; index >= 0; index--)
            {
                ExternalDrawRegistration registration = s_ManagedDraws[index];
                if (!registration.IsActive)
                {
                    registration.Dispose();
                    continue;
                }

                stages |= registration.Settings.Stages;
            }

            if ((stages & ExternalDrawStage.DepthNormals) != 0)
                renderer.EnqueuePass(s_DepthNormals);
            if ((stages & ExternalDrawStage.OpaqueColor) != 0)
                renderer.EnqueuePass(s_OpaqueColor);
        }

        private readonly struct ManagedDraw
        {
            internal readonly ExternalDrawRegistration Registration;
            internal readonly ExternalDrawSettings Settings;

            internal ManagedDraw(ExternalDrawRegistration registration)
            {
                Registration = registration;
                Settings = registration.Settings;
            }
        }

        /// <summary>同じビューの複数段階で、同じ登録内容と投影を使うためのスナップショットです。</summary>
        private sealed class ManagedView : ContextItem
        {
            internal readonly List<ManagedDraw> Draws = new();
            internal ViewSnapshot Snapshot;
            private bool m_Captured;
            private readonly Plane[] m_Planes = new Plane[6];
            private bool m_HasPlanes;

            public override void Reset()
            {
                m_Captured = false;
                m_HasPlanes = false;
                Draws.Clear();
                Snapshot = default;
            }

            internal void Capture(Camera camera)
            {
                if (m_Captured)
                    return;

                m_Captured = true;
                if (SuppressesComparisonTargets(camera) ||
                    !RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out Snapshot))
                    return;

                ExternalDrawProjection projection = Snapshot.IsRadialActive
                    ? ExternalDrawProjection.Radial : ExternalDrawProjection.Standard;
                GeometryUtility.CalculateFrustumPlanes(camera.cullingMatrix, m_Planes);
                m_HasPlanes = Array.TrueForAll(m_Planes, static plane =>
                    float.IsFinite(plane.distance) && float.IsFinite(plane.normal.sqrMagnitude) &&
                    plane.normal.sqrMagnitude > 0.0f);
                foreach (ExternalDrawRegistration registration in s_ManagedDraws)
                {
                    var draw = new ManagedDraw(registration);
                    if (registration.IsActive && (draw.Settings.Projections & projection) != 0 &&
                        (camera.cullingMask & (1 << draw.Settings.Layer)) != 0 &&
                        IsVisible(camera, in Snapshot, draw.Settings.Bounds))
                    {
                        Draws.Add(draw);
                    }
                }
            }

            private bool IsVisible(Camera camera, in ViewSnapshot view, in Aabb bounds)
            {
                if (view.IsRadialActive)
                {
                    if (RadialShellPolicy.TryClassifyBounds(in view, in bounds, out var near, out var far) &&
                        (near == RadialShellRelation.Less || far == RadialShellRelation.Greater))
                        return false;

                    // 観察カメラでは物理の Eye とワープ中心が異なるため、自己中心用の箱で除外しません。
                    return !m_HasPlanes || !view.IsCullingDataUsable || !view.IsEyeAtWarpCenter ||
                        !RadialCullingBoundsBuilder.TryBuild(in bounds, in view.WarpCenter, camera.transform.position,
                            in view.Settings, includeUnwarpedCullingVolume: true, out var mapped) ||
                        GeometryUtility.TestPlanesAABB(m_Planes, mapped.WorldBounds);
                }

                if (!m_HasPlanes || view.IsFailOpen || !view.Frustum.IsValid ||
                    !Position3.TryDifference(bounds.Center, view.Eye, out Omni.Logical.Vector3 relative) ||
                    !relative.TryToFloat3(out var center) || !bounds.Extents.TryToFloat3(out var extents))
                {
                    return true;
                }

                Vector3 physicalCenter = camera.transform.position + new Vector3(center.x, center.y, center.z);
                Vector3 physicalExtents = new(extents.x, extents.y, extents.z);
                if (!float.IsFinite(physicalCenter.sqrMagnitude) || !float.IsFinite(physicalExtents.sqrMagnitude))
                    return true;

                // 有限の描画境界で丸めた分を含めてから、Unity が使うカリング行列と照合します。
                float padding = 0.001f + 0.00001f * (physicalCenter.magnitude + physicalExtents.magnitude);
                var physicalBounds = new Bounds(physicalCenter, 2.0f * (physicalExtents + Vector3.one * padding));
                return GeometryUtility.TestPlanesAABB(m_Planes, physicalBounds);
            }
        }

        /// <summary>対応するカメラ描画段階に外部の命令を提出する URP パスです。</summary>
        private sealed class ManagedPass : ScriptableRenderPass
        {
            private sealed class PassData
            {
                internal Camera Camera;
                internal ManagedView View;
                internal ExternalDrawStage Stage;
                internal bool Normals;
            }

            private readonly ExternalDrawStage m_Stage;
            private readonly ProfilingSampler m_Sampler;
            private CopyDepthPass m_CopyDepth;

            internal ManagedPass(ExternalDrawStage stage)
            {
                m_Stage = stage;
                renderPassEvent = stage == ExternalDrawStage.DepthNormals
                    ? RenderPassEvent.AfterRenderingPrePasses
                    : RenderPassEvent.AfterRenderingOpaques;
                m_Sampler = new ProfilingSampler(stage == ExternalDrawStage.DepthNormals
                    ? "Omni External Depth Normals" : "Omni External Opaque Color");
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                Camera camera = frameData.Get<UniversalCameraData>().camera;
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                ManagedView view = frameData.GetOrCreate<ManagedView>();
                view.Capture(camera);
                bool depthStage = m_Stage == ExternalDrawStage.DepthNormals;
                if (!resources.activeDepthTexture.IsValid() || (!depthStage && !resources.activeColorTexture.IsValid()) ||
                    !view.Draws.Exists(HasStage))
                {
                    return;
                }

                using (var builder = renderGraph.AddRasterRenderPass<PassData>(m_Sampler.name, out var data, m_Sampler))
                {
                    data.Camera = camera;
                    data.View = view;
                    data.Stage = m_Stage;
                    data.Normals = depthStage && resources.cameraNormalsTexture.IsValid();
                    if (data.Normals)
                        builder.SetRenderAttachment(resources.cameraNormalsTexture, 0, AccessFlags.Write);
                    if (!depthStage)
                        builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.Write);

                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (PassData pass, RasterGraphContext context) => Draw(pass, context.cmd));
                }

                if (resources.cameraDepthTexture.IsValid() && resources.cameraDepthTexture != resources.activeDepthTexture)
                {
                    if (m_CopyDepth == null && Shader.Find("Hidden/Universal Render Pipeline/CopyDepth") is Shader shader)
                        m_CopyDepth = new CopyDepthPass(renderPassEvent, shader);

                    m_CopyDepth?.Render(renderGraph, frameData, resources.cameraDepthTexture,
                        resources.activeDepthTexture, true, "Omni External Camera Depth Sync");
                }
            }

            private bool HasStage(ManagedDraw draw) =>
                draw.Registration.IsActive && (draw.Settings.Stages & m_Stage) != 0;

            private static void Draw(PassData pass, RasterCommandBuffer commands)
            {
                foreach (ManagedDraw draw in pass.View.Draws)
                {
                    if (!draw.Registration.IsActive || (draw.Settings.Stages & pass.Stage) == 0)
                        continue;

                    try
                    {
                        draw.Registration.Draw(new ExternalDrawContext(
                            pass.Camera, in pass.View.Snapshot, in draw.Settings, pass.Stage, pass.Normals, commands));
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception, draw.Settings.Owner);
                        draw.Registration.Dispose();
                    }
                }
            }
        }
    }
}
