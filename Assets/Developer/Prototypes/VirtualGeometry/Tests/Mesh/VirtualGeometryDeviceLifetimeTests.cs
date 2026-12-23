using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;

namespace VirtualGeometry.Omni.Tests
{
    public sealed class VirtualGeometryDeviceLifetimeTests
    {
        [Test]
        public void FeatureCanBeInitializedRepeatedlyOnTheCurrentDevice()
        {
            var feature = ScriptableObject.CreateInstance<VirtualGeometryRenderFeature>();
            try
            {
                feature.Create();
                feature.Create();
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12)
                {
                    var shader = Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometrySelect");
                    Assert.That(shader, Is.Not.Null);
                    Assert.That(shader.HasKernel("Reset"), Is.True);
                }
            }
            finally
            {
                feature.Dispose();
                Object.DestroyImmediate(feature);
            }
        }

        [Test]
        public void RetiredResourcesReleaseOnceAndWaitOnlyForAnActualDevice()
        {
            int released = 0;
            VirtualGeometryRetiredResources.Retire(() => ++released);
            int beforeDrain = released;
            VirtualGeometryRetiredResources.Drain();
            Assert.That(released, Is.EqualTo(1));
            VirtualGeometryRetiredResources.Drain();
            Assert.That(released, Is.EqualTo(1));
            Assert.That(beforeDrain, Is.EqualTo(SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ? 1 : 0));
        }
    }
}
