using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Verification専用フライカメラの正本更新と、明示Sceneカタログを固定します。
    /// 実OS入力を使う最終受入とは別に、ここではCameraごとの書込み先を検証します。
    /// </summary>
    public sealed class OmniVerificationFlyCameraTests
    {
        private static readonly MethodInfo s_WritePositionDelta = typeof(OmniVerificationFlyCamera)
            .GetMethod("WritePositionDelta", BindingFlags.Instance | BindingFlags.NonPublic);

        [Test]
        public void IsInReadOnlyPackage_TreatsAssetsAsWritableAndRegistryPackagesAsReadOnly()
        {
            Assert.That(
                OmniVerificationFlyCameraSceneInstaller.IsInReadOnlyPackage("Assets/Developer/Verification/Core/Hub.unity"),
                Is.False);
            Assert.That(
                OmniVerificationFlyCameraSceneInstaller.IsInReadOnlyPackage(
                    "Packages/com.unity.render-pipelines.universal/package.json"),
                Is.True);
        }

        [Test]
        public void InstallTarget_DoesNotOpenASceneInAReadOnlyPackage()
        {
            // 読み取り専用 package の Scene は、開かず（Unity 7 は開けず、他の Unity は確認ダイアログで止まる）、存在の検査より先に false を返す
            Assert.That(
                OmniVerificationFlyCameraSceneInstaller.InstallTarget(
                    "Packages/com.unity.render-pipelines.universal/Runtime/DoesNotExist.unity", "Main Camera"),
                Is.False);
        }

        [Test]
        public void NativeCamera_PositionDeltaWritesUnityTransform()
        {
            var owner = new GameObject("Verification fly native camera");
            try
            {
                owner.AddComponent<Camera>();
                OmniVerificationFlyCamera controller = owner.AddComponent<OmniVerificationFlyCamera>();

                InvokePositionDelta(controller, new Vector3(1.5f, -2f, 3.25f));

                Assert.That(owner.transform.position, Is.EqualTo(new Vector3(1.5f, -2f, 3.25f)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void LogicalCamera_PositionDeltaUpdatesLogicalAuthorityAndUnityProxy()
        {
            var owner = new GameObject("Verification fly logical camera");
            try
            {
                owner.AddComponent<Camera>();
                Omni.Logical.Transform logical = owner.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Omni.Logical.Vector3.Zero;
                logical.SyncUnityTransform();
                OmniVerificationFlyCamera controller = owner.AddComponent<OmniVerificationFlyCamera>();

                InvokePositionDelta(controller, new Vector3(2f, 3f, -4f));

                Assert.That(logical.LocalPosition.TryToFloat3(out var logicalPosition), Is.True);
                Assert.That(new Vector3(logicalPosition.x, logicalPosition.y, logicalPosition.z), Is.EqualTo(new Vector3(2f, 3f, -4f)));
                Assert.That(owner.transform.position, Is.EqualTo(new Vector3(2f, 3f, -4f)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void SceneCatalog_HasExactlyOneExplicitOperatorCameraPerCameraOwningScene()
        {
            var targets = OmniVerificationFlyCameraSceneInstaller.Targets;

            // Functions/PlanetSurface/MoonSurfaceVerification は承認済みの削除で目録から外れた。
            Assert.That(targets.Count, Is.EqualTo(21));
            Assert.That(targets.Select(target => target.ScenePath).Distinct().Count(), Is.EqualTo(21));
            Assert.That(targets.Count(target => target.ScenePath == "Assets/Developer/Verification/Core/Hub.unity" &&
                target.CameraName == "Regression Camera"), Is.EqualTo(1));
            Assert.That(targets.Any(target => target.CameraName == "Reference Camera" &&
                target.ScenePath.EndsWith("Hub.unity", StringComparison.Ordinal)), Is.False);
        }

        [Test]
        public void SceneCatalog_TargetCameraOwnsExactlyOneFlyCameraAndSceneControls()
        {
            foreach (var target in OmniVerificationFlyCameraSceneInstaller.Targets)
            {
                Scene scene = SceneManager.GetSceneByPath(target.ScenePath);
                bool openedForTest = !scene.IsValid() || !scene.isLoaded;
                if (openedForTest)
                {
                    scene = EditorSceneManager.OpenScene(target.ScenePath, OpenSceneMode.Additive);
                }

                try
                {
                    Camera camera = OmniVerificationFlyCameraSceneInstaller.FindNamedCamera(
                        scene, target.CameraName);
                    Assert.That(
                        camera.GetComponents<OmniVerificationFlyCamera>(),
                        Has.Length.EqualTo(1),
                        target.ScenePath);
                    Assert.That(
                        camera.GetComponents<OmniVerificationSceneControls>(),
                        Has.Length.EqualTo(1),
                        target.ScenePath);
                }
                finally
                {
                    if (openedForTest)
                    {
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }
        }

        /// <summary>Shader Module Sceneの主Cameraは生成器が作るため、明示カタログの対象にしません。</summary>
        [Test]
        public void ShaderModulesOwnOneGeneratedCameraAndAreNotInstallerTargets()
        {
            string moduleRoot = "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules";
            string[] modulePaths = AssetDatabase.FindAssets("t:Scene", new[] { moduleRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Append("Assets/Developer/Verification/Core/Fixtures/Shaders/Modules/90_UnsupportedShaderConversion.unity")
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            foreach (string path in modulePaths)
            {
                Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    Camera[] cameras = scene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                        .ToArray();
                    Assert.That(cameras, Has.Length.EqualTo(1), path);
                    Assert.That(cameras[0].GetComponents<OmniVerificationFlyCamera>(), Has.Length.EqualTo(1), path);
                    Assert.That(cameras[0].GetComponents<OmniVerificationSceneControls>(), Has.Length.EqualTo(1), path);
                    Assert.That(OmniVerificationFlyCameraSceneInstaller.Targets.Any(
                        target => target.ScenePath == path), Is.False, path);
                }
                finally
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        private static void InvokePositionDelta(OmniVerificationFlyCamera controller, Vector3 delta)
        {
            Assert.That(s_WritePositionDelta, Is.Not.Null);
            s_WritePositionDelta.Invoke(controller, new object[] { delta });
        }
    }
}
