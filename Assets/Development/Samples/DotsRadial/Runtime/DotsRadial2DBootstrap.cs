using System;
using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Development.DotsRadial
{
    /// <summary>
    /// Renderer2D専用Shader 5件をEntity所有データから描画します。
    /// Entities Graphics 6.6のURP対応はForward+限定なので、2Dだけは専用adapterへ分離します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DotsRadial2DBootstrap : MonoBehaviour
    {
        private static readonly int UnitySpriteColorId =
            Shader.PropertyToID("unity_SpriteColor");
        private static readonly int UnitySpritePropsId =
            Shader.PropertyToID("unity_SpriteProps");

        private sealed class DrawRecord
        {
            public Entity Entity;
            public Mesh Mesh;
            public Material Material;
            public int PassIndex;
            public MaterialPropertyBlock PropertyBlock;
        }

        private static readonly HashSet<DotsRadial2DBootstrap> s_Active = new();

        [SerializeField] private DotsRadialCatalogAsset catalog;
        [SerializeField] private Camera targetCamera;
        private readonly List<DrawRecord> m_Records = new();
        private World m_World;
        private EntityManager m_Manager;
        private string m_LastError = string.Empty;
        private int m_ExplanationRevision;
        private IDisposable m_SharedCameraPacketRegistration;
#if UNITY_EDITOR
        private int m_SharedCameraPacketRequirementQueryCount;
        private bool m_EditorPreviewOwnsEntities;
#endif

        /// <summary>Renderer2D adapterが所有するEntity数です。</summary>
        public int EntityCount => m_Records.Count;
        /// <summary>最後のFail Closed理由です。</summary>
        public string LastError => m_LastError;
        /// <summary>説明対象が再構築されるたびに増えます。</summary>
        public int ExplanationRevision => m_ExplanationRevision;
#if UNITY_EDITOR
        internal Camera EditorPreviewCamera => targetCamera;

        /// <summary>Sceneの編集時に5つの展示Entityだけを一重に構築します。</summary>
        internal void EnsureEditorPreview()
        {
            // BuilderのAddComponent時はカタログとCameraが未設定です。
            // 設定前にはWorld生成やFailClosedエラーを出さず、Sceneを開いた後で作ります。
            if (Application.isPlaying || !isActiveAndEnabled ||
                catalog == null || targetCamera == null)
            {
                return;
            }

            World currentWorld = World.DefaultGameObjectInjectionWorld;
            if (currentWorld == null || !currentWorld.IsCreated)
            {
                return;
            }

            s_Active.Add(this);
            m_EditorPreviewOwnsEntities = true;
            if (!ReferenceEquals(m_World, currentWorld) || m_Records.Count != 5)
            {
                Build();
            }
            else if (m_SharedCameraPacketRegistration == null)
            {
                RegisterSharedCameraPacketTarget();
            }
        }

        /// <summary>保存SceneにGeometryを残さず、編集用Entityだけを解放します。</summary>
        internal void ReleaseEditorPreview()
        {
            if (!m_EditorPreviewOwnsEntities)
            {
                return;
            }

            m_EditorPreviewOwnsEntities = false;
            s_Active.Remove(this);
            DestroyEntities();
        }

        /// <summary>Scene/Domain Reload無効のPlay移行でも、Runtime ownerを再登録します。</summary>
        internal void EnsurePlayAfterEditorPreviewRelease()
        {
            if (!Application.isPlaying || !isActiveAndEnabled)
            {
                return;
            }

            m_EditorPreviewOwnsEntities = false;
            s_Active.Add(this);
            World currentWorld = World.DefaultGameObjectInjectionWorld;
            if (currentWorld == null || !currentWorld.IsCreated)
            {
                return;
            }

            if (!ReferenceEquals(m_World, currentWorld) || m_Records.Count == 0)
            {
                Build();
            }
            else if (m_SharedCameraPacketRegistration == null)
            {
                RegisterSharedCameraPacketTarget();
            }
        }

        /// <summary>Renderer2D展示を、実Entityに紐づくScene View候補として渡します。</summary>
        internal void CollectSceneViewExhibits(List<DotsRadialSceneViewExhibit> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }
            if (m_World == null || !m_World.IsCreated ||
                catalog == null || catalog.Entries.Count != 22)
            {
                return;
            }

            foreach (DrawRecord record in m_Records)
            {
                if (record.Mesh == null || record.Material == null ||
                    !m_Manager.Exists(record.Entity))
                {
                    continue;
                }

                DotsRadial2DRenderable renderable =
                    m_Manager.GetComponentData<DotsRadial2DRenderable>(record.Entity);
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[renderable.CatalogIndex];
                destination.Add(new DotsRadialSceneViewExhibit(
                    m_World,
                    record.Entity,
                    record.Mesh,
                    record.Material,
                    record.PassIndex,
                    m_Manager.GetComponentData<DotsRadialLogicalPose>(record.Entity),
                    m_Manager.GetComponentData<DotsRadialLogicalBounds>(record.Entity),
                    entry.DisplayColor,
                    entry.ShaderName.EndsWith("Sprite-Mask", StringComparison.Ordinal),
                    true,
                    gameObject.sceneCullingMask));
            }
        }

        /// <summary>直近の診断区間で共有camera packet要件を評価した回数です。</summary>
        internal int SharedCameraPacketRequirementQueryCount =>
            m_SharedCameraPacketRequirementQueryCount;
        /// <summary>直近の要件評価がglobal shader packetを要求したかを返します。</summary>
        internal bool LastRequirementIncludedGlobalShaderPacket { get; private set; }
        /// <summary>直近の要件評価がScene View実描画を要求したかを返します。</summary>
        internal bool LastRequirementIncludedSceneViewContent { get; private set; }
        /// <summary>直近の要件評価がBRG camera-relative dataを要求したかを返します。</summary>
        internal bool LastRequirementIncludedCameraRelativeData { get; private set; }
#endif

        /// <summary>
        /// Renderer2D sampleが所有するGame Cameraかを判定します。
        /// Game用Featureのrenderer境界であり、Scene Viewの中立色previewは別経路です。
        /// camera packetは製品のRadialGlobalRenderSystemがCameraごとに所有します。
        /// </summary>
        internal static bool OwnsRenderCamera(Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.Game)
            {
                return false;
            }

            foreach (DotsRadial2DBootstrap bootstrap in s_Active)
            {
                if (bootstrap != null && bootstrap.isActiveAndEnabled &&
                    bootstrap.IsTargetCamera(camera))
                {
                    return true;
                }
            }

            return false;
        }

        internal bool IsTargetCamera(Camera camera)
        {
            return camera != null && camera.cameraType == CameraType.Game &&
                   targetCamera == camera;
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                EnsureEditorPreview();
                return;
            }
            m_EditorPreviewOwnsEntities = false;
