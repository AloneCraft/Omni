using System.Collections.Generic;
using NUnit.Framework;
using Omni.Bake;
using Omni.Editor.Manager;
using Omni.Observer;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 「対数レンダリング」を選んだときのカメラの扱い（追加・有効化・除外）を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniManagerCameraSwitchTests
    {
        private readonly List<GameObject> m_Objects = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in m_Objects)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }

            m_Objects.Clear();
        }

        private Camera CreateCamera(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            m_Objects.Add(go);
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            return camera;
        }

        [Test]
        public void AutomaticAttachmentInheritsFarOnlyOnce()
        {
            Camera camera = CreateCamera("Automatic");
            camera.farClipPlane = 10f;
            OmniCameraScanner.AddRadialCameraComponents(new[] { camera });
            var radial = camera.GetComponent<RadialCamera>();
            Assert.That(radial.EffectiveFarClip, Is.EqualTo((Omni.Logical.Scalar)Omni.Logical.ScalarField.FromString("10")));
            Assert.That(camera.farClipPlane, Is.EqualTo(10f));
            radial.farClip = Omni.Logical.ScalarField.FromString("250");
            camera.farClipPlane = 20f;
            OmniCameraScanner.AddRadialCameraComponents(new[] { camera });
            Assert.That(radial.EffectiveFarClip, Is.EqualTo((Omni.Logical.Scalar)Omni.Logical.ScalarField.FromString("250")));
        }

        [Test]
        public void ManualAndLogicalCamerasKeepUnlimitedFar()
        {
            Camera manual = CreateCamera("Manual");
            Camera logical = CreateCamera("Logical");
            Omni.Logical.Transform.AddTo(logical.gameObject);
            var existing = manual.gameObject.AddComponent<RadialCamera>();
            OmniCameraScanner.AddRadialCameraComponents(new[] { manual, logical });
            Assert.That(existing.EffectiveFarClip, Is.EqualTo(RadialCamera.DefaultFarClip));
            Assert.That(logical.GetComponent<RadialCamera>().EffectiveFarClip, Is.EqualTo(RadialCamera.DefaultFarClip));
        }

        private Camera CreateObserverSlotCamera()
        {
            var rigObject = new GameObject("RadialObserverTests Rig");
            m_Objects.Add(rigObject);
            var slotObject = new GameObject("Slot");
            slotObject.transform.SetParent(rigObject.transform, false);
            slotObject.AddComponent<RadialObserverSlot>();
            var cameraObject = new GameObject("Camera");
            cameraObject.transform.SetParent(slotObject.transform, false);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            return camera;
        }

        [Test]
        public void IsRadialSelected_RequiresEnabledRadialCamerasOnEveryTarget()
        {
            var allEnabled = new RadialRenderingSwitch.State { CamerasTotal = 2, CamerasWithRadialEnabled = 2 };
            var oneDisabled = new RadialRenderingSwitch.State
            {
                CamerasTotal = 2, CamerasWithRadialEnabled = 1, CamerasWithRadialDisabled = 1,
            };
            var oneMissing = new RadialRenderingSwitch.State
            {
                CamerasTotal = 2, CamerasWithRadialEnabled = 1, CamerasWithoutRadial = 1,
            };
            var noCameras = default(RadialRenderingSwitch.State);

            Assert.That(OmniManagerWindow.IsRadialSelected(true, in allEnabled), Is.True);
            Assert.That(OmniManagerWindow.IsRadialSelected(true, in noCameras), Is.True);
            Assert.That(OmniManagerWindow.IsRadialSelected(true, in oneDisabled), Is.False,
                "disabled RadialCamera must not look like a finished Radial switch");
            Assert.That(OmniManagerWindow.IsRadialSelected(true, in oneMissing), Is.False);
            Assert.That(OmniManagerWindow.IsRadialSelected(false, in allEnabled), Is.False);
        }

        [Test]
        public void EnumerateCameras_SkipsHiddenCamerasAndObserverSlotCameras()
        {
            Camera normal = CreateCamera("CameraSwitchTests Normal");
            Camera hidden = CreateCamera("CameraSwitchTests Hidden");
            hidden.gameObject.hideFlags = HideFlags.HideAndDontSave;
            Camera observer = CreateObserverSlotCamera();
            Camera excluded = CreateCamera("CameraSwitchTests Excluded");
            excluded.gameObject.AddComponent<RadialSwitchExcludedCamera>();

            var found = new List<Camera>(OmniCameraScanner.EnumerateCameras());

            Assert.That(found.Contains(normal), Is.True);
            Assert.That(found.Contains(hidden), Is.False);
            Assert.That(found.Contains(observer), Is.False);
            Assert.That(found.Contains(excluded), Is.False);
            Assert.That(OmniCameraScanner.IsRadialSwitchTarget(normal), Is.True);
            Assert.That(OmniCameraScanner.IsRadialSwitchTarget(observer), Is.False);
            Assert.That(OmniCameraScanner.IsRadialSwitchTarget(excluded), Is.False);
        }

        [Test]
        public void SwitchLoadedSceneCameras_AddsAndEnablesRadialCamerasButNotOnObservers()
        {
            Camera missing = CreateCamera("CameraSwitchTests Missing");
            Camera disabled = CreateCamera("CameraSwitchTests Disabled");
            RadialCamera disabledDriver = disabled.gameObject.AddComponent<RadialCamera>();
            disabledDriver.enabled = false;
            Camera alreadyEnabled = CreateCamera("CameraSwitchTests Enabled");
            alreadyEnabled.gameObject.AddComponent<RadialCamera>();
            Camera observer = CreateObserverSlotCamera();

            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                RadialRenderingSwitch.TrySwitchLoadedSceneCameras(
                    RadialRenderingSwitch.RenderingMode.Logarithmic);

            Assert.That(result.Succeeded, Is.True, result.Reason);
            Assert.That(missing.TryGetComponent(out RadialCamera added), Is.True);
            Assert.That(added.enabled, Is.True);
            Assert.That(disabledDriver.enabled, Is.True);
            Assert.That(alreadyEnabled.GetComponent<RadialCamera>().enabled, Is.True);
            Assert.That(observer.TryGetComponent(out RadialCamera _), Is.False,
                "observer cameras must never receive a RadialCamera");
        }

        [Test]
        public void SwitchLoadedSceneCameras_StandardDisablesButKeepsTheComponent()
        {
            Camera camera = CreateCamera("CameraSwitchTests Radial");
            RadialCamera driver = camera.gameObject.AddComponent<RadialCamera>();
            driver.enabled = true;

            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                RadialRenderingSwitch.TrySwitchLoadedSceneCameras(
                    RadialRenderingSwitch.RenderingMode.Standard);

            Assert.That(result.Succeeded, Is.True, result.Reason);
            Assert.That(camera.GetComponent<RadialCamera>(), Is.Not.Null);
            Assert.That(driver.enabled, Is.False);
        }

        /// <summary>
        /// 切替が足したRadialCameraはSceneへ保存しません（DontSaveInEditor）。標準へ戻すときの取り外しは、
        /// 自動付与と同じ <c>OmniRenderingModeAutoApply</c>（<c>OmniRenderingModeTests</c> が検証）が行います。
        /// テスト実行中は描画方式の記録が止められているので、ここでは取り外しまでは確かめません。
        /// 保存すると、標準へ戻しても無効なRadialCameraがgitの差分として残ります。
        /// </summary>
        [Test]
        public void SwitchLoadedSceneCameras_AddedComponentIsNotSavedToTheScene()
        {
            Camera camera = CreateCamera("CameraSwitchTests Added");

            RadialRenderingSwitch.RadialRenderingSwitchResult radial =
                RadialRenderingSwitch.TrySwitchLoadedSceneCameras(
                    RadialRenderingSwitch.RenderingMode.Logarithmic);
            Assert.That(radial.Succeeded, Is.True, radial.Reason);
            Assert.That(camera.TryGetComponent(out RadialCamera added), Is.True);
            Assert.That((added.hideFlags & HideFlags.DontSaveInEditor) != 0, Is.True,
                "a component added by the switch must not be written to the Scene file");
        }

        /// <summary>
        /// 標準へ戻すとき、RadialBakerが作った空の入れ物（Transform と Binding だけ）は取り除き、他の部品を持つものは残します。
        /// </summary>
        [Test]
        public void ClearLoadedSceneBakeReferences_RemovesOnlyAnEmptyBindingHost()
        {
            var emptyHost = new GameObject(RadialBaker.BindingHostName);
            m_Objects.Add(emptyHost);
            emptyHost.AddComponent<RadialBakeBinding>();
            var sharedHost = new GameObject("CameraSwitchTests SharedBindingHost");
            m_Objects.Add(sharedHost);
            sharedHost.AddComponent<RadialBakeBinding>();
            sharedHost.AddComponent<BoxCollider>();

            RadialRenderingSwitch.ClearLoadedSceneBakeReferences();

            Assert.That(emptyHost == null, Is.True, "an empty binding host must not stay in the Standard Scene");
            Assert.That(sharedHost != null, Is.True, "a host that has other parts must be kept");
        }
    }
}
