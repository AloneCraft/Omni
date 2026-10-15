using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 検証コードが品質レベルの URP 資産を差し替えている間（<see cref="OmniPipelineOverrideRegistry"/>）は、
    /// ProjectSettings/QualitySettings.asset を保存させません。差し替えた資産と、URP が書き写した
    /// antiAliasing が導入先の Project Settings に残らないようにするためです。
    /// </summary>
    internal sealed class OmniPipelineOverrideSaveGuard : AssetModificationProcessor
    {
        internal const string QualitySettingsPath = "ProjectSettings/QualitySettings.asset";

        private static string[] OnWillSaveAssets(string[] paths)
        {
            return FilterSavePaths(paths);
        }

        /// <summary>外した資産は変更ありのまま残り、元へ戻した後の保存で書かれます。</summary>
        internal static string[] FilterSavePaths(string[] paths)
        {
            if (paths == null || !OmniPipelineOverrideRegistry.IsActive)
            {
                return paths;
            }

            var kept = new List<string>(paths.Length);
            for (int index = 0; index < paths.Length; index++)
            {
                if (!string.Equals(paths[index], QualitySettingsPath, StringComparison.OrdinalIgnoreCase))
                {
                    kept.Add(paths[index]);
                }
            }

            if (kept.Count == paths.Length)
            {
                return paths;
            }

            Debug.Log("[Omni Verification] 検証用の URP 資産へ差し替え中なので、QualitySettings.asset を保存しませんでした。");
            return kept.ToArray();
        }
    }
}