#endif
            s_Active.Add(this);
            Build();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void RestoreSharedCameraPacketTargetRegistrations()
        {
            RestoreActiveOwnersAfterWorldReset();
        }

        /// <summary>残存するactive ownerを現在のDefault Worldへ一重に再bindします。</summary>
        internal static void RestoreActiveOwnersAfterWorldReset()
        {
            // SubsystemRegistrationでは製品registryに加えてDefault Worldも世代交代します。
            // Reloadを両方無効にするとScene objectは残るため、現在のWorldへEntityを
            // 作り直したうえでproviderを一重に登録します。
            foreach (DotsRadial2DBootstrap bootstrap in s_Active)
            {
                if (bootstrap != null && bootstrap.isActiveAndEnabled)
                {
                    bootstrap.RestoreAfterSceneLoad();
                }
            }
        }

        /// <summary>
        /// Play終了時にOnDisableでregistryから外れた、Sceneに残るactive ownerを
        /// 再発見して現在のEditor Worldへ戻します。
        /// </summary>
        internal static void RestoreLoadedOwnersAfterEditorWorldReset()
        {
            DotsRadial2DBootstrap[] owners =
                UnityEngine.Object.FindObjectsByType<DotsRadial2DBootstrap>(
                    FindObjectsInactive.Exclude);
            foreach (DotsRadial2DBootstrap bootstrap in owners)
            {
                if (bootstrap == null || !bootstrap.isActiveAndEnabled)
                {
                    continue;
                }

                s_Active.Add(bootstrap);
                bootstrap.RestoreAfterSceneLoad();
            }
        }

        private void RestoreAfterSceneLoad()
        {
            World currentWorld = World.DefaultGameObjectInjectionWorld;
            if (currentWorld == null || !currentWorld.IsCreated ||
                m_World == null || !m_World.IsCreated ||
                !ReferenceEquals(m_World, currentWorld))
            {
                // Build冒頭の破棄処理はdisposed済み旧Worldへアクセスせず、
                // 記録だけをclearして現在のDefault Worldへ所有権を移します。
                Build();
                return;
            }

            RegisterSharedCameraPacketTarget();
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            m_EditorPreviewOwnsEntities = false;
#endif
            s_Active.Remove(this);
            DestroyEntities();
        }

        /// <summary>Scene生成器がカタログ参照を設定します。</summary>
        public void Configure(DotsRadialCatalogAsset targetCatalog, Camera camera = null)
        {
            catalog = targetCatalog;
            targetCamera = camera;
        }

        /// <summary>5個の2D Shader Entityを再構築します。</summary>
        public void Build()
        {
            DestroyEntities();
            m_ExplanationRevision++;
            m_LastError = string.Empty;
            m_World = World.DefaultGameObjectInjectionWorld;
            if (m_World == null || !m_World.IsCreated)
            {
                FailClosed("Default DOTS World is unavailable for Renderer2D adapter.");
                return;
            }

            if (catalog == null || catalog.Entries.Count != 22)
            {
                FailClosed("DOTS Radial catalog with exactly 22 entries is required.");
                return;
            }

            m_Manager = m_World.EntityManager;
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                if (entry.Family != DotsRadialShaderFamily.Renderer2D)
                {
                    continue;
                }

                if (entry.Material == null || entry.Mesh == null ||
                    !entry.TryGetLogicalPosition(out Omni.Logical.Position3 position) ||
                    !DotsRadialPacketUtility.TryCreateBasis(
                        entry.LogicalScale, out Omni.Logical.Matrix3x3 basis))
                {
                    FailClosed("Renderer2D catalog entry is invalid: " + entry.Id + ".");
                    DestroyEntities();
                    return;
                }

                if (!DotsRadialPacketUtility.TryCreateLogicalBounds(
                        entry.Mesh, entry.LogicalScale,
                        out DotsRadialLogicalBounds logicalBounds))
                {
                    FailClosed("Renderer2D catalog bounds are invalid: " + entry.Id + ".");
                    DestroyEntities();
                    return;
                }

                Entity entity = m_Manager.CreateEntity(
                    typeof(DotsRadialLogicalPose),
                    typeof(DotsRadialLogicalBounds),
                    typeof(DotsRadial2DRenderable));
                m_Manager.SetComponentData(entity, new DotsRadialLogicalPose
                {
                    Position = position,
                    Basis = basis,
                    StableId = (uint)(index + 1),
                    Family = (byte)entry.Family,
                });
                m_Manager.SetComponentData(entity, new DotsRadial2DRenderable
                {
                    CatalogIndex = index,
                    SortingOrder = index,
                });
                m_Manager.SetComponentData(entity, logicalBounds);
                m_Records.Add(new DrawRecord
                {
                    Entity = entity,
                    Mesh = entry.Mesh,
                    Material = entry.Material,
                    PassIndex = ResolvePass(entry.Material),
                    PropertyBlock = new MaterialPropertyBlock(),
                });
            }

            if (m_Records.Count != 5)
            {
                FailClosed("Renderer2D adapter requires exactly five material shaders.");
                DestroyEntities();
                return;
            }

            RegisterSharedCameraPacketTarget();
        }

        /// <summary>Renderer2D Shader 5件の説明対象を返します。</summary>
        public void CollectExplanationTargets(List<DotsRadialExplanationTarget> destination)
        {
            if (destination == null)
            {
                throw new System.ArgumentNullException(nameof(destination));
            }
            destination.Clear();
            if (catalog == null || catalog.Entries.Count != 22)
            {
                return;
            }

            for (int index = 17; index < 22; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                if (!entry.TryGetLogicalPosition(out Omni.Logical.Position3 position) ||
                    !DotsRadialExplanationCatalog.TryGet(
                        entry.Id, out DotsRadialExplanationCopy copy))
                {
                    continue;
                }
                bool spriteMask = string.Equals(
                    entry.Id, "21", System.StringComparison.Ordinal);
                destination.Add(new DotsRadialExplanationTarget(
                    "shader-" + entry.Id,
                    entry.Id + "  " + entry.DisplayName,
                    copy.Summary,
                    copy.Detail,
                    entry.ShaderName,
                    DotsRadialExplanationCatalog.FamilyLabel(entry.Family),
                    DotsRadialExplanationCatalog.RouteLabel(entry.Route),
                    copy.MeshLabel,
                    DotsRadialExplanationKind.ShaderExhibit,
                    position,
                    entry.LogicalScale,
                    entry.DisplayColor,
                    priority: 0,
                    alwaysShowMarker: spriteMask));
            }
        }

        /// <summary>有効な全2D bootstrapからdraw commandを収集します。</summary>
        internal static void AppendDrawCommands(
            RasterCommandBuffer command,
            in Omni.RadialGlobalRenderSystem.SharedCameraPacket cameraPacket)
        {
            foreach (DotsRadial2DBootstrap bootstrap in s_Active)
            {
                if (bootstrap != null && bootstrap.isActiveAndEnabled)
                {
                    bootstrap.AppendDrawCommandsInternal(command, in cameraPacket);
                }
            }
        }

        private void AppendDrawCommandsInternal(
            RasterCommandBuffer command,
            in Omni.RadialGlobalRenderSystem.SharedCameraPacket cameraPacket)
        {
            if (command == null || m_World == null || !m_World.IsCreated)
            {
                return;
            }

            for (int index = 0; index < m_Records.Count; index++)
            {
                DrawRecord record = m_Records[index];
                if (!m_Manager.Exists(record.Entity) || record.Mesh == null || record.Material == null)
                {
                    continue;
                }

                DotsRadialLogicalPose pose =
                    m_Manager.GetComponentData<DotsRadialLogicalPose>(record.Entity);
                Matrix4x4 matrix = Matrix4x4.identity;
                if (cameraPacket.Enabled)
                {
                    // non-DOTS precise分岐はCamera側の値もblockから読むため、
                    // このCameraの共有packetの中心・eye・View行で描きます。行列は物理照明位置用です。
                    if (!DotsRadialPacketUtility.TryWriteCameraRelativePropertyBlock(
                            record.PropertyBlock,
                            in pose.Position,
                            in pose.Basis,
                            in cameraPacket,
                            out matrix))
                    {
                        continue;
                    }
                }
                else
                {
                    if (!DotsRadialPacketUtility.TryCreateFiniteMatrix(
                            in pose.Position,
                            in pose.Basis,
                            out matrix))
                    {
                        continue;
                    }

                    record.PropertyBlock.Clear();
                    record.PropertyBlock.SetFloat("_RadialGlobal_UseRadialTransform", 0f);
                    DotsRadialPacketUtility.WriteRendererEquivalentLighting(record.PropertyBlock);
                }

                // SpriteRenderer normally supplies these per-draw values. The sample
                // owns the draw through an Entity, so provide the neutral equivalents.
                record.PropertyBlock.SetVector(UnitySpriteColorId, Vector4.one);
                record.PropertyBlock.SetVector(
                    UnitySpritePropsId, new Vector4(1f, 1f, 0f, 0f));
                command.DrawMesh(
                    record.Mesh,
                    matrix,
                    record.Material,
                    0,
                    record.PassIndex,
                    record.PropertyBlock);
            }
        }

        private static int ResolvePass(Material material)
        {
            foreach (string name in new[]
                     {
                         "Universal2D",
                         "Sprite Lit",
                         "Sprite Unlit",
                         "SpriteMask",
                         "Default",
                     })
            {
                int pass = material.FindPass(name);
                if (pass >= 0)
                {
                    return pass;
                }
            }

            return 0;
        }

        private void DestroyEntities()
        {
            m_SharedCameraPacketRegistration?.Dispose();
            m_SharedCameraPacketRegistration = null;
            if (m_World != null && m_World.IsCreated)
            {
                foreach (DrawRecord record in m_Records)
                {
                    if (m_Manager.Exists(record.Entity))
                    {
                        m_Manager.DestroyEntity(record.Entity);
                    }
                }
            }

            m_Records.Clear();
        }

        private void RegisterSharedCameraPacketTarget()
        {
            m_SharedCameraPacketRegistration?.Dispose();
            m_SharedCameraPacketRegistration = null;
            if (!isActiveAndEnabled || m_Records.Count == 0)
            {
                return;
            }

            m_SharedCameraPacketRegistration =
                Omni.RadialGlobalRenderSystem
                    .RegisterAdditionalSharedCameraPacketTargetProvider(
                        HasSharedCameraPacketTargets);
        }

        private Omni.RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
            HasSharedCameraPacketTargets()
        {
            if (this == null)
            {
                // Scene破棄中はUnity objectの無効化がOnDisableより先に観測される
                // Camera境界があります。破棄済みownerを参照する登録をここで自己解除します。
                m_SharedCameraPacketRegistration?.Dispose();
                m_SharedCameraPacketRegistration = null;
                return Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.None;
            }

            Omni.RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements requirements =
                isActiveAndEnabled && m_Records.Count > 0
                ? Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.GlobalShaderPacket
                : Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.None;
#if UNITY_EDITOR
            if (requirements != Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.None &&
                HasSceneViewViewportContent())
            {
                requirements |= Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.SceneViewViewportContent;
            }
#endif
#if UNITY_EDITOR
            RecordSharedCameraPacketRequirement(requirements);
#endif
            return requirements;
        }

