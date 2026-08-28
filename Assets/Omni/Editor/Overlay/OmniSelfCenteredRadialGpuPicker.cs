using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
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

        /// <summary>GPU Pickerの結果と、同一MouseUp内での失敗段階を保持します。</summary>
        internal readonly struct PickResult
        {
            internal PickResult(
                PickStatus status,
                GameObject hit,
                PickFailureStage failureStage,
                int candidateCount,
                int drawCount,
                int decodedId)
            {
                Status = status;
                Hit = hit;
                FailureStage = failureStage;
                CandidateCount = candidateCount;
                DrawCount = drawCount;
                DecodedId = decodedId;
            }

            internal PickStatus Status { get; }
            internal GameObject Hit { get; }
            internal PickFailureStage FailureStage { get; }
            internal int CandidateCount { get; }
            internal int DrawCount { get; }
            internal int DecodedId { get; }
        }

        private const int ClickPickSize = 7;
        private const string PickingPassName = "ScenePickingPass";

        private static readonly int SelectionId = Shader.PropertyToID("_SelectionID");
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
        private static readonly HashSet<int> s_HitIds = new();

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

        private static readonly Dictionary<EntityId, PickerResources> s_Resources = new();
        private static MaterialPropertyBlock s_Block;
        private static CommandBuffer s_Command;
        private static RenderTexture s_Target;
        private static Texture2D s_Readback;

        static OmniSelfCenteredRadialGpuPicker()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseResources;
            EditorApplication.quitting += ReleaseResources;
        }

        /// <summary>クリック位置の最前面 Radial GameObject を同期取得します。</summary>
        internal static PickStatus TryPick(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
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
            in SceneViewLogicalRenderContext context,
            Vector2 guiPosition)
        {
            if (!float.IsFinite(guiPosition.x) || !float.IsFinite(guiPosition.y))
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            if (!TryPrepare(sceneView, out RadialViewSnapshot snapshot, out PickFailureStage stage))
            {
                return new PickResult(PickStatus.NotReady, null, stage, 0, 0, 0);
            }

            // Rectの中心は半ピクセルずれるため、クリック座標そのものを中心として渡します。
            Rect region = new(guiPosition.x, guiPosition.y, 1.0f, 1.0f);
            return RenderAndRead(
                sceneView.GetEntityId(), sceneView.camera, in context, in snapshot, region,
                guiPosition, ClickPickSize, ClickPickSize, true);
        }

        /// <summary>指定矩形に含まれる Radial GameObject を同期取得します。</summary>
        internal static PickStatus TryPickRect(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            Rect guiRect,
            List<GameObject> hits)
        {
            if (hits == null)
            {
                return PickStatus.NotReady;
            }

            hits.Clear();
            s_HitIds.Clear();
            if (!TryPrepare(sceneView, out RadialViewSnapshot snapshot, out _))
            {
                return PickStatus.NotReady;
            }

            Rect clipped = ClipToCamera(guiRect, sceneView.camera);
            if (clipped.width <= 0.0f || clipped.height <= 0.0f)
            {
                return PickStatus.Miss;
            }

            int width = Mathf.Clamp(
                Mathf.CeilToInt(clipped.width), 1, sceneView.camera.pixelWidth);
            int height = Mathf.Clamp(
                Mathf.CeilToInt(clipped.height), 1, sceneView.camera.pixelHeight);
            PickStatus status = RenderAndRead(
                sceneView.GetEntityId(), sceneView.camera, in context, in snapshot, clipped,
                clipped.center, width, height, false).Status;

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

            return hits.Count > 0 ? PickStatus.Hit : status;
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

        private static bool TryPrepare(
            SceneView sceneView,
            out RadialViewSnapshot snapshot,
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

        private static bool IsUsableSnapshot(
            Camera camera, out RadialViewSnapshot snapshot)
        {
            snapshot = default;
            return camera != null &&
                   RadialViewRegistry.TryGetLatest(camera.GetEntityId(), out snapshot) &&
                   IsUsableSnapshot(in snapshot);
        }

        internal static bool IsUsableSnapshotForTesting(in RadialViewSnapshot snapshot)
        {
            return IsUsableSnapshot(in snapshot);
        }

        private static bool IsUsableSnapshot(in RadialViewSnapshot snapshot)
        {
            // 自己中心だけでなく、基準カメラをワープ中心にしたScene Viewの
            // 圧縮Radial表示も同じGPUフレームで描きます。どちらもGpuFrameと
            // WarpCenterが有効なら、Picking Passの頂点ワープ条件は表示と一致します。
            return snapshot.IsRadialActive &&
                   !snapshot.IsFailOpen && snapshot.GpuFrame.IsUsable &&
                   snapshot.LogicalFrustum.IsValid;
        }

        private static PickResult RenderAndRead(
            EntityId viewId,
            Camera camera,
            in SceneViewLogicalRenderContext context,
            in RadialViewSnapshot snapshot,
            Rect region,
            Vector2 sampleCenter,
            int width,
            int height,
            bool clickPick)
        {
            if (camera == null || width <= 0 || height <= 0)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            s_ObjectsById.Clear();
            s_ObjectsById.Add(null);
            IReadOnlyList<Renderer> targets = RadialGlobalRenderSystem.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer renderer = targets[i];
                if (CanDraw(renderer, camera, in context, in snapshot, out _))
                {
                    s_ObjectsById.Add(renderer.gameObject);
                }
            }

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
            try
            {
                s_Command.Clear();
                s_Command.SetRenderTarget(s_Target);
                s_Command.ClearRenderTarget(true, true, Color.clear);
                Matrix4x4 projection = BuildPickProjection(
                    camera.pixelWidth, camera.pixelHeight, sampleCenter, width, height);
                s_Command.SetViewProjectionMatrices(
                    Matrix4x4.identity, projection * camera.projectionMatrix);

                int objectIndex = 0;
                int drawCount = 0;
                for (int i = 0; i < targets.Count; i++)
                {
                    Renderer renderer = targets[i];
                    if (!CanDraw(
                            renderer, camera, in context, in snapshot,
                            out RadialTransform radialTransform))
                    {
                        continue;
                    }

                    objectIndex++;
                    s_Block.Clear();
                    WriteGpuFrame(s_Block, in snapshot.GpuFrame);
                    WriteRadialTransform(
                        s_Block, in radialTransform,
                        RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer));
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
                    Material[] materials = renderer.sharedMaterials;
                    int subMeshCount = Mathf.Min(
                        mesh.subMeshCount, materials == null ? 0 : materials.Length);
                    for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
                    {
                        Material material = materials[subMesh];
                        if (material == null)
                        {
                            continue;
                        }

                        int pass = material.FindPass(PickingPassName);
                        if (pass >= 0)
                        {
                            s_Command.DrawMesh(
                                mesh, Matrix4x4.identity, material, subMesh, pass, s_Block);
                            drawCount++;
                        }
                    }
                }

                // 次のScene View描画へPicking IDが漏れないよう、コマンド列内で既定値へ戻します。
                s_Command.SetGlobalVector(SelectionId, Vector4.zero);
                s_Command.SetViewProjectionMatrices(
                    Matrix4x4.identity, camera.projectionMatrix);
                Graphics.ExecuteCommandBuffer(s_Command);

                RenderTexture.active = s_Target;
                s_Readback.ReadPixels(
                    new Rect(0.0f, 0.0f, width, height), 0, 0, false);
                s_Readback.Apply(false, false);
                NativeArray<Color32> pixels = s_Readback.GetRawTextureData<Color32>();

                if (clickPick)
                {
                    int id = ResolveNearestSelectionId(
                        pixels, width, height, s_ObjectsById.Count - 1);
                    if (id > 0 && id < s_ObjectsById.Count)
                    {
                        return new PickResult(
                            PickStatus.Hit, s_ObjectsById[id], PickFailureStage.None,
                            s_ObjectsById.Count - 1, drawCount, id);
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
            in SceneViewLogicalRenderContext context,
            in RadialViewSnapshot snapshot,
            out RadialTransform radialTransform)
        {
            radialTransform = default;
            if (renderer == null || !renderer.enabled ||
                !renderer.gameObject.activeInHierarchy ||
                RadialGlobalRenderSystem.IsWarpExcluded(renderer) ||
                (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0)
            {
                return false;
            }

            Mesh mesh = ResolveMesh(renderer);
            Material[] materials = renderer.sharedMaterials;
            if (mesh == null || materials == null || materials.Length == 0 ||
                !RadialGlobalRenderSystem.TryResolveLogicalRenderPose(
                    renderer, camera, in context, out LogicalRenderPose pose) ||
                !RadialTransform.TryCreate(
                    snapshot.WarpCenter, in pose, out radialTransform))
            {
                return false;
            }

            int subMeshCount = Mathf.Min(mesh.subMeshCount, materials.Length);
            for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
            {
                Material material = materials[subMesh];
                if (material != null && material.FindPass(PickingPassName) >= 0)
                {
                    return true;
                }
            }

            return false;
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
            if (pixels == null || width <= 0 || height <= 0 || objectCount <= 0)
            {
                return 0;
            }

            float centerX = (width - 1) * 0.5f;
            float centerY = (height - 1) * 0.5f;
            int bestId = 0;
            float bestDistance = float.PositiveInfinity;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    if (index >= pixels.Length)
                    {
                        continue;
                    }

                    int id = DecodeSelectionId(pixels[index]);
                    if (id <= 0 || id > objectCount)
                    {
                        continue;
                    }

                    float dx = x - centerX;
                    float dy = y - centerY;
                    float distance = dx * dx + dy * dy;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestId = id;
                    }
                }
            }

            return bestId;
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

        private static void WriteGpuFrame(MaterialPropertyBlock block, in RadialGpuFrame frame)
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
            MaterialPropertyBlock block, in RadialTransform transform, bool rigidAnchor)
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
            s_Block = null;
            s_Command = null;
            s_Target = null;
            s_Readback = null;
            s_ObjectsById.Clear();
            s_HitIds.Clear();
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
