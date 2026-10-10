using System;
using System.IO;
using System.Linq;
using System.Text;

using Omni.Converter;
using Omni.Editor.Manager.Radial;

using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>現行PatcherからRadial ShaderのGoldenを明示的に再採取します。</summary>
    internal static class OmniRadialGoldenUpdater
    {
        internal const string GoldenDirectory =
            "Assets/Omni/Development/Tests/EditMode/OmniManager/Goldens";
        private const string GoldenSuffix = ".golden.txt";

        /// <summary>通常のテスト実行から分離し、制御されたEditor自動化からだけ呼ぶGolden更新入口です。</summary>
        internal static void CaptureCurrentGoldens()
        {
            string[] goldenPaths = Directory.GetFiles(GoldenDirectory, "*" + GoldenSuffix)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (goldenPaths.Length == 0)
            {
                throw new InvalidOperationException("更新対象のShader Goldenがありません。");
            }

            var index = new StringBuilder();
            index.AppendLine("# 現行OmniShaderPatcherから明示的に採取したGolden");
            index.AppendLine("# logical-source-path\tinjected-passes");
            foreach (string goldenPath in goldenPaths)
            {
                string sourcePath = SourcePathFromGoldenPath(goldenPath);
                string fullSourcePath = UnityAssetPathResolver.GetFullPath(sourcePath);
                if (!File.Exists(fullSourcePath))
                {
                    throw new FileNotFoundException(
                        "Goldenに対応する入力Shaderがありません。",
                        sourcePath);
                }

                string source = File.ReadAllText(fullSourcePath);
                OmniShaderPatcher.PatchResult result =
                    OmniShaderGenerator.PatchText(source, sourcePath);
                if (!result.Parsed || result.Diagnostics.Any(diagnostic => diagnostic.IsError))
                {
                    throw new InvalidOperationException(
                        sourcePath + " のGoldenを安全に生成できません。\n" +
                        string.Join("\n", result.Diagnostics));
                }

                File.WriteAllText(
                    goldenPath,
                    NormalizeGoldenText(result.Text),
                    new UTF8Encoding(false));
                index.Append(sourcePath)
                    .Append('\t')
                    .Append(result.InjectedCount)
                    .AppendLine();
            }

            File.WriteAllText(
                Path.Combine(GoldenDirectory, "_index.tsv"),
                NormalizeGoldenText(index.ToString()),
                new UTF8Encoding(false));
            AssetDatabase.Refresh();
            Debug.Log($"[Omni] Shader Goldenを現行Patcherから{goldenPaths.Length}件更新しました。");
        }

        /// <summary>GoldenをOS非依存のLFと末尾空白なしへ正規化します。</summary>
        internal static string NormalizeGoldenText(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = normalized.Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                lines[index] = lines[index].TrimEnd(' ', '\t');
            }

            return string.Join("\n", lines).TrimEnd('\n') + "\n";
        }

        internal static string SourcePathFromGoldenPath(string goldenPath)
        {
            string fileName = Path.GetFileName(goldenPath);
            if (!fileName.EndsWith(GoldenSuffix, StringComparison.Ordinal))
            {
                throw new ArgumentException("Shader Goldenではありません。", nameof(goldenPath));
            }

            return fileName.Substring(0, fileName.Length - GoldenSuffix.Length)
                .Replace('~', '/');
        }
    }
}
