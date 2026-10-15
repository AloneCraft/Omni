using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// URP 同梱の Shader Graph を一般の注入器で Radial 化した Module Scene（<see cref="ShaderGraphModuleVerification"/>）を、
    /// GPU で撮影して採点します（近い群で標準と Radial が一致し、遠い群が描かれる）。
    /// </summary>
    public sealed class ShaderGraphModuleVerificationTests
    {
        private static IEnumerable<string> Graphs() => ShaderGraphModuleVerification.Graphs;

        [UnityTest]
        public IEnumerator Score_標準とRadialが一致する([ValueSource(nameof(Graphs))] string graph)
        {
            string path = ShaderGraphModuleVerification.ScenePath(graph);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Not.Null,
                "Scene がありません。build-shader-graph-module-verification で作ります。");
            Scene scene = SceneManager.GetSceneByPath(path);
            bool openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            VfxModuleVerification.ModuleResult result = null;
            // 空気（スカイボックス・環境光・霧）は Active Scene の RenderSettings で決まるので、Module の Scene を Active にして撮る
            // （Additive で開いたままだと、テストランナーの既定 Scene の設定で撮って、標準と Radial の差が出る）。
            Scene previousActive = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene);
            try
            {
                ShaderGraphModuleVerificationFixture fixture = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ShaderGraphModuleVerificationFixture>(true)).Single();
                yield return ShaderGraphModuleVerification.ScoreRoutine(fixture, "editmode-test", value => result = value);
            }
            finally
            {
                if (previousActive.IsValid() && previousActive.isLoaded) SceneManager.SetActiveScene(previousActive);
                if (openedForTest) EditorSceneManager.CloseScene(scene, true);
            }
            string detail = string.Join("\n", result.comparisons.Select(comparison =>
                $"{comparison.name}: passed={comparison.passed} agreement={comparison.maskAgreement:0.000} " +
                $"ratio={comparison.meanLuminanceRatio:0.000} p95={comparison.rgbErrorP95:0.000} " +
                $"fg={comparison.referenceForeground}/{comparison.candidateForeground} {comparison.failureReason}"));
            TestContext.WriteLine(detail);
            Assert.That(result.passed, Is.True, detail);
        }
    }
}
