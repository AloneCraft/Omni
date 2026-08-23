using System.Collections.Generic;
using Omni;
using Omni.Bake;
using Omni.Converter;
using Omni.Core;
using Omni.Localization;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// プロジェクトとシーンの Omni 関連問題を検出します。
    /// </summary>
    public static class OmniValidator
    {
        /// <summary>
        /// 現在のシーンとプロジェクト設定の全検査を実行します。
        /// </summary>
        public static List<OmniIssue> ValidateAll()
        {
            var issues = new List<OmniIssue>();
            ValidateCameras(issues);
            ValidateMaterials(issues);
            ValidateProjectSettings(issues);
            ValidateRadialBake(issues);
            ValidateFloatOrigin(issues);
            OmniShaderErrorChecker.AppendIssues(issues);
            return issues;
        }

        /// <summary>
        /// <see cref="ValidateAll"/> をメニューから実行し、結果をログへ出力します。
        /// これまで <see cref="ValidateAll"/> を呼び出す経路が無かった（デッドコード化していた）
        /// ため、UI窓の有無に関わらず動作確認できるようこのメニュー項目を用意する。
        /// </summary>
        [MenuItem("Tools/Omni/Validate Scene")]
        public static void RunAndLog()
        {
            List<OmniIssue> issues = ValidateAll();
            if (issues.Count == 0)
            {
                Debug.Log(OmniL10n.Tr("[OmniValidator] No issues found."));
                return;
            }

            int fixable = issues.FindAll(i => i.IsFixable).Count;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "[OmniValidator] {0} issue(s) ({1} auto-fixable)", issues.Count, fixable));
            foreach (OmniIssue issue in issues)
            {
                sb.AppendLine($"  [{issue.SeverityLabel}/{issue.Category}] {issue.Description} → {issue.RecommendedFix}");
            }
            Debug.LogWarning(sb.ToString());
        }

        private static void ValidateCameras(List<OmniIssue> issues)
        {
            Camera[] cameras = Object.FindObjectsByType<Camera>();
            bool hasOmniCamera = false;
            int mainCameraCount = 0;

            for (int i = 0; i < cameras.Length; i++)
            {
                Camera cam = cameras[i];
                if (cam == null) continue;

                if (cam.CompareTag("MainCamera")) mainCameraCount++;

                RadialCamera rc = cam.GetComponent<RadialCamera>();
                if (rc != null && rc.isActiveAndEnabled) hasOmniCamera = true;
            }

            if (!hasOmniCamera && cameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = OmniL10n.Tr(
                        "No active Omni Camera (RadialCamera component) in the scene."),
                    RecommendedFix = OmniL10n.Tr("Add a RadialCamera component to MainCamera."),
                    IsFixable = true,
                });
            }

            if (mainCameraCount > 1)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = OmniL10n.Tr("{0} cameras have the MainCamera tag.", mainCameraCount),
                    RecommendedFix = OmniL10n.Tr("Only one camera should have the MainCamera tag."),
                    IsFixable = false,
                });
            }

            if (mainCameraCount == 0 && cameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = OmniL10n.Tr("No camera has the MainCamera tag."),
                    RecommendedFix = OmniL10n.Tr("Set the MainCamera tag on one camera."),
                    IsFixable = false,
                });
            }
        }

        private static void ValidateMaterials(List<OmniIssue> issues)
        {
            // シーン内で使われている非対応マテリアル
            Renderer[] renderers = Object.FindObjectsByType<Renderer>();

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null) continue;

                Material[] mats = renderer.sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] != null) continue;

                    // PrefabInstance のオーバーライドが実体の無いGUIDを指している
                    // （2026-08-01 のTerminalScene破損の原因）場合は、プレハブの
                    // デフォルトへ差し戻せば直る＝自動修復可能として区別する。
                    // それ以外（プレハブ化されていない、そもそも未設定）は手動対応。
                    bool isDanglingPrefabOverride = PrefabUtility.IsPartOfPrefabInstance(renderer.gameObject) &&
                        PrefabUtility.GetPrefabInstanceStatus(renderer.gameObject) != PrefabInstanceStatus.MissingAsset;

                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Warning,
                        Category = IssueCategory.Material,
                        Description = isDanglingPrefabOverride
                            ? OmniL10n.Tr(
                                "Broken material reference (GUID with no asset): {0}[{1}]",
                                GetHierarchyPath(renderer.transform), j)
                            : $"Missing Material: {GetHierarchyPath(renderer.transform)}[{j}]",
                        RecommendedFix = isDanglingPrefabOverride
                            ? OmniL10n.Tr(
                                "Tools > Omni > Repair Dangling Materials can restore the prefab's default value.")
                            : OmniL10n.Tr("Please reassign the material."),
                        TargetAssetPath = AssetDatabase.GetAssetPath(renderer.gameObject),
                        TargetObjectId = GlobalObjectId.GetGlobalObjectIdSlow(renderer),
                        IsFixable = isDanglingPrefabOverride,
                    });
                }
            }

            ValidateOrphanedGeneratedMaterials(issues);
        }

        /// <summary>
        /// マニフェストにエントリの無い生成マテリアル（孤児）を検出します。
        /// </summary>
        /// <remarks>
        /// 孤児は元マテリアルへ戻せないため「標準レンダリングが選べない」詰みになりますが、
        /// Omni Manager の未解決警告に出るのは<b>シーンで実際に使われた後</b>です。実測では
        /// 孤児1件がシーンの101スロットから参照され、100件の未解決として現れました。
        /// 使う前にここで気付けるようにしておきます。
        /// <para>
        /// <c>Backfill Source Ids</c> は既存エントリだけを回るので孤児には効きません。
        /// 推奨手順は <c>Restore Orphaned Sources</c> です。
        /// </para>
        /// </remarks>
        private static void ValidateOrphanedGeneratedMaterials(List<OmniIssue> issues)
        {
            foreach (RadialOrphanSourceRestorer.Plan plan in RadialOrphanSourceRestorer.CollectPlans())
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Material,
                    Description = OmniL10n.Tr(
                        "Generated material not in the manifest: {0}", plan.GeneratedPath),
                    RecommendedFix = plan.CanRestore
                        ? OmniL10n.Tr(
                            "Tools > Omni > Manifest > Restore Orphaned Sources can restore {0}.",
                            plan.SourcePath)
                        : plan.Blocker,
                    TargetAssetPath = plan.GeneratedPath,
                    IsFixable = false,
                });
            }
        }

        private static string GetHierarchyPath(Transform t)
        {
            string path = t.name;
            while (t.parent != null)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }

        /// <summary>
        /// Radial ベイクデータ（<see cref="RadialBakeData"/>）の陳腐化・欠落を検出します。
        /// シーンが RadialCamera を使っていない場合は対象外（ベイクが要らないため）です。
        /// </summary>
        private static void ValidateRadialBake(List<OmniIssue> issues)
        {
            RadialCamera[] cameras = Object.FindObjectsByType<RadialCamera>();
            RadialCamera activeDriver = null;
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != null && cameras[i].isActiveAndEnabled)
                {
                    activeDriver = cameras[i];
                    break;
                }
            }

            if (activeDriver == null)
                return;

            Scene scene = SceneManager.GetActiveScene();
            string bakeTabHint = OmniL10n.Tr(
                "(Re-)bake it in the \"Bake\" tab of Window > Omni > Omni Manager.");

            RadialBakeBinding binding = null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                binding = roots[i].GetComponentInChildren<RadialBakeBinding>(true);
                if (binding != null) break;
            }

            if (binding == null || binding.Data == null)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = OmniL10n.Tr(
                        "Scene \"{0}\" uses RadialCamera but has no bake data.", scene.name),
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
                return;
            }

            // 個々の陳腐化条件（欠落／設定不一致／内容変更）は RadialBaker.IsBakeStale に
            // 集約されています。RadialRenderingSwitch の「都度確認ダイアログ」も同じ判定を
            // 使うため、ここで独自にロジックを持つと 2 箇所が食い違う事故のもとになります。
            // ここでは Warning/Error の重大度の粒度だけ分けるため、severity 別に再判定します。
            if (RadialBaker.IsBakeStale(scene, activeDriver, out RadialBakeStaleReason staleCode, out string staleReason))
            {
                bool isBindingCountError = staleCode == RadialBakeStaleReason.BindingCountMismatch ||
                                           staleCode == RadialBakeStaleReason.MissingRendererReference;
                issues.Add(new OmniIssue
                {
                    Severity = isBindingCountError ? IssueSeverity.Error : IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = OmniL10n.Tr(
                        "Bake for scene \"{0}\" is invalid: {1}", scene.name, staleReason),
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
            }
        }

        private static void ValidateProjectSettings(List<OmniIssue> issues)
        {
            // Logical Precision の検証
            var severity = LogicalPrecisionValidation.Validate(
                LogicalPrecision.TotalBits,
                LogicalPrecision.FractionalBits,
                out string message);

            if (severity == LogicalPrecisionSeverity.Error)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = IssueCategory.Settings,
                    Description = OmniL10n.Tr("Logical Precision configuration is invalid: {0}", message),
                    RecommendedFix = OmniL10n.Tr("Fix the configuration in Project Settings > Omni."),
                    IsFixable = false,
                });
            }
            else if (severity == LogicalPrecisionSeverity.Warning)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Settings,
                    Description = $"Logical Precision: {message}",
                    RecommendedFix = OmniL10n.Tr("Review the configuration in Project Settings > Omni."),
                    IsFixable = false,
                });
            }
        }

        /// <summary>
        /// 「1つのTransformには書き手が1人だけ」「Focusは全ロード済みシーンで1つだけ」という、
        /// Logical / Float Origin の構成規則を検査します。
        /// </summary>
        private static void ValidateFloatOrigin(List<OmniIssue> issues)
        {
            LogicalTransform[] logicalTransforms = Object.FindObjectsByType<LogicalTransform>();
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                LogicalTransform lt = logicalTransforms[i];
                if (lt == null) continue;

                GameObject go = lt.gameObject;
                string path = GetHierarchyPath(lt.transform);
                GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(lt);

                if (go.TryGetComponent<FloatOriginFocus>(out _))
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and FloatOriginFocus.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Put only FloatOriginFocus on the real camera; do not add LogicalTransform."),
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.GetComponent<CinemachineBrain>() != null ||
                    go.GetComponent<CinemachineVirtualCameraBase>() != null)
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and CinemachineBrain/vcam. Both try to become " +
                            "the Transform's writer, so they conflict.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Put only FloatOriginFocus on the real camera; do not add LogicalTransform."),
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.TryGetComponent<CharacterController>(out _))
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and CharacterController. Both try to become " +
                            "the Transform's writer, so they conflict.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Remove LogicalTransform, or move CharacterController to a separate GameObject."),
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.TryGetComponent(out Rigidbody rigidbody) && !rigidbody.isKinematic)
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and a non-kinematic Rigidbody. Both the " +
                            "physics engine and LogicalTransform try to become the Transform's writer, " +
                            "so they conflict.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Make the Rigidbody kinematic, or remove LogicalTransform."),
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (go.TryGetComponent<LogicalFloatOriginIgnore>(out _))
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Warning,
                        Category = IssueCategory.Scene,
                        Description = OmniL10n.Tr(
                            "'{0}' has both LogicalTransform and LogicalFloatOriginIgnore (redundant).", path),
                        RecommendedFix = OmniL10n.Tr(
                            "A root with LogicalTransform is automatically excluded from shifting, so " +
                            "LogicalFloatOriginIgnore is unnecessary."),
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }

                if (lt.IsInForbiddenHierarchyPlacement())
                {
                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Critical,
                        Category = IssueCategory.Scene,
                        Description = OmniL10n.Tr(
                            "'{0}' is in a forbidden hierarchy placement (LogicalTransform → ordinary " +
                            "Transform → LogicalTransform resumes). The local transform of the Transform " +
                            "in between drops out of the logical composition, so the logical value and " +
                            "the render position diverge.", path),
                        RecommendedFix = OmniL10n.Tr(
                            "Make the target a direct child of the nearest LogicalTransform, or add " +
                            "LogicalTransform to the Transform(s) in between as well."),
                        TargetObjectId = id,
                        IsFixable = false,
                    });
                }
            }

            // 共通基底OriginFocusで探すことで、Transform版(FloatOriginFocus)と
            // LogicalTransform版(LogicalOriginFocus)のどちらも1つとして数える。
            OriginFocus[] focuses = Object.FindObjectsByType<OriginFocus>();
            if (focuses.Length == 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = OmniL10n.Tr(
                        "No active object has a Float Origin Focus (FloatOriginFocus/LogicalOriginFocus). " +
                        "Float Origin rebasing will not occur."),
                    RecommendedFix = OmniL10n.Tr(
                        "Add FloatOriginFocus or LogicalOriginFocus to the camera that actually renders " +
                        "(or the player rig carrying it)."),
                    IsFixable = false,
                });
            }
            else if (focuses.Length > 1)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = IssueCategory.Scene,
                    Description = OmniL10n.Tr(
                        "{0} Float Origin Focus objects are active (there must be exactly one).",
                        focuses.Length),
                    RecommendedFix = OmniL10n.Tr("Disable or remove all but one."),
                    IsFixable = false,
                });
            }

            for (int i = 0; i < focuses.Length; i++)
            {
                OriginFocus focus = focuses[i];
                if (focus == null || !focus.TryGetComponent<LogicalFloatOriginIgnore>(out _)) continue;

                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Critical,
                    Category = IssueCategory.Scene,
                    Description = OmniL10n.Tr(
                        "The Focus on '{0}' also has LogicalFloatOriginIgnore. A Focus must always be a " +
                        "shift target.", GetHierarchyPath(focus.transform)),
                    RecommendedFix = OmniL10n.Tr(
                        "Remove LogicalFloatOriginIgnore (leaving it will stop rebasing)."),
                    TargetObjectId = GlobalObjectId.GetGlobalObjectIdSlow(focus),
                    IsFixable = false,
                });
            }

            LogicalCamera[] legacyLogicalCameras = Object.FindObjectsByType<LogicalCamera>();
            if (legacyLogicalCameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = OmniL10n.Tr(
                        "{0} deprecated LogicalCamera component(s) remain.", legacyLogicalCameras.Length),
                    RecommendedFix = OmniL10n.Tr(
                        "Migrate with Tools > Omni > Validate Logical Float Origin Migration."),
                    IsFixable = false,
                });
            }
        }
    }
}
