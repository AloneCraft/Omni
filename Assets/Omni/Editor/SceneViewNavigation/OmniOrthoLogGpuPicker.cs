using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewOrtho;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// 対数Orthographicプレビューと同じGPU頂点ワープを使う、カーソル下MeshRendererのID Pickです。
    /// </summary>
    /// <remarks>
    /// Scene View標準のPicking Bufferは元の（非ワープ）座標を対象にするため使えません。
    /// このクラスはプレビュー用Shaderを小さなRenderTextureへ再描画し、最前面のIDだけを読み戻します。
    /// 通常の背景はMiss、生成・Readback失敗はUnavailableとして区別し、後者ではPanを開始しません。
    /// </remarks>
    internal static class OmniOrthoLogGpuPicker
    {
        private sealed class HoverMaskResources
        {
            internal CommandBuffer Command;
            internal RenderTexture Target;
            internal int Width;
            internal int Height;
        }

        internal readonly struct PickResult
        {
            internal PickResult(OmniPointerSurfaceStatus status, GameObject hit)
            {
                Status = status;
                Hit = hit;
            }

            internal OmniPointerSurfaceStatus Status { get; }
            internal GameObject Hit { get; }
        }

        private const int PickSizePixels = 7;

        private static readonly int CamPosId = Shader.PropertyToID("_OrthoWarp_CamPos");
        private static readonly int CamRightId = Shader.PropertyToID("_OrthoWarp_CamRight");
        private static readonly int CamUpId = Shader.PropertyToID("_OrthoWarp_CamUp");
        private static readonly int CamForwardId = Shader.PropertyToID("_OrthoWarp_CamForward");
        private static readonly int HwId = Shader.PropertyToID("_OrthoWarp_Hw");
        private static readonly int HhId = Shader.PropertyToID("_OrthoWarp_Hh");
        private static readonly int DzId = Shader.PropertyToID("_OrthoWarp_Dz");
        private static readonly int SmaxXId = Shader.PropertyToID("_OrthoWarp_SmaxX");
        private static readonly int SmaxYId = Shader.PropertyToID("_OrthoWarp_SmaxY");
        private static readonly int SmaxZId = Shader.PropertyToID("_OrthoWarp_SmaxZ");
        private static readonly int NearId = Shader.PropertyToID("_OrthoWarp_LogicalNear");
        private static readonly int DepthOffsetId = Shader.PropertyToID("_OrthoWarp_DepthOffset");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
        private static readonly int ObjectRelativeId = Shader.PropertyToID("_OrthoWarp_ObjectRelative");
        private static readonly int ObjectExponentsId = Shader.PropertyToID("_OrthoWarp_ObjectExponents");
        private static readonly int ObjectBasisRow0Id = Shader.PropertyToID("_OrthoWarp_ObjectBasisRow0");
        private static readonly int ObjectBasisRow1Id = Shader.PropertyToID("_OrthoWarp_ObjectBasisRow1");
        private static readonly int ObjectBasisRow2Id = Shader.PropertyToID("_OrthoWarp_ObjectBasisRow2");

        private static readonly List<MeshRenderer> Candidates = new();
        private static readonly Dictionary<EntityId, HoverMaskResources> HoverMasks = new();
        private static Texture2D s_Readback;
        internal static string LastDiagnostic { get; private set; } = string.Empty;

        static OmniOrthoLogGpuPicker()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseHoverMasks;
            EditorApplication.quitting += ReleaseHoverMasks;
        }

        internal static GameObject TryPick(
            SceneView sceneView,
            OmniViewState state,
            Vector2 guiPosition)
        {
            return TryPickDetailed(sceneView, state, guiPosition).Hit;
        }

        /// <summary>通常の背景Missと描画経路のUnavailableを区別して返します。</summary>
        internal static PickResult TryPickDetailed(
            SceneView sceneView,
            OmniViewState state,
            Vector2 guiPosition)
        {
            LastDiagnostic = "viewport unavailable";
            if (sceneView?.camera == null || state == null || !state.OrthoLogGridEnabled ||
                !sceneView.camera.orthographic || !IsFinite(guiPosition))
            {
                return new PickResult(OmniPointerSurfaceStatus.Unavailable, null);
            }

            try
            {
                CollectCandidates(Candidates, sceneView.camera);
                LastDiagnostic = "candidates=" + Candidates.Count;
                if (Candidates.Count == 0)
                {
                    return new PickResult(OmniPointerSurfaceStatus.Miss, null);
                }

                Material material = OrthoPreviewShaderProvider.GetOrCreateMaterial();
                if (material == null ||
                    !OrthoWarpCameraSelection.TryResolveWarpOrigin(
                        sceneView, state, out Omni.Logical.Position3 logicalWarpOrigin))
                {
                    LastDiagnostic += ", material or warp origin unavailable";
                    return new PickResult(OmniPointerSurfaceStatus.Unavailable, null);
                }

                Camera camera = sceneView.camera;
                OrthographicViewSettings settings =
                    OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state);
                if (!settings.TryGetRenderExtents(out Vector3 extents))
                {
                    LastDiagnostic += ", render extents unavailable";
                    return new PickResult(OmniPointerSurfaceStatus.Unavailable, null);
                }

                RenderTexture target = RenderTexture.GetTemporary(
                    PickSizePixels, PickSizePixels, 24, RenderTextureFormat.RFloat);
                CommandBuffer command = CommandBufferPool.Get("Omni Ortho Log Pick");
                RenderTexture previous = RenderTexture.active;
                Matrix4x4 previousProjection = Shader.GetGlobalMatrix("glstate_matrix_projection");
                try
                {
                    command.SetRenderTarget(target);
                    command.SetViewport(new Rect(0, 0, PickSizePixels, PickSizePixels));
                    command.ClearRenderTarget(true, true, Color.black);

                    Matrix4x4 pickProjection = BuildPickProjection(camera, guiPosition);
                    // Shaderはview空間を直接生成します。巨大なworld行列を経由せず、
                    // URPのUNITY_MATRIX_PへRT用の選択投影だけを渡します。
                    command.SetGlobalMatrix("glstate_matrix_projection",
                        GL.GetGPUProjectionMatrix(pickProjection * camera.projectionMatrix, true));

                    Vector3 physicalWarpOrigin =
                        OrthoWarpCameraSelection.ResolveWarpOrigin(camera, state);
                    MaterialPropertyBlock common = new MaterialPropertyBlock();
                    common.SetVector(CamPosId, physicalWarpOrigin);
                    common.SetFloat(DepthOffsetId, state.OrthoWarpDepthOffset);
                    common.SetVector(CamRightId, camera.transform.right);
                    common.SetVector(CamUpId, camera.transform.up);
                    common.SetVector(CamForwardId, camera.transform.forward);
                    common.SetFloat(HwId, extents.x);
                    common.SetFloat(HhId, extents.y);
                    common.SetFloat(DzId, extents.z);
                    common.SetFloat(SmaxXId, settings.SmaxCurveX);
                    common.SetFloat(SmaxYId, settings.SmaxCurveY);
                    common.SetFloat(SmaxZId, settings.SmaxCurveZ);
                    Omni.Logical.Scalar near = state.NearClip;
                    common.SetFloat(
                        NearId,
                        near.TryToFloat(out float nearFloat) ? nearFloat : 0f);
                    common.SetTexture(MainTextureId, Texture2D.whiteTexture);

                    int count = Candidates.Count;
                    int drawn = 0;
                    for (int i = 0; i < count; i++)
                    {
                        MeshRenderer renderer = Candidates[i];
                        if (renderer == null ||
                            !renderer.TryGetComponent(out MeshFilter filter) ||
                            filter.sharedMesh == null ||
                            !Omni.Logical.RenderPose.TryResolve(
                                renderer.transform, out Omni.Logical.RenderPose pose) ||
                            !Omni.Rendering.Radial.DrawTransform.TryCreate(
                                logicalWarpOrigin, pose, out Omni.Rendering.Radial.DrawTransform radialTransform))
                        {
                            continue;
                        }

                        var block = new MaterialPropertyBlock();
                        CopyCommonProperties(common, block);
                        float encoded = (i + 1f) / (count + 1f);
                        // IDは色ではないため、Linear色空間への変換を避けて生の数値を送ります。
                        block.SetVector(ColorId, new Vector4(encoded, 0f, 0f, 1f));
                        WritePose(block, radialTransform);
                        command.DrawMesh(
                            filter.sharedMesh,
                            Matrix4x4.identity,
                            material,
                            0,
                            0,
                            block);
                        drawn++;
                    }

                    if (drawn == 0)
                    {
                        LastDiagnostic = $"candidates={count}, drawn=0";
                        return new PickResult(OmniPointerSurfaceStatus.Unavailable, null);
                    }

                    command.SetGlobalMatrix("glstate_matrix_projection", previousProjection);
                    Graphics.ExecuteCommandBuffer(command);

                    EnsureReadbackTexture();
                    RenderTexture.active = target;
                    s_Readback.ReadPixels(
                        new Rect(0f, 0f, PickSizePixels, PickSizePixels),
                        0,
                        0,
                        false);
                    s_Readback.Apply(false, false);
                    float encodedResult = s_Readback.GetPixel(
                        PickSizePixels / 2,
                        PickSizePixels / 2).r;
                    int index = Mathf.RoundToInt(encodedResult * (count + 1f)) - 1;
                    LastDiagnostic = $"candidates={count}, drawn={drawn}, encoded={encodedResult:R}, index={index}, " +
                        $"extent=({extents.x:R},{extents.y:R},{extents.z:R}), pixels={camera.pixelWidth}x{camera.pixelHeight}";
                    GameObject hit = index >= 0 && index < count && Candidates[index] != null
                        ? Candidates[index].gameObject
                        : null;
                    return new PickResult(
                        hit != null
                            ? OmniPointerSurfaceStatus.Hit
                            : OmniPointerSurfaceStatus.Miss,
                        hit);
                }
                finally
                {
                    RenderTexture.active = previous;
                    CommandBufferPool.Release(command);
                    RenderTexture.ReleaseTemporary(target);
                }
            }
            catch (System.Exception exception)
            {
                LastDiagnostic = exception.ToString();
                return new PickResult(OmniPointerSurfaceStatus.Unavailable, null);
            }
        }

        /// <summary>
        /// 対数正投影プレビューと同じ頂点ワープ・深度で全画面IDマスクを描きます。
        /// ポインター判定とは異なりCPU readbackを行いません。
        /// </summary>
        internal static bool TryRenderHoverMask(
            SceneView sceneView,
            OmniViewState state,
            GameObject targetObject,
            out RenderTexture mask,
            out Color targetId)
        {
            mask = null;
            targetId = Color.clear;
            Camera camera = sceneView?.camera;
            if (camera == null || state == null || targetObject == null ||
                !state.OrthoLogGridEnabled || !camera.orthographic ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }

            try
            {
                CollectCandidates(Candidates, camera);
                int count = Candidates.Count;
                Material material = OrthoPreviewShaderProvider.GetOrCreateMaterial();
                OrthographicViewSettings settings =
                    OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state);
                if (count == 0 || material == null ||
                    !OrthoWarpCameraSelection.TryResolveWarpOrigin(
                        sceneView, state, out Omni.Logical.Position3 logicalWarpOrigin) ||
                    !settings.TryGetRenderExtents(out Vector3 extents) ||
                    !EnsureHoverMask(
                        sceneView.GetEntityId(), camera.pixelWidth, camera.pixelHeight,
                        out HoverMaskResources resources))
                {
                    return false;
                }

                Vector3 physicalWarpOrigin =
                    OrthoWarpCameraSelection.ResolveWarpOrigin(camera, state);
                var common = new MaterialPropertyBlock();
                common.SetVector(CamPosId, physicalWarpOrigin);
                common.SetFloat(DepthOffsetId, state.OrthoWarpDepthOffset);
                common.SetVector(CamRightId, camera.transform.right);
                common.SetVector(CamUpId, camera.transform.up);
                common.SetVector(CamForwardId, camera.transform.forward);
                common.SetFloat(HwId, extents.x);
                common.SetFloat(HhId, extents.y);
                common.SetFloat(DzId, extents.z);
                common.SetFloat(SmaxXId, settings.SmaxCurveX);
                common.SetFloat(SmaxYId, settings.SmaxCurveY);
                common.SetFloat(SmaxZId, settings.SmaxCurveZ);
                Omni.Logical.Scalar near = state.NearClip;
                common.SetFloat(
                    NearId,
                    near.TryToFloat(out float nearFloat) ? nearFloat : 0f);
                common.SetTexture(MainTextureId, Texture2D.whiteTexture);

                CommandBuffer command = resources.Command;
                command.Clear();
                command.SetRenderTarget(resources.Target);
                command.ClearRenderTarget(true, true, Color.black);
                Matrix4x4 previousProjection =
                    Shader.GetGlobalMatrix("glstate_matrix_projection");
                command.SetGlobalMatrix(
                    "glstate_matrix_projection",
                    GL.GetGPUProjectionMatrix(camera.projectionMatrix, true));

                int drawn = 0;
                int targetIndex = -1;
                for (int i = 0; i < count; i++)
                {
                    MeshRenderer renderer = Candidates[i];
                    if (renderer == null ||
                        !renderer.TryGetComponent(out MeshFilter filter) ||
                        filter.sharedMesh == null ||
                        !Omni.Logical.RenderPose.TryResolve(
                            renderer.transform, out Omni.Logical.RenderPose pose) ||
                        !Omni.Rendering.Radial.DrawTransform.TryCreate(
                            logicalWarpOrigin,
                            pose,
                            out Omni.Rendering.Radial.DrawTransform radialTransform))
                    {
                        continue;
                    }

                    var block = new MaterialPropertyBlock();
                    CopyCommonProperties(common, block);
                    float encoded = (i + 1f) / (count + 1f);
                    block.SetVector(ColorId, new Vector4(encoded, 0f, 0f, 1f));
                    WritePose(block, radialTransform);
                    command.DrawMesh(
                        filter.sharedMesh,
                        Matrix4x4.identity,
                        material,
                        0,
                        0,
                        block);
                    drawn++;
                    if (renderer.gameObject == targetObject)
                    {
                        targetIndex = i;
                    }
                }

                command.SetGlobalMatrix("glstate_matrix_projection", previousProjection);
                if (drawn == 0 || targetIndex < 0)
                {
                    return false;
                }

                Graphics.ExecuteCommandBuffer(command);
                float targetEncoded = (targetIndex + 1f) / (count + 1f);
                mask = resources.Target;
                targetId = new Color(targetEncoded, 0f, 0f, 1f);
                return mask.IsCreated();
            }
            catch (System.Exception exception)
            {
                LastDiagnostic = exception.ToString();
                return false;
            }
        }

        private static bool EnsureHoverMask(
            EntityId viewId,
            int width,
            int height,
            out HoverMaskResources resources)
        {
            if (HoverMasks.TryGetValue(viewId, out resources) &&
                resources.Target != null && resources.Target.IsCreated() &&
                resources.Command != null && resources.Width == width &&
                resources.Height == height)
            {
                return true;
            }

            if (resources != null)
            {
                ReleaseHoverMask(resources);
                HoverMasks.Remove(viewId);
            }

            resources = new HoverMaskResources
            {
                Width = width,
                Height = height,
                Command = new CommandBuffer { name = "Omni Ortho Hover ID Mask" },
                Target = new RenderTexture(
                    width,
                    height,
                    24,
                    RenderTextureFormat.RFloat,
                    RenderTextureReadWrite.Linear)
                {
                    name = "Omni Ortho Hover ID Mask",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    antiAliasing = 1,
                },
            };
            resources.Target.Create();
            if (!resources.Target.IsCreated())
            {
                ReleaseHoverMask(resources);
                resources = null;
                return false;
            }

            HoverMasks.Add(viewId, resources);
            return true;
        }

        private static void ReleaseHoverMasks()
        {
            foreach (HoverMaskResources resources in HoverMasks.Values)
            {
                ReleaseHoverMask(resources);
            }

            HoverMasks.Clear();
        }

        private static void ReleaseHoverMask(HoverMaskResources resources)
        {
            resources?.Command?.Release();
            if (resources?.Target != null)
            {
                resources.Target.Release();
                Object.DestroyImmediate(resources.Target);
            }
        }

        internal static void ReleaseHoverMask(EntityId viewId)
        {
            if (!HoverMasks.TryGetValue(viewId, out HoverMaskResources resources))
            {
                return;
            }

            ReleaseHoverMask(resources);
            HoverMasks.Remove(viewId);
        }

        private static void CollectCandidates(
            List<MeshRenderer> output,
            Camera camera)
        {
            output.Clear();
            MeshRenderer[] all =
                Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < all.Length; i++)
            {
                MeshRenderer renderer = all[i];
                if (renderer == null || !renderer.enabled ||
                    !renderer.gameObject.activeInHierarchy ||
                    (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                    (SceneVisibilityManager.instance.IsHidden(renderer.gameObject) &&
                     !Omni.Logical.LinearReferenceMeshRenderer.IsSceneViewHiddenByOmni(
                         renderer.gameObject)) ||
                    SceneVisibilityManager.instance.IsPickingDisabled(
                        renderer.gameObject) ||
                    RadialGlobalRenderSystem.IsWarpExcluded(renderer) ||
                    !renderer.TryGetComponent(out MeshFilter filter) ||
                    filter.sharedMesh == null)
                {
                    continue;
                }

                output.Add(renderer);
            }
        }

        private static Matrix4x4 BuildPickProjection(Camera camera, Vector2 guiPosition)
        {
            float width = Mathf.Max(1f, camera.pixelWidth);
            float height = Mathf.Max(1f, camera.pixelHeight);
            float normalizedX = (guiPosition.x / width) * 2f - 1f;
            float normalizedY = 1f - (guiPosition.y / height) * 2f;
            float scaleX = width / PickSizePixels;
            float scaleY = height / PickSizePixels;

            Matrix4x4 result = Matrix4x4.identity;
            result.m00 = scaleX;
            result.m03 = -normalizedX * scaleX;
            result.m11 = scaleY;
            result.m13 = -normalizedY * scaleY;
            return result;
        }

        private static void EnsureReadbackTexture()
        {
            if (s_Readback != null)
            {
                return;
            }

            s_Readback = new Texture2D(
                PickSizePixels,
                PickSizePixels,
                TextureFormat.RFloat,
                false,
                true)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
        }

        private static void WritePose(
            MaterialPropertyBlock block,
            in Omni.Rendering.Radial.DrawTransform radialTransform)
        {
            Vector3 relative = radialTransform.RelativePositionMantissa;
            block.SetVector(
                ObjectRelativeId,
                new Vector4(relative.x, relative.y, relative.z, 0f));
            block.SetVector(
                ObjectExponentsId,
                new Vector4(
                    radialTransform.RelativePositionExponent,
                    radialTransform.BasisExponent,
                    0f,
                    0f));
            block.SetVector(ObjectBasisRow0Id, radialTransform.BasisRow0);
            block.SetVector(ObjectBasisRow1Id, radialTransform.BasisRow1);
            block.SetVector(ObjectBasisRow2Id, radialTransform.BasisRow2);
        }

        private static void CopyCommonProperties(
            MaterialPropertyBlock source,
            MaterialPropertyBlock destination)
        {
            destination.SetVector(CamPosId, source.GetVector(CamPosId));
            destination.SetVector(CamRightId, source.GetVector(CamRightId));
            destination.SetVector(CamUpId, source.GetVector(CamUpId));
            destination.SetVector(CamForwardId, source.GetVector(CamForwardId));
            destination.SetFloat(HwId, source.GetFloat(HwId));
            destination.SetFloat(HhId, source.GetFloat(HhId));
            destination.SetFloat(DzId, source.GetFloat(DzId));
            destination.SetFloat(SmaxXId, source.GetFloat(SmaxXId));
            destination.SetFloat(SmaxYId, source.GetFloat(SmaxYId));
            destination.SetFloat(SmaxZId, source.GetFloat(SmaxZId));
            destination.SetFloat(NearId, source.GetFloat(NearId));
            destination.SetFloat(DepthOffsetId, source.GetFloat(DepthOffsetId));
            destination.SetTexture(MainTextureId, Texture2D.whiteTexture);
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);
    }
}
