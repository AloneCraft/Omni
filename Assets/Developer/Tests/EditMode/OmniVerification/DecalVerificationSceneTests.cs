using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Omni.TestSupport;
using static Omni.TestSupport.SceneViewTestSupport;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Fixtures/RenderingCoverage/Decal.unity の模様が写像の段に依存しないことを実描画で検証します。段は旧 OctaveStep の値 s で、
    /// S = 1 固定の今は View Scale M = 1/s として与えます（<see cref="AssertStepCurve"/>）。
    /// </summary>
    public sealed partial class DecalVerificationSceneTests
    {
        private bool previousAllowAsyncCompilation;
        private bool shaderCompilationStateSaved;
        private bool readResidentBeforeCapture;
        private bool drawIndependentFootprintMask;
        private bool useStandardCameraRenderRequest;
        private bool surfaceInputsPngOnly;

        [SetUp]
        public void UseSynchronousShaderCompilationForMeasurements()
        {
            previousAllowAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            shaderCompilationStateSaved = true;
            ShaderUtil.allowAsyncCompilation = false;
        }

        [TearDown]
        public void RestoreShaderCompilationState()
        {
            if (!shaderCompilationStateSaved) return;
            ShaderUtil.allowAsyncCompilation = previousAllowAsyncCompilation;
            shaderCompilationStateSaved = false;
        }

        private LightingVerificationCaptureService.Capture CaptureWithShaderDiagnostics(
            Camera camera, Renderer target, string directory, string stem, bool captureRendererMask = true)
        {
            Directory.CreateDirectory(directory);
            WriteShaderCaptureState(camera, target, directory, stem, "before");
            if (readResidentBeforeCapture && RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.BatchRendererGroup)
                File.WriteAllText(Path.Combine(directory, stem + "-predraw-resident.json"),
                    JsonUtility.ToJson(ReadBrgRebuildState(camera, target, "before-capture", true), true));
            LightingVerificationCaptureService.Capture captured = null;
            try
            {
                captured = surfaceInputsPngOnly
                    ? LightingVerificationCaptureService.CaptureHdrWithoutExrForTests(camera, target,
                        directory, stem, captureRendererMask, useStandardCameraRenderRequest)
                    : useStandardCameraRenderRequest
                        ? LightingVerificationCaptureService.CaptureHdrStandardRequest(camera, target, directory, stem,
                            captureRendererMask: captureRendererMask)
                        : LightingVerificationCaptureService.CaptureHdr(camera, target, directory, stem,
                            captureRendererMask: captureRendererMask);
                return captured;
            }
            finally
            {
                WriteShaderCaptureState(camera, target, directory, stem, "after", captured);
            }
        }

        private void WriteShaderCaptureState(Camera camera, Renderer target, string directory,
            string stem, string stage, LightingVerificationCaptureService.Capture captured = null)
        {
            var state = new ShaderCaptureState
            {
                stage = stage, cameraEntityId = EntityId.ToULong(camera.GetEntityId()).ToString(),
                captureRequest = useStandardCameraRenderRequest ? "StandardRequest" : "SingleCameraRequest",
                backend = RadialBatchRendererRegistry.Mode.ToString(),
                backendGeneration = RadialSceneBatchRendererService.BackendGeneration,
                editorAsyncCompilation = EditorSettings.asyncShaderCompilation,
                originalAllowAsyncCompilation = previousAllowAsyncCompilation,
                allowAsyncCompilation = ShaderUtil.allowAsyncCompilation,
                anythingCompiling = ShaderUtil.anythingCompiling,
                globalKeywords = Shader.enabledGlobalKeywords.Select(keyword => keyword.name).OrderBy(name => name).ToArray(),
                imageSignal = captured != null ? MeasureBrgImageSignal(captured) : null
            };
            var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(
                "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
            state.manifestAvailable = manifest != null;
            Material[] sources = target.sharedMaterials;
            for (int index = 0; index < sources.Length; index++)
            {
                Material source = sources[index];
                state.materials.Add(ReadMaterialShaderState("source-" + index, source));
                Material sidecar = null;
                if (manifest != null) manifest.TryResolve(source, out sidecar, out _);
                state.materials.Add(ReadMaterialShaderState("sidecar-" + index, sidecar));
            }
            // Projectorの生成Shader Graphも同じ実描画へ寄与するため、receiverとは別名で記録する。
            foreach (DecalProjector projector in target.gameObject.scene.GetRootGameObjects()
                         .SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)))
                if (projector.isActiveAndEnabled)
                    state.materials.Add(ReadMaterialShaderState("projector-" + projector.name, projector.material));
            File.WriteAllText(Path.Combine(directory, stem + "-shader-" + stage + ".json"),
                JsonUtility.ToJson(state, true));
        }

        private static MaterialShaderState ReadMaterialShaderState(string role, Material material)
        {
            var state = new MaterialShaderState { role = role, materialAvailable = material != null };
            if (material == null) return state;
            state.material = material.name;
            state.materialPath = AssetDatabase.GetAssetPath(material);
            state.keywords = material.enabledKeywords.Select(keyword => keyword.name).OrderBy(name => name).ToArray();
            Shader shader = material.shader;
            state.shaderAvailable = shader != null;
            if (shader == null) return state;
            state.shader = shader.name;
            state.shaderPath = AssetDatabase.GetAssetPath(shader);
            state.shaderSupported = shader.isSupported;
            state.shaderHasError = ShaderUtil.ShaderHasError(shader);
            state.messages = ShaderUtil.GetShaderMessages(shader)
                .Select(message => message.severity + ":" + message.file + ":" + message.line + ":" + message.message).ToArray();
            state.passNames = new string[material.passCount];
            state.passCompiled = new bool[material.passCount];
            for (int pass = 0; pass < material.passCount; pass++)
            {
                state.passNames[pass] = material.GetPassName(pass);
                state.passCompiled[pass] = ShaderUtil.IsPassCompiled(material, pass);
            }
            return state;
        }

        [Serializable]
        private sealed class ShaderCaptureState
        {
            public string stage, cameraEntityId, backend, captureRequest;
            public int backendGeneration;
            public bool editorAsyncCompilation, originalAllowAsyncCompilation, allowAsyncCompilation, anythingCompiling, manifestAvailable;
            public string[] globalKeywords;
            public BrgImageSignal imageSignal;
            public List<MaterialShaderState> materials = new();
        }

        [Serializable]
        private sealed class MaterialShaderState
        {
            public string role, material, materialPath, shader, shaderPath;
            public bool materialAvailable, shaderAvailable, shaderSupported, shaderHasError;
            public string[] keywords, messages, passNames;
            public bool[] passCompiled;
        }

        [Test]
        public void Build_PreservesDirtySceneAndLightmapBindings()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False, "Saved scenes are required for test restoration.");
            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            LightmapsMode originalMode = LightmapSettings.lightmapsMode;
            LightmapData[] originalMaps = LightmapSettings.lightmaps;
            string fixtureGuid = AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.ScenePath);
            string demoGuid = AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.DemoScenePath);
            Assert.That(fixtureGuid, Is.Not.Empty);
            Assert.That(demoGuid, Is.Not.Empty);
            // Builder自身が再生成/importするcheckerではなく、保存契約だけを測る既存の非生成資産を使います。
            Texture2D first = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/Scenes/Terminal/Art/Architechture/Textures/ConcreteFloor_03_T_A.png");
            Texture2D second = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/Scenes/Terminal/Art/Architechture/Textures/ConcreteFloor_04_T_A.png");
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            Assert.That(first != second, Is.True);
            var expectedMaps = new[]
            {
                new LightmapData { lightmapColor = first, lightmapDir = second, shadowMask = first },
                new LightmapData { lightmapColor = second, lightmapDir = first, shadowMask = second }
            };
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBuildLightmapRestore",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")));
            Directory.CreateDirectory(directory);
            var report = new BuildLightmapRestoreReport { fixtureGuidBefore = fixtureGuid, demoGuidBefore = demoGuid };
            string witnessPath = null;
            string testFolder = null;
            string[] destinations = null;
            try
            {
                string temporaryParent = DecalVerificationSceneBuilder.TestSceneFolderParent;
                if (!AssetDatabase.IsValidFolder(temporaryParent))
                    AssetDatabase.CreateFolder("Assets/Developer/Tests", "Temp");
                string folderName = DecalVerificationSceneBuilder.TestSceneFolderPrefix + Guid.NewGuid().ToString("N");
                string expectedFolder = temporaryParent + "/" + folderName;
                Assert.That(AssetDatabase.IsValidFolder(expectedFolder), Is.False);
                testFolder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(temporaryParent, folderName));
                Assert.That(testFolder, Is.EqualTo(expectedFolder));
                destinations = new[] { testFolder + "/Decal.unity", testFolder + "/DecalOctaveDemo.unity" };
                report.generatedPaths = destinations;

                // 元のユーザーSceneはcleanを要求して退避し、試験所有のSceneだけを保存します。
                Scene witnessScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var witness = new GameObject("Unsaved lightmap restoration witness");
                witness.AddComponent<RadialSceneBatchRendererExclusion>();
                MeshRenderer renderer = witness.AddComponent<MeshRenderer>();
                EditorSceneManager.MarkSceneDirty(witnessScene);
                string[] guardedPaths =
                {
                    DecalVerificationSceneBuilder.ScenePath,
                    DecalVerificationSceneBuilder.DemoScenePath,
                    DecalVerificationSceneBuilder.CheckerTexturePath,
                    DecalVerificationSceneBuilder.CheckerMaterialPath,
                    DecalVerificationSceneBuilder.SurfaceCheckerMaterialPath,
                    DecalVerificationSceneBuilder.SurfaceCheckerTexturePath,
                    DecalVerificationSceneBuilder.NormalCheckerMaterialPath,
                    DecalVerificationSceneBuilder.AlphaCheckerMaterialPath,
                    DecalVerificationSceneBuilder.LightmapCheckerMaterialPath,
                    DecalVerificationSceneBuilder.LightmapCheckerTexturePath,
                    DecalVerificationSceneBuilder.TerminalCheckerMaterialPath,
                    DecalVerificationSceneBuilder.TerminalCheckerTexturePath,
                    DecalVerificationSceneBuilder.TerminalCheckerMaskTexturePath,
                    DecalVerificationSceneBuilder.TerminalCheckerRadialMaterialPath,
                    DecalVerificationSceneBuilder.TerminalCheckerRadialShaderPath,
                    RenderingRegressionSceneBuilder.Generated + "/Materials/DecalMarker_Source.mat",
                };
                byte[][] guardedBytes = guardedPaths.Select(path => File.Exists(path) ? File.ReadAllBytes(path) : null).ToArray();
                string[] guardedGuids = guardedPaths.Select(path => AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets)).ToArray();

                InvalidOperationException refusal = Assert.Throws<InvalidOperationException>(
                    () => DecalVerificationSceneBuilder.BuildTestScenes(testFolder));
                StringAssert.Contains("untitled", refusal.Message);
                report.untitledRefusal = refusal.Message;
                AssertGuardedAssetsUnchanged();
                Assert.That(destinations.Any(File.Exists), Is.False,
                    "Untitled scene refusal must happen before any output is saved.");
                report.untitledGuardPreservedAssets = true;
                Assert.That(witness != null && witness.scene == witnessScene && witnessScene.isDirty, Is.True);
                witnessPath = testFolder + "/DecalLightmapWitness.unity";
                Assert.That(EditorSceneManager.SaveScene(witnessScene, witnessPath), Is.True);
                report.witnessPath = witnessPath;
                report.witnessGuidBefore = AssetDatabase.AssetPathToGUID(witnessPath);
                byte[] witnessSavedBytes = File.ReadAllBytes(witnessPath);
                foreach (string destination in destinations)
                    Assert.That(AssetDatabase.CopyAsset(witnessPath, destination), Is.True, destination);
                report.generatedGuidsBefore = destinations.Select(path => AssetDatabase.AssetPathToGUID(path)).ToArray();
                CollectionAssert.AllItemsAreUnique(new[] { fixtureGuid, demoGuid, report.witnessGuidBefore }
                    .Concat(report.generatedGuidsBefore).ToArray());
                Assert.That(report.generatedGuidsBefore.All(guid => !string.IsNullOrEmpty(guid)), Is.True);
                // 加算可能な保存済みSceneへ未保存の変更を加え、Builderがreload/dirtyclearしないことを検査します。
                witness.transform.localPosition = new Vector3(.125f, .25f, .5f);
                Vector4 scaleOffset = new Vector4(.3f, .4f, .1f, .2f);
                LightmapSettings.lightmapsMode = LightmapsMode.CombinedDirectional;
                LightmapSettings.lightmaps = expectedMaps;
                renderer.lightmapIndex = 1;
                renderer.lightmapScaleOffset = scaleOffset;
                EditorSceneManager.MarkSceneDirty(witnessScene);
                SceneHandle handle = witnessScene.handle;
                report.before = ReadBuildLightmapState(witnessScene, witness, renderer);
                try { report.buildResult = DecalVerificationSceneBuilder.BuildTestScenes(testFolder); }
                finally
                {
                    report.after = ReadBuildLightmapState(witnessScene, witness, renderer);
                    report.fixtureGuidAfter = AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.ScenePath);
                    report.demoGuidAfter = AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.DemoScenePath);
                    report.generatedGuidsAfter = destinations.Select(path => AssetDatabase.AssetPathToGUID(path)).ToArray();
                    report.witnessGuidAfter = AssetDatabase.AssetPathToGUID(witnessPath);
                }
                Assert.That(witnessScene.IsValid() && witnessScene.isLoaded, Is.True, "The original dirty scene must not be reloaded.");
                Assert.That(witnessScene.handle, Is.EqualTo(handle));
                Assert.That(SceneManager.GetActiveScene().handle, Is.EqualTo(handle));
                Assert.That(witnessScene.isDirty, Is.True, "The builder must not clear unsaved scene edits.");
                Assert.That(witness != null && witness.scene.handle == handle, Is.True);
                Assert.That(witnessScene.GetRootGameObjects().Single(), Is.SameAs(witness));
                Assert.That(witness.transform.localPosition, Is.EqualTo(new Vector3(.125f, .25f, .5f)));
                Assert.That(renderer.lightmapIndex, Is.EqualTo(1));
                Assert.That(renderer.lightmapScaleOffset, Is.EqualTo(scaleOffset));
                Assert.That(LightmapSettings.lightmapsMode, Is.EqualTo(LightmapsMode.CombinedDirectional));
                LightmapData[] actualMaps = LightmapSettings.lightmaps;
                Assert.That(actualMaps.Length, Is.EqualTo(expectedMaps.Length), "Additive generation must not discard the active lightmap array.");
                report.colorClrReferencesSame = actualMaps.Select((map, index) => ReferenceEquals(map.lightmapColor, expectedMaps[index].lightmapColor)).ToArray();
                report.directionClrReferencesSame = actualMaps.Select((map, index) => ReferenceEquals(map.lightmapDir, expectedMaps[index].lightmapDir)).ToArray();
                report.shadowMaskClrReferencesSame = actualMaps.Select((map, index) => ReferenceEquals(map.shadowMask, expectedMaps[index].shadowMask)).ToArray();
                for (int index = 0; index < expectedMaps.Length; index++)
                {
                    // Unity資産の同一性はnative Entityと永続GUID/local IDで測り、CLR wrapperの同一性は診断値に留めます。
                    Assert.That(actualMaps[index].lightmapColor == expectedMaps[index].lightmapColor, Is.True, "Color map Unity object " + index);
                    Assert.That(actualMaps[index].lightmapDir == expectedMaps[index].lightmapDir, Is.True, "Directional map Unity object " + index);
                    Assert.That(actualMaps[index].shadowMask == expectedMaps[index].shadowMask, Is.True, "Shadow mask Unity object " + index);
                    AssertLightmapTextureIdentity(report.before.colorIdentities[index], report.after.colorIdentities[index], "Color map " + index);
                    AssertLightmapTextureIdentity(report.before.directionIdentities[index], report.after.directionIdentities[index], "Directional map " + index);
                    AssertLightmapTextureIdentity(report.before.shadowMaskIdentities[index], report.after.shadowMaskIdentities[index], "Shadow mask " + index);
                }
                Assert.That(report.fixtureGuidAfter, Is.EqualTo(fixtureGuid));
                Assert.That(report.demoGuidAfter, Is.EqualTo(demoGuid));
                Assert.That(report.witnessGuidAfter, Is.EqualTo(report.witnessGuidBefore).And.Not.Empty);
                CollectionAssert.AreEqual(witnessSavedBytes, File.ReadAllBytes(witnessPath));
                CollectionAssert.AreEqual(report.generatedGuidsBefore, report.generatedGuidsAfter);
                foreach (string destination in destinations)
                    Assert.That(File.ReadAllBytes(destination).SequenceEqual(witnessSavedBytes), Is.False, destination);
                AssertGuardedAssetsUnchanged();
                report.originalAssetsUnchanged = true;
                report.passed = true;

                void AssertGuardedAssetsUnchanged()
                {
                    for (int index = 0; index < guardedPaths.Length; index++)
                    {
                        string path = guardedPaths[index];
                        byte[] original = guardedBytes[index];
                        Assert.That(File.Exists(path), Is.EqualTo(original != null), path);
                        if (original != null) CollectionAssert.AreEqual(original, File.ReadAllBytes(path), path);
                        Assert.That(AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets),
                            Is.EqualTo(guardedGuids[index]), path);
                    }
                }
            }
            finally
            {
                try
                {
                    if (originalSetup.Length > 0 && originalSetup.Any(item => item.isLoaded && item.isActive))
                        EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                    else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                finally
                {
                    LightmapSettings.lightmapsMode = originalMode;
                    LightmapSettings.lightmaps = originalMaps;
                    try
                    {
                        if (!string.IsNullOrEmpty(testFolder))
                        {
                            for (int index = 0; index < SceneManager.sceneCount; index++)
                            {
                                Scene remaining = SceneManager.GetSceneAt(index);
                                if (remaining.isLoaded && remaining.path.StartsWith(testFolder + "/", StringComparison.Ordinal))
                                    throw new InvalidOperationException("The test Scene is still loaded: " + remaining.path);
                            }
                            report.witnessAssetDeleted = AssetDatabase.DeleteAsset(testFolder);
                            Assert.That(report.witnessAssetDeleted, Is.True, "Could not remove the test-owned Scene folder.");
                        }
                    }
                    catch { report.passed = false; throw; }
                    finally
                    {
                        File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(report, true));
                        TestContext.WriteLine(directory);
                    }
                }
            }
        }

        private static BuildLightmapState ReadBuildLightmapState(Scene scene, GameObject witness, Renderer renderer)
        {
            LightmapData[] maps = LightmapSettings.lightmaps;
            return new BuildLightmapState
            {
                sceneHandle = scene.IsValid() ? scene.handle.GetRawData().ToString() : "invalid",
                activeSceneHandle = SceneManager.GetActiveScene().handle.GetRawData().ToString(),
                sceneLoaded = scene.IsValid() && scene.isLoaded,
                sceneDirty = scene.IsValid() && scene.isDirty,
                witnessAlive = witness != null, rendererAlive = renderer != null,
                rendererLightmapIndex = renderer != null ? renderer.lightmapIndex : -1,
                rendererScaleOffset = renderer != null ? renderer.lightmapScaleOffset : default,
                lightmapsMode = LightmapSettings.lightmapsMode.ToString(), lightmapCount = maps.Length,
                colors = maps.Select(map => map == null ? "<null-slot>" : AssetDatabase.GetAssetPath(map.lightmapColor)).ToArray(),
                directions = maps.Select(map => map == null ? "<null-slot>" : AssetDatabase.GetAssetPath(map.lightmapDir)).ToArray(),
                shadowMasks = maps.Select(map => map == null ? "<null-slot>" : AssetDatabase.GetAssetPath(map.shadowMask)).ToArray(),
                colorIdentities = maps.Select(map => ReadLightmapTextureIdentity(map?.lightmapColor)).ToArray(),
                directionIdentities = maps.Select(map => ReadLightmapTextureIdentity(map?.lightmapDir)).ToArray(),
                shadowMaskIdentities = maps.Select(map => ReadLightmapTextureIdentity(map?.shadowMask)).ToArray()
            };
        }

        private static LightmapTextureIdentity ReadLightmapTextureIdentity(Texture texture)
        {
            var identity = new LightmapTextureIdentity { present = texture != null };
            if (texture == null) return identity;
            identity.entityId = EntityId.ToULong(texture.GetEntityId()).ToString();
            identity.assetPath = AssetDatabase.GetAssetPath(texture);
            identity.hasPersistentId = AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string guid, out long localId);
            identity.guid = guid;
            identity.localFileId = localId.ToString();
            identity.assetBytesSha256 = HashLightmapAssetBytes(identity.assetPath);
            identity.metaBytesSha256 = HashLightmapAssetBytes(identity.assetPath + ".meta");
            return identity;
        }

        private static string HashLightmapAssetBytes(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "<missing>";
            using var hash = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty);
        }

        private static void AssertLightmapTextureIdentity(LightmapTextureIdentity before, LightmapTextureIdentity after, string role)
        {
            Assert.That(before.present && after.present && before.hasPersistentId && after.hasPersistentId, Is.True, role);
            Assert.That(after.entityId, Is.EqualTo(before.entityId), role + " native EntityId");
            Assert.That(after.assetPath, Is.EqualTo(before.assetPath), role + " asset path");
            Assert.That(after.guid, Is.EqualTo(before.guid).And.Not.Empty, role + " GUID");
            Assert.That(after.localFileId, Is.EqualTo(before.localFileId), role + " local file ID");
            Assert.That(before.assetBytesSha256, Is.Not.EqualTo("<missing>"), role);
            Assert.That(before.metaBytesSha256, Is.Not.EqualTo("<missing>"), role);
            Assert.That(after.assetBytesSha256, Is.EqualTo(before.assetBytesSha256), role + " source bytes");
            Assert.That(after.metaBytesSha256, Is.EqualTo(before.metaBytesSha256), role + " meta bytes");
        }

        [Serializable]
        private sealed class LightmapTextureIdentity
        {
            public bool present, hasPersistentId;
            public string entityId, assetPath, guid, localFileId, assetBytesSha256, metaBytesSha256;
        }

        [Serializable]
        private sealed class BuildLightmapRestoreReport
        {
            public bool passed, witnessAssetDeleted, untitledGuardPreservedAssets, originalAssetsUnchanged;
            public string buildResult, fixtureGuidBefore, fixtureGuidAfter, demoGuidBefore, demoGuidAfter, witnessPath, untitledRefusal;
            public string witnessGuidBefore, witnessGuidAfter;
            public string[] generatedPaths, generatedGuidsBefore, generatedGuidsAfter;
            public BuildLightmapState before, after;
            public bool[] colorClrReferencesSame, directionClrReferencesSame, shadowMaskClrReferencesSame;
        }

        [Serializable]
        private sealed class BuildLightmapState
        {
            public int rendererLightmapIndex, lightmapCount;
            public bool sceneLoaded, sceneDirty, witnessAlive, rendererAlive;
            public Vector4 rendererScaleOffset;
            public string sceneHandle, activeSceneHandle, lightmapsMode;
            public string[] colors, directions, shadowMasks;
            public LightmapTextureIdentity[] colorIdentities, directionIdentities, shadowMaskIdentities;
        }

        [Test]
        public void Scene_HasOpaquePointFilteredChecker()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(DecalVerificationSceneBuilder.ScenePath), Is.Not.Null);
            Texture2D checker = AssetDatabase.LoadAssetAtPath<Texture2D>(DecalVerificationSceneBuilder.CheckerTexturePath);
            Assert.That(checker, Is.Not.Null);
            Assert.That(checker.width, Is.EqualTo(64));
            Assert.That(checker.height, Is.EqualTo(64));
            Assert.That(checker.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(checker.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            Assert.That(checker.mipmapCount, Is.EqualTo(1));
            Color[] pixels = checker.GetPixels();
            Assert.That(pixels.All(pixel => pixel.a == 1f), Is.True);
            Assert.That(pixels.Count(IsCyan), Is.EqualTo(2048));
            Assert.That(pixels.Count(IsMagenta), Is.EqualTo(2048));
            Texture2D surface = AssetDatabase.LoadAssetAtPath<Texture2D>(
                DecalVerificationSceneBuilder.SurfaceCheckerTexturePath);
            Assert.That(surface, Is.Not.Null);
            Assert.That(surface.width, Is.EqualTo(64));
            Assert.That(surface.height, Is.EqualTo(64));
            Assert.That(surface.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(surface.mipmapCount, Is.EqualTo(1));
            Assert.That(surface.GetPixels().Count(IsRed), Is.EqualTo(2048));
            Assert.That(surface.GetPixels().Count(IsGreen), Is.EqualTo(2048));
        }

        [Test]
        public void TerminalGraphChecker_HasOpaqueCoarseColorsAndOriginalGraphConversion()
        {
            // Radial版の写しはSceneが参照しない（追跡しない生成物）ので先に用意する。用意するとTextureが読み込み直されるため、
            // 以降の同一性の検査に使うTextureは、その後に読み込む。
            Material radial = DecalVerificationSceneBuilder.EnsureTerminalCheckerRadialMaterial();
            Texture2D checker = AssetDatabase.LoadAssetAtPath<Texture2D>(DecalVerificationSceneBuilder.TerminalCheckerTexturePath);
            Assert.That(checker, Is.Not.Null);
            Assert.That(checker.width, Is.EqualTo(16));
            Assert.That(checker.height, Is.EqualTo(16));
            Assert.That(checker.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(checker.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            Assert.That(checker.mipmapCount, Is.EqualTo(1));
            Color32[] pixels = checker.GetPixels32();
            Assert.That(pixels.All(pixel => pixel.a == 255), Is.True);
            Assert.That(pixels.Count(pixel => pixel.Equals(new Color32(255, 112, 0, 255))), Is.EqualTo(128));
            Assert.That(pixels.Count(pixel => pixel.Equals(new Color32(0, 80, 255, 255))), Is.EqualTo(128));
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                Assert.That(pixels[y * 16 + x], Is.EqualTo(((x + y) & 1) == 0
                    ? new Color32(255, 112, 0, 255) : new Color32(0, 80, 255, 255)), "Coarse checker cell parity");
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(DecalVerificationSceneBuilder.TerminalCheckerMaskTexturePath);
            Assert.That(mask, Is.Not.Null);
            Assert.That(mask.width, Is.EqualTo(1));
            Assert.That(mask.height, Is.EqualTo(1));
            Assert.That(mask.GetPixels32().Single(), Is.EqualTo(new Color32(0, 255, 0, 0)));
            Material source = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.TerminalCheckerMaterialPath);
            Assert.That(source, Is.Not.Null);
            Assert.That(radial, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(source.shader), Is.EqualTo(DecalVerificationSceneBuilder.TerminalGraphPath));
            Assert.That(AssetDatabase.GetAssetPath(radial.shader), Is.EqualTo(DecalVerificationSceneBuilder.TerminalCheckerRadialShaderPath));
            Assert.That(radial.shader, Is.Not.SameAs(source.shader));
            foreach (Material material in new[] { source, radial })
            {
                Assert.That(ShaderUtil.ShaderHasError(material.shader), Is.False);
                Assert.That(material.shader.GetPropertyType(material.shader.FindPropertyIndex("_BaseMap")), Is.EqualTo(ShaderPropertyType.Texture));
                Assert.That(material.shader.GetPropertyType(material.shader.FindPropertyIndex("_MaskMap")), Is.EqualTo(ShaderPropertyType.Texture));
                Assert.That(material.shader.GetPropertyType(material.shader.FindPropertyIndex("_Color")), Is.EqualTo(ShaderPropertyType.Color));
                Assert.That(material.GetTexture("_BaseMap"), Is.SameAs(checker));
                Assert.That(material.GetTextureScale("_BaseMap"), Is.EqualTo(Vector2.one));
                Assert.That(material.GetTextureOffset("_BaseMap"), Is.EqualTo(Vector2.zero));
                Assert.That(material.GetColor("_Color"), Is.EqualTo(Color.white));
                Assert.That(material.GetTexture("_MaskMap"), Is.SameAs(mask));
                Assert.That(material.FindPass("DBufferProjector"), Is.GreaterThanOrEqualTo(0));
            }
            CollectionAssert.AreEqual(Enumerable.Range(0, source.passCount).Select(source.GetPassName),
                Enumerable.Range(0, radial.passCount).Select(radial.GetPassName));
            string convertedGraph = File.ReadAllText(AssetDatabase.GetAssetPath(radial.shader));
            StringAssert.Contains("RadialPreserveDecalAlpha", convertedGraph);
            StringAssert.DoesNotContain("RadialPreserveDecalAlpha", File.ReadAllText(DecalVerificationSceneBuilder.TerminalGraphPath));
            // 既存64分割fixtureの契約も残し、目視用の生成で置き換わっていないことを確認します。
            Scene_HasOpaquePointFilteredChecker();
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(DecalVerificationSceneBuilder.DemoScenePath), Is.Not.Null);
            string fixtureGuid = AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.ScenePath);
            string demoGuid = AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.DemoScenePath);
            Assert.That(fixtureGuid, Is.Not.Empty);
            Assert.That(demoGuid, Is.Not.Empty.And.Not.EqualTo(fixtureGuid), "Human demo and GPU fixture must remain distinct assets.");
            // 保存するSceneは元のMaterialだけを参照する（Radial版の写しは追跡しない生成物）。
            CollectionAssert.Contains(AssetDatabase.GetDependencies(DecalVerificationSceneBuilder.DemoScenePath, false),
                DecalVerificationSceneBuilder.TerminalCheckerMaterialPath, "Saved demo must reference the Terminal checker source material.");
            CollectionAssert.DoesNotContain(AssetDatabase.GetDependencies(DecalVerificationSceneBuilder.DemoScenePath, false),
                DecalVerificationSceneBuilder.TerminalCheckerRadialMaterialPath, "Saved scenes must not reference generated Radial copies.");
            CollectionAssert.DoesNotContain(AssetDatabase.GetDependencies(DecalVerificationSceneBuilder.ScenePath, false),
                DecalVerificationSceneBuilder.TerminalCheckerMaterialPath, "The fixed GPU fixture must not acquire the human demo material.");
        }

        [UnityTest]
        public IEnumerator TerminalGraphChecker_RemainsFixed_WithUnconvertedNegativeControl_ForwardPlusBrgTerminal()
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False, "Saved scenes are required for restoration.");
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            // Radial で描いて比べるので、SSAO も Radial 対応の生成物で描く。URP 原本のままだと、縮尺を変えるたびに床の明るさが変わる。
            using var ssao = RadialSsaoConnection.Acquire();
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalTerminalGraphChecker",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")));
            Directory.CreateDirectory(directory);
            var captures = new List<LightingVerificationCaptureService.Capture>();
            var report = new TerminalCheckerReport
            {
                sourceGraph = DecalVerificationSceneBuilder.TerminalGraphPath,
                captureProtocol = "One SingleCameraRequest after one yielded Editor update per state; no independent draw until all seven main captures. Not natural GameView RT readback.",
                negativeControlStatus = "inconclusive-not-accepted",
                scope = "Dedicated fixture / ForwardPlus / BRG / Terminal translation; not all Terminal projectors. Unconverted Graph is intentionally unsupported."
            };
            try
            {
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは元のMaterialです。Radial版の写しへ差し替えて測ります（Sceneは保存しません）。
                DecalVerificationSceneBuilder.UseRadialCopies(scene);
                string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                DecalProjector projector = Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName);
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    Assert.That(root.TryGetComponent(out Omni.Logical.Transform logical), Is.True);
                    Assert.That(Omni.Logical.Vector3.TryFromFloat3(root.transform.position + new Vector3(74f, 364f, -2419f),
                        out var logicalPosition), Is.True);
                    logical.LocalPosition = logicalPosition;
                    logical.SyncUnityTransform();
                }
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera, RenderingRegressionRenderingMode.ForwardPlus,
                    out string reason), Is.True, reason);
                report.technique = ObserveDecalTechnique(camera, RenderingRegressionRenderingMode.ForwardPlus, out _, out _);
                camera.enabled = true;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                Material converted = DecalVerificationSceneBuilder.EnsureTerminalCheckerRadialMaterial();
                Material unconverted = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.TerminalCheckerMaterialPath);
                Assert.That(converted, Is.Not.Null);
                Assert.That(unconverted, Is.Not.Null);
                report.convertedShader = AssetDatabase.GetAssetPath(converted.shader);
                report.unconvertedShader = AssetDatabase.GetAssetPath(unconverted.shader);
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                Assert.That(RadialSceneBatchRendererService.IsActive, Is.True, preparation);
                // 基準の世代は、設定時の再構築が落ち着いてから読む（読んだ後の最初の段で世代が動くのを避ける）。
                for (int settle = 0; settle < 8; settle++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                int generation = RadialSceneBatchRendererService.BackendGeneration;
                string cameraId = EntityId.ToULong(camera.GetEntityId()).ToString();
                float[] steps = { .01f, 1f, .01f, .01f, 1f, .01f, .01f };
                string[] stems =
                {
                    "converted-0p01", "converted-1", "converted-return-0p01",
                    "unconverted-negative-0p01", "unconverted-negative-1", "unconverted-negative-return-0p01",
                    "converted-restored-0p01"
                };
                for (int index = 0; index < steps.Length; index++)
                {
                    bool negative = index >= 3 && index <= 5;
                    Material expectedMaterial = negative ? unconverted : converted;
                    projector.material = expectedMaterial;
                    radial.SetViewScale(1f / (steps[index]));
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                    Assert.That(projector.material, Is.SameAs(expectedMaterial));
                    Assert.That(RadialSceneBatchRendererService.BackendGeneration, Is.EqualTo(generation),
                        "A yielded state change must not silently switch the measured BRG generation.");
                    Assert.That(EntityId.ToULong(camera.GetEntityId()).ToString(), Is.EqualTo(cameraId));
                    int frameBefore = Time.frameCount;
                    int renderedBefore = Time.renderedFrameCount;
                    var capture = CaptureWithShaderDiagnostics(camera, receiver, directory, stems[index], captureRendererMask: false);
                    captures.Add(capture);
                    var frame = ReadTerminalCheckerFrame(camera, receiver, capture, stems[index]);
                    frame.frameBeforeCapture = frameBefore;
                    frame.renderedFrameBeforeCapture = renderedBefore;
                    report.frames.Add(frame);
                    Assert.That(frame.backendGeneration, Is.EqualTo(generation));
                    Assert.That(frame.brgActive && frame.receiverSuppressed && frame.hasCulling && frame.visible > 0 && frame.commands > 0, Is.True);
                    Assert.That(frame.cameraType, Is.EqualTo(CameraType.Game.ToString()));
                    Assert.That(capture.HasRadialSnapshot && capture.RadialActive, Is.True);
                    AssertStepCurve(capture, steps[index]);
                    Assert.That(Vector3.Distance(capture.CameraPosition, new Vector3(74f, 372f, -2428f)), Is.LessThan(1e-4f));
                    Assert.That(capture.RadialGpuFrame.Log2ViewScale,
                        Is.EqualTo(captures[Array.IndexOf(steps, steps[index])].RadialGpuFrame.Log2ViewScale),
                        "Logical view scale M must not feed back from a temporary projection.");
                    Assert.That(capture.CameraPosition, Is.EqualTo(captures[0].CameraPosition));
                    Assert.That(capture.ViewMatrix, Is.EqualTo(captures[0].ViewMatrix));
                    Assert.That(capture.RadialEyeAtWarpCenter, Is.EqualTo(captures[0].RadialEyeAtWarpCenter));
                }
                // 全本描画を保存した後だけ、各frameの保存packet/URP行列から対象IDを得ます。
                // 非clear深度も別途要求し、独立IDだけ描けた背景一致を合格にしません。
                for (int index = 0; index < captures.Count; index++)
                {
                    FillDeferredTerminalMask(camera, receiver, captures[index], directory, stems[index]);
                }
                // Native固定枠はID内でも床色ではない。最初の画像だけから色評価域を固定し、
                // 以後の欠落に合わせて画素を減らさない。実depthは引き続き全ID interiorで検査します。
                bool[] fixedColorMask = new bool[captures[0].Mask.Length];
                for (int y = 4; y < captures[0].Height - 4; y++)
                for (int x = 4; x < captures[0].Width - 4; x++)
                {
                    if (!Interior(captures[0].Mask, captures[0].Width, x, y)) continue;
                    report.baselineIdInteriorPixels++;
                    int pixel = y * captures[0].Width + x;
                    Color color = captures[0].Pixels[pixel];
                    fixedColorMask[pixel] = IsRed(color) || IsGreen(color) || IsOrange(color) || IsBlue(color);
                    if (fixedColorMask[pixel]) report.fixedColorEvaluationPixels++;
                }
                report.excludedBaselineNonColorPixels = report.baselineIdInteriorPixels - report.fixedColorEvaluationPixels;
                Assert.That(report.fixedColorEvaluationPixels, Is.GreaterThanOrEqualTo(4096));
                for (int index = 0; index < captures.Count; index++)
                    MeasureTerminalCheckerFrame(captures[index], report.frames[index], fixedColorMask, report.fixedColorEvaluationPixels);
                report.converted = new[]
                {
                    Compare(captures[0], captures[1], "converted-0p01-to-1", true),
                    Compare(captures[0], captures[2], "converted-return", true)
                };
                report.convertedRestoration = Compare(captures[0], captures[6], "converted-after-negative-restored", true);
                report.unconvertedNegativeControl = new[]
                {
                    Compare(captures[3], captures[4], "unconverted-negative-0p01-to-1", true),
                    Compare(captures[3], captures[5], "unconverted-negative-return", true)
                };
                report.actualFloorDrawnEveryFrame = report.frames.All(frame =>
                    frame.maskInteriorPixels >= 4096 && frame.actualDepthFraction >= .99f);
                report.negativeControlVisible = report.unconvertedNegativeControl.All(HasVisibleCheckerReference);
                report.negativeControlDriftDetected = report.negativeControlVisible &&
                    !report.unconvertedNegativeControl[0].passed && report.unconvertedNegativeControl[1].passed &&
                    (report.unconvertedNegativeControl[0].changedColorFraction > .005f ||
                        report.unconvertedNegativeControl[0].rgbErrorP95 > .05f);
                report.negativeControlProjectionAbsent = report.frames.Skip(3).Take(3).All(TerminalProjectionAbsent);
                Comparison partialReturn = report.unconvertedNegativeControl[1];
                if (TerminalProjectionAbsent(report.frames[4]) &&
                    report.frames[3].orangePixels > 0 && report.frames[3].bluePixels > 0 &&
                    report.frames[3].orangePixels == report.frames[5].orangePixels &&
                    report.frames[3].bluePixels == report.frames[5].bluePixels &&
                    partialReturn.measuredPixels > 0 && partialReturn.maskCoverageAreaRatio >= .99f &&
                    partialReturn.changedColorFraction == 0f && partialReturn.rgbErrorP95 == 0f)
                {
                    // 中間の尺度で投影が消えた画像を、同じ尺度で Projector 本体を外した床と照合します。
                    bool projectorWasEnabled = projector.enabled;
                    try
                    {
                        projector.enabled = false;
                        radial.SetViewScale(1f);
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                        const string controlStem = "negative-dropout-projector-disabled";
                        using var floor = CaptureWithShaderDiagnostics(camera, receiver, directory, controlStem, captureRendererMask: false);
                        AssertStepCurve(floor, 1f);
                        Assert.That(floor.ViewMatrix, Is.EqualTo(captures[4].ViewMatrix));
                        FillDeferredTerminalMask(camera, receiver, floor, directory, controlStem);
                        var control = ReadTerminalCheckerFrame(camera, receiver, floor, controlStem);
                        MeasureTerminalCheckerFrame(floor, control, fixedColorMask, report.fixedColorEvaluationPixels);
                        report.negativeProjectionOffControl = control;
                        Assert.That(TerminalProjectionAbsent(control) && control.brgActive && control.receiverSuppressed &&
                            control.hasCulling && control.visible > 0 && control.commands > 0, Is.True);
                        report.negativeFloorStepComparison = CompareSurface(floor, captures[4]);
                        report.negativeControlReversibleDropout = true;
                    }
                    finally
                    {
                        projector.enabled = projectorWasEnabled;
                    }
                }
                report.negativeControlStatus = report.negativeControlDriftDetected ? "visible-reversible-projection-drift" :
                    report.negativeControlProjectionAbsent ? "projection-absent-with-real-floor-not-old-slip-reproduction" :
                    report.negativeControlReversibleDropout ? "reversible-partial-projection-dropout-with-real-floor" :
                    "inconclusive-not-accepted";
                // 未変換Graphが見えない場合、色判定のゼロ差ではなく下地の実checkerと復帰を対照にします。
                if (report.negativeControlProjectionAbsent)
                {
                    report.negativeFloorStepComparison = CompareSurface(captures[3], captures[4]);
                    report.negativeFloorReturnComparison = CompareSurface(captures[3], captures[5]);
                }
                Assert.That(report.actualFloorDrawnEveryFrame, Is.True, "The opaque floor must really be drawn in all seven frames: " + directory);
                Assert.That(report.converted.All(result => result.passed) && report.convertedRestoration.passed, Is.True,
                    "Converted Terminal checker drift, missing draw or failed restoration: " + directory);
                Assert.That(report.negativeControlDriftDetected || report.negativeControlProjectionAbsent ||
                    report.negativeControlReversibleDropout, Is.True,
                    "Unsupported negative control must show reversible projection drift or verified projection-only absence, not a missing BRG floor: " + directory);
                report.passed = true;
            }
            finally
            {
                try
                {
                    foreach (var capture in captures) capture.Dispose();
                    File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(report, true));
                    TestContext.WriteLine(directory);
                }
                finally
                {
                    RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                    try
                    {
                        if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive)) EditorSceneManager.RestoreSceneManagerSetup(setup);
                        else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    }
                    finally
                    {
                        RadialSceneBatchRendererService.SetMode(previousBackend);
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                    }
                }
            }
        }

        private static bool TerminalProjectionAbsent(TerminalCheckerFrame frame) =>
            frame.actualDepthFraction >= .99f && frame.orangePixels == 0 && frame.bluePixels == 0 &&
            frame.redPixels > 1024 && frame.greenPixels > 1024 &&
            (float)(frame.redPixels + frame.greenPixels) / Math.Max(1, frame.fixedColorEvaluationPixels) >= .99f;

        private static TerminalCheckerFrame ReadTerminalCheckerFrame(Camera camera, Renderer receiver,
            LightingVerificationCaptureService.Capture capture, string stem)
        {
            object[] culling = { RadialBatchViewKey.FromCamera(camera), 0, 0, 0 };
            bool hasCulling = (bool)InvokeBrgDiagnostic("TryGetCameraCullingDiagnosticsForView", culling);
            return new TerminalCheckerFrame
            {
                stem = stem, cameraEntityId = EntityId.ToULong(camera.GetEntityId()).ToString(),
                cameraType = camera.cameraType.ToString(), frameAfterCapture = Time.frameCount,
                renderedFrameAfterCapture = Time.renderedFrameCount, editorTime = EditorApplication.timeSinceStartup,
                backendGeneration = RadialSceneBatchRendererService.BackendGeneration,
                brgActive = RadialSceneBatchRendererService.IsActive, receiverSuppressed = receiver.forceRenderingOff,
                hasCulling = hasCulling, cullingSequence = (int)culling[1], visible = (int)culling[2], commands = (int)culling[3],
                packets = (string)ReadBrgDiagnostic("CameraPacketDiagnosticsForBackend"),
                drawCommands = (string)InvokeBrgDiagnostic("DrawCommandDiagnosticsForBackend", new object[] { RadialBatchViewKey.FromCamera(camera) }),
                octaveStep = Omni.RadialSettings.RadialScale, log2ViewScale = capture.RadialGpuFrame.Log2ViewScale,
                imageSignal = MeasureBrgImageSignal(capture)
            };
        }

        private static void FillDeferredTerminalMask(Camera camera, Renderer receiver,
            LightingVerificationCaptureService.Capture capture, string directory, string stem)
        {
            Material material = receiver.sharedMaterial;
            int pass = material.FindPass("ScenePickingPass");
            Assert.That(pass, Is.GreaterThanOrEqualTo(0));
            var target = new RenderTexture(capture.Width, capture.Height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Linear) { name = "Deferred Terminal checker ID" };
            var texture = new Texture2D(capture.Width, capture.Height, TextureFormat.RGBA32, false, true);
            var command = new CommandBuffer { name = "Deferred Terminal checker ID" };
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                Assert.That(target.Create(), Is.True);
                command.SetRenderTarget(target);
                command.ClearRenderTarget(true, true, Color.clear);
                using (var scope = new LightingVerificationCaptureService.CapturedSurfaceDrawScope(command, camera, capture))
                    scope.Draw(receiver, material, 0, pass, Vector4.one);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, capture.Width, capture.Height), 0, 0, false);
                texture.Apply(false, false);
                Color32[] pixels = texture.GetPixels32();
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color32 pixel = pixels[index];
                    capture.Mask[index] = pixel.r > 127 || pixel.g > 127 || pixel.b > 127 || pixel.a > 127;
                }
                File.WriteAllBytes(Path.Combine(directory, stem + "-deferred-id.png"), texture.EncodeToPNG());
            }
            finally
            {
                command.Release();
                RenderTexture.active = previousActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void MeasureTerminalCheckerFrame(LightingVerificationCaptureService.Capture capture, TerminalCheckerFrame frame,
            bool[] fixedColorMask, int fixedColorEvaluationPixels)
        {
            frame.fixedColorEvaluationPixels = fixedColorEvaluationPixels;
            for (int y = 4; y < capture.Height - 4; y++)
            for (int x = 4; x < capture.Width - 4; x++)
            {
                if (!Interior(capture.Mask, capture.Width, x, y)) continue;
                int index = y * capture.Width + x;
                frame.maskInteriorPixels++;
                float raw = capture.DepthPixels[index].g;
                if (float.IsFinite(raw) && (SystemInfo.usesReversedZBuffer ? raw > 1e-7f : raw < 1f - 1e-7f))
                    frame.actualDepthPixels++;
                if (!fixedColorMask[index]) continue;
                Color color = capture.Pixels[index];
                if (IsOrange(color)) frame.orangePixels++;
                if (IsBlue(color)) frame.bluePixels++;
                if (IsRed(color)) frame.redPixels++;
                if (IsGreen(color)) frame.greenPixels++;
            }
            frame.actualDepthFraction = (float)frame.actualDepthPixels / Math.Max(1, frame.maskInteriorPixels);
        }

        [Serializable]
        private sealed class TerminalCheckerFrame
        {
            public string stem, cameraEntityId, cameraType, packets, drawCommands;
            public int frameBeforeCapture, frameAfterCapture, renderedFrameBeforeCapture, renderedFrameAfterCapture;
            public int backendGeneration, cullingSequence, visible, commands;
            public int maskInteriorPixels, actualDepthPixels, fixedColorEvaluationPixels, orangePixels, bluePixels, redPixels, greenPixels;
            public bool brgActive, receiverSuppressed, hasCulling;
            public float octaveStep, log2ViewScale, actualDepthFraction;
            public double editorTime;
            public BrgImageSignal imageSignal;
        }

        private static bool HasVisibleCheckerComparison(Comparison value) => value.measuredPixels >= 4096 &&
            value.maskCoverageAreaRatio >= .99f && value.cyanReference >= .05f && value.cyanCandidate >= .05f &&
            value.magentaReference >= .05f && value.magentaCandidate >= .05f;

        // 負の対照の判定は、基準（S=0.01の未変換）にcheckerが見えることだけを要求する。
        // 変化後の段では投影が消える、または変わるのが対照の正しい挙動なので、候補側の可視性は要求しない。
        private static bool HasVisibleCheckerReference(Comparison value) => value.measuredPixels >= 4096 &&
            value.maskCoverageAreaRatio >= .99f && value.cyanReference >= .05f && value.magentaReference >= .05f;

        [Serializable]
        private sealed class TerminalCheckerReport
        {
            public string technique, sourceGraph, convertedShader, unconvertedShader, scope, negativeControlStatus;
            public string captureProtocol, negativeFloorStepComparison, negativeFloorReturnComparison;
            public int baselineIdInteriorPixels, fixedColorEvaluationPixels, excludedBaselineNonColorPixels;
            public bool negativeControlVisible, negativeControlDriftDetected, negativeControlProjectionAbsent, actualFloorDrawnEveryFrame, passed;
            public bool negativeControlReversibleDropout;
            public TerminalCheckerFrame negativeProjectionOffControl;
            public Comparison[] converted, unconvertedNegativeControl;
            public Comparison convertedRestoration;
            public List<TerminalCheckerFrame> frames = new();
        }

        [TestCase(RenderingRegressionRenderingMode.Forward, false, false)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, false, false)]
        [TestCase(RenderingRegressionRenderingMode.Forward, true, false)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, true, false)]
        // Forward では Scene BRG を使わず Legacy へ戻す（Fail Closed、DevelopmentDocs/OmniUniversalInvariants.md）。
        // Forward の BRG 行は、その遮断を検査する別の試験で扱う。
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, false, true)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, true, true)]
        public void SurfaceChecker_RemainsFixedAcrossOctaveSteps(
            RenderingRegressionRenderingMode mode, bool terminalOffset, bool brg)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False);
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") +
                $"-{mode}-{(terminalOffset ? "translated" : "origin")}-{(brg ? "brg" : "legacy")}";
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalSurfaceOctave", runId));
            Directory.CreateDirectory(directory);
            RadialLoadedScenesScope radialScope = null;
            try
            {
                RadialSceneBatchRendererService.SetMode(brg
                    ? RadialSceneBatchBackendMode.BatchRendererGroup
                    : RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(
                    DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは標準状態です。HEADまでと同じRadial状態で測るため、このSceneだけを切り替えます。
                radialScope = RadialLoadedScenesScope.Enter(scene);
                string brgPreparation = null;
                if (brg)
                {
                    brgPreparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                        .PrepareLoadedSceneSidecarsForAutomation();
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True,
                        brgPreparation + "; " + RadialSceneBatchRendererService.LastFailureReason);
                }
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                DecalProjector projector = Find<DecalProjector>(scene,
                    DecalVerificationSceneBuilder.ProjectorName);
                projector.enabled = false;
                if (terminalOffset)
                {
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        Vector3 position = root.transform.position + new Vector3(74f, 364f, -2419f);
                        if (root.TryGetComponent(out Omni.Logical.Transform logical))
                        {
                            Assert.That(Omni.Logical.Vector3.TryFromFloat3(position,
                                out var logicalPosition), Is.True);
                            logical.LocalPosition = logicalPosition;
                            logical.SyncUnityTransform();
                        }
                        else root.transform.position = position;
                    }
                }
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera,
                    mode, out string reason), Is.True, reason);
                // BRG culling needs a live Camera Component Entity; Legacy's
                // SingleCameraRequest can run with the Camera disabled.
                camera.enabled = brg;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                radial.SetViewScale(1f / (1f));
                using var one = CaptureWithShaderDiagnostics(
                    camera, receiver, directory, "octave-1");
                radial.SetViewScale(1f / (.1f));
                using var tenth = CaptureWithShaderDiagnostics(
                    camera, receiver, directory, "octave-0p1");
                radial.SetViewScale(1f / (.01f));
                using var hundredth = CaptureWithShaderDiagnostics(
                    camera, receiver, directory, "octave-0p01");
                radial.SetViewScale(1f / (1f));
                using var returned = CaptureWithShaderDiagnostics(
                    camera, receiver, directory, "octave-1-return");
                AssertStepCurve(one, 1f);
                AssertStepCurve(tenth, .1f);
                AssertStepCurve(hundredth, .01f);
                AssertStepCurve(returned, 1f);
                if (brg)
                {
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True,
                        brgPreparation + "; " + RadialSceneBatchRendererService.LastFailureReason);
                    Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.GreaterThan(0));
                    Assert.That(receiver.forceRenderingOff, Is.True,
                        "The fixture receiver must be BRG-owned, not silently rendered by Legacy.");
                }
                string result = $"1-vs-0.1: {CompareSurface(one, tenth)}\n" +
                    $"1-vs-0.01: {CompareSurface(one, hundredth)}\n" +
                    $"1-vs-return: {CompareSurface(one, returned)}\n";
                File.WriteAllText(Path.Combine(directory, "result.txt"), result);
                TestContext.WriteLine(directory + "\n" + result);
            }
            finally
            {
                radialScope?.Dispose();
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                try
                {
                    if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                        EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                finally
                {
                    RadialSceneBatchRendererService.SetMode(previousBackend);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                }
            }
        }

        // 取り込み・コンパイルの更新が落ち着いてから本体を実行する。取り込みの最中に依存関係を問い合わせると、
        // Unityの内部アサート（AssetDatabase.GetDependencies、1回観測）が出るため。
        [UnityTest] public IEnumerator SurfaceChecker_BrgExplicitRebuildPreservesMainDraw_ForwardOrigin_NoRead() => SurfaceCheckerAfterImport(false);
        [UnityTest] public IEnumerator SurfaceChecker_BrgExplicitRebuildPreservesMainDraw_ForwardOrigin_ReadResident() => SurfaceCheckerAfterImport(true);
        [UnityTest] public IEnumerator SurfaceChecker_BrgReturnsToSameImageAfterShaderChange() =>
            SurfaceCheckerAfterImport(false, changeRuntimeShader: true);
        [UnityTest, Explicit("Enables the Unity Frame Debugger for an isolated BRG draw.")]
        public IEnumerator SurfaceChecker_BrgRecordsShaderRoundTripDrawEvents() =>
            SurfaceCheckerAfterImport(false, changeRuntimeShader: true, drawEvents: BrgDrawEventMode.PrimingComparison);

        [UnityTest, Explicit("Enables the Unity Frame Debugger with the original Decal fixture pipeline.")]
        public IEnumerator SurfaceChecker_BrgRecordsOriginalPipelineDrawEvents() =>
            SurfaceCheckerAfterImport(false, changeRuntimeShader: true, drawEvents: BrgDrawEventMode.OriginalPipeline);

        private enum BrgDrawEventMode { None, OriginalPipeline, PrimingComparison }

        private IEnumerator SurfaceCheckerAfterImport(bool readResidentGpu, bool changeRuntimeShader = false,
            BrgDrawEventMode drawEvents = BrgDrawEventMode.None)
        {
            for (int wait = 0; wait < 300 && (EditorApplication.isUpdating || EditorApplication.isCompiling); wait++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }
            for (int settle = 0; settle < 4; settle++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
            SurfaceCheckerExplicitRebuildBody(readResidentGpu, changeRuntimeShader, drawEvents);
        }

        private void SurfaceCheckerExplicitRebuildBody(bool readResidentGpu, bool changeRuntimeShader,
            BrgDrawEventMode drawEvents)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False);
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgRebuild",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") +
                (changeRuntimeShader
                    ? (drawEvents == BrgDrawEventMode.OriginalPipeline ? "-original-pipeline-draw-events" : "-same-material-shader")
                    : $"-Forward-origin-brg-readback-{readResidentGpu}")));
            Directory.CreateDirectory(directory);
            var report = new BrgRebuildReport { readResidentGpu = readResidentGpu };
            RadialLoadedScenesScope radialScope = null;
            Material runtimeMaterial = null;
            Material savedMaterial = null;
            MeshRenderer runtimeRenderer = null;
            RadialBatchInstanceHandle runtimeHandle = default;
            RadialBrgMaterialManifest savedManifest = null;
            RadialBrgMaterialManifest shaderManifest = null;
            RenderPipelineAsset previousFixturePipeline = null;
            int previousFixtureAntiAliasing = 0;
            bool fixturePipelineEntered = false;
            var ownedPipelineObjects = new List<UnityEngine.Object>();
            try
            {
                Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // Play 用コンポーネントが保持するこのシーンの資産を Edit Mode でも使います。
                // 別の試験のパイプラインに依存せず、既存の保存ガードも通します。
                var fixturePipeline = Find<OmniVerificationPipelineScope>(scene,
                    DecalVerificationSceneBuilder.CameraName).PipelineAsset as UniversalRenderPipelineAsset;
                Assert.That(fixturePipeline, Is.Not.Null, "Decal fixture のカメラに設定された URP 資産が必要です。");
                if (drawEvents == BrgDrawEventMode.PrimingComparison)
                    fixturePipeline = CloneBrgDiagnosticPipeline(fixturePipeline, ownedPipelineObjects);
                previousFixturePipeline = QualitySettings.renderPipeline;
                previousFixtureAntiAliasing = QualitySettings.antiAliasing;
                OmniVerificationPipelineScope.Enter(fixturePipeline);
                fixturePipelineEntered = true;
                Assert.That(UniversalRenderPipeline.asset, Is.SameAs(fixturePipeline));
                TestContext.WriteLine($"Decal fixture URP: {AssetDatabase.GetAssetPath(fixturePipeline)}");

                // 成功している床チェッカーと同じ準備順。材質・位置・Stepは途中で変更しない。
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                // 保存済みSceneは標準状態です。HEADまでと同じRadial状態で測るため、このSceneだけを切り替えます。
                var previousSweep = Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.LastResult;
                radialScope = RadialLoadedScenesScope.Enter(scene);
                Assert.That(Omni.Editor.Manager.RadialOrphanGeneratedAssetSweeper.LastResult,
                    Is.SameAs(previousSweep), "A scoped rendering switch must not run project-wide asset collection.");
                report.preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                    .PrepareLoadedSceneSidecarsForAutomation();
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName).enabled = false;
                // Scene BRG の明示再構築は Forward+ で検査する（Forward では Fail Closed で BRG を使わない）。
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera,
                    RenderingRegressionRenderingMode.ForwardPlus, out string reason), Is.True, reason);
                camera.enabled = true;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                radial.SetViewScale(1f / (1f));
                if (changeRuntimeShader)
                {
                    runtimeRenderer = (MeshRenderer)receiver;
                    savedMaterial = runtimeRenderer.sharedMaterial;
                    Assert.That(savedMaterial.shader.name,
                        Is.EqualTo("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit"));
                    savedManifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(
                        "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
                    Assert.That(savedManifest, Is.Not.Null);
                    RadialBrgMaterialManifestEntry initial = savedManifest.Entries.Single(entry =>
                        entry?.SourceMaterial == savedMaterial && entry.SidecarMaterial != null);
                    RadialBrgMaterialManifestEntry alternate = savedManifest.Entries.First(entry =>
                        entry?.SourceMaterial != null && entry.SidecarMaterial != null && entry.SidecarMaterial.enableInstancing &&
                        entry.SourceMaterial.shader.name == "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit");
                    shaderManifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
                    // Use the two real sidecars selected for this fixture, so unrelated Lit mappings
                    // that require different sidecars cannot make a custom runtime material ambiguous.
                    shaderManifest.ReplaceEntries(savedManifest.Entries.Where(entry =>
                        entry?.SourceMaterial != null &&
                        (entry == initial || entry == alternate ||
                            (entry.SourceMaterial.shader != savedMaterial.shader &&
                             entry.SourceMaterial.shader != alternate.SourceMaterial.shader))).ToList());
                    SetShaderTestManifest(shaderManifest);
                    runtimeMaterial = new Material(savedMaterial)
                    {
                        name = "Runtime shader round trip",
                        enableInstancing = true,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    runtimeRenderer.sharedMaterial = runtimeMaterial;
                    runtimeHandle = RadialBatchRendererRegistry.Register(runtimeRenderer);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    if (drawEvents == BrgDrawEventMode.PrimingComparison)
                    {
                        var renderer = (UniversalRenderer)camera.GetUniversalAdditionalCameraData().scriptableRenderer;
                        var originalPriming = renderer.depthPrimingMode;
                        var observedCameras = new List<BrgRenderedCamera>();
                        try
                        {
                            foreach (var mode in new[] { DepthPrimingMode.Forced, DepthPrimingMode.Disabled })
                            {
                                renderer = (UniversalRenderer)camera.GetUniversalAdditionalCameraData().scriptableRenderer;
                                renderer.depthPrimingMode = mode;
                                VerifyRuntimeShaderRoundTrip(camera, runtimeRenderer, runtimeMaterial,
                                    alternate.SourceMaterial.shader, initial.SidecarMaterial.shader,
                                    alternate.SidecarMaterial.shader, runtimeHandle, Path.Combine(directory, mode.ToString()),
                                    mode, observedCameras);
                            }
                            Assert.That(observedCameras.Count, Is.EqualTo(6));
                            Assert.That(observedCameras.All(observed =>
                                IsSameBrgRenderer(observedCameras[0], observed)), Is.True,
                                "The depth states must come from the same camera, renderer and pipeline.");
                        }
                        finally { renderer.depthPrimingMode = originalPriming; }
                    }
                    else
                    {
                        DepthPrimingMode? observedPriming = drawEvents == BrgDrawEventMode.OriginalPipeline
                            ? ((UniversalRenderer)camera.GetUniversalAdditionalCameraData().scriptableRenderer).depthPrimingMode
                            : null;
                        VerifyRuntimeShaderRoundTrip(camera, runtimeRenderer, runtimeMaterial,
                            alternate.SourceMaterial.shader, initial.SidecarMaterial.shader,
                            alternate.SidecarMaterial.shader, runtimeHandle, directory, observedPriming);
                    }
                    report.passed = true;
                    return;
                }
                report.states.Add(ReadBrgRebuildState(camera, receiver, "before-initial-render", readResidentGpu));
                // 独立ID/DepthOnlyのCommandBufferは一度も実行せず、本来のURP描画のみを観測する。
                using var before = CaptureWithShaderDiagnostics(camera, receiver, directory,
                    "before-rebuild", captureRendererMask: false);
                report.states.Add(ReadBrgRebuildState(camera, receiver, "after-initial-render", readResidentGpu));
                int generationBefore = RadialSceneBatchRendererService.BackendGeneration;
                int rebuildAttemptsBefore = RadialSceneBatchRendererService.RebuildAttemptCount;
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                report.states.Add(ReadBrgRebuildState(camera, receiver, "after-explicit-rebuild", readResidentGpu));
                report.rebuildAttemptDelta = RadialSceneBatchRendererService.RebuildAttemptCount - rebuildAttemptsBefore;
                report.generationDelta = RadialSceneBatchRendererService.BackendGeneration - generationBefore;
                using var after = CaptureWithShaderDiagnostics(camera, receiver, directory,
                    "after-rebuild", captureRendererMask: false);
                report.states.Add(ReadBrgRebuildState(camera, receiver, "after-rebuilt-render", readResidentGpu));
                MeasureBrgRebuildImages(before, after, report);
                // 重複世代を持たないcold生成だけが描画されるかを追加観測する。
                // before/afterの失敗をcold成功で置き換えず、元のassertはこの後そのまま評価する。
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                report.states.Add(ReadBrgRebuildState(camera, receiver, "after-cold-legacy-release", readResidentGpu));
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                report.states.Add(ReadBrgRebuildState(camera, receiver, "before-cold-render", readResidentGpu));
                using var cold = CaptureWithShaderDiagnostics(camera, receiver, directory,
                    "cold-regeneration", captureRendererMask: false);
                report.states.Add(ReadBrgRebuildState(camera, receiver, "after-cold-render", readResidentGpu));
                report.coldSignal = MeasureBrgImageSignal(cold);
                Assert.That(report.rebuildAttemptDelta, Is.EqualTo(1), "This diagnostic must isolate exactly one rebuild.");
                Assert.That(report.generationDelta, Is.GreaterThan(0));
                Assert.That(report.states[1].active && report.states[3].active, Is.True);
                Assert.That(report.states[1].receiverSuppressed && report.states[3].receiverSuppressed, Is.True,
                    "Both main draws must be BRG-owned.");
                Assert.That(before.ViewMatrix, Is.EqualTo(after.ViewMatrix));
                Assert.That(before.ProjectionMatrix, Is.EqualTo(after.ProjectionMatrix));
                Assert.That(report.redBefore, Is.GreaterThan(1024), "Initial BRG red cells are not drawn.");
                Assert.That(report.greenBefore, Is.GreaterThan(1024), "Initial BRG green cells are not drawn.");
                Assert.That(report.redAfter, Is.GreaterThan(1024), "Rebuilt BRG red cells disappeared.");
                Assert.That(report.greenAfter, Is.GreaterThan(1024), "Rebuilt BRG green cells disappeared.");
                Assert.That(report.checkerDepthBefore, Is.GreaterThan(4096), "Initial checker has no real camera depth.");
                Assert.That(report.checkerDepthAfter, Is.GreaterThan(4096), "Rebuilt checker has no real camera depth.");
                // 同じカメラ・同じStep。既存SurfaceCheckerの分類変化上限より緩めない。
                Assert.That(report.changedClassFraction, Is.LessThanOrEqualTo(.005f));
                Assert.That(report.changedDepthCoverageFraction, Is.LessThanOrEqualTo(.005f));
                Assert.That(report.commonCheckerDepth, Is.GreaterThan(4096));
                Assert.That(report.maxRawDepthError, Is.LessThanOrEqualTo(1e-6f),
                    "Rebuild must not alter raw depth at unchanged checker pixels.");
                report.passed = true;
            }
            finally
            {
                try
                {
                    try
                    {
                        if (runtimeMaterial != null)
                        {
                            RadialBatchRendererRegistry.Unregister(runtimeHandle);
                            if (runtimeRenderer != null) runtimeRenderer.sharedMaterial = savedMaterial;
                            UnityEngine.Object.DestroyImmediate(runtimeMaterial);
                        }
                        if (shaderManifest != null)
                        {
                            SetShaderTestManifest(savedManifest);
                            UnityEngine.Object.DestroyImmediate(shaderManifest);
                        }
                    }
                    finally
                    {
                        radialScope?.Dispose();
                    }
                    File.WriteAllText(Path.Combine(directory, "rebuild-diagnostic.json"), JsonUtility.ToJson(report, true));
                    TestContext.WriteLine(directory);
                }
                finally
                {
                    try
                    {
                        if (fixturePipelineEntered)
                        {
                            try
                            {
                                // 別の検証スコープが残っていても、この試験に入る直前の値へ戻します。
                                QualitySettings.renderPipeline = previousFixturePipeline;
                                QualitySettings.antiAliasing = previousFixtureAntiAliasing;
                            }
                            finally
                            {
                                OmniVerificationPipelineScope.Exit();
                            }
                        }
                    }
                    finally
                    {
                        RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                        try
                        {
                            if (setup.Any(item => item.isLoaded && item.isActive && !string.IsNullOrEmpty(item.path)))
                                EditorSceneManager.RestoreSceneManagerSetup(setup);
                            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                        }
                        finally
                        {
                            try
                            {
                                RadialSceneBatchRendererService.SetMode(previousBackend);
                                RadialSceneBatchRendererService.ProcessPendingChanges();
                            }
                            finally
                            {
                                foreach (var owned in ownedPipelineObjects)
                                    UnityEngine.Object.DestroyImmediate(owned);
                            }
                        }
                    }
                }
            }
        }

        private static void SetShaderTestManifest(RadialBrgMaterialManifest manifest)
        {
            MethodInfo setter = typeof(RadialSceneBatchRendererService).GetMethod(
                "SetEditorManifest", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(setter, Is.Not.Null);
            setter.Invoke(null, new object[] { manifest });
        }

        private static UniversalRenderPipelineAsset CloneBrgDiagnosticPipeline(
            UniversalRenderPipelineAsset source, List<UnityEngine.Object> owned)
        {
            var pipeline = UnityEngine.Object.Instantiate(source);
            owned.Add(pipeline);
            pipeline.hideFlags = HideFlags.HideAndDontSave;
            using var serialized = new SerializedObject(pipeline);
            var renderers = serialized.FindProperty("m_RendererDataList");
            int found = 0;
            for (int index = 0; index < renderers.arraySize; index++)
            {
                var slot = renderers.GetArrayElementAtIndex(index);
                if (slot.objectReferenceValue is not UniversalRendererData sourceRenderer ||
                    sourceRenderer.name != "RenderingRegression_ForwardPlusRenderer") continue;
                var renderer = UnityEngine.Object.Instantiate(sourceRenderer);
                owned.Add(renderer);
                renderer.name = sourceRenderer.name;
                renderer.hideFlags = HideFlags.HideAndDontSave;
                for (int featureIndex = 0; featureIndex < renderer.rendererFeatures.Count; featureIndex++)
                {
                    var original = renderer.rendererFeatures[featureIndex];
                    if (original == null) continue;
                    var feature = UnityEngine.Object.Instantiate(original);
                    owned.Add(feature);
                    feature.name = original.name;
                    feature.hideFlags = HideFlags.HideAndDontSave;
                    renderer.rendererFeatures[featureIndex] = feature;
                }
                renderer.depthPrimingMode = DepthPrimingMode.Forced;
                slot.objectReferenceValue = renderer;
                found++;
            }
            Assert.That(found, Is.EqualTo(1));
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return pipeline;
        }

        [Serializable]
        private sealed class BrgRenderedCamera
        {
            public int cameraBegins, cameraEnds, otherCameraBegins, rendererIdentity;
            public string cameraEntityId, pipelineEntityId, rendererType, depthPriming;
        }

        private sealed class BrgCameraObservation : IDisposable
        {
            private readonly Camera camera;
            public readonly BrgRenderedCamera state;

            public BrgCameraObservation(Camera camera, BrgRenderedCamera state = null)
            {
                this.camera = camera;
                this.state = state ?? new BrgRenderedCamera();
                RenderPipelineManager.beginCameraRendering += Begin;
                RenderPipelineManager.endCameraRendering += End;
            }

            private void Begin(ScriptableRenderContext context, Camera rendered)
            {
                if (rendered != camera)
                {
                    state.otherCameraBegins++;
                    return;
                }
                state.cameraBegins++;
                state.cameraEntityId = EntityId.ToULong(rendered.GetEntityId()).ToString();
                var pipeline = UniversalRenderPipeline.asset;
                state.pipelineEntityId = pipeline == null ? "" : EntityId.ToULong(pipeline.GetEntityId()).ToString();
                var renderer = rendered.GetUniversalAdditionalCameraData().scriptableRenderer;
                state.rendererType = renderer?.GetType().Name;
                state.rendererIdentity = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(renderer);
                state.depthPriming = (renderer as UniversalRenderer)?.depthPrimingMode.ToString();
            }

            private void End(ScriptableRenderContext context, Camera rendered)
            {
                if (rendered == camera) state.cameraEnds++;
            }

            public void Dispose()
            {
                RenderPipelineManager.beginCameraRendering -= Begin;
                RenderPipelineManager.endCameraRendering -= End;
            }
        }

        [Serializable]
        private sealed class BrgFloorRoundTrip
        {
            public BrgFloorSignal[] frames;
        }

        [Serializable]
        private sealed class BrgFloorSignal
        {
            public string stage;
            public int footprint, red, green, depth, checkerDepth;

            public IEnumerable<string> Failures()
            {
                if (red <= 1024) yield return $"{stage}: red={red}";
                if (green <= 1024) yield return $"{stage}: green={green}";
                if (depth <= 4096) yield return $"{stage}: depth={depth}";
                if (checkerDepth <= 4096) yield return $"{stage}: checkerDepth={checkerDepth}";
            }
        }

        private static BrgFloorSignal MeasureBrgFloor(string stage, bool[] mask, Color[] color,
            Color[] depth, float clearDepth)
        {
            Assert.That(color.Length, Is.EqualTo(mask.Length));
            Assert.That(depth.Length, Is.EqualTo(mask.Length));
            var result = new BrgFloorSignal { stage = stage };
            for (int index = 0; index < mask.Length; index++)
            {
                if (!mask[index]) continue;
                result.footprint++;
                bool red = IsRed(color[index]);
                bool green = IsGreen(color[index]);
                if (red) result.red++;
                if (green) result.green++;
                float raw = depth[index].g;
                if (!float.IsFinite(raw) || Mathf.Abs(raw - clearDepth) <= 1e-7f) continue;
                result.depth++;
                if (red || green) result.checkerDepth++;
            }
            return result;
        }

        private static LightingVerificationCaptureService.Capture CaptureBrgEvents(
            Camera camera, string directory, string stage, Shader sidecar, DepthPrimingMode priming,
            BrgRenderedCamera original, Func<string, LightingVerificationCaptureService.Capture> draw, out bool complete)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            const string prefix = "UnityEditorInternal.FrameDebuggerInternal.";
            string logPath = Path.Combine(directory, stage + "-event.txt");
            var log = new List<string>();
            var assembly = typeof(EditorWindow).Assembly;
            var utility = assembly.GetType(prefix + "FrameDebuggerUtility");
            var dataType = assembly.GetType(prefix + "FrameDebuggerEventData");
            complete = false;
            if (utility == null || dataType == null || UnityEngine.FrameDebugger.enabled)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(logPath, "Unavailable: a local Frame Debugger must be available and unowned.");
                return draw(stage);
            }

            object Call(string name, params object[] args) => utility.GetMethod(name, flags).Invoke(null, args);
            object Property(string name) => utility.GetProperty(name, flags).GetValue(null);
            void SetLimit(int value) => utility.GetProperty("limit", flags).SetValue(null, value);
            object Field(object target, string name) => target.GetType().GetField(name).GetValue(target);
            string Label(int index) => (string)Call("GetFrameEventInfoName", index);
            int[] FindEvents(string label)
            {
                var events = (Array)Call("GetFrameEvents");
                return Enumerable.Range(0, events.Length).Where(index =>
                    Field(events.GetValue(index), "m_Type").ToString() == "HybridBatch" &&
                    Label(index).Contains(label, StringComparison.Ordinal)).ToArray();
            }

            LightingVerificationCaptureService.Capture ScopedDraw(string stem)
            {
                Call("EnterCapturingScope");
                try { return draw(stem); }
                finally { Call("LeaveCapturingScope"); }
            }

            bool ReadEvent(int index, string provenance, bool depthPass)
            {
                var data = Activator.CreateInstance(dataType, true);
                dataType.GetField("m_FrameEventIndex").SetValue(data, -1);
                if (!(bool)Call("GetFrameEventData", index, data) ||
                    (int)Field(data, "m_FrameEventIndex") != index) return false;
                string shader = (string)Field(data, "m_RealShaderName");
                string pass = (string)Field(data, "m_PassName");
                var depth = Field(data, "m_DepthState");
                string zTest = Field(depth, "m_DepthFunc").ToString().Replace(" ", "");
                int zWrite = Convert.ToInt32(Field(depth, "m_DepthWrite"));
                var keywords = ((Array)Field(Field(data, "m_ShaderInfo"), "m_Keywords"))
                    .Cast<object>().Select(keyword => (string)Field(keyword, "m_Name")).ToArray();
                log.Add($"{provenance}: event={index} label={Label(index)} shader={shader} pass={pass} " +
                    $"ZTest={zTest} ZWrite={zWrite} keywords={string.Join(" ", keywords)}");
                bool equal = !depthPass && priming == DepthPrimingMode.Forced;
                return IsExpectedBrgEvent(shader, sidecar.name, pass, depthPass, stage == "changed",
                    zTest, zWrite, equal, keywords);
            }

            int oldLimit = (int)Property("limit");
            int oldRemote = (int)Call("GetRemotePlayerGUID");
            LightingVerificationCaptureService.Capture frame = null;
            try
            {
                Call("SetEnabled", true, UnityEditorInternal.ProfilerDriver.connectedProfiler);
                frame = ScopedDraw(stage);
                bool matched = UnityEngine.FrameDebugger.enabled && IsSingleBrgCamera(original);
                // 候補が 0 件のとき、何も記録されていないのか、種類や名前が変わったのかを区別できるように残します。
                var captured = (Array)Call("GetFrameEvents");
                log.Add($"Captured: enabled={UnityEngine.FrameDebugger.enabled} count={Property("count")} events={captured.Length} " +
                    $"batchMode={Application.isBatchMode} types=" + string.Join(",", captured.Cast<object>()
                        .GroupBy(entry => Field(entry, "m_Type").ToString()).Select(group => group.Key + ":" + group.Count())));
                bool selected = false;
                foreach (string role in new[] { "DrawDepthNormalPrepass", "DrawOpaqueObjects" })
                {
                    bool depthPass = role == "DrawDepthNormalPrepass";
                    int[] candidates = FindEvents(role);
                    if (candidates.Length != 1)
                    {
                        log.Add($"Unavailable: {role} has {candidates.Length} HybridBatch candidates.");
                        matched = false;
                        continue;
                    }
                    int index = candidates[0];
                    if (ReadEvent(index, selected ? "replay-full" : "captured-full", depthPass)) continue;
                    selected = true;
                    bool confirmed = false;
                    for (int attempt = 0; attempt < 2 && !confirmed; attempt++)
                    {
                        candidates = FindEvents(role);
                        if (candidates.Length != 1) break;
                        index = candidates[0];
                        SetLimit(index + 1);
                        var observation = new BrgCameraObservation(camera);
                        using (observation)
                        using (ScopedDraw(stage + "-" + role + "-selection-" + attempt)) { }
                        confirmed = MatchesBrgCamera(original, observation.state) &&
                            FindEvents(role).SequenceEqual(new[] { index }) &&
                            ReadEvent(index, "selected-replay", depthPass);
                    }
                    if (!confirmed) log.Add($"Unavailable: {role} could not be attributed to the target replay.");
                    matched &= confirmed;
                    SetLimit((int)Property("count"));
                    var fullObservation = new BrgCameraObservation(camera);
                    using (fullObservation)
                    using (var full = ScopedDraw(stage + "-" + role + "-replay-full"))
                    {
                        bool same = MatchesBrgCamera(original, fullObservation.state) &&
                            frame.Pixels.SequenceEqual(full.Pixels) && frame.DepthPixels.SequenceEqual(full.DepthPixels);
                        log.Add($"replay-full: original HDR and depth match={same}");
                        matched &= same;
                    }
                }
                complete = matched;
                log.Add(matched ? "Observed" : "Unavailable: event identity or expected depth state was not verified.");
                return frame;
            }
            catch
            {
                frame?.Dispose();
                throw;
            }
            finally
            {
                try { Call("SetEnabled", false, oldRemote); }
                finally
                {
                    if ((int)Property("limit") != oldLimit) SetLimit(oldLimit);
                    Directory.CreateDirectory(directory);
                    File.WriteAllLines(logPath, log);
                }
            }
        }

        private static bool IsSingleBrgCamera(BrgRenderedCamera state) =>
            state.cameraBegins == 1 && state.cameraEnds == 1 && state.otherCameraBegins == 0;

        private static bool MatchesBrgCamera(BrgRenderedCamera expected, BrgRenderedCamera actual) =>
            IsSingleBrgCamera(actual) && IsSameBrgRenderer(expected, actual) &&
            actual.depthPriming == expected.depthPriming;

        private static bool IsSameBrgRenderer(BrgRenderedCamera expected, BrgRenderedCamera actual) =>
            actual.cameraEntityId == expected.cameraEntityId && actual.rendererIdentity == expected.rendererIdentity &&
            actual.pipelineEntityId == expected.pipelineEntityId;

        private static bool IsExpectedBrgEvent(string shader, string expectedShader, string pass,
            bool depthPass, bool unlit, string zTest, int zWrite, bool equal, string[] keywords)
        {
            string expectedPass = depthPass ? (unlit ? "DepthNormalsOnly" : "DepthNormals") :
                (unlit ? "Unlit" : "ForwardLit");
            return shader == expectedShader && pass == expectedPass &&
                zTest == (equal ? "Equal" : "LessEqual") && zWrite == (equal ? 0 : 1) &&
                keywords.Contains("DOTS_INSTANCING_ON");
        }

        [Test]
        public void SurfaceChecker_BrgFloorPresenceRejectsIdenticalMissingFrames()
        {
            const int count = 5000;
            bool[] mask = Enumerable.Range(0, count + 1).Select(index => index < count).ToArray();
            Color[] checker = Enumerable.Range(0, count + 1)
                .Select(index => index % 2 == 0 ? Color.red : Color.green).ToArray();
            var background = new Color[count + 1];
            Color[] floorDepth = Enumerable.Repeat(new Color(0f, .005f, 0f), count + 1).ToArray();
            var markerDepth = new Color[count + 1];
            markerDepth[count] = floorDepth[count];
            BrgFloorSignal Measure(string stage, Color[] color, Color[] depth) =>
                MeasureBrgFloor(stage, mask, color, depth, 0f);
            Assert.That(new[] { "initial", "changed", "returned" }.SelectMany(stage =>
                Measure(stage, checker, floorDepth).Failures()), Is.Empty);
            Assert.That(new[] { "initial", "returned" }.SelectMany(stage =>
                Measure(stage, background, markerDepth).Failures()), Has.Member("returned: depth=0"));
            Assert.That(Measure("initial", background, floorDepth).Failures(),
                Is.EquivalentTo(new[] { "initial: red=0", "initial: green=0", "initial: checkerDepth=0" }));
            Assert.That(Measure("changed", checker, markerDepth).Failures(),
                Is.EquivalentTo(new[] { "changed: depth=0", "changed: checkerDepth=0" }));
        }

        [Test]
        public void SurfaceChecker_BrgEventRejectsOtherDrawEvidence()
        {
            var camera = new BrgRenderedCamera { cameraBegins = 1, cameraEnds = 1, cameraEntityId = "11" };
            var other = new BrgRenderedCamera { cameraBegins = 1, cameraEnds = 1, cameraEntityId = "22" };
            Assert.That(MatchesBrgCamera(camera, other), Is.False);
            camera.otherCameraBegins++;
            Assert.That(MatchesBrgCamera(camera, camera), Is.False);
            var keywords = new[] { "DOTS_INSTANCING_ON" };
            Assert.That(IsExpectedBrgEvent("test", "test", "ForwardLit", false, false, "Equal", 0, true, keywords), Is.True);
            Assert.That(IsExpectedBrgEvent("other", "test", "ForwardLit", false, false, "Equal", 0, true, keywords), Is.False);
            Assert.That(IsExpectedBrgEvent("test", "test", "ForwardLit", false, false, "LessEqual", 1, true, keywords), Is.False);
        }

        private void VerifyRuntimeShaderRoundTrip(Camera camera, MeshRenderer receiver, Material material,
            Shader alternate, Shader originalSidecar, Shader alternateSidecar, RadialBatchInstanceHandle handle,
            string directory, DepthPrimingMode? diagnosePriming = null, List<BrgRenderedCamera> observedCameras = null)
        {
            Shader original = material.shader;
            ulong materialId = EntityId.ToULong(material.GetEntityId());
            const string initialStage = "initial";
            const string changedStage = "changed";
            const string returnedStage = "returned";
            var incompleteEvents = new List<string>();
            using var before = Capture(initialStage, original, originalSidecar, 1);
            ChangeShader(alternate);
            using var changed = Capture(changedStage, alternate, alternateSidecar, 2);
            ChangeShader(original);
            using var returned = Capture(returnedStage, original, originalSidecar, 3);
            foreach (var capture in new[] { changed, returned })
            {
                Assert.That(capture.ViewMatrix, Is.EqualTo(before.ViewMatrix));
                Assert.That(capture.ProjectionMatrix, Is.EqualTo(before.ProjectionMatrix));
                Assert.That(capture.GpuProjectionMatrix, Is.EqualTo(before.GpuProjectionMatrix));
            }
            // 本描画をすべて保存してから、同じ投影で床の評価範囲だけを独立描画します。
            bool[] mask = LightingVerificationCaptureService.CaptureRendererGpuMask(camera,
                new[] { receiver }, directory, "floor-footprint", before.Width, before.Height, before);
            var markers = new[] { "Left", "Right", "Near", "Far" }
                .Select(name => Find<Renderer>(receiver.gameObject.scene, "Decal Footprint " + name)).ToArray();
            bool[] markerMask = LightingVerificationCaptureService.CaptureRendererGpuMask(camera,
                markers, directory, "footprint-markers", before.Width, before.Height, before);
            for (int index = 0; index < mask.Length; index++)
                mask[index] &= !markerMask[index];
            float clearDepth = SystemInfo.usesReversedZBuffer ? 0f : 1f;
            var floor = new BrgFloorRoundTrip
            {
                frames = new[]
                {
                    MeasureBrgFloor(initialStage, mask, before.Pixels, before.DepthPixels, clearDepth),
                    MeasureBrgFloor(changedStage, mask, changed.Pixels, changed.DepthPixels, clearDepth),
                    MeasureBrgFloor(returnedStage, mask, returned.Pixels, returned.DepthPixels, clearDepth)
                }
            };
            File.WriteAllText(Path.Combine(directory, "floor-presence.json"), JsonUtility.ToJson(floor, true));
            Assert.That(floor.frames.SelectMany(frame => frame.Failures()), Is.Empty);
            var report = new BrgRebuildReport();
            MeasureBrgRebuildImages(before, returned, report);
            int changedPixels = before.Pixels.Zip(changed.Pixels, (a, b) => a.Equals(b)).Count(equal => !equal);
            int returnedPixels = before.Pixels.Zip(returned.Pixels, (a, b) => a.Equals(b)).Count(equal => !equal);
            File.WriteAllText(Path.Combine(directory, "shader-order.txt"),
                $"material={materialId}, shader={original.name} -> {alternate.name} -> {original.name}\n" +
                $"changedPixels={changedPixels}, returnedPixels={returnedPixels}, red={report.redBefore}/{report.redAfter}, " +
                $"green={report.greenBefore}/{report.greenAfter}, rawDepthDifference={report.maxRawDepthError:R}\n");
            TestContext.WriteLine(directory);
            Assert.That(changedPixels, Is.GreaterThan(1024));
            Assert.That(returnedPixels, Is.Zero);
            Assert.That(report.changedDepthCoverageFraction, Is.Zero);
            Assert.That(report.maxRawDepthError, Is.LessThanOrEqualTo(1e-6f));
            if (incompleteEvents.Count != 0)
                Assert.Inconclusive("実描画イベントが判定不能: " + string.Join(", ", incompleteEvents));

            void ChangeShader(Shader shader)
            {
                material.shader = shader;
                Assert.That(RadialBatchRendererRegistry.MarkDirty(handle, RadialBatchDirtyFlags.GeometryOrMaterial), Is.True);
                RadialSceneBatchRendererService.ProcessPendingChanges();
            }

            LightingVerificationCaptureService.Capture Capture(string name, Shader sourceShader, Shader sidecarShader,
                int sequence)
            {
                var renderedCamera = new BrgRenderedCamera();
                BrgRebuildState state = null;
                LightingVerificationCaptureService.Capture Draw(string stem)
                {
                    if (stem != name)
                        return LightingVerificationCaptureService.CaptureHdrWithoutExrForTests(
                            camera, receiver, directory, stem, captureRendererMask: false, standardRequest: false);
                    LightingVerificationCaptureService.Capture frame;
                    using (new BrgCameraObservation(camera, renderedCamera))
                        frame = CaptureWithShaderDiagnostics(camera, receiver, directory, stem, captureRendererMask: false);
                    try
                    {
                        state = ReadBrgRebuildState(camera, receiver, name, false);
                        state.captureSequence = sequence;
                        state.renderedCamera = renderedCamera;
                        File.WriteAllText(Path.Combine(directory, name + "-brg.json"), JsonUtility.ToJson(state, true));
                        return frame;
                    }
                    catch
                    {
                        frame.Dispose();
                        throw;
                    }
                }
                bool eventsObserved = true;
                var capture = diagnosePriming.HasValue
                    ? CaptureBrgEvents(camera, directory, name, sidecarShader, diagnosePriming.Value,
                        renderedCamera, Draw, out eventsObserved)
                    : Draw(name);
                if (!eventsObserved) incompleteEvents.Add(name);
                try
                {
                    Assert.That(IsSingleBrgCamera(renderedCamera), Is.True, name);
                    if (diagnosePriming.HasValue)
                        Assert.That(renderedCamera.depthPriming, Is.EqualTo(diagnosePriming.Value.ToString()), name);
                    observedCameras?.Add(renderedCamera);
                    Assert.That(state.active, Is.True, state.lastFailure);
                    Assert.That(state.receiverSuppressed && state.hasCulling && state.visible > 0 && state.commands > 0,
                        Is.True, name + " must be drawn by BRG.");
                    Assert.That(receiver.sharedMaterial.GetEntityId(), Is.EqualTo(material.GetEntityId()));
                    Assert.That(material.shader, Is.SameAs(sourceShader));
                    // 実際に提出された描画コマンドの材質IDを、対象のsidecar登録と照合します。
                    string expectedRegistration = $"/material={material.name} (BRG Runtime)/{sidecarShader.name}/";
                    string registration = state.registrations.Split('|').FirstOrDefault(entry =>
                        entry.Contains(expectedRegistration, StringComparison.Ordinal));
                    Assert.That(registration, Is.Not.Null, state.registrations);
                    const string materialIdPrefix = "materialId=";
                    string registrationId = registration.Split('/').First(part =>
                        part.StartsWith(materialIdPrefix, StringComparison.Ordinal)).Substring(materialIdPrefix.Length);
                    StringAssert.Contains($"/material={registrationId}/", state.drawCommands);
                    return capture;
                }
                catch
                {
                    capture.Dispose();
                    throw;
                }
            }
        }

        private static BrgRebuildState ReadBrgRebuildState(Camera camera, Renderer receiver, string stage,
            bool readResidentGpu)
        {
            var view = RadialBatchViewKey.FromCamera(camera);
            object[] culling = { view, 0, 0, 0 };
            bool hasCulling = (bool)InvokeBrgDiagnostic("TryGetCameraCullingDiagnosticsForView", culling);
            return new BrgRebuildState
            {
                stage = stage, cameraEntityId = view.Value.ToString(),
                cameraGameObjectEntityId = EntityId.ToULong(camera.gameObject.GetEntityId()).ToString(),
                active = RadialSceneBatchRendererService.IsActive,
                generation = RadialSceneBatchRendererService.BackendGeneration,
                rebuildAttempts = RadialSceneBatchRendererService.RebuildAttemptCount,
                rebuildReasons = RadialSceneBatchRendererService.LastRebuildReasons.ToString(),
                lastFailure = RadialSceneBatchRendererService.LastFailureReason,
                residentCount = RadialSceneBatchRendererService.ResidentInstanceCount,
                receiverEnabled = receiver.enabled, receiverActive = receiver.gameObject.activeInHierarchy,
                receiverSuppressed = receiver.forceRenderingOff,
                cameraCullCount = (int)ReadBrgDiagnostic("CameraCullingInvocationCountForDiagnostics"),
                hasCulling = hasCulling, sequence = (int)culling[1], visible = (int)culling[2], commands = (int)culling[3],
                packets = (string)ReadBrgDiagnostic("CameraPacketDiagnosticsForBackend"),
                packetBuffer = (string)InvokeBrgDiagnostic("CameraPacketBufferDiagnosticsForBackend", new object[] { view }),
                drawCommands = (string)InvokeBrgDiagnostic("DrawCommandDiagnosticsForBackend", new object[] { view }),
                residents = (string)ReadBrgDiagnostic("ResidentDiagnosticsForBackend"),
                // GPU GetData synchronizes pending work. Keep a no-readback control so diagnostics cannot mask a draw failure.
                residentBuffer = readResidentGpu
                    ? (string)InvokeBrgDiagnostic("ResidentBufferDiagnosticsForBackend", new object[] { receiver.name })
                    : "not-read-control",
                registrations = (string)ReadBrgDiagnostic("BatchRegistrationDiagnosticsForBackend")
            };
        }

        // 診断専用既存internalを読む。検証のためだけに製品public API/asmdef可視性を拡張しない。
        private static object ReadBrgDiagnostic(string name)
        {
            PropertyInfo property = typeof(RadialSceneBatchRendererService).GetProperty(name,
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(property, Is.Not.Null, name);
            return property.GetValue(null);
        }

        private static object InvokeBrgDiagnostic(string name, object[] arguments)
        {
            MethodInfo method = typeof(RadialSceneBatchRendererService).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, name);
            return method.Invoke(null, arguments);
        }

        private static void MeasureBrgRebuildImages(LightingVerificationCaptureService.Capture before,
            LightingVerificationCaptureService.Capture after, BrgRebuildReport report)
        {
            Assert.That(after.Pixels.Length, Is.EqualTo(before.Pixels.Length));
            Assert.That(before.DepthPixels.Length, Is.EqualTo(before.Pixels.Length));
            Assert.That(after.DepthPixels.Length, Is.EqualTo(after.Pixels.Length));
            int measured = 0, changed = 0, depthChanged = 0;
            double depthErrorSum = 0;
            float clearDepth = SystemInfo.usesReversedZBuffer ? 0f : 1f;
            for (int index = 0; index < before.Pixels.Length; index++)
            {
                bool redA = IsRed(before.Pixels[index]), greenA = IsGreen(before.Pixels[index]);
                bool redB = IsRed(after.Pixels[index]), greenB = IsGreen(after.Pixels[index]);
                if (redA) report.redBefore++;
                if (greenA) report.greenBefore++;
                if (redB) report.redAfter++;
                if (greenB) report.greenAfter++;
                bool checkerA = redA || greenA, checkerB = redB || greenB;
                if (!checkerA && !checkerB) continue;
                measured++;
                if (redA != redB || greenA != greenB) changed++;
                float a = before.DepthPixels[index].g, b = after.DepthPixels[index].g;
                bool depthA = float.IsFinite(a) && Mathf.Abs(a - clearDepth) > 1e-7f;
                bool depthB = float.IsFinite(b) && Mathf.Abs(b - clearDepth) > 1e-7f;
                if (checkerA && depthA) report.checkerDepthBefore++;
                if (checkerB && depthB) report.checkerDepthAfter++;
                if (depthA != depthB) depthChanged++;
                if (!checkerA || !checkerB || !depthA || !depthB) continue;
                report.commonCheckerDepth++;
                float error = Mathf.Abs(a - b);
                report.maxRawDepthError = Mathf.Max(report.maxRawDepthError, error);
                depthErrorSum += error;
            }
            report.changedClassFraction = measured > 0 ? (float)changed / measured : 1f;
            report.changedDepthCoverageFraction = measured > 0 ? (float)depthChanged / measured : 1f;
            report.meanRawDepthError = report.commonCheckerDepth > 0
                ? (float)(depthErrorSum / report.commonCheckerDepth) : -1f;
        }

        private static BrgImageSignal MeasureBrgImageSignal(LightingVerificationCaptureService.Capture capture)
        {
            Assert.That(capture.DepthPixels.Length, Is.EqualTo(capture.Pixels.Length));
            var result = new BrgImageSignal { pixelCount = capture.Pixels.Length };
            float clearDepth = SystemInfo.usesReversedZBuffer ? 0f : 1f;
            for (int index = 0; index < capture.Pixels.Length; index++)
            {
                Color color = capture.Pixels[index];
                float maxRgb = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
                if (!float.IsFinite(color.r) || !float.IsFinite(color.g) || !float.IsFinite(color.b))
                    result.invalidColor++;
                else
                    result.maxColor = Mathf.Max(result.maxColor, maxRgb);
                if (capture.NormalPixels.Length == capture.Pixels.Length)
                {
                    Color normal = capture.NormalPixels[index];
                    float deviation = Mathf.Max(Mathf.Abs(normal.r - .5f),
                        Mathf.Max(Mathf.Abs(normal.g - .5f), Mathf.Abs(normal.b - .5f)));
                    if (!float.IsFinite(deviation)) result.invalidNormal++;
                    else
                    {
                        result.maxEncodedNormalDeviation = Mathf.Max(result.maxEncodedNormalDeviation, deviation);
                        if (deviation > 1e-5f) result.nonNeutralNormalPixels++;
                    }
                }
                bool red = IsRed(color), green = IsGreen(color);
                if (red) result.red++;
                if (green) result.green++;
                if (maxRgb > .05f) result.visibleColor++;
                // LightingInputs.shader: R=linear eye depth, G=raw depth。
                float rawDepth = capture.DepthPixels[index].g;
                if (!float.IsFinite(rawDepth))
                {
                    result.invalidRawDepth++;
                    continue;
                }
                result.minRawDepth = Mathf.Min(result.minRawDepth, rawDepth);
                result.maxRawDepth = Mathf.Max(result.maxRawDepth, rawDepth);
                if (Mathf.Abs(rawDepth - clearDepth) <= 1e-7f) continue;
                result.rawDepthPixels++;
                if (red || green) result.checkerDepth++;
            }
            return result;
        }

        [Serializable]
        private sealed class BrgImageSignal
        {
            public int pixelCount, red, green, visibleColor, rawDepthPixels, checkerDepth, invalidRawDepth;
            public float minRawDepth = 1f, maxRawDepth;
            public int invalidColor, invalidNormal, nonNeutralNormalPixels;
            public float maxColor, maxEncodedNormalDeviation;
        }

        [Serializable]
        private sealed class BrgRebuildReport
        {
            public string preparation;
            public List<BrgRebuildState> states = new();
            public int rebuildAttemptDelta, generationDelta;
            public int redBefore, greenBefore, redAfter, greenAfter;
            public int checkerDepthBefore, checkerDepthAfter, commonCheckerDepth;
            public BrgImageSignal coldSignal;
            public float changedClassFraction, changedDepthCoverageFraction, maxRawDepthError, meanRawDepthError;
            public bool passed, readResidentGpu;
        }

        [Serializable]
        private sealed class BrgRebuildState
        {
            public int captureSequence;
            public BrgRenderedCamera renderedCamera;
            public string stage, cameraEntityId, cameraGameObjectEntityId, rebuildReasons, lastFailure;
            public string packets, packetBuffer, drawCommands, residents, residentBuffer, registrations;
            public int generation, rebuildAttempts, residentCount, cameraCullCount, sequence, visible, commands;
            public bool active, receiverEnabled, receiverActive, receiverSuppressed, hasCulling;
        }

        private static string CompareSurface(
            LightingVerificationCaptureService.Capture reference,
            LightingVerificationCaptureService.Capture candidate)
        {
            Assert.That(candidate.Width, Is.EqualTo(reference.Width));
            Assert.That(candidate.Height, Is.EqualTo(reference.Height));
            int red = 0, green = 0, changed = 0, measured = 0;
            for (int y = 4; y < reference.Height - 4; y++)
            for (int x = 4; x < reference.Width - 4; x++)
            {
                if (!Interior(reference.Mask, reference.Width, x, y) ||
                    !Interior(candidate.Mask, candidate.Width, x, y)) continue;
                int index = y * reference.Width + x;
                Color a = reference.Pixels[index];
                Color b = candidate.Pixels[index];
                bool aRed = IsRed(a), aGreen = IsGreen(a);
                bool bRed = IsRed(b), bGreen = IsGreen(b);
                if (!aRed && !aGreen && !bRed && !bGreen) continue;
                measured++;
                if (aRed) red++;
                if (aGreen) green++;
                if (aRed != bRed || aGreen != bGreen) changed++;
            }
            float changedFraction = measured > 0 ? (float)changed / measured : 1f;
            Assert.That(measured, Is.GreaterThan(4096), "Surface checker is not visibly sampled.");
            Assert.That(red, Is.GreaterThan(1024), "Red checker cells are not visible.");
            Assert.That(green, Is.GreaterThan(1024), "Green checker cells are not visible.");
            Assert.That(changedFraction, Is.LessThanOrEqualTo(.005f),
                $"Surface checker moved: changed={changed}, measured={measured}");
            return $"measured={measured}, red={red}, green={green}, " +
                $"changed={changed}, changedFraction={changedFraction:R}";
        }

        // 各組み合わせは、フレームを進める本体（SurfaceInputsCore）を呼ぶ薄い[UnityTest]です。
        // Forward の BRG 行は、Fail Closed の遮断を検査する別の試験で扱う（上の注記と同じ）。
        [UnityTest] public IEnumerator SurfaceInputs_Forward_Native() => SurfaceInputsCore(RenderingRegressionRenderingMode.Forward, false, false);
        [UnityTest] public IEnumerator SurfaceInputs_ForwardPlus_Native() => SurfaceInputsCore(RenderingRegressionRenderingMode.ForwardPlus, false, false);
        [UnityTest] public IEnumerator SurfaceInputs_Forward_TerminalNative() => SurfaceInputsCore(RenderingRegressionRenderingMode.Forward, true, false);
        [UnityTest] public IEnumerator SurfaceInputs_ForwardPlus_TerminalNative() => SurfaceInputsCore(RenderingRegressionRenderingMode.ForwardPlus, true, false);
        [UnityTest] public IEnumerator SurfaceInputs_ForwardPlus_Brg() => SurfaceInputsCore(RenderingRegressionRenderingMode.ForwardPlus, false, true);
        [UnityTest] public IEnumerator SurfaceInputs_ForwardPlus_TerminalBrg() => SurfaceInputsCore(RenderingRegressionRenderingMode.ForwardPlus, true, true);

        private IEnumerator SurfaceInputsCore(
            RenderingRegressionRenderingMode mode, bool terminalOffset, bool brg)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False);
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            LightmapData[] previousLightmaps = LightmapSettings.lightmaps;
            LightmapsMode previousLightmapMode = LightmapSettings.lightmapsMode;
            Mesh ownedMesh = null;
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") +
                $"-{mode}-{(terminalOffset ? "translated" : "origin")}-{(brg ? "brg" : "legacy")}";
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalSurfaceInputs", runId));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "evidence-policy.txt"),
                "SurfaceInputs PNG/JSON/metrics and in-memory HDR/Depth/Normals are retained. " +
                "EXR is intentionally omitted for this repeated test only; other captures retain EXR.");
            var results = new List<string>();
            bool previousPngOnly = surfaceInputsPngOnly;
            surfaceInputsPngOnly = true;
            RadialLoadedScenesScope radialScope = null;
            try
            {
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは標準状態です。HEADまでと同じRadial状態で測るため、このSceneだけを切り替えます。
                radialScope = RadialLoadedScenesScope.Enter(scene);
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName).enabled = false;
                foreach (Renderer marker in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(true)))
                    if (marker != receiver) marker.enabled = false;
                if (terminalOffset)
                {
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        Vector3 position = root.transform.position + new Vector3(74f, 364f, -2419f);
                        if (root.TryGetComponent(out Omni.Logical.Transform logical))
                        {
                            Assert.That(Omni.Logical.Vector3.TryFromFloat3(position, out var logicalPosition), Is.True);
                            logical.LocalPosition = logicalPosition;
                            logical.SyncUnityTransform();
                        }
                        else root.transform.position = position;
                    }
                }
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera, mode, out string reason), Is.True, reason);
                camera.enabled = brg;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                radial.SetViewScale(1f / (1f));
                MeshFilter filter = receiver.GetComponent<MeshFilter>();
                ownedMesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                ownedMesh.name = "Decal input verification owned mesh";
                // UV0とは異なるUV1とSTを渡し、BaseMapの一致をLightmapの証拠にしません。
                ownedMesh.uv2 = ownedMesh.uv.Select(uv => new Vector2(1f - uv.y, uv.x)).ToArray();
                filter.sharedMesh = ownedMesh;
                // 実行時メッシュの差し替えの後、BRGが新しい描画を出すまでEditorの更新を進める。
                for (int warm = 0; warm < 8; warm++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                if (brg)
                {
                    RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                    string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                        .PrepareLoadedSceneSidecarsForAutomation();
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True, preparation);
                }
                // The receiver is the only enabled surface in this isolated input fixture.
                // Use actual camera depth rather than introducing an independent draw before the measured passes.
                using var footprint = CaptureWithShaderDiagnostics(camera, receiver, directory, "opaque-footprint",
                    captureRendererMask: drawIndependentFootprintMask);
                Assert.That(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(false))
                    .Count(renderer => renderer.enabled), Is.EqualTo(1));
                for (int pixel = 0; pixel < footprint.Mask.Length; pixel++)
                {
                    float rawDepth = footprint.DepthPixels[pixel].g;
                    footprint.Mask[pixel] = float.IsFinite(rawDepth) && (SystemInfo.usesReversedZBuffer
                        ? rawDepth > 1e-7f : rawDepth < 1f - 1e-7f);
                }
                Assert.That(footprint.Pixels.Count(pixel => IsRed(pixel) || IsGreen(pixel)), Is.GreaterThan(4096),
                    "The initial opaque floor must really be drawn before input comparisons.");
                Assert.That(footprint.Mask.Count(value => value), Is.GreaterThan(4096));
                foreach (string input in new[] { "normal", "alpha", "static-lightmap" })
                {
                    string materialPath = input == "normal" ? DecalVerificationSceneBuilder.NormalCheckerMaterialPath :
                        input == "alpha" ? DecalVerificationSceneBuilder.AlphaCheckerMaterialPath :
                        DecalVerificationSceneBuilder.LightmapCheckerMaterialPath;
                    Material source = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                    Assert.That(source, Is.Not.Null, "Run build-decal-verification first: " + materialPath);
                    Material material = DecalVerificationSceneBuilder.RadialVersionOf(source);
                    Assert.That(material, Is.Not.Null);
                    receiver.sharedMaterial = material;
                    bool lightmap = input == "static-lightmap";
                    foreach (Light light in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>(true)))
                        light.enabled = !lightmap;
                    receiver.lightmapIndex = lightmap ? 0 : -1;
                    receiver.lightmapScaleOffset = new Vector4(.73f, .67f, .11f, .17f);
                    LightmapSettings.lightmapsMode = LightmapsMode.NonDirectional;
                    Texture2D lightmapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(DecalVerificationSceneBuilder.LightmapCheckerTexturePath);
                    Assert.That(lightmapTexture, Is.Not.Null);
                    LightmapSettings.lightmaps = lightmap
                        ? new[] { new LightmapData { lightmapColor = lightmapTexture } }
                        : Array.Empty<LightmapData>();
                    if (brg)
                    {
                        string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                            .PrepareLoadedSceneSidecarsForAutomation();
                        RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        // 再構築の後、BRGの描画が出るまでEditorの更新を進める。
                        for (int warm = 0; warm < 8; warm++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                        Assert.That(RadialSceneBatchRendererService.IsActive, Is.True, preparation);
                        Assert.That(receiver.forceRenderingOff, Is.True);
                    }
                    var captures = new List<LightingVerificationCaptureService.Capture>();
                    try
                    {
                        float[] steps = { 1f, .1f, .01f, 1f };
                        for (int stepIndex = 0; stepIndex < steps.Length; stepIndex++)
                        {
                            radial.SetViewScale(1f / (steps[stepIndex]));
                            string stem = input + "-" + stepIndex;
                            var capture = CaptureWithShaderDiagnostics(camera, receiver, directory, stem,
                                captureRendererMask: false);
                            captures.Add(capture);
                            Assert.That(capture.RadialActive, Is.True);
                            AssertStepCurve(capture, steps[stepIndex]);
                            Assert.That(capture.ViewMatrix, Is.EqualTo(footprint.ViewMatrix));
                            if (input == "alpha")
                            {
                                bool[] depthOnly = CaptureDepthOnlyCoverage(camera, receiver, capture, directory, stem,
                                    writeExr: !surfaceInputsPngOnly);
                                results.Add(stem + ": " + CompareAlphaPassCoverage(capture, footprint.Mask, depthOnly));
                            }
                            if (stepIndex > 0)
                                results.Add(stem + ": " + CompareInputChecker(captures[0], capture, footprint.Mask, input));
                        }
                    }
                    finally
                    {
                        foreach (var capture in captures) capture.Dispose();
                    }
                }
                File.WriteAllLines(Path.Combine(directory, "result.txt"), results);
                TestContext.WriteLine(directory + "\n" + string.Join("\n", results));
            }
            finally
            {
                radialScope?.Dispose();
                surfaceInputsPngOnly = previousPngOnly;
                File.WriteAllLines(Path.Combine(directory, "measurements.txt"), results);
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                try
                {
                    if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                        EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    LightmapSettings.lightmapsMode = previousLightmapMode;
                    LightmapSettings.lightmaps = previousLightmaps;
                }
                finally
                {
                    if (ownedMesh != null) UnityEngine.Object.DestroyImmediate(ownedMesh);
                    RadialSceneBatchRendererService.SetMode(previousBackend);
                    RadialSceneBatchRendererService.RequestRebuild();
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                }
            }
            // 後始末の再構築を、この試験の中で処理し終える。次の試験（BRGの世代を見る試験）の最初の更新で、
            // 持ち越した再構築が世代を動かさないようにするため。
            for (int settle = 0; settle < 8; settle++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
        }

        private static string CompareInputChecker(LightingVerificationCaptureService.Capture reference,
            LightingVerificationCaptureService.Capture candidate, bool[] footprint, string input)
        {
            int measured = 0, positive = 0, negative = 0, changed = 0, candidatePositive = 0, candidateNegative = 0;
            double positiveLuminance = 0d, negativeLuminance = 0d;
            for (int y = 4; y < reference.Height - 4; y++)
            for (int x = 4; x < reference.Width - 4; x++)
            {
                if (!Interior(footprint, reference.Width, x, y)) continue;
                int index = y * reference.Width + x;
                int a = ClassifyInput(reference, index, input);
                int b = ClassifyInput(candidate, index, input);
                measured++;
                if (a > 0) { positive++; positiveLuminance += InputLuminance(reference.Pixels[index]); }
                if (a < 0) { negative++; negativeLuminance += InputLuminance(reference.Pixels[index]); }
                if (b > 0) candidatePositive++;
                if (b < 0) candidateNegative++;
                if (a != b) changed++;
            }
            Assert.That(measured, Is.GreaterThan(4096), input);
            Assert.That(Math.Min(positive, candidatePositive), Is.GreaterThan(1024), input + " first checker value missing");
            Assert.That(Math.Min(negative, candidateNegative), Is.GreaterThan(1024), input + " second checker value missing");
            float changedFraction = (float)changed / measured;
            string result = $"{input}: pixels={measured}, positive={positive}, negative={negative}, changed={changed}, changedFraction={changedFraction:R}";
            Assert.That(changedFraction, Is.LessThanOrEqualTo(.005f), result);
            if (input == "normal")
            {
                // DepthNormalsのcheckerだけでなく、本番Forwardで法線が照明へ寄与することも要求します。
                double contrast = Math.Abs(positiveLuminance / positive - negativeLuminance / negative);
                Assert.That(contrast, Is.GreaterThan(.03d), "Normal map does not contribute to Forward lighting.");
                result += $", forwardNormalContrast={contrast:R}";
            }
            return result;
        }

        private static int ClassifyInput(LightingVerificationCaptureService.Capture capture, int index, string input)
        {
            if (input == "normal")
            {
                float x = capture.NormalPixels[index].r * 2f - 1f;
                return x > .2f ? 1 : x < -.2f ? -1 : 0;
            }
            if (input == "alpha") return InputLuminance(capture.Pixels[index]) > .15f ? 1 : -1;
            return IsRed(capture.Pixels[index]) ? 1 : IsGreen(capture.Pixels[index]) ? -1 : 0;
        }

        private static float InputLuminance(Color value) => .2126f * value.r + .7152f * value.g + .0722f * value.b;

        private static string CompareAlphaPassCoverage(LightingVerificationCaptureService.Capture capture,
            bool[] footprint, bool[] depthOnly)
        {
            int measured = 0, visible = 0, holes = 0, disagreement = 0;
            for (int y = 4; y < capture.Height - 4; y++)
            for (int x = 4; x < capture.Width - 4; x++)
            {
                if (!Interior(footprint, capture.Width, x, y)) continue;
                int index = y * capture.Width + x;
                bool color = InputLuminance(capture.Pixels[index]) > .15f;
                Color encodedNormal = capture.NormalPixels[index];
                Vector3 normal = new Vector3(encodedNormal.r, encodedNormal.g, encodedNormal.b) * 2f - Vector3.one;
                bool depthNormals = normal.y > .9f;
                float rawDepth = capture.DepthPixels[index].g;
                bool depth = SystemInfo.usesReversedZBuffer ? rawDepth > 1e-7f : rawDepth < 1f - 1e-7f;
                measured++;
                if (color) visible++; else holes++;
                if (color != depthNormals || color != depth || color != depthOnly[index]) disagreement++;
            }
            string result = $"alpha passes: measured={measured}, visible={visible}, holes={holes}, disagreement={disagreement}";
            Assert.That(Math.Min(visible, holes), Is.GreaterThan(1024), result);
            Assert.That((float)disagreement / measured, Is.LessThanOrEqualTo(.005f), result);
            return result;
        }

        /// <summary>Fixtures/RenderingCoverage/Decal の生成済み DepthOnly を明示描画し、CameraのDepthNormals経路と照合します。</summary>
        private static bool[] CaptureDepthOnlyCoverage(Camera camera, Renderer receiver,
            LightingVerificationCaptureService.Capture capture, string directory, string stem, bool writeExr = true)
        {
            Material material = receiver.sharedMaterial;
            int pass = material.FindPass("DepthOnly");
            Assert.That(pass, Is.GreaterThanOrEqualTo(0));
            var target = new RenderTexture(capture.Width, capture.Height, 24, RenderTextureFormat.ARGBFloat,
                RenderTextureReadWrite.Linear) { name = "Decal alpha DepthOnly verification" };
            var readback = new Texture2D(capture.Width, capture.Height, TextureFormat.RGBAFloat, false, true);
            var maskPreview = new Texture2D(capture.Width, capture.Height, TextureFormat.RGBA32, false, true);
            RenderTexture previousActive = RenderTexture.active;
            var command = new CommandBuffer { name = "Decal generated DepthOnly coverage" };
            try
            {
                Assert.That(target.Create(), Is.True);
                command.SetRenderTarget(target);
                command.ClearRenderTarget(true, true, new Color(-1f, -1f, -1f, -1f));
                using (var surfaceDraw = new LightingVerificationCaptureService.CapturedSurfaceDrawScope(command, camera, capture))
                    surfaceDraw.Draw(receiver, material, 0, pass);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0f, 0f, capture.Width, capture.Height), 0, 0, false);
                readback.Apply(false, false);
                if (writeExr)
                    File.WriteAllBytes(Path.Combine(directory, stem + "-depth-only-raw.exr"),
                        readback.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                Color[] pixels = readback.GetPixels();
                bool[] coverage = pixels.Select(pixel => float.IsFinite(pixel.r) && pixel.r >= 0f && pixel.r <= 1f).ToArray();
                Assert.That(coverage.Count(value => value), Is.GreaterThan(1024), "DepthOnly draw is empty.");
                for (int index = 0; index < pixels.Length; index++) pixels[index] = coverage[index] ? Color.white : Color.black;
                maskPreview.SetPixels(pixels);
                maskPreview.Apply(false, false);
                File.WriteAllBytes(Path.Combine(directory, stem + "-depth-only.png"), maskPreview.EncodeToPNG());
                return coverage;
            }
            finally
            {
                command.Release();
                RenderTexture.active = previousActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(maskPreview);
            }
        }

        [TestCase(RenderingRegressionRenderingMode.Forward, false, false)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, false, false)]
        [TestCase(RenderingRegressionRenderingMode.Forward, true, false)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, true, false)]
        // Forward の BRG 行は、Fail Closed の遮断を検査する別の試験で扱う（上の注記と同じ）。
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, false, true)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, true, true)]
        public void Checker_RemainsAttachedWhenOctaveStepChanges(
            RenderingRegressionRenderingMode mode, bool terminalOffset, bool brg)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "Decal GPU test requires saved scenes before restoring the scene setup.");
            }
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + mode +
                (terminalOffset ? "-translated" : "-origin") + (brg ? "-brg" : "-legacy");
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalOctave", runId));
            Directory.CreateDirectory(directory);
            var measurements = new List<Comparison>();
            RadialLoadedScenesScope radialScope = null;
            try
            {
                // 通常Rendererの深度復元を単独で測定します。backendと元Sceneはfinallyで復元します。
                RadialSceneBatchRendererService.SetMode(brg
                    ? RadialSceneBatchBackendMode.BatchRendererGroup
                    : RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは標準状態です。HEADまでと同じRadial状態で測るため、このSceneだけを切り替えます。
                radialScope = RadialLoadedScenesScope.Enter(scene);
                if (brg)
                {
                    string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                        .PrepareLoadedSceneSidecarsForAutomation();
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True,
                        preparation + "; " + RadialSceneBatchRendererService.LastFailureReason);
                }
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                DecalProjector projector = Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName);
                if (terminalOffset)
                {
                    // Terminalのrootと同じ平行移動。相対配置を保ち、絶対座標中継の桁落ちだけを強めます。
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        Vector3 position = root.transform.position + new Vector3(74f, 364f, -2419f);
                        if (root.TryGetComponent(out Omni.Logical.Transform logical))
                        {
                            Assert.That(Omni.Logical.Vector3.TryFromFloat3(position, out var logicalPosition), Is.True);
                            logical.LocalPosition = logicalPosition;
                            logical.SyncUnityTransform();
                        }
                        else
                        {
                            root.transform.position = position;
                        }
                    }
                }
                Assert.That(projector.material, Is.Not.Null);
                Assert.That(projector.enabled, Is.True);
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                Assert.That(radial, Is.Not.Null);
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera, mode, out string reason), Is.True, reason);
                string technique = ObserveDecalTechnique(camera, mode, out string rendererDataPath, out int techniqueValue);
                camera.enabled = brg;
                if (brg)
                {
                    // Renderer選択とCamera有効化の後に、そのCameraを含むBRG世代を確定する。
                    RadialSceneBatchRendererService.RequestRebuild();
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                }
                if (!brg) radial.enabled = false;
                using var standard = brg ? null : CaptureWithShaderDiagnostics(
                    camera, receiver, directory, "standard");
                if (!brg) radial.enabled = true;
                radial.SetViewScale(1f / (1f));
                using var one = CaptureWithShaderDiagnostics(camera, receiver, directory, "octave-1");
                if (brg)
                    File.WriteAllText(Path.Combine(directory, "octave-1-brg.json"),
                        JsonUtility.ToJson(ReadBrgRebuildState(camera, receiver, "after-first-capture", false), true));
                radial.SetViewScale(1f / (0.1f));
                using var tenth = CaptureWithShaderDiagnostics(camera, receiver, directory, "octave-0p1");
                radial.SetViewScale(1f / (0.01f));
                using var small = CaptureWithShaderDiagnostics(camera, receiver, directory, "octave-0p01");
                Assert.That(one.HasRadialSnapshot && one.RadialActive, Is.True, "Radial capture must use a Radial camera packet.");
                Assert.That(small.HasRadialSnapshot && small.RadialActive, Is.True);
                if (!brg) Assert.That(standard.RadialActive, Is.False);
                AssertStepCurve(one, 1f);
                AssertStepCurve(tenth, .1f);
                AssertStepCurve(small, .01f);
                if (brg)
                {
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True,
                        RadialSceneBatchRendererService.LastFailureReason);
                    Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.GreaterThan(0));
                    Assert.That(receiver.forceRenderingOff, Is.True);
                }
                Vector3 expectedCameraPosition = terminalOffset
                    ? new Vector3(74f, 372f, -2428f)
                    : new Vector3(0f, 8f, -9f);
                Assert.That(Vector3.Distance(one.CameraPosition, expectedCameraPosition), Is.LessThan(1e-4f),
                    "The camera must be captured at the requested fixture offset.");
                if (!brg)
                {
                    Assert.That(standard.CameraPosition, Is.EqualTo(one.CameraPosition));
                    Assert.That(standard.ViewMatrix, Is.EqualTo(one.ViewMatrix));
                }
                Assert.That(one.CameraPosition, Is.EqualTo(small.CameraPosition));
                Assert.That(one.ViewMatrix, Is.EqualTo(small.ViewMatrix));
                if (!brg) measurements.Add(Compare(standard, one, "standard-to-1"));
                measurements.Add(Compare(one, tenth, "1-to-0p1"));
                if (!brg) measurements.Add(Compare(standard, small, "standard-to-0p01"));
                measurements.Add(Compare(one, small, "1-to-0p01"));
                var report = new Report
                {
                    runId = runId, renderer = mode.ToString(), technique = technique,
                    rendererDataPath = rendererDataPath, techniqueValue = techniqueValue,
                    terminalOffset = terminalOffset, cameraPosition = one.CameraPosition,
                    radialScale = Omni.RadialSettings.RadialScale,
                    log2ViewScale = one.RadialGpuFrame.Log2ViewScale,
                    log2ViewScaleTenth = tenth.RadialGpuFrame.Log2ViewScale,
                    log2ViewScaleSmall = small.RadialGpuFrame.Log2ViewScale,
                    comparisons = measurements.ToArray()
                };
                string json = JsonUtility.ToJson(report, true);
                File.WriteAllText(Path.Combine(directory, "result.json"), json);
                TestContext.WriteLine(directory + "\n" + json);
                if (brg && measurements.Any(result => result.measuredPixels == 0))
                {
                    // 同じBRGカメラ・受け手でProjectorだけを変え、床の描画欠落を切り分けます。
                    projector.enabled = false;
                    radial.SetViewScale(1f);
                    using var floor = CaptureWithShaderDiagnostics(camera, receiver, directory, "floor-projector-disabled",
                        captureRendererMask: false);
                    File.WriteAllText(Path.Combine(directory, "floor-projector-disabled-brg.json"),
                        JsonUtility.ToJson(ReadBrgRebuildState(camera, receiver, "after-projector-disabled", false), true));
                }
                Assert.That(measurements.All(result => result.passed), Is.True,
                    "Checker projection changed or the decal was not drawn. Evidence: " + directory + "\n" + json);
            }
            finally
            {
                radialScope?.Dispose();
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                try
                {
                    // TestRunnerは最初のケースへ保存pathのない空Sceneを渡すことがあります。
                    if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                        EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else
                        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                finally
                {
                    RadialSceneBatchRendererService.SetMode(previousBackend);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                }
            }
        }

        /// <summary>
        /// 段（旧 OctaveStep の値 s）の撮影が、意図した曲線で描かれたかを確かめます。写像は S = 1 の Smooth Log ひとつだけなので
        /// （2026-10-04）、段は View Scale M = 1/s として与え（<see cref="RadialCamera.SetViewScale"/>）、GPU の packet では
        /// RadialScale が常に 1、Log2ViewScale が log2(1/s) になります。旧来の「S = s、M = 1」と同じ形の曲線です。
        /// </summary>
        private static void AssertStepCurve(LightingVerificationCaptureService.Capture capture, float step)
        {
            Assert.That(capture.RadialGpuFrame.Log2ViewScale, Is.EqualTo(Mathf.Log(1f / step, 2f)).Within(1e-4f),
                $"The step {step} must reach the GPU packet as the view scale M = 1/{step}.");
        }

        private static string ObserveDecalTechnique(Camera camera, RenderingRegressionRenderingMode mode,
            out string rendererDataPath, out int techniqueValue)
        {
            rendererDataPath = mode == RenderingRegressionRenderingMode.ForwardPlus
                ? RenderingRegressionSceneBuilder.ForwardPlusRendererPath
                : RenderingRegressionSceneBuilder.ForwardRendererPath;
            UniversalRendererData expectedData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererDataPath);
            Assert.That(expectedData, Is.Not.Null);
            Assert.That(UniversalRenderPipeline.asset, Is.Not.Null);
            using var cameraData = new SerializedObject(camera.GetUniversalAdditionalCameraData());
            SerializedProperty rendererIndex = cameraData.FindProperty("m_RendererIndex");
            Assert.That(rendererIndex, Is.Not.Null);
            var registeredData = UniversalRenderPipeline.asset.rendererDataList;
            Assert.That(rendererIndex.intValue, Is.InRange(0, registeredData.Length - 1));
            Assert.That(registeredData[rendererIndex.intValue], Is.SameAs(expectedData),
                "The camera must use the requested fixture renderer data.");
            DecalRendererFeature[] features = expectedData.rendererFeatures.OfType<DecalRendererFeature>()
                .Where(feature => feature.isActive).ToArray();
            Assert.That(features.Length, Is.EqualTo(1), "The fixture requires exactly one active decal feature.");
            using var featureData = new SerializedObject(features[0]);
            SerializedProperty technique = featureData.FindProperty("m_Settings.technique");
            Assert.That(technique, Is.Not.Null);
            Assert.That(technique.propertyType, Is.EqualTo(SerializedPropertyType.Enum));
            techniqueValue = technique.intValue;
            Assert.That(techniqueValue, Is.EqualTo(1), "This fixture verifies the explicitly selected DBuffer technique.");
            return technique.enumNames[technique.enumValueIndex];
        }

        private static bool IsCyan(Color pixel) => pixel.g > pixel.r * 1.5f && pixel.b > pixel.r * 1.5f && pixel.g > 0.05f;
        private static bool IsMagenta(Color pixel) => pixel.r > pixel.g * 1.5f && pixel.b > pixel.g * 1.5f && pixel.r > 0.05f;
        private static bool IsRed(Color pixel) => pixel.r > pixel.g * 1.6f && pixel.r > pixel.b * 1.6f && pixel.r > .05f;
        private static bool IsGreen(Color pixel) => pixel.g > pixel.r * 1.6f && pixel.g > pixel.b * 1.6f && pixel.g > .05f;
        private static bool IsOrange(Color pixel) => pixel.r > pixel.g * 1.5f && pixel.g > pixel.b * 2f && pixel.g > .015f;
        private static bool IsBlue(Color pixel) => pixel.b > pixel.r * 1.5f && pixel.b > pixel.g * 1.5f && pixel.b > .05f;

        private static Comparison Compare(LightingVerificationCaptureService.Capture reference,
            LightingVerificationCaptureService.Capture candidate, string name, bool terminalPalette = false)
        {
            Func<Color, bool> firstColor = terminalPalette ? IsOrange : IsCyan;
            Func<Color, bool> secondColor = terminalPalette ? IsBlue : IsMagenta;
            var errors = new List<float>();
            int cyanA = 0, cyanB = 0, magentaA = 0, magentaB = 0, changed = 0;
            double luminanceA = 0d, luminanceB = 0d;
            int width = reference.Width;
            int height = reference.Height;
            Assert.That(candidate.Width, Is.EqualTo(width));
            Assert.That(candidate.Height, Is.EqualTo(height));
            Assert.That(reference.Mask.Length, Is.EqualTo(width * height));
            Assert.That(candidate.Mask.Length, Is.EqualTo(width * height));
            int referenceMaskPixels = 0, candidateMaskPixels = 0, commonMaskPixels = 0;
            for (int index = 0; index < reference.Mask.Length; index++)
            {
                if (reference.Mask[index]) { referenceMaskPixels++; }
                if (candidate.Mask[index]) { candidateMaskPixels++; }
                if (reference.Mask[index] && candidate.Mask[index]) { commonMaskPixels++; }
            }
            for (int y = 4; y < height - 4; y++)
            for (int x = 4; x < width - 4; x++)
            {
                if (!Interior(reference.Mask, width, x, y) || !Interior(candidate.Mask, width, x, y)) continue;
                int index = y * width + x;
                Color a = reference.Pixels[index];
                Color b = candidate.Pixels[index];
                // 模様の位置を測る領域です。周辺の無彩色床の照明差はこのDecal契約に含めません。
                // どちらか一方に色がある画素を残すので、模様の欠落や移動も必ず誤差になります。
                if (!firstColor(a) && !secondColor(a) && !firstColor(b) && !secondColor(b)) continue;
                if (firstColor(a)) cyanA++;
                if (firstColor(b)) cyanB++;
                if (secondColor(a)) magentaA++;
                if (secondColor(b)) magentaB++;
                if (firstColor(a) != firstColor(b) || secondColor(a) != secondColor(b)) changed++;
                luminanceA += .2126 * a.r + .7152 * a.g + .0722 * a.b;
                luminanceB += .2126 * b.r + .7152 * b.g + .0722 * b.b;
                float error = Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)) /
                    Mathf.Max(.05f, a.r, a.g, a.b);
                errors.Add(float.IsFinite(error) ? error : float.MaxValue);
            }
            errors.Sort();
            int count = errors.Count;
            var result = new Comparison
            {
                name = name,
                firstColor = terminalPalette ? "orange" : "cyan", secondColor = terminalPalette ? "blue" : "magenta",
                measuredPixels = count,
                referenceMaskPixels = referenceMaskPixels,
                candidateMaskPixels = candidateMaskPixels,
                commonMaskPixels = commonMaskPixels,
                maskCoverageAreaRatio = Math.Max(referenceMaskPixels, candidateMaskPixels) > 0
                    ? (float)commonMaskPixels / Math.Max(referenceMaskPixels, candidateMaskPixels) : 0f,
                cyanReference = count > 0 ? (float)cyanA / count : 0f,
                cyanCandidate = count > 0 ? (float)cyanB / count : 0f,
                magentaReference = count > 0 ? (float)magentaA / count : 0f,
                magentaCandidate = count > 0 ? (float)magentaB / count : 0f,
                changedColorFraction = count > 0 ? (float)changed / count : 1f,
                rgbErrorP95 = count > 0 ? errors[Mathf.CeilToInt(count * .95f) - 1] : float.MaxValue,
                luminanceRatio = luminanceA > 0 ? (float)(luminanceB / luminanceA) : 0f
            };
            // p95だけでは見落とす細いchecker境界の滑りも、色分類が変わる割合で検出します。
            result.passed = count >= 4096 && result.maskCoverageAreaRatio >= .99f &&
                result.cyanReference >= .05f && result.cyanCandidate >= .05f &&
                result.magentaReference >= .05f && result.magentaCandidate >= .05f && result.rgbErrorP95 <= .05f &&
                result.changedColorFraction <= .005f && result.luminanceRatio >= .95f && result.luminanceRatio <= 1.05f;
            return result;
        }

        private static bool Interior(bool[] mask, int width, int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
            {
                if (!mask[(y + dy) * width + x + dx]) return false;
            }
            return true;
        }

        [Serializable]
        private sealed class Report
        {
            public string runId;
            public string renderer;
            public string technique;
            public string rendererDataPath;
            public int techniqueValue;
            public bool terminalOffset;
            public Vector3 cameraPosition;
            public float radialScale, log2ViewScale, log2ViewScaleTenth, log2ViewScaleSmall;
            public Comparison[] comparisons;
        }

        [Serializable]
        private sealed class Comparison
        {
            public string name;
            public string firstColor, secondColor;
            public int measuredPixels;
            public int referenceMaskPixels, candidateMaskPixels, commonMaskPixels;
            public float maskCoverageAreaRatio;
            public float cyanReference, cyanCandidate, magentaReference, magentaCandidate;
            public float rgbErrorP95, luminanceRatio, changedColorFraction;
            public bool passed;
        }
    }
}
