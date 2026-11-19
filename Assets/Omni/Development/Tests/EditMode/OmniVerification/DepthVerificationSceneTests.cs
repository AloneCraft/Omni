using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Tests
{
    /// <summary>生成Scene、Shader段階、製品からの分離、実GPU対象画素を検証します。</summary>
    public sealed class DepthVerificationSceneTests
    {
        [Test]
        public void BuildAll_CreatesFourIndependentScenesWithReferenceCameraContract()
        {
            foreach (string path in ScenePaths())
            {
                Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Not.Null, path);
                using var scope = new VerificationSceneScope(path);
                Scene scene = scope.Scene;
                DepthVerificationController controller = FindController(scene);
                Assert.That(controller.ReferenceCamera, Is.Not.Null, path);
                Assert.That(
                    controller.ReferenceCamera.cullingMask & (1 << 2),
                    Is.Zero,
                    "Reference CameraへScene View補助線を混入させないこと。");
                Assert.That(controller.GetViewPreset(DepthVerificationViewPreset.Side), Is.Not.Null);
            }
        }

        [Test]
        public void D04_SubdivisionGroups_PreserveExpectedTriangleCounts()
        {
            using var scope = new VerificationSceneScope(DepthVerificationSceneBuilder.D04Path);
            Scene scene = scope.Scene;
            DepthVerificationController controller = FindController(scene);
            foreach (int subdivisions in new[] { 1, 8, 32, 128 })
            {
                controller.SetConfiguration(
                    DepthVerificationStage.PositiveRadialScaleCurrent,
                    DepthVerificationCurveCondition.RadialSmoothLog,
                    subdivisions,
                    false);
                Assert.That(
                    controller.CountVisibleTriangles(),
                    Is.EqualTo(subdivisions * subdivisions * 4),
                    "2層それぞれが subdivisions^2*2 triangles を保持すること。 " + controller.DescribeSubdivisionState());
            }
        }

        [Test]
        public void HistoryShader_ExposesForwardDepthOnlyAndDepthNormalsAtTarget45()
        {
            Shader shader = Shader.Find("Hidden/OmniVerification/DepthHistory");
            Assert.That(shader, Is.Not.Null);
            using var material = new MaterialScope(shader);
            Assert.That(material.Value.FindPass("ForwardLit"), Is.GreaterThanOrEqualTo(0));
            Assert.That(material.Value.FindPass("DepthOnly"), Is.GreaterThanOrEqualTo(0));
            Assert.That(material.Value.FindPass("DepthNormals"), Is.GreaterThanOrEqualTo(0));
            string source = File.ReadAllText(
                Path.Combine(Application.dataPath, "Omni/Core/Verification/Shaders/DepthHistory.shader"));
            Assert.That(source, Does.Contain("#pragma target 4.5"));
            Assert.That(source, Does.Contain("VerificationRatioDepth"));
            Assert.That(source, Does.Contain("Verification53DepthPosition"));
        }

        // 製品から検証への参照として許すもの（製品の Core からの相対パスと、その行）。
        // Core/Verification は製品と同じ package（com.omni.rendering）で配布されるので、同じ package の中の
        // アセンブリへ internal を見せる許可は逆参照ではありません。製品は検証が無くてもコンパイルできます。
        // Core/Verification を別の package へ分けるときは、この許可を見直します。
        private static readonly (string File, string Line)[] s_AllowedProductReferences =
        {
            ("Editor/AssemblyInfo.cs", "[assembly: InternalsVisibleTo(\"OmniVerification.Editor\")]"),
            ("Editor/Manager/AssemblyInfo.cs", "[assembly: InternalsVisibleTo(\"OmniVerification.Editor\")]"),
        };

        [Test]
        public void ProductSources_DoNotReferenceVerificationAssemblyOrAssets()
        {
            // 製品は Assets/Omni/Core のうち Verification を除いた部分です（Packaging/packages.json の core.roots と同じ範囲）。
            string productRoot = Path.Combine(Application.dataPath, "Omni", "Core");
            string verificationRoot = Path.Combine(productRoot, "Verification");
            Assert.That(Directory.Exists(verificationRoot), Is.True, verificationRoot);
            int scanned = 0;
            foreach (string path in Directory.GetFiles(productRoot, "*", SearchOption.AllDirectories))
            {
                if (path.StartsWith(
                        verificationRoot + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string extension = Path.GetExtension(path);
                if (!string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(extension, ".asmdef", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(extension, ".shader", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(extension, ".hlsl", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                string relative = path.Substring(productRoot.Length + 1).Replace('\\', '/');
                string[] lines = File.ReadAllLines(path);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (!lines[index].Contains("OmniVerification", StringComparison.Ordinal) ||
                        IsAllowedProductReference(relative, lines[index]))
                    {
                        continue;
                    }

                    Assert.Fail("製品本体からVerificationへ逆参照しています: " + relative + ":" + (index + 1) +
                        " " + lines[index].Trim());
                }
            }

            Assert.That(scanned, Is.GreaterThan(100), "製品のソースを走査できていません: " + productRoot);
        }

        private static bool IsAllowedProductReference(string relativePath, string line)
        {
            foreach ((string file, string allowedLine) in s_AllowedProductReferences)
            {
                if (string.Equals(relativePath, file, StringComparison.Ordinal) &&
                    string.Equals(line.Trim(), allowedLine, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        [Test]
        public void D01_CurrentReferenceCamera_ProducesTargetPixels()
        {
            using var scope = new VerificationSceneScope(DepthVerificationSceneBuilder.D01Path);
            Scene scene = scope.Scene;
            DepthVerificationController controller = FindController(scene);
            controller.SetConfiguration(
                DepthVerificationStage.PositiveRadialScaleCurrent,
                DepthVerificationCurveCondition.RadialSmoothLog,
                1,
                false);
            string directory = Path.Combine("Temp", "OmniVerificationTests");
            string path = DepthVerificationCapture.CaptureReference(
                controller,
                directory,
                out int targetPixels);
            Assert.That(File.Exists(path), Is.True);
            Assert.That(targetPixels, Is.GreaterThan(100),
                "背景だけの画像を深度検証の合格証拠にしないこと。");
        }

        private static string[] ScenePaths()
        {
            return new[]
            {
                DepthVerificationSceneBuilder.D01Path,
                DepthVerificationSceneBuilder.D02Path,
                DepthVerificationSceneBuilder.D03Path,
                DepthVerificationSceneBuilder.D04Path,
            };
        }

        private static DepthVerificationController FindController(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                DepthVerificationController controller =
                    root.GetComponentInChildren<DepthVerificationController>(true);
                if (controller != null)
                {
                    return controller;
                }
            }
            Assert.Fail("Verification Controller not found: " + scene.path);
            return null;
        }

        /// <summary>
        /// ユーザーが編集中のSceneを閉じたり保存確認を発生させたりせず、検証Sceneだけを追加・破棄します。
        /// </summary>
        private sealed class VerificationSceneScope : IDisposable
        {
            private readonly Scene _previousActiveScene;

            public Scene Scene { get; }

            public VerificationSceneScope(string path)
            {
                _previousActiveScene = SceneManager.GetActiveScene();
                Scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                SceneManager.SetActiveScene(Scene);
            }

            public void Dispose()
            {
                if (Scene.IsValid() && Scene.isLoaded)
                {
                    ClearSceneDirtiness(Scene);
                    EditorSceneManager.CloseScene(Scene, true);
                }
                if (_previousActiveScene.IsValid() && _previousActiveScene.isLoaded)
                {
                    SceneManager.SetActiveScene(_previousActiveScene);
                }
            }
        }

        private static void ClearSceneDirtiness(Scene scene)
        {
            MethodInfo method = typeof(EditorSceneManager).GetMethod(
                "ClearSceneDirtiness",
                BindingFlags.Static | BindingFlags.NonPublic);
            method?.Invoke(null, new object[] { scene });
        }

        private sealed class MaterialScope : IDisposable
        {
            public Material Value { get; }

            public MaterialScope(Shader shader)
            {
                Value = new Material(shader);
            }

            public void Dispose()
            {
                UnityEngine.Object.DestroyImmediate(Value);
            }
        }
    }
}
