using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>
    /// サンプルSceneのScene Viewだけに、Editor専用の実Entity展示プレビューを投入します。
    /// </summary>
    [InitializeOnLoad]
    internal static class DotsRadialSceneViewPreviewPass
    {
        private static readonly List<DotsRadialSceneViewExhibit> s_Exhibits = new(15);
        private static readonly DrawPass s_OpaquePass = new(false);
        private static readonly DrawPass s_TransparentPass = new(true);

        static DotsRadialSceneViewPreviewPass()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            AssemblyReloadEvents.beforeAssemblyReload += Release;
            EditorApplication.quitting += Release;
        }

        private static void OnBeginCameraRendering(
            ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
            {
                return;
            }

            Scene activeScene = SceneManager.GetActiveScene();
            s_Exhibits.Clear();
            if (activeScene.path == DotsRadialSampleBuilder.ThreeDimensionalScenePath)
            {
                DotsRadialBootstrap owner = FindActiveOwner<DotsRadialBootstrap>(activeScene);
                if (owner != null && owner.isActiveAndEnabled &&
                    owner.gameObject.scene == activeScene)
                {
                    owner.CollectSceneViewExhibits(s_Exhibits);
                }
            }

            // 同じ可視Scene／Layer条件をカラーと選択BRGへ渡す。Prefab Stage等で
            // CameraがScene maskを限定しているとき、色だけ見えて選べない状態を防ぐ。
            ulong cameraSceneMask = camera.overrideSceneCullingMask;
            if ((camera.cullingMask & 1) == 0)
            {
                s_Exhibits.Clear();
            }
            else if (cameraSceneMask != 0UL)
            {
                s_Exhibits.RemoveAll(exhibit =>
                    exhibit.SceneCullingMask != 0UL &&
                    (exhibit.SceneCullingMask & cameraSceneMask) == 0UL);
            }

            if (s_Exhibits.Count == 0)
            {
                DotsRadialSelectionOnlyBrg.DeactivateCamera(camera, "noVisibleExhibits");
                return;
            }

            ScriptableRenderer renderer = pipeline.scriptableRenderer;
            if (renderer == null)
            {
                DotsRadialSelectionOnlyBrg.DeactivateCamera(camera, "noRenderer");
                return;
            }

            // カラーと選択は同じEntity snapshotとMeshを読む。選択BRGは
            // Picking/Outlineだけに応答し、通常Cameraの色drawを増やさない。
            DotsRadialSelectionOnlyBrg.RefreshForCamera(camera, s_Exhibits);

            DotsRadialSceneViewExhibit[] snapshot = s_Exhibits.ToArray();
            s_OpaquePass.SetExhibits(snapshot, camera);
            renderer.EnqueuePass(s_OpaquePass);
            s_TransparentPass.SetExhibits(snapshot, camera);
            renderer.EnqueuePass(s_TransparentPass);
        }

        private static T FindActiveOwner<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T owner = root.GetComponentInChildren<T>(false);
                if (owner != null)
                {
                    return owner;
                }
            }

            return null;
        }

        private static void Release()
        {
            DotsRadialSelectionOnlyBrg.Release();
        }

        private sealed class DrawPass : ScriptableRenderPass
        {
            private sealed class DrawItem
            {
                internal Mesh Mesh;
                internal Material Material;
                internal int PassIndex;
                internal MaterialPropertyBlock PropertyBlock;
                internal Matrix4x4 Matrix;
            }

            private sealed class PassData
            {
                internal DrawItem[] Items;
                internal Vector4[] CameraPacket;
            }

            private static readonly int RadialScaleId = Shader.PropertyToID("_RadialGlobal_RadialScale");
            private static readonly int ModeId = Shader.PropertyToID("_RadialGlobal_Mode");
            private static readonly int LinearRadiusId = Shader.PropertyToID("_RadialGlobal_LinearRadius");
            private static readonly int Log2ViewScaleId = Shader.PropertyToID("_RadialGlobal_Log2ViewScale");
            private static readonly int EyeRelativeId = Shader.PropertyToID("_RadialGlobal_EyeRelative");
            private static readonly int EyeRelativeExponentId = Shader.PropertyToID("_RadialGlobal_EyeRelativeExponent");
            private static readonly int ViewRow0Id = Shader.PropertyToID("_RadialGlobal_ViewRow0");
            private static readonly int ViewRow1Id = Shader.PropertyToID("_RadialGlobal_ViewRow1");
            private static readonly int ViewRow2Id = Shader.PropertyToID("_RadialGlobal_ViewRow2");

            private readonly bool m_Transparent;
            private DotsRadialSceneViewExhibit[] m_Exhibits = Array.Empty<DotsRadialSceneViewExhibit>();
            private Camera m_Camera;

            internal DrawPass(bool transparent)
            {
                m_Transparent = transparent;
                renderPassEvent = transparent
                    ? RenderPassEvent.AfterRenderingTransparents
                    : RenderPassEvent.AfterRenderingOpaques;
                profilingSampler = new ProfilingSampler(transparent
                    ? "DOTS Radial Scene View Transparent"
                    : "DOTS Radial Scene View Opaque");
            }

            internal void SetExhibits(
                DotsRadialSceneViewExhibit[] exhibits,
                Camera camera)
            {
                m_Exhibits = exhibits;
                m_Camera = camera;
            }

            public override void RecordRenderGraph(
                RenderGraph renderGraph, ContextContainer frameData)
            {
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                if (!resources.activeColorTexture.IsValid() ||
                    m_Exhibits.Length == 0 || m_Camera == null)
                {
                    return;
                }

                var cameraPacket = new Vector4[Omni.Editor.Overlay
                    .OmniSceneViewCameraPacketBridge.VectorCount];
                if (!Omni.Editor.Overlay.OmniSceneViewCameraPacketBridge.TryCopy(
                        m_Camera, cameraPacket))
                {
                    return;
                }

                bool radial = cameraPacket[0].x > 0.5f;
                Omni.Logical.Position3 logicalCenter = Omni.Logical.Position3.Zero;
                if (radial &&
                    !Omni.Editor.Overlay.OmniSceneViewCameraPacketBridge
                        .TryGetLogicalCenter(m_Camera, out logicalCenter))
                {
                    return;
                }

                var items = new List<DrawItem>(m_Exhibits.Length);
                foreach (DotsRadialSceneViewExhibit exhibit in m_Exhibits)
                {
                    if (exhibit.World == null || !exhibit.World.IsCreated ||
                        !exhibit.World.EntityManager.Exists(exhibit.Entity))
                    {
                        continue;
                    }

                    Material material = exhibit.Material;
                    Mesh mesh = exhibit.Mesh;
                    if (material == null || mesh == null ||
                        (material.renderQueue >= (int)RenderQueue.Transparent) != m_Transparent)
                    {
                        continue;
                    }

                    var block = new MaterialPropertyBlock();
                    Matrix4x4 matrix;
                    if (radial)
                    {
                        // Generated URP Materials may carry their own values for the
                        // legacy non-DOTS uniforms. Bind the same Camera packet per
                        // draw as well as on the RenderGraph command buffer.
                        if (!DotsRadialPacketUtility.TryWriteCameraRelativePropertyBlock(
                                block,
                                in exhibit.Pose.Position,
                                in exhibit.Pose.Basis,
                                in logicalCenter,
                                cameraPacket[0],
                                cameraPacket[1],
                                cameraPacket[2],
                                cameraPacket[4],
                                cameraPacket[5],
                                cameraPacket[6],
                                out matrix))
                        {
                            continue;
                        }
                    }
                    else
                    {
                        if (!DotsRadialPacketUtility.TryCreateFiniteMatrix(
                                in exhibit.Pose.Position,
                                in exhibit.Pose.Basis,
                                out matrix))
                        {
                            continue;
                        }

                        block.SetFloat("_RadialGlobal_UseRadialTransform", 0f);
                        DotsRadialPacketUtility.WriteRendererEquivalentLighting(block);
                    }
                    items.Add(new DrawItem
                    {
                        Mesh = mesh,
                        Material = material,
                        PassIndex = exhibit.PassIndex,
                        PropertyBlock = block,
                        Matrix = matrix,
                    });
                }

                if (items.Count == 0)
                {
                    return;
                }

                using (var builder = renderGraph.AddRasterRenderPass<PassData>(
                           m_Transparent
                               ? "DOTS Radial Scene View Transparent"
                               : "DOTS Radial Scene View Opaque",
                           out PassData passData, profilingSampler))
                {
                    passData.Items = items.ToArray();
                    passData.CameraPacket = cameraPacket;
                    builder.SetRenderAttachment(
                        resources.activeColorTexture, 0, AccessFlags.Write);
                    if (resources.activeDepthTexture.IsValid())
                    {
                        builder.SetRenderAttachmentDepth(
                            resources.activeDepthTexture, AccessFlags.ReadWrite);
                    }
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (PassData data, RasterGraphContext graphContext) =>
                    {
                        // Original 3D Materials use the non-DOTS precise branch. Its
                        // warp parameters are plain shader globals, so the Scene View
                        // pass must bind this Camera's packet immediately before draw.
                        Vector4[] packet = data.CameraPacket;
                        if (packet[0].x > 0.5f)
                        {
                            Vector4 curve = packet[1];
                            Vector4 eye = packet[2];
                            graphContext.cmd.SetGlobalFloat(RadialScaleId, curve.x);
                            graphContext.cmd.SetGlobalFloat(ModeId, curve.y);
                            graphContext.cmd.SetGlobalFloat(LinearRadiusId, curve.z);
                            graphContext.cmd.SetGlobalFloat(Log2ViewScaleId, curve.w);
                            graphContext.cmd.SetGlobalVector(EyeRelativeId,
                                new Vector4(eye.x, eye.y, eye.z, packet[0].z));
                            graphContext.cmd.SetGlobalFloat(EyeRelativeExponentId, eye.w);
                            graphContext.cmd.SetGlobalVector(ViewRow0Id, packet[4]);
                            graphContext.cmd.SetGlobalVector(ViewRow1Id, packet[5]);
                            graphContext.cmd.SetGlobalVector(ViewRow2Id, packet[6]);
                        }

                        foreach (DrawItem item in data.Items)
                        {
                            if (item.PassIndex >= 0)
                            {
                                graphContext.cmd.DrawMesh(
                                    item.Mesh, item.Matrix,
                                    item.Material, 0, item.PassIndex,
                                    item.PropertyBlock);
                            }
                        }
                    });
                }
            }
        }
    }
}
