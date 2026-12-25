using System.IO;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Observer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 統合切替で選んだ対数モードの記録と、Camera への RadialCamera の自動付与を検証します。
    /// Sceneを保存しないまま開き直す、ほかのSceneを開く、Playする、のいずれでも対数で表示されるための仕組みです。
    /// </summary>
    public sealed class OmniRenderingModeTests
    {
        private const string TestRoot = "Assets/Radial/Tests/RenderingMode";
        private static readonly string ScenePath = TestRoot + "/RenderingModeTest.unity";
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
            // 既定では、試すSceneのMaterialは対数とみなします。標準のSceneは個別のテストで差し替えます。
            OmniCameraScanner.SetSceneMaterialsRadialOverrideForTests(_ => true);
            AssetDatabase.DeleteAsset(TestRoot);
            Directory.CreateDirectory(Path.GetFullPath(TestRoot));
            AssetDatabase.Refresh();
        }

        [TearDown]
        public void TearDown()
        {
            OmniCameraScanner.SetSceneMaterialsRadialOverrideForTests(null);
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
            Scene scene = CreateSavedScene(out Camera bare, out Camera disabledRadial, out Camera observer, bareNear: 0.01f);
            Assert.That(scene.isDirty, Is.False);

            float authoredFar = bare.farClipPlane;
            int changed = OmniCameraScanner.EnsureRadialCameras(scene);

            Assert.That(changed, Is.EqualTo(2));
            Assert.That(bare.TryGetComponent(out RadialCamera added), Is.True);
            Assert.That(added.enabled, Is.True);
            Assert.That(added.EffectiveNearClip.TryToFloat(out float initialNear), Is.True);
            Assert.That(added.EffectiveFarClip.TryToFloat(out float initialFar), Is.True);
            Assert.That(initialFar, Is.EqualTo(authoredFar));
            Assert.That(initialNear, Is.EqualTo(0.01f));
            Assert.That(bare.nearClipPlane, Is.EqualTo(initialNear));
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.True);
            Assert.That(observer.TryGetComponent(out RadialCamera _), Is.False,
                "An observer camera must not become its own warp center.");
            Assert.That(scene.isDirty, Is.False);
            Assert.That(OmniCameraScanner.EnsureRadialCameras(scene), Is.Zero);

            added.nearClip = Omni.Logical.ScalarField.FromString("0.125");
            added.farClip = Omni.Logical.ScalarField.FromString("42");
            added.enabled = false;
            Assert.That(OmniCameraScanner.EnsureRadialCameras(scene), Is.EqualTo(1));
            Assert.That(added.EffectiveNearClip.TryToFloat(out float configuredNear), Is.True);
            Assert.That(configuredNear, Is.EqualTo(0.125f));
            Assert.That(added.EffectiveFarClip.TryToFloat(out float configuredFar), Is.True);
            Assert.That(configuredFar, Is.EqualTo(42f));
            Assert.That(bare.nearClipPlane, Is.EqualTo(0.01f));
        }

        [Test]
        public void AddComponent_UsesCameraNearOnlyAsTheInitialValue()
        {
            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            RadialCamera radial = camera.gameObject.AddComponent<RadialCamera>();

            Assert.That(radial.EffectiveNearClip.TryToFloat(out float initialNear), Is.True);
            Assert.That(initialNear, Is.EqualTo(0.05f));

            radial.nearClip = Omni.Logical.ScalarField.FromString("0.125");
            Assert.That(RadialCamera.GetOrAdd(camera), Is.SameAs(radial));
            Assert.That(radial.EffectiveNearClip.TryToFloat(out float configuredNear), Is.True);
            Assert.That(configuredNear, Is.EqualTo(0.125f));
            Assert.That(camera.nearClipPlane, Is.EqualTo(0.05f));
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
            Scene scene = CreateSavedScene(out Camera bare, out _, out _, bareNear: 0.01f);
            var processor = new OmniRenderingModeSceneProcessor();

            processor.OnProcessScene(scene, null);
            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False);

            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
            Object.DestroyImmediate(bare.GetComponent<RadialCamera>());
            processor.OnProcessScene(scene, null);

            Assert.That(bare.TryGetComponent(out RadialCamera radial), Is.True);
            Assert.That(radial.enabled, Is.True);
            Assert.That(radial.EffectiveNearClip.TryToFloat(out float logicalNear), Is.True);
            Assert.That(logicalNear, Is.EqualTo(bare.nearClipPlane));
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

        /// <summary>
        /// 除外の印は、GameObjectを一時的に非アクティブにしても有効のままです。外れると、非表示にした間に
        /// そのRendererがScene BRGの候補へ戻り、sidecarの無いMaterialでActivationが止まります。
        /// 印のコンポーネントを無効にしたときだけ、除外は外れます。
        /// </summary>
        [Test]
        public void SceneBrgExclusion_MarkerStaysEffectiveWhileTheObjectIsInactive()
        {
            var owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var renderer = owner.GetComponent<MeshRenderer>();
                var marker = owner.AddComponent<RadialSceneBatchRendererExclusion>();
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.True);

                owner.SetActive(false);
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.True,
                    "a deactivated object keeps its exclusion");

                owner.SetActive(true);
                marker.enabled = false;
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.False,
                    "a disabled marker does not exclude");
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// 自動で付けたRadialCameraは保存するSceneへ書きません（DontSaveInEditor）。保存済みの無効な
        /// RadialCameraを自動で有効にした分は、保存の間だけ無効へ戻し、保存後に有効へ戻します。
        /// </summary>
        [Test]
        public void AutoApply_AddedRadialCameraIsNotSavedAndEnabledStateRoundTrips()
        {
            Scene scene = CreateSavedScene(out Camera bare, out Camera disabledRadial, out _);
            string scriptGuid = RadialCameraScriptGuid(disabledRadial.GetComponent<RadialCamera>());
            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
            OmniRenderingModeAutoApply.ApplyToLoadedScenes();

            RadialCamera added = bare.GetComponent<RadialCamera>();
            Assert.That(added, Is.Not.Null);
            Assert.That((added.hideFlags & HideFlags.DontSaveInEditor) != 0, Is.True);
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.True);

            Assert.That(EditorSceneManager.SaveScene(scene, ScenePath), Is.True);

            string[] objects = File.ReadAllText(Path.GetFullPath(ScenePath)).Split(
                new[] { "--- !u!" }, System.StringSplitOptions.None);
            var radialBlocks = new System.Collections.Generic.List<string>();
            foreach (string block in objects)
            {
                if (block.Contains("guid: " + scriptGuid))
                {
                    radialBlocks.Add(block);
                }
            }

            Assert.That(radialBlocks, Has.Count.EqualTo(1),
                "Only the RadialCamera that was already in the scene may be written; the auto-added one must not.");
            StringAssert.Contains("m_Enabled: 0", radialBlocks[0],
                "A RadialCamera that was disabled in the file must stay disabled when the scene is saved.");
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.True,
                "The auto-enabled state comes back after the save.");
            Assert.That(bare.GetComponent<RadialCamera>(), Is.Not.Null);
        }

        [Test]
        public void AutoApply_WithdrawsAutoAddedCameraWhenModeLeavesLogarithmic()
        {
            CreateSavedScene(out Camera bare, out Camera disabledRadial, out _);
            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
            OmniRenderingModeAutoApply.ApplyToLoadedScenes();
            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.True);
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.True);

            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Standard);
            OmniRenderingModeAutoApply.ApplyToLoadedScenes();

            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False,
                "The auto-added component must go away when the project is no longer logarithmic.");
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.False,
                "The RadialCamera that was enabled automatically must return to its saved disabled state.");
        }

        /// <summary>
        /// 対数が記録されていても、Materialが標準のSceneへはRadialCameraを付けません。
        /// 付けると標準Materialが非表示になり、Sceneを標準では見られなくなるためです。
        /// 開く・Play・Buildのどの経路でも同じです。
        /// </summary>
        [Test]
        public void AutoApply_SkipsSceneWhoseMaterialsAreStandard()
        {
            Scene scene = CreateSavedScene(out Camera bare, out Camera disabledRadial, out _);
            OmniCameraScanner.SetSceneMaterialsRadialOverrideForTests(_ => false);
            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);

            OmniRenderingModeAutoApply.ApplyToLoadedScenes();
            new OmniRenderingModeSceneProcessor().OnProcessScene(scene, null);

            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False);
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.False,
                "A saved disabled RadialCamera must not be enabled in a standard-material scene.");
        }

        [Test]
        public void AutoApply_WithdrawsAutoAddedCameraWhenSceneMaterialsBecomeStandard()
        {
            CreateSavedScene(out Camera bare, out Camera disabledRadial, out _);
            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);
            OmniRenderingModeAutoApply.ApplyToLoadedScenes();
            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.True);

            OmniCameraScanner.SetSceneMaterialsRadialOverrideForTests(_ => false);
            OmniRenderingModeAutoApply.ApplyToLoadedScenes();

            Assert.That(bare.TryGetComponent(out RadialCamera _), Is.False);
            Assert.That(disabledRadial.GetComponent<RadialCamera>().enabled, Is.False);
        }

        [Test]
        public void IsSceneMaterialsRadial_IsFalseWithoutAnyRadialMaterial()
        {
            Scene scene = CreateSavedScene(out _, out _, out _);
            OmniCameraScanner.SetSceneMaterialsRadialOverrideForTests(null);

            Assert.That(OmniCameraScanner.IsSceneMaterialsRadial(scene), Is.False,
                "A scene with cameras only has no logarithmic material.");

            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Assert.That(cube.scene, Is.EqualTo(scene));
            Assert.That(OmniCameraScanner.IsSceneMaterialsRadial(scene), Is.False,
                "A standard material must not count as logarithmic.");
        }

        [Test]
        public void AutoApply_KeepsCameraInSceneWithOnlyPreparedVfxOutputs()
        {
            const string fixture = "Assets/Developer/Verification/Core/Generated/VFX/VFX_Quad.vfx";
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Camera camera = new GameObject("VFX Camera").AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            VisualEffect effect = new GameObject("Quad VFX").AddComponent<VisualEffect>();
            effect.visualEffectAsset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(fixture);
            Assert.That(effect.visualEffectAsset, Is.Not.Null);
            Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { fixture }, out string copyError), Is.True, copyError);
            RadialVfxBackend.CountPreparedShaders(effect.visualEffectAsset, out int outputs, out int prepared);
            Assert.That(outputs, Is.GreaterThan(0));
            Assert.That(prepared, Is.EqualTo(outputs));
            Assert.That(EditorSceneManager.SaveScene(scene, ScenePath), Is.True);

            Scene other = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject otherObject = new GameObject("Camera without VFX");
            SceneManager.MoveGameObjectToScene(otherObject, other);
            Camera otherCamera = otherObject.AddComponent<Camera>();
            OmniCameraScanner.SetSceneMaterialsRadialOverrideForTests(null);

            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Logarithmic);

            Assert.That(camera.TryGetComponent(out RadialCamera driver), Is.True);
            Assert.That(driver.enabled, Is.True);
            Assert.That(driver.EffectiveNearClip.TryToFloat(out float near), Is.True);
            Assert.That(near, Is.EqualTo(camera.nearClipPlane));
            Assert.That(otherCamera.TryGetComponent(out RadialCamera _), Is.False);

            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            camera = System.Array.Find(scene.GetRootGameObjects(), root => root.name == "VFX Camera").GetComponent<Camera>();
            Assert.That(camera.TryGetComponent(out driver), Is.True);
            Assert.That(driver.enabled, Is.True);

            OmniRenderingModeSettings.SetMode(OmniRenderingModeSettings.RenderingMode.Standard);
            Assert.That(camera.TryGetComponent(out RadialCamera _), Is.False);
        }

        private static string RadialCameraScriptGuid(RadialCamera radial)
        {
            return AssetDatabase.AssetPathToGUID(
                AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(radial)));
        }

        private static Scene CreateSavedScene(out Camera bare, out Camera disabledRadial, out Camera observer,
            float bareNear = 0.3f)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            bare = new GameObject("Bare").AddComponent<Camera>();
            bare.nearClipPlane = bareNear;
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
