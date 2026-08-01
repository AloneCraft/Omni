using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Terminal/Cockpit/Garden/Oasis の4シーンを順番に開き、Validate → Repair → 保存を
    /// 行うバッチドライバー。欠落マテリアル復元作業のための一時診断ツール。
    /// </summary>
    public static class OmniBatchValidateAndRepair
    {
        private static readonly string[] ScenePaths =
        {
            "Assets/Scenes/Terminal/TerminalScene.unity",
            "Assets/Scenes/Cockpit/CockpitScene.unity",
            "Assets/Scenes/Garden/GardenScene.unity",
            "Assets/Scenes/Oasis/OasisScene.unity",
        };

        [MenuItem("Tools/Omni/Batch Validate+Repair All Scenes")]
        public static void Run()
        {
            Directory.CreateDirectory(Path.GetFullPath("ProbeOutput"));
            var sb = new StringBuilder();

            foreach (string scenePath in ScenePaths)
            {
                sb.AppendLine($"===== {scenePath} =====");
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

                List<OmniIssue> before = OmniValidator.ValidateAll();
                sb.AppendLine($"-- BEFORE: {before.Count}件 --");
                foreach (OmniIssue issue in before)
                    sb.AppendLine($"  [{issue.SeverityLabel}/{issue.Category}] {issue.Description} (Fixable={issue.IsFixable})");

                (int repaired, int skipped) = OmniRepairDanglingMaterials.RepairAll();
                sb.AppendLine($"-- REPAIR: repaired={repaired}, skipped={skipped} --");

                EditorSceneManager.SaveOpenScenes();

                List<OmniIssue> after = OmniValidator.ValidateAll();
                sb.AppendLine($"-- AFTER: {after.Count}件 --");
                foreach (OmniIssue issue in after)
                    sb.AppendLine($"  [{issue.SeverityLabel}/{issue.Category}] {issue.Description} (Fixable={issue.IsFixable}) TargetAsset={issue.TargetAssetPath}");

                sb.AppendLine();
            }

            string report = sb.ToString();
            File.WriteAllText(Path.GetFullPath("ProbeOutput/BatchValidateRepair.result.txt"), report, Encoding.UTF8);
            Debug.Log(report);

            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
    }
}