#if UNITY_EDITOR
        private bool HasSceneViewViewportContent()
        {
            if (m_World == null || !m_World.IsCreated ||
                gameObject.scene.path !=
                    "Assets/Development/Samples/DotsRadial/Scenes/DotsRadial2DLab.unity" ||
                gameObject.scene !=
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene() ||
                GraphicsSettings.currentRenderPipeline is not
                    UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset pipeline ||
                pipeline.scriptableRenderer == null ||
                Shader.Find(
                    "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit") == null)
            {
                return false;
            }

            bool hasRenderable = false;
            foreach (DrawRecord record in m_Records)
            {
                if (record.Mesh != null && record.Material != null &&
                    m_Manager.Exists(record.Entity))
                {
                    hasRenderable = true;
                    break;
                }
            }
            if (!hasRenderable)
            {
                return false;
            }

            ulong ownerSceneMask = gameObject.sceneCullingMask;
            foreach (UnityEditor.SceneView sceneView in UnityEditor.SceneView.sceneViews)
            {
                Camera camera = sceneView != null ? sceneView.camera : null;
                if (camera == null || camera.cameraType != CameraType.SceneView ||
                    (camera.cullingMask & 1) == 0)
                {
                    continue;
                }

                ulong cameraSceneMask = camera.overrideSceneCullingMask;
                if (cameraSceneMask == 0UL || ownerSceneMask == 0UL ||
                    (cameraSceneMask & ownerSceneMask) != 0UL)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>provider一重登録を実Play回帰で観測するため、診断区間を開始します。</summary>
        internal void ResetSharedCameraPacketRequirementDiagnostics()
        {
            m_SharedCameraPacketRequirementQueryCount = 0;
            LastRequirementIncludedGlobalShaderPacket = false;
            LastRequirementIncludedSceneViewContent = false;
            LastRequirementIncludedCameraRelativeData = false;
        }

        private void RecordSharedCameraPacketRequirement(
            Omni.RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements requirements)
        {
            m_SharedCameraPacketRequirementQueryCount++;
            LastRequirementIncludedGlobalShaderPacket =
                (requirements & Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.GlobalShaderPacket) != 0;
            LastRequirementIncludedSceneViewContent =
                (requirements & Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.SceneViewViewportContent) != 0;
            LastRequirementIncludedCameraRelativeData =
                (requirements & Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.CameraRelativeInstanceData) != 0;
        }
#endif

        private void FailClosed(string message)
        {
            m_LastError = message;
            Debug.LogError("[DOTS Radial 2D Sample] " + message, this);
        }
    }
}
