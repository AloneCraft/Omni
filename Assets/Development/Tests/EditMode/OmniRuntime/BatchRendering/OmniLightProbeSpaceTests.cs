using NUnit.Framework;
using Omni.Lighting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering.Tests
{
    /// <summary>移動した表示Rootから有限なLight Probeベイク空間への対応を固定します。</summary>
    [TestFixture]
    public sealed class OmniLightProbeSpaceTests
    {
        [Test]
        public void ShiftedDisplayRoot_MapsChildPointBackToBakedWorld()
        {
            var displayRoot = new GameObject("Shifted display root");
            try
            {
                displayRoot.transform.position = new Vector3(74f, 364f, -2419f);
                OmniLightProbeSpace space = displayRoot.AddComponent<OmniLightProbeSpace>();
                Vector3 localPoint = new Vector3(0f, 2.24417114f, 1.06225586f);
                Vector3 displayWorld = displayRoot.transform.TransformPoint(localPoint);

                Assert.That(space.TryToBakedPosition(displayWorld, out Vector3 baked), Is.True);
                Assert.That(Vector3.Distance(baked, localPoint), Is.LessThan(1e-5f));
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
            }
        }

        [Test]
        public void ExplicitBakedRoot_MapsRelativePointIntoThatSpace()
        {
            var displayRoot = new GameObject("Display root");
            var bakedRoot = new GameObject("Baked root");
            try
            {
                displayRoot.transform.SetPositionAndRotation(
                    new Vector3(74f, 364f, -2419f),
                    Quaternion.Euler(0f, 25f, 0f));
                bakedRoot.transform.SetPositionAndRotation(
                    new Vector3(-10f, 3f, 8f),
                    Quaternion.Euler(0f, -15f, 0f));
                OmniLightProbeSpace space = displayRoot.AddComponent<OmniLightProbeSpace>();
                space.Configure(bakedRoot.transform);
                Vector3 localPoint = new Vector3(.25f, 2f, -1f);

                Assert.That(
                    space.TryToBakedPosition(
                        displayRoot.transform.TransformPoint(localPoint),
                        out Vector3 baked),
                    Is.True);
                Assert.That(
                    Vector3.Distance(baked, bakedRoot.transform.TransformPoint(localPoint)),
                    Is.LessThan(1e-5f));
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
                Object.DestroyImmediate(bakedRoot);
            }
        }

        [Test]
        public void NonFiniteDisplayPosition_IsRejected()
        {
            var displayRoot = new GameObject("Display root");
            try
            {
                OmniLightProbeSpace space = displayRoot.AddComponent<OmniLightProbeSpace>();
                Assert.That(
                    space.TryToBakedPosition(
                        new Vector3(float.NaN, 0f, 0f),
                        out Vector3 _),
                    Is.False);
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
            }
        }

        [Test]
        public void Requirement_WhenAdded_AlsoAddsSpaceWithWorldOriginContract()
        {
            var displayRoot = new GameObject("Display root");
            try
            {
                OmniLightProbeSpaceRequirement requirement =
                    displayRoot.AddComponent<OmniLightProbeSpaceRequirement>();

                Assert.That(displayRoot.GetComponent<OmniLightProbeSpace>(), Is.Not.Null);
                Assert.That(requirement.ExpectedBakedSpaceRoot, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
            }
        }

        [Test]
        public void Requirement_AddedToExistingSpace_PreservesSampleAndShWithoutInvalidation()
        {
            var displayRoot = new GameObject("Shifted display root");
            var rendererOwner = new GameObject("Renderer");
            int notifications = 0;
            try
            {
                displayRoot.transform.position = new Vector3(74f, 364f, -2419f);
                rendererOwner.transform.SetParent(displayRoot.transform, false);
                rendererOwner.transform.localPosition = new Vector3(1f, 2f, 3f);
                OmniLightProbeSpace space =
                    displayRoot.AddComponent<OmniLightProbeSpace>();
                MeshRenderer renderer = rendererOwner.AddComponent<MeshRenderer>();
                Matrix4x4 objectToWorld = renderer.localToWorldMatrix;
                Assert.That(
                    RadialLightProbeSampling.TryResolve(
                        renderer,
                        in objectToWorld,
                        out Vector3 beforeSample,
                        out string beforeReason),
                    Is.True,
                    beforeReason);
                LightProbes.GetInterpolatedProbe(
                    beforeSample,
                    renderer,
                    out SphericalHarmonicsL2 beforeSh);

                void OnChanged() => notifications++;
                OmniLightProbeSpace.LightProbeSpaceChanged += OnChanged;
                try
                {
                    displayRoot.AddComponent<OmniLightProbeSpaceRequirement>();
                }
                finally
                {
                    OmniLightProbeSpace.LightProbeSpaceChanged -= OnChanged;
                }

                objectToWorld = renderer.localToWorldMatrix;
                Assert.That(
                    RadialLightProbeSampling.TryResolve(
                        renderer,
                        in objectToWorld,
                        out Vector3 afterSample,
                        out string afterReason),
                    Is.True,
                    afterReason);
                LightProbes.GetInterpolatedProbe(
                    afterSample,
                    renderer,
                    out SphericalHarmonicsL2 afterSh);

                Assert.That(afterSample, Is.EqualTo(beforeSample));
                Assert.That(notifications, Is.Zero);
                for (int channel = 0; channel < 3; channel++)
                {
                    for (int coefficient = 0; coefficient < 9; coefficient++)
                    {
                        Assert.That(
                            afterSh[channel, coefficient],
                            Is.EqualTo(beforeSh[channel, coefficient]).Within(1e-6f));
                    }
                }
                Assert.That(space.BakedSpaceRoot, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
            }
        }

        [Test]
        public void Configure_ChangedReference_EmitsInvalidationOncePerChange()
        {
            var displayRoot = new GameObject("Display root");
            var bakedRoot = new GameObject("Baked root");
            int notifications = 0;
            OmniLightProbeSpace space = displayRoot.AddComponent<OmniLightProbeSpace>();
            void OnChanged() => notifications++;
            OmniLightProbeSpace.LightProbeSpaceChanged += OnChanged;
            try
            {
                space.Configure(bakedRoot.transform);
                space.Configure(bakedRoot.transform);
                space.Configure(null);

                Assert.That(notifications, Is.EqualTo(2));
            }
            finally
            {
                OmniLightProbeSpace.LightProbeSpaceChanged -= OnChanged;
                Object.DestroyImmediate(displayRoot);
                Object.DestroyImmediate(bakedRoot);
            }
        }

        [Test]
        public void BrgSamplePosition_UsesMappedSpaceWhenAnchorIsAbsent()
        {
            var displayRoot = new GameObject("Display root");
            var rendererOwner = new GameObject("Renderer");
            try
            {
                displayRoot.transform.position = new Vector3(74f, 364f, -2419f);
                displayRoot.AddComponent<OmniLightProbeSpace>();
                rendererOwner.transform.SetParent(displayRoot.transform, false);
                rendererOwner.transform.localPosition = new Vector3(0f, 2.25f, 1.06f);
                MeshRenderer renderer = rendererOwner.AddComponent<MeshRenderer>();
                Matrix4x4 objectToWorld = renderer.localToWorldMatrix;

                bool resolved = RadialLightProbeSampling.TryResolve(
                    renderer,
                    in objectToWorld,
                    out Vector3 sample,
                    out string reason);

                Assert.That(resolved, Is.True, reason);
                Assert.That(
                    Vector3.Distance(sample, rendererOwner.transform.localPosition),
                    Is.LessThan(1e-4f),
                    "大座標をfloat Matrix4x4へ格納する境界では0.1mm以内の量子化誤差を許容します。");
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
            }
        }

        [Test]
        public void BrgSamplePosition_ExplicitProbeAnchorOverridesMappedSpace()
        {
            var displayRoot = new GameObject("Display root");
            var rendererOwner = new GameObject("Renderer");
            var anchor = new GameObject("Explicit probe anchor");
            try
            {
                displayRoot.transform.position = new Vector3(74f, 364f, -2419f);
                displayRoot.AddComponent<OmniLightProbeSpace>();
                rendererOwner.transform.SetParent(displayRoot.transform, false);
                MeshRenderer renderer = rendererOwner.AddComponent<MeshRenderer>();
                anchor.transform.position = new Vector3(9f, 8f, 7f);
                renderer.probeAnchor = anchor.transform;
                Matrix4x4 objectToWorld = renderer.localToWorldMatrix;

                bool resolved = RadialLightProbeSampling.TryResolve(
                    renderer,
                    in objectToWorld,
                    out Vector3 sample,
                    out string reason);

                Assert.That(resolved, Is.True, reason);
                Assert.That(
                    Vector3.Distance(sample, anchor.transform.position),
                    Is.LessThan(1e-5f));
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
                Object.DestroyImmediate(anchor);
            }
        }

        [Test]
        public void BrgSamplePosition_WithoutSpaceUsesDisplayWorldPosition()
        {
            var rendererOwner = new GameObject("Renderer");
            try
            {
                rendererOwner.transform.position = new Vector3(12f, -3f, 8f);
                MeshRenderer renderer = rendererOwner.AddComponent<MeshRenderer>();
                Matrix4x4 objectToWorld = renderer.localToWorldMatrix;

                bool resolved = RadialLightProbeSampling.TryResolve(
                    renderer,
                    in objectToWorld,
                    out Vector3 sample,
                    out string reason);

                Assert.That(resolved, Is.True, reason);
                Assert.That(
                    Vector3.Distance(sample, rendererOwner.transform.position),
                    Is.LessThan(1e-5f));
            }
            finally
            {
                Object.DestroyImmediate(rendererOwner);
            }
        }

        [Test]
        public void BrgSamplePosition_NonFiniteMatrixIsRejectedWithReason()
        {
            var rendererOwner = new GameObject("Renderer");
            try
            {
                MeshRenderer renderer = rendererOwner.AddComponent<MeshRenderer>();
                Matrix4x4 objectToWorld = Matrix4x4.identity;
                objectToWorld.m03 = float.NaN;

                bool resolved = RadialLightProbeSampling.TryResolve(
                    renderer,
                    in objectToWorld,
                    out Vector3 _,
                    out string reason);

                Assert.That(resolved, Is.False);
                Assert.That(reason, Is.Not.Empty);
            }
            finally
            {
                Object.DestroyImmediate(rendererOwner);
            }
        }

        [Test]
        public void BrgSamplePosition_NullRendererIsRejectedWithReason()
        {
            Matrix4x4 objectToWorld = Matrix4x4.identity;

            bool resolved = RadialLightProbeSampling.TryResolve(
                null,
                in objectToWorld,
                out Vector3 _,
                out string reason);

            Assert.That(resolved, Is.False);
            Assert.That(reason, Is.Not.Empty);
        }
    }
}
