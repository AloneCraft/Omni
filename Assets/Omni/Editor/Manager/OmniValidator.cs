using System.Collections.Generic;
using Omni.Core;
using ScaleSpace;
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;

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
            return issues;
        }

        private static void ValidateCameras(List<OmniIssue> issues)
        {
            Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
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
            Renderer[] renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            var missingMaterials = new HashSet<string>();

            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                Material[] mats = renderers[i].sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] == null)
                    {
                        missingMaterials.Add($"{renderers[i].name}[{j}]");
                    }
                }
            }

            foreach (string name in missingMaterials)
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = IssueCategory.Material,
                    Description = $"Missing Material: {name}",
                    RecommendedFix = "マテリアルを再設定してください。",
                    IsFixable = false,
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
