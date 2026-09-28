using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Development.DotsRadial
{
    /// <summary>追加負荷Entity数です。Shader種類数と更新率は別の軸として扱います。</summary>
    public enum DotsRadialLoadPreset
    {
        Gallery = 0,
        ResearchWing = 4096,
        OrbitalField = 16384,
        SurveyStress = 65536,
    }

    /// <summary>
    /// 3D展示と負荷Entityを標準Entities Graphicsへ登録します。
    /// Logical poseを正本とし、LocalToWorldは通常culling用の有限proxyに限定します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DotsRadialBootstrap : MonoBehaviour
    {
        private struct InstanceRecord
        {
            public Entity Entity;
            public Omni.Logical.Position3 Position;
            public Omni.Logical.Matrix3x3 Basis;
            public UnityEngine.Vector3 Scale;
            public float3 MotionCenter;
            public float MotionPhase;
            public bool Dynamic;
        }

        private sealed class ExplicitDrawRecord
        {
            public Entity Entity;
            public int CatalogIndex;
            public Mesh Mesh;
            public Material Material;
            public int PassIndex;
            public MaterialPropertyBlock PropertyBlock;
        }

        private static readonly HashSet<DotsRadialBootstrap> s_Active = new();

        [Header("Sample data")]
        [SerializeField] private DotsRadialCatalogAsset catalog;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private DotsRadialLoadPreset initialPreset = DotsRadialLoadPreset.Gallery;
        [SerializeField, Range(0f, 1f)] private float updateRatio;

        [Header("Route comparison")]
        [Tooltip("空なら全展示を登録します。経路比較SceneではGameObject版と同じカタログ番号だけを登録します。")]
        [SerializeField] private int[] exhibitCatalogIndices = Array.Empty<int>();
        [Tooltip("床と距離基準の参照物を登録します。")]
        [SerializeField] private bool includeResearchArchitecture = true;

        private readonly List<Entity> m_Prototypes = new();
        private readonly List<InstanceRecord> m_Instances = new();
        private readonly List<int> m_DynamicIndices = new();
        private readonly List<ExplicitDrawRecord> m_ExplicitRecords = new();
        private World m_World;
        private EntityManager m_Manager;
        private RenderMeshArray m_RenderMeshArray;
        private Entity[] m_PrototypeByCatalogIndex;
        private DotsRadialLoadPreset m_CurrentPreset;
        private int m_DynamicCursor;
        private uint m_NextStableId = 1;
        private int m_ExplanationRevision;
        private bool m_HasCameraPose;
        private Omni.Logical.Position3 m_PreviousCameraPosition;
        private UnityEngine.Vector3 m_PreviousPhysicalCameraPosition;
        private Omni.RadialSettings m_PreviousRadialSettings;
        private string m_LastError = string.Empty;
        private IDisposable m_SharedCameraPacketRegistration;
#if UNITY_EDITOR
        private int m_SharedCameraPacketRequirementQueryCount;
        private bool m_EditorPreviewOwnsEntities;
#endif

        /// <summary>現在所有する描画Entity数です。</summary>
        public int EntityCount => m_Instances.Count + m_ExplicitRecords.Count;
        /// <summary>22件中、この3D SceneがEntities Graphicsへ登録する項目数です。</summary>
        public int ShaderEntityCount { get; private set; }
        /// <summary>実測互換性によりEntities Graphicsへ登録したShader Entity数です。</summary>
        public int EntitiesGraphicsShaderEntityCount { get; private set; }
        /// <summary>Entity所有の明示3D adapterへ登録したShader Entity数です。</summary>
        public int ExplicitShaderEntityCount { get; private set; }
        /// <summary>追加負荷Entity数です。</summary>
        public int LoadEntityCount { get; private set; }
        /// <summary>現在の負荷Presetです。</summary>
        public DotsRadialLoadPreset CurrentPreset => m_CurrentPreset;
        /// <summary>1 frameに更新する負荷Entityの比率です。</summary>
        public float UpdateRatio => updateRatio;
        /// <summary>説明対象または説明中の動的値が変わるたびに増えます。</summary>
        public int ExplanationRevision => m_ExplanationRevision;
        /// <summary>最後のFail Closed理由です。空なら初期化済みです。</summary>
        public string LastError => m_LastError;
#if UNITY_EDITOR
        internal Camera EditorPreviewCamera => targetCamera;

        /// <summary>Sceneを編集用に開いたとき、GalleryだけをEditor Worldへ一重に構築します。</summary>
        internal void EnsureEditorPreview()
        {
            // BuilderはAddComponent後にConfigureします。未配線の一瞬にBuildすると
            // 不要なエラーと不完全なEditor Worldを残すため、配線完了まで待ちます。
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
            if (!ReferenceEquals(m_World, currentWorld) ||
                m_Instances.Count + m_ExplicitRecords.Count != CountExpectedGalleryEntities() ||
                LoadEntityCount != 0)
            {
                Rebuild(DotsRadialLoadPreset.Gallery);
            }
            else if (m_SharedCameraPacketRegistration == null)
            {
                RegisterSharedCameraPacketTarget();
            }

            // Edit ModeではMonoBehaviour.LateUpdateが呼ばれません。Entityを構築した
            // その場で有限proxyとRenderBoundsを与え、最初のScene View描画に備えます。
            RefreshCameraProxiesIfNeeded();
        }

        /// <summary>編集中にCameraを動かした場合も、Galleryの有限proxyを追従させます。</summary>
        internal static void RefreshActiveEditorPreviewProxies()
        {
            if (Application.isPlaying)
            {
                return;
            }

            foreach (DotsRadialBootstrap bootstrap in s_Active)
            {
                if (bootstrap != null && bootstrap.isActiveAndEnabled &&
                    bootstrap.m_EditorPreviewOwnsEntities)
                {
                    bootstrap.RefreshCameraProxiesIfNeeded();
                }
            }
        }

        /// <summary>保存Sceneには触れず、編集用Worldに所有したEntityだけを解放します。</summary>
        internal void ReleaseEditorPreview()
        {
            if (!m_EditorPreviewOwnsEntities)
            {
                return;
            }

            m_EditorPreviewOwnsEntities = false;
            s_Active.Remove(this);
            DestroyOwnedEntities();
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

            if (!ReferenceEquals(m_World, currentWorld) || EntityCount == 0)
            {
                Rebuild(initialPreset);
            }
            else if (m_SharedCameraPacketRegistration == null)
            {
                RegisterSharedCameraPacketTarget();
            }
        }

        /// <summary>明示3D展示だけを、実Entityに結びついたScene View候補として渡します。</summary>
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

            foreach (ExplicitDrawRecord record in m_ExplicitRecords)
            {
                if (record.Mesh == null || record.Material == null ||
                    record.PassIndex < 0 || !m_Manager.Exists(record.Entity))
                {
                    continue;
                }

                DotsRadialCatalogAsset.Entry entry = catalog.Entries[record.CatalogIndex];
                destination.Add(new DotsRadialSceneViewExhibit(
                    m_World,
                    record.Entity,
                    record.Mesh,
                    record.Material,
                    record.PassIndex,
                    m_Manager.GetComponentData<DotsRadialLogicalPose>(record.Entity),
                    m_Manager.GetComponentData<DotsRadialLogicalBounds>(record.Entity),
                    entry.DisplayColor,
                    false,
                    false,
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
        /// 3D sampleが所有するGame Cameraかを判定します。
        /// Game用Featureのrenderer境界であり、Scene ViewのEditor専用previewは別経路です。
        /// camera packetは製品のRadialGlobalRenderSystemがCameraごとに所有します。
        /// </summary>
        internal static bool OwnsRenderCamera(Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.Game)
            {
                return false;
            }

            foreach (DotsRadialBootstrap bootstrap in s_Active)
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
                // Editでは初期負荷Presetを読まず、Galleryだけを直接生成します。
                // EditorLifetimeの後追い矯正に頼ると65,536件を一瞬作ってしまいます。
                EnsureEditorPreview();
                return;
            }
            m_EditorPreviewOwnsEntities = false;
#endif
            s_Active.Add(this);
            Rebuild(initialPreset);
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
            foreach (DotsRadialBootstrap bootstrap in s_Active)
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
            DotsRadialBootstrap[] owners =
                UnityEngine.Object.FindObjectsByType<DotsRadialBootstrap>(
                    FindObjectsInactive.Exclude);
            foreach (DotsRadialBootstrap bootstrap in owners)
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
                // Rebuild冒頭の破棄処理はdisposed済み旧Worldへアクセスせず、
                // 記録だけをclearして現在のDefault Worldへ所有権を移します。
                Rebuild(m_CurrentPreset);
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
            DestroyOwnedEntities();
        }

        private void LateUpdate()
        {
            if (m_World == null || !m_World.IsCreated || m_Instances.Count == 0)
            {
                return;
            }

            UpdateDynamicInstances();
            RefreshCameraProxiesIfNeeded();
        }

        private void RefreshCameraProxiesIfNeeded()
        {
            if (m_World == null || !m_World.IsCreated || m_Instances.Count == 0)
            {
                return;
            }

            if (!TryGetCameraFrame(
                    out Omni.Logical.Position3 cameraPosition,
                    out UnityEngine.Vector3 physicalCameraPosition,
                    out Omni.RadialSettings settings))
            {
                return;
            }

            bool cameraFrameChanged =
                !m_HasCameraPose ||
                cameraPosition != m_PreviousCameraPosition ||
                physicalCameraPosition != m_PreviousPhysicalCameraPosition ||
                !settings.Equals(m_PreviousRadialSettings);
            if (cameraFrameChanged)
            {
                RefreshAllProxies(
                    in cameraPosition,
                    physicalCameraPosition,
                    in settings);
                m_PreviousCameraPosition = cameraPosition;
                m_PreviousPhysicalCameraPosition = physicalCameraPosition;
                m_PreviousRadialSettings = settings;
                m_HasCameraPose = true;
            }
        }

        /// <summary>指定Presetで全Entityを決定的に再構築します。</summary>
        public void Rebuild(DotsRadialLoadPreset preset)
        {
            DestroyOwnedEntities();
            m_ExplanationRevision++;
            m_LastError = string.Empty;
            m_CurrentPreset = preset;
            m_World = World.DefaultGameObjectInjectionWorld;
            if (m_World == null || !m_World.IsCreated)
            {
                FailClosed("Default DOTS World is unavailable.");
                return;
            }

            if (catalog == null || catalog.Entries.Count != 22)
            {
                FailClosed("DOTS Radial catalog with exactly 22 entries is required.");
                return;
            }

            m_Manager = m_World.EntityManager;
            if (!BuildRenderMeshArray())
            {
                return;
            }

            m_PrototypeByCatalogIndex = new Entity[catalog.Entries.Count];
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                if (entry.Route != DotsRadialRenderRoute.EntitiesGraphics)
                {
                    continue;
                }

                if (!TryCreatePrototype(index, out Entity prototype))
                {
                    FailClosed("Could not create an Entities Graphics prototype for " + entry.DisplayName + ".");
                    DestroyOwnedEntities();
                    return;
                }

                m_PrototypeByCatalogIndex[index] = prototype;
            }

            CreatePrimaryExhibits();
            m_ExplicitRecords.Sort((left, right) =>
            {
                int queue = left.Material.renderQueue.CompareTo(right.Material.renderQueue);
                return queue != 0 ? queue : left.CatalogIndex.CompareTo(right.CatalogIndex);
            });
            if (includeResearchArchitecture)
            {
                CreateResearchBaseArchitecture();
            }
            CreateLoadEntities((int)preset);
            ShaderEntityCount = CountThreeDimensionalShaders();
            EntitiesGraphicsShaderEntityCount = CountRoute(
                DotsRadialRenderRoute.EntitiesGraphics);
            ExplicitShaderEntityCount = CountRoute(DotsRadialRenderRoute.Explicit3D);
            LoadEntityCount = (int)preset;
            m_HasCameraPose = false;
            RegisterSharedCameraPacketTarget();
        }

        /// <summary>HUDから負荷Presetを切り替えます。</summary>
        public void SetLoadPreset(DotsRadialLoadPreset preset)
        {
            Rebuild(preset);
        }

        /// <summary>負荷Entityの更新率を0〜1へ設定します。</summary>
        public void SetUpdateRatio(float ratio)
        {
            float next = Mathf.Clamp01(ratio);
            if (!Mathf.Approximately(updateRatio, next))
            {
                updateRatio = next;
                m_ExplanationRevision++;
            }
        }

        /// <summary>17 Shader、4距離基準、負荷点群1件を小さな固定集合として返します。</summary>
        public void CollectExplanationTargets(List<DotsRadialExplanationTarget> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }
            destination.Clear();
            if (catalog == null || catalog.Entries.Count != 22)
            {
                return;
            }

            for (int index = 0; index < 17; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                if (!entry.TryGetLogicalPosition(out Omni.Logical.Position3 position) ||
                    !DotsRadialExplanationCatalog.TryGet(
                        entry.Id, out DotsRadialExplanationCopy copy))
                {
                    continue;
                }
                destination.Add(CreateShaderExplanation(entry, in position, in copy));
            }

            AddArchitectureExplanation(
                destination, "architecture-floor", "近距離線形領域の床",
                "Camera付近の線形領域と接地感を確認します。",
                "Unlit Sphereを大きく平坦化した距離基準です。Shader展示17件とは別に数えます。",
                16, new float3(0f, -1.5f, 34f), new UnityEngine.Vector3(42f, 0.4f, 68f));
            AddArchitectureExplanation(
                destination, "architecture-mid", "中距離参照物",
                "Radial圧縮へ移る手前の見え方を確認します。",
                "ComplexLitの大型参照物です。Shader展示17件とは別の距離基準です。",
                1, new float3(0f, 25f, 350f), new UnityEngine.Vector3(70f, 70f, 70f));
            AddArchitectureExplanation(
                destination, "architecture-far", "遠距離Radial参照物",
                "遠距離でのRadial圧縮と画面上の安定性を確認します。",
                "SimpleLitの大型参照物です。実天体を表すオブジェクトではありません。",
                9, new float3(180f, 75f, 1800f), new UnityEngine.Vector3(240f, 240f, 240f));
            AddArchitectureExplanation(
                destination, "architecture-ultra", "超遠距離Radial参照物",
                "巨大なLogical距離を早期にfloat化せず描画できるか確認します。",
                "BakedLitの超遠距離参照物です。有限なUnity Transformは表示proxyに限定されます。",
                0, new float3(-1300f, 300f, 12000f), new UnityEngine.Vector3(1100f, 1100f, 1100f));

            if (LoadEntityCount > 0)
            {
                AddLoadExplanation(destination, LoadEntityCount);
            }
        }

        /// <summary>Scene生成器が参照を設定します。</summary>
        public void Configure(
            DotsRadialCatalogAsset targetCatalog,
            Camera camera,
            DotsRadialLoadPreset preset)
        {
            catalog = targetCatalog;
            targetCamera = camera;
            initialPreset = preset;
        }

        /// <summary>
        /// 経路比較Scene用に、登録する展示をカタログ番号で限定します。
        /// GameObject版と同じ集合・同じLogical姿勢だけを置き、遮蔽物の差を作りません。
        /// </summary>
        public void ConfigureExhibitSubset(int[] catalogIndices, bool includeArchitecture)
        {
            exhibitCatalogIndices = catalogIndices != null
                ? (int[])catalogIndices.Clone()
                : Array.Empty<int>();
            includeResearchArchitecture = includeArchitecture;
        }

        private bool IncludesExhibit(int catalogIndex)
        {
            return exhibitCatalogIndices == null || exhibitCatalogIndices.Length == 0 ||
                   Array.IndexOf(exhibitCatalogIndices, catalogIndex) >= 0;
        }

        /// <summary>負荷Entityを除くGallery（展示と建築物）のEntity数です。</summary>
        private int CountExpectedGalleryEntities()
        {
            if (catalog == null)
            {
                return 0;
            }

            int count = 0;
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                if (entry.Route != DotsRadialRenderRoute.Renderer2D && IncludesExhibit(index))
                {
                    count++;
                }
            }

            // CreateResearchBaseArchitectureの床・中距離・遠距離・超遠距離の4件です。
            return includeResearchArchitecture ? count + 4 : count;
        }

        private bool BuildRenderMeshArray()
        {
            var materials = new Material[catalog.Entries.Count];
            var meshes = new Mesh[catalog.Entries.Count];
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                materials[index] = entry.Material;
                meshes[index] = entry.Mesh;
                if (materials[index] == null || meshes[index] == null ||
                    materials[index].shader == null ||
                    !string.Equals(
                        materials[index].shader.name,
                        entry.ShaderName,
                        StringComparison.Ordinal))
                {
                    FailClosed("Catalog material or mesh is invalid at " + entry.Id + ".");
                    return false;
                }
            }

            m_RenderMeshArray = new RenderMeshArray(materials, meshes);
            return true;
        }

        private bool TryCreatePrototype(int catalogIndex, out Entity prototype)
        {
            prototype = m_Manager.CreateEntity();
            var description = new RenderMeshDescription(
                ShadowCastingMode.On,
                receiveShadows: true,
                motionVectorGenerationMode: MotionVectorGenerationMode.Camera,
                layer: gameObject.layer,
                renderingLayerMask: uint.MaxValue,
                lightProbeUsage: LightProbeUsage.Off);
            MaterialMeshInfo meshInfo = MaterialMeshInfo.FromRenderMeshArrayIndices(
                catalogIndex, catalogIndex);
            RenderMeshUtility.AddComponents(
                prototype,
                m_Manager,
                in description,
                m_RenderMeshArray,
                meshInfo);

            if (!DotsRadialPacketUtility.TryCreateDrawTransform(
                    Omni.Logical.Position3.Zero,
                    Omni.Logical.Matrix3x3.Identity,
                    out Omni.Rendering.Radial.DrawTransform draw))
            {
                m_Manager.DestroyEntity(prototype);
                prototype = Entity.Null;
                return false;
            }

            m_Manager.AddComponentData(prototype, new DotsRadialLogicalPose
            {
                Position = Omni.Logical.Position3.Zero,
                Basis = Omni.Logical.Matrix3x3.Identity,
                StableId = 0,
                Family = (byte)catalog.Entries[catalogIndex].Family,
            });
            if (!DotsRadialPacketUtility.TryCreateLogicalBounds(
                    catalog.Entries[catalogIndex].Mesh,
                    UnityEngine.Vector3.one,
                    out DotsRadialLogicalBounds prototypeBounds))
            {
                m_Manager.DestroyEntity(prototype);
                prototype = Entity.Null;
                return false;
            }
            m_Manager.AddComponentData(prototype, prototypeBounds);
            DotsRadialPacketUtility.AddMaterialProperties(
                m_Manager, prototype, in draw);
            m_Manager.SetComponentData(prototype, new LocalToWorld
            {
                Value = float4x4.identity,
            });
            m_Manager.AddComponent<Prefab>(prototype);
            m_Prototypes.Add(prototype);
            return true;
        }

        private void CreatePrimaryExhibits()
        {
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                if (entry.Route == DotsRadialRenderRoute.Renderer2D ||
                    !IncludesExhibit(index) ||
                    !entry.TryGetLogicalPosition(out Omni.Logical.Position3 position) ||
                    !DotsRadialPacketUtility.TryCreateBasis(
                        entry.LogicalScale, out Omni.Logical.Matrix3x3 basis))
                {
                    continue;
                }

                if (entry.Route == DotsRadialRenderRoute.EntitiesGraphics)
                {
                    CreateInstance(
                        index, in position, in basis, entry.LogicalScale,
                        false, default, 0f);
                }
                else if (entry.Route == DotsRadialRenderRoute.Explicit3D)
                {
                    CreateExplicitInstance(index, in position, in basis, entry.LogicalScale);
                }
            }
        }

        private void CreateResearchBaseArchitecture()
        {
            CreateFloatSafeInstance(16, new float3(0f, -1.5f, 34f), new UnityEngine.Vector3(42f, 0.4f, 68f));
            CreateFloatSafeInstance(1, new float3(0f, 25f, 350f), new UnityEngine.Vector3(70f, 70f, 70f));
            CreateFloatSafeInstance(9, new float3(180f, 75f, 1800f), new UnityEngine.Vector3(240f, 240f, 240f));
            CreateFloatSafeInstance(0, new float3(-1300f, 300f, 12000f), new UnityEngine.Vector3(1100f, 1100f, 1100f));
        }

        private static DotsRadialExplanationTarget CreateShaderExplanation(
            DotsRadialCatalogAsset.Entry entry,
            in Omni.Logical.Position3 position,
            in DotsRadialExplanationCopy copy)
        {
            return new DotsRadialExplanationTarget(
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
                alwaysShowMarker: false);
        }

        private void AddArchitectureExplanation(
            List<DotsRadialExplanationTarget> destination,
            string id,
            string title,
            string summary,
            string detail,
            int catalogIndex,
            float3 positionValue,
            UnityEngine.Vector3 scale)
        {
            if (!Omni.Logical.Position3.TryFromFloat3(
                    positionValue, out Omni.Logical.Position3 position))
            {
                return;
            }
            DotsRadialCatalogAsset.Entry entry = catalog.Entries[catalogIndex];
            destination.Add(new DotsRadialExplanationTarget(
                id,
                title,
                summary,
                detail,
                entry.ShaderName,
                "Distance Reference",
                DotsRadialExplanationCatalog.RouteLabel(entry.Route),
                entry.Mesh != null ? entry.Mesh.name : "Proxy",
                DotsRadialExplanationKind.Architecture,
                position,
                scale,
                entry.DisplayColor,
                priority: 1,
                alwaysShowMarker: false));
        }

        private void AddLoadExplanation(
            List<DotsRadialExplanationTarget> destination,
            int count)
        {
            int side = Mathf.CeilToInt(Mathf.Pow(count, 1f / 3f));
            int xCount = Mathf.Min(side, count);
            int yCount = Mathf.Min(side, Mathf.CeilToInt(count / (float)side));
            int zCount = Mathf.CeilToInt(count / (float)(side * side));
            const float spacing = 1.4f;
            const float objectSize = 0.34f;
            float xMin = -side * 0.5f * spacing;
            float xMax = (xCount - 1 - side * 0.5f) * spacing;
            float yMin = 11f;
            float yMax = 11f + (yCount - 1) * spacing;
            float zMin = 75f;
            float zMax = 75f + (zCount - 1) * spacing;
            var center = new float3(
                (xMin + xMax) * 0.5f,
                (yMin + yMax) * 0.5f,
                (zMin + zMax) * 0.5f);
            if (!Omni.Logical.Position3.TryFromFloat3(
                    center, out Omni.Logical.Position3 position))
            {
                return;
            }
            var size = new UnityEngine.Vector3(
                xMax - xMin + objectSize,
                yMax - yMin + objectSize,
                zMax - zMin + objectSize);
            destination.Add(new DotsRadialExplanationTarget(
                "load-group",
                "負荷Entity群",
                $"{count:N0} Entityを{EntitiesGraphicsShaderEntityCount}種類のEntities Graphics Shaderで反復表示します。",
                $"更新率は{UpdateRatio:P0}です。点群はShader展示17件に含めず、Entity数・material種類・Logical packet更新率を分離して測るための負荷軸です。",
                string.Empty,
                "Load Group",
                "Entities Graphics",
                $"{EntitiesGraphicsShaderEntityCount}種の小型proxy",
                DotsRadialExplanationKind.LoadGroup,
                position,
                size,
                new Color(0.35f, 0.86f, 1f, 1f),
                priority: 2,
                alwaysShowMarker: false));
        }

        private void CreateLoadEntities(int count)
        {
            if (count <= 0)
            {
                return;
            }

            var compatibleCatalogIndices = new List<int>();
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                if (catalog.Entries[index].Route == DotsRadialRenderRoute.EntitiesGraphics)
                {
                    compatibleCatalogIndices.Add(index);
                }
            }
            if (compatibleCatalogIndices.Count == 0)
            {
                FailClosed("No measured-compatible Entities Graphics shader is available.");
                return;
            }

            int side = Mathf.CeilToInt(Mathf.Pow(count, 1f / 3f));
            const float spacing = 1.4f;
            var scale = new UnityEngine.Vector3(0.34f, 0.34f, 0.34f);
            if (!DotsRadialPacketUtility.TryCreateBasis(scale, out Omni.Logical.Matrix3x3 basis))
            {
                return;
            }

            for (int index = 0; index < count; index++)
            {
                int xIndex = index % side;
                int yIndex = index / side % side;
                int zIndex = index / (side * side);
                float3 center = new float3(
                    (xIndex - side * 0.5f) * spacing,
                    11f + yIndex * spacing,
                    75f + zIndex * spacing);
                if (!Omni.Logical.Position3.TryFromFloat3(
                        center, out Omni.Logical.Position3 position))
                {
                    continue;
                }

                int catalogIndex = compatibleCatalogIndices[
                    index % compatibleCatalogIndices.Count];
                CreateInstance(
                    catalogIndex,
                    in position,
                    in basis,
                    scale,
                    true,
                    center,
                    index * 0.6180339f);
            }
        }

        private void CreateExplicitInstance(
            int catalogIndex,
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
            UnityEngine.Vector3 logicalScale)
        {
            DotsRadialCatalogAsset.Entry entry = catalog.Entries[catalogIndex];
            if (entry.Mesh == null || entry.Material == null ||
                !DotsRadialPacketUtility.TryCreateDrawTransform(
                    in position, in basis,
                    out Omni.Rendering.Radial.DrawTransform draw))
            {
                return;
            }

            if (!DotsRadialPacketUtility.TryCreateLogicalBounds(
                    entry.Mesh, logicalScale,
                    out DotsRadialLogicalBounds logicalBounds))
            {
                return;
            }

            Entity entity = m_Manager.CreateEntity(
                typeof(DotsRadialLogicalPose),
                typeof(DotsRadialLogicalBounds),
                typeof(DotsRadialExplicitRenderable));
            m_Manager.SetComponentData(entity, new DotsRadialLogicalPose
            {
                Position = position,
                Basis = basis,
                StableId = m_NextStableId++,
                Family = (byte)entry.Family,
            });
            m_Manager.SetComponentData(entity, new DotsRadialExplicitRenderable
            {
                CatalogIndex = catalogIndex,
            });
            m_Manager.SetComponentData(entity, logicalBounds);
            var block = new MaterialPropertyBlock();
            DotsRadialPacketUtility.WritePropertyBlock(block, in draw);
            m_ExplicitRecords.Add(new ExplicitDrawRecord
            {
                Entity = entity,
                CatalogIndex = catalogIndex,
                Mesh = entry.Mesh,
                Material = entry.Material,
                PassIndex = ResolveExplicitPass(entry.Material),
                PropertyBlock = block,
            });
        }

        /// <summary>Forward+ custom passへEntity所有のBRG不適合Shaderを提出します。</summary>
        internal static void AppendExplicitDrawCommands(
            RasterCommandBuffer command,
            bool transparent,
            in Omni.RadialGlobalRenderSystem.SharedCameraPacket cameraPacket)
        {
            foreach (DotsRadialBootstrap bootstrap in s_Active)
            {
                if (bootstrap != null && bootstrap.isActiveAndEnabled)
                {
                    bootstrap.AppendExplicitDrawCommandsInternal(
                        command, transparent, in cameraPacket);
                }
            }
        }

        private void AppendExplicitDrawCommandsInternal(
            RasterCommandBuffer command,
            bool transparent,
            in Omni.RadialGlobalRenderSystem.SharedCameraPacket cameraPacket)
        {
            if (command == null || m_World == null || !m_World.IsCreated)
            {
                return;
            }

            foreach (ExplicitDrawRecord record in m_ExplicitRecords)
            {
                if (!m_Manager.Exists(record.Entity) || record.Mesh == null ||
                    record.Material == null || record.PassIndex < 0 ||
                    (record.Material.renderQueue >= (int)RenderQueue.Transparent) != transparent)
                {
                    continue;
                }

                DotsRadialLogicalPose pose =
                    m_Manager.GetComponentData<DotsRadialLogicalPose>(record.Entity);
                Matrix4x4 matrix = Matrix4x4.identity;
                if (cameraPacket.Enabled)
                {
                    // non-DOTS precise分岐はCamera側の値もblockから読むため、Entities Graphics
                    // と同じCamera packetの中心・eye・View行で描きます。行列は物理照明位置用です。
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

                command.DrawMesh(
                    record.Mesh,
                    matrix,
                    record.Material,
                    0,
                    record.PassIndex,
                    record.PropertyBlock);
            }
        }

        private static int ResolveExplicitPass(Material material)
        {
            foreach (string name in new[]
                     {
                         "UniversalForward",
                         "UniversalForwardOnly",
                         "ForwardLit",
                         "BakedLit",
                         "Unlit",
                         "SRPDefaultUnlit",
                         "Spatial Mapping Occlusion",
                         "Spatial Mapping Wireframe",
                         "Default",
                     })
            {
                int pass = material.FindPass(name);
                if (pass >= 0)
                {
                    return pass;
                }
            }

            return material.passCount > 0 ? 0 : -1;
        }

        private void CreateFloatSafeInstance(
            int catalogIndex,
            float3 positionValue,
            UnityEngine.Vector3 scale)
        {
            if (!Omni.Logical.Position3.TryFromFloat3(
                    positionValue, out Omni.Logical.Position3 position) ||
                !DotsRadialPacketUtility.TryCreateBasis(
                    scale, out Omni.Logical.Matrix3x3 basis))
            {
                return;
            }

            if (catalog.Entries[catalogIndex].Route == DotsRadialRenderRoute.EntitiesGraphics)
            {
                CreateInstance(catalogIndex, in position, in basis, scale, false, default, 0f);
            }
            else if (catalog.Entries[catalogIndex].Route == DotsRadialRenderRoute.Explicit3D)
            {
                CreateExplicitInstance(catalogIndex, in position, in basis, scale);
            }
        }

        private void CreateInstance(
            int catalogIndex,
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
            UnityEngine.Vector3 scale,
            bool dynamic,
            float3 motionCenter,
            float motionPhase)
        {
            Entity prototype = m_PrototypeByCatalogIndex[catalogIndex];
            if (prototype == Entity.Null || !m_Manager.Exists(prototype) ||
                !DotsRadialPacketUtility.TryCreateDrawTransform(
                    in position, in basis,
                    out Omni.Rendering.Radial.DrawTransform draw))
            {
                return;
            }

            if (!DotsRadialPacketUtility.TryCreateLogicalBounds(
                    catalog.Entries[catalogIndex].Mesh, scale,
                    out DotsRadialLogicalBounds logicalBounds))
            {
                return;
            }

            Entity entity = m_Manager.Instantiate(prototype);
            if (!dynamic)
            {
                // 保守Boundsを持つ静的展示を負荷Entityのchunkから分離します。
                m_Manager.AddComponent<DotsRadialGalleryExhibit>(entity);
            }
            uint stableId = m_NextStableId++;
            m_Manager.SetComponentData(entity, new DotsRadialLogicalPose
            {
                Position = position,
                Basis = basis,
                StableId = stableId,
                Family = (byte)catalog.Entries[catalogIndex].Family,
            });
            m_Manager.SetComponentData(entity, logicalBounds);
            DotsRadialPacketUtility.WriteMaterialProperties(
                m_Manager, entity, in draw);
            var record = new InstanceRecord
            {
                Entity = entity,
                Position = position,
                Basis = basis,
                Scale = scale,
                Dynamic = dynamic,
                MotionCenter = motionCenter,
                MotionPhase = motionPhase,
            };
            m_Instances.Add(record);
            if (dynamic)
            {
                m_DynamicIndices.Add(m_Instances.Count - 1);
            }
        }

        private void UpdateDynamicInstances()
        {
            if (!(updateRatio > 0f) || m_DynamicIndices.Count == 0)
            {
                return;
            }

            int updateCount = Mathf.Clamp(
                Mathf.CeilToInt(m_DynamicIndices.Count * updateRatio),
                1,
                m_DynamicIndices.Count);
            bool hasCameraFrame = TryGetCameraFrame(
                out Omni.Logical.Position3 cameraPosition,
                out UnityEngine.Vector3 physicalCameraPosition,
                out Omni.RadialSettings settings);
            float time = Time.unscaledTime;
            for (int offset = 0; offset < updateCount; offset++)
            {
                int dynamicListIndex = (m_DynamicCursor + offset) % m_DynamicIndices.Count;
                int recordIndex = m_DynamicIndices[dynamicListIndex];
                InstanceRecord record = m_Instances[recordIndex];
                if (!m_Manager.Exists(record.Entity))
                {
                    continue;
                }

                float phase = record.MotionPhase + time * 0.35f;
                float3 positionValue = record.MotionCenter +
                                       new float3(math.cos(phase), math.sin(phase * 0.7f), math.sin(phase)) * 0.28f;
                if (!Omni.Logical.Position3.TryFromFloat3(
                        positionValue, out Omni.Logical.Position3 position) ||
                    !DotsRadialPacketUtility.TryCreateDrawTransform(
                        in position, in record.Basis,
                        out Omni.Rendering.Radial.DrawTransform draw))
                {
                    continue;
                }

                record.Position = position;
                m_Instances[recordIndex] = record;
                DotsRadialLogicalPose pose =
                    m_Manager.GetComponentData<DotsRadialLogicalPose>(record.Entity);
                pose.Position = position;
                m_Manager.SetComponentData(record.Entity, pose);
                DotsRadialPacketUtility.WriteMaterialProperties(
                    m_Manager, record.Entity, in draw);
                if (hasCameraFrame && DotsRadialPacketUtility.TryCreateProxy(
                        in position,
                        in cameraPosition,
                        in settings,
                        physicalCameraPosition,
                        record.Scale,
                        out LocalToWorld proxy))
                {
                    m_Manager.SetComponentData(record.Entity, proxy);
                }
            }

            m_DynamicCursor = (m_DynamicCursor + updateCount) % m_DynamicIndices.Count;
        }

        private void RefreshAllProxies(
            in Omni.Logical.Position3 cameraPosition,
            UnityEngine.Vector3 physicalCameraPosition,
            in Omni.RadialSettings settings)
        {
            for (int index = 0; index < m_Instances.Count; index++)
            {
                InstanceRecord record = m_Instances[index];
                if (m_Manager.Exists(record.Entity) &&
                    DotsRadialPacketUtility.TryCreateProxy(
                        in record.Position,
                        in cameraPosition,
                        in settings,
                        physicalCameraPosition,
                        record.Scale,
                        out LocalToWorld proxy))
                {
                    m_Manager.SetComponentData(record.Entity, proxy);
                    if (!record.Dynamic &&
                        DotsRadialPacketUtility.TryCreateGalleryObservationBounds(
                            in proxy, out RenderBounds renderBounds))
                    {
                        m_Manager.SetComponentData(record.Entity, renderBounds);
                    }
                }
            }
        }

        private bool TryGetCameraFrame(
            out Omni.Logical.Position3 cameraPosition,
            out UnityEngine.Vector3 physicalCameraPosition,
            out Omni.RadialSettings settings)
        {
            cameraPosition = Omni.Logical.Position3.Zero;
            physicalCameraPosition = UnityEngine.Vector3.zero;
            settings = Omni.RadialSettings.Default;
            Camera camera = targetCamera != null ? targetCamera : Camera.main;
            if (camera == null ||
                !Omni.Logical.RenderPose.TryResolve(
                    camera.transform, out Omni.Logical.RenderPose cameraPose))
            {
                return false;
            }

            physicalCameraPosition = camera.transform.position;
            if (!float.IsFinite(physicalCameraPosition.x) ||
                !float.IsFinite(physicalCameraPosition.y) ||
                !float.IsFinite(physicalCameraPosition.z))
            {
                return false;
            }

            cameraPosition = cameraPose.Position;
            if (camera.TryGetComponent(out Omni.RadialCamera radial))
            {
                settings = new Omni.RadialSettings(
                    radial.mode,
                    radial.EffectiveRadialScale,
                    radial.linearRadius,
                    radial.EffectiveLog2ViewScale,
                    radial.EffectiveFarClip);
            }

            return true;
        }

        private int CountThreeDimensionalShaders()
        {
            int count = 0;
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                if (catalog.Entries[index].Family != DotsRadialShaderFamily.Renderer2D &&
                    IncludesExhibit(index))
                {
                    count++;
                }
            }

            return count;
        }

        private int CountRoute(DotsRadialRenderRoute route)
        {
            int count = 0;
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                if (catalog.Entries[index].Route == route && IncludesExhibit(index))
                {
                    count++;
                }
            }

            return count;
        }

        private void DestroyOwnedEntities()
        {
            m_SharedCameraPacketRegistration?.Dispose();
            m_SharedCameraPacketRegistration = null;
            if (m_World != null && m_World.IsCreated)
            {
                for (int index = 0; index < m_Instances.Count; index++)
                {
                    Entity entity = m_Instances[index].Entity;
                    if (m_Manager.Exists(entity))
                    {
                        m_Manager.DestroyEntity(entity);
                    }
                }

                for (int index = 0; index < m_Prototypes.Count; index++)
                {
                    Entity entity = m_Prototypes[index];
                    if (m_Manager.Exists(entity))
                    {
                        m_Manager.DestroyEntity(entity);
                    }
                }

                for (int index = 0; index < m_ExplicitRecords.Count; index++)
                {
                    Entity entity = m_ExplicitRecords[index].Entity;
                    if (m_Manager.Exists(entity))
                    {
                        m_Manager.DestroyEntity(entity);
                    }
                }
            }

            m_Instances.Clear();
            m_Prototypes.Clear();
            m_DynamicIndices.Clear();
            m_ExplicitRecords.Clear();
            m_PrototypeByCatalogIndex = null;
            m_DynamicCursor = 0;
            m_NextStableId = 1;
            m_HasCameraPose = false;
            ShaderEntityCount = 0;
            EntitiesGraphicsShaderEntityCount = 0;
            ExplicitShaderEntityCount = 0;
            LoadEntityCount = 0;
        }

        private void RegisterSharedCameraPacketTarget()
        {
            m_SharedCameraPacketRegistration?.Dispose();
            m_SharedCameraPacketRegistration = null;
            if (!isActiveAndEnabled ||
                (m_Instances.Count == 0 && m_ExplicitRecords.Count == 0))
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

            if (!isActiveAndEnabled)
            {
#if UNITY_EDITOR
                RecordSharedCameraPacketRequirement(
                    Omni.RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None);
#endif
                return Omni.RadialGlobalRenderSystem
                    .SharedCameraPacketTargetRequirements.None;
            }

            Omni.RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                requirements = m_ExplicitRecords.Count > 0
                    ? Omni.RadialGlobalRenderSystem
                        .SharedCameraPacketTargetRequirements.GlobalShaderPacket
                    : Omni.RadialGlobalRenderSystem
                        .SharedCameraPacketTargetRequirements.None;
            if (m_Instances.Count > 0)
            {
                requirements |=
                    Omni.RadialGlobalRenderSystem
                        .SharedCameraPacketTargetRequirements.GlobalShaderPacket;
            }

#if UNITY_EDITOR
            if (HasSceneViewViewportContent())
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
                    "Assets/Development/Samples/DotsRadial/Scenes/DotsRadialResearchBase.unity" ||
                gameObject.scene !=
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene() ||
                GraphicsSettings.currentRenderPipeline is not
                    UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset pipeline ||
                pipeline.scriptableRenderer == null ||
                (m_Instances.Count == 0 && m_ExplicitRecords.Count == 0))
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
            Debug.LogError("[DOTS Radial Sample] " + message, this);
        }
    }
}
