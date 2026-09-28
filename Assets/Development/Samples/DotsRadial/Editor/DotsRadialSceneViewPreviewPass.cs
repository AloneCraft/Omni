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
    /// 2DはRenderer2Dの照明結果ではなく、中立色の位置・形状プレビューです。
    /// </summary>
    [InitializeOnLoad]
    internal static class DotsRadialSceneViewPreviewPass
    {
        private const string PreviewShaderName =
            "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit";
        private static readonly List<DotsRadialSceneViewExhibit> s_Exhibits = new(15);
        private static readonly DrawPass s_OpaquePass = new(false);
        private static readonly DrawPass s_TransparentPass = new(true);
        private static Material s_TwoDimensionalMaterial;
        private static bool s_ReportedMissingShader;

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
            else if (activeScene.path == DotsRadialSampleBuilder.TwoDimensionalScenePath)
            {
                DotsRadial2DBootstrap owner = FindActiveOwner<DotsRadial2DBootstrap>(activeScene);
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

            Material previewMaterial = s_Exhibits[0].IsTwoDimensional
                ? GetTwoDimensionalMaterial()
                : null;
            if (s_Exhibits[0].IsTwoDimensional && previewMaterial == null)
            {
                DotsRadialSelectionOnlyBrg.DeactivateCamera(camera, "noPreviewMaterial");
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
            s_OpaquePass.SetExhibits(snapshot, previewMaterial, camera);
            renderer.EnqueuePass(s_OpaquePass);
            if (!snapshot[0].IsTwoDimensional)
            {
                s_TransparentPass.SetExhibits(snapshot, null, camera);
                renderer.EnqueuePass(s_TransparentPass);
            }
        }

        private static Material GetTwoDimensionalMaterial()
        {
            if (s_TwoDimensionalMaterial != null)
            {
                return s_TwoDimensionalMaterial;
            }

            Shader shader = Shader.Find(PreviewShaderName);
            if (shader == null)
            {
                if (!s_ReportedMissingShader)
                {
                    Debug.LogWarning("DOTS Radial Scene View preview: Radial Unlit shader is unavailable.");
                    s_ReportedMissingShader = true;
                }
                return null;
            }

            s_TwoDimensionalMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                name = "DOTS Radial 2D Scene View Preview",
            };
            s_TwoDimensionalMaterial.SetFloat("_Cull", 0f);
            s_TwoDimensionalMaterial.SetFloat("_ZWrite", 1f);
            if (s_TwoDimensionalMaterial.FindPass("Unlit") < 0)
            {
                UnityEngine.Object.DestroyImmediate(s_TwoDimensionalMaterial);
                s_TwoDimensionalMaterial = null;
                if (!s_ReportedMissingShader)
                {
                    Debug.LogWarning("DOTS Radial Scene View preview: Unlit pass is unavailable.");
                    s_ReportedMissingShader = true;
                }
            }
            return s_TwoDimensionalMaterial;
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
            if (s_TwoDimensionalMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(s_TwoDimensionalMaterial);
                s_TwoDimensionalMaterial = null;
            }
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
            private Material m_TwoDimensionalMaterial;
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
                Material twoDimensionalMaterial,
                Camera camera)
            {
                m_Exhibits = exhibits;
                m_TwoDimensionalMaterial = twoDimensionalMaterial;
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

                    Material material = exhibit.IsTwoDimensional
                        ? m_TwoDimensionalMaterial
                        : exhibit.Material;
                    Mesh mesh = exhibit.IsSpriteMask
                        ? DotsRadialSelectionOnlyBrg.SpriteMaskMarkerMesh
                        : exhibit.Mesh;
                    if (material == null || mesh == null ||
                        (!exhibit.IsTwoDimensional &&
                         (material.renderQueue >= (int)RenderQueue.Transparent) != m_Transparent))
                    {
                        continue;
                    }

                    var block = new MaterialPropertyBlock();
                    Matrix4x4 matrix;
                    if (radial)
                    {
                        if (!Omni.Logical.RenderPose.TryCreate(
                                exhibit.Pose.Position,
                                exhibit.Pose.Basis,
                                true,
                                out Omni.Logical.RenderPose pose) ||
                            !Omni.Rendering.Radial.DrawTransform.TryCreate(
                                logicalCenter, in pose,
                                out Omni.Rendering.Radial.DrawTransform transform))
                        {
                            continue;
                        }

                        DotsRadialPacketUtility.WritePropertyBlock(block, in transform);
                        // Generated URP Materials may carry their own values for the
                        // legacy non-DOTS uniforms. Bind the same Camera packet per
                        // draw as well as on the RenderGraph command buffer.
                        Vector4 curve = cameraPacket[1];
                        Vector4 eye = cameraPacket[2];
                        block.SetFloat(RadialScaleId, curve.x);
                        block.SetFloat(ModeId, curve.y);
                        block.SetFloat(LinearRadiusId, curve.z);
                        block.SetFloat(Log2ViewScaleId, curve.w);
                        block.SetVector(EyeRelativeId,
                            new Vector4(eye.x, eye.y, eye.z, cameraPacket[0].z));
                        block.SetFloat(EyeRelativeExponentId, eye.w);
                        block.SetVector(ViewRow0Id, cameraPacket[4]);
                        block.SetVector(ViewRow1Id, cameraPacket[5]);
                        block.SetVector(ViewRow2Id, cameraPacket[6]);
                        matrix = Matrix4x4.identity;
                    }
                    else
                    {
                        if (!TryCreateFiniteMatrix(in exhibit.Pose, out matrix))
                        {
                            continue;
                        }

                        block.SetFloat("_RadialGlobal_UseRadialTransform", 0f);
                    }
                    if (exhibit.IsTwoDimensional)
                    {
                        Color neutral = exhibit.IsSpriteMask
                            ? new Color(0.95f, 0.85f, 0.25f, 1f)
                            : Color.Lerp(exhibit.PreviewColor, Color.gray, 0.45f);
                        block.SetColor("_BaseColor", neutral);
                    }

                    items.Add(new DrawItem
                    {
                        Mesh = mesh,
                        Material = material,
                        PassIndex = exhibit.IsTwoDimensional
                            ? material.FindPass("Unlit")
                            : exhibit.PassIndex,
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

            private static bool TryCreateFiniteMatrix(
                in DotsRadialLogicalPose pose,
                out Matrix4x4 matrix)
            {
                matrix = Matrix4x4.identity;
                if (!pose.Position.TryToFloat3(out var position) ||
                    !pose.Basis.M00.TryToFloat(out float m00) ||
                    !pose.Basis.M01.TryToFloat(out float m01) ||
                    !pose.Basis.M02.TryToFloat(out float m02) ||
                    !pose.Basis.M10.TryToFloat(out float m10) ||
                    !pose.Basis.M11.TryToFloat(out float m11) ||
                    !pose.Basis.M12.TryToFloat(out float m12) ||
                    !pose.Basis.M20.TryToFloat(out float m20) ||
                    !pose.Basis.M21.TryToFloat(out float m21) ||
                    !pose.Basis.M22.TryToFloat(out float m22))
                {
                    return false;
                }

                matrix.SetRow(0, new Vector4(m00, m01, m02, position.x));
                matrix.SetRow(1, new Vector4(m10, m11, m12, position.y));
                matrix.SetRow(2, new Vector4(m20, m21, m22, position.z));
                matrix.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
                return float.IsFinite(matrix.determinant) &&
                       Mathf.Abs(matrix.determinant) > 1.0e-10f;
            }
        }
    }
}
