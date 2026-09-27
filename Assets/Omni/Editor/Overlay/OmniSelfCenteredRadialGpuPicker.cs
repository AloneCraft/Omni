using Omni.Editor.Viewport;
using Omni.Editor.Performance;
using System;
using System.Collections.Generic;
using System.IO;
using Omni;
using Omni.Core;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 自己中心 Radial Scene View 用の GPU ID Picking です。
    /// </summary>
    /// <remarks>
    /// Galaxy シーンのように LogicalTransform 配下の絶対座標が float の精度範囲を
    /// 超える場合でも、描画時と同じ camera-relative Radial シェーダーで選択します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSelfCenteredRadialGpuPicker
    {
        internal enum PickStatus
        {
            NotReady,
            Miss,
            Hit,
            RenderError,
        }

        internal enum PickFailureStage
        {
            None,
            InvalidInput,
            Snapshot,
            NoCandidates,
            Resources,
            CommandBuffer,
        }

        private enum ProjectionContract
        {
            Radial,
            Unity,
        }

        private enum CandidateRejection
        {
            None,
            Disabled,
            SceneHidden,
            PickingDisabled,
            Inactive,
            LayerMask,
            AuthoringContract,
            MeshOrMaterial,
            RenderPose,
            PickingPass,
        }

        /// <summary>GPU Pickerの結果と、同一MouseUp内での失敗段階を保持します。</summary>
        internal readonly struct PickResult
        {
            internal PickResult(
                PickStatus status,
                GameObject hit,
                PickFailureStage failureStage,
                int candidateCount,
                int drawCount,
                int decodedId, int samplePixelIndex = -1)
            {
                Status = status;
                Hit = hit;
                FailureStage = failureStage;
                CandidateCount = candidateCount;
                DrawCount = drawCount;
                DecodedId = decodedId;
                SamplePixelIndex = samplePixelIndex;
            }

            internal PickStatus Status { get; }
            internal GameObject Hit { get; }
            internal PickFailureStage FailureStage { get; }
            internal int CandidateCount { get; }
            internal int DrawCount { get; }
            internal int DecodedId { get; }
            internal int SamplePixelIndex { get; }
        }

        private const int ClickPickSize = 7;
        private const string PickingPassName = "ScenePickingPass";
        private const string BrgPickingShaderName = "Hidden/Omni/RadialGpuPicker";

        private static readonly int SelectionId = Shader.PropertyToID("_SelectionID");
        private static readonly int PickerZTestId = Shader.PropertyToID("_OmniPickerZTest");
        private static readonly int PickerCullId = Shader.PropertyToID("_OmniPickerCull");
        private static readonly int RadialScaleId = Shader.PropertyToID("_RadialGlobal_RadialScale");
        private static readonly int RadialModeId = Shader.PropertyToID("_RadialGlobal_Mode");
        private static readonly int LinearRadiusId = Shader.PropertyToID("_RadialGlobal_LinearRadius");
        private static readonly int Log2ViewScaleId = Shader.PropertyToID("_RadialGlobal_Log2ViewScale");
        private static readonly int EyeRelativeId = Shader.PropertyToID("_RadialGlobal_EyeRelative");
        private static readonly int EyeRelativeExponentId =
            Shader.PropertyToID("_RadialGlobal_EyeRelativeExponent");
        private static readonly int ViewRow0Id = Shader.PropertyToID("_RadialGlobal_ViewRow0");
        private static readonly int ViewRow1Id = Shader.PropertyToID("_RadialGlobal_ViewRow1");
        private static readonly int ViewRow2Id = Shader.PropertyToID("_RadialGlobal_ViewRow2");
        private static readonly int UseRadialTransformId =
            Shader.PropertyToID("_RadialGlobal_UseRadialTransform");
        private static readonly int RadialTransformRelativeId =
            Shader.PropertyToID("_RadialGlobal_RadialTransformRelative");
        private static readonly int RadialTransformExponentsId =
            Shader.PropertyToID("_RadialGlobal_RadialTransformExponents");
        private static readonly int RadialTransformBasisRow0Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow0");
        private static readonly int RadialTransformBasisRow1Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow1");
        private static readonly int RadialTransformBasisRow2Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow2");
        private static readonly int RadialTransformNormalRow0Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow0");
        private static readonly int RadialTransformNormalRow1Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow1");
        private static readonly int RadialTransformNormalRow2Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow2");
        private static readonly int UseRigidAnchorId =
            Shader.PropertyToID("_RadialGlobal_UseRigidAnchor");
        private static readonly int LabelVisibleId =
            Shader.PropertyToID("_RadialGlobal_LabelVisible");

        private static readonly List<GameObject> s_ObjectsById = new();
        private static readonly List<Renderer> s_AuthoringCandidates = new();
        private static readonly HashSet<int> s_HitIds = new();

        internal static string LastCandidateDiagnostic { get; private set; } =
            "not evaluated";

        // Scene Viewごとに小さなIDバッファを保持し、ビューを切り替えても再生成しません。
        private sealed class PickerResources
        {
            public MaterialPropertyBlock Block;
            public CommandBuffer Command;
            public RenderTexture Target;
            public Texture2D Readback;
            public int Width;
            public int Height;
        }

        /// <summary>
        /// ホバー輪郭用の全画面IDマスクです。クリック用7x7資源と分離し、
        /// ポインター判定と輪郭更新が交互に走ってもRenderTextureを作り直しません。
        /// </summary>
        private sealed class HoverMaskResources
        {
            public MaterialPropertyBlock Block;
            public CommandBuffer Command;
            public RenderTexture Target;
            public int Width;
            public int Height;
        }

        private static readonly Dictionary<EntityId, PickerResources> s_Resources = new();
        private static readonly Dictionary<EntityId, HoverMaskResources> s_HoverMaskResources = new();
        private static MaterialPropertyBlock s_Block;
        private static CommandBuffer s_Command;
        private static RenderTexture s_Target;
        private static Texture2D s_Readback;
        private static readonly Material[] s_BrgPickingMaterials = new Material[3];

        static OmniSelfCenteredRadialGpuPicker()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseResources;
            EditorApplication.quitting += ReleaseResources;
        }

        /// <summary>クリック位置の最前面 Radial GameObject を同期取得します。</summary>
        internal static PickStatus TryPick(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            Vector2 guiPosition,
            out GameObject hit)
        {
            PickResult result = TryPickDetailed(sceneView, in context, guiPosition);
            hit = result.Hit;
            return result.Status;
        }

        /// <summary>クリック結果とGPU描画段階を内部テストへ返します。</summary>
        internal static PickResult TryPickDetailed(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            Vector2 guiPosition, ISet<GameObject> excluded = null, int samplePixelIndex = -1)
        {
            if (!float.IsFinite(guiPosition.x) || !float.IsFinite(guiPosition.y))
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            if (!TryPrepare(sceneView, out Omni.Rendering.Radial.ViewSnapshot snapshot, out PickFailureStage stage))
            {
                return new PickResult(PickStatus.NotReady, null, stage, 0, 0, 0);
            }

            // Rectの中心は半ピクセルずれるため、クリック座標そのものを中心として渡します。
            Rect region = new(guiPosition.x, guiPosition.y, 1.0f, 1.0f);
            return RenderAndRead(
                sceneView.GetEntityId(), sceneView.camera, in context, in snapshot, region,
                guiPosition, ClickPickSize, ClickPickSize, true,
                ProjectionContract.Radial, excluded, samplePixelIndex);
        }

        /// <summary>指定矩形に含まれる Radial GameObject を同期取得します。</summary>
        internal static PickStatus TryPickRect(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            Rect guiRect,
            List<GameObject> hits)
        {
            return TryPickRectDetailed(sceneView, in context, guiRect, hits).Status;
        }

        /// <summary>
        /// 矩形Pickingの結果を候補数・Draw数・失敗段階込みで返します。
        /// 通常選択と検証が同じ描画入口を使いながら、Missの原因を失わないための契約です。
        /// </summary>
        internal static PickResult TryPickRectDetailed(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            Rect guiRect,
            List<GameObject> hits)
        {
            if (hits == null)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            hits.Clear();
            s_HitIds.Clear();
            if (!TryPrepare(
                    sceneView,
                    out Omni.Rendering.Radial.ViewSnapshot snapshot,
                    out PickFailureStage failureStage))
            {
                return new PickResult(
                    PickStatus.NotReady, null, failureStage, 0, 0, 0);
            }

            Rect clipped = ClipToCamera(guiRect, sceneView.camera);
            if (clipped.width <= 0.0f || clipped.height <= 0.0f)
            {
                return new PickResult(
                    PickStatus.Miss, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            int width = Mathf.Clamp(
                Mathf.CeilToInt(clipped.width), 1, sceneView.camera.pixelWidth);
            int height = Mathf.Clamp(
                Mathf.CeilToInt(clipped.height), 1, sceneView.camera.pixelHeight);
            PickResult result = RenderAndRead(
                sceneView.GetEntityId(), sceneView.camera, in context, in snapshot, clipped,
                clipped.center, width, height, false,
                ProjectionContract.Radial);

            PopulateHits(hits);

            return NormalizeRectResult(result, hits.Count);
        }

        /// <summary>
        /// Unity標準投影で表示中のScene Viewを、同じGPU ID形式で矩形取得します。
        /// Radial Snapshotが存在しない正投影／2D／Unity表示の明示的な検証経路であり、
        /// Radial製品PickingのUnavailable契約を暗黙にFallbackさせません。
        /// </summary>
        internal static PickResult TryPickUnityRectDetailed(
            SceneView sceneView,
            Rect guiRect,
            List<GameObject> hits)
        {
            if (hits == null)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            hits.Clear();
            s_HitIds.Clear();
            Camera camera = sceneView == null ? null : sceneView.camera;
            if (camera == null || camera.cameraType != CameraType.SceneView ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            // 明示的なGPU検証時だけcold-path収集を保証します。通常Repaintや製品Pickingからは
            // 呼ばれず、Radial Snapshotの有無をUnity投影の可用性へ混入させません。
            RadialGlobalRenderSystem.EnsureTargetsCollected();
            Rect clipped = ClipToCamera(guiRect, camera);
            if (clipped.width <= 0.0f || clipped.height <= 0.0f)
            {
                return new PickResult(
                    PickStatus.Miss, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            int width = Mathf.Clamp(Mathf.CeilToInt(clipped.width), 1, camera.pixelWidth);
            int height = Mathf.Clamp(Mathf.CeilToInt(clipped.height), 1, camera.pixelHeight);
            Omni.Logical.SceneViewRenderContext context = default;
            Omni.Rendering.Radial.ViewSnapshot snapshot = default;
            PickResult result = RenderAndRead(
                sceneView.GetEntityId(), camera, in context, in snapshot, clipped,
                clipped.center, width, height, false,
                ProjectionContract.Unity);

            PopulateHits(hits);
            return NormalizeRectResult(result, hits.Count);
        }

        /// <summary>
        /// Unity標準投影（未ワープ実Transform）でクリック位置の最前面GameObjectを取得します。
        /// </summary>
        /// <remarks>
        /// Radial GPU Pickerが非Hit（Miss/NotReady/RenderError）だったときの正規フォールバック
        /// です。以前ここは<see cref="HandleUtility.PickGameObject(Vector2, bool)"/>でしたが、
        /// それはScene BRGのPicking cullingを起動し得るため撤廃しました。GPU Pickerは
        /// <see cref="ProjectionContract.Unity"/>でもBRGの<c>OnPerformCulling</c>を一切
        /// 経由しないため、標準Pickingが起こしていた不具合を構造的に再発させません。
        /// <see cref="TryPickUnityRectDetailed"/>（矩形版）と同じ<c>Radial Snapshot不要</c>の
        /// 契約です。
        /// </remarks>
        internal static PickResult TryPickUnityDetailed(
            SceneView sceneView,
            Vector2 guiPosition,
            int samplePixelIndex = -1)
        {
            if (!float.IsFinite(guiPosition.x) || !float.IsFinite(guiPosition.y))
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            Camera camera = sceneView == null ? null : sceneView.camera;
            if (camera == null || camera.cameraType != CameraType.SceneView ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            // 明示的なcold-path収集を保証します（TryPickUnityRectDetailedと同じ理由）。
            RadialGlobalRenderSystem.EnsureTargetsCollected();
            Omni.Logical.SceneViewRenderContext context = default;
            Omni.Rendering.Radial.ViewSnapshot snapshot = default;
            // Rectの中心は半ピクセルずれるため、クリック座標そのものを中心として渡します
            // （TryPickDetailedと同じ理由）。
            Rect region = new(guiPosition.x, guiPosition.y, 1.0f, 1.0f);
            return RenderAndRead(
                sceneView.GetEntityId(), camera, in context, in snapshot, region,
                guiPosition, ClickPickSize, ClickPickSize, true,
                ProjectionContract.Unity,
                excluded: null,
                samplePixelIndex);
        }

        /// <summary>
        /// Pointer Pickingと同じ候補、投影、深度契約で全画面IDマスクをGPUへ描きます。
        /// CPU読戻しは行わず、対象ID色とRenderTextureを輪郭合成へ返します。
        /// </summary>
        internal static bool TryRenderHoverMask(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            bool radial,
            GameObject target,
            out RenderTexture mask,
            out Color targetId)
        {
            using var marker=OmniSceneViewPerformanceDiagnostics.HoverMaskRender.Auto();
            mask = null;
            targetId = Color.clear;
            Camera camera = sceneView == null ? null : sceneView.camera;
            if (camera == null || target == null ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }
            OmniSceneViewPerformanceDiagnostics.RecordHoverMaskSize(
                camera.pixelWidth,
                camera.pixelHeight);

            Omni.Rendering.Radial.ViewSnapshot snapshot = default;
            ProjectionContract projectionContract = radial
                ? ProjectionContract.Radial
                : ProjectionContract.Unity;
            if (radial)
            {
                if (!TryPrepare(sceneView, out snapshot, out _))
                {
                    return false;
                }
            }
            else
            {
                RadialGlobalRenderSystem.EnsureTargetsCollected();
            }

            CollectAuthoringPickCandidates(s_AuthoringCandidates);
            if (s_AuthoringCandidates.Count == 0 ||
                !EnsureHoverMaskResources(
                    sceneView.GetEntityId(), camera.pixelWidth, camera.pixelHeight,
                    out HoverMaskResources resources))
            {
                return false;
            }

            RenderTexture previous = RenderTexture.active;
            try
            {
                CommandBuffer command = resources.Command;
                MaterialPropertyBlock block = resources.Block;
                command.Clear();
                command.SetRenderTarget(resources.Target);
                ResolveDepthConventionForTesting(
                    SystemInfo.usesReversedZBuffer,
                    out CompareFunction depthTest,
                    out float clearDepth);
                for (int materialIndex = 0;
                     materialIndex < s_BrgPickingMaterials.Length;
                     materialIndex++)
                {
                    s_BrgPickingMaterials[materialIndex]
                        .SetInt(PickerZTestId, (int)depthTest);
                }

                command.ClearRenderTarget(true, true, Color.clear, clearDepth);
                Matrix4x4 pickerView = radial
                    ? Matrix4x4.identity
                    : camera.worldToCameraMatrix;
                command.SetViewProjectionMatrices(pickerView, camera.projectionMatrix);

                int objectIndex = 0;
                int targetIndex = 0;
                int hoverMaskDrawCount = 0;
                int hoverMaskPickingMaterialCount = 0;
                IReadOnlyList<Renderer> renderers = s_AuthoringCandidates;
                for (int rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
                {
                    Renderer renderer = renderers[rendererIndex];
                    if (!CanDraw(
                            renderer,
                            camera,
                            in context,
                            in snapshot,
                            projectionContract,
                            out Omni.Rendering.Radial.DrawTransform radialTransform,
                            out _))
                    {
                        continue;
                    }

                    objectIndex++;
                    if (renderer.gameObject == target)
                    {
                        targetIndex = objectIndex;
                    }

                    block.Clear();
                    Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(
                        camera.projectionMatrix, true);
                    block.SetMatrix("_OmniPickerProjection", gpuProjection);
                    block.SetMatrix(
                        "_OmniPickerViewProjection",
                        gpuProjection * camera.worldToCameraMatrix);
                    Matrix4x4 objectMatrix;
                    if (radial)
                    {
                        WriteGpuFrame(block, in snapshot.GpuFrame);
                        WriteRadialTransform(
                            block,
                            in radialTransform,
                            RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer));
                        objectMatrix = Matrix4x4.identity;
                    }
                    else
                    {
                        block.SetFloat(UseRadialTransformId, 0.0f);
                        block.SetFloat(UseRigidAnchorId, 0.0f);
                        block.SetFloat(LabelVisibleId, 1.0f);
                        objectMatrix = renderer.localToWorldMatrix;
                    }

                    Color encoded = EncodeSelectionId(objectIndex);
                    Vector4 encodedVector = new(
                        encoded.r, encoded.g, encoded.b, encoded.a);
                    block.SetVector(SelectionId, encodedVector);
                    command.SetGlobalVector(SelectionId, encodedVector);

                    Mesh mesh = ResolveMesh(renderer);
                    Material[] materials = GetSharedMaterials(renderer);
                    int subMeshCount = Mathf.Min(
                        mesh.subMeshCount, materials == null ? 0 : materials.Length);
                    for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
                    {
                        Material material = materials[subMesh];
                        if (material != null && TryResolvePickingPass(
                                renderer, material,
                                out Material pickingMaterial, out int pass))
                        {
                            hoverMaskPickingMaterialCount++;
                            command.DrawMesh(
                                mesh, objectMatrix, pickingMaterial,
                                subMesh, pass, block);
                            hoverMaskDrawCount++;
                        }
                    }
                }

                command.SetGlobalVector(SelectionId, Vector4.zero);
                command.SetViewProjectionMatrices(
                    camera.worldToCameraMatrix, camera.projectionMatrix);
                using (OmniSceneViewPerformanceDiagnostics.HoverMaskSubmit.Auto())
                {
                    Graphics.ExecuteCommandBuffer(command);
                }
                OmniSceneViewPerformanceDiagnostics.RecordDraws(
                    hoverMaskDrawCount,
                    hoverMaskPickingMaterialCount);
                if (targetIndex <= 0)
                {
                    return false;
                }

                mask = resources.Target;
                targetId = EncodeSelectionId(targetIndex);
                return mask != null && mask.IsCreated();
            }
            catch
            {
                return false;
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        /// <summary>
        /// Game Cameraの実GPU画像と同じRadial Snapshotで全画面ID maskを取得します。
        /// 総合検証専用のcold pathで、通常描画や毎フレーム処理からは呼びません。
        /// </summary>
        internal static PickResult TryPickCameraRectDetailed(
            Camera camera,
            Rect pixelRect,
            List<GameObject> hits)
        {
            if (hits == null)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            hits.Clear();
            s_HitIds.Clear();
            if (camera == null || camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            if (!TryPrepareCamera(
                    camera,
                    out Omni.Rendering.Radial.ViewSnapshot snapshot,
                    out PickFailureStage failureStage))
            {
                return new PickResult(
                    PickStatus.NotReady, null, failureStage, 0, 0, 0);
            }

            Rect clipped = ClipToCamera(pixelRect, camera);
            if (clipped.width <= 0.0f || clipped.height <= 0.0f)
            {
                return new PickResult(
                    PickStatus.Miss, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            int width = Mathf.Clamp(Mathf.CeilToInt(clipped.width), 1, camera.pixelWidth);
            int height = Mathf.Clamp(Mathf.CeilToInt(clipped.height), 1, camera.pixelHeight);
            Omni.Logical.SceneViewRenderContext context = default;
            PickResult result = RenderAndRead(
                camera.GetEntityId(), camera, in context, in snapshot, clipped,
                clipped.center, width, height, false, ProjectionContract.Radial);
            PopulateHits(hits);
            return NormalizeRectResult(result, hits.Count);
        }

        private static void PopulateHits(List<GameObject> hits)
        {

            foreach (int id in s_HitIds)
            {
                if (id > 0 && id < s_ObjectsById.Count)
                {
                    GameObject gameObject = s_ObjectsById[id];
                    if (gameObject != null)
                    {
                        hits.Add(gameObject);
                    }
                }
            }

        }

        private static PickResult NormalizeRectResult(PickResult result, int hitCount)
        {
            return hitCount > 0 && result.Status != PickStatus.Hit
                ? new PickResult(
                    PickStatus.Hit,
                    null,
                    result.FailureStage,
                    result.CandidateCount,
                    result.DrawCount,
                    result.DecodedId)
                : result;
        }

        /// <summary>クリック用投影行列をテスト可能な形で構築します。</summary>
        internal static Matrix4x4 BuildPickProjectionForTesting(
            int cameraWidth, int cameraHeight, Rect region, int targetWidth, int targetHeight)
        {
            Vector2 center = region.width <= 1.0f && region.height <= 1.0f
                ? region.position
                : region.center;
            return BuildPickProjection(cameraWidth, cameraHeight, center, targetWidth, targetHeight);
        }

        /// <summary>読戻しピクセルから中心に最も近い有効IDを返します。</summary>
        internal static int ResolveNearestSelectionIdForTesting(
            Color32[] pixels, int width, int height, int objectCount)
        {
            if (pixels == null)
            {
                return 0;
            }

            using NativeArray<Color32> nativePixels =
                new(pixels, Allocator.Temp);
            return ResolveNearestSelectionId(nativePixels, width, height, objectCount);
        }

        /// <summary>選択補助範囲を探索せず、指定した1画素だけからIDを解決します。</summary>
        internal static int ResolveSelectionIdAtPixelForTesting(
            Color32[] pixels,
            int pixelIndex,
            int objectCount)
        {
            if (pixels == null || pixelIndex < 0 || pixelIndex >= pixels.Length)
            {
                return 0;
            }

            int id = DecodeSelectionId(pixels[pixelIndex]);
            return id > 0 && id <= objectCount ? id : 0;
        }

        /// <summary>ID の RGB エンコードをテスト用に返します。</summary>
        internal static Color EncodeSelectionIdForTesting(int id)
        {
            return EncodeSelectionId(id);
        }

        /// <summary>ID の RGB デコードをテスト用に返します。</summary>
        internal static int DecodeSelectionIdForTesting(Color32 color)
        {
            return DecodeSelectionId(color);
        }

        /// <summary>直近のID readbackを、IDごとの高彩度色へ変換して診断PNGに保存します。</summary>
        internal static bool SaveLastReadbackVisualization(string path)
        {
            if (s_Readback == null || string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            Color32[] source = s_Readback.GetPixels32();
            var visualization = new Texture2D(
                s_Readback.width, s_Readback.height,
                TextureFormat.RGBA32, false, true)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                for (int index = 0; index < source.Length; index++)
                {
                    int id = DecodeSelectionId(source[index]);
                    source[index] = id <= 0
                        ? new Color32(0, 0, 0, 255)
                        : new Color32(
                            (byte)(64 + ((id * 97) % 192)),
                            (byte)(64 + ((id * 57) % 192)),
                            (byte)(64 + ((id * 23) % 192)),
                            255);
                }

                visualization.SetPixels32(source);
                visualization.Apply(false, false);
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllBytes(path, visualization.EncodeToPNG());
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(visualization);
            }
        }

        /// <summary>
        /// 直近の矩形Picking readbackから指定target配下Rendererの二値maskを複製します。
        /// 総合検証の1回限りのGPU画像照合用で、通常のScene View描画では呼びません。
        /// </summary>
        internal static bool TryCopyLastTargetMask(
            GameObject target,
            out byte[] mask,
            out int width,
            out int height)
        {
            mask = null;
            width = 0;
            height = 0;
            if (target == null || s_Readback == null || s_ObjectsById.Count <= 1)
            {
                return false;
            }

            var targetIds = new HashSet<int>();
            for (int id = 1; id < s_ObjectsById.Count; id++)
            {
                GameObject candidate = s_ObjectsById[id];
                if (candidate != null &&
                    (ReferenceEquals(candidate, target) ||
                     candidate.transform.IsChildOf(target.transform)))
                {
                    targetIds.Add(id);
                }
            }
            if (targetIds.Count == 0)
            {
                return false;
            }

            Color32[] pixels = s_Readback.GetPixels32();
            mask = new byte[pixels.Length];
            int targetPixelCount = 0;
            for (int index = 0; index < pixels.Length; index++)
            {
                if (targetIds.Contains(DecodeSelectionId(pixels[index])))
                {
                    mask[index] = 1;
                    targetPixelCount++;
                }
            }

            width = s_Readback.width;
            height = s_Readback.height;
            return targetPixelCount > 0;
        }

        private static bool TryPrepare(
            SceneView sceneView,
            out Omni.Rendering.Radial.ViewSnapshot snapshot,
            out PickFailureStage failureStage)
        {
            snapshot = default;
            failureStage = PickFailureStage.Snapshot;
            Camera camera = sceneView == null ? null : sceneView.camera;
            if (camera == null || camera.cameraType != CameraType.SceneView ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }

            // MouseUpは通常のカメラ描画と描画イベントの間に発生するため、直前の
            // Snapshotがまだ無い／fail-openのフレームがあります。ここで同じカメラへ
            // Radial準備を同期適用してから再取得し、表示に使ったフレームを確実に採用します。
            // GPUが無いという意味でUnavailableへ落とすのではなく、実際のSnapshot段階だけを
            // NotReadyとして扱います。
            if (!IsUsableSnapshot(camera, out snapshot))
            {
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                try
                {
                    if (!IsUsableSnapshot(camera, out snapshot))
                    {
                        return false;
                    }
                }
                finally
                {
                    // GUIイベント中の補助準備では実描画のend callbackが来ません。
                    // near/far・projection・Boundsを次のGUI座標計算へ残さず復元します。
                    RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
                }
            }

            RadialGlobalRenderSystem.EnsureTargetsCollected();
            failureStage = PickFailureStage.None;
            return true;
        }

        private static bool TryPrepareCamera(
            Camera camera,
            out Omni.Rendering.Radial.ViewSnapshot snapshot,
            out PickFailureStage failureStage)
        {
            snapshot = default;
            failureStage = PickFailureStage.Snapshot;
            if (camera == null || camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }

            if (!IsUsableSnapshot(camera, out snapshot))
            {
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                try
                {
                    if (!IsUsableSnapshot(camera, out snapshot))
                    {
                        return false;
                    }
                }
                finally
                {
                    RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
                }
            }

            RadialGlobalRenderSystem.EnsureTargetsCollected();
            failureStage = PickFailureStage.None;
            return true;
        }

        private static bool IsUsableSnapshot(
            Camera camera, out Omni.Rendering.Radial.ViewSnapshot snapshot)
        {
            snapshot = default;
            return camera != null &&
                   RadialViewRegistry.TryGetLatest(camera.GetEntityId(), out snapshot) &&
                   IsUsableSnapshot(in snapshot);
        }

        internal static bool IsUsableSnapshotForTesting(in Omni.Rendering.Radial.ViewSnapshot snapshot)
        {
            return IsUsableSnapshot(in snapshot);
        }

        private static bool IsUsableSnapshot(in Omni.Rendering.Radial.ViewSnapshot snapshot)
        {
            // 自己中心だけでなく、基準カメラをワープ中心にしたScene Viewの
            // 圧縮Radial表示も同じGPUフレームで描きます。どちらもGpuFrameと
            // WarpCenterが有効なら、Picking Passの頂点ワープ条件は表示と一致します。
            return snapshot.IsRadialActive &&
                   !snapshot.IsFailOpen && snapshot.GpuFrame.IsUsable &&
                   snapshot.Frustum.IsValid;
        }

        private static PickResult RenderAndRead(
            EntityId viewId,
            Camera camera,
            in Omni.Logical.SceneViewRenderContext context,
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            Rect region,
            Vector2 sampleCenter,
            int width,
            int height,
            bool clickPick,
            ProjectionContract projectionContract,
            ISet<GameObject> excluded = null, int samplePixelIndex = -1)
        {
            if (camera == null || width <= 0 || height <= 0)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            OmniSceneViewPerformanceDiagnostics.BeginPointPick(clickPick);

            s_ObjectsById.Clear();
            s_ObjectsById.Add(null);
            CollectAuthoringPickCandidates(s_AuthoringCandidates);
            IReadOnlyList<Renderer> targets = s_AuthoringCandidates;
            int excludedCount = 0;
            int disabledRejected = 0;
            int hiddenRejected = 0;
            int pickingDisabledRejected = 0;
            int inactiveRejected = 0;
            int layerRejected = 0;
            int authoringRejected = 0;
            int meshRejected = 0;
            int poseRejected = 0;
            int passRejected = 0;
            using (OmniSceneViewPerformanceDiagnostics.PickClassifyCandidates.Auto())
            {
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer renderer = targets[i];
                if (renderer != null && excluded != null && excluded.Contains(renderer.gameObject))
                {
                    excludedCount++;
                    continue;
                }
                if (CanDraw(
                        renderer,
                        camera,
                        in context,
                        in snapshot,
                        projectionContract,
                        out _,
                        out CandidateRejection rejection))
                {
                    s_ObjectsById.Add(renderer.gameObject);
                }
                else
                {
                    switch (rejection)
                    {
                        case CandidateRejection.Disabled: disabledRejected++; break;
                        case CandidateRejection.SceneHidden: hiddenRejected++; break;
                        case CandidateRejection.PickingDisabled: pickingDisabledRejected++; break;
                        case CandidateRejection.Inactive: inactiveRejected++; break;
                        case CandidateRejection.LayerMask: layerRejected++; break;
                        case CandidateRejection.AuthoringContract: authoringRejected++; break;
                        case CandidateRejection.MeshOrMaterial: meshRejected++; break;
                        case CandidateRejection.RenderPose: poseRejected++; break;
                        case CandidateRejection.PickingPass: passRejected++; break;
                    }
                }
            }
            }
            OmniSceneViewPerformanceDiagnostics.RecordCandidates(s_ObjectsById.Count-1);

            LastCandidateDiagnostic =
                $"total={targets.Count}, accepted={s_ObjectsById.Count - 1}, " +
                $"excluded={excludedCount}, disabled={disabledRejected}, " +
                $"hidden={hiddenRejected}, pickingDisabled={pickingDisabledRejected}, " +
                $"inactive={inactiveRejected}, layer={layerRejected}, " +
                $"authoring={authoringRejected}, mesh={meshRejected}, " +
                $"pose={poseRejected}, pass={passRejected}, " +
                $"contract={projectionContract}";

            if (s_ObjectsById.Count <= 1)
            {
                s_HitIds.Clear();
                return new PickResult(
                    PickStatus.Miss, null, PickFailureStage.NoCandidates, 0, 0, 0);
            }
            if (!EnsureResources(viewId, width, height))
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.Resources,
                    s_ObjectsById.Count - 1, 0, 0);
            }

            RenderTexture previous = RenderTexture.active;
            int drawCount = 0;
            int pickingMaterialCount = 0;
            try
            {
                using (OmniSceneViewPerformanceDiagnostics.PickRender.Auto())
                {
                s_Command.Clear();
                s_Command.SetRenderTarget(s_Target);
                ResolveDepthConventionForTesting(
                    SystemInfo.usesReversedZBuffer,
                    out CompareFunction depthTest,
                    out float clearDepth);
                for (int materialIndex = 0;
                     materialIndex < s_BrgPickingMaterials.Length;
                     materialIndex++)
                {
                    s_BrgPickingMaterials[materialIndex]
                        .SetInt(PickerZTestId, (int)depthTest);
                }
                s_Command.ClearRenderTarget(true, true, Color.clear, clearDepth);
                Matrix4x4 projection = BuildPickProjection(
                    camera.pixelWidth, camera.pixelHeight, sampleCenter, width, height);
                Matrix4x4 pickerView = projectionContract == ProjectionContract.Radial
                    ? Matrix4x4.identity
                    : camera.worldToCameraMatrix;
                s_Command.SetViewProjectionMatrices(
                    pickerView, projection * camera.projectionMatrix);

                int objectIndex = 0;
                for (int i = 0; i < targets.Count; i++)
                {
                    Renderer renderer = targets[i];
                if (renderer != null && excluded != null && excluded.Contains(renderer.gameObject)) continue;
                    if (!CanDraw(
                            renderer, camera, in context, in snapshot,
                            projectionContract,
                            out Omni.Rendering.Radial.DrawTransform radialTransform,
                            out _))
                    {
                        continue;
                    }

                    objectIndex++;
                    s_Block.Clear();
                    // SRPのUNITY_MATRIX_PはSetViewProjectionMatricesだけでは更新されないため明示します。
                    Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(projection * camera.projectionMatrix, true);
                    s_Block.SetMatrix("_OmniPickerProjection", gpuProjection);
                    s_Block.SetMatrix("_OmniPickerViewProjection", gpuProjection * camera.worldToCameraMatrix);
                    Matrix4x4 objectMatrix;
                    if (projectionContract == ProjectionContract.Radial)
                    {
                        WriteGpuFrame(s_Block, in snapshot.GpuFrame);
                        WriteRadialTransform(
                            s_Block, in radialTransform,
                            RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer));
                        objectMatrix = Matrix4x4.identity;
                    }
                    else
                    {
                        // Radial対応Shaderを使うRendererでもUnity表示と同じnative matrixへ
                        // 強制します。直前Cameraのglobal packetやMaterial cacheを参照しません。
                        s_Block.SetFloat(UseRadialTransformId, 0.0f);
                        s_Block.SetFloat(UseRigidAnchorId, 0.0f);
                        s_Block.SetFloat(LabelVisibleId, 1.0f);
                        objectMatrix = renderer.localToWorldMatrix;
                    }
                    Color encodedSelectionId = EncodeSelectionId(objectIndex);
                    Vector4 encodedSelectionVector = new(
                        encodedSelectionId.r, encodedSelectionId.g,
                        encodedSelectionId.b, encodedSelectionId.a);
                    // _SelectionIDは生成済みPicking PassのHLSLグローバルであり、
                    // ShaderLab Propertiesには無いため、MPBだけでなくCommandBufferの
                    // グローバル値もDrawMesh直前に設定します。Color APIを避けて
                    // 色空間変換がIDへ混入しないようVector4で渡します。
                    s_Block.SetVector(SelectionId, encodedSelectionVector);
                    s_Command.SetGlobalVector(SelectionId, encodedSelectionVector);

                    Mesh mesh = ResolveMesh(renderer);
                    Material[] materials = GetSharedMaterials(renderer);
                    int subMeshCount = Mathf.Min(
                        mesh.subMeshCount, materials == null ? 0 : materials.Length);
                    for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
                    {
                        Material material = materials[subMesh];
                        if (material == null)
                        {
                            continue;
                        }

                        if (TryResolvePickingPass(
                                renderer, material,
                                out Material pickingMaterial, out int pass))
                        {
                            pickingMaterialCount++;
                            s_Command.DrawMesh(
                                mesh, objectMatrix, pickingMaterial, subMesh, pass, s_Block);
                            drawCount++;
                        }
                    }
                }

                // 次のScene View描画へPicking IDが漏れないよう、コマンド列内で既定値へ戻します。
                s_Command.SetGlobalVector(SelectionId, Vector4.zero);
                s_Command.SetViewProjectionMatrices(
                    camera.worldToCameraMatrix, camera.projectionMatrix);
                Graphics.ExecuteCommandBuffer(s_Command);
                OmniSceneViewPerformanceDiagnostics.RecordDraws(
                    drawCount,
                    pickingMaterialCount);
                }

                RenderTexture.active = s_Target;
                NativeArray<Color32> pixels;
                using (OmniSceneViewPerformanceDiagnostics.PickReadback.Auto())
                {
                    s_Readback.ReadPixels(
                        new Rect(0.0f, 0.0f, width, height), 0, 0, false);
                    s_Readback.Apply(false, false);
                    pixels = s_Readback.GetRawTextureData<Color32>();
                    OmniSceneViewPerformanceDiagnostics.RecordSynchronousReadback();
                }

                if (clickPick)
                {
                    int selectedPixel = samplePixelIndex >= 0 ? samplePixelIndex :
                        ResolveNearestPixel(pixels, width, height, s_ObjectsById.Count - 1);
                    int id = selectedPixel >= 0 && selectedPixel < pixels.Length
                        ? DecodeSelectionId(pixels[selectedPixel]) : 0;
                    if (id > 0 && id < s_ObjectsById.Count)
                    {
                        return new PickResult(
                            PickStatus.Hit, s_ObjectsById[id], PickFailureStage.None,
                            s_ObjectsById.Count - 1, drawCount, id, selectedPixel);
                    }

                    return new PickResult(
                        PickStatus.Miss, null, PickFailureStage.None,
                        s_ObjectsById.Count - 1, drawCount, 0);
                }

                s_HitIds.Clear();
                for (int i = 0; i < pixels.Length; i++)
                {
                    int id = DecodeSelectionId(pixels[i]);
                    if (id > 0 && id < s_ObjectsById.Count)
                    {
                        s_HitIds.Add(id);
                    }
                }

                return new PickResult(
                    s_HitIds.Count == 0 ? PickStatus.Miss : PickStatus.Hit,
                    null, PickFailureStage.None, s_ObjectsById.Count - 1, drawCount, 0);
            }
            catch
            {
                s_HitIds.Clear();
                return new PickResult(
                    PickStatus.RenderError, null, PickFailureStage.CommandBuffer,
                    s_ObjectsById.Count - 1, 0, 0);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private static bool CanDraw(
            Renderer renderer,
            Camera camera,
            in Omni.Logical.SceneViewRenderContext context,
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            ProjectionContract projectionContract,
            out Omni.Rendering.Radial.DrawTransform radialTransform,
            out CandidateRejection rejection)
        {
            radialTransform = default;
            rejection = CandidateRejection.None;
            if (renderer == null || !renderer.enabled)
            {
                rejection = CandidateRejection.Disabled;
                return false;
            }
            if (SceneVisibilityManager.instance.IsHidden(renderer.gameObject))
            {
                rejection = CandidateRejection.SceneHidden;
                return false;
            }
            if (SceneVisibilityManager.instance.IsPickingDisabled(renderer.gameObject))
            {
                rejection = CandidateRejection.PickingDisabled;
                return false;
            }
            if (!renderer.gameObject.activeInHierarchy)
            {
                rejection = CandidateRejection.Inactive;
                return false;
            }
            if ((camera.cullingMask & (1 << renderer.gameObject.layer)) == 0)
            {
                rejection = CandidateRejection.LayerMask;
                return false;
            }

            // Radial契約はAuthoring管理下（Legacy Radial対象またはBRG所有）だけへ絞ります。
            // 候補列（CollectAuthoringPickCandidates）はScene全体を含みますが、Unity契約
            // （未ワープ実Transformでのフォールバック）だけがそれをそのまま使います。
            // Radial管理外の対象は、この判定が無くても直後のTryResolveLogicalRenderPoseが
            // 失敗して除外されますが、Rendererの走査コストを先に断つためここでも弾きます。
            if (projectionContract == ProjectionContract.Radial &&
                !IsAuthoringPickCandidate(renderer))
            {
                rejection = CandidateRejection.AuthoringContract;
                return false;
            }

            Mesh mesh = ResolveMesh(renderer);
            Material[] materials = GetSharedMaterials(renderer);
            if (mesh == null || materials == null || materials.Length == 0)
            {
                rejection = CandidateRejection.MeshOrMaterial;
                return false;
            }

            if (projectionContract == ProjectionContract.Radial &&
                (!RadialGlobalRenderSystem.TryResolveRenderPose(
                     renderer, camera, in context, out Omni.Logical.RenderPose pose) ||
                 !Omni.Rendering.Radial.DrawTransform.TryCreate(
                     snapshot.WarpCenter, in pose, out radialTransform)))
            {
                rejection = CandidateRejection.RenderPose;
                return false;
            }

            int subMeshCount = Mathf.Min(mesh.subMeshCount, materials.Length);
            for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
            {
                Material material = materials[subMesh];
                if (TryResolvePickingPass(renderer, material, out Material _, out int _))
                {
                    return true;
                }
            }

            rejection = CandidateRejection.PickingPass;
            return false;
        }

        /// <summary>
        /// 候補判定とDraw提出が同じPicking Material/Pass契約を使うための唯一の入口です。
        /// BRG所有Rendererは元ShaderのEditor Picking Passを描かず、専用Radial Pickerを使います。
        /// </summary>
        private static bool TryResolvePickingPass(
            Renderer renderer,
            Material source,
            out Material pickingMaterial,
            out int pass)
        {
            pickingMaterial = null;
            pass = -1;
            if (renderer == null || source == null)
            {
                return false;
            }

            bool brgOwned =
                RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer);
            bool opaqueWithoutCutout =
                source.renderQueue < (int)RenderQueue.Transparent &&
                (!source.HasProperty("_AlphaClip") || source.GetFloat("_AlphaClip") < 0.5f);
            if (brgOwned || opaqueWithoutCutout)
            {
                // 候補列はRenderTexture等のEnsureResourcesより先に構築されます。
                // ここでMaterialだけ初期化しないと、初回は候補0→EnsureResources未到達となり、
                // BRG所有Rendererが永久にPick不能になる循環が発生します。
                if (!EnsureBrgPickingMaterial())
                {
                    return false;
                }
                pickingMaterial = GetBrgPickingMaterial(source);
                pass = pickingMaterial != null ? 0 : -1;
                return pass >= 0;
            }

            pickingMaterial = source;
            pass = source.FindPass(PickingPassName);
            return pass >= 0;
        }

        /// <summary>候補判定と実DrawのPass解決が一致することを単体テストします。</summary>
        internal static bool TryResolvePickingPassForTesting(
            Renderer renderer,
            Material source,
            out Material pickingMaterial,
            out int pass)
        {
            return TryResolvePickingPass(renderer, source, out pickingMaterial, out pass);
        }

        /// <summary>
        /// Scene全体のRendererを、クリック時だけ同じ候補列へ集めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 以前はLegacy Radial対象とBRG所有Authoring Rendererだけを候補にし、それ以外は
        /// <see cref="HandleUtility.PickGameObject(Vector2, bool)"/>へフォールバックしていました。
        /// そのフォールバックはScene BRGのPicking cullingを起動し得る（不正なFrustumで
        /// バックエンドを恒久停止させる既知の連鎖不具合があった）ため撤廃し、GPU Pickerを
        /// 唯一の選択正本にしました。Radial管理外のRendererも同じ候補列に含め、
        /// <see cref="CanDraw"/>がcontractごとに（Radial契約はAuthoring管理下だけ、Unity契約は
        /// 全件）描画対象を絞り込みます。
        /// </para>
        /// <para>
        /// <see cref="OmniSceneRendererRegistry"/>のキャッシュは、生成直後のRendererが
        /// Editorの遅延通知（<c>ObjectChangeEvents</c>等）を経て反映されるまで最新化されません
        /// （EditModeテストのようにGameObjectを作った直後同期にクリックを再現する経路では
        /// 古いまま拾えない）。クリックはユーザー操作起点で毎フレームは発生しないため、ここは
        /// <see cref="UnityEngine.Object.FindObjectsByType{T}(FindObjectsInactive)"/>で
        /// クリックのたびに正本のScene状態を読み直します。
        /// </para>
        /// </remarks>
        private static void CollectAuthoringPickCandidates(List<Renderer> destination)
        {
            using (OmniSceneViewPerformanceDiagnostics.PickCollectCandidates.Auto())
            {
            destination.Clear();
            Renderer[] all = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Include);
            for (int i = 0; i < all.Length; i++)
            {
                Renderer renderer = all[i];
                if (renderer != null)
                {
                    destination.Add(renderer);
                }
            }
            OmniSceneViewPerformanceDiagnostics.RecordCollectedRenderers(destination.Count);
            }
        }

        private static Material[] GetSharedMaterials(Renderer renderer)
        {
            OmniSceneViewPerformanceDiagnostics.RecordSharedMaterialsGet();
            return renderer.sharedMaterials;
        }

        private static bool IsAuthoringPickCandidate(Renderer renderer)
        {
            return renderer != null &&
                (!RadialGlobalRenderSystem.IsWarpExcluded(renderer) ||
                 RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer));
        }

        /// <summary>BRG所有権と明示Warp除外を区別する単体テスト入口です。</summary>
        internal static bool IsAuthoringPickCandidateForTesting(Renderer renderer)
        {
            return IsAuthoringPickCandidate(renderer);
        }

        /// <summary>実クリックと同じAuthoring候補結合を単体テストへ公開します。</summary>
        internal static void CollectAuthoringPickCandidatesForTesting(List<Renderer> destination)
        {
            CollectAuthoringPickCandidates(destination);
        }

        private static Mesh ResolveMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned)
            {
                return skinned.sharedMesh;
            }

            return renderer != null && renderer.TryGetComponent(
                out MeshFilter filter) ? filter.sharedMesh : null;
        }

        private static Rect ClipToCamera(Rect rect, Camera camera)
        {
            float width = camera == null ? 0.0f : camera.pixelWidth;
            float height = camera == null ? 0.0f : camera.pixelHeight;
            float xMin = Mathf.Clamp(Mathf.Min(rect.xMin, rect.xMax), 0.0f, width);
            float yMin = Mathf.Clamp(Mathf.Min(rect.yMin, rect.yMax), 0.0f, height);
            float xMax = Mathf.Clamp(Mathf.Max(rect.xMin, rect.xMax), 0.0f, width);
            float yMax = Mathf.Clamp(Mathf.Max(rect.yMin, rect.yMax), 0.0f, height);
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        private static Matrix4x4 BuildPickProjection(
            int cameraWidth, int cameraHeight, Vector2 center, int targetWidth, int targetHeight)
        {
            float width = Mathf.Max(1.0f, cameraWidth);
            float height = Mathf.Max(1.0f, cameraHeight);
            float normalizedX = (center.x / width) * 2.0f - 1.0f;
            float normalizedY = 1.0f - (center.y / height) * 2.0f;
            float scaleX = width / Mathf.Max(1.0f, targetWidth);
            float scaleY = height / Mathf.Max(1.0f, targetHeight);

            Matrix4x4 result = Matrix4x4.identity;
            result.m00 = scaleX;
            result.m03 = -normalizedX * scaleX;
            result.m11 = scaleY;
            result.m13 = -normalizedY * scaleY;
            return result;
        }

        private static int ResolveNearestSelectionId(
            NativeArray<Color32> pixels, int width, int height, int objectCount)
        {
            int index = ResolveNearestPixel(pixels, width, height, objectCount);
            return index < 0 ? 0 : DecodeSelectionId(pixels[index]);
        }

        /// <summary>背後の列挙でも同じ画素を使い、隣の物体へ選択が逸れないようにします。</summary>
        private static int ResolveNearestPixel(
            NativeArray<Color32> pixels, int width, int height, int objectCount)
        {
            if (!pixels.IsCreated || width <= 0 || height <= 0 || objectCount <= 0) return -1;
            float centerX = (width - 1) * 0.5f;
            float centerY = (height - 1) * 0.5f;
            int best = -1;
            float bestDistance = float.PositiveInfinity;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    if (index >= pixels.Length) continue;
                    int id = DecodeSelectionId(pixels[index]);
                    if (id <= 0 || id > objectCount) continue;
                    float distance = (x-centerX)*(x-centerX) + (y-centerY)*(y-centerY);
                    if (distance < bestDistance) { best = index; bestDistance = distance; }
                }
            return best;
        }

        internal static void ResolveDepthConventionForTesting(
            bool usesReversedZ, out CompareFunction depthTest, out float clearDepth)
        {
            // ShaderLabの比較関数はUnityがreversed-Zへ変換します。ここで二重反転しません。
            depthTest = CompareFunction.LessEqual;
            // ClearRenderTargetもUnityがGPUのfar値へ変換します。APIには常に1を渡します。
            clearDepth = 1.0f;
        }

        private static Color EncodeSelectionId(int id)
        {
            uint value = (uint)Mathf.Max(0, id);
            return new Color(
                (value & 0xffu) / 255.0f,
                ((value >> 8) & 0xffu) / 255.0f,
                ((value >> 16) & 0xffu) / 255.0f,
                1.0f);
        }

        private static int DecodeSelectionId(Color32 color)
        {
            return color.r | (color.g << 8) | (color.b << 16);
        }

        private static void WriteGpuFrame(MaterialPropertyBlock block, in Omni.Rendering.Radial.GpuFrame frame)
        {
            block.SetFloat(RadialScaleId, frame.RadialScale);
            block.SetFloat(RadialModeId, frame.Mode);
            block.SetFloat(LinearRadiusId, frame.LinearRadius);
            block.SetFloat(Log2ViewScaleId, frame.Log2ViewScale);
            block.SetVector(EyeRelativeId, frame.EyeRelative);
            block.SetFloat(EyeRelativeExponentId, frame.EyeRelativeExponent);
            block.SetVector(ViewRow0Id, frame.ViewRow0);
            block.SetVector(ViewRow1Id, frame.ViewRow1);
            block.SetVector(ViewRow2Id, frame.ViewRow2);
        }

        private static void WriteRadialTransform(
            MaterialPropertyBlock block, in Omni.Rendering.Radial.DrawTransform transform, bool rigidAnchor)
        {
            block.SetFloat(UseRadialTransformId, 1.0f);
            Vector3 relative = transform.RelativePositionMantissa;
            block.SetVector(
                RadialTransformRelativeId,
                new Vector4(relative.x, relative.y, relative.z, 0.0f));
            block.SetVector(
                RadialTransformExponentsId,
                new Vector4(
                    transform.RelativePositionExponent,
                    transform.BasisExponent,
                    0.0f,
                    transform.PrecisionGuaranteed ? 1.0f : 0.0f));
            block.SetVector(RadialTransformBasisRow0Id, transform.BasisRow0);
            block.SetVector(RadialTransformBasisRow1Id, transform.BasisRow1);
            block.SetVector(RadialTransformBasisRow2Id, transform.BasisRow2);
            block.SetVector(RadialTransformNormalRow0Id, transform.NormalRow0);
            block.SetVector(RadialTransformNormalRow1Id, transform.NormalRow1);
            block.SetVector(RadialTransformNormalRow2Id, transform.NormalRow2);
            block.SetFloat(UseRigidAnchorId, rigidAnchor ? 1.0f : 0.0f);
            block.SetFloat(LabelVisibleId, 1.0f);
        }

        private static bool EnsureResources(EntityId viewId, int width, int height)
        {
            if (!EnsureBrgPickingMaterial())
            {
                return false;
            }

            if (s_Resources.TryGetValue(viewId, out PickerResources existing) &&
                existing.Target != null && existing.Readback != null &&
                existing.Command != null && existing.Block != null &&
                existing.Width == width && existing.Height == height &&
                existing.Target.IsCreated())
            {
                BindActiveResources(viewId, existing);
                return true;
            }

            if (existing != null)
            {
                ReleasePickerResources(existing);
                s_Resources.Remove(viewId);
            }

            var resources = new PickerResources
            {
                Width = width,
                Height = height,
                Block = new MaterialPropertyBlock(),
                Command = new CommandBuffer { name = "Omni Self-Centered Radial Picking" },
            };

            try
            {
                resources.Target = new RenderTexture(
                    width, height, 24,
                    RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.Linear)
                {
                    name = "Omni Self-Centered Radial Picking",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    antiAliasing = 1,
                };
                resources.Target.Create();
                resources.Readback = new Texture2D(
                    width, height, TextureFormat.RGBA32, false, true)
                {
                    name = "Omni Self-Centered Radial Picking Readback",
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            catch
            {
                ReleasePickerResources(resources);
                return false;
            }

            s_Resources[viewId] = resources;
            BindActiveResources(viewId, resources);
            return true;
        }

        private static bool EnsureHoverMaskResources(
            EntityId viewId,
            int width,
            int height,
            out HoverMaskResources resources)
        {
            resources = null;
            if (!EnsureBrgPickingMaterial())
            {
                return false;
            }

            if (s_HoverMaskResources.TryGetValue(viewId, out HoverMaskResources existing) &&
                existing.Target != null && existing.Command != null && existing.Block != null &&
                existing.Width == width && existing.Height == height &&
                existing.Target.IsCreated())
            {
                resources = existing;
                return true;
            }

            if (existing != null)
            {
                ReleaseHoverMaskResources(existing);
                s_HoverMaskResources.Remove(viewId);
            }

            resources = new HoverMaskResources
            {
                Width = width,
                Height = height,
                Block = new MaterialPropertyBlock(),
                Command = new CommandBuffer { name = "Omni Hover ID Mask" },
            };
            try
            {
                resources.Target = new RenderTexture(
                    width,
                    height,
                    24,
                    RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.Linear)
                {
                    name = "Omni Hover ID Mask",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    antiAliasing = 1,
                };
                resources.Target.Create();
            }
            catch
            {
                ReleaseHoverMaskResources(resources);
                resources = null;
                return false;
            }

            s_HoverMaskResources[viewId] = resources;
            return true;
        }

        private static bool EnsureBrgPickingMaterial()
        {
            if (s_BrgPickingMaterials[0] != null &&
                s_BrgPickingMaterials[1] != null &&
                s_BrgPickingMaterials[2] != null)
            {
                return true;
            }

            Shader shader = Shader.Find(BrgPickingShaderName);
            if (shader == null || !shader.isSupported)
            {
                return false;
            }

            for (int index = 0; index < s_BrgPickingMaterials.Length; index++)
            {
                if (s_BrgPickingMaterials[index] != null)
                {
                    UnityEngine.Object.DestroyImmediate(s_BrgPickingMaterials[index]);
                }

                s_BrgPickingMaterials[index] = new Material(shader)
                {
                    name = $"Omni BRG Radial GPU Picker ({(CullMode)index})",
                    hideFlags = HideFlags.HideAndDontSave,
                };
                s_BrgPickingMaterials[index].SetInt(PickerCullId, index);
            }

            return true;
        }

        private static Material GetBrgPickingMaterial(Material source)
        {
            CullMode mode = ResolveCullModeForTesting(source);
            return s_BrgPickingMaterials[Mathf.Clamp((int)mode, 0, 2)];
        }

        internal static CullMode ResolveCullModeForTesting(Material source)
        {
            if (source == null) return CullMode.Back;
            if (source.HasProperty("_Cull"))
            {
                return (CullMode)Mathf.Clamp(
                    Mathf.RoundToInt(source.GetFloat("_Cull")), 0, 2);
            }

            if (source.HasProperty("_CullMode"))
            {
                return (CullMode)Mathf.Clamp(
                    Mathf.RoundToInt(source.GetFloat("_CullMode")), 0, 2);
            }

            return CullMode.Back;
        }

        private static void BindActiveResources(
            EntityId viewId, PickerResources resources)
        {
            s_Block = resources.Block;
            s_Command = resources.Command;
            s_Target = resources.Target;
            s_Readback = resources.Readback;
        }

        private static void ReleaseResources()
        {
            foreach (PickerResources resources in s_Resources.Values)
            {
                ReleasePickerResources(resources);
            }

            s_Resources.Clear();
            foreach (HoverMaskResources resources in s_HoverMaskResources.Values)
            {
                ReleaseHoverMaskResources(resources);
            }
            s_HoverMaskResources.Clear();
            s_Block = null;
            s_Command = null;
            s_Target = null;
            s_Readback = null;
            for (int index = 0; index < s_BrgPickingMaterials.Length; index++)
            {
                if (s_BrgPickingMaterials[index] == null) continue;
                UnityEngine.Object.DestroyImmediate(s_BrgPickingMaterials[index]);
                s_BrgPickingMaterials[index] = null;
            }
            s_ObjectsById.Clear();
            s_AuthoringCandidates.Clear();
            s_HitIds.Clear();
        }

        private static void ReleaseHoverMaskResources(HoverMaskResources resources)
        {
            if (resources == null)
            {
                return;
            }

            resources.Command?.Release();
            if (resources.Target != null)
            {
                resources.Target.Release();
                UnityEngine.Object.DestroyImmediate(resources.Target);
            }
        }

        internal static void ReleaseHoverMask(EntityId viewId)
        {
            if (!s_HoverMaskResources.TryGetValue(
                    viewId, out HoverMaskResources resources))
            {
                return;
            }

            ReleaseHoverMaskResources(resources);
            s_HoverMaskResources.Remove(viewId);
        }

        private static void ReleasePickerResources(PickerResources resources)
        {
            if (resources == null)
            {
                return;
            }

            if (resources.Command != null)
            {
                resources.Command.Release();
                resources.Command = null;
            }

            if (resources.Readback != null)
            {
                UnityEngine.Object.DestroyImmediate(resources.Readback);
                resources.Readback = null;
            }

            if (resources.Target != null)
            {
                resources.Target.Release();
                UnityEngine.Object.DestroyImmediate(resources.Target);
                resources.Target = null;
            }

            resources.Block = null;
            resources.Width = 0;
            resources.Height = 0;
        }
    }
}
