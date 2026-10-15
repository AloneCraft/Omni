using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Shader 切替の履歴（<see cref="OmniMaterialShaderMappingStore"/>）に残る、Material が保存していた keyword のうち、
/// 元の Shader や Radial Shader が宣言していないものを Material ごとに報告します。
/// 切替中（Radial 有効）に実行します。宣言の有無は <c>LocalKeywordSpace.FindKeyword</c> で調べ、
/// 存在しない keyword でも Error ログを出しません。
/// </summary>
internal static class OmniMaterialKeywordMismatchReport
{
    internal const string OutputPath = "TestResults/MaterialKeywords/keyword-mismatch.txt";

    internal static string Run()
    {
        var text = new StringBuilder();
        int entries = 0;
        int mismatched = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:OmniMaterialShaderMappingStore"))
        {
            string storePath = AssetDatabase.GUIDToAssetPath(guid);
            var store = AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(storePath);
            if (store == null)
            {
                continue;
            }

            text.AppendLine("store=" + storePath + " entries=" + store.Entries.Count);
            foreach (OmniMaterialShaderMappingStore.Entry entry in store.Entries)
            {
                entries++;
                var lines = new List<string>();
                Collect(lines, "original", entry.OriginalShader, entry.OriginalKeywords);
                Collect(lines, "omni", entry.OmniShader, entry.OriginalKeywords);
                Collect(lines, "omni-applied", entry.OmniShader, entry.AppliedKeywords);
                if (lines.Count == 0)
                {
                    continue;
                }

                mismatched++;
                string path = entry.Material != null ? AssetDatabase.GetAssetPath(entry.Material) : "<destroyed>";
                text.AppendLine("material=" + (entry.Material != null ? entry.Material.name : "<destroyed>") +
                    " path=" + path +
                    " currentShader=" + (entry.Material != null && entry.Material.shader != null ? entry.Material.shader.name : "<null>") +
                    " originalShader=" + (entry.OriginalShader != null ? entry.OriginalShader.name : "<null>") +
                    " omniShader=" + (entry.OmniShader != null ? entry.OmniShader.name : "<null>"));
                foreach (string line in lines)
                {
                    text.AppendLine("  " + line);
                }
            }
        }

        string summary = "entries=" + entries + ", withKeywordsTheShaderDoesNotDeclare=" + mismatched;
        text.Insert(0, summary + Environment.NewLine);
        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
        File.WriteAllText(OutputPath, text.ToString(), new UTF8Encoding(false));
        return summary + "; report=" + OutputPath;
    }

    private static void Collect(List<string> lines, string label, Shader shader, string[] keywords)
    {
        if (shader == null || keywords == null)
        {
            return;
        }

        LocalKeywordSpace space = shader.keywordSpace;
        var missing = new List<string>();
        foreach (string name in keywords)
        {
            if (!space.FindKeyword(name).isValid)
            {
                missing.Add(name);
            }
        }

        if (missing.Count > 0)
        {
            lines.Add(label + " shader '" + shader.name + "' does not declare: " + string.Join(", ", missing));
        }
    }
}
