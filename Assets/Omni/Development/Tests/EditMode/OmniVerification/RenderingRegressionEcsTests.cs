using System.Runtime.InteropServices;
using NUnit.Framework;
using Omni.Verification.Ecs;
using Unity.Entities;
using Unity.Mathematics;

namespace Omni.Verification.Tests
{
    public sealed class RenderingRegressionEcsTests
    {
        [Test]
        public void EcsGpuRecord_HasConfiguredStride()
        {
            Assert.That(
                Marshal.SizeOf<RenderingRegressionEcsBrgDriver.RenderingRegressionEcsGpuRecord>(),
                Is.EqualTo(RenderingRegressionEcsBrgDriver.RecordByteSize));
        }

        [Test]
        public void PoseSystem_UpdatesActualEntityAndPreservesHistory()
        {
            using var world = new World("Omni ECS regression test");
            RenderingRegressionPoseSystem system =
                world.GetOrCreateSystemManaged<RenderingRegressionPoseSystem>();
            EntityManager manager = world.EntityManager;
            Entity clock = manager.CreateEntity(typeof(RenderingRegressionEcsClock));
            Entity entity = manager.CreateEntity(
                typeof(RenderingRegressionLogicalPose),
                typeof(RenderingRegressionRenderIdentity),
                typeof(RenderingRegressionTrajectory));
            Omni.Logical.Position3.TryFromFloat3(
                new float3(10f, 0f, 0f), out Omni.Logical.Position3 basePosition);
            manager.SetComponentData(entity, new RenderingRegressionLogicalPose
            {
                CurrentPosition = basePosition,
                PreviousPosition = basePosition,
                CurrentBasis = Omni.Logical.Matrix3x3.Identity,
                PreviousBasis = Omni.Logical.Matrix3x3.Identity,
            });
            manager.SetComponentData(entity, new RenderingRegressionRenderIdentity
            {
                StableId = 42U,
                Generation = 3U,
                Parent = Entity.Null,
            });
            Assert.That(Omni.Logical.Scalar.TryFromFloat(
                2f, out Omni.Logical.Scalar translationAmplitude), Is.True);
            manager.SetComponentData(entity, new RenderingRegressionTrajectory
            {
                BasePosition = basePosition,
                TranslationAmplitudeMeters = translationAmplitude,
                AngularSpeedRadians = 1f,
                Scale = new float3(1f),
            });
            manager.SetComponentData(clock, new RenderingRegressionEcsClock
            {
                TimeSeconds = 0.25,
                StepIndex = 1,
            });

            system.Update();

            RenderingRegressionLogicalPose pose =
                manager.GetComponentData<RenderingRegressionLogicalPose>(entity);
            RenderingRegressionRenderIdentity identity =
                manager.GetComponentData<RenderingRegressionRenderIdentity>(entity);
            Assert.That(pose.HistoryValid, Is.EqualTo(1));
            Assert.That(pose.PreviousPosition, Is.EqualTo(basePosition));
            Assert.That(pose.CurrentPosition, Is.Not.EqualTo(basePosition));
            Assert.That(identity.StableId, Is.EqualTo(42U));
            Assert.That(identity.Generation, Is.EqualTo(3U));
        }

        [Test]
        public void Driver_IsExplicitlyNotEntitiesGraphics()
        {
            var gameObject = new UnityEngine.GameObject("ECS BRG driver test");
            try
            {
                gameObject.SetActive(false);
                var driver = gameObject.AddComponent<RenderingRegressionEcsBrgDriver>();
                Assert.That(driver.UsesEntitiesGraphics, Is.False);
                Assert.That(gameObject.GetComponent<UnityEngine.Renderer>(), Is.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }
    }
}
