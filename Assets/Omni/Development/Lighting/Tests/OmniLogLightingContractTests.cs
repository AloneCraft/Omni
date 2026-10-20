using System.Collections.Generic;
using NUnit.Framework;
using Omni.Development.Lighting;
using Unity.Mathematics;

namespace Omni.Development.Lighting.Tests
{
    public sealed class OmniLogLightingContractTests
    {
        private static Omni.Logical.Position3 P(float x, float y, float z)
        {
            Assert.IsTrue(Omni.Logical.Position3.TryFromFloat3(new float3(x, y, z), out var p));
            return p;
        }

        [Test]
        public void SelectsNearestCellAndReturnsLocalPosition()
        {
            var cells = new List<Omni.Logical.Position3> { P(0, 0, 0), P(100, 0, 0) };
            bool ok = OmniLogLightingContract.TryEvaluate(
                P(90, 0, 0), cells, 50f, 1f, out var result, out _);

            Assert.IsTrue(ok);
            Assert.AreEqual(1, result.CellIndex);
            Assert.AreEqual(-10f, result.LocalPosition.x, 1e-4f);
            Assert.AreEqual(Mathf_Log2(1 + 10f), result.LogRadius, 1e-4f);
        }

        [Test]
        public void TieKeepsFirstCell()
        {
            var cells = new List<Omni.Logical.Position3> { P(-10, 0, 0), P(10, 0, 0) };
            Assert.IsTrue(OmniLogLightingContract.TryEvaluate(
                P(0, 0, 0), cells, 50f, 1f, out var result, out _));
            Assert.AreEqual(0, result.CellIndex);
        }

        [Test]
        public void FailsClosedOutsideCellRadius()
        {
            var cells = new List<Omni.Logical.Position3> { P(0, 0, 0) };
            Assert.IsFalse(OmniLogLightingContract.TryEvaluate(
                P(100, 0, 0), cells, 50f, 1f, out _, out string reason));
            Assert.IsNotEmpty(reason);
        }

        [Test]
        public void FailsClosedOnInvalidInputs()
        {
            var cells = new List<Omni.Logical.Position3> { P(0, 0, 0) };
            Assert.IsFalse(OmniLogLightingContract.TryEvaluate(
                P(0, 0, 0), new List<Omni.Logical.Position3>(), 50f, 1f, out _, out _));
            Assert.IsFalse(OmniLogLightingContract.TryEvaluate(
                P(0, 0, 0), cells, 0f, 1f, out _, out _));
            Assert.IsFalse(OmniLogLightingContract.TryEvaluate(
                P(0, 0, 0), cells, 50f, float.NaN, out _, out _));
        }

        private static float Mathf_Log2(float value) => (float)System.Math.Log(value, 2.0);
    }
}
