using System.Globalization;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Omni.Verification.Ecs
{
    /// <summary>実 Entity の Logical pose を共通固定時計から更新します。</summary>
    [DisableAutoCreation]
    public sealed partial class RenderingRegressionPoseSystem : SystemBase
    {
        private EntityQuery m_ClockQuery;
        private EntityQuery m_PoseQuery;

        protected override void OnCreate()
        {
            m_ClockQuery = GetEntityQuery(ComponentType.ReadOnly<RenderingRegressionEcsClock>());
            m_PoseQuery = GetEntityQuery(
                ComponentType.ReadWrite<RenderingRegressionLogicalPose>(),
                ComponentType.ReadOnly<RenderingRegressionTrajectory>(),
                ComponentType.ReadOnly<RenderingRegressionRenderIdentity>());
        }

        protected override void OnUpdate()
        {
            if (m_ClockQuery.CalculateEntityCount() != 1)
            {
                return;
            }

            RenderingRegressionEcsClock clock =
                m_ClockQuery.GetSingleton<RenderingRegressionEcsClock>();
            using NativeArray<Entity> entities = m_PoseQuery.ToEntityArray(Allocator.Temp);
            for (int index = 0; index < entities.Length; index++)
            {
                Entity entity = entities[index];
                RenderingRegressionLogicalPose pose =
                    EntityManager.GetComponentData<RenderingRegressionLogicalPose>(entity);
                RenderingRegressionTrajectory trajectory =
                    EntityManager.GetComponentData<RenderingRegressionTrajectory>(entity);
                RenderingRegressionRenderIdentity identity =
                    EntityManager.GetComponentData<RenderingRegressionRenderIdentity>(entity);

                pose.PreviousPosition = pose.CurrentPosition;
                pose.PreviousBasis = pose.CurrentBasis;
                double angle = trajectory.PhaseRadians +
                    clock.TimeSeconds * trajectory.AngularSpeedRadians;
                if (!TryScaledOffset(
                        trajectory.TranslationAmplitudeMeters,
                        (float)System.Math.Sin(angle),
                        (float)System.Math.Cos(angle),
                        out Omni.Logical.Vector3 offset) ||
                    !Omni.Logical.Position3.TryAdd(
                        trajectory.BasePosition, offset, out Omni.Logical.Position3 position) ||
                    !TryCreateBasis((float)angle, trajectory.Scale, out Omni.Logical.Matrix3x3 basis))
                {
                    pose.HistoryValid = 0;
                    EntityManager.SetComponentData(entity, pose);
                    continue;
                }

                if (identity.Parent != Entity.Null &&
                    EntityManager.Exists(identity.Parent) &&
                    EntityManager.HasComponent<RenderingRegressionLogicalPose>(identity.Parent))
                {
                    RenderingRegressionLogicalPose parent =
                        EntityManager.GetComponentData<RenderingRegressionLogicalPose>(identity.Parent);
                    if (Omni.Logical.Position3.TryDifference(
                            position, Omni.Logical.Position3.Zero,
                            out Omni.Logical.Vector3 localOffset) &&
                        Omni.Logical.Matrix3x3.TryMultiplyVector(
                            parent.CurrentBasis, localOffset,
                            out Omni.Logical.Vector3 transformedOffset) &&
                        Omni.Logical.Position3.TryAdd(
                            parent.CurrentPosition, transformedOffset, out position) &&
                        Omni.Logical.Matrix3x3.TryMultiply(
                            parent.CurrentBasis, basis,
                            out Omni.Logical.Matrix3x3 composedBasis))
                    {
                        basis = composedBasis;
                    }
                    else
                    {
                        pose.HistoryValid = 0;
                        EntityManager.SetComponentData(entity, pose);
                        continue;
                    }
                }

                pose.CurrentPosition = position;
                pose.CurrentBasis = basis;
                pose.HistoryValid = clock.StepIndex == 0 ? (byte)0 : (byte)1;
                EntityManager.SetComponentData(entity, pose);
            }
        }

        private static bool TryCreateOffset(
            float x, float y, float z, out Omni.Logical.Vector3 result)
        {
            result = Omni.Logical.Vector3.Zero;
            return TryScalar(x, out Omni.Logical.Scalar sx) &&
                   TryScalar(y, out Omni.Logical.Scalar sy) &&
                   TryScalar(z, out Omni.Logical.Scalar sz) &&
                   AssignVector(sx, sy, sz, out result);
        }

        private static bool TryScaledOffset(
            in Omni.Logical.Scalar amplitude,
            float sine,
            float cosine,
            out Omni.Logical.Vector3 result)
        {
            result = Omni.Logical.Vector3.Zero;
            return TryScalar(sine, out Omni.Logical.Scalar sineScalar) &&
                TryScalar(cosine, out Omni.Logical.Scalar cosineScalar) &&
                Omni.Logical.Scalar.TryMultiply(
                    amplitude, sineScalar, out Omni.Logical.Scalar x) &&
                Omni.Logical.Scalar.TryMultiply(
                    amplitude, cosineScalar, out Omni.Logical.Scalar z) &&
                AssignVector(x, Omni.Logical.Scalar.Zero, z, out result);
        }

        private static bool TryCreateBasis(
            float angle, float3 scale, out Omni.Logical.Matrix3x3 result)
        {
            result = Omni.Logical.Matrix3x3.Identity;
            float sine = math.sin(angle);
            float cosine = math.cos(angle);
            float[] values =
            {
                cosine * scale.x, 0f, sine * scale.z,
                0f, scale.y, 0f,
                -sine * scale.x, 0f, cosine * scale.z,
            };
            var scalar = new Omni.Logical.Scalar[9];
            for (int index = 0; index < scalar.Length; index++)
            {
                if (!TryScalar(values[index], out scalar[index]))
                {
                    return false;
                }
            }

            result = new Omni.Logical.Matrix3x3(
                scalar[0], scalar[1], scalar[2],
                scalar[3], scalar[4], scalar[5],
                scalar[6], scalar[7], scalar[8]);
            return true;
        }

        private static bool TryScalar(float value, out Omni.Logical.Scalar scalar) =>
            Omni.Logical.Scalar.TryParse(
                value.ToString("R", CultureInfo.InvariantCulture), out scalar);

        private static bool AssignVector(
            in Omni.Logical.Scalar x,
            in Omni.Logical.Scalar y,
            in Omni.Logical.Scalar z,
            out Omni.Logical.Vector3 result)
        {
            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }
    }
}
