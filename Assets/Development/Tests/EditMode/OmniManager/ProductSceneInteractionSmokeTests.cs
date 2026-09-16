#if UNITY_EDITOR
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class ProductSceneInteractionSmokeTests
    {
        [Test]
        public void HorizontalLookDominance_PureYaw_Passes()
        {
            Quaternion start = Quaternion.Euler(23.0f, 47.0f, 11.0f);
            Quaternion actual = Quaternion.AngleAxis(8.0f, start * Vector3.up) * start;

            Assert.That(
                ProductSceneInteractionSmoke.IsHorizontalLookDominantForTesting(
                    start, actual, out string diagnostic),
                Is.True,
                diagnostic);
        }

        [Test]
        public void HorizontalLookDominance_PurePitch_Fails()
        {
            Quaternion start = Quaternion.Euler(23.0f, 47.0f, 11.0f);
            Quaternion actual = Quaternion.AngleAxis(8.0f, start * Vector3.right) * start;

            Assert.That(
                ProductSceneInteractionSmoke.IsHorizontalLookDominantForTesting(
                    start, actual, out string diagnostic),
                Is.False,
                diagnostic);
        }
    }
}
#endif
