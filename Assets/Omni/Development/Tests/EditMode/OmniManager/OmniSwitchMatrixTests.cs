using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Mode = Omni.Editor.Manager.RadialRenderingSwitch.RenderingMode;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 切替の組み合わせ表: 範囲（ロード済み Scene／プロジェクト全体）×方向（標準／対数）×RadialCamera の自動付与（記録の入切）。
    /// 各セルで、同じ期待を表の 1 行として確かめます（Material の Shader、RadialCamera の有無と有効、描画方式の記録、台帳の記録数、
    /// 資産ファイルが生成物を参照しないこと）。標準へ戻した後の資産ファイルは、もう一度往復しても変わらないこと（冪等）も確かめます。
    /// 一時の Material、Scene、URP、台帳を使い、切替で追加するカメラと既存のカメラを比べます。
    /// </summary>
    [TestFixture]
    public sealed class OmniSwitchMatrixTests
    {
        private const string TestRoot = "Assets/Omni/Development/Tests/Temp/SwitchMatrix";

        private SceneSetup[] m_PreviousSceneSetup;
        private OmniMaterialShaderMappingStore m_Store;
        private string m_ModeSettingsPath;
        private int m_ResumedSuspensions;
        private Shader m_Source;
        private Shader m_Target;
        private Material m_Material;
        private GameObject m_Cube;
        private Camera m_Camera;
        private Camera m_CameraWithExistingRadial;
        private RadialCamera m_ExistingRadial;
        private UniversalRenderPipelineAsset m_TestPipeline;
        private UniversalRendererData m_TestRenderer;

        public enum Scope { LoadedScene, Project }

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            m_PreviousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Scene切替のMaterial収集には、Renderer Featureの無い試験用URPを渡します。
            m_TestRenderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            m_TestPipeline = UniversalRenderPipelineAsset.Create(m_TestRenderer);
            OmniMaterialShaderSwitchService.SetLoadedScenePipelineForTests(m_TestPipeline);

            m_ModeSettingsPath = Path.Combine(Path.GetTempPath(), "omni-matrix-" + System.Guid.NewGuid().ToString("N") + ".json");
            OmniRenderingModeSettings.SetPathForTests(m_ModeSettingsPath);

            // Test Runnerは通常の試験で自動付与を止めます。この行列では一時Sceneと設定の範囲で検証します。
            m_ResumedSuspensions = OmniRenderingModeSettings.SuspendCountForTests;
            for (int i = 0; i < m_ResumedSuspensions; i++)
            {
                OmniRenderingModeSettings.Resume();
            }

            if (AssetDatabase.IsValidFolder(TestRoot)) AssetDatabase.DeleteAsset(TestRoot);
            Directory.CreateDirectory(Path.GetFullPath(TestRoot));
            AssetDatabase.Refresh();

            m_Source = Shader.Find("Universal Render Pipeline/Lit");
            m_Target = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(m_Source != null, Is.True);
            Assert.That(m_Target != null, Is.True);
            OmniShaderCatalogResolver.SetPairForTests(m_Source, m_Target);
            m_Store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            OmniMaterialShaderSwitchService.SetStoreForTests(m_Store);
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(true);

            m_Material = new Material(m_Source) { name = "Matrix" };
            AssetDatabase.CreateAsset(m_Material, TestRoot + "/Matrix.mat");
            AssetDatabase.SaveAssets();
            m_Cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_Cube.GetComponent<Renderer>().sharedMaterial = m_Material;
            var cameraObject = new GameObject("MatrixCamera");
            m_Camera = cameraObject.AddComponent<Camera>();
            var existingCameraObject = new GameObject("MatrixCameraWithExistingRadial");
            m_CameraWithExistingRadial = existingCameraObject.AddComponent<Camera>();
            m_ExistingRadial = existingCameraObject.AddComponent<RadialCamera>();
            m_ExistingRadial.enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            OmniMaterialScanner.SetScanRootsForTests(null);
            OmniShaderCatalogResolver.ResetForTests();
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
            OmniMaterialShaderSwitchService.SetStoreForTests(null);
            if (m_Store != null) Object.DestroyImmediate(m_Store);
            m_Store = null;
            OmniMaterialShaderSwitchService.SetLoadedScenePipelineForTests(null);
            if (m_TestPipeline != null) Object.DestroyImmediate(m_TestPipeline);
            if (m_TestRenderer != null) Object.DestroyImmediate(m_TestRenderer);
            for (int i = 0; i < m_ResumedSuspensions; i++)
            {
                OmniRenderingModeSettings.Suspend();
            }
            m_ResumedSuspensions = 0;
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

        private RadialRenderingSwitch.RadialRenderingSwitchResult Switch(Scope scope, Mode mode)
        {
            if (scope == Scope.LoadedScene)
            {
                // 行列の一時Sceneから、共有のUntitledベイク資産を更新しない経路を使います。
                return RadialRenderingSwitch.TrySwitchWithoutGrass(mode, bakeAfterSwitch: false);
            }

            RadialRenderingSwitch.RadialRenderingSwitchResult project =
                RadialRenderingSwitch.TrySwitchProjectMaterials(mode, new[] { m_Material });
            Assert.That(project.Succeeded, Is.True, "project materials: " + project.Reason);
            return RadialRenderingSwitch.TrySwitchLoadedSceneCameras(mode);
        }

        private string MaterialFileText()
        {
            return File.ReadAllText(Path.GetFullPath(TestRoot + "/Matrix.mat"));
        }

        private static IEnumerable<object[]> Cells()
        {
            foreach (Scope scope in new[] { Scope.LoadedScene, Scope.Project })
                foreach (bool autoAttach in new[] { true, false })
                    yield return new object[] { scope, autoAttach };
        }

        /// <summary>
        /// 標準 → 対数 → 標準 → 対数 → 標準。各段で期待表（下の Assert）が成り立ち、2 回目の標準の資産ファイルは 1 回目と同じ。
        /// </summary>
        [TestCaseSource(nameof(Cells))]
        public void RoundTrip_FollowsTheExpectationTable(Scope scope, bool autoAttachBefore)
        {
            // プロジェクト範囲は切替のあとで Material を元から再走査して「完全な対数」を確かめるので、疑似ペアでは通らない。
            // 実際の変換（URP Lit → Assets/Radial/Packages の生成物）を使う。
            if (scope == Scope.Project)
            {
                OmniShaderCatalogResolver.ResetForTests();
                OmniMaterialScanner.SetScanRootsForTests(new[] { TestRoot });
            }

            // 自動付与の記録を、切替の前に入れる／切る（描画方式の記録: 対数 = 自動付与あり）。
            OmniRenderingModeSettings.SetMode(autoAttachBefore
                ? OmniRenderingModeSettings.RenderingMode.Logarithmic
                : OmniRenderingModeSettings.RenderingMode.Standard);
            Assert.That(OmniRenderingModeSettings.AutoApplyActive, Is.EqualTo(autoAttachBefore));

            HashSet<Material> gathered = OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials();
            Assert.That(gathered, Is.EquivalentTo(new[] { m_Material }), "the fixture owns every switchable Material");
            Assert.That(m_Material.shader == m_Source, Is.True);
            Assert.That(m_Camera.TryGetComponent(out RadialCamera _), Is.False);
            Assert.That(m_ExistingRadial.enabled, Is.False);

            string firstStandardAfterRoundTrip = null;
            int orphanProjectScans = RadialOrphanGeneratedAssetSweeper.ProjectScanCount;
            for (int round = 0; round < 2; round++)
            {
                RadialRenderingSwitch.RadialRenderingSwitchResult toRadial = Switch(scope, Mode.Logarithmic);
                Assert.That(toRadial.Succeeded, Is.True, Describe(scope, round, "to Radial", toRadial));

                // 対数: Material は対数版、RadialCamera は付いて有効、描画方式の記録は対数（自動付与あり）。
                Assert.That(IsRadial(m_Material.shader), Is.True, Describe(scope, round, "material is Radial", toRadial));
                Assert.That(m_Camera.TryGetComponent(out RadialCamera radial), Is.True,
                    Describe(scope, round, "RadialCamera was added", toRadial));
                Assert.That(radial.enabled, Is.True, Describe(scope, round, "RadialCamera is enabled", toRadial));
                Assert.That((radial.hideFlags & HideFlags.DontSaveInEditor) != 0, Is.True,
                    Describe(scope, round, "the added RadialCamera is temporary", toRadial));
                Assert.That(m_CameraWithExistingRadial.GetComponent<RadialCamera>() == m_ExistingRadial, Is.True);
                Assert.That(m_ExistingRadial.enabled, Is.True, Describe(scope, round, "the existing RadialCamera is enabled", toRadial));
                Assert.That(OmniRenderingModeSettings.Mode, Is.EqualTo(OmniRenderingModeSettings.RenderingMode.Logarithmic),
                    Describe(scope, round, "a completed Radial switch records the mode", toRadial));
                Assert.That(m_Store.Entries, Has.Count.EqualTo(1), Describe(scope, round, "ledger has the record", toRadial));
                Assert.That(m_Store.Find(m_Material) != null, Is.True, Describe(scope, round, "ledger records the fixture Material", toRadial));

                RadialRenderingSwitch.RadialRenderingSwitchResult toStandard = Switch(scope, Mode.Standard);
                Assert.That(toStandard.Succeeded, Is.True, Describe(scope, round, "to Standard", toStandard));
                Assert.That(RadialOrphanGeneratedAssetSweeper.ProjectScanCount, Is.EqualTo(orphanProjectScans),
                    Describe(scope, round, "rendering switch leaves orphan discovery to maintenance", toStandard));

                // 標準へ戻すと、一時追加分は外し、既存のRadialCameraは同じComponentを無効にします。
                Assert.That(m_Material.shader == m_Source, Is.True, Describe(scope, round, "material is Standard", toStandard));
                Assert.That(m_Store.Entries, Is.Empty, Describe(scope, round, "ledger is cleared", toStandard));
                Assert.That(m_Camera.TryGetComponent(out RadialCamera _), Is.False,
                    Describe(scope, round, "the temporary RadialCamera was withdrawn", toStandard));
                Assert.That(m_CameraWithExistingRadial.GetComponent<RadialCamera>() == m_ExistingRadial, Is.True);
                Assert.That(m_ExistingRadial.enabled, Is.False,
                    Describe(scope, round, "the existing RadialCamera is disabled", toStandard));
                string text = MaterialFileText();
                StringAssert.DoesNotContain("Assets/Radial", text);

                if (round == 0)
                {
                    firstStandardAfterRoundTrip = text;
                }
                else
                {
                    Assert.That(text, Is.EqualTo(firstStandardAfterRoundTrip),
                        Describe(scope, round, "a second round trip leaves the asset file unchanged (idempotent)", toStandard));
                }
            }

        }

        private bool IsRadial(Shader shader)
        {
            return shader == m_Target ||
                AssetDatabase.GetAssetPath(shader).StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", System.StringComparison.Ordinal);
        }

        private static string Describe(Scope scope, int round, string what, RadialRenderingSwitch.RadialRenderingSwitchResult result)
        {
            return "[" + scope + " round " + round + "] " + what + ": succeeded=" + result.Succeeded +
                " failedAt=" + result.FailedAt + " reason=" + result.Reason +
                " cameras=" + result.FinalState.CamerasWithRadialEnabled + "/" + result.FinalState.CamerasTotal +
                " applied=" + result.FinalState.Materials.AppliedSlots + "/" + result.FinalState.Materials.ApplicableSlots;
        }
    }
}
