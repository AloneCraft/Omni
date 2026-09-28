using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Omni 0.1 はDOTS／Entities Graphicsの描画を対数（Radial）レンダリングの対象にしません。
    /// 対数切替とPlayer Buildの前に、DOTSコンテンツを検出したら理由を示して停止します。
    /// </summary>
    /// <remarks>
    /// 製品のEditor assemblyはEntitiesへ依存しません。Entitiesパッケージがある環境だけで
    /// コンパイルされる検出器が<see cref="Register"/>で登録し、無い環境では常に通過します。
    /// </remarks>
    public static class OmniDotsRadialGuard
    {
        /// <summary>Scene内とEditor WorldのDOTSコンテンツを数えます。</summary>
        public interface IDetector
        {
            /// <summary>Scene内のSubSceneを数えます。</summary>
            int CountSubScenes(Scene scene);

            /// <summary>現在のWorldにあるEntities Graphicsの描画Entityを数えます。</summary>
            int CountEntitiesGraphicsEntities();
        }

        private static readonly List<IDetector> s_Detectors = new();

        /// <summary>検出器を登録し、解除用のハンドルを返します。</summary>
        public static IDisposable Register(IDetector detector)
        {
            if (detector == null)
            {
                throw new ArgumentNullException(nameof(detector));
            }

            s_Detectors.Add(detector);
            return new Registration(detector);
        }

        /// <summary>
        /// ロード済みSceneを対数へ切り替えてよいかを検証します。SubSceneまたは
        /// Entities Graphicsの描画Entityがあれば、理由を返して拒否します。
        /// </summary>
        public static bool TryValidateLoadedScenesForRadial(out string reason)
        {
            reason = string.Empty;
            if (s_Detectors.Count == 0)
            {
                return true;
            }

            var findings = new StringBuilder();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    continue;
                }

                int subScenes = CountSubScenes(scene);
                if (subScenes > 0)
                {
                    Append(findings, OmniL10n.Tr(
                        "SubScene: {0} in {1}", subScenes, DescribeScene(scene)));
                }
            }

            int entities = CountEntitiesGraphicsEntities();
            if (entities > 0)
            {
                Append(findings, OmniL10n.Tr(
                    "Entities Graphics renderable entities: {0}", entities));
            }

            if (findings.Length == 0)
            {
                return true;
            }

            reason = OmniL10n.Tr(
                "Omni 0.1 cannot switch DOTS / Entities Graphics content to logarithmic rendering: {0}",
                findings.ToString());
            return false;
        }

        /// <summary>
        /// Build対象Sceneに、対数レンダリングを使うRadialCameraとSubSceneが同時にあれば拒否します。
        /// 実行時にコードで作るEntityは静的に検出できないため、この検査の対象外です。
        /// </summary>
        public static bool TryValidateBuildScenes(
            IReadOnlyList<string> scenePaths,
            out string reason)
        {
            reason = string.Empty;
            if (s_Detectors.Count == 0 || scenePaths == null || scenePaths.Count == 0)
            {
                return true;
            }

            var radialScenes = new List<string>();
            var dotsScenes = new List<string>();
            foreach (string path in scenePaths)
            {
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                Scene preview = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    if (HasEnabledRadialCamera(preview))
                    {
                        radialScenes.Add(path);
                    }

                    if (CountSubScenes(preview) > 0)
                    {
                        dotsScenes.Add(path);
                    }
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(preview);
                }
            }

            if (radialScenes.Count == 0 || dotsScenes.Count == 0)
            {
                return true;
            }

            reason = OmniL10n.Tr(
                "Omni 0.1 cannot build logarithmic rendering together with DOTS SubScenes. RadialCamera scenes: {0}. SubScene scenes: {1}",
                string.Join(", ", radialScenes),
                string.Join(", ", dotsScenes));
            return false;
        }

        private static bool HasEnabledRadialCamera(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (RadialCamera radial in root.GetComponentsInChildren<RadialCamera>(true))
                {
                    if (radial != null && radial.enabled)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static int CountSubScenes(Scene scene)
        {
            int count = 0;
            foreach (IDetector detector in s_Detectors)
            {
                count += detector.CountSubScenes(scene);
            }

            return count;
        }

        private static int CountEntitiesGraphicsEntities()
        {
            int count = 0;
            foreach (IDetector detector in s_Detectors)
            {
                count += detector.CountEntitiesGraphicsEntities();
            }

            return count;
        }

        private static string DescribeScene(Scene scene) =>
            string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;

        private static void Append(StringBuilder builder, string text)
        {
            if (builder.Length > 0)
            {
                builder.Append("; ");
            }

            builder.Append(text);
        }

        private sealed class Registration : IDisposable
        {
            private IDetector m_Detector;

            internal Registration(IDetector detector)
            {
                m_Detector = detector;
            }

            public void Dispose()
            {
                if (m_Detector != null)
                {
                    s_Detectors.Remove(m_Detector);
                    m_Detector = null;
                }
            }
        }
    }

    /// <summary>Player Build前に、対数レンダリングとDOTS SubSceneの併用を拒否します。</summary>
    internal sealed class OmniDotsRadialBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var paths = new List<string>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene != null && scene.enabled)
                {
                    paths.Add(scene.path);
                }
            }

            if (!OmniDotsRadialGuard.TryValidateBuildScenes(paths, out string reason))
            {
                throw new BuildFailedException(reason);
            }
        }
    }
}
