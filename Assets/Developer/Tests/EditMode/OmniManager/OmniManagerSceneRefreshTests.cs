using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Managerを開いたままScene構成を変更したときの、安定待機とMaterial一覧更新の回帰です。
    /// </summary>
    public sealed class OmniManagerSceneRefreshTests
    {
        private const string BakedLitScene =
            "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/01_BakedLit.unity";
        private const string TerrainBasemapScene =
            "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/16_TerrainLitBasemapGen.unity";
        private const string LitScene =
            "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/03_Lit.unity";
        private const string UnsupportedScene =
            OmniStandardUrpShaderVerificationBuilder.UnsupportedModuleScenePath;
        private const string OasisScene="Assets/Scenes/Oasis/OasisScene.unity";
        private const string LegacyDiffuseMaterial=
            "Assets/Developer/Verification/Core/Fixtures/Shaders/Materials/Unsupported/LegacyDiffuse.mat";

        private SceneSetup[] m_PreviousSceneSetup;
        private OmniManagerWindow m_Window;

        [SetUp]
        public void SetUp()
        {
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(BakedLitScene));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(TerrainBasemapScene));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(UnsupportedScene));
            m_PreviousSceneSetup=EditorSceneManager.GetSceneManagerSetup();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            OmniGuidManifest.SetPersistenceFailureForTests(null);
            OmniGuidManifest.SetManifestPathsForTests(null,null);
            if(m_Window!=null)
            {
                Object.DestroyImmediate(m_Window);
                m_Window=null;
            }

            if(m_PreviousSceneSetup!=null&&m_PreviousSceneSetup.Any(setup=>
                    !string.IsNullOrEmpty(setup.path)))
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
            }
            else
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            }
            yield return null;
        }

        [Test]
        public void Scheduler_RequiresTwoStableEligibleEditorUpdates()
        {
            var state=new OmniManagerSceneRefreshState();
            int generation=state.Request();

            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-a",true,out int readyGeneration),Is.True);
            Assert.That(readyGeneration,Is.EqualTo(generation));
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);
            Assert.That(state.Finish(readyGeneration,true),Is.True);
            Assert.That(state.CompletedRefreshCount,Is.EqualTo(1));
        }

        [Test]
        public void Scheduler_NewRequestAndFingerprintChangeRestartStability()
        {
            var state=new OmniManagerSceneRefreshState();
            state.Request();
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);

            int newestGeneration=state.Request();
            Assert.That(state.TryTakeReady("scene-b",true,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-c",true,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-c",true,out int readyGeneration),Is.True);
            Assert.That(readyGeneration,Is.EqualTo(newestGeneration));
        }

        [Test]
        public void Scheduler_BlockedUpdatesAndCancelDoNotExecutePendingRequest()
        {
            var state=new OmniManagerSceneRefreshState();
            state.Request();

            Assert.That(state.TryTakeReady(string.Empty,false,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False,
                "コンパイル等で延期した更新は安定回数へ含めない");
            state.Cancel();
            Assert.That(state.IsPending,Is.False);
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);
        }

        [UnityTest]
        public IEnumerator OasisVfxRuntimeMaterials_AreOwnedByVfxBackendNotMaterialSwitch()
        {
            EditorSceneManager.OpenScene(OasisScene,OpenSceneMode.Single);
            RadialSceneState sceneState=default;
            for(int attempt=0;attempt<20;attempt++)
            {
                sceneState=RadialSceneMaterialState.Scan();
                if(sceneState.ManagedVfxRuntimeSlots>0)
                    break;
                yield return null;
            }
            Assert.That(sceneState.ManagedVfxRuntimeSlots,Is.GreaterThan(0),
                "OasisのVFX実行時Materialを観測できませんでした。");

            var runtimeVfxMaterials=new HashSet<Material>();
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers())
            {
                foreach(Material material in renderer.sharedMaterials)
                {
                    if(RadialVfxBackend.IsManagedRuntimeMaterial(renderer,material))
                        runtimeVfxMaterials.Add(material);
                }
            }
            Assert.That(runtimeVfxMaterials.Count,Is.GreaterThan(0));
            var entries=OmniMaterialScanner.ScanUsedInActiveScene();
            Assert.That(entries.Any(entry=>entry.SourceMaterial!=null&&
                runtimeVfxMaterials.Contains(entry.SourceMaterial)),Is.False,
                "VFX実行時MaterialをScene Material一覧へ混ぜてはいけません。");

            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.AnalyzeLoadedScenes();
            Assert.That(plan.HardIssues.Any(issue=>issue.StartsWith(
                "Material is not a persistent asset: Hidden/VFX")),Is.False,
                "VFX実行時MaterialはVFX backend側で検証します。");
        }

        [Test]
        public void TerrainBasemapModule_HasThreeSupportedMaterialsAndRoundTrips()
        {
            // 比較Sceneは全体切替から守られるので、Terrainの閉包の変換を見る間だけ保護を止めます。
            using var suspension=OmniComparisonAssets.SuspendForTests();
            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);
            RadialRenderingSwitch.RadialRenderingSwitchResult reset=
                RadialRenderingSwitch.TrySwitch(
                    RadialRenderingSwitch.RenderingMode.Standard);
            Assert.That(reset.Succeeded,Is.True,reset.Reason);
            // Moduleは共通操作の主Cameraを持ちます。標準へ戻した後は、そのRadialCameraが無効です。
            Assert.That(Object.FindObjectsByType<Camera>(FindObjectsInactive.Include).All(camera=>
                camera.GetComponent<RadialCamera>()==null||!camera.GetComponent<RadialCamera>().enabled),Is.True);
            // 元のMaterialと閉包ownerのMaterial、影を受ける床の3枚です（Radialの列も元のMaterialを保存し、
            // 比較スコープが撮影の間だけ差し替えます。名札は共通操作のUIで出し、材質を持たない）。
            var initial=OmniMaterialScanner.ScanUsedInActiveScene();
            Assert.That(initial,Has.Count.EqualTo(3));
            Assert.That(initial.Any(entry=>entry.ShaderName=="GUI/Text Shader"),Is.False);
            Assert.That(initial.Any(entry=>
                entry.RadialState==RadialVersionState.Unsupported||
                entry.RadialState==RadialVersionState.MissingReference),Is.False);

            MaterialEntry closureSource=initial.Single(entry=>
                entry.SourceMaterial.name.EndsWith("_ClosureSource"));
            MaterialEntry source=initial.Single(entry=>
                entry.SourceMaterial.name.EndsWith("_Source"));
            RadialTestShaders.Load("Shaders/Terrain/TerrainLit.shader");
            Assert.That(OmniShaderCatalogResolver.TryResolve(
                closureSource.SourceMaterial.shader,out Shader closureTarget,out _),Is.True);
            Assert.That(closureTarget,Is.Not.SameAs(closureSource.SourceMaterial.shader));
            Assert.That(OmniShaderCatalogResolver.TryResolve(
                source.SourceMaterial.shader,out Shader basemapTarget,out _),Is.True);
            Assert.That(basemapTarget,Is.Not.SameAs(source.SourceMaterial.shader));

            RadialRenderingSwitch.RadialRenderingSwitchResult radial=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
            Assert.That(radial.Succeeded,Is.True,radial.Reason);
            Assert.That(radial.FinalState.IsFullyRadial,Is.True);
            Assert.That(radial.FinalState.Materials.DiagnosticSlots,Is.Zero);
            Assert.That(OmniMaterialScanner.ScanUsedInActiveScene().All(entry=>
                entry.ShaderUsage==MaterialShaderUsageKind.UrpRadial||
                entry.ShaderUsage==MaterialShaderUsageKind.CustomRadial),Is.True);

            RadialRenderingSwitch.RadialRenderingSwitchResult standard=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
            Assert.That(standard.Succeeded,Is.True,standard.Reason);
            Assert.That(standard.FinalState.IsFullyUnity,Is.True);
            Assert.That(standard.FinalState.Materials.DiagnosticSlots,Is.Zero);
        }

        [Test]
        public void TerrainBasemapModule_ManifestIoFailureStillRestoresStandardState()
        {
            const string canonicalPath =
                "Temp/OmniTests/GuidManifestSwitch/ProjectSettings/Omni/Generated.manifest.json";
            const string legacyPath =
                "Temp/OmniTests/GuidManifestSwitch/Assets/Radial/Generated.manifest.json";
            string canonicalFullPath=Path.GetFullPath(canonicalPath);
            if(File.Exists(canonicalFullPath))
            {
                File.Delete(canonicalFullPath);
            }

            // 切替は元Materialをその場で差し替えるため、切替自体はGUID manifestを書き換えません。
            // 保存できない保留中の変更がある状態を、この試験用のlegacy manifestの移行で用意します
            // （以前はプロジェクトの Assets/Radial/Generated.manifest.json が偶然あることに頼っていました。
            // そのフォルダは追跡されず、無ければ保留中の変更が生じず試験が成立しません）。
            string legacyFullPath=Path.GetFullPath(legacyPath);
            Directory.CreateDirectory(Path.GetDirectoryName(legacyFullPath));
            File.WriteAllText(legacyFullPath,
                "{\n  \"version\": 2,\n  \"entries\": [\n    {\n" +
                "      \"path\": \"Assets/Radial/User/Test/Generated.shader\",\n" +
                "      \"guid\": \"0123456789abcdef0123456789abcdef\",\n" +
                "      \"sourceGuid\": \"fedcba9876543210fedcba9876543210\",\n" +
                "      \"sourceLocalId\": 123456,\n" +
                "      \"sourceName\": \"Source Asset\"\n    }\n  ]\n}");

            using var suspension=OmniComparisonAssets.SuspendForTests();
            OmniGuidManifest.SetManifestPathsForTests(canonicalPath,legacyPath);
            OmniGuidManifest.SetPersistenceFailureForTests(_=>
                new IOException("Win32 IO returned 1224."));
            Assert.That(OmniGuidManifest.HasPendingChanges,Is.True,
                "legacy manifestの移行で保留中の変更が生じていること");
            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);

            RadialRenderingSwitch.RadialRenderingSwitchResult radial=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
            Assert.That(radial.Succeeded,Is.True,radial.Reason);
            Assert.That(radial.FinalState.IsFullyRadial,Is.True);
            Assert.That(radial.ManifestPersistenceDeferred,Is.True);

            RadialRenderingSwitch.RadialRenderingSwitchResult standard=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);

            Assert.That(standard.Succeeded,Is.True,standard.Reason);
            Assert.That(standard.FinalState.IsFullyUnity,Is.True);
            Assert.That(standard.FinalState.Materials.DiagnosticSlots,Is.Zero);
            Assert.That(standard.ManifestPersistenceDeferred,Is.True);
            Assert.That(standard.ManifestPersistenceReason,Does.Contain("1224"));
            Assert.That(File.Exists(canonicalFullPath),Is.False);
        }

        // 「変換できない Material」の見本は、組み込みの Legacy Shader のまま保つ必要があります。
        // URP の Shader（SimpleLit など）へ書き換わると変換できてしまい、診断の件数が合わなくなります（UB-058）。
        private static void AssertUnsupportedFixtureStillLegacy()
        {
            Material legacy=AssetDatabase.LoadAssetAtPath<Material>(LegacyDiffuseMaterial);
            Assert.That(legacy,Is.Not.Null,LegacyDiffuseMaterial);
            Assert.That(legacy.shader.name,Is.EqualTo("Legacy Shaders/Diffuse"),
                LegacyDiffuseMaterial+" must keep the built-in Legacy Shader; a converted Shader makes the Unsupported scene convertible.");
        }

        [Test]
        public void UnsupportedModule_ShowsThreeDiagnosticsWithoutRollbackAndStandardRestores()
        {
            EditorSceneManager.OpenScene(UnsupportedScene,OpenSceneMode.Single);
            AssertUnsupportedFixtureStillLegacy();
            RadialRenderingSwitch.TrySwitch(
                RadialRenderingSwitch.RenderingMode.Standard);
            LogAssert.Expect(LogType.Error,new Regex(
                @"\[OmniShaderGen\].*UnsupportedUrpForward\.shader.*UniversalForward"));
            LogAssert.Expect(LogType.Error,
                "[RadialSwitch] "+RadialRenderingSwitch.DescribeConversionErrors(3,3));
            RadialRenderingSwitch.RadialRenderingSwitchResult first=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
            Assert.That(first.Succeeded,Is.False);
            Assert.That(first.Outcome,
                Is.EqualTo(RadialRenderingSwitch.SwitchOutcome.CompletedWithConversionErrors));
            Assert.That(first.Reason,Does.Contain("UnsupportedUrpForward"),
                "部分診断の対象と理由をManagerへ渡す必要があります。");
            Assert.That(first.ConversionErrorCount,Is.EqualTo(3));
            Assert.That(first.DiagnosticsApplied,Is.EqualTo(3));
            Assert.That(first.RollbackAttempted,Is.False);
            Assert.That(first.RequiresStandardRestore,Is.True);
            Assert.That(first.FinalState.Materials.DiagnosticSlots,Is.EqualTo(3));
            var diagnosticEntries=OmniMaterialScanner.ScanUsedInActiveScene()
                .Where(entry=>entry.ShaderUsage==MaterialShaderUsageKind.DiagnosticRadial)
                .ToArray();
            Assert.That(diagnosticEntries,Has.Length.EqualTo(3));
            Assert.That(diagnosticEntries.All(entry=>
                entry.ProblemDetail.Contains("変換エラー・診断表示中")&&
                entry.RestoreDetail.Contains("標準レンダリング")),Is.True);

            LogAssert.Expect(LogType.Error,
                "[RadialSwitch] "+RadialRenderingSwitch.DescribeConversionErrors(3,3));
            RadialRenderingSwitch.RadialRenderingSwitchResult repeated=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
            Assert.That(repeated.Outcome,
                Is.EqualTo(RadialRenderingSwitch.SwitchOutcome.CompletedWithConversionErrors));
            Assert.That(repeated.FinalState.Materials.DiagnosticSlots,Is.EqualTo(3));
            Assert.That(OmniMaterialScanner.ScanUsedInActiveScene().Count(entry=>
                entry.ShaderUsage==MaterialShaderUsageKind.DiagnosticRadial),Is.EqualTo(3));

            RadialRenderingSwitch.RadialRenderingSwitchResult restored=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
            Assert.That(restored.Succeeded,Is.True,restored.Reason);
            Assert.That(restored.FinalState.Materials.DiagnosticSlots,Is.Zero);
            Assert.That(OmniMaterialScanner.ScanUsedInActiveScene().Any(entry=>
                entry.ShaderUsage==MaterialShaderUsageKind.DiagnosticRadial),Is.False);
        }

        [Test]
        public void UnsupportedMaterialSharedByRenderers_CountsMaterialsAndSlotsSeparately()
        {
            // 取り込み試験（URPDemo の TerminalScene）で、変換できない Material 1 件を Renderer 3 つが使い、
            // 「変換エラー・診断表示中: 3件」と出た（Material の数とスロットの数の大きい方を「件」と出していた）。
            // 件数は Material の単位で数え、スロットの数は分けて示します。
            EditorSceneManager.OpenScene(UnsupportedScene,OpenSceneMode.Single);
            AssertUnsupportedFixtureStillLegacy();
            RadialRenderingSwitch.TrySwitch(
                RadialRenderingSwitch.RenderingMode.Standard);
            Material shared=AssetDatabase.LoadAssetAtPath<Material>(LegacyDiffuseMaterial);
            Assert.That(shared,Is.Not.Null,LegacyDiffuseMaterial);
            // 同じ変換できない Material を使う Renderer を2つ足します（Scene は保存しません）。
            for(int index=0;index<2;index++)
            {
                GameObject extra=GameObject.CreatePrimitive(PrimitiveType.Cube);
                extra.name="SharedUnsupported"+index;
                extra.GetComponent<Renderer>().sharedMaterial=shared;
            }

            LogAssert.Expect(LogType.Error,new Regex(
                @"\[OmniShaderGen\].*UnsupportedUrpForward\.shader.*UniversalForward"));
            LogAssert.Expect(LogType.Error,
                "[RadialSwitch] "+RadialRenderingSwitch.DescribeConversionErrors(3,5));
            RadialRenderingSwitch.RadialRenderingSwitchResult radial=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
            Assert.That(radial.Outcome,
                Is.EqualTo(RadialRenderingSwitch.SwitchOutcome.CompletedWithConversionErrors));
            Assert.That(radial.FinalState.Materials.DiagnosticSlots,Is.EqualTo(5));
            Assert.That(radial.FinalState.Materials.DiagnosticMaterials,Is.EqualTo(3));
            Assert.That(radial.ConversionErrorCount,Is.EqualTo(3),"件数は Material の単位です。");
            Assert.That(radial.Reason.Split('\n')[0].Trim(),
                Is.EqualTo(RadialRenderingSwitch.DescribeConversionErrors(3,5)));
            // 理由の詳細は Material ごとに1行で、パスを重ねません。
            string legacyLine=radial.Reason.Split('\n')
                .FirstOrDefault(line=>line.Contains("LegacyDiffuse.mat"));
            Assert.That(legacyLine,Is.Not.Null,radial.Reason);
            Assert.That(Regex.Matches(legacyLine,Regex.Escape(LegacyDiffuseMaterial)).Count,Is.EqualTo(1),legacyLine);

            RadialRenderingSwitch.RadialRenderingSwitchResult restored=
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
            Assert.That(restored.Succeeded,Is.True,restored.Reason);
            Assert.That(restored.FinalState.Materials.DiagnosticSlots,Is.Zero);
            Assert.That(restored.FinalState.Materials.DiagnosticMaterials,Is.Zero);
        }

        [Test]
        public void DescribeConversionErrors_SeparatesMaterialsAndSlots()
        {
            string previous=EditorPrefs.GetString(OmniL10nLocaleScope.EditorPrefsLocaleKey,string.Empty);
            using(new OmniL10nLocaleScope("en"))
            {
                Assert.That(RadialRenderingSwitch.DescribeConversionErrors(1,3),Is.EqualTo(
                    "Conversion errors: 1 Material(s) cannot be converted and are shown with the diagnostic Shader " +
                    "in 3 Renderer slot(s). Switch back with \"Standard Rendering\"."));
                Assert.That(RadialRenderingSwitch.DescribeConversionErrors(2,0),Does.Not.Contain("slot"),
                    "Project範囲はスロットを数えません。");
            }
            using(new OmniL10nLocaleScope("ja"))
            {
                Assert.That(RadialRenderingSwitch.DescribeConversionErrors(1,3),Is.EqualTo(
                    "変換エラー・診断表示中: 変換できない Material 1 件（使っている Renderer のスロット 3 か所）。" +
                    "「標準レンダリング」で元に戻せます。"));
            }
            Assert.That(EditorPrefs.GetString(OmniL10nLocaleScope.EditorPrefsLocaleKey,string.Empty),
                Is.EqualTo(previous),"表示言語の設定を元に戻します。");
        }

        [UnityTest]
        public IEnumerator SingleSceneSwitch_ReplacesMaterialsAfterStableUpdates()
        {
            EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Single);
            CreateManagerWindow();
            AssertSceneMaterialPresent("01_BakedLit");

            int refreshCount=m_Window.CompletedSceneRefreshCountForTesting;
            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);

            MaterialsTab materials=m_Window.MaterialsTabForTesting;
            Assert.That(materials.SceneRefreshPendingForTesting,Is.True);
            AssertSceneMaterialPresent("01_BakedLit");
            yield return WaitForSceneRefresh();

            Assert.That(m_Window.CompletedSceneRefreshCountForTesting-refreshCount,Is.EqualTo(1));
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");
            AssertSceneMaterialAbsent("01_BakedLit");
            Assert.That(materials.TargetSceneCountForTesting,Is.EqualTo(1));
            StringAssert.Contains("16_TerrainLitBasemapGen",materials.TargetScenesForTesting);
            Assert.That(materials.SceneRefreshPendingForTesting,Is.False);
        }

        [UnityTest]
        public IEnumerator AdditiveSceneOpenAndClose_AggregatesThenRemovesOnlyAddedMaterials()
        {
            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);
            CreateManagerWindow();
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");

            Scene baked=EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Additive);
            yield return WaitForSceneRefresh();
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");
            AssertSceneMaterialPresent("01_BakedLit");
            Assert.That(m_Window.MaterialsTabForTesting.TargetSceneCountForTesting,Is.EqualTo(2));
            SceneManager.SetActiveScene(baked);
            string caption=OmniManagerWindow.DescribeOpenScenes(m_Window.MaterialsTabForTesting,compact:true);
            StringAssert.Contains(baked.name,caption);
            string full=OmniManagerWindow.DescribeOpenScenes(m_Window.MaterialsTabForTesting,compact:false);
            StringAssert.Contains(baked.name,full);
            StringAssert.Contains("16_TerrainLitBasemapGen",full);

            EditorSceneManager.CloseScene(baked,true);
            yield return WaitForSceneRefresh();
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");
            AssertSceneMaterialAbsent("01_BakedLit");
            Assert.That(m_Window.MaterialsTabForTesting.TargetSceneCountForTesting,Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator SceneSwitch_PreservesSearchAndClearsOnlyMissingSelection()
        {
            EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Single);
            CreateManagerWindow();
            MaterialsTab materials=m_Window.MaterialsTabForTesting;
            MaterialEntry selected=materials.MaterialEntriesForTesting.First(entry=>
                entry.SourcePath.Contains("01_BakedLit"));
            materials.SearchFilterForTesting="BakedLit";
            materials.SelectedEntryForTesting=selected;

            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);
            Assert.That(materials.SceneRefreshPendingForTesting,Is.True);
            Assert.That(materials.SelectedEntryForTesting,Is.SameAs(selected));
            yield return WaitForSceneRefresh();

            Assert.That(materials.SearchFilterForTesting,Is.EqualTo("BakedLit"));
            Assert.That(materials.SelectedEntryForTesting,Is.Null);
        }

        [UnityTest]
        public IEnumerator DestroyedWindow_DiscardsPendingRefresh()
        {
            EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Single);
            CreateManagerWindow();
            // 切替先はScene更新を保留させるためだけのものです。Terrainを含むModuleは主Cameraの
            // 描画で一度限りの互換性警告を、未対応ShaderのModuleはBRG準備のエラーを出すため、
            // ログを検証するこのテストでは標準のLitだけを使うModuleへ切り替えます。
            EditorSceneManager.OpenScene(LitScene,OpenSceneMode.Single);
            Assert.That(m_Window.MaterialsTabForTesting.SceneRefreshPendingForTesting,Is.True);
            // URP本来のShaderの列はScene BRGから外してあり（RadialSceneBatchRendererExclusion）、
            // BRGの準備がそのRendererごとに1回だけ診断ログを出します。Windowの破棄とは無関係です。
            LogAssert.Expect(LogType.Log,new Regex(
                @"\[Omni\]\[Scene BRG\] Source - Universal Render Pipeline/Lit is excluded by RadialSceneBatchRendererExclusion"));

            // BRGの準備は、前のテストが残したSidecarの状態によって「Scene sidecarを更新した」という通常のログを
            // 出すことがあり、その有無は実行順で変わります。Windowの破棄で確かめたいのはエラーが出ないことなので、
            // 破棄の前後に届いたエラー（Error／Assert／Exception）だけを検査します。
            var errors = new List<string>();
            Application.LogCallback onLog = (condition, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception)
                {
                    errors.Add(condition);
                }
            };
            Application.logMessageReceived += onLog;
            try
            {
                Object.DestroyImmediate(m_Window);
                m_Window=null;
                yield return null;
                yield return null;
            }
            finally
            {
                Application.logMessageReceived -= onLog;
            }

            Assert.That(errors,Is.Empty,"Window破棄の前後でエラーが出ました。");
        }

        private void CreateManagerWindow()
        {
            m_Window=ScriptableObject.CreateInstance<OmniManagerWindow>();
            Assert.That(m_Window.MaterialsTabForTesting,Is.Not.Null);
        }

        private IEnumerator WaitForSceneRefresh()
        {
            const int maximumUpdates=30;
            for(int update=0;update<maximumUpdates;update++)
            {
                if(m_Window!=null&&!m_Window.MaterialsTabForTesting.SceneRefreshPendingForTesting)
                {
                    yield break;
                }
                yield return null;
            }

            Assert.Fail($"Scene refresh did not finish within {maximumUpdates} Editor updates. " +
                $"Fingerprint: {OmniManagerWindow.BuildLoadedSceneFingerprint()}");
        }

        private void AssertSceneMaterialPresent(string marker)
        {
            Assert.That(m_Window.MaterialsTabForTesting.MaterialEntriesForTesting.Any(entry=>
                entry.SourcePath.Contains(marker)),Is.True,
                $"Expected a material containing '{marker}'.");
        }

        private void AssertSceneMaterialAbsent(string marker)
        {
            Assert.That(m_Window.MaterialsTabForTesting.MaterialEntriesForTesting.Any(entry=>
                entry.SourcePath.Contains(marker)),Is.False,
                $"Did not expect a material containing '{marker}'.");
        }
    }
}
