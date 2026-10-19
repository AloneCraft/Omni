using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Verification.Tests
{
    public sealed partial class DecalVerificationSceneTests
    {
        /// <summary>UIが選ぶ床の永続材質・quad・Legacy除外が、Scene保存/再読込で失われないことを確認します。</summary>
        [UnityTest]
        public IEnumerator FloorUvDemo_PersistentReferencesSurviveSaveReload()
        {
            LegacyFloorUvDemoBuilder.EnsureSource();
            foreach (Scene scene in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt))
                Assert.That(scene.isDirty, Is.False, "元の未保存Sceneを閉じません。");
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            bool restorable = setup.Any(item => item.isActive && item.isLoaded && !string.IsNullOrEmpty(item.path));
            NewSceneSetup bootstrap = NewSceneSetup.EmptyScene;
            if (!restorable)
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene initial = SceneManager.GetActiveScene();
                Assert.That(initial.path, Is.Empty);
                GameObject[] roots = initial.GetRootGameObjects();
                bool defaults = roots.Length == 2 && roots.Count(item => item.name == "Main Camera" && item.GetComponent<Camera>() != null) == 1 &&
                    roots.Count(item => item.name == "Directional Light" && item.GetComponent<Light>() != null) == 1 &&
                    roots.All(item => item.transform.childCount == 0 && item.GetComponents<Component>().All(component =>
                        component is Transform || component is Camera || component is AudioListener || component is Light ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData" ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalLightData"));
                Assert.That(roots.Length == 0 || defaults, Is.True, "未知の未保存Sceneは破棄しません。");
                if (defaults) bootstrap = NewSceneSetup.DefaultGameObjects;
            }
            string[] paths = { LegacyFloorUvDemoBuilder.ScenePath, DecalVerificationSceneBuilder.DemoScenePath,
                LegacyFloorUvDemoBuilder.CurrentMaterialPath, LegacyFloorUvDemoBuilder.HistoricalMaterialPath,
                LegacyFloorUvDemoBuilder.MeshPath, LegacyFloorUvDemoBuilder.SourceShaderPath, LegacyFloorUvDemoBuilder.ShaderPath };
            foreach (string path in paths) Assert.That(File.Exists(path), Is.True, "BuildSceneを先に明示実行してください: " + path);
            var hashes = paths.Concat(paths.Select(path => path + ".meta")).ToDictionary(path => path, LegacyFloorUvDemoBuilder.FileSha256);
            var guids = paths.ToDictionary(path => path, AssetDatabase.AssetPathToGUID);
            RadialSceneBatchBackendMode backend = RadialBatchRendererRegistry.Mode;
            bool warp = RadialGlobalRenderSystem.WarpEnabled;
            int diagnostic = Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled");
            int diagnosticMask = Shader.GetGlobalInteger("_OmniRadialDiagnosticMask");
            string copy = null;
            bool ownedCopy = false;
            try
            {
                Scene opened = EditorSceneManager.OpenScene(LegacyFloorUvDemoBuilder.ScenePath, OpenSceneMode.Single);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                MeshRenderer floor = AssertSavedFloorReferences(opened, historical: false);
                DecalOctaveDemoWindow.ApplyFloorMaterial(floor, historical: true);
                AssertSavedFloorReferences(opened, historical: true);
                Assert.That(EditorUtility.IsDirty(floor.sharedMaterial), Is.False, "UIは材質assetを編集しません。");
                if (!AssetDatabase.IsValidFolder("Assets/Omni/Development/Tests/Temp"))
                    AssetDatabase.CreateFolder("Assets/Omni/Development/Tests", "Temp");
                copy = "Assets/Omni/Development/Tests/Temp/FloorUvPersistence_" + Guid.NewGuid().ToString("N") + ".unity";
                Assert.That(File.Exists(copy), Is.False);
                ownedCopy = true;
                Assert.That(EditorSceneManager.SaveScene(opened, copy, saveAsCopy: true), Is.True);
                Scene reloaded = EditorSceneManager.OpenScene(copy, OpenSceneMode.Single);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                AssertSavedFloorReferences(reloaded, historical: true);
                Assert.That(reloaded.isDirty, Is.False);
                // 元の永続Sceneはcurrentのまま。UIの変更は保存用copyにだけ保存した。
                opened = EditorSceneManager.OpenScene(LegacyFloorUvDemoBuilder.ScenePath, OpenSceneMode.Single);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                AssertSavedFloorReferences(opened, historical: false);
                foreach (var item in hashes) Assert.That(LegacyFloorUvDemoBuilder.FileSha256(item.Key), Is.EqualTo(item.Value), item.Key);
                foreach (var item in guids) Assert.That(AssetDatabase.AssetPathToGUID(item.Key), Is.EqualTo(item.Value));
                Assert.That(RadialBatchRendererRegistry.Mode, Is.EqualTo(backend));
                Assert.That(RadialGlobalRenderSystem.WarpEnabled, Is.EqualTo(warp));
                Assert.That(Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled"), Is.EqualTo(diagnostic));
                Assert.That(Shader.GetGlobalInteger("_OmniRadialDiagnosticMask"), Is.EqualTo(diagnosticMask));
            }
            finally
            {
                try
                {
                    if (restorable) EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else EditorSceneManager.NewScene(bootstrap, NewSceneMode.Single);
                }
                finally
                {
                    if (ownedCopy && File.Exists(copy)) Assert.That(AssetDatabase.DeleteAsset(copy), Is.True,
                        "テストが所有する保存copyを削除できません: " + copy);
                }
            }
        }

        private static MeshRenderer AssertSavedFloorReferences(Scene scene, bool historical)
        {
            MeshRenderer floor = LegacyFloorUvDemoBuilder.FindDemoComponent<MeshRenderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
            string expectedPath = historical ? LegacyFloorUvDemoBuilder.HistoricalMaterialPath : LegacyFloorUvDemoBuilder.CurrentMaterialPath;
            Material expected = AssetDatabase.LoadAssetAtPath<Material>(expectedPath);
            Assert.That(floor.sharedMaterial, Is.EqualTo(expected));
            Assert.That(EditorUtility.IsPersistent(expected) && expected.hideFlags == HideFlags.None, Is.True);
            // 保存契約は「保存ファイルのShader参照（GUID）」で確かめる。メモリ上のShaderのパスは、変換器が作る複製で変わるため使わない。
            string savedText = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(expectedPath));
            var savedShader = System.Text.RegularExpressions.Regex.Match(savedText, @"m_Shader: \{fileID: \d+, guid: ([0-9a-f]{32})");
            string wantedGuid = AssetDatabase.AssetPathToGUID(historical ? LegacyFloorUvDemoBuilder.ShaderPath : LegacyFloorUvDemoBuilder.StandardLitPath);
            Assert.That(savedShader.Success && savedShader.Groups[1].Value == wantedGuid, Is.True,
                "保存素材のShader参照がずれています: " + expectedPath);
            Mesh mesh = floor.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh, Is.EqualTo(AssetDatabase.LoadAssetAtPath<Mesh>(LegacyFloorUvDemoBuilder.MeshPath)));
            Assert.That(EditorUtility.IsPersistent(mesh) && mesh.hideFlags == HideFlags.None, Is.True);
            Assert.That(mesh.vertexCount, Is.EqualTo(4));
            Assert.That(mesh.triangles.Length, Is.EqualTo(6));
            var exclusion = floor.GetComponent<RadialSceneBatchRendererExclusion>();
            Assert.That(exclusion != null && exclusion.enabled && exclusion.hideFlags == HideFlags.None, Is.True);
            Assert.That(floor.forceRenderingOff, Is.False, "永続の除外指定が床のnative描画へ反映されていません。");
            Assert.That(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)).All(item => !item.enabled), Is.True);
            Assert.That(expected.GetTexture("_BaseMap"), Is.EqualTo(AssetDatabase.LoadAssetAtPath<Texture2D>(DecalVerificationSceneBuilder.TerminalCheckerTexturePath)));
            Assert.That(expected.GetTexture("_MainTex"), Is.EqualTo(expected.GetTexture("_BaseMap")),
                "URP材質検査による保存時のalias修正を必要としない生成物であること。");
            return floor;
        }
    }
}
