using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Localization
{
    /// <summary>
    /// <c>OmniL10n.Tr/TrCtx/TrContent</c>呼び出しをソースから抽出し、
    /// <c>Assets/Omni/Localization/*.po</c>を保守するEditorツールです。
    /// </summary>
    /// <remarks>
    /// 新しい言語を追加する手順はこれで「&lt;lang&gt;.poを置く → Merge Catalogsを実行 → 訳を埋める」の
    /// 3手に固定されます。抽出は正規表現ではなく最小限の文字単位パーサで行います。
    /// <c>"a" + "b"</c>のような複数行連結には対応しますが、<c>$"..."</c>の補間文字列は
    /// msgidにできない（リテラルでない）ため、その呼び出し箇所は静かにスキップします
    /// （<c>OmniL10n.Tr(string,object[])</c>を書式文字列として使う設計上、抽出対象は常に
    /// リテラルの組み合わせであるべきです）。
    /// </remarks>
    internal static class OmniL10nTools
    {
        private const string CatalogDirectory = "Assets/Omni/Localization";
        private const string PotPath = CatalogDirectory + "/omni.pot";

        private static readonly string[] SourceRoots =
        {
            "Assets/Omni",
            "Assets/Editor",
            "Assets/Scripts",
            "Assets/SharedAssets/Scripts",
            "Assets/_Project",
            "Assets/Scenes",
        };

        private readonly struct CatalogEntry
        {
            internal readonly string Context;
            internal readonly string Id;
            internal readonly List<string> References;

            internal CatalogEntry(string context, string id, List<string> references)
            {
                Context = context;
                Id = id;
                References = references;
            }
        }

        [MenuItem("Tools/Omni/Localization/Extract Strings")]
        public static void ExtractStrings()
        {
            List<CatalogEntry> entries = CollectEntries();
            WritePot(entries);
            Debug.Log($"[OmniL10n] Extracted {entries.Count} unique strings into {PotPath}.");
        }

        [MenuItem("Tools/Omni/Localization/Merge Catalogs")]
        public static void MergeCatalogs()
        {
            string potAbsolutePath = ProjectPathToAbsolute(PotPath);
            if (!File.Exists(potAbsolutePath))
            {
                Debug.LogError($"[OmniL10n] {PotPath} not found. Run Extract Strings first.");
                return;
            }

            List<OmniPoParser.Entry> potEntries = OmniPoParser
                .ParseEntries(File.ReadAllText(potAbsolutePath, Encoding.UTF8))
                .ToList();
            var potKeySet = new HashSet<string>(
                potEntries.Select(CombinedKey), StringComparer.Ordinal);

            string dir = ProjectPathToAbsolute(CatalogDirectory);
            if (!Directory.Exists(dir))
            {
                Debug.LogWarning($"[OmniL10n] {CatalogDirectory} does not exist.");
                return;
            }

            int mergedFiles = 0;
            foreach (string path in Directory.GetFiles(dir, "*.po"))
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                Dictionary<string, string> existing = OmniPoParser.Parse(text);

                var sb = new StringBuilder();
                sb.Append(BuildPoHeader(Path.GetFileNameWithoutExtension(path)));

                foreach (OmniPoParser.Entry potEntry in potEntries)
                {
                    string msgstr = existing.TryGetValue(CombinedKey(potEntry), out string value)
                        ? value
                        : string.Empty;
                    AppendPoEntry(sb, potEntry.Context, potEntry.Id, msgstr);
                }

                // カタログに残っているがomni.potに無い(=ソースから消えた)組み合わせは廃止マークで残す。
                // 翻訳資産を無言で失わないため。
                foreach (OmniPoParser.Entry existingEntry in OmniPoParser.ParseEntries(text))
                {
                    if (potKeySet.Contains(CombinedKey(existingEntry)))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(existingEntry.Context))
                    {
                        sb.Append("#~ msgctxt \"").Append(OmniPoParser.Escape(existingEntry.Context)).Append("\"\n");
                    }

                    sb.Append("#~ msgid \"").Append(OmniPoParser.Escape(existingEntry.Id)).Append("\"\n");
                    sb.Append("#~ msgstr \"").Append(OmniPoParser.Escape(existingEntry.Value)).Append("\"\n\n");
                }

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                mergedFiles++;
            }

            AssetDatabase.Refresh();
            Debug.Log($"[OmniL10n] Merged {potEntries.Count} strings into {mergedFiles} catalog(s).");
        }

        [MenuItem("Tools/Omni/Localization/Report Untranslated")]
        public static void ReportUntranslated()
        {
            string dir = ProjectPathToAbsolute(CatalogDirectory);
            if (!Directory.Exists(dir))
            {
                Debug.LogWarning($"[OmniL10n] {CatalogDirectory} does not exist.");
                return;
            }

            foreach (string path in Directory.GetFiles(dir, "*.po").OrderBy(p => p, StringComparer.Ordinal))
            {
                string locale = Path.GetFileNameWithoutExtension(path);
                Dictionary<string, string> catalog = OmniPoParser.Parse(File.ReadAllText(path, Encoding.UTF8));
                List<string> untranslated = catalog
                    .Where(kvp => string.IsNullOrEmpty(kvp.Value))
                    .Select(kvp => kvp.Key)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList();

                if (untranslated.Count == 0)
                {
                    Debug.Log($"[OmniL10n] {locale}: fully translated ({catalog.Count} strings).");
                    continue;
                }

                var sb = new StringBuilder();
                sb.Append($"[OmniL10n] {locale}: {untranslated.Count}/{catalog.Count} untranslated:\n");
                foreach (string id in untranslated)
                {
                    sb.Append("  - ").Append(id.Replace("\n", "\\n")).Append('\n');
                }

                Debug.LogWarning(sb.ToString());
            }
        }

        private static List<CatalogEntry> CollectEntries()
        {
            var byKey = new Dictionary<string, CatalogEntry>(StringComparer.Ordinal);

            foreach (string root in SourceRoots)
            {
                string absoluteRoot = ProjectPathToAbsolute(root);
                if (!Directory.Exists(absoluteRoot))
                {
                    continue;
                }

                foreach (string filePath in Directory.GetFiles(absoluteRoot, "*.cs", SearchOption.AllDirectories))
                {
                    string relativePath = ToProjectRelativePath(filePath);
                    if (relativePath.Contains("/Tests/") || relativePath.Contains("/Samples/"))
                    {
                        continue;
                    }

                    string text = File.ReadAllText(filePath, Encoding.UTF8);
                    foreach ((string context, string id, int line) in ExtractFromSource(text))
                    {
                        string key = (context ?? string.Empty) + "\u0001" + id;
                        string reference = $"{relativePath}:{line}";
                        if (byKey.TryGetValue(key, out CatalogEntry existing))
                        {
                            existing.References.Add(reference);
                        }
                        else
                        {
                            byKey[key] = new CatalogEntry(context, id, new List<string> { reference });
                        }
                    }
                }
            }

            return byKey.Values
                .OrderBy(e => e.Context ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// <c>OmniL10n.Tr(...)</c> / <c>TrCtx(...)</c> / <c>TrContent(...)</c>の呼び出しから
        /// msgctxt(あれば)とmsgidの組を抜き出します。
        /// </summary>
        private static IEnumerable<(string Context, string Id, int Line)> ExtractFromSource(string text)
        {
            foreach (string marker in new[] { "OmniL10n.TrCtx(", "OmniL10n.TrContent(", "OmniL10n.Tr(" })
            {
                int searchStart = 0;
                while (true)
                {
                    int index = text.IndexOf(marker, searchStart, StringComparison.Ordinal);
                    if (index < 0)
                    {
                        break;
                    }

                    int cursor = index + marker.Length;
                    int line = CountLines(text, index);

                    if (!TryParseConcatenatedLiteral(text, ref cursor, out string first))
                    {
                        searchStart = index + marker.Length;
                        continue;
                    }

                    if (marker == "OmniL10n.TrCtx(")
                    {
                        if (TryConsumeComma(text, ref cursor) &&
                            TryParseConcatenatedLiteral(text, ref cursor, out string second))
                        {
                            yield return (first, second, line);
                        }
                    }
                    else if (marker == "OmniL10n.TrContent(")
                    {
                        yield return (null, first, line);
                        if (TryConsumeComma(text, ref cursor) &&
                            TryParseConcatenatedLiteral(text, ref cursor, out string tooltip))
                        {
                            yield return (null, tooltip, line);
                        }
                    }
                    else
                    {
                        yield return (null, first, line);
                    }

                    searchStart = index + marker.Length;
                }
            }
        }

        private static int CountLines(string text, int uptoIndex)
        {
            int line = 1;
            for (int i = 0; i < uptoIndex && i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                }
            }

            return line;
        }

        private static bool TryConsumeComma(string text, ref int cursor)
        {
            SkipWhitespace(text, ref cursor);
            if (cursor < text.Length && text[cursor] == ',')
            {
                cursor++;
                return true;
            }

            return false;
        }

        private static void SkipWhitespace(string text, ref int cursor)
        {
            while (cursor < text.Length && char.IsWhiteSpace(text[cursor]))
            {
                cursor++;
            }
        }

        /// <summary>
        /// <c>"a" + "b" + "c"</c>のような隣接文字列リテラル連結を1つの論理値へまとめます。
        /// <c>$"..."</c>補間文字列など、リテラルでない式に出会ったらfalseを返します。
        /// </summary>
        private static bool TryParseConcatenatedLiteral(string text, ref int cursor, out string value)
        {
            value = null;
            var sb = new StringBuilder();

            while (true)
            {
                SkipWhitespace(text, ref cursor);
                if (cursor >= text.Length || text[cursor] != '"')
                {
                    return false;
                }

                if (!TryParseStringLiteral(text, ref cursor, out string segment))
                {
                    return false;
                }

                sb.Append(segment);

                int lookahead = cursor;
                SkipWhitespace(text, ref lookahead);
                if (lookahead < text.Length && text[lookahead] == '+')
                {
                    lookahead++;
                    cursor = lookahead;
                    continue;
                }

                break;
            }

            value = sb.ToString();
            return true;
        }

        private static bool TryParseStringLiteral(string text, ref int cursor, out string value)
        {
            value = null;
            if (cursor >= text.Length || text[cursor] != '"')
            {
                return false;
            }

            cursor++;
            var sb = new StringBuilder();
            while (cursor < text.Length)
            {
                char c = text[cursor];
                if (c == '"')
                {
                    cursor++;
                    value = sb.ToString();
                    return true;
                }

                if (c == '\\' && cursor + 1 < text.Length)
                {
                    char next = text[cursor + 1];
                    switch (next)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        default: sb.Append(next); break;
                    }

                    cursor += 2;
                    continue;
                }

                sb.Append(c);
                cursor++;
            }

            // 閉じクォートに達しないまま終端した(壊れた入力)。
            return false;
        }

        private static void WritePot(List<CatalogEntry> entries)
        {
            var sb = new StringBuilder();
            sb.Append(BuildPoHeader("omni"));

            foreach (CatalogEntry entry in entries)
            {
                foreach (string reference in entry.References)
                {
                    sb.Append("#: ").Append(reference).Append('\n');
                }

                AppendPoEntry(sb, entry.Context, entry.Id, string.Empty);
            }

            string dir = ProjectPathToAbsolute(CatalogDirectory);
            Directory.CreateDirectory(dir);
            File.WriteAllText(ProjectPathToAbsolute(PotPath), sb.ToString(), new UTF8Encoding(false));
            AssetDatabase.Refresh();
        }

        private static void AppendPoEntry(StringBuilder sb, string context, string id, string value)
        {
            if (!string.IsNullOrEmpty(context))
            {
                sb.Append("msgctxt \"").Append(OmniPoParser.Escape(context)).Append("\"\n");
            }

            sb.Append("msgid \"").Append(OmniPoParser.Escape(id)).Append("\"\n");
            sb.Append("msgstr \"").Append(OmniPoParser.Escape(value)).Append("\"\n\n");
        }

        private static string BuildPoHeader(string locale)
        {
            return
                "msgid \"\"\n" +
                "msgstr \"\"\n" +
                "\"Content-Type: text/plain; charset=UTF-8\\n\"\n" +
                $"\"Language: {locale}\\n\"\n\n";
        }

        /// <summary>
        /// <see cref="OmniL10n.Tr(string)"/>/<see cref="OmniL10n.TrCtx"/>のキー解決と同じ規則で
        /// (context,id)を1つの検索キーへまとめます。<see cref="OmniPoParser.Parse"/>が返す
        /// 辞書のキーと一致させるためのものです。
        /// </summary>
        private static string CombinedKey(OmniPoParser.Entry entry)
        {
            return entry.Context != null
                ? entry.Context + OmniPoParser.ContextSeparator + entry.Id
                : entry.Id;
        }

        private static string ProjectPathToAbsolute(string projectRelativePath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, projectRelativePath);
        }

        private static string ToProjectRelativePath(string absolutePath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName.Replace('\\', '/');
            string normalized = absolutePath.Replace('\\', '/');
            if (normalized.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase))
            {
                return normalized.Substring(projectRoot.Length + 1);
            }

            return normalized;
        }
    }
}
