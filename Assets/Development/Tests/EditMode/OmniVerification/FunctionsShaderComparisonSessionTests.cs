using System;
using NUnit.Framework;
using Omni.Verification.Editor;

namespace Omni.Verification.Tests
{
    /// <summary>Functions 比較の所有・非保存・復元契約を、実 Editor / GPU を動かさず検証します。</summary>
    public sealed class FunctionsShaderComparisonSessionTests
    {
        private sealed class State : FunctionsShaderComparisonSession.IState
        {
            internal int Writes;
            internal string ContextFailure;
            internal bool WarpValue = true;
            internal int EnabledValue;
            internal int MaskValue = 123;
            internal string FailOnWrite;
            public bool Warp { get => WarpValue; set { CheckWrite(nameof(Warp)); WarpValue = value; Writes++; } }
            public int DiagnosticEnabled { get => EnabledValue; set { CheckWrite(nameof(DiagnosticEnabled)); EnabledValue = value; Writes++; } }
            public int DiagnosticMask { get => MaskValue; set { CheckWrite(nameof(DiagnosticMask)); MaskValue = value; Writes++; } }
            private void CheckWrite(string property)
            {
                if (FailOnWrite == property) throw new InvalidOperationException("Injected setter failure: " + property);
            }
            public void ValidateContext()
            {
                if (ContextFailure != null) throw new InvalidOperationException(ContextFailure);
            }
        }

        [Test]
        public void StartDoesNotWriteAndRoundTripRestoresExactGlobals()
        {
            var state = new State();
            var session = new FunctionsShaderComparisonSession(state);
            try
            {
                Assert.That(state.Writes, Is.Zero);
                Assert.That(session.EnabledFeatures, Is.EqualTo(RenderingRegressionFeature.All));
                session.SetLogarithmic(false);
                session.SetFeature(RenderingRegressionFeature.DepthWrite, false);
                Assert.That(state.WarpValue, Is.False);
                Assert.That(state.EnabledValue, Is.EqualTo(1));
                Assert.That(state.MaskValue, Is.EqualTo((int)(RenderingRegressionFeature.All & ~RenderingRegressionFeature.DepthWrite)));
                session.SetLogarithmic(true);
                session.SetFeature(RenderingRegressionFeature.DepthWrite, true);
            }
            finally { session.Dispose(); }
            Assert.That(state.WarpValue, Is.True);
            Assert.That(state.EnabledValue, Is.Zero);
            Assert.That(state.MaskValue, Is.EqualTo(123));
        }

        [Test]
        public void OriginallyDisabledWarpIsRestoredAndDisposeIsIdempotent()
        {
            var state = new State { WarpValue = false };
            var session = new FunctionsShaderComparisonSession(state);
            session.SetLogarithmic(true);
            session.Dispose();
            int writes = state.Writes;
            session.Dispose();
            Assert.That(state.WarpValue, Is.False);
            Assert.That(state.Writes, Is.EqualTo(writes));
            Assert.That(session.IsActive, Is.False);
            Assert.Throws<ObjectDisposedException>(() => session.SetLogarithmic(true));
        }

        [Test]
        public void SecondSessionAndExistingDiagnosticOwnerAreRejectedWithoutWrites()
        {
            var state = new State();
            using (var session = new FunctionsShaderComparisonSession(state))
            {
                var second = new State();
                Assert.Throws<InvalidOperationException>(() => new FunctionsShaderComparisonSession(second));
                Assert.That(second.Writes, Is.Zero);
            }
            var busy = new State { EnabledValue = 1 };
            Assert.Throws<InvalidOperationException>(() => new FunctionsShaderComparisonSession(busy));
            Assert.That(busy.Writes, Is.Zero);
        }

        [TestCase(RenderingRegressionFeature.None)]
        [TestCase(RenderingRegressionFeature.All)]
        [TestCase(RenderingRegressionFeature.Normals)]
        [TestCase(RenderingRegressionFeature.DecalReceiver)]
        [TestCase(RenderingRegressionFeature.Geometry | RenderingRegressionFeature.DepthWrite)]
        [TestCase((RenderingRegressionFeature)(1 << 29))]
        public void UnsupportedOrCompositeFeatureIsRejectedWithoutWrites(RenderingRegressionFeature feature)
        {
            var state = new State();
            using var session = new FunctionsShaderComparisonSession(state);
            Assert.Throws<ArgumentOutOfRangeException>(() => session.SetFeature(feature, false));
            Assert.That(state.Writes, Is.Zero);
        }

        [Test]
        public void ChangedSceneBlocksMutationButDoesNotBlockGlobalRestore()
        {
            var state = new State();
            var session = new FunctionsShaderComparisonSession(state);
            session.SetLogarithmic(false);
            state.ContextFailure = "Scene changed";
            int writes = state.Writes;
            Assert.Throws<InvalidOperationException>(() => session.SetFeature(RenderingRegressionFeature.Geometry, false));
            Assert.That(state.Writes, Is.EqualTo(writes));
            session.Dispose();
            Assert.That(state.WarpValue, Is.True);
        }

