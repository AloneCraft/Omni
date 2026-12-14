using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Camera の無い Scene の切替（Boat Attack の受入で見つかった不具合の回帰）。
    /// 対数→対数の再適用は何も変えずに成功し（冪等）、切替対象が 1 つも無い Scene を標準へ戻す処理は失敗しない。
    /// 対数への切替が、対象ゼロの Scene で失敗する（Camera は自動作成しない）ことは維持する。
    /// </summary>
    public sealed class RadialRenderingSwitchCameraLessSceneTests
    {
        private const string TestRoot = "Assets/Radial/Tests/CameraLessSwitch";

        private SceneSetup[] m_PreviousSceneSetup;
        private OmniMaterialShaderMappingStore m_Store;
        private string m_ModeSettingsPath;
        private Shader m_Source;
        private Shader m_Target;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            m_PreviousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 描画方式の記録（ProjectSettings/Omni/RenderingMode.json）は、テストの間だけ一時ファイルへ向ける。
            m_ModeSettingsPath = Path.Combine(Path.GetTempPath(), "omni-cameraless-" + System.Guid.NewGuid().ToString("N") + ".json");
            OmniRenderingModeSettings.SetPathForTests(m_ModeSettingsPath);

            if (AssetDatabase.IsValidFolder(TestRoot)) AssetDatabase.DeleteAsset(TestRoot);
            Directory.CreateDirectory(Path.GetFullPath(TestRoot));
            AssetDatabase.Refresh();

            m_Source = Shader.Find("Universal Render Pipeline/Lit");
            m_Target = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(m_Source, Is.Not.Null);
            Assert.That(m_Target, Is.Not.Null);
            OmniShaderCatalogResolver.SetPairForTests(m_Source, m_Target);
            m_Store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            OmniMaterialShaderSwitchService.SetStoreForTests(m_Store);
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
        }

        [TearDown]
        public void TearDown()
        {
            OmniShaderCatalogResolver.ResetForTests();
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
            OmniMaterialShaderSwitchService.SetStoreForTests(null);
            if (m_Store != null) Object.DestroyImmediate(m_Store);
            m_Store = null;
            OmniRenderingModeSettings.SetPathForTests(null);
            if (!string.IsNullOrEmpty(m_ModeSettingsPath) && File.Exists(m_ModeSettingsPath)) File.Delete(m_ModeSettingsPath);

            if (m_PreviousSceneSetup != null && m_PreviousSceneSetup.Length > 0 &&
                System.Array.Exists(m_PreviousSceneSetup, setup => !string.IsNullOrEmpty(setup.path)))
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
            }
            else
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            AssetDatabase.DeleteAsset(TestRoot);
            AssetDatabase.Refresh();
        }

        private static string Describe(RadialRenderingSwitch.RadialRenderingSwitchResult result)
        {
            return "succeeded=" + result.Succeeded + " failedAt=" + result.FailedAt + " reason=" + result.Reason +
                " cameras=" + result.FinalState.CamerasTotal + " applied=" + result.FinalState.Materials.AppliedSlots +
                " applicable=" + result.FinalState.Materials.ApplicableSlots + " standard=" + result.FinalState.Materials.StandardSlots;
        }

        private Material CreateCube(string name, out GameObject cube)
        {
            string path = TestRoot + "/" + name + ".mat";
            var material = new Material(m_Source) { name = name };
            AssetDatabase.CreateAsset(material, path);
            AssetDatabase.SaveAssets();
            cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.GetComponent<Renderer>().sharedMaterial = material;
            return material;
        }

        /// <summary>切替対象が 1 つも無い Scene を標準へ戻しても失敗しない（戻すものが無い＝すでに標準）。</summary>
        [Test]
        public void EmptyCameraLessScene_SwitchToStandard_Succeeds()
        {
            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);

            Assert.That(result.Succeeded, Is.True, result.Reason);
            // ラジオの選択（IsFullyUnity）は、空の Scene でどちらも選ばない仕様のまま。
            Assert.That(result.FinalState.IsFullyUnity, Is.False);
            Assert.That(result.FinalState.HasNoSwitchTargets, Is.True);
        }

        /// <summary>
        /// 意図した失敗は維持する: 対象が無い Scene を対数へは切り替えない（Camera は自動作成しない）。
        /// シーンに切替対象が無いことを、適用を始める前に判定します。
        /// </summary>
        [Test]
        public void EmptyCameraLessScene_SwitchToLogarithmic_StillFails_AndChangesNothing()
        {
            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);

            Assert.That(result.Succeeded, Is.False, Describe(result));
            Assert.That(result.FailedAt, Is.EqualTo(RadialRenderingSwitch.FailureStage.PreValidation), Describe(result));
            Assert.That(Object.FindObjectsByType<Camera>(FindObjectsInactive.Include), Is.Empty);
            Assert.That(m_Store.Entries, Is.Empty);
        }

        [Test]
        public void CameraLessScene_WithOnlyPipelineMaterial_LeavesSharedMaterialUntouched()
        {
            const string path = TestRoot + "/PipelineOverride.mat";
            var material = new Material(m_Source);
            AssetDatabase.CreateAsset(material, path);
            AssetDatabase.SaveAssets();
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            var feature = ScriptableObject.CreateInstance<RenderObjects>();
            feature.settings.overrideMode = RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material;
            feature.settings.overrideMaterial = material;
            feature.SetActive(true);
            renderer.rendererFeatures.Add(feature);
            UniversalRenderPipelineAsset pipeline = UniversalRenderPipelineAsset.Create(renderer);
            OmniMaterialShaderSwitchService.SetLoadedScenePipelineForTests(pipeline);

            try
            {
                Assert.That(OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials(), Does.Contain(material));
                RadialRenderingSwitch.RadialRenderingSwitchResult result =
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);

                Assert.That(result.Succeeded, Is.False, Describe(result));
                Assert.That(result.FailedAt, Is.EqualTo(RadialRenderingSwitch.FailureStage.PreValidation), Describe(result));
                Assert.That(result.RollbackAttempted, Is.False);
                Assert.That(material.shader, Is.SameAs(m_Source));
                Assert.That(m_Store.Entries, Is.Empty);
                Assert.That(Object.FindObjectsByType<Camera>(FindObjectsInactive.Include), Is.Empty);
            }
            finally
            {
                OmniMaterialShaderSwitchService.SetLoadedScenePipelineForTests(null);
                Object.DestroyImmediate(pipeline);
                Object.DestroyImmediate(renderer);
                Object.DestroyImmediate(feature);
            }
        }

        /// <summary>
        /// Camera の無い Scene でも、対数→対数の再適用は何も変えずに成功する。
        /// 以前は、1 回目の適用で台帳に通常の Entry ができると、2 回目は切替対象が 0 と数えられ PreValidation で失敗した。
        /// 標準へ戻す段階は、疑似ペア（Lit→Unlit）の Material を元に解決できない（実際の生成物と違う）ので、ここでは見ない。
        /// </summary>
        [Test]
        public void CameraLessScene_SwitchToLogarithmicTwice_IsIdempotent()
        {
            Material material = CreateCube("Twice", out GameObject cube);
            try
            {
                RadialRenderingSwitch.RadialRenderingSwitchResult first =
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                Assert.That(first.Succeeded, Is.True, Describe(first));
                Assert.That(material.shader, Is.SameAs(m_Target));
                Assert.That(m_Store.Entries, Has.Count.EqualTo(1));

                RadialRenderingSwitch.RadialRenderingSwitchResult second =
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                Assert.That(second.Succeeded, Is.True, Describe(second));
                Assert.That(material.shader, Is.SameAs(m_Target), "nothing changes on re-apply");
                Assert.That(m_Store.Entries, Has.Count.EqualTo(1));
                Assert.That(second.FinalState.IsFullyRadial, Is.True, Describe(second));
            }
            finally
            {
                OmniMaterialShaderSwitchService.RevertAll(false);
                Object.DestroyImmediate(cube);
            }
        }
    }
}
