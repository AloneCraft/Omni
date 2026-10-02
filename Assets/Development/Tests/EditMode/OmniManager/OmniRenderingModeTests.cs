using System.IO;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Observer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 統合切替で選んだ対数モードの記録と、Camera への RadialCamera の自動付与を検証します。
    /// Sceneを保存しないまま開き直す、ほかのSceneを開く、Playする、のいずれでも対数で表示されるための仕組みです。
    /// </summary>
    public sealed class OmniRenderingModeTests
    {
        private const string TestRoot = "Assets/Radial/Tests/RenderingMode";
        private const string ScenePath = TestRoot + "/RenderingModeTest.unity";
        private const string SettingsPath = "Temp/OmniTests/RenderingMode/RenderingMode.json";
        private int m_ResumedSuspensions;

        [SetUp]
        public void SetUp()
        {
            // テスト実行中は自動付与が止められているので、ここでは一時的に戻して検証します。
            m_ResumedSuspensions = OmniRenderingModeSettings.SuspendCountForTests;
            for (int index = 0; index < m_ResumedSuspensions; index++)
            {
                OmniRenderingModeSettings.Resume();
            }

            if (File.Exists(Path.GetFullPath(SettingsPath)))
            {
                File.Delete(Path.GetFullPath(SettingsPath));
            }

            OmniRenderingModeSettings.SetPathForTests(SettingsPath);
            AssetDatabase.DeleteAsset(TestRoot);
            Directory.CreateDirectory(Path.GetFullPath(TestRoot));
            AssetDatabase.Refresh();
        }

        [TearDown]
        public void TearDown()
        {
            OmniRenderingModeSettings.SetPathForTests(null);
            for (int index = 0; index < m_ResumedSuspensions; index++)
            {
                OmniRenderingModeSettings.Suspend();
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(TestRoot);
        }

        [Test]
        public void Settings_DefaultIsUnsetAndModeRoundTrips()
        {
            Assert.That(OmniRenderingModeSettings.Mode, Is.EqualTo(OmniRenderingModeSettings.RenderingMode.Unset));
            Assert.That(OmniRenderingModeSettings.AutoApplyActive, Is.False);

            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
            OmniRenderingModeSettings.SetPathForTests(SettingsPath); // キャッシュを捨ててファイルから読み直します。

            Assert.That(OmniRenderingModeSettings.Mode, Is.EqualTo(OmniRenderingModeSettings.RenderingMode.Logarithmic));
            Assert.That(OmniRenderingModeSettings.AutoApplyActive, Is.True);
            OmniRenderingModeSettings.Suspend();
            try
            {
                Assert.That(OmniRenderingModeSettings.AutoApplyActive, Is.False);
            }
            finally
            {
                OmniRenderingModeSettings.Resume();
            }
        }

        /// <summary>
        /// 付け足しはUndoにもdirtyにもしません。開くたびに保存を求めず、未保存Sceneでテストが止まらないためです。
        /// </summary>
        [Test]
        public void EnsureRadialCameras_AddsAndEnablesWithoutDirtyingTheScene()
        {
            Scene scene = CreateSavedScene(out Camera bare, out Camera disabledRadial, out Camera observer);
            Assert.That(scene.isDirty, Is.False);

            int changed = OmniCameraScanner.EnsureRadialCameras(scene);

            Assert.That(changed, Is.EqualTo(2));
            Assert.That(bare.TryGetComponent(out RadialCamera added), Is.True);
            Assert.That(added.enabled, Is.True);
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.True);
            Assert.That(observer.TryGetComponent(out RadialCamera _), Is.False,
                "An observer camera must not become its own warp center.");
            Assert.That(scene.isDirty, Is.False);
            Assert.That(OmniCameraScanner.EnsureRadialCameras(scene), Is.Zero);
        }

        [Test]
        public void AutoApply_OnlyWhileLogarithmicAndNotSuspended()
        {
            CreateSavedScene(out Camera bare, out _, out _);

            OmniRenderingModeAutoApply.ApplyToLoadedScenes();
            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False, "Unset must not add anything.");

            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Standard);
            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False, "Standard must not add anything.");

            OmniRenderingModeSettings.Suspend();
            try
            {
                OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
                OmniRenderingModeAutoApply.ApplyToLoadedScenes();
                Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False, "Suspended must not add anything.");
            }
            finally
            {
                OmniRenderingModeSettings.Resume();
            }

            OmniRenderingModeAutoApply.ApplyToLoadedScenes();
            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.True);
        }

        /// <summary>Playの開始時（report == null）にも付け直します。</summary>
        [Test]
        public void SceneProcessor_AddsRadialCameraWhenLogarithmic()
        {
            Scene scene = CreateSavedScene(out Camera bare, out _, out _);
            var processor = new OmniRenderingModeSceneProcessor();

            processor.OnProcessScene(scene, null);
            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False);

            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
            Object.DestroyImmediate(bare.GetComponent<RadialCamera>());
            processor.OnProcessScene(scene, null);

            Assert.That(bare.TryGetComponent(out RadialCamera radial), Is.True);
            Assert.That(radial.enabled, Is.True);
        }

        /// <summary>
        /// 外部のMaterialPropertyBlock（Animatorがmaterial.*を書く等）を持つRendererは、
        /// Scene全体のBRGを止めずに、そのRendererだけ通常の経路へ残します。
        /// </summary>
        [Test]
        public void SceneBrgExclusion_ExternalPropertyBlockExcludesOnlyThatRenderer()
        {
            var plainObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var blockObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var plain = plainObject.GetComponent<MeshRenderer>();
                var withBlock = blockObject.GetComponent<MeshRenderer>();
                var block = new MaterialPropertyBlock();
                block.SetFloat("_SwitchAnimation", 1f);
                withBlock.SetPropertyBlock(block);

                Assert.That(RadialSceneBatchRendererExclusion.HasExternalPropertyBlock(plain), Is.False);
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(plain), Is.False);
                Assert.That(RadialSceneBatchRendererExclusion.HasExternalPropertyBlock(withBlock), Is.True);
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(withBlock), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(plainObject);
                Object.DestroyImmediate(blockObject);
            }
        }

        private static Scene CreateSavedScene(out Camera bare, out Camera disabledRadial, out Camera observer)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            bare = new GameObject("Bare").AddComponent<Camera>();
            disabledRadial = new GameObject("DisabledRadial").AddComponent<Camera>();
            disabledRadial.gameObject.AddComponent<RadialCamera>().enabled = false;
            var rig = new GameObject("ObserverSlot");
            rig.AddComponent<RadialObserverSlot>();
            observer = new GameObject("ObserverCamera").AddComponent<Camera>();
            observer.transform.SetParent(rig.transform);
            Assert.That(EditorSceneManager.SaveScene(scene, ScenePath), Is.True);
            return scene;
        }
    }
}