        [Test]
        public void ForeignWarpIsPreservedWhileOwnedDiagnosticPairIsRestored()
        {
            var state = new State();
            var session = new FunctionsShaderComparisonSession(state);
            session.SetLogarithmic(false);
            session.SetFeature(RenderingRegressionFeature.Geometry, false);
            state.WarpValue = true;
            int writes = state.Writes;
            Assert.Throws<InvalidOperationException>(() => session.SetLogarithmic(false));
            Assert.That(state.Writes, Is.EqualTo(writes));
            Assert.Throws<InvalidOperationException>(() => session.Dispose());
            Assert.That(state.WarpValue, Is.True);
            Assert.That(state.EnabledValue, Is.Zero);
            Assert.That(state.MaskValue, Is.EqualTo(123));
            Assert.That(session.IsActive, Is.False);
            using var next = new FunctionsShaderComparisonSession(new State());
        }

        [Test]
        public void ForeignMaskPreservesWholeDiagnosticPairButRestoresOwnedWarp()
        {
            var state = new State();
            var session = new FunctionsShaderComparisonSession(state);
            session.SetLogarithmic(false);
            session.SetFeature(RenderingRegressionFeature.DepthWrite, false);
            state.MaskValue = 42;
            Assert.Throws<InvalidOperationException>(() => session.Dispose());
            Assert.That(state.WarpValue, Is.True);
            Assert.That(state.EnabledValue, Is.EqualTo(1));
            Assert.That(state.MaskValue, Is.EqualTo(42));
        }

        [Test]
        public void InvalidContextAtStartIsRejectedWithoutWritesOrOwnerLeak()
        {
            var state = new State { ContextFailure = "Not Functions" };
            Assert.Throws<InvalidOperationException>(() => new FunctionsShaderComparisonSession(state));
            Assert.That(state.Writes, Is.Zero);
            using var valid = new FunctionsShaderComparisonSession(new State());
            Assert.That(valid.IsActive, Is.True);
        }

        [Test]
        public void ExplicitReadDetectsForeignValuesWithoutWrites()
        {
            var state = new State();
            var session = new FunctionsShaderComparisonSession(state);
            session.ValidateCurrentState();
            state.WarpValue = false;
            int writes = state.Writes;
            Assert.Throws<InvalidOperationException>(() => session.ValidateCurrentState());
            Assert.That(state.Writes, Is.EqualTo(writes));
            Assert.Throws<InvalidOperationException>(() => session.Dispose());
            Assert.That(state.WarpValue, Is.False);
            Assert.That(session.IsActive, Is.False);
        }

        [TestCase("Warp")]
        [TestCase("DiagnosticEnabled")]
        [TestCase("DiagnosticMask")]
        public void FailedOwnedRestoreKeepsRecoveryAndRejectsNewWrites(string property)
        {
            var state = new State();
            var session = new FunctionsShaderComparisonSession(state);
            try
            {
                session.SetLogarithmic(false);
                session.SetFeature(RenderingRegressionFeature.DepthWrite, false);
                state.FailOnWrite = property;
                Assert.Throws<InvalidOperationException>(() => session.Dispose());
                Assert.That(session.IsActive, Is.True, "未復元の所有値を失わないこと。");
                Assert.Throws<InvalidOperationException>(() => new FunctionsShaderComparisonSession(new State()));
                int writes = state.Writes;
                Assert.Throws<InvalidOperationException>(() => session.SetLogarithmic(true));
                Assert.Throws<InvalidOperationException>(() => session.ValidateCurrentState());
                Assert.That(state.Writes, Is.EqualTo(writes));
                state.FailOnWrite = null;
                session.Dispose();
                Assert.That(state.WarpValue, Is.True);
                Assert.That(state.EnabledValue, Is.Zero);
                Assert.That(state.MaskValue, Is.EqualTo(123));
                Assert.That(session.IsActive, Is.False);
            }
            finally { state.FailOnWrite = null; session.Dispose(); }
        }

        [Test]
        public void ForeignChangeAfterPartialRestoreIsNotOverwritten()
        {
            var state = new State();
            var session = new FunctionsShaderComparisonSession(state);
            session.SetLogarithmic(false);
            session.SetFeature(RenderingRegressionFeature.Geometry, false);
            state.FailOnWrite = "DiagnosticMask";
            Assert.Throws<InvalidOperationException>(() => session.Dispose());
            Assert.That(state.EnabledValue, Is.Zero);
            Assert.That(state.WarpValue, Is.True);
            state.FailOnWrite = null;
            state.MaskValue = 42;
            Assert.Throws<InvalidOperationException>(() => session.Dispose());
            Assert.That(state.MaskValue, Is.EqualTo(42));
            Assert.That(state.EnabledValue, Is.Zero);
            Assert.That(session.IsActive, Is.False);
        }

        [TestCase("Assets/Omni/Verification/Functions/Depth.unity", true)]
        [TestCase("Assets/Omni/Verification/Functions/Lighting/Example.unity", true)]
        [TestCase("Assets/Scenes/Terminal/TerminalScene.unity", false)]
        [TestCase("Assets/Omni/Verification/FunctionsOther/Depth.unity", false)]
        [TestCase("Assets/Omni/Verification/Functions/../Depth.unity", false)]
        [TestCase("", false)]
        public void ScenePathHasExactFunctionsBoundary(string path, bool expected)
        {
            Assert.That(FunctionsShaderComparisonSession.IsFunctionsScenePath(path), Is.EqualTo(expected));
        }

        [TestCase(true, false, false)]
        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(true, true, true)]
        public void OnlyAnActiveEditModeControllerBlocksTheSession(
            bool activeAndEnabled, bool runsInEditMode, bool blocks)
        {
            Assert.That(FunctionsShaderComparisonSession.IsActiveEditModeController(
                activeAndEnabled, runsInEditMode), Is.EqualTo(blocks));
        }
    }
}
