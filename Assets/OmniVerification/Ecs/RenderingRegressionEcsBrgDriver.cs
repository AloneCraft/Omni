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
    public sealed class RenderingRegressionEcsBrgDriver : MonoBehaviour
    {
        public const int RecordByteSize = 128;

        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private Mesh mesh;
        [SerializeField] private Material material;
        [SerializeField] private Camera[] cameras = Array.Empty<Camera>();
        [SerializeField] private Bounds conservativeRenderBounds =
            new(UnityEngine.Vector3.zero, UnityEngine.Vector3.one * 10000f);

        private World m_World;
        private RenderingRegressionPoseSystem m_System;
        private Entity m_ClockEntity;
        private EntityQuery m_RenderQuery;
        private RadialBatchRendererAdapter m_Adapter;
        private AllVisibleProvider m_Provider;
        private readonly HashSet<ulong> m_RegisteredViews = new();
        private readonly Dictionary<uint, int> m_StableSlots = new();

        public int EntityCount => m_World == null || !m_World.IsCreated
            ? 0
            : m_RenderQuery.CalculateEntityCount();
        public bool UsesEntitiesGraphics => false;
        public uint LastStepIndex { get; private set; }
        public RadialBatchBackendState BackendState =>
            m_Adapter == null ? RadialBatchBackendState.Disabled : m_Adapter.BackendState;

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            TryInitialize(out _);
        }

        private void Update()
        {
            if (m_World == null || !m_World.IsCreated || controller == null)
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
            m_Provider = new AllVisibleProvider(count);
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

        private void CreateFixtureEntities(EntityManager manager)
        {
            Entity parent = CreateEntity(manager, 1U, Entity.Null,
                new float3(0f, 0f, 0f), 1.5f, 0.7f, 0f);
            CreateEntity(manager, 2U, parent,
                new float3(3f, 0f, 0f), 0.75f, -1.1f, 1.2f);
        }

        private Entity CreateEntity(
            EntityManager manager,
            uint stableId,
            Entity parent,
            float3 basePosition,
            float amplitude,
            float speed,
            float phase)
        {
            Omni.Logical.Position3.TryFromFloat3(basePosition, out Omni.Logical.Position3 position);
            Entity entity = manager.CreateEntity(
                typeof(RenderingRegressionLogicalPose),
                typeof(RenderingRegressionRenderIdentity),
                typeof(RenderingRegressionTrajectory));
            manager.SetComponentData(entity, new RenderingRegressionLogicalPose
            {
                CurrentPosition = position,
                PreviousPosition = position,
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
                BasePosition = position,
                TranslationAmplitudeMeters = amplitude,
                AngularSpeedRadians = speed,
                PhaseRadians = phase,
                Scale = stableId == 1U ? new float3(1f) : new float3(0.5f, 1.2f, 0.75f),
            });
            m_StableSlots.Add(stableId, m_StableSlots.Count + 1);
            return entity;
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
            m_Provider = null;
            m_RegisteredViews.Clear();
            m_StableSlots.Clear();
            if (m_World != null && m_World.IsCreated)
            {
                m_World.Dispose();
            }
            m_World = null;
            m_System = null;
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

        private sealed class AllVisibleProvider : IRadialBatchContentProvider
        {
            public AllVisibleProvider(int count) => ResidentInstanceCount = count;
            public int ResidentInstanceCount { get; }

            public JobHandle ScheduleCulling(
                in RadialBatchCullingInput input,
                NativeArray<int> visibleInstanceIndices,
                NativeReference<int> visibleInstanceCount,
                JobHandle dependency)
            {
                _ = input;
                for (int index = 0; index < ResidentInstanceCount; index++)
                {
                    visibleInstanceIndices[index] = index + 1;
                }
                visibleInstanceCount.Value = ResidentInstanceCount;
                return dependency;
            }
        }
    }
}
