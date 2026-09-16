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
