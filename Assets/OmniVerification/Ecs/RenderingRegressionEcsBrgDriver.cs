using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Omni.BatchRendering;
using Omni.Rendering.Radial;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Ecs
{
    /// <summary>
    /// Geometry GameObject を生成せず、実 Entity/System の Logical pose を Omni BRG へ渡します。
    /// この経路は Entities Graphics ではなく、RENDER-EG-001 と明確に分離します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RenderingRegressionEcsBrgDriver : MonoBehaviour,
        IRenderingRegressionInstanceCountReceiver
    {
        public const int RecordByteSize = 128;

        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private Mesh mesh;
        [SerializeField] private Material material;
        [SerializeField] private Camera[] cameras = Array.Empty<Camera>();
        [SerializeField] private Bounds conservativeRenderBounds =
            new(UnityEngine.Vector3.zero, UnityEngine.Vector3.one * 10000f);
        [SerializeField, Min(1)] private int configuredInstanceCount = 2;

        private World m_World;
        private RenderingRegressionPoseSystem m_System;
        private Entity m_ClockEntity;
        private EntityQuery m_RenderQuery;
        private RadialBatchRendererAdapter m_Adapter;
        private LogicalBoundsProvider m_Provider;
        private readonly HashSet<ulong> m_RegisteredViews = new();
        private readonly Dictionary<uint, int> m_StableSlots = new();
        private readonly List<LogicalBoundsRecord> m_LogicalBounds = new();
        private string m_ContextKey = string.Empty;

        public int EntityCount => m_World == null || !m_World.IsCreated
            ? 0
            : m_RenderQuery.CalculateEntityCount();
        public bool UsesEntitiesGraphics => false;
        public int ConfiguredInstanceCount => configuredInstanceCount;
        public uint LastStepIndex { get; private set; }
        public RadialBatchBackendState BackendState =>
            m_Adapter == null ? RadialBatchBackendState.Disabled : m_Adapter.BackendState;
        public int RegisteredViewCount => m_RegisteredViews.Count;
        public RadialBatchRuntimeCounters RuntimeCounters =>
            m_Adapter == null ? default : m_Adapter.Counters;

        public int GetLastDirectDrawCommandCount()
        {
            if (m_Adapter == null || cameras == null)
            {
                return -1;
            }
            for (int index = 0; index < cameras.Length; index++)
            {
                Camera camera = cameras[index];
                if (camera == null) continue;
                RadialBatchViewKey key = RadialBatchViewKey.FromCamera(camera);
                if (m_Adapter.TryGetViewDrawDiagnostics(in key, out RadialBatchViewDrawDiagnostics value))
                {
                    return value.LastDirectDrawCommandCount;
                }
            }
            return -1;
        }

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            TryInitialize(out _);
        }

        private void Update()
        {
            if (controller == null)
            {
                return;
            }

            if (controller.TryGetExecutionContext(out RenderingRegressionExecutionContext context))
            {
                string key = context.CaseId + "|" + context.PresetId + "|" +
                    configuredInstanceCount;
                if (!string.Equals(key, m_ContextKey, StringComparison.Ordinal))
                {
                    DisposeResources();
                    m_ContextKey = key;
                    TryInitialize(out _);
                }
            }
            if (m_World == null || !m_World.IsCreated)
            {
                return;
            }

            m_World.EntityManager.SetComponentData(m_ClockEntity,
                new RenderingRegressionEcsClock
                {
                    TimeSeconds = controller.Clock.TimeSeconds,
                    StepIndex = controller.Clock.StepIndex,
                });
            // 手動 World は既定の SimulationSystemGroup へ自動登録されないため、
            // 所有 System を明示的に一度だけ進めます。
            m_System.Update();
            LastStepIndex = controller.Clock.StepIndex;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            DisposeResources();
        }

        private void OnDestroy() => DisposeResources();

        public void Configure(
            RenderingRegressionRuntimeController runtimeController,
            Mesh sourceMesh,
            Material sourceMaterial,
            Camera[] renderCameras)
        {
            DisposeResources();
            controller = runtimeController;
            mesh = sourceMesh;
            material = sourceMaterial;
            cameras = renderCameras ?? Array.Empty<Camera>();
        }

        public bool TryInitialize(out string error)
        {
            error = string.Empty;
            if (m_World != null && m_World.IsCreated)
            {
                return m_Adapter != null && m_Adapter.IsReady;
            }

            if (mesh == null || material == null)
            {
                error = "ECS Omni BRG mesh/material is missing.";
                return false;
            }

            m_World = new World("Omni Rendering Regression ECS");
            m_System = m_World.GetOrCreateSystemManaged<RenderingRegressionPoseSystem>();
            EntityManager manager = m_World.EntityManager;
            m_ClockEntity = manager.CreateEntity(typeof(RenderingRegressionEcsClock));
            CreateFixtureEntities(manager);
            m_RenderQuery = manager.CreateEntityQuery(
                ComponentType.ReadOnly<RenderingRegressionLogicalPose>(),
                ComponentType.ReadOnly<RenderingRegressionRenderIdentity>());

            int count = m_RenderQuery.CalculateEntityCount();
            m_Provider = new LogicalBoundsProvider(m_LogicalBounds);
            var configuration = new RadialBatchRendererConfiguration(
                mesh,
                material,
                conservativeRenderBounds,
                count,
                instanceRecordByteSize: RecordByteSize,
                motionMode: MotionVectorGenerationMode.Object,
                shadowCastingMode: ShadowCastingMode.Off,
                receiveShadows: false);
            m_Adapter = new RadialBatchRendererAdapter(in configuration, m_Provider);
            if (!m_Adapter.Initialize())
            {
                error = "Omni BRG adapter initialization failed.";
                DisposeResources();
                return false;
            }

            return true;
        }

        public bool ConfigureInstanceCount(int instanceCount, out string reason)
        {
            if (instanceCount <= 0 || instanceCount > 100_000)
            {
                reason = "ECS instance count must be in the range 1..100000.";
                return false;
            }
            reason = string.Empty;
            if (configuredInstanceCount == instanceCount)
            {
                return true;
            }
            configuredInstanceCount = instanceCount;
            DisposeResources();
            return !isActiveAndEnabled || TryInitialize(out reason);
        }

        private void CreateFixtureEntities(EntityManager manager)
        {
            Omni.Logical.Scalar diameter = Omni.Logical.Scalar.One;
            if (controller != null &&
                controller.TryGetExecutionContext(out RenderingRegressionExecutionContext context))
            {
                diameter = context.Diameter;
                m_ContextKey = context.CaseId + "|" + context.PresetId + "|" +
                    configuredInstanceCount;
            }
            TryScale(diameter, 8f, out Omni.Logical.Scalar centerZ);
            TryScale(diameter, 0.15f, out Omni.Logical.Scalar amplitude);
            TryScale(diameter, 0.5f, out Omni.Logical.Scalar baseRadius);
            Omni.Logical.Scalar.TryAdd(baseRadius, amplitude, out Omni.Logical.Scalar radius);
            Omni.Logical.Position3 parentCenter = new(new Omni.Logical.Vector3(
                Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, centerZ));
            Entity parent = CreateEntity(manager, 1U, Entity.Null,
                parentCenter,
                amplitude, 0.7f, 0f);
            m_LogicalBounds.Add(new LogicalBoundsRecord
            {
                Center = parentCenter,
                Radius = radius,
            });
            for (int index = 1; index < configuredInstanceCount; index++)
            {
                int column = index % 100;
                int row = index / 100;
                TryScale(diameter, (column - 49.5f) * 0.03f,
                    out Omni.Logical.Scalar x);
                TryScale(diameter, (row % 100 - 49.5f) * 0.03f,
                    out Omni.Logical.Scalar y);
                TryScale(diameter, (row / 100) * 0.03f,
                    out Omni.Logical.Scalar z);
                Omni.Logical.Scalar.TryAdd(centerZ, z, out Omni.Logical.Scalar worldZ);
                CreateEntity(manager, unchecked((uint)index + 1U), parent,
                    new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z)),
                    amplitude, index % 2 == 0 ? 0.7f : -1.1f, index * 0.013f);
                m_LogicalBounds.Add(new LogicalBoundsRecord
                {
                    Center = new Omni.Logical.Position3(
                        new Omni.Logical.Vector3(x, y, worldZ)),
                    Radius = radius,
                });
            }
        }

        private Entity CreateEntity(
            EntityManager manager,
            uint stableId,
            Entity parent,
            Omni.Logical.Position3 basePosition,
            Omni.Logical.Scalar amplitude,
            float speed,
            float phase)
        {
            Entity entity = manager.CreateEntity(
                typeof(RenderingRegressionLogicalPose),
                typeof(RenderingRegressionRenderIdentity),
                typeof(RenderingRegressionTrajectory));
            manager.SetComponentData(entity, new RenderingRegressionLogicalPose
            {
                CurrentPosition = basePosition,
                PreviousPosition = basePosition,
                CurrentBasis = Omni.Logical.Matrix3x3.Identity,
                PreviousBasis = Omni.Logical.Matrix3x3.Identity,
            });
            manager.SetComponentData(entity, new RenderingRegressionRenderIdentity
            {
                StableId = stableId,
                Generation = 1U,
                MeshId = mesh.GetEntityId().GetHashCode(),
                MaterialId = material.GetEntityId().GetHashCode(),
                Parent = parent,
            });
            manager.SetComponentData(entity, new RenderingRegressionTrajectory
            {
                BasePosition = basePosition,
                TranslationAmplitudeMeters = amplitude,
                AngularSpeedRadians = speed,
                PhaseRadians = phase,
                Scale = stableId == 1U ? new float3(1f) : new float3(0.5f, 1.2f, 0.75f),
            });
            m_StableSlots.Add(stableId, m_StableSlots.Count + 1);
            return entity;
        }

        private static bool TryScale(
            in Omni.Logical.Scalar value,
            float factor,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Scalar.TryFromFloat(factor, out Omni.Logical.Scalar scalar) &&
                Omni.Logical.Scalar.TryMultiply(value, scalar, out result);
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            _ = context;
            if (camera == null || m_Adapter == null || !m_Adapter.IsReady ||
                controller == null ||
                controller.ExecutionPath != RenderingRegressionExecutionPath.EcsOmniBrg ||
                !ShouldRender(camera))
            {
                return;
            }

            RadialBatchViewKey viewKey = RadialBatchViewKey.FromCamera(camera);
            if (!viewKey.IsValid ||
                !RadialViewRegistry.TryGetCurrent(viewKey.Value, out ViewSnapshot snapshot) ||
                !snapshot.IsBatchCameraView)
            {
                return;
            }

            Matrix4x4 gpuProjection = GL.GetGPUProjectionMatrix(
                camera.projectionMatrix, camera.targetTexture != null);
            if (!RadialBrgViewHeader.TryCreate(
                    in snapshot, gpuProjection, Matrix4x4.identity, out RadialBrgViewHeader header))
            {
                return;
            }

            using NativeArray<RenderingRegressionEcsGpuRecord> records =
                CreateRecords(snapshot.WarpCenter);
            if (!records.IsCreated)
            {
                return;
            }

            m_Adapter.SetExpectedFrameRevision(snapshot.FrameRevision);
            bool ready = m_Adapter.TryCreateOrReplaceView(
                in viewKey, snapshot.FrameRevision, in header, records);
            if (ready)
            {
                m_RegisteredViews.Add(viewKey.Value);
            }
        }

        private NativeArray<RenderingRegressionEcsGpuRecord> CreateRecords(
            in Omni.Logical.Position3 warpCenter)
        {
            int count = m_RenderQuery.CalculateEntityCount();
            var records = new NativeArray<RenderingRegressionEcsGpuRecord>(
                count + 1, Allocator.Temp, NativeArrayOptions.ClearMemory);
            using NativeArray<Entity> entities = m_RenderQuery.ToEntityArray(Allocator.Temp);
            EntityManager manager = m_World.EntityManager;
            for (int index = 0; index < entities.Length; index++)
            {
                Entity entity = entities[index];
                RenderingRegressionLogicalPose pose =
                    manager.GetComponentData<RenderingRegressionLogicalPose>(entity);
                RenderingRegressionRenderIdentity identity =
                    manager.GetComponentData<RenderingRegressionRenderIdentity>(entity);
                if (!m_StableSlots.TryGetValue(identity.StableId, out int slot) ||
                    !TryEncode(in warpCenter, in pose, out RenderingRegressionEcsGpuRecord record))
                {
                    continue;
                }

                record.CurrentBasisRow1.w = math.asfloat(identity.StableId);
                record.CurrentBasisRow2.w = math.asfloat(identity.Generation);
                records[slot] = record;
            }

            return records;
        }

        private static bool TryEncode(
            in Omni.Logical.Position3 warpCenter,
            in RenderingRegressionLogicalPose pose,
            out RenderingRegressionEcsGpuRecord record)
        {
            record = default;
            if (!Omni.Logical.RenderPose.TryCreate(
                    pose.CurrentPosition, pose.CurrentBasis, true, out Omni.Logical.RenderPose currentPose) ||
                !Omni.Logical.RenderPose.TryCreate(
                    pose.PreviousPosition, pose.PreviousBasis, true, out Omni.Logical.RenderPose previousPose) ||
                !DrawTransform.TryCreate(in warpCenter, in currentPose, out DrawTransform current) ||
                !DrawTransform.TryCreate(in warpCenter, in previousPose, out DrawTransform previous))
            {
                return false;
            }

            record.CurrentRelative = new Vector4(
                current.RelativePositionMantissa.x,
                current.RelativePositionMantissa.y,
                current.RelativePositionMantissa.z,
                current.RelativePositionExponent);
            record.CurrentBasisRow0 = current.BasisRow0;
            record.CurrentBasisRow0.w = current.BasisExponent;
            record.CurrentBasisRow1 = current.BasisRow1;
            record.CurrentBasisRow2 = current.BasisRow2;
            record.PreviousRelative = new Vector4(
                previous.RelativePositionMantissa.x,
                previous.RelativePositionMantissa.y,
                previous.RelativePositionMantissa.z,
                previous.RelativePositionExponent);
            record.PreviousBasisRow0 = previous.BasisRow0;
            record.PreviousBasisRow0.w = previous.BasisExponent;
            record.PreviousBasisRow1 = previous.BasisRow1;
            record.PreviousBasisRow2 = previous.BasisRow2;
            return true;
        }

        private bool ShouldRender(Camera camera)
        {
            if (cameras == null || cameras.Length == 0)
            {
                return camera == Camera.main;
            }

            return Array.IndexOf(cameras, camera) >= 0;
        }

        private void DisposeResources()
        {
            m_Adapter?.Dispose();
            m_Adapter = null;
            m_Provider?.Dispose();
            m_Provider = null;
            m_RegisteredViews.Clear();
            m_StableSlots.Clear();
            m_LogicalBounds.Clear();
            if (m_World != null && m_World.IsCreated)
            {
                m_World.Dispose();
            }
            m_World = null;
            m_System = null;
            m_ContextKey = string.Empty;
            LastStepIndex = 0U;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct RenderingRegressionEcsGpuRecord
        {
            public Vector4 CurrentRelative;
            public Vector4 CurrentBasisRow0;
            public Vector4 CurrentBasisRow1;
            public Vector4 CurrentBasisRow2;
            public Vector4 PreviousRelative;
            public Vector4 PreviousBasisRow0;
            public Vector4 PreviousBasisRow1;
            public Vector4 PreviousBasisRow2;
        }

        private struct LogicalBoundsRecord
        {
            public Omni.Logical.Position3 Center;
            public Omni.Logical.Scalar Radius;
        }

        private sealed class LogicalBoundsProvider : IRadialBatchContentProvider, IDisposable
        {
            private NativeArray<LogicalBoundsRecord> m_Records;

            public LogicalBoundsProvider(IReadOnlyList<LogicalBoundsRecord> records)
            {
                ResidentInstanceCount = records?.Count ?? 0;
                m_Records = new NativeArray<LogicalBoundsRecord>(
                    ResidentInstanceCount, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory);
                for (int index = 0; index < ResidentInstanceCount; index++)
                {
                    m_Records[index] = records[index];
                }
            }

            public int ResidentInstanceCount { get; }

            public JobHandle ScheduleCulling(
                in RadialBatchCullingInput input,
                NativeArray<int> visibleInstanceIndices,
                NativeReference<int> visibleInstanceCount,
                JobHandle dependency)
            {
                return new CullLogicalBoundsJob
                {
                    Records = m_Records,
                    Input = input,
                    VisibleInstanceIndices = visibleInstanceIndices,
                    VisibleInstanceCount = visibleInstanceCount,
                }.Schedule(dependency);
            }

            public void Dispose()
            {
                if (m_Records.IsCreated)
                {
                    m_Records.Dispose();
                }
            }

            private struct CullLogicalBoundsJob : IJob
            {
                [ReadOnly] public NativeArray<LogicalBoundsRecord> Records;
                [ReadOnly] public RadialBatchCullingInput Input;
                public NativeArray<int> VisibleInstanceIndices;
                public NativeReference<int> VisibleInstanceCount;

                public void Execute()
                {
                    int visible = 0;
                    for (int index = 0; index < Records.Length; index++)
                    {
                        if (IsVisible(Records[index]))
                        {
                            VisibleInstanceIndices[visible++] = index + 1;
                        }
                    }
                    VisibleInstanceCount.Value = visible;
                }

                private bool IsVisible(in LogicalBoundsRecord record)
                {
                    if (Input.ForceAllVisible || !Input.Frustum.IsValid ||
                        Input.NearClip <= Omni.Logical.Scalar.Zero ||
                        Input.FarClip <= Omni.Logical.Scalar.Zero)
                    {
                        return true;
                    }
                    if (!Omni.Logical.Position3.TryDifference(
                            record.Center, Input.Frustum.Origin,
                            out Omni.Logical.Vector3 relative) ||
                        !TryDot(relative, Input.Frustum.Forward,
                            out Omni.Logical.Scalar depth) ||
                        !Omni.Logical.Scalar.TryAdd(
                            depth, record.Radius, out Omni.Logical.Scalar farEdge) ||
                        !Omni.Logical.Scalar.TrySubtract(
                            depth, record.Radius, out Omni.Logical.Scalar nearEdge))
                    {
                        return true;
                    }
                    return farEdge >= Input.NearClip && nearEdge <= Input.FarClip;
                }

                private static bool TryDot(
                    in Omni.Logical.Vector3 vector,
                    UnityEngine.Vector3 direction,
                    out Omni.Logical.Scalar result)
                {
                    result = Omni.Logical.Scalar.Zero;
                    return Omni.Logical.Scalar.TryFromFloat(
                               direction.x, out Omni.Logical.Scalar dx) &&
                        Omni.Logical.Scalar.TryFromFloat(
                            direction.y, out Omni.Logical.Scalar dy) &&
                        Omni.Logical.Scalar.TryFromFloat(
                            direction.z, out Omni.Logical.Scalar dz) &&
                        Omni.Logical.Scalar.TryMultiply(
                            vector.X, dx, out Omni.Logical.Scalar x) &&
                        Omni.Logical.Scalar.TryMultiply(
                            vector.Y, dy, out Omni.Logical.Scalar y) &&
                        Omni.Logical.Scalar.TryMultiply(
                            vector.Z, dz, out Omni.Logical.Scalar z) &&
                        Omni.Logical.Scalar.TryAdd(x, y, out Omni.Logical.Scalar xy) &&
                        Omni.Logical.Scalar.TryAdd(xy, z, out result);
                }
            }
        }
    }
}
