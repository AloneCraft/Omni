using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Omni の文書（Markdown）を、外部のライブラリやネットワークを使わない1枚の HTML へ変換します（Unity の版や環境が変わっても同じ結果になる）。
    /// <para>
    /// 対応する書式は文書で使うものだけです: 見出し（#〜####）、段落、箇条書き（- と 1.、字下げで入れ子）、表（GitHub の | 区切り）、
    /// コードブロック（```）、引用（&gt;）、区切り線（---）、行内の `code`・**太字**・*斜体*・[リンク](url)・![画像](path)。
    /// 見出しから目次を作り、明るい表示と暗い表示（OS の設定）の両方に合う CSS を埋め込みます。改行は LF に揃えます。
    /// </para>
    /// </summary>
    internal static class OmniMarkdownHtml
    {
        private static readonly Regex s_Heading = new Regex(@"^(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);
        private static readonly Regex s_Ordered = new Regex(@"^(\s*)(\d+)[.)]\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex s_Unordered = new Regex(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex s_TableSeparator = new Regex(@"^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?\s*$", RegexOptions.Compiled);
        private static readonly Regex s_Rule = new Regex(@"^\s*([-*_])(\s*\1){2,}\s*$", RegexOptions.Compiled);

        /// <summary>Markdown を HTML の文書へ変換します。題名は最初の # 見出し（無ければ <paramref name="fallbackTitle"/>）です。</summary>
        public static string Convert(string markdown, string fallbackTitle)
        {
            string[] lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var body = new StringBuilder();
            var toc = new List<(int Level, string Id, string Text)>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            string title = null;
            int i = 0;
            while (i < lines.Length)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) { i++; continue; }
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    string language = line.Trim().Substring(3).Trim();
                    var code = new StringBuilder();
                    i++;
                    while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    {
                        code.Append(lines[i]).Append('\n');
                        i++;
                    }
                    i++;
                    body.Append("<pre><code").Append(language.Length > 0 ? " class=\"language-" + Attribute(language) + "\"" : "").Append('>')
                        .Append(Escape(code.ToString().TrimEnd('\n'))).Append("</code></pre>\n");
                    continue;
                }
                Match heading = s_Heading.Match(line);
                if (heading.Success)
                {
                    int level = heading.Groups[1].Value.Length;
                    string text = heading.Groups[2].Value;
                    string id = UniqueId(Slug(text), ids);
                    if (level == 1 && title == null) title = PlainText(text);
                    if (level >= 2 && level <= 3) toc.Add((level, id, Inline(text)));
                    body.Append("<h").Append(level).Append(" id=\"").Append(id).Append("\">").Append(Inline(text)).Append("</h").Append(level).Append(">\n");
                    i++;
                    continue;
                }
                if (s_Rule.IsMatch(line)) { body.Append("<hr>\n"); i++; continue; }
                if (line.TrimStart().StartsWith(">", StringComparison.Ordinal))
                {
                    var quote = new List<string>();
                    while (i < lines.Length && lines[i].TrimStart().StartsWith(">", StringComparison.Ordinal))
                    {
                        quote.Add(lines[i].TrimStart().Substring(1).TrimStart());
                        i++;
                    }
                    body.Append("<blockquote>\n").Append(Paragraphs(quote)).Append("</blockquote>\n");
                    continue;
                }
                if (IsTableStart(lines, i))
                {
                    i = Table(lines, i, body);
                    continue;
                }
                if (s_Unordered.IsMatch(line) || s_Ordered.IsMatch(line))
                {
                    i = List(lines, i, body);
                    continue;
                }
                var paragraph = new List<string>();
                while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && !StartsBlock(lines, i))
                {
                    paragraph.Add(lines[i].Trim());
                    i++;
                }
                body.Append("<p>").Append(Inline(string.Join("\n", paragraph))).Append("</p>\n");
            }
            return Page(title ?? fallbackTitle ?? "Omni", toc, body.ToString());
        }

        private static bool StartsBlock(string[] lines, int i)
        {
            string line = lines[i];
            string trimmed = line.TrimStart();
            return trimmed.StartsWith("```", StringComparison.Ordinal) || s_Heading.IsMatch(line) || s_Rule.IsMatch(line) ||
                trimmed.StartsWith(">", StringComparison.Ordinal) || IsTableStart(lines, i) ||
                s_Unordered.IsMatch(line) || s_Ordered.IsMatch(line);
        }

        private static string Paragraphs(List<string> lines)
        {
            var html = new StringBuilder();
            var paragraph = new List<string>();
            foreach (string line in lines.Append(string.Empty))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    if (paragraph.Count > 0) html.Append("<p>").Append(Inline(string.Join("\n", paragraph))).Append("</p>\n");
                    paragraph.Clear();
                }
                else
                {
                    paragraph.Add(line.Trim());
                }
            }
            return html.ToString();
        }

        // ── 表 ──

        private static bool IsTableStart(string[] lines, int i) =>
            i + 1 < lines.Length && lines[i].Contains("|") && s_TableSeparator.IsMatch(lines[i + 1]);

        private static int Table(string[] lines, int i, StringBuilder body)
        {
            string[] header = Cells(lines[i]);
            string[] alignment = Cells(lines[i + 1]).Select(cell =>
            {
                string c = cell.Trim();
                bool left = c.StartsWith(":", StringComparison.Ordinal), right = c.EndsWith(":", StringComparison.Ordinal);
                return left && right ? "center" : right ? "right" : left ? "left" : null;
            }).ToArray();
            body.Append("<div class=\"table\"><table>\n<thead><tr>");
            for (int c = 0; c < header.Length; c++) body.Append(Cell("th", header[c], alignment, c));
            body.Append("</tr></thead>\n<tbody>\n");
            i += 2;
            while (i < lines.Length && lines[i].Contains("|") && !string.IsNullOrWhiteSpace(lines[i]))
            {
                string[] row = Cells(lines[i]);
                body.Append("<tr>");
                for (int c = 0; c < header.Length; c++) body.Append(Cell("td", c < row.Length ? row[c] : string.Empty, alignment, c));
                body.Append("</tr>\n");
                i++;
            }
            body.Append("</tbody></table></div>\n");
            return i;
        }

        private static string Cell(string tag, string text, string[] alignment, int column)
        {
            string align = column < alignment.Length ? alignment[column] : null;
            return "<" + tag + (align != null ? " style=\"text-align:" + align + "\"" : "") + ">" + Inline(text.Trim()) + "</" + tag + ">";
        }

        // 行を | で分けます（`code` の中と \| は区切りにしない）。
        private static string[] Cells(string line)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("|", StringComparison.Ordinal)) trimmed = trimmed.Substring(1);
            if (trimmed.EndsWith("|", StringComparison.Ordinal) && !trimmed.EndsWith("\\|", StringComparison.Ordinal)) trimmed = trimmed.Substring(0, trimmed.Length - 1);
            var cells = new List<string>();
            var current = new StringBuilder();
            bool code = false;
            for (int k = 0; k < trimmed.Length; k++)
            {
                char ch = trimmed[k];
                if (ch == '\\' && k + 1 < trimmed.Length && trimmed[k + 1] == '|') { current.Append('|'); k++; continue; }
                if (ch == '`') code = !code;
                if (ch == '|' && !code) { cells.Add(current.ToString()); current.Clear(); continue; }
                current.Append(ch);
            }
            cells.Add(current.ToString());
            return cells.ToArray();
        }

        // ── 箇条書き ──

        private static int List(string[] lines, int i, StringBuilder body)
        {
            var stack = new Stack<(int Indent, bool Ordered)>();
            bool itemOpen = false;
            while (i < lines.Length)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    // 空行の次が箇条書きの続きでなければ終わります。
                    if (i + 1 < lines.Length && (s_Unordered.IsMatch(lines[i + 1]) || s_Ordered.IsMatch(lines[i + 1]))) { i++; continue; }
                    break;
                }
                Match unordered = s_Unordered.Match(line), ordered = s_Ordered.Match(line);
                if (!unordered.Success && !ordered.Success)
                {
                    // 字下げした続きの行は、直前の項目の続きです。
                    if (itemOpen && (line.StartsWith(" ", StringComparison.Ordinal) || line.StartsWith("\t", StringComparison.Ordinal)) && !StartsBlock(lines, i))
                    {
                        body.Append('\n').Append(Inline(line.Trim()));
                        i++;
                        continue;
                    }
                    break;
                }
                bool isOrdered = !unordered.Success;
                int indent = Indent(isOrdered ? ordered.Groups[1].Value : unordered.Groups[1].Value);
                string text = isOrdered ? ordered.Groups[3].Value : unordered.Groups[2].Value;
                if (stack.Count == 0 || indent > stack.Peek().Indent)
                {
                    body.Append(isOrdered ? "<ol>\n" : "<ul>\n");
                    stack.Push((indent, isOrdered));
                }
                else
                {
                    while (stack.Count > 1 && indent < stack.Peek().Indent)
                    {
                        body.Append("</li>\n").Append(stack.Pop().Ordered ? "</ol>\n" : "</ul>\n");
                    }
                    body.Append("</li>\n");
                    // 同じ深さで番号付きと番号なしが入れ替わったら、別の箇条書きにします。
                    if (stack.Peek().Ordered != isOrdered)
                    {
                        body.Append(stack.Pop().Ordered ? "</ol>\n" : "</ul>\n").Append(isOrdered ? "<ol>\n" : "<ul>\n");
                        stack.Push((indent, isOrdered));
                    }
                }
                body.Append("<li>").Append(Inline(text));
                itemOpen = true;
                i++;
            }
            while (stack.Count > 0) body.Append("</li>\n").Append(stack.Pop().Ordered ? "</ol>\n" : "</ul>\n");
            return i;
        }

        private static int Indent(string whitespace) => whitespace.Sum(ch => ch == '\t' ? 4 : 1);

        // ── 行内 ──

        /// <summary>行内の書式を HTML にします（コードの中は書式を解釈しません）。</summary>
        internal static string Inline(string text)
        {
            var html = new StringBuilder();
            string[] parts = Regex.Split(text ?? string.Empty, "(`[^`]*`)");
            foreach (string part in parts)
            {
                if (part.Length >= 2 && part[0] == '`' && part[part.Length - 1] == '`')
                {
                    html.Append("<code>").Append(Escape(part.Substring(1, part.Length - 2))).Append("</code>");
                    continue;
                }
                string escaped = Escape(part);
                escaped = Regex.Replace(escaped, @"!\[([^\]]*)\]\(([^)\s]+)\)", m =>
                    "<img src=\"" + Attribute(Unescape(m.Groups[2].Value)) + "\" alt=\"" + m.Groups[1].Value + "\">");
                escaped = Regex.Replace(escaped, @"\[([^\]]+)\]\(([^)\s]+)\)", m =>
                    "<a href=\"" + Attribute(Unescape(m.Groups[2].Value)) + "\">" + m.Groups[1].Value + "</a>");
                escaped = Regex.Replace(escaped, @"\*\*(.+?)\*\*", "<strong>$1</strong>");
                escaped = Regex.Replace(escaped, @"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?![\*\w])", "<em>$1</em>");
                escaped = escaped.Replace("\n", "<br>\n");
                html.Append(escaped);
            }
            return html.ToString();
        }

        private static string PlainText(string text) => Regex.Replace(text, @"[`*_\[\]]|\([^)]*\)", string.Empty).Trim();

        // 置き換える文字は & < > だけです（実行環境の HtmlEncode は日本語を数値の参照にする版があり、結果が環境で変わるため使わない）。
        private static string Escape(string text) =>
            (text ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static string Unescape(string text) =>
            text.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");

        private static string Attribute(string text) => Escape(text).Replace("\"", "&quot;");

        private static string Slug(string text)
        {
            string plain = PlainText(text).ToLowerInvariant();
            var slug = new StringBuilder();
            foreach (char ch in plain)
            {
                if (char.IsLetterOrDigit(ch)) slug.Append(ch);
                else if (slug.Length > 0 && slug[slug.Length - 1] != '-') slug.Append('-');
            }
            string result = slug.ToString().Trim('-');
            return result.Length > 0 ? result : "section";
        }

        private static string UniqueId(string id, HashSet<string> used)
        {
            string candidate = id;
            for (int n = 2; !used.Add(candidate); n++) candidate = id + "-" + n.ToString(CultureInfo.InvariantCulture);
            return candidate;
        }

        // ── 文書 ──

        private static string Page(string title, List<(int Level, string Id, string Text)> toc, string body)
        {
            var html = new StringBuilder();
            html.Append("<!doctype html>\n<html lang=\"ja\">\n<head>\n<meta charset=\"utf-8\">\n")
                .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
                .Append("<title>").Append(Escape(title)).Append("</title>\n<style>\n").Append(Style).Append("</style>\n</head>\n<body>\n");
            if (toc.Count > 1)
            {
                html.Append("<nav class=\"toc\"><div class=\"toc-title\">目次</div><ul>\n");
                foreach ((int level, string id, string text) in toc)
                {
                    html.Append("<li class=\"toc-").Append(level).Append("\"><a href=\"#").Append(id).Append("\">").Append(text).Append("</a></li>\n");
                }
                html.Append("</ul></nav>\n");
            }
            html.Append("<main>\n").Append(body).Append("</main>\n</body>\n</html>\n");
            // Style の複数行リテラルは C# ソースの改行コード（CRLF の作業コピーでは CRLF）を持つため、
            // 出力は LF に固定して、作業コピーの改行コードで内容が変わらないようにします。
            return html.ToString().Replace("\r\n", "\n");
        }

        private const string Style =
@":root{--bg:#ffffff;--fg:#1d2330;--muted:#5b6475;--line:#d9dee7;--code:#f3f5f9;--accent:#2f6fde;--quote:#eef3fc}
@media (prefers-color-scheme:dark){:root{--bg:#14171d;--fg:#e3e7ee;--muted:#9aa4b5;--line:#2c333f;--code:#1d222b;--accent:#7aa7ff;--quote:#1b2331}}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--fg);font:16px/1.75 system-ui,-apple-system,'Segoe UI','Hiragino Sans','Yu Gothic UI',Meiryo,sans-serif;display:flex;gap:32px;justify-content:center;padding:32px 16px}
main{max-width:860px;min-width:0;flex:1}
nav.toc{position:sticky;top:24px;align-self:flex-start;width:240px;font-size:14px;line-height:1.5;border-left:2px solid var(--line);padding-left:14px}
nav.toc ul{list-style:none;margin:0;padding:0}nav.toc li{margin:6px 0}nav.toc .toc-3{padding-left:14px}
.toc-title{font-weight:700;color:var(--muted);margin-bottom:8px}
a{color:var(--accent);text-decoration:none}a:hover{text-decoration:underline}
h1{font-size:30px;line-height:1.3;margin:0 0 20px}h2{font-size:23px;margin:40px 0 12px;padding-bottom:6px;border-bottom:1px solid var(--line)}
h3{font-size:19px;margin:28px 0 8px}h4{font-size:16px;margin:22px 0 6px}
code{font:13.5px/1.6 ui-monospace,Consolas,'Cascadia Mono',monospace;background:var(--code);padding:1px 5px;border-radius:4px}
pre{background:var(--code);padding:14px 16px;border-radius:8px;overflow:auto}pre code{padding:0;background:none}
blockquote{margin:16px 0;padding:8px 16px;background:var(--quote);border-left:4px solid var(--accent);border-radius:4px}
.table{overflow-x:auto;margin:16px 0}table{border-collapse:collapse;min-width:100%;font-size:14.5px}
th,td{border:1px solid var(--line);padding:7px 10px;vertical-align:top;text-align:left}th{background:var(--code)}
img{max-width:100%;border-radius:6px}hr{border:0;border-top:1px solid var(--line);margin:32px 0}
@media (max-width:900px){body{display:block}nav.toc{position:static;width:auto;margin-bottom:24px}}
";
    }
}
