using System;
using System.Collections.Generic;
using System.Text;
using Omni.Converter;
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
    /// 開発環境（配布しない<c>Assets/Omni/Development</c>のEditorコード）は<see cref="RegisterDevelopmentAllowance"/>で
    /// 許可を登録でき、許可がある間は拒否の代わりに警告を返して切替とPlayer Buildを通します
    /// （DevelopmentDocs/Plans/DotsRadialDevelopmentSwitch.md）。配布パッケージの利用者の環境には許可がありません。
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

        /// <summary>
        /// 実行時にコードでEntityを作る所有者です。対数の切替の対象にするMaterialを報告し、切替後の作り直しを受けます。
        /// </summary>
        public interface IMaterialOwner
        {
            /// <summary>この所有者が使う永続Materialです。</summary>
            IEnumerable<Material> EnumerateMaterials();

            /// <summary>この所有者が対数の位置情報を書いているEntity Graphics描画Entityの数です。</summary>
            int CountRadialPositionedEntities();

            /// <summary>切替でMaterialのShaderが変わった後、描画を作り直します。</summary>
            void OnMaterialsSwitched();
        }

        private static readonly List<IDetector> s_Detectors = new();
        private static readonly List<IMaterialOwner> s_Owners = new();
        private static int s_DevelopmentAllowances;
        private static int s_AllowanceSuspensions;
        private static string s_WarningCache = string.Empty;
        private static double s_WarningCachedAt = double.NegativeInfinity;

        /// <summary>開発環境の許可が登録されているかを返します。</summary>
        public static bool DevelopmentAllowed => s_DevelopmentAllowances > 0 && s_AllowanceSuspensions == 0;

        /// <summary>
        /// テストで、開発環境の許可を一時的に無効にします（利用者の環境と同じ拒否の挙動を検証するため）。
        /// 解除用のハンドルを返します。
        /// </summary>
        public static IDisposable SuspendDevelopmentAllowanceForTests()
        {
            s_AllowanceSuspensions++;
            s_WarningCachedAt = double.NegativeInfinity;
            return new SuspensionRegistration();
        }

        /// <summary>
        /// 開発環境でDOTSの切替を許可します。許可がある間は拒否の代わりに警告を返します。
        /// 配布しないEditorコードからだけ登録します。
        /// </summary>
        public static IDisposable RegisterDevelopmentAllowance()
        {
            s_DevelopmentAllowances++;
            s_WarningCachedAt = double.NegativeInfinity;
            return new AllowanceRegistration();
        }

        /// <summary>Entityを作る所有者を登録します。許可がある間だけMaterialが切替の対象になります。</summary>
        public static IDisposable RegisterMaterialOwner(IMaterialOwner owner)
        {
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }

            s_Owners.Add(owner);
            return new OwnerRegistration(owner, OmniExternalMaterialSources.Register(new OwnerSource(owner)));
        }

        /// <summary>切替でMaterialのShaderが変わった後に、所有者へ描画の作り直しを通知します。</summary>
        public static void NotifyMaterialsSwitched()
        {
            if (!DevelopmentAllowed)
            {
                return;
            }

            s_WarningCachedAt = double.NegativeInfinity;
            foreach (IMaterialOwner owner in s_Owners.ToArray())
            {
                owner.OnMaterialsSwitched();
            }
        }

        /// <summary>
        /// 許可がある開発環境で、読み込み中のDOTSコンテンツについて未対応の点を返します。
        /// DOTSコンテンツが無い、または許可が無い場合は空文字です。OnGUIから呼べるよう2秒だけ結果を使い回します。
        /// </summary>
        public static string DescribeDevelopmentWarnings(bool refresh = false)
        {
            double now = EditorApplication.timeSinceStartup;
            if (refresh || now - s_WarningCachedAt > 2.0)
            {
                s_WarningCache = BuildDevelopmentWarnings();
                s_WarningCachedAt = now;
            }

            return s_WarningCache;
        }

        private static string BuildDevelopmentWarnings()
        {
            if (!DevelopmentAllowed || s_Detectors.Count == 0)
            {
                return string.Empty;
            }

            int subScenes = 0;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (scene.IsValid() && scene.isLoaded)
                {
                    subScenes += CountSubScenes(scene);
                }
            }

            int entities = CountEntitiesGraphicsEntities();
            if (subScenes == 0 && entities == 0)
            {
                return string.Empty;
            }

            int positioned = 0;
            foreach (IMaterialOwner owner in s_Owners)
            {
                positioned += owner.CountRadialPositionedEntities();
            }

            int unpositioned = Math.Max(0, entities - positioned);
            return OmniL10n.Tr(
                "Development switch for DOTS content (not supported in Omni 0.1): SubScenes {0}, Entities Graphics entities {1}, " +
                "without a Radial position {2}. Entities without a Radial position are not drawn at their logarithmic position. " +
                "Non-linear culling, per-object motion vectors and shadows at huge coordinates are not supported yet.",
                subScenes, entities, unpositioned);
        }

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

            if (DevelopmentAllowed)
            {
                // 開発環境では拒否せず、Managerが警告（DescribeDevelopmentWarnings）として示します。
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
            if (DevelopmentAllowed)
            {
                // 開発環境ではビルドを止めず、未対応の内容をビルドログへ警告として出します。
                Debug.LogWarning("[Omni] " + reason + "\n" + OmniL10n.Tr(
                    "Development build with DOTS SubScenes and logarithmic rendering: entities without a Radial position, " +
                    "non-linear culling, per-object motion vectors and shadows at huge coordinates are not supported."));
                reason = string.Empty;
                return true;
            }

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

        private sealed class AllowanceRegistration : IDisposable
        {
            private bool m_Disposed;

            public void Dispose()
            {
                if (!m_Disposed)
                {
                    m_Disposed = true;
                    s_DevelopmentAllowances--;
                    s_WarningCachedAt = double.NegativeInfinity;
                }
            }
        }

        private sealed class SuspensionRegistration : IDisposable
        {
            private bool m_Disposed;

            public void Dispose()
            {
                if (!m_Disposed)
                {
                    m_Disposed = true;
                    s_AllowanceSuspensions--;
                    s_WarningCachedAt = double.NegativeInfinity;
                }
            }
        }

        private sealed class OwnerRegistration : IDisposable
        {
            private IMaterialOwner m_Owner;
            private readonly IDisposable m_Source;

            internal OwnerRegistration(IMaterialOwner owner, IDisposable source)
            {
                m_Owner = owner;
                m_Source = source;
            }

            public void Dispose()
            {
                if (m_Owner != null)
                {
                    s_Owners.Remove(m_Owner);
                    m_Source.Dispose();
                    m_Owner = null;
                }
            }
        }

        /// <summary>所有者のMaterialを、許可がある間だけ切替の対象として供給します。</summary>
        private sealed class OwnerSource : IOmniExternalMaterialSource
        {
            private readonly IMaterialOwner m_Owner;

            internal OwnerSource(IMaterialOwner owner)
            {
                m_Owner = owner;
            }

            public IEnumerable<Material> EnumerateMaterials() =>
                DevelopmentAllowed ? m_Owner.EnumerateMaterials() : null;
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

    /// <summary>
    /// Player Build前に、対数レンダリングとDOTS SubSceneの併用を拒否します。対数を使わないPlayer Build
    /// （<see cref="OmniBuildRadialScope"/>）では何もしません。調べるSceneは、このビルドの判定に使ったビルドのSceneです
    /// （Build Settingsからのビルドと<c>BuildPipeline.BuildPlayer</c>で同じ）。
    /// </summary>
    internal sealed class OmniDotsRadialBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (OmniBuildRadialScope.IsStandardPlayerBuild(report))
            {
                return;
            }

            var paths = new List<string>();
            if (report != null)
            {
                paths.AddRange(OmniBuildRadialScope.ForBuild(report).Scenes);
            }
            else
            {
                foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
                {
                    if (scene != null && scene.enabled)
                    {
                        paths.Add(scene.path);
                    }
                }
            }

            if (!OmniDotsRadialGuard.TryValidateBuildScenes(paths, out string reason))
            {
                throw new BuildFailedException(reason);
            }
        }
    }
}
