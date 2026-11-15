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
            /// <summary>候補が 0 件で、内部の準備不足・失敗（メッシュ／材質、描画姿勢、Picking Pass）の棄却がある。</summary>
            CandidatesNotPrepared,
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
        // 見えている描画が交点方式(面と視線の交点)の SubShader を持つ材質用。表示と選択の奥行きを同じ方式にする。
        private const string FacePlanePickingShaderName = "Hidden/Omni/RadialGpuPickerFacePlane";
        private static readonly ShaderTagId s_FacePlaneTag = new ShaderTagId("OmniRadialDepth");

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

        /// <summary>
        /// 候補判定の結果をDraw提出まで持ち越す1Rendererぶんの記録です。
        /// 判定とDraw提出で姿勢・Mesh・Materialを引き直さず、同じ値で1回だけ評価します。
        /// </summary>
        private struct DrawEntry
        {
            public Renderer Renderer;
            public Omni.Rendering.Radial.DrawTransform Transform;
            public Mesh Mesh;
            public int ItemStart;
            public int ItemCount;
        }

        private struct DrawItem
        {
            public Material Material;
            public Material SourceMaterial;
            public int SubMesh;
            public int Pass;
        }

        private static readonly List<DrawEntry> s_DrawEntries = new();
        private static readonly List<DrawItem> s_DrawItems = new();
        private static readonly int[] s_RejectionCounts =
            new int[(int)CandidateRejection.PickingPass + 1];
        private static int s_ExcludedCount;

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
            public Texture2D Readback;
            public int Width;
            public int Height;

            // 全画面IDフレームの内容です。Objects[id]がID画素に対応し、0は背景です。
            public readonly List<GameObject> Objects = new();
            public readonly Dictionary<GameObject, int> IndexOf = new();
            public HoverFrameKey Key;
            public OmniRenderCacheStamp Stamp;
            public bool FrameValid;

            // このフレームへ描いたRendererと、描いたときの姿勢（localToWorldMatrix）のまとめ値です。
            // 再利用の前に同じRendererの今の姿勢と比べ、Editorへの通知なしに動いた物を見つけます。
            public readonly List<Renderer> PoseRenderers = new();
            public ulong PoseSignature;

            // このフレームを作ったときの、内部の理由（メッシュ／材質・描画姿勢・Picking Pass）の棄却数です。
            // フレームは再利用されるので、候補が 0 件のときに Miss か NotReady かを後から決めるために残します。
            public int MeshOrMaterialRejections;
            public int RenderPoseRejections;
            public int PickingPassRejections;

            // Readbackへ現在のフレームの画素が入っているかです。輪郭の合成にはGPUのマスクだけを使い、
            // 画素の読み戻し（GPU待ち）はポインター判定が要求したときだけ行います。
            public bool PixelsValid;

            // ホバー輪郭用の、対象単体だけを描いたIDマスクです。遮蔽する他の物体を描かないため、
            // 輪郭は対象の外形だけになります。全画面IDフレームとは独立に再利用します。
            public RenderTexture OutlineTarget;
            public GameObject OutlineObject;
            public HoverFrameKey OutlineKey;
            public OmniRenderCacheStamp OutlineStamp;
            public bool OutlineValid;
            public readonly List<Renderer> OutlinePoseRenderers = new();
            public ulong OutlinePoseSignature;
        }

        private static readonly Dictionary<EntityId, PickerResources> s_Resources = new();
        private static readonly Dictionary<EntityId, HoverMaskResources> s_HoverMaskResources = new();
        private static MaterialPropertyBlock s_Block;
        private static readonly int s_ConservativeDepthId = Shader.PropertyToID("_OmniRadialConservativeDepth");
        private static readonly MaterialPropertyBlock s_SourceProperties = new MaterialPropertyBlock();
        // Submesh block replaces renderer block if nonempty, as in Unity's Renderer property-block contract.
        internal static float ResolveConservativeDepth(Renderer renderer, Material source, int subMesh)
        {
            if (renderer == null || source == null || !source.HasProperty(s_ConservativeDepthId) ||
                !string.Equals(Omni.Converter.OmniUrpSubshader.Tag(source.shader, "OmniRadialConservativeDepth", ""), "True", StringComparison.OrdinalIgnoreCase)) return 0f;
            s_SourceProperties.Clear();renderer.GetPropertyBlock(s_SourceProperties, subMesh);
            if (s_SourceProperties.isEmpty) renderer.GetPropertyBlock(s_SourceProperties);
            float value = s_SourceProperties.HasFloat(s_ConservativeDepthId)
                ? s_SourceProperties.GetFloat(s_ConservativeDepthId) : source.GetFloat(s_ConservativeDepthId);
            return float.IsFinite(value) && value > 0.5f ? 1f : 0f;
        }

        private static CommandBuffer s_Command;
        private static RenderTexture s_Target;
        private static Texture2D s_Readback;
        private static readonly Material[] s_BrgPickingMaterials = new Material[3];
        private static readonly Material[] s_FacePlanePickingMaterials = new Material[3];

        static OmniSelfCenteredRadialGpuPicker()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseResources;
            EditorApplication.quitting += ReleaseResources;
            EditorApplication.hierarchyChanged += BumpSceneRevision;
            EditorApplication.projectChanged += BumpSceneRevision;
            Undo.undoRedoPerformed += BumpSceneRevision;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => BumpSceneRevision();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => BumpSceneRevision();
            SceneVisibilityManager.visibilityChanged += BumpSceneRevision;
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
        /// 全画面IDフレームを描き直さずに再利用できる入力です。カメラ・投影・Radial GPU frameと、
        /// Sceneの変更世代だけを比較します。ポインター位置は含めません。
        /// 通知なしに動いた物は、このキーではなく、描いたRendererの姿勢のまとめ値
        /// （<see cref="ComputePoseSignature"/>）で見つけます。
        /// </summary>
        private readonly struct HoverFrameKey : IEquatable<HoverFrameKey>
        {
            private readonly ProjectionContract m_Contract;
            private readonly Vector3 m_Position;
            private readonly Quaternion m_Rotation;
            private readonly Matrix4x4 m_Projection;
            private readonly int m_Width;
            private readonly int m_Height;
            private readonly int m_CullingMask;
            private readonly Omni.Logical.Position3 m_WarpCenter;
            private readonly Omni.Rendering.Radial.GpuFrame m_GpuFrame;
            private readonly Omni.Logical.Position3 m_ContextPivot;
            private readonly Vector3 m_ContextPhysicalPivot;
            private readonly ulong m_SceneRevision;
            private readonly ulong m_LogicalGeneration;
            private readonly int m_PlayFrame;

            private HoverFrameKey(
                Camera camera,
                ProjectionContract contract,
                in Omni.Rendering.Radial.ViewSnapshot snapshot,
                in Omni.Logical.SceneViewRenderContext context)
            {
                m_Contract = contract;
                m_Position = camera.transform.position;
                m_Rotation = camera.transform.rotation;
                m_Projection = camera.projectionMatrix;
                m_Width = camera.pixelWidth;
                m_Height = camera.pixelHeight;
                m_CullingMask = camera.cullingMask;
                m_WarpCenter = snapshot.WarpCenter;
                m_GpuFrame = snapshot.GpuFrame;
                m_ContextPivot = context.Pivot;
                m_ContextPhysicalPivot = context.PhysicalPivot;
                m_SceneRevision = s_SceneRevision;
                m_LogicalGeneration = Omni.Logical.Transform.Generation;
                // Play中はScript／Animationが通知なしでTransformを動かすため、フレームごとに描き直します。
                m_PlayFrame = EditorApplication.isPlaying ? Time.frameCount : -1;
            }

            internal static HoverFrameKey Capture(
                Camera camera,
                ProjectionContract contract,
                in Omni.Rendering.Radial.ViewSnapshot snapshot,
                in Omni.Logical.SceneViewRenderContext context) =>
                new(camera, contract, in snapshot, in context);

            public bool Equals(HoverFrameKey other)
            {
                return m_Contract == other.m_Contract &&
                    m_Position == other.m_Position &&
                    m_Rotation == other.m_Rotation &&
                    m_Projection == other.m_Projection &&
                    m_Width == other.m_Width &&
                    m_Height == other.m_Height &&
                    m_CullingMask == other.m_CullingMask &&
                    m_WarpCenter.Equals(other.m_WarpCenter) &&
                    GpuFrameEquals(in m_GpuFrame, in other.m_GpuFrame) &&
                    m_ContextPivot.Equals(other.m_ContextPivot) &&
                    m_ContextPhysicalPivot == other.m_ContextPhysicalPivot &&
                    m_SceneRevision == other.m_SceneRevision &&
                    m_LogicalGeneration == other.m_LogicalGeneration &&
                    m_PlayFrame == other.m_PlayFrame;
            }

            private static bool GpuFrameEquals(
                in Omni.Rendering.Radial.GpuFrame a,
                in Omni.Rendering.Radial.GpuFrame b)
            {
                return a.RadialScale == b.RadialScale &&
                    a.Mode == b.Mode &&
                    a.LinearRadius == b.LinearRadius &&
                    a.Log2ViewScale == b.Log2ViewScale &&
                    a.EyeRelative == b.EyeRelative &&
                    a.EyeRelativeExponent == b.EyeRelativeExponent &&
                    a.ViewRow0 == b.ViewRow0 &&
                    a.ViewRow1 == b.ViewRow1 &&
                    a.ViewRow2 == b.ViewRow2;
            }
        }

        // Scene／Project／Undo／可視状態の変更を数えます。IDフレームの候補集合と
        // Picking Pass判定はこれらの変更でだけ変わるため、変更が無い間は候補を集め直しません。
        // 物の位置だけは、Timeline・Animationのプレビューや ExecuteAlways のスクリプトが
        // これらの通知なしに変えるので、姿勢のまとめ値（ComputePoseSignature）で別に比べます。
        private static ulong s_SceneRevision;

        // 全画面IDフレームの再利用に依存する描画キャッシュ領域です。View領域は
        // Cameraの描画ごとに進むため含めず、視点の変化は HoverFrameKey で比較します。
        private const OmniRenderCacheDomain HoverFrameDependencies =
            OmniRenderCacheDomain.SceneTopology |
            OmniRenderCacheDomain.RendererCompatibility |
            OmniRenderCacheDomain.RendererState |
            OmniRenderCacheDomain.PersistentOwnership |
            OmniRenderCacheDomain.BackendOwnership;

        private static void BumpSceneRevision()
        {
            unchecked
            {
                s_SceneRevision++;
            }
        }

        private static void OnObjectChangesPublished(ref ObjectChangeEventStream _)
        {
            BumpSceneRevision();
        }

        /// <summary>Editor通知を待たずに、Sceneの変更を全画面IDフレームへ伝えます。</summary>
        internal static void NotifySceneChangedForTesting() => BumpSceneRevision();

        /// <summary>診断用に、全画面IDフレームを描き直した累計回数を返します。</summary>
        internal static int HoverFrameBuildCount { get; private set; }

        /// <summary>
        /// 直前の<see cref="BuildDrawEntries"/>が受理したRendererを控え、その姿勢のまとめ値を返します。
        /// </summary>
        private static ulong CaptureDrawnPoses(List<Renderer> renderers)
        {
            renderers.Clear();
            for (int index = 0; index < s_DrawEntries.Count; index++)
            {
                renderers.Add(s_DrawEntries[index].Renderer);
            }

            return ComputePoseSignature(renderers);
        }

        /// <summary>
        /// Rendererの並びの今の姿勢（localToWorldMatrixの回転・拡縮・位置の12要素）をまとめた値です。
        /// Edit Modeでは、Timeline・Animationのプレビューや ExecuteAlways のスクリプトが、Editorへの通知
        /// （hierarchyChanged、ObjectChangeEvents、Undo）なしにUnityのTransformを動かします。
        /// 描いたときの値と違えば、IDフレームを描き直します。費用は描いたRendererの数に比例する
        /// 行列の読み出しだけで、候補の集め直しとGPUの描画・読み戻しは、動いたときにだけ行います。
        /// </summary>
        private static ulong ComputePoseSignature(List<Renderer> renderers)
        {
            const ulong Prime = 1099511628211UL;
            ulong hash = 14695981039346656037UL;
            for (int index = 0; index < renderers.Count; index++)
            {
                Renderer renderer = renderers[index];
                if (renderer == null)
                {
                    // 壊れた物は階層の変更通知で描き直されます。ここでは並びの位置だけを値へ残します。
                    hash = (hash ^ 0xFFFFFFFFUL) * Prime;
                    continue;
                }

                Matrix4x4 matrix = renderer.localToWorldMatrix;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m00)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m01)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m02)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m03)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m10)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m11)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m12)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m13)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m20)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m21)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m22)) * Prime;
                hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(matrix.m23)) * Prime;
            }

            return hash;
        }

        /// <summary>
        /// 現在のカメラ状態に対する全画面IDフレームを返します。キーが変わらない間は前回の
        /// フレームを再利用し、変わったときだけ全候補を描いて読み戻します。
        /// </summary>
        /// <remarks>
        /// ポインター判定（<see cref="TryPickHover"/>）と輪郭マスク（<see cref="TryRenderHoverMask"/>）が
        /// 同じフレームを共有します。ID番号は描画順で、両者で同一です。
        /// </remarks>
        private static bool EnsureHoverFrame(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            bool radial,
            bool needPixels,
            out HoverMaskResources frame,
            out PickFailureStage failure)
        {
            frame = null;
            failure = PickFailureStage.InvalidInput;
            Camera camera = sceneView == null ? null : sceneView.camera;
            if (camera == null || camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }

            Omni.Rendering.Radial.ViewSnapshot snapshot = default;
            ProjectionContract projectionContract = radial
                ? ProjectionContract.Radial
                : ProjectionContract.Unity;
            if (radial)
            {
                if (!TryPrepare(sceneView, out snapshot, out failure))
                {
                    return false;
                }
            }
            else
            {
                RadialGlobalRenderSystem.EnsureTargetsCollected();
            }

            failure = PickFailureStage.Resources;
            if (!EnsureHoverMaskResources(
                    sceneView.GetEntityId(), camera.pixelWidth, camera.pixelHeight,
                    out HoverMaskResources resources))
            {
                return false;
            }

            HoverFrameKey key = HoverFrameKey.Capture(
                camera, projectionContract, in snapshot, in context);
            if (resources.FrameValid && resources.Key.Equals(key) &&
                OmniRenderCacheCoherency.IsCurrent(in resources.Stamp, HoverFrameDependencies) &&
                resources.PoseSignature == ComputePoseSignature(resources.PoseRenderers))
            {
                if (needPixels && !resources.PixelsValid && resources.Objects.Count > 1 &&
                    !TryReadHoverFramePixels(resources, camera))
                {
                    failure = PickFailureStage.CommandBuffer;
                    return false;
                }

                failure = PickFailureStage.None;
                frame = resources;
                return true;
            }

            resources.FrameValid = false;
            resources.PixelsValid = false;
            using var marker = OmniSceneViewPerformanceDiagnostics.HoverMaskRender.Auto();
            OmniSceneViewPerformanceDiagnostics.RecordHoverMaskSize(
                camera.pixelWidth,
                camera.pixelHeight);
            // 候補を集める前に世代を取り、集めた後の変更を次回の再描画対象にします。
            OmniRenderCacheStamp stamp = OmniRenderCacheCoherency.Capture();
            CollectAuthoringPickCandidates(s_AuthoringCandidates);
            resources.Objects.Clear();
            resources.Objects.Add(null);
            resources.IndexOf.Clear();

            RenderTexture previous = RenderTexture.active;
            try
            {
                failure = PickFailureStage.CommandBuffer;
                BuildDrawEntries(
                    s_AuthoringCandidates,
                    camera,
                    in context,
                    in snapshot,
                    projectionContract,
                    excluded: null,
                    objectsById: resources.Objects);
                resources.MeshOrMaterialRejections = s_RejectionCounts[(int)CandidateRejection.MeshOrMaterial];
                resources.RenderPoseRejections = s_RejectionCounts[(int)CandidateRejection.RenderPose];
                resources.PickingPassRejections = s_RejectionCounts[(int)CandidateRejection.PickingPass];
                resources.PoseSignature = CaptureDrawnPoses(resources.PoseRenderers);
                if (s_DrawEntries.Count > 0)
                {
                    RenderHoverFrame(
                        resources, resources.Target, camera, in snapshot, radial);
                    if (needPixels)
                    {
                        resources.PixelsValid = TryReadHoverFramePixels(resources, camera);
                        if (!resources.PixelsValid)
                        {
                            return false;
                        }
                    }
                }

                for (int id = 1; id < resources.Objects.Count; id++)
                {
                    // 同じGameObjectが複数Rendererを持つ場合は、従来どおり最後のIDを対象IDにします。
                    resources.IndexOf[resources.Objects[id]] = id;
                }

                resources.Key = key;
                resources.Stamp = stamp;
                resources.FrameValid = true;
                HoverFrameBuildCount++;
                failure = PickFailureStage.None;
                frame = resources;
                return true;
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

        /// <summary>描画済みの全画面IDマスクをCPUへ読み戻します（GPUの完了を待ちます）。</summary>
        private static bool TryReadHoverFramePixels(HoverMaskResources resources, Camera camera)
        {
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = resources.Target;
                using (OmniSceneViewPerformanceDiagnostics.PickReadback.Auto())
                {
                    resources.Readback.ReadPixels(
                        new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight),
                        0,
                        0,
                        false);
                }

                resources.PixelsValid = true;
                return true;
            }
            catch
            {
                resources.PixelsValid = false;
                return false;
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        /// <summary>
        /// 候補ごとのIDをGPUへ描きます。ID番号は<see cref="BuildDrawEntries"/>の受理順です。
        /// <paramref name="fixedId"/>が正なら全候補を同じIDで描きます（輪郭用の対象単体マスク）。
        /// </summary>
        private static readonly int ScaledScreenParamsId = Shader.PropertyToID("_ScaledScreenParams");

        /// <summary>
        /// 交点方式(面と視線の交点、RadialFacePlane.hlsl)が画素の位置から視線を作るのに使う描画先の大きさを、ピッカーの描画先に合わせます。
        /// </summary>
        internal static void SetPickerTargetSize(CommandBuffer command, int width, int height)
        {
            command.SetGlobalVector(ScaledScreenParamsId, new Vector4(width, height, 1f + 1f / width, 1f + 1f / height));
        }

        private static void RenderHoverFrame(
            HoverMaskResources resources,
            RenderTexture renderTarget,
            Camera camera,
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            bool radial,
            int fixedId = 0)
        {
            CommandBuffer command = resources.Command;
            MaterialPropertyBlock block = resources.Block;
            command.Clear();
            command.SetRenderTarget(renderTarget);
            ResolveDepthConventionForTesting(
                SystemInfo.usesReversedZBuffer,
                out CompareFunction depthTest,
                out float clearDepth);
            SetPickerZTest(depthTest);

            command.ClearRenderTarget(true, true, Color.clear, clearDepth);
            // 交点方式(面と視線の交点)は、画素の位置を _ScaledScreenParams で画面の -1〜1 へ直す。ピッカーは自分の描画先へ描くので、その大きさにする
            // (次にカメラを描くとき、URP が元へ戻す)。
            SetPickerTargetSize(command, renderTarget.width, renderTarget.height);
            Matrix4x4 pickerView = radial
                ? Matrix4x4.identity
                : camera.worldToCameraMatrix;
            command.SetViewProjectionMatrices(pickerView, camera.projectionMatrix);

            Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(
                camera.projectionMatrix, true);
            Matrix4x4 gpuViewProjection = gpuProjection * camera.worldToCameraMatrix;
            int drawCount = 0;
            int pickingMaterialCount = 0;
            for (int entryIndex = 0; entryIndex < s_DrawEntries.Count; entryIndex++)
            {
                DrawEntry entry = s_DrawEntries[entryIndex];
                Renderer renderer = entry.Renderer;
                int objectIndex = fixedId > 0 ? fixedId : entryIndex + 1;
                block.Clear();
                block.SetMatrix("_OmniPickerProjection", gpuProjection);
                block.SetMatrix("_OmniPickerViewProjection", gpuViewProjection);
                Matrix4x4 objectMatrix;
                if (radial)
                {
                    WriteGpuFrame(block, in snapshot.GpuFrame);
                    WriteRadialTransform(
                        block,
                        in entry.Transform,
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

                int itemEnd = entry.ItemStart + entry.ItemCount;
                for (int itemIndex = entry.ItemStart; itemIndex < itemEnd; itemIndex++)
                {
                    DrawItem item = s_DrawItems[itemIndex];
                    block.SetFloat(s_ConservativeDepthId, ResolveConservativeDepth(renderer, item.SourceMaterial, item.SubMesh));
                    pickingMaterialCount++;
                    command.DrawMesh(
                        entry.Mesh, objectMatrix, item.Material,
                        item.SubMesh, item.Pass, block);
                    drawCount++;
                }
            }

            command.SetGlobalVector(SelectionId, Vector4.zero);
            command.SetViewProjectionMatrices(
                camera.worldToCameraMatrix, camera.projectionMatrix);
            using (OmniSceneViewPerformanceDiagnostics.HoverMaskSubmit.Auto())
            {
                Graphics.ExecuteCommandBuffer(command);
            }

            OmniSceneViewPerformanceDiagnostics.RecordDraws(drawCount, pickingMaterialCount);
        }

        /// <summary>
        /// ポインター先端の最前面Rendererを、全画面IDフレームの画素から取得します。
        /// フレームは視点とSceneが変わらない間だけ再利用するため、ポインター移動ごとのGPU描画は
        /// 発生しません。クリック選択とMMBの表面取得は従来どおり<see cref="TryPickDetailed"/>等の
        /// 同期Pickingを使い、この経路を通しません。
        /// </summary>
        internal static PickResult TryPickHover(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            bool radial,
            Vector2 pixelPosition)
        {
            if (!float.IsFinite(pixelPosition.x) || !float.IsFinite(pixelPosition.y))
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.InvalidInput, 0, 0, 0);
            }

            if (!EnsureHoverFrame(
                    sceneView, in context, radial, needPixels: true,
                    out HoverMaskResources frame, out PickFailureStage failure))
            {
                return new PickResult(PickStatus.NotReady, null, failure, 0, 0, 0);
            }

            int candidateCount = frame.Objects.Count - 1;
            if (candidateCount <= 0)
            {
                return ResolveNoCandidateResult(
                    frame.MeshOrMaterialRejections,
                    frame.RenderPoseRejections,
                    frame.PickingPassRejections);
            }

            int x = Mathf.FloorToInt(pixelPosition.x);
            int yFromTop = Mathf.FloorToInt(pixelPosition.y);
            if (x < 0 || x >= frame.Width || yFromTop < 0 || yFromTop >= frame.Height)
            {
                return new PickResult(
                    PickStatus.Miss, null, PickFailureStage.None, candidateCount, 0, 0);
            }

            // ReadPixelsの原点は左下です。Scene View GUIの上原点から行を反転します。
            NativeArray<Color32> pixels = frame.Readback.GetRawTextureData<Color32>();
            int index = ((frame.Height - 1 - yFromTop) * frame.Width) + x;
            int id = index >= 0 && index < pixels.Length ? DecodeSelectionId(pixels[index]) : 0;
            if (id > 0 && id < frame.Objects.Count && frame.Objects[id] != null)
            {
                return new PickResult(
                    PickStatus.Hit, frame.Objects[id], PickFailureStage.None,
                    candidateCount, 0, id, index);
            }

            return new PickResult(
                PickStatus.Miss, null, PickFailureStage.None, candidateCount, 0, 0);
        }

        /// <summary>診断用に、輪郭用の対象単体マスクを描き直した累計回数を返します。</summary>
        internal static int OutlineMaskBuildCount { get; private set; }

        /// <summary>対象単体だけを描いた輪郭用マスクのID番号です。判定用フレームのIDとは無関係です。</summary>
        private const int OutlineMaskId = 1;

        /// <summary>
        /// ホバー輪郭用に、<paramref name="target"/>のRendererだけを描いたIDマスクと対象のID色を返します。
        /// 手前の物体による遮蔽を描かないため、輪郭は対象の外形だけになります。
        /// 判定用の全画面IDフレームとは独立で、対象・視点・Sceneが変わらない間は再利用します。
        /// </summary>
        internal static bool TryRenderHoverMask(
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            bool radial,
            GameObject target,
            out RenderTexture mask,
            out Color targetId)
        {
            mask = null;
            targetId = Color.clear;
            Camera camera = sceneView == null ? null : sceneView.camera;
            if (target == null || camera == null ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }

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

            if (!EnsureHoverMaskResources(
                    sceneView.GetEntityId(), camera.pixelWidth, camera.pixelHeight,
                    out HoverMaskResources resources))
            {
                return false;
            }

            HoverFrameKey key = HoverFrameKey.Capture(
                camera, projectionContract, in snapshot, in context);
            if (!(resources.OutlineValid && resources.OutlineObject == target &&
                  resources.OutlineKey.Equals(key) &&
                  OmniRenderCacheCoherency.IsCurrent(
                      in resources.OutlineStamp, HoverFrameDependencies) &&
                  resources.OutlinePoseSignature ==
                      ComputePoseSignature(resources.OutlinePoseRenderers)))
            {
                resources.OutlineValid = false;
                using var marker = OmniSceneViewPerformanceDiagnostics.HoverMaskRender.Auto();
                OmniRenderCacheStamp stamp = OmniRenderCacheCoherency.Capture();
                RenderTexture previous = RenderTexture.active;
                try
                {
                    BuildDrawEntries(
                        target.GetComponents<Renderer>(),
                        camera,
                        in context,
                        in snapshot,
                        projectionContract,
                        excluded: null,
                        objectsById: null);
                    if (s_DrawEntries.Count == 0)
                    {
                        return false;
                    }

                    resources.OutlinePoseSignature =
                        CaptureDrawnPoses(resources.OutlinePoseRenderers);
                    RenderHoverFrame(
                        resources, resources.OutlineTarget, camera, in snapshot, radial,
                        fixedId: OutlineMaskId);
                    resources.OutlineObject = target;
                    resources.OutlineKey = key;
                    resources.OutlineStamp = stamp;
                    resources.OutlineValid = true;
                    OutlineMaskBuildCount++;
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

            mask = resources.OutlineTarget;
            targetId = EncodeSelectionId(OutlineMaskId);
            return mask != null && mask.IsCreated();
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

        /// <summary>
        /// 候補が 0 件のときの結果を決めます。内部の理由での棄却の数だけを渡します。
        /// メッシュ／材質・描画姿勢・Picking Pass の棄却は、準備不足か内部の失敗なので、
        /// 1 件でもあれば空クリックと断定せず NotReady（Unavailable 相当）にします。
        /// 非表示・Picking 無効・非アクティブ・LayerMask・除外指定・Authoring 契約外は
        /// 利用者の設定による除外なので、それだけが理由なら Miss です。
        /// </summary>
        internal static PickResult ResolveNoCandidateResult(
            int meshOrMaterialRejections, int renderPoseRejections, int pickingPassRejections)
        {
            if (meshOrMaterialRejections > 0 || renderPoseRejections > 0 || pickingPassRejections > 0)
            {
                return new PickResult(
                    PickStatus.NotReady, null, PickFailureStage.CandidatesNotPrepared, 0, 0, 0);
            }

            return new PickResult(
                PickStatus.Miss, null, PickFailureStage.NoCandidates, 0, 0, 0);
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
            using (OmniSceneViewPerformanceDiagnostics.PickClassifyCandidates.Auto())
            {
                BuildDrawEntries(
                    targets,
                    camera,
                    in context,
                    in snapshot,
                    projectionContract,
                    excluded,
                    s_ObjectsById);
            }
            OmniSceneViewPerformanceDiagnostics.RecordCandidates(s_ObjectsById.Count-1);

            LastCandidateDiagnostic =
                $"total={targets.Count}, accepted={s_ObjectsById.Count - 1}, " +
                $"excluded={s_ExcludedCount}, " +
                $"disabled={s_RejectionCounts[(int)CandidateRejection.Disabled]}, " +
                $"hidden={s_RejectionCounts[(int)CandidateRejection.SceneHidden]}, " +
                $"pickingDisabled={s_RejectionCounts[(int)CandidateRejection.PickingDisabled]}, " +
                $"inactive={s_RejectionCounts[(int)CandidateRejection.Inactive]}, " +
                $"layer={s_RejectionCounts[(int)CandidateRejection.LayerMask]}, " +
                $"authoring={s_RejectionCounts[(int)CandidateRejection.AuthoringContract]}, " +
                $"mesh={s_RejectionCounts[(int)CandidateRejection.MeshOrMaterial]}, " +
                $"pose={s_RejectionCounts[(int)CandidateRejection.RenderPose]}, " +
                $"pass={s_RejectionCounts[(int)CandidateRejection.PickingPass]}, " +
                $"contract={projectionContract}";

            if (s_ObjectsById.Count <= 1)
            {
                s_HitIds.Clear();
                return ResolveNoCandidateResult(
                    s_RejectionCounts[(int)CandidateRejection.MeshOrMaterial],
                    s_RejectionCounts[(int)CandidateRejection.RenderPose],
                    s_RejectionCounts[(int)CandidateRejection.PickingPass]);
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
                SetPickerZTest(depthTest);
                s_Command.ClearRenderTarget(true, true, Color.clear, clearDepth);
                SetPickerTargetSize(s_Command, s_Target.width, s_Target.height);
                Matrix4x4 projection = BuildPickProjection(
                    camera.pixelWidth, camera.pixelHeight, sampleCenter, width, height);
                Matrix4x4 pickerView = projectionContract == ProjectionContract.Radial
                    ? Matrix4x4.identity
                    : camera.worldToCameraMatrix;
                s_Command.SetViewProjectionMatrices(
                    pickerView, projection * camera.projectionMatrix);

                int objectIndex = 0;
                for (int entryIndex = 0; entryIndex < s_DrawEntries.Count; entryIndex++)
                {
                    DrawEntry entry = s_DrawEntries[entryIndex];
                    Renderer renderer = entry.Renderer;
                    Omni.Rendering.Radial.DrawTransform radialTransform = entry.Transform;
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

                    int itemEnd = entry.ItemStart + entry.ItemCount;
                    for (int itemIndex = entry.ItemStart; itemIndex < itemEnd; itemIndex++)
                    {
                        DrawItem item = s_DrawItems[itemIndex];
                        s_Block.SetFloat(s_ConservativeDepthId, ResolveConservativeDepth(renderer, item.SourceMaterial, item.SubMesh));
                        pickingMaterialCount++;
                        s_Command.DrawMesh(
                            entry.Mesh, objectMatrix, item.Material,
                            item.SubMesh, item.Pass, s_Block);
                        drawCount++;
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

        /// <summary>
        /// Picking対象のRendererを同じ候補判定で絞り、描画に必要な値を<see cref="s_DrawEntries"/>へ
        /// 一度だけ集めます。<paramref name="excluded"/>に含まれる対象は数えるだけで除きます。
        /// </summary>
        /// <remarks>
        /// 判定とDraw提出で論理姿勢・Mesh・Materialを別々に引き直すと、候補数に比例した
        /// 同じ評価（RenderPose解決など）が2回走ります。ここで1回に統合します。
        /// </remarks>
        private static void BuildDrawEntries(
            IReadOnlyList<Renderer> candidates,
            Camera camera,
            in Omni.Logical.SceneViewRenderContext context,
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            ProjectionContract projectionContract,
            ISet<GameObject> excluded,
            List<GameObject> objectsById)
        {
            s_DrawEntries.Clear();
            s_DrawItems.Clear();
            s_ExcludedCount = 0;
            System.Array.Clear(s_RejectionCounts, 0, s_RejectionCounts.Length);
            for (int i = 0; i < candidates.Count; i++)
            {
                Renderer renderer = candidates[i];
                // 長い三角形の視点の近くを作り直した Patch は、元の物として選ぶ(Patch は隠れた物)。
                GameObject pickObject = renderer != null && Omni.OmniNearPatch.TryGetPatchOwner(renderer, out GameObject owner)
                    ? owner
                    : renderer != null ? renderer.gameObject : null;
                if (renderer != null && excluded != null && excluded.Contains(pickObject))
                {
                    s_ExcludedCount++;
                    continue;
                }

                if (TryAppendDrawEntry(
                        renderer,
                        camera,
                        in context,
                        in snapshot,
                        projectionContract,
                        out CandidateRejection rejection))
                {
                    objectsById?.Add(pickObject);
                }
                else
                {
                    s_RejectionCounts[(int)rejection]++;
                }
            }
        }

        private static bool TryAppendDrawEntry(
            Renderer renderer,
            Camera camera,
            in Omni.Logical.SceneViewRenderContext context,
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            ProjectionContract projectionContract,
            out CandidateRejection rejection)
        {
            Omni.Rendering.Radial.DrawTransform radialTransform = default;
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

            // 論理姿勢はCamera非依存の評価結果を再利用するTryResolveRenderStateで解決します。
            // 同じ姿勢を毎回RenderPose.TryResolveで組み直すと、候補数に比例した費用が
            // ポインター移動のたびに発生します。provider付きRendererは従来どおりCameraごとに評価されます。
            if (projectionContract == ProjectionContract.Radial &&
                (!RadialGlobalRenderSystem.TryResolveRenderState(
                     renderer, camera, in context, out Omni.Logical.RenderPose pose,
                     out _, out _) ||
                 !RadialGlobalRenderSystem.TryGetRadialBasisResident(
                     renderer, in pose, out Omni.Rendering.Radial.BasisPacket basisPacket) ||
                 !Omni.Rendering.Radial.DrawTransform.TryCreate(
                     snapshot.WarpCenter, in pose, in basisPacket, out radialTransform)))
            {
                rejection = CandidateRejection.RenderPose;
                return false;
            }

            int itemStart = s_DrawItems.Count;
            int subMeshCount = Mathf.Min(mesh.subMeshCount, materials.Length);
            for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
            {
                if (TryResolvePickingPass(
                        renderer, materials[subMesh],
                        out Material pickingMaterial, out int pass))
                {
                    s_DrawItems.Add(new DrawItem
                    {
                        Material = pickingMaterial,
                        SourceMaterial = materials[subMesh],
                        SubMesh = subMesh,
                        Pass = pass,
                    });
                }
            }

            if (s_DrawItems.Count == itemStart)
            {
                rejection = CandidateRejection.PickingPass;
                return false;
            }

            s_DrawEntries.Add(new DrawEntry
            {
                Renderer = renderer,
                Transform = radialTransform,
                Mesh = mesh,
                ItemStart = itemStart,
                ItemCount = s_DrawItems.Count - itemStart,
            });
            return true;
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
        /// <see cref="TryAppendDrawEntry"/>がcontractごとに（Radial契約はAuthoring管理下だけ、Unity契約は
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
            // 隠れた Patch(長い三角形の視点の近く)は FindObjectsByType で集まらないことがあるので足す(重複は足さない)。
            System.Collections.Generic.IReadOnlyList<Renderer> patches = Omni.OmniNearPatch.PatchRenderers;
            for (int i = 0; i < patches.Count; i++)
            {
                if (patches[i] != null && !destination.Contains(patches[i]))
                {
                    destination.Add(patches[i]);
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
                existing.Target.IsCreated() &&
                existing.OutlineTarget != null && existing.OutlineTarget.IsCreated())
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
                resources.OutlineTarget = new RenderTexture(
                    width,
                    height,
                    24,
                    RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.Linear)
                {
                    name = "Omni Hover Outline Mask",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    antiAliasing = 1,
                };
                resources.OutlineTarget.Create();
                resources.Readback = new Texture2D(
                    width, height, TextureFormat.RGBA32, false, true)
                {
                    name = "Omni Hover ID Frame Readback",
                    hideFlags = HideFlags.HideAndDontSave,
                };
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
                s_BrgPickingMaterials[2] != null &&
                (s_FacePlanePickingMaterials[0] != null || Shader.Find(FacePlanePickingShaderName) == null))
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

            // 交点方式のピッカーは、無ければ奥行き対数補間で選ぶ(交点方式の材質も、使えない環境では奥行き対数補間の SubShader で描かれる)。
            Shader facePlane = Shader.Find(FacePlanePickingShaderName);
            for (int index = 0; index < s_FacePlanePickingMaterials.Length; index++)
            {
                if (s_FacePlanePickingMaterials[index] != null)
                {
                    UnityEngine.Object.DestroyImmediate(s_FacePlanePickingMaterials[index]);
                    s_FacePlanePickingMaterials[index] = null;
                }

                if (facePlane == null || !facePlane.isSupported) continue;
                s_FacePlanePickingMaterials[index] = new Material(facePlane)
                {
                    name = $"Omni Face Plane Radial GPU Picker ({(CullMode)index})",
                    hideFlags = HideFlags.HideAndDontSave,
                };
                s_FacePlanePickingMaterials[index].SetInt(PickerCullId, index);
            }

            return true;
        }

        private static void SetPickerZTest(CompareFunction depthTest)
        {
            foreach (Material material in s_BrgPickingMaterials)
                if (material != null) material.SetInt(PickerZTestId, (int)depthTest);
            foreach (Material material in s_FacePlanePickingMaterials)
                if (material != null) material.SetInt(PickerZTestId, (int)depthTest);
        }

        private static Material GetBrgPickingMaterial(Material source)
        {
            int mode = Mathf.Clamp((int)ResolveCullModeForTesting(source), 0, 2);
            if (UsesFacePlaneDepth(source) && s_FacePlanePickingMaterials[mode] != null)
                return s_FacePlanePickingMaterials[mode];
            return s_BrgPickingMaterials[mode];
        }

        /// <summary>
        /// 材質のシェーダーが交点方式の SubShader(先頭、タグ OmniRadialDepth = FacePlane。
        /// HlslRadialFacePlaneRewrite が足す)を持つか。持つなら、選択の奥行きも交点方式で作る。
        /// </summary>
        internal static bool UsesFacePlaneDepth(Material source)
        {
            Shader shader = source != null ? source.shader : null;
            if (shader == null || shader.subshaderCount == 0) return false;
            return shader.FindSubshaderTagValue(0, s_FacePlaneTag).name == "FacePlane";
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
                if (s_BrgPickingMaterials[index] != null)
                    UnityEngine.Object.DestroyImmediate(s_BrgPickingMaterials[index]);
                s_BrgPickingMaterials[index] = null;
                if (s_FacePlanePickingMaterials[index] != null)
                    UnityEngine.Object.DestroyImmediate(s_FacePlanePickingMaterials[index]);
                s_FacePlanePickingMaterials[index] = null;
            }
            s_ObjectsById.Clear();
            s_AuthoringCandidates.Clear();
            s_DrawEntries.Clear();
            s_DrawItems.Clear();
            s_HitIds.Clear();
        }

        private static void ReleaseHoverMaskResources(HoverMaskResources resources)
        {
            if (resources == null)
            {
                return;
            }

            resources.Command?.Release();
            if (resources.Readback != null)
            {
                UnityEngine.Object.DestroyImmediate(resources.Readback);
                resources.Readback = null;
            }

            if (resources.Target != null)
            {
                resources.Target.Release();
                UnityEngine.Object.DestroyImmediate(resources.Target);
            }

            if (resources.OutlineTarget != null)
            {
                resources.OutlineTarget.Release();
                UnityEngine.Object.DestroyImmediate(resources.OutlineTarget);
                resources.OutlineTarget = null;
            }

            resources.FrameValid = false;
            resources.PixelsValid = false;
            resources.OutlineValid = false;
            resources.OutlineObject = null;
            resources.Objects.Clear();
            resources.IndexOf.Clear();
            resources.PoseRenderers.Clear();
            resources.OutlinePoseRenderers.Clear();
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
