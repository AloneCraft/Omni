using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Cameraを持つ既存Verification Sceneの主操作Cameraへ、自由飛行と共通操作
    /// （<see cref="OmniVerificationSceneControls"/>）を明示的に配線します。
    /// 比較Cameraを推測で変更しません。Shader Module Sceneは生成器が同じ配線を作ります。
    /// </summary>
    public static partial class OmniVerificationFlyCameraSceneInstaller
    {
        internal readonly struct SceneCameraTarget
        {
            internal SceneCameraTarget(string scenePath, string cameraName)
            {
                ScenePath = scenePath;
                CameraName = cameraName;
            }

            internal string ScenePath { get; }
            internal string CameraName { get; }
        }

        private static SceneCameraTarget[] CreateTargets()
        {
            var targets = new List<SceneCameraTarget>(s_ProductTargets);
            AddDevelopmentTargets(targets);
            return targets.ToArray();
        }

        // 開発環境だけの Scene は Assets/Omni/Development 側の partial が足す。
        static partial void AddDevelopmentTargets(List<SceneCameraTarget> targets);

        private static readonly SceneCameraTarget[] s_ProductTargets =
        {
            new(OmniProductPaths.Combine("Verification/Hub.unity"), "Regression Camera"),
            new(DecalVerificationSceneBuilder.ScenePath, DecalVerificationSceneBuilder.CameraName),
            new(OmniProductPaths.Combine("Verification/Functions/Depth/D02_EyePlaneStraddling.unity"), "Reference Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Depth/D03_DepthPrimingPasses.unity"), "Reference Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Depth/D04_HugeFloorLimit.unity"), "Reference Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Diagnostics/Omni_EditorSceneView.unity"), "Regression Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Isolation/Omni_Test_EcsVfxHistory.unity"), "Regression Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Isolation/Omni_Test_RenderBuffers.unity"), "Regression Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Isolation/Omni_Test_ScaleProjection.unity"), "Regression Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Isolation/Omni_Test_VfxDecal.unity"), "Regression Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Lighting/ReflectionProbes.unity"), "Lighting Verification Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Lighting/Lightmaps.unity"), "Lighting Verification Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Lighting/RealtimeShadows.unity"), "Lighting Verification Camera"),
            new(ForwardLightingPathsVerification.ScenePath, ForwardLightingPathsVerification.ForwardPlusCameraName),
            new(OmniProductPaths.Combine("Verification/Functions/PlanetSurface/MoonSurfaceVerification.unity"), "Main Camera"),
            new(OmniProductPaths.Combine("Verification/Functions/Shaders/EarthToMoonStandardComparison.unity"), "Standard Main Camera"),
        };

        // s_ProductTargets より後に初期化する（静的初期化子は宣言順に実行される）。
        private static readonly SceneCameraTarget[] s_Targets = CreateTargets();

        internal static IReadOnlyList<SceneCameraTarget> Targets => s_Targets;

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。Docs/Verification.md）。
#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Verification/Install Verification Scene Controls")]
#endif
        public static void InstallMenu()
        {
            InstallAll();
        }

        /// <summary>
        /// 全対象Sceneを一括で更新します。dirtyな対象が一つでもあれば、部分変更を残さず中止します。
        /// </summary>
        public static void InstallAll()
        {
            ValidateTargetScenes();
            string[] dirtyLoaded = s_Targets
                .Select(target => SceneManager.GetSceneByPath(target.ScenePath))
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => scene.path)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (dirtyLoaded.Length != 0)
            {
                throw new InvalidOperationException(
                    "Verification Fly Camera installation stopped because target scenes are dirty: " +
                    string.Join(", ", dirtyLoaded));
            }

            // Resolve every explicit target before saving any scene. A renamed or
            // duplicated camera must not leave a prior scene partially updated.
            ValidateTargetCameras();

            foreach (SceneCameraTarget target in s_Targets)
            {
                Scene scene = SceneManager.GetSceneByPath(target.ScenePath);
                bool openedForInstallation = !scene.IsValid() || !scene.isLoaded;
                if (openedForInstallation)
                {
                    scene = EditorSceneManager.OpenScene(target.ScenePath, OpenSceneMode.Additive);
                }

                try
                {
                    Camera camera = FindNamedCamera(scene, target.CameraName);
                    OmniVerificationSceneControlsEditorUtility.Install(camera);
                    if (!EditorSceneManager.SaveScene(scene))
                    {
                        throw new InvalidOperationException(
                            "Could not save verification scene: " + target.ScenePath);
                    }
                }
                finally
                {
                    if (openedForInstallation)
                    {
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }
        }

        /// <summary>
        /// 配布の package（レジストリ・tarball・Git）の資産は読み取り専用で、Scene を開いて保存することができません。
        /// 開こうとすると、Unity は「Opening scene in read-only package」で止まります（Unity 7 は開けません）。
        /// 埋め込み・ローカルの package と Assets は書き込めます。判定できないときは、開かない側（読み取り専用）に倒します。
        /// </summary>
        internal static bool IsInReadOnlyPackage(string assetPath)
        {
            if (!assetPath.StartsWith("Packages/", StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
                return info == null ||
                       (info.source != UnityEditor.PackageManager.PackageSource.Embedded &&
                        info.source != UnityEditor.PackageManager.PackageSource.Local);
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>再生成された単一Sceneへ、未配線の場合だけフライカメラと共通操作を保存します。</summary>
        internal static bool InstallTarget(string scenePath, string cameraName)
        {
            // 復元の対象は、開発プロジェクトで再生成した Scene だけです。配布 package の Scene は読み取り専用で、開けも保存もできません。
            if (IsInReadOnlyPackage(scenePath))
            {
                return false;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
            {
                throw new InvalidOperationException(
                    "Verification Fly Camera target scene is missing: " + scenePath);
            }

            Scene scene = SceneManager.GetSceneByPath(scenePath);
            if (scene.IsValid() && scene.isLoaded && scene.isDirty)
            {
                throw new InvalidOperationException(
                    "Verification Fly Camera target scene is dirty: " + scenePath);
            }

            bool openedForInstallation = !scene.IsValid() || !scene.isLoaded;
            if (openedForInstallation)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }

            try
            {
                Camera camera = FindNamedCamera(scene, cameraName);
                if (camera.TryGetComponent(out OmniVerificationFlyCamera _) &&
                    camera.TryGetComponent(out OmniVerificationSceneControls _))
                {
                    return false;
                }

                OmniVerificationSceneControlsEditorUtility.Install(camera);
                if (!EditorSceneManager.SaveScene(scene))
                {
                    throw new InvalidOperationException(
                        "Could not save verification scene: " + scenePath);
                }

                return true;
            }
            finally
            {
                if (openedForInstallation)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        /// <summary>生成器から呼び、既存のInspector設定を上書きせず主操作Cameraと共通操作を確保します。</summary>
        public static OmniVerificationFlyCamera EnsureInstalled(Camera camera)
        {
            OmniVerificationSceneControlsEditorUtility.Install(camera);
            return OmniVerificationFlyCamera.GetOrAdd(camera);
        }

        internal static Camera FindNamedCamera(Scene scene, string cameraName)
        {
            Camera[] matches = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Where(camera => string.Equals(camera.name, cameraName, StringComparison.Ordinal))
                .ToArray();
            if (matches.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Verification Fly Camera target '{cameraName}' in '{scene.path}' resolved to {matches.Length} cameras.");
            }

            return matches[0];
        }

        private static void ValidateTargetScenes()
        {
            foreach (SceneCameraTarget target in s_Targets)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(target.ScenePath) == null)
                {
                    throw new InvalidOperationException(
                        "Verification Fly Camera target scene is missing: " + target.ScenePath);
                }
            }
        }
        private static void ValidateTargetCameras()
        {
            foreach (SceneCameraTarget target in s_Targets)
            {
                Scene scene = SceneManager.GetSceneByPath(target.ScenePath);
                bool openedForValidation = !scene.IsValid() || !scene.isLoaded;
                if (openedForValidation)
                {
                    scene = EditorSceneManager.OpenScene(target.ScenePath, OpenSceneMode.Additive);
                }

                try
                {
                    FindNamedCamera(scene, target.CameraName);
                }
                finally
                {
                    if (openedForValidation)
                    {
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }
        }
    }
}
