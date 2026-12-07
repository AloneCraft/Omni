using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Verification.Ecs;
using Omni.Verification.Vfx;
using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using UnityEngine.VFX;
using Unity.Mathematics;

namespace Omni.Verification.Tests
{
    public sealed class RenderingRegressionSceneTests
    {
        private static readonly (string Path, string CaseId,
            RenderingRegressionExecutionPath ExecutionPath)[] IsolationScenes =
        {
            (Editor.RenderingRegressionSceneBuilder.VfxDecalIsolationScene,
                "VFX-012", RenderingRegressionExecutionPath.VfxMonoBehaviour),
            (Editor.RenderingRegressionSceneBuilder.ScaleProjectionIsolationScene,
                "SCL-001", RenderingRegressionExecutionPath.GameObjectMonoBehaviour),
            (Editor.RenderingRegressionSceneBuilder.RenderBuffersIsolationScene,
                "BUF-001", RenderingRegressionExecutionPath.GameObjectMonoBehaviour),
            (Editor.RenderingRegressionSceneBuilder.EcsVfxHistoryIsolationScene,
                "ECS-002", RenderingRegressionExecutionPath.EcsVfxHybrid),
        };

        [Test]
        public void IsolationScenes_HaveDedicatedDefaultCasesAndSharedController()
        {
            foreach ((string path, string caseId,
                         RenderingRegressionExecutionPath executionPath) in IsolationScenes)
            {
                Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path),
                    Is.Not.Null, path);
                using var scope = new SceneScope(path);
                RenderingRegressionRuntimeController controller =
                    FindInScene<RenderingRegressionRuntimeController>(scope.Scene);
                Assert.That(controller, Is.Not.Null, path);
                Assert.That(controller.SelectedCaseId, Is.EqualTo(caseId), path);
                Assert.That(controller.ExecutionPath, Is.EqualTo(executionPath), path);
                Assert.That(controller.CaptureCamera, Is.Not.Null, path);
            }
        }

        [Test]
        public void ScaleIsolationScene_DerivesCameraAndFixturePoseFromLogicalDiameter()
        {
            using var scope = new SceneScope(
                Editor.RenderingRegressionSceneBuilder.ScaleProjectionIsolationScene);
            RenderingRegressionRuntimeController controller =
                FindInScene<RenderingRegressionRuntimeController>(scope.Scene);
            RenderingRegressionFixtureDriver driver =
                FindInScene<RenderingRegressionFixtureDriver>(scope.Scene);

            Assert.That(controller, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(controller.SelectCase("SCL-001"), Is.True);
            Assert.That(controller.TryGetExecutionContext(
                out RenderingRegressionExecutionContext context), Is.True);
            Assert.That(context.Diameter.TryToFloat(out float diameter), Is.True);
            Assert.That(driver.ApplyCurrent(), Is.True);
            Omni.Logical.Transform cameraLogical =
                controller.CaptureCamera.GetComponent<Omni.Logical.Transform>();
            Assert.That(cameraLogical, Is.Not.Null,
                "The capture camera must retain its D-derived position in Logical space.");
            Assert.That(cameraLogical.LocalPosition.TryToFloat3(out float3 cameraPosition),
                Is.True);
            Assert.That(cameraPosition.x, Is.Zero.Within(1e-12f));
            Assert.That(cameraPosition.y, Is.EqualTo(diameter).Within(1e-12f));
            Assert.That(cameraPosition.z, Is.EqualTo(-8f * diameter).Within(1e-12f));
            Assert.That(driver.CurrentLogicalPosition.TryToFloat3(out float3 fixturePosition),
                Is.True);
            Assert.That(fixturePosition.z, Is.EqualTo(8f * diameter).Within(1e-12f));
        }

        [Test]
        public void IntegratedScenesAndSharedFixtureExist()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                Editor.RenderingRegressionSceneBuilder.RuntimeScene), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                Editor.RenderingRegressionSceneBuilder.EditorScene), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                Editor.RenderingRegressionSceneBuilder.PerformanceScene), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(
                Editor.RenderingRegressionSceneBuilder.FixturePrefab), Is.Not.Null);
            UniversalRendererData forward = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(
                Editor.RenderingRegressionSceneBuilder.ForwardRendererPath);
            UniversalRendererData forwardPlus = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(
                Editor.RenderingRegressionSceneBuilder.ForwardPlusRendererPath);
            Assert.That(forward, Is.Not.Null);
            Assert.That(forwardPlus, Is.Not.Null);
            Assert.That(forward.renderingMode, Is.EqualTo(RenderingMode.Forward));
            Assert.That(forwardPlus.renderingMode, Is.EqualTo(RenderingMode.ForwardPlus));
            foreach (UniversalRendererData renderer in new[] { forward, forwardPlus })
            {
                string rendererPath = AssetDatabase.GetAssetPath(renderer);
                // Feature は SSAO・Decal・補助バッファの3つで、どれもこの Renderer 資産自身の sub-asset
                Assert.That(renderer.rendererFeatures.Select(feature => feature.GetType()), Is.EqualTo(new[]
                {
                    typeof(ScreenSpaceAmbientOcclusion),
                    typeof(DecalRendererFeature),
                    typeof(RenderingRegressionAuxiliaryBufferFeature),
                }));
                foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
                {
                    Assert.That(AssetDatabase.GetAssetPath(feature), Is.EqualTo(rendererPath), feature.name);
                    Assert.That(feature.isActive, Is.True, feature.name);
                }
                AssertReferencesOnlyShippedOrPackageAssets(rendererPath);
            }

            // 検証用 URP 資産は回帰用 Renderer 2本だけを持ち、開発用ホストの Volume を参照しない
            UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                Editor.RenderingRegressionSceneBuilder.VerificationPipelinePath);
            Assert.That(pipeline, Is.Not.Null);
            Assert.That(pipeline.rendererDataList.ToArray(),
                Is.EqualTo(new ScriptableRendererData[] { forward, forwardPlus }));
            Assert.That(pipeline.volumeProfile, Is.Null);
            AssertReferencesOnlyShippedOrPackageAssets(
                Editor.RenderingRegressionSceneBuilder.VerificationPipelinePath);
        }

        [Test]
        public void RegressionScenes_UseVerificationPipelineOnlyDuringPlay()
        {
            UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                Editor.RenderingRegressionSceneBuilder.VerificationPipelinePath);
            string[] scenes =
            {
                Editor.RenderingRegressionSceneBuilder.RuntimeScene,
                Editor.RenderingRegressionSceneBuilder.EditorScene,
                Editor.RenderingRegressionSceneBuilder.VfxDecalIsolationScene,
                Editor.RenderingRegressionSceneBuilder.ScaleProjectionIsolationScene,
                Editor.RenderingRegressionSceneBuilder.RenderBuffersIsolationScene,
                Editor.RenderingRegressionSceneBuilder.EcsVfxHistoryIsolationScene,
                Editor.DecalVerificationSceneBuilder.ScenePath,
            };
            foreach (string scenePath in scenes)
            {
                using var scope = new SceneScope(scenePath);
                OmniVerificationPipelineScope[] pipelineScopes =
                    FindAllInScene<OmniVerificationPipelineScope>(scope.Scene);
                Assert.That(pipelineScopes, Has.Length.EqualTo(1), scenePath);
                Assert.That(pipelineScopes[0].PipelineAsset, Is.SameAs(pipeline), scenePath);
                Camera camera = pipelineScopes[0].GetComponent<Camera>();
                Assert.That(camera, Is.Not.Null, scenePath);
                // 保存する Renderer 番号は既定（-1）。回帰用 Renderer は Play 中に検証用資産から名前で選ぶ
                var cameraData = new SerializedObject(camera.GetUniversalAdditionalCameraData());
                Assert.That(cameraData.FindProperty("m_RendererIndex").intValue, Is.EqualTo(-1), scenePath);
            }
        }

        [Test]
        public void PipelineScope_RestoresThePipelineActiveBeforeTheFirstEnter()
        {
            UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                Editor.RenderingRegressionSceneBuilder.VerificationPipelinePath);
            UnityEngine.Rendering.RenderPipelineAsset previous = QualitySettings.renderPipeline;
            try
            {
                {
                    // 複数の検証 Scene が重なっても、最後の Exit で最初の資産へ戻る
                    OmniVerificationPipelineScope.Enter(pipeline);
                    OmniVerificationPipelineScope.Enter(pipeline);
                    Assert.That(QualitySettings.renderPipeline, Is.SameAs(pipeline));
                    OmniVerificationPipelineScope.Exit();
                    Assert.That(QualitySettings.renderPipeline, Is.SameAs(pipeline));
                    OmniVerificationPipelineScope.Exit();
                    Assert.That(QualitySettings.renderPipeline, Is.SameAs(previous));
                    Assert.That(OmniVerificationPipelineScope.ActiveCount, Is.EqualTo(0));
                }
                {
                    // 対応の無い Exit は何もしない
                    OmniVerificationPipelineScope.Exit();
                    Assert.That(QualitySettings.renderPipeline, Is.SameAs(previous));
                }
            }
            finally
            {
                while (OmniVerificationPipelineScope.ActiveCount > 0)
                {
                    OmniVerificationPipelineScope.Exit();
                }
                QualitySettings.renderPipeline = previous;
            }
        }

        private static void AssertReferencesOnlyShippedOrPackageAssets(string assetPath)
        {
            string text = File.ReadAllText(assetPath);
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, "guid: ([0-9a-f]{32})"))
            {
                string referenced = AssetDatabase.GUIDToAssetPath(match.Groups[1].Value);
                if (string.IsNullOrEmpty(referenced))
                {
                    continue;
                }
                Assert.That(referenced.StartsWith("Assets/Omni/", System.StringComparison.Ordinal) ||
                    referenced.StartsWith("Packages/", System.StringComparison.Ordinal),
                    Is.True, assetPath + " references " + referenced);
            }
        }

        [Test]
        public void DepthCrossingFixture_HasDeterministicTargetIdLight()
        {
            GameObject fixture = AssetDatabase.LoadAssetAtPath<GameObject>(
                Editor.RenderingRegressionSceneBuilder.FixturePrefab);
            Transform crossing = fixture.transform.Find("Fixture__DepthCrossing");
            Light light = crossing.GetComponentInChildren<Light>(true);

            Assert.That(light, Is.Not.Null);
            Assert.That(light.type, Is.EqualTo(LightType.Directional));
            Assert.That(light.intensity, Is.EqualTo(2f));
            Assert.That(light.shadows, Is.EqualTo(LightShadows.None));
            Assert.That(light.transform.localRotation, Is.EqualTo(Quaternion.identity));
        }

        [Test]
        public void SharedFixture_ContainsUsableTerrainSkinnedMeshAndParticleSystem()
        {
            GameObject fixture = AssetDatabase.LoadAssetAtPath<GameObject>(
                Editor.RenderingRegressionSceneBuilder.FixturePrefab);
            Terrain terrain = fixture.GetComponentInChildren<Terrain>(true);
            SkinnedMeshRenderer skinned = fixture.GetComponentInChildren<SkinnedMeshRenderer>(true);
            ParticleSystem particle = fixture.GetComponentInChildren<ParticleSystem>(true);
            LineRenderer line = fixture.GetComponentInChildren<LineRenderer>(true);
            TrailRenderer trail = fixture.GetComponentInChildren<TrailRenderer>(true);

            Assert.That(terrain, Is.Not.Null);
            Assert.That(terrain.terrainData, Is.Not.Null);
            Assert.That(terrain.terrainData.size, Is.EqualTo(new Vector3(8f, 2f, 8f)));
            Assert.That(skinned, Is.Not.Null);
            Assert.That(skinned.enabled, Is.True);
            Assert.That(skinned.sharedMesh, Is.Not.Null);
            Assert.That(skinned.sharedMesh.bindposes, Has.Length.EqualTo(1));
            Assert.That(skinned.bones, Has.Length.EqualTo(1));
            Assert.That(particle, Is.Not.Null);
            Assert.That(line, Is.Not.Null);
            Assert.That(line.positionCount, Is.EqualTo(4));
            Assert.That(trail, Is.Not.Null);
            Assert.That(trail.emitting, Is.True);

            Transform alpha = fixture.transform.Find("Fixture__AlphaClipSurface");
            Renderer alphaRenderer = alpha.GetComponentInChildren<Renderer>(true);
            Assert.That(alphaRenderer.sharedMaterial.IsKeywordEnabled("_ALPHATEST_ON"), Is.True);
            Assert.That(alphaRenderer.sharedMaterial.GetTexture("_BaseMap"), Is.Not.Null);
            Transform transparent = fixture.transform.Find("Fixture__TransparentLayers");
            foreach (Renderer renderer in transparent.GetComponentsInChildren<Renderer>(true))
            {
                Assert.That(renderer.sharedMaterial.renderQueue,
                    Is.EqualTo((int)UnityEngine.Rendering.RenderQueue.Transparent));
            }
            Transform decal = fixture.transform.Find("Fixture__DecalProjector");
            Assert.That(decal.GetComponentInChildren<UnityEngine.Rendering.Universal.DecalProjector>(true).material,
                Is.Not.Null);

            foreach (RenderingRegressionCase regressionCase in RenderingRegressionDefaults.CreateCases())
            {
                if (regressionCase.fixtureId.StartsWith("VFX_", System.StringComparison.Ordinal))
                {
                    continue;
                }
                Assert.That(fixture.transform.Find("Fixture__" + regressionCase.fixtureId),
                    Is.Not.Null, regressionCase.id + " -> " + regressionCase.fixtureId);
            }
        }

        [Test]
        public void SharedFixture_DecalUsesOmniPatternOnUrpGraphAndRadialVersionUsesGeneratedGraph()
        {
            const string urpDecalGraphPath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";
            string bundledRadialGraphPath =
                Omni.Converter.OmniStandardUrpSources.GetGeneratedShaderPath("Shaders/Decal.shadergraph");

            Assert.That(AssetDatabase.AssetPathToGUID(Editor.RenderingRegressionSceneBuilder.DecalMaterialPath),
                Is.EqualTo("f4bae0fedc991cc46abfeb312b837a8a"));
            Assert.That(AssetDatabase.AssetPathToGUID(urpDecalGraphPath),
                Is.EqualTo("9b4e681081e2b4c469111bb649e2f7ee"));
            Assert.That(AssetDatabase.IsValidFolder(
                "Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/Decal"), Is.False);

            GameObject fixture = AssetDatabase.LoadAssetAtPath<GameObject>(
                Editor.RenderingRegressionSceneBuilder.FixturePrefab);
            Transform decal = fixture.transform.Find("Fixture__DecalProjector");
            DecalProjector projector = decal.GetComponentInChildren<DecalProjector>(true);

            Assert.That(projector, Is.Not.Null);
            Assert.That(projector.material, Is.Not.Null);
            // 保存するfixtureは、URPのDecal GraphへOmniの模様を割り当てた元のMaterialだけを参照する。
            Assert.That(
                AssetDatabase.GetAssetPath(projector.material),
                Is.EqualTo(Editor.RenderingRegressionSceneBuilder.DecalMaterialPath));
            Assert.That(
                AssetDatabase.GetAssetPath(projector.material.shader),
                Is.EqualTo(urpDecalGraphPath));
            var pattern = projector.material.GetTexture("Base_Map") as Texture2D;
            Assert.That(AssetDatabase.GetAssetPath(pattern),
                Is.EqualTo(Editor.RenderingRegressionSceneBuilder.DecalPatternTexturePath));
            // 投影範囲の縁は透明で、他のFixtureを塗らない。中央の円だけが不透明。
            Assert.That(pattern.GetPixel(0, 0).a, Is.EqualTo(0f));
            Assert.That(pattern.GetPixel(pattern.width / 2, 2).a, Is.EqualTo(0f));
            Assert.That(pattern.GetPixel(pattern.width / 2, pattern.height / 2).a, Is.EqualTo(1f));

            // Radial版は、対数への切替の準備と同じ生成（利用者の環境）で作ったDecal Graphを使う。
            Assert.That(
                Omni.Converter.RadialMaterialPreparationService.TryResolveRadialShader(
                    projector.material.shader, true, out UnityEngine.Shader radial, out _,
                    out string reason),
                Is.True, reason);
            Assert.That(AssetDatabase.GetAssetPath(radial), Is.EqualTo(bundledRadialGraphPath));
            StringAssert.Contains(
                "RadialPreserveDecalAlpha (Custom Function)",
                File.ReadAllText(Path.GetFullPath(bundledRadialGraphPath)));
        }

        [Test]
        public void RuntimeScene_ConnectsCasePresetScaleToFixtureDriver()
        {
            using var scope = new SceneScope(
                Editor.RenderingRegressionSceneBuilder.RuntimeScene);
            RenderingRegressionRuntimeController controller =
                FindInScene<RenderingRegressionRuntimeController>(scope.Scene);
            RenderingRegressionFixtureDriver fixtureDriver =
                FindInScene<RenderingRegressionFixtureDriver>(scope.Scene);

            Assert.That(controller, Is.Not.Null);
            Assert.That(fixtureDriver, Is.Not.Null);
            Assert.That(controller.CaptureCamera, Is.Not.Null);
            Assert.That(controller.CaptureCamera.gameObject.scene.path,
                Is.EqualTo(Editor.RenderingRegressionSceneBuilder.RuntimeScene));
            Assert.That(scope.Scene.GetRootGameObjects(),
                Has.None.Matches<GameObject>(root => root.name == "D01 Depth Verification"));
            Assert.That(scope.Scene.GetRootGameObjects(),
                Has.Exactly(1).Matches<GameObject>(root =>
                    root.name == "Integrated Regression Harness"));
            GameObject legacy = scope.Scene.GetRootGameObjects().Single(root =>
                root.name == "Legacy D01 Verification (inactive)");
            Assert.That(legacy.activeSelf, Is.False);
            Assert.That(legacy.CompareTag("EditorOnly"), Is.True,
                "Legacy D01 must be excluded from Player builds.");
            Assert.That(legacy.GetComponentInChildren<DepthVerificationController>(true),
                Is.Not.Null);
            foreach (GameObject root in scope.Scene.GetRootGameObjects())
            {
                if (root.name == "Integrated Regression Harness")
                {
                    Assert.That(root.GetComponent<Omni.Logical.Transform>(), Is.Not.Null);
                }
            }
            Assert.That(controller.SelectCase("SCL-001"), Is.True);
            Assert.That(controller.SelectedPresetId, Is.EqualTo("P-NANO"));
            Assert.That(controller.TryGetExecutionContext(out RenderingRegressionExecutionContext context),
                Is.True, controller.ExecutionContextReason);
            Assert.That(context.ScaleId, Is.EqualTo("S0"));
            Assert.That(fixtureDriver.ApplyCurrent(), Is.True);
        }

        /// <summary>
        /// Suite・Editorの自動化がSelect系で状態を変えても、パネルの選択欄が古い値を表示しないことを固定します
        /// （古い「Forward」の表示を見て、実際はForward+で正しく動いていたScene BRGを不具合と誤認した）。
        /// </summary>
        [Test]
        public void RuntimeController_ExternalSelections_UpdatePanelFields()
        {
            var cameraObject = new GameObject("Regression panel test camera");
            var controllerObject = new GameObject("Regression panel test controller");
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                cameraObject.AddComponent<UniversalAdditionalCameraData>();
                var controller = controllerObject.AddComponent<RenderingRegressionRuntimeController>();
                controller.ConfigureCaptureCamera(camera);
                var root = new VisualElement();
                controller.BuildControlsForTesting(root);
                List<DropdownField> fields = root.Query<DropdownField>().ToList();
                Assert.That(fields, Has.Count.EqualTo(4), "Case・Preset・実行経路・Rendererの4欄");

                Assert.That(controller.SelectCase("SHD-001"), Is.True);
                controller.SelectExecutionPath(RenderingRegressionExecutionPath.VfxMonoBehaviour);
                controller.SelectRenderingMode(RenderingRegressionRenderingMode.ForwardPlus);

                Assert.That(fields[0].value, Is.EqualTo("SHD-001"));
                Assert.That(fields[1].value, Is.EqualTo(controller.SelectedPresetId));
                Assert.That(fields[2].value,
                    Is.EqualTo(nameof(RenderingRegressionExecutionPath.VfxMonoBehaviour)));
                Assert.That(fields[3].value,
                    Is.EqualTo(nameof(RenderingRegressionRenderingMode.ForwardPlus)));
            }
            finally
            {
                Object.DestroyImmediate(controllerObject);
                Object.DestroyImmediate(cameraObject);
            }
        }

        /// <summary>
        /// Case選択欄の直下に「期待」が出て、Caseを替えると文面が替わること、粒子数スライダーはVFXのCaseだけで有効になることを固定します
        /// （「何を検証しているか」が画面から分からず、粒子1個の点だけが写っていた）。
        /// </summary>
        [Test]
        public void RuntimeController_ShowsTheExpectationAndTheParticleSlider()
        {
            var cameraObject = new GameObject("Regression expectation test camera");
            var controllerObject = new GameObject("Regression expectation test controller");
            try
            {
                OmniVerificationUiText.SetJapaneseForTests(true);
                Camera camera = cameraObject.AddComponent<Camera>();
                cameraObject.AddComponent<UniversalAdditionalCameraData>();
                var controller = controllerObject.AddComponent<RenderingRegressionRuntimeController>();
                controller.ConfigureCaptureCamera(camera);
                var root = new VisualElement();
                controller.BuildControlsForTesting(root);
                SliderInt slider = root.Q<SliderInt>();
                Assert.That(slider, Is.Not.Null, "粒子数のスライダー");
                var caseField = root.Query<DropdownField>().ToList()[0];
                int caseFieldIndex = root.IndexOf(caseField);
                Assert.That(root[caseFieldIndex + 1], Is.TypeOf<Label>(), "期待の文はCase選択欄の直下");

                Assert.That(controller.SelectCase("DEP-001"), Is.True);
                string depthText = ((Label)root[caseFieldIndex + 1]).text;
                Assert.That(depthText, Does.Contain(OmniVerificationUiText.CaseExpectation(
                    RenderingRegressionDefaults.CreateCases().First(c => c.id == "DEP-001").expectation)));
                Assert.That(slider.enabledSelf, Is.False, "粒子を使わないCaseでは粒子数を変えられない");

                Assert.That(controller.SelectCase("VFX-001"), Is.True);
                string vfxText = ((Label)root[caseFieldIndex + 1]).text;
                Assert.That(vfxText, Is.Not.EqualTo(depthText), "Caseを替えると期待の文も替わる");
                Assert.That(slider.enabledSelf, Is.True);
                Assert.That(controller.SelectedCaseUsesParticles, Is.True);
                Assert.That(controller.SelectedCaseExpectation, Is.Not.Empty);

                OmniVerificationUiText.SetJapaneseForTests(false);
                Assert.That(controller.SelectedCaseExpectation, Does.StartWith("A cloud of quads"));
            }
            finally
            {
                OmniVerificationUiText.SetJapaneseForTests(null);
                Object.DestroyImmediate(controllerObject);
                Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void RuntimeScene_ConnectsUiEcsAndActualVfxAssets()
        {
            using var scope = new SceneScope(
                Editor.RenderingRegressionSceneBuilder.RuntimeScene);
            RenderingRegressionRuntimeController controller =
                FindInScene<RenderingRegressionRuntimeController>(scope.Scene);
            RenderingRegressionEcsBrgSlot slot =
                FindInScene<RenderingRegressionEcsBrgSlot>(scope.Scene);
            UIDocument document = FindInScene<UIDocument>(scope.Scene);
            VisualEffect[] effects = FindAllInScene<VisualEffect>(scope.Scene);
            RenderingRegressionEcsVfxBridge hybrid =
                FindInScene<RenderingRegressionEcsVfxBridge>(scope.Scene);

            Assert.That(controller, Is.Not.Null);
            Assert.That(document, Is.Not.Null);
            Assert.That(document.panelSettings, Is.Not.Null);
            Assert.That(slot, Is.Not.Null);
            Assert.That(slot.Controller, Is.SameAs(controller));
            Assert.That(slot.Mesh, Is.Not.Null);
            Assert.That(slot.GetComponent<Renderer>(), Is.Null);
            // 配布する Scene は Entities に依存しない slot だけを保存し、driver を直列化しない。
            Assert.That(FindInScene<RenderingRegressionEcsBrgDriver>(scope.Scene), Is.Null);
            Assert.That(slot.TryInstall(), Is.True,
                "Entities がある開発環境では OmniVerification.Ecs が driver を登録しているはずです。");
            RenderingRegressionEcsBrgDriver driver = slot.GetComponent<RenderingRegressionEcsBrgDriver>();
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.UsesEntitiesGraphics, Is.False);
            Object.DestroyImmediate(driver);
            Material ecsMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                Editor.RenderingRegressionSceneBuilder.EcsMaterialPath);
            Assert.That(ecsMaterial, Is.Not.Null);
            Assert.That(slot.Material, Is.SameAs(ecsMaterial));
            Assert.That(ecsMaterial.enableInstancing, Is.True);
            Assert.That(ecsMaterial.IsKeywordEnabled("DOTS_INSTANCING_ON"), Is.True,
                "BRG must select the DOTS variant that reads the camera header and entity records.");
            Assert.That(effects, Has.Length.EqualTo(6));
            Assert.That(hybrid, Is.Not.Null);
            Assert.That(hybrid.UsesEntitiesGraphics, Is.False);
            foreach (VisualEffect effect in effects)
            {
                Assert.That(effect.visualEffectAsset, Is.Not.Null, effect.name);
            }
        }

        [Test]
        public void VfxFixtures_AreOmniAuthoredAndExposeRegressionProperties()
        {
            {
                // 6つのfixtureは、bridgeが設定する公開プロパティを持ち、取り込んだサンプル資産に依存しない
                foreach (string name in new[]
                         {
                             "VFX_Quad", "VFX_Mesh", "VFX_Strip", "VFX_ShaderGraph", "VFX_LitDecal",
                             "VFX_SoftParticle",
                         })
                {
                    string path = "Assets/Developer/Verification/Core/Generated/VFX/" + name + ".vfx";
                    var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                    Assert.That(asset, Is.Not.Null, path);
                    var exposed = new List<VFXExposedProperty>();
                    asset.GetExposedProperties(exposed);
                    foreach ((string property, System.Type type) in
                             Editor.RenderingRegressionSceneBuilder.RequiredVfxProperties)
                    {
                        Assert.That(exposed.Any(item => item.name == property && item.type == type),
                            Is.True, path + " must expose " + type.Name + " " + property);
                    }
                    string[] imported = AssetDatabase.GetDependencies(path, true)
                        .Where(Editor.RenderingRegressionSceneBuilder.IsImportedSampleAsset)
                        .ToArray();
                    Assert.That(imported, Is.Empty, path);
                }
                Assert.That(AssetDatabase.IsValidFolder(
                    "Assets/Developer/Verification/Core/Generated/VFX/ShaderGraphs"), Is.False);
            }
            {
                // packageのSamples~・Template、Assets/Samplesへ取り込んだ資産を見分ける
                Assert.That(Editor.RenderingRegressionSceneBuilder.IsImportedSampleAsset(
                    "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/DecalParticles.vfx"),
                    Is.True);
                Assert.That(Editor.RenderingRegressionSceneBuilder.IsImportedSampleAsset(
                    "Packages/com.unity.visualeffectgraph/Editor/Templates/Simple_Burst.vfx"), Is.True);
                Assert.That(Editor.RenderingRegressionSceneBuilder.IsImportedSampleAsset(
                    "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/Decals/PaintSplat/PaintSplat_Mat.mat"),
                    Is.True);
                Assert.That(Editor.RenderingRegressionSceneBuilder.IsImportedSampleAsset(
                    "Packages/com.unity.visualeffectgraph/ShaderGraph/VFXDefault.shadergraph"), Is.False);
            }
        }

        [Test]
        public void VfxProfiles_RecordEntitiesGraphicsAsSeparateFollowUp()
        {
            string[] names =
            {
                "VFX_Quad", "VFX_Mesh", "VFX_Strip", "VFX_ShaderGraph", "VFX_LitDecal",
                "VFX_SoftParticle",
            };
            foreach (string name in names)
            {
                RenderingRegressionVfxProfile profile =
                    AssetDatabase.LoadAssetAtPath<RenderingRegressionVfxProfile>(
                        "Assets/Developer/Verification/Core/Generated/Profiles/" + name + ".asset");
                Assert.That(profile, Is.Not.Null, name);
                Assert.That(profile.visualEffectAsset, Is.Not.Null, profile.profileId);
                Assert.That(profile.outputKind, Is.Not.Empty, profile.profileId);
            }

            Assert.That(RenderingRegressionSupportPolicy.GetExecutionPathStatus(
                RenderingRegressionExecutionPath.EntitiesGraphics, out string reason),
                Is.EqualTo(RenderingRegressionStatus.Unsupported));
            Assert.That(reason, Does.Contain("RENDER-EG-001"));
        }

        [Test]
        public void ExecutionBackends_WithoutEntitiesReportEcsPathsAsUnsupported()
        {
            var ecsBrgInstaller = RenderingRegressionExecutionBackends.EcsBrgInstaller;
            var vfxHybridFactory = RenderingRegressionExecutionBackends.VfxHybridAnchorFactory;
            try
            {
                {
                    // Entities がある開発環境では両経路が登録されている
                    Assert.That(RenderingRegressionExecutionBackends.IsAvailable(
                        RenderingRegressionExecutionPath.EcsOmniBrg), Is.True);
                    Assert.That(RenderingRegressionExecutionBackends.IsAvailable(
                        RenderingRegressionExecutionPath.EcsVfxHybrid), Is.True);
                }
                {
                    // 購入者の環境に com.unity.entities が無い（登録が無い）ときは理由付きで Unsupported
                    RenderingRegressionExecutionBackends.RegisterEcs(null, null);
                    foreach (RenderingRegressionExecutionPath path in new[]
                             {
                                 RenderingRegressionExecutionPath.EcsOmniBrg,
                                 RenderingRegressionExecutionPath.EcsVfxHybrid,
                             })
                    {
                        Assert.That(RenderingRegressionSupportPolicy.GetExecutionPathStatus(
                            path, out string reason), Is.EqualTo(RenderingRegressionStatus.Unsupported));
                        Assert.That(reason, Does.Contain("com.unity.entities"));
                    }
                    var slotOwner = new GameObject("ECS slot without Entities");
                    try
                    {
                        RenderingRegressionEcsBrgSlot slot =
                            slotOwner.AddComponent<RenderingRegressionEcsBrgSlot>();
                        Assert.That(slot.TryInstall(), Is.False);
                        Assert.That(slotOwner.GetComponents<MonoBehaviour>(), Has.Length.EqualTo(1));
                    }
                    finally
                    {
                        Object.DestroyImmediate(slotOwner);
                    }
                }
                {
                    // Entities に依存しない経路は影響を受けない
                    foreach (RenderingRegressionExecutionPath path in new[]
                             {
                                 RenderingRegressionExecutionPath.GameObjectMonoBehaviour,
                                 RenderingRegressionExecutionPath.VfxMonoBehaviour,
                             })
                    {
                        Assert.That(RenderingRegressionSupportPolicy.GetExecutionPathStatus(
                            path, out _), Is.EqualTo(RenderingRegressionStatus.NotRun));
                    }
                }
                {
                    // VFX Graph を要する経路の判定。開発環境には com.unity.visualeffectgraph があるので、
                    // 無い環境の Unsupported はクリーンなプロジェクトへの import 試験で確かめる
                    Assert.That(RenderingRegressionExecutionBackends.IsVfxGraphInstalled, Is.True);
                    Assert.That(RenderingRegressionExecutionBackends.RequiresVfxGraph(
                        RenderingRegressionExecutionPath.VfxMonoBehaviour), Is.True);
                    Assert.That(RenderingRegressionExecutionBackends.RequiresVfxGraph(
                        RenderingRegressionExecutionPath.EcsVfxHybrid), Is.True);
                    Assert.That(RenderingRegressionExecutionBackends.RequiresVfxGraph(
                        RenderingRegressionExecutionPath.GameObjectMonoBehaviour), Is.False);
                    Assert.That(RenderingRegressionExecutionBackends.RequiresVfxGraph(
                        RenderingRegressionExecutionPath.EcsOmniBrg), Is.False);
                }
            }
            finally
            {
                RenderingRegressionExecutionBackends.RegisterEcs(ecsBrgInstaller, vfxHybridFactory);
            }
        }

        /// <summary>
        /// 回帰の VFX の fixture は、描画に使われる全てのシェーダーが Radial のパッチ済みです（取り込みのたびに
        /// <see cref="Omni.Converter.RadialVfxImportHook"/> が当てる）。以前の外部化した .vfxshader と manifest の方式は、VFX Graph 17.6 では
        /// パッチ済みのシェーダーが使われず、manifest だけで Ready と報告していたため、実際のシェーダーで確かめます。
        /// </summary>
        [Test]
        public void VfxFixtures_RenderWithRadialPatchedShaders()
        {
            string[] assetPaths =
            {
                "Assets/Developer/Verification/Core/Generated/VFX/VFX_Quad.vfx",
                "Assets/Developer/Verification/Core/Generated/VFX/VFX_Mesh.vfx",
                "Assets/Developer/Verification/Core/Generated/VFX/VFX_Strip.vfx",
                "Assets/Developer/Verification/Core/Generated/VFX/VFX_ShaderGraph.vfx",
                "Assets/Developer/Verification/Core/Generated/VFX/VFX_LitDecal.vfx",
                "Assets/Developer/Verification/Core/Generated/VFX/VFX_SoftParticle.vfx",
            };
            Assert.That(Omni.Converter.RadialVfxImportHook.IsInstalled, Is.True, Omni.Converter.RadialVfxImportHook.Fault);
            Assert.That(Omni.Converter.RadialVfxBackend.GenerateForAssetPaths(assetPaths, out string error), Is.True, error);
            foreach (string assetPath in assetPaths)
            {
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(assetPath);
                Assert.That(asset, Is.Not.Null, assetPath);
                Omni.Converter.RadialVfxBackend.CountPatchedShaders(asset, out int renderShaders, out int patchedShaders);
                Assert.That(renderShaders, Is.GreaterThan(0), assetPath);
                Assert.That(patchedShaders, Is.EqualTo(renderShaders), assetPath);
            }
            Omni.Converter.RadialVfxSceneState state = Omni.Converter.RadialVfxBackend.ScanAssetPaths(assetPaths);
            Assert.That(state.IsReady, Is.True, $"state={state.Backend}, ready={state.ReadyAssets}/{state.RequiredAssets}");
        }

        [Test]
        public void ExecutionPath_ActivatesOnlyItsOwnedFixtureRoot()
        {
            var controllerOwner = new GameObject("controller");
            var gameObjectRoot = new GameObject("game-object-root");
            var ecsRoot = new GameObject("ecs-root");
            var vfxRoot = new GameObject("vfx-root");
            try
            {
                RenderingRegressionRuntimeController controller =
                    controllerOwner.AddComponent<RenderingRegressionRuntimeController>();
                controller.ConfigureExecutionRoots(gameObjectRoot, ecsRoot, vfxRoot);

                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.GameObjectMonoBehaviour,
                    gameObjectRoot, ecsRoot, vfxRoot, true, false, false,
                    RenderingRegressionRenderingPath.MeshRenderer);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.EcsOmniBrg,
                    gameObjectRoot, ecsRoot, vfxRoot, false, true, false,
                    RenderingRegressionRenderingPath.OmniBrg);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.VfxMonoBehaviour,
                    gameObjectRoot, ecsRoot, vfxRoot, false, false, true,
                    RenderingRegressionRenderingPath.VisualEffectGraph);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.EcsVfxHybrid,
                    gameObjectRoot, ecsRoot, vfxRoot, false, false, true,
                    RenderingRegressionRenderingPath.VisualEffectGraph);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.EntitiesGraphics,
                    gameObjectRoot, ecsRoot, vfxRoot, false, false, false,
                    RenderingRegressionRenderingPath.EntitiesGraphics);
            }
            finally
            {
                Object.DestroyImmediate(controllerOwner);
                Object.DestroyImmediate(gameObjectRoot);
                Object.DestroyImmediate(ecsRoot);
                Object.DestroyImmediate(vfxRoot);
            }
        }

        [Test]
        public void VfxEcsSystem_PreservesPreviousLogicalAnchorAndDeterministicClock()
        {
            using var world = new World("RenderingRegressionVfxEcsSystem test");
            RenderingRegressionVfxEcsSystem system =
                world.GetOrCreateSystemManaged<RenderingRegressionVfxEcsSystem>();
            EntityManager manager = world.EntityManager;
            Entity clockEntity = manager.CreateEntity(typeof(RenderingRegressionVfxEcsClock));
            Entity stateEntity = manager.CreateEntity(typeof(RenderingRegressionVfxEcsState));
            manager.SetComponentData(stateEntity, new RenderingRegressionVfxEcsState
            {
                CurrentAnchor = Omni.Logical.Position3.Zero,
                PreviousAnchor = Omni.Logical.Position3.Zero,
                Generation = 7,
            });

            manager.SetComponentData(clockEntity, new RenderingRegressionVfxEcsClock
            {
                TimeSeconds = 0.0,
                StepIndex = 0,
                Seed = 1234,
                AnchorCenter = new Omni.Logical.Position3(
                    new Omni.Logical.Vector3(
                        Omni.Logical.Scalar.Zero,
                        Omni.Logical.Scalar.Zero,
                        Omni.Logical.Scalar.TryFromFloat(2f, out Omni.Logical.Scalar centerZ)
                            ? centerZ : Omni.Logical.Scalar.Zero)),
                TranslationAmplitude = Omni.Logical.Scalar.TryFromFloat(
                    2f, out Omni.Logical.Scalar amplitude)
                    ? amplitude : Omni.Logical.Scalar.Zero,
            });
            system.Update();
            RenderingRegressionVfxEcsState first =
                manager.GetComponentData<RenderingRegressionVfxEcsState>(stateEntity);
            Assert.That(first.CurrentAnchor.TryToFloat3(out float3 firstAnchor), Is.True);
            Assert.That(firstAnchor, Is.EqualTo(new float3(0f, 0f, 4f)));
            Assert.That(first.HistoryValid, Is.Zero);

            manager.SetComponentData(clockEntity, new RenderingRegressionVfxEcsClock
            {
                TimeSeconds = 1.0,
                StepIndex = 1,
                Seed = 1234,
                AnchorCenter = new Omni.Logical.Position3(
                    new Omni.Logical.Vector3(
                        Omni.Logical.Scalar.Zero,
                        Omni.Logical.Scalar.Zero,
                        centerZ)),
                TranslationAmplitude = amplitude,
            });
            system.Update();
            RenderingRegressionVfxEcsState second =
                manager.GetComponentData<RenderingRegressionVfxEcsState>(stateEntity);
            Assert.That(second.PreviousAnchor, Is.EqualTo(first.CurrentAnchor));
            Assert.That(second.CurrentAnchor.TryToFloat3(out float3 secondAnchor), Is.True);
            Assert.That(secondAnchor.x, Is.EqualTo(math.sin(1f) * 2f).Within(1e-6f));
            Assert.That(secondAnchor.y, Is.Zero);
            Assert.That(secondAnchor.z, Is.EqualTo(2f + math.cos(1f) * 2f).Within(1e-6f));
            Assert.That(second.HistoryValid, Is.EqualTo(1));
            Assert.That(second.StepIndex, Is.EqualTo(1));
            Assert.That(second.Seed, Is.EqualTo(1234));
            Assert.That(second.Generation, Is.EqualTo(7));
        }

        [Test]
        public void MigratedD01_PreservesOriginalGuidAndRemovesLegacyPath()
        {
            Assert.That(AssetDatabase.AssetPathToGUID(
                Editor.RenderingRegressionSceneBuilder.RuntimeScene),
                Is.EqualTo("9c6e71f900efcce4caab014b5f5cee0a"));
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                "Assets/Developer/Verification/Core/Scenes/D01_HugeTriangleAndCrossing.unity"), Is.Null);
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T value = root.GetComponentInChildren<T>(true);
                if (value != null) return value;
            }
            return null;
        }

        private static void AssertExecutionPath(
            RenderingRegressionRuntimeController controller,
            RenderingRegressionExecutionPath executionPath,
            GameObject gameObjectRoot,
            GameObject ecsRoot,
            GameObject vfxRoot,
            bool expectGameObject,
            bool expectEcs,
            bool expectVfx,
            RenderingRegressionRenderingPath expectedRenderingPath)
        {
            controller.SelectExecutionPath(executionPath);
            Assert.That(controller.ExecutionPath, Is.EqualTo(executionPath));
            Assert.That(controller.RenderingPath, Is.EqualTo(expectedRenderingPath));
            Assert.That(gameObjectRoot.activeSelf, Is.EqualTo(expectGameObject));
            Assert.That(ecsRoot.activeSelf, Is.EqualTo(expectEcs));
            Assert.That(vfxRoot.activeSelf, Is.EqualTo(expectVfx));
        }

        private static T[] FindAllInScene<T>(Scene scene) where T : Component
        {
            var values = new List<T>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                values.AddRange(root.GetComponentsInChildren<T>(true));
            }
            return values.ToArray();
        }

        private sealed class SceneScope : System.IDisposable
        {
            public SceneScope(string path)
            {
                Scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            }

            public Scene Scene { get; }

            public void Dispose()
            {
                if (Scene.IsValid() && Scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(Scene, true);
                }
            }
        }
    }
}
