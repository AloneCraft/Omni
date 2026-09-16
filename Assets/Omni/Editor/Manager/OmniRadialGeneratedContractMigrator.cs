using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 既存のRadial生成物に残る旧プロジェクト名付き識別子だけをOmni契約へ移行します。
    /// </summary>
    /// <remarks>
    /// 通常のShader生成は引き続き<see cref="OmniShaderGenerator"/>と各専用生成器が担当します。
    /// この移行経路は、現在のValidatorが生成対象として受理しない過去のTMP・BRP・Hidden系を含む
    /// 既存生成物について、関数本体、Pass、Render State、GUIDを変えずに名称だけを正規化します。
    /// </remarks>
    internal static class OmniRadialGeneratedContractMigrator
    {
        internal const string GeneratedRoot =
            Omni.Converter.OmniGeneratedAssetPaths.GeneratedRoot;

        private static readonly string LegacyIdentifier = "Scale" + "SpaceRadial";
        private static readonly string LegacyMacroIdentifier = "SCALE" + "SPACE_RADIAL";

        internal readonly struct MigrationResult
        {
            internal MigrationResult(int migratedFiles, int replacements, IReadOnlyList<string> paths)
            {
                MigratedFiles = migratedFiles;
                Replacements = replacements;
                Paths = paths;
            }

            internal int MigratedFiles { get; }
            internal int Replacements { get; }
            internal IReadOnlyList<string> Paths { get; }
        }

        internal static MigrationResult MigrateAll()
        {
            if (!Directory.Exists(GeneratedRoot))
            {
                throw new DirectoryNotFoundException(
                    "Radial生成物ディレクトリがありません: " + GeneratedRoot);
            }

            string[] paths = Directory.EnumerateFiles(
                    GeneratedRoot,
                    "*",
                    SearchOption.AllDirectories)
                .Where(IsContractTextAsset)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();

            var migratedPaths = new List<string>();
            int replacementCount = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in paths)
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    bool hadUtf8Bom =
                        bytes.Length >= 3 &&
                        bytes[0] == 0xEF &&
                        bytes[1] == 0xBB &&
                        bytes[2] == 0xBF;
                    string before = DecodeUtf8(bytes, hadUtf8Bom);
                    string after = RewriteLegacyContractText(
                        before,
                        out int fileReplacementCount);
                    if (fileReplacementCount == 0)
                    {
                        continue;
                    }

                    string expected = before
                        .Replace(LegacyIdentifier, "OmniRadial", StringComparison.Ordinal)
                        .Replace(LegacyMacroIdentifier, "OMNI_RADIAL", StringComparison.Ordinal);
                    if (!string.Equals(expected, after, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            "名称以外の差分を検出したため生成物の移行を中止しました: " + path);
                    }

                    File.WriteAllText(
                        path,
                        after,
                        new UTF8Encoding(encoderShouldEmitUTF8Identifier: hadUtf8Bom));
                    migratedPaths.Add(path.Replace('\\', '/'));
                    replacementCount += fileReplacementCount;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.Refresh();
            return new MigrationResult(
                migratedPaths.Count,
                replacementCount,
                migratedPaths);
        }

        internal static string RewriteLegacyContractText(
            string text,
            out int replacementCount)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            int identifierCount = CountOccurrences(text, LegacyIdentifier);
            int macroCount = CountOccurrences(text, LegacyMacroIdentifier);
            replacementCount = identifierCount + macroCount;
            if (replacementCount == 0)
            {
                return text;
            }

            return text
                .Replace(LegacyIdentifier, "OmniRadial", StringComparison.Ordinal)
                .Replace(LegacyMacroIdentifier, "OMNI_RADIAL", StringComparison.Ordinal);
        }

        private static bool IsContractTextAsset(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".hlsl", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".shadergraph", StringComparison.OrdinalIgnoreCase);
        }

        private static string DecodeUtf8(byte[] bytes, bool hasBom)
        {
            int offset = hasBom ? 3 : 0;
            return new UTF8Encoding(
                    encoderShouldEmitUTF8Identifier: false,
                    throwOnInvalidBytes: true)
                .GetString(bytes, offset, bytes.Length - offset);
        }

        private static int CountOccurrences(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }
    }
}
