using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class RadialRenderingSwitchVfxStateTests
    {
        [Test]
        public void FullyRadial_VfxOnlyScene_RequiresReadyBackend()
        {
            var state = new RadialRenderingSwitch.State
            {
                CamerasTotal = 1,
                CamerasWithRadialEnabled = 1,
                Materials = new RadialSceneState
                {
                    Vfx = new RadialVfxSceneState
                    {
                        Backend = RadialVfxBackendState.NeedsGeneration,
                        RequiredAssets = 1,
                    },
                },
            };

            Assert.IsFalse(state.IsFullyRadial);

            state.Materials.Vfx = new RadialVfxSceneState
            {
                Backend = RadialVfxBackendState.Ready,
                RequiredAssets = 1,
                ReadyAssets = 1,
            };
            Assert.IsTrue(state.IsFullyRadial);
        }

        // UB-009: 最初からRadialのスロットは、切替の対象がある（HasSwitchTargets）と数えるが、
        // 適用済み（標準へ戻す対象）には数えず、どちらの切替も妨げない。

        [Test]
        public void NativeOnlyCameraLessScene_HasSwitchTargets_AndIsFullyRadialAndFullyUnity()
        {
            var state = new RadialRenderingSwitch.State
            {
                Materials = new RadialSceneState { NativeRadialSlots = 1 },
            };

            Assert.IsTrue(state.IsFullyRadial);
            Assert.IsTrue(state.IsFullyUnity);
        }

        [Test]
        public void EmptyCameraLessScene_StillHasNoSwitchTargets()
        {
            var state = new RadialRenderingSwitch.State { Materials = new RadialSceneState() };

            Assert.IsFalse(state.IsFullyRadial);
            Assert.IsFalse(state.IsFullyUnity);
        }

        [Test]
        public void NativeWithApplicable_IsNotFullyRadial_ButFullyUnity()
        {
            var state = new RadialRenderingSwitch.State
            {
                Materials = new RadialSceneState { NativeRadialSlots = 1, ApplicableSlots = 1 },
            };

            Assert.IsFalse(state.IsFullyRadial);
            Assert.IsTrue(state.IsFullyUnity);
        }

        [Test]
        public void NativeDoesNotBlockFullyUnity_WhenCamerasAreDisabled()
        {
            var state = new RadialRenderingSwitch.State
            {
                CamerasTotal = 1,
                CamerasWithRadialDisabled = 1,
                Materials = new RadialSceneState { NativeRadialSlots = 2 },
            };

            Assert.IsTrue(state.IsFullyUnity);
            Assert.IsFalse(state.IsFullyRadial);
        }

        [Test]
        public void NativeWithApplied_IsFullyRadial()
        {
            var state = new RadialRenderingSwitch.State
            {
                CamerasTotal = 1,
                CamerasWithRadialEnabled = 1,
                Materials = new RadialSceneState { NativeRadialSlots = 1, AppliedSlots = 2 },
            };

            Assert.IsTrue(state.IsFullyRadial);
            Assert.IsFalse(state.IsFullyUnity);
        }

        [Test]
        public void FullyUnity_RequiresAllRadialCamerasDisabled()
        {
            var state = new RadialRenderingSwitch.State
            {
                CamerasTotal = 1,
                CamerasWithRadialEnabled = 1,
                Materials = new RadialSceneState(),
            };

            Assert.IsFalse(state.IsFullyUnity);
            state.CamerasWithRadialEnabled = 0;
            state.CamerasWithRadialDisabled = 1;
            Assert.IsTrue(state.IsFullyUnity);
        }

        [Test]
        public void FullyRadial_CameraOnlyScene_SucceedsWhenEveryCameraIsEnabled()
        {
            var state=new RadialRenderingSwitch.State
            {
                CamerasTotal=2,
                CamerasWithRadialEnabled=2,
                Materials=new RadialSceneState
                {
                    Vfx=new RadialVfxSceneState
                    {
                        Backend=RadialVfxBackendState.Native,
                    },
                },
            };

            Assert.That(state.IsFullyRadial,Is.True);
            state.CamerasTotal=0;
            state.CamerasWithRadialEnabled=0;
            Assert.That(state.IsFullyRadial,Is.False);
        }

        [Test]
        public void CameraLessMaterialScene_UsesMaterialStateForRadioSelection()
        {
            var standard=new RadialRenderingSwitch.State
            {
                Materials=new RadialSceneState
                {
                    ApplicableSlots=1,
                    Vfx=new RadialVfxSceneState { Backend=RadialVfxBackendState.Native },
                },
            };
            Assert.That(standard.IsFullyUnity,Is.True);
            Assert.That(standard.IsFullyRadial,Is.False);

            var radial=new RadialRenderingSwitch.State
            {
                Materials=new RadialSceneState
                {
                    AppliedSlots=1,
                    RevertibleSlots=1,
                    Vfx=new RadialVfxSceneState { Backend=RadialVfxBackendState.Native },
                },
            };
            Assert.That(radial.IsFullyUnity,Is.False);
            Assert.That(radial.IsFullyRadial,Is.True);
        }

        [Test]
        public void DiagnosticMaterial_BlocksBothRadioSelections()
        {
            var state=new RadialRenderingSwitch.State
            {
                Materials=new RadialSceneState
                {
                    DiagnosticSlots=1,
                    Vfx=new RadialVfxSceneState { Backend=RadialVfxBackendState.Native },
                },
            };

            Assert.That(state.IsFullyUnity,Is.False);
            Assert.That(state.IsFullyRadial,Is.False);
        }

        [Test]
        public void EmptyCameraLessScene_SelectsNeitherRadio()
        {
            var state=new RadialRenderingSwitch.State
            {
                Materials=new RadialSceneState
                {
                    Vfx=new RadialVfxSceneState { Backend=RadialVfxBackendState.Native },
                },
            };

            Assert.That(state.IsFullyUnity,Is.False);
            Assert.That(state.IsFullyRadial,Is.False);
        }

        [Test]
        public void SwitchResult_KeepsFailureReasonSeparateFromTargetAsset()
        {
            var result=new RadialRenderingSwitch.RadialRenderingSwitchResult(
                succeeded:false,
                finalState:default,
                failureStage:RadialRenderingSwitch.FailureStage.Generation,
                targetAsset:"Assets/Example.mat",
                reason:"generation failed",
                rollbackSucceeded:false);

            Assert.That(result.Outcome,Is.EqualTo(RadialRenderingSwitch.SwitchOutcome.Failed));
            Assert.That(result.TargetAsset,Is.EqualTo("Assets/Example.mat"));
            Assert.That(result.Reason,Is.EqualTo("generation failed"));
            Assert.That(result.RollbackSucceeded,Is.False);
        }

        [Test]
        public void SwitchResult_ReportsPersistentConversionDiagnosticsSeparatelyFromRollbackFailure()
        {
            var result=new RadialRenderingSwitch.RadialRenderingSwitchResult(
                succeeded:false,
                finalState:default,
                failureStage:RadialRenderingSwitch.FailureStage.Generation,
                targetAsset:"Assets/Unsupported.mat",
                reason:"conversion failed",
                rollbackSucceeded:false,
                outcome:RadialRenderingSwitch.SwitchOutcome.CompletedWithConversionErrors,
                conversionErrorCount:2,
                diagnosticsApplied:2,
                rollbackAttempted:false,
                requiresStandardRestore:true);

            Assert.That(result.Outcome,
                Is.EqualTo(RadialRenderingSwitch.SwitchOutcome.CompletedWithConversionErrors));
            Assert.That(result.Succeeded,Is.False);
            Assert.That(result.ConversionErrorCount,Is.EqualTo(2));
            Assert.That(result.DiagnosticsApplied,Is.EqualTo(2));
            Assert.That(result.RollbackAttempted,Is.False);
            Assert.That(result.RequiresStandardRestore,Is.True);
        }

        [Test]
        public void UnknownRuntimeMaterial_BlocksBothStates()
        {
            var state = new RadialRenderingSwitch.State
            {
                CamerasTotal = 1,
                CamerasWithRadialDisabled = 1,
                Materials = new RadialSceneState
                {
                    Unreliable = true,
                    UnknownRuntimeSlots = 1,
                },
            };

            Assert.IsFalse(state.IsFullyUnity);
            Assert.IsFalse(state.IsFullyRadial);
        }
    }
}
