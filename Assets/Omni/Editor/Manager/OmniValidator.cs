using System.Collections.Generic;
using Omni;
using Omni.Bake;
using Omni.Core;
using ScaleSpace;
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
                Debug.Log("[OmniValidator] 問題は見つかりませんでした。");
                return;
            }

            int fixable = issues.FindAll(i => i.IsFixable).Count;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[OmniValidator] {issues.Count}件の問題（うち自動修復可能: {fixable}件）");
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
                    Description = "シーン内にアクティブな Omni Camera (RadialCamera コンポーネント) がありません。",
                    RecommendedFix = "MainCamera に RadialCamera コンポーネントを追加してください。",
                    IsFixable = true,
                });
            }

            if (mainCameraCount > 1)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = $"MainCamera タグが {mainCameraCount} 個のカメラに付いています。",
                    RecommendedFix = "MainCamera タグは1つのカメラだけに付けてください。",
                    IsFixable = false,
                });
            }

            if (mainCameraCount == 0 && cameras.Length > 0)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Camera,
                    Description = "MainCamera タグが付いたカメラがありません。",
                    RecommendedFix = "1つのカメラに MainCamera タグを設定してください。",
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
                            ? $"壊れたマテリアル参照（実体の無いGUID）: {GetHierarchyPath(renderer.transform)}[{j}]"
                            : $"Missing Material: {GetHierarchyPath(renderer.transform)}[{j}]",
                        RecommendedFix = isDanglingPrefabOverride
                            ? "Tools > Omni > Repair Dangling Materials でプレハブのデフォルト値に戻せます。"
                            : "マテリアルを再設定してください。",
                        TargetAssetPath = AssetDatabase.GetAssetPath(renderer.gameObject),
                        TargetObjectId = GlobalObjectId.GetGlobalObjectIdSlow(renderer),
                        IsFixable = isDanglingPrefabOverride,
                    });
                }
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
            const string bakeTabHint = "Window > Omni > Omni Manager の「ベイク」タブで（再）ベイクしてください。";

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
                    Description = $"シーン「{scene.name}」は RadialCamera を使用していますが、ベイクデータがありません。",
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
                return;
            }

            RadialBakeData data = binding.Data;

            ScaleSpaceRadialSettings currentSettings = ScaleSpaceRadialSettings.FromDriver(activeDriver);
            if (!currentSettings.Equals(data.BakedSettings))
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = $"シーン「{scene.name}」のベイクデータが、現在の RadialCamera 設定と一致しません。",
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
            }

            string currentHash = RadialBaker.ComputeCurrentSceneContentHash(scene);
            if (currentHash != data.SceneContentHash)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Scene,
                    Description = $"シーン「{scene.name}」の内容がベイク後に変更されています（Renderer追加/移動/Mesh変更等）。",
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
            }

            if (binding.RendererCount != data.Entries.Length)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = IssueCategory.Scene,
                    Description = $"シーン「{scene.name}」の RadialBakeBinding とベイクデータの件数が一致しません。",
                    RecommendedFix = bakeTabHint,
                    IsFixable = true,
                });
            }
            else
            {
                for (int i = 0; i < binding.RendererCount; i++)
                {
                    if (binding.GetRenderer(i) != null)
                        continue;

                    issues.Add(new OmniIssue
                    {
                        Severity = IssueSeverity.Error,
                        Category = IssueCategory.Scene,
                        Description = $"シーン「{scene.name}」の RadialBakeBinding に Renderer 参照の欠落があります。",
                        RecommendedFix = bakeTabHint,
                        IsFixable = true,
                    });
                    break;
                }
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
                    Description = $"Logical Precision 設定が無効です: {message}",
                    RecommendedFix = "Project Settings > Omni で設定を修正してください。",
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
                    RecommendedFix = "Project Settings > Omni で設定を確認してください。",
                    IsFixable = false,
                });
            }
        }
    }
}
