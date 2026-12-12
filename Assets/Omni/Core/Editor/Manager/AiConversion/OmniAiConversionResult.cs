using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using UnityEngine;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>規則 1〜14 のうち 1 つの結果です。</summary>
    [Serializable]
    public sealed class OmniAiRuleResult
    {
        public int id;

        /// <summary>"PASS"／"FAIL"／"UNKNOWN"／"N/A"。</summary>
        public string result;

        public string reason;
    }

    /// <summary>AI が「人が判断すべき」と挙げた箇所です。</summary>
    [Serializable]
    public sealed class OmniAiHumanDecision
    {
        public string kind;
        public string location;
        public string detail;
    }

    /// <summary>Shader Graph のときの作業内容です。</summary>
    [Serializable]
    public sealed class OmniAiGraphInfo
    {
        /// <summary>"direct"（.shadergraph を直接編集した）／"manual"（手順書）／""（Graph ではない）。</summary>
        public string mode = string.Empty;

        public List<string> customFunctionFiles = new List<string>();
        public List<string> steps = new List<string>();
    }

    /// <summary>
    /// AI が返す結果 JSON（<c>omni.ai-conversion-result/1</c>）です。エージェントは決まったパスへ書き、チャットは Manager の貼り付け欄に貼ります。
    /// 取り込み前に <see cref="TryValidate"/> で検査します（source 不一致、危険なパス、許可範囲外のファイル、規則欠けは拒否）。
    /// </summary>
    [Serializable]
    public sealed class OmniAiConversionResult
    {
        public const string SchemaId = "omni.ai-conversion-result/1";
        public const string ActionModified = "modified";
        public const string ActionNone = "none";
        public const int RuleCount = 14;
        public const int MaxJsonChars = 1024 * 1024;

        // schema は初期値を持たない。JsonUtility は欠けたキーを初期値のままにするため、初期値があると schema の欠落を見逃す。
        public string schema;
        public string source;
        public int attempt;
        public string route;
        public string routeReason;
        public string action;
        public List<string> modifiedFiles = new List<string>();
        public List<OmniAiRuleResult> rules = new List<OmniAiRuleResult>();
        public List<OmniAiHumanDecision> humanDecisions = new List<OmniAiHumanDecision>();
        public List<string> unverified = new List<string>();
        public OmniAiGraphInfo graph = new OmniAiGraphInfo();
        public bool experimental;

        private static readonly string[] s_RuleResults = { "PASS", "FAIL", "UNKNOWN", "N/A" };
        private static readonly string s_RouteLetters = "ABCDEFGHI";

        /// <summary>
        /// 手順書を "modified" として扱っていた呼び出し元のための互換プロパティです。
        /// Manager は <see cref="action"/> と <see cref="HasManualSteps"/> から受信状態を判断します。
        /// </summary>
        public string EffectiveAction
        {
            get
            {
                if (string.Equals(action, ActionNone, StringComparison.Ordinal) && HasManualSteps) return ActionModified;
                return action ?? string.Empty;
            }
        }

        /// <summary>Shader Graph の手順書として、人が行う手順を持っているか。</summary>
        public bool HasManualSteps =>
            graph != null && string.Equals(graph.mode, "manual", StringComparison.Ordinal) &&
            graph.steps != null && graph.steps.Exists(step => !string.IsNullOrWhiteSpace(step));

        /// <summary>結果が FAIL と答えた最初の規則。無ければ null。</summary>
        public OmniAiRuleResult FirstFailedRule()
        {
            if (rules == null) return null;
            foreach (OmniAiRuleResult rule in rules)
                if (rule != null && string.Equals(rule.result, "FAIL", StringComparison.Ordinal)) return rule;
            return null;
        }

        public string ToJson() => JsonUtility.ToJson(this, true);

        // ── 取り出し ────────────────────────────────────────────────

        /// <summary>
        /// 貼り付けられた文章から結果 JSON を取り出します。```json で囲んだブロックを（複数あれば後ろから）先に試し、
        /// 無ければ最初の <c>{</c> から最後の <c>}</c> までを試します。形式の検査（<see cref="TryValidate"/>）はしません。
        /// </summary>
        public static bool TryExtract(string pastedText, out OmniAiConversionResult result, out string error)
        {
            result = null;
            error = null;
            if (string.IsNullOrWhiteSpace(pastedText))
            {
                error = OmniL10n.Tr("The pasted text is empty.");
                return false;
            }

            if (pastedText.Length > MaxJsonChars)
            {
                error = OmniL10n.Tr("The pasted text is too large (limit {0} characters).", MaxJsonChars);
                return false;
            }

            // ```json で囲んだブロックを後ろから見る。schema が合うものを優先し、無ければ最後に読めたもの。
            string lastParseError = null;
            OmniAiConversionResult fallback = null;
            List<string> fenced = ExtractJsonFences(pastedText);
            for (int i = fenced.Count - 1; i >= 0; i--)
            {
                if (!TryParse(fenced[i], out OmniAiConversionResult parsed, out string parseError))
                {
                    lastParseError = parseError;
                    continue;
                }

                if (string.Equals(parsed.schema, SchemaId, StringComparison.Ordinal))
                {
                    result = parsed;
                    return true;
                }

                if (fallback == null) fallback = parsed;
            }

            if (fallback != null)
            {
                result = fallback;
                return true;
            }

            int open = pastedText.IndexOf('{');
            int close = pastedText.LastIndexOf('}');
            if (open >= 0 && close > open)
            {
                if (TryParse(pastedText.Substring(open, close - open + 1), out OmniAiConversionResult parsed, out string parseError))
                {
                    result = parsed;
                    return true;
                }

                lastParseError = parseError;
            }

            error = lastParseError ?? OmniL10n.Tr("No result JSON was found in the pasted text.");
            return false;
        }

        internal static bool TryParse(string json, out OmniAiConversionResult result, out string error)
        {
            result = null;
            error = null;
            try
            {
                var parsed = JsonUtility.FromJson<OmniAiConversionResult>(json);
                if (parsed == null)
                {
                    error = OmniL10n.Tr("The result JSON could not be read.");
                    return false;
                }

                parsed.modifiedFiles = parsed.modifiedFiles ?? new List<string>();
                parsed.rules = parsed.rules ?? new List<OmniAiRuleResult>();
                parsed.humanDecisions = parsed.humanDecisions ?? new List<OmniAiHumanDecision>();
                parsed.unverified = parsed.unverified ?? new List<string>();
                parsed.graph = parsed.graph ?? new OmniAiGraphInfo();
                parsed.graph.customFunctionFiles = parsed.graph.customFunctionFiles ?? new List<string>();
                parsed.graph.steps = parsed.graph.steps ?? new List<string>();
                result = parsed;
                return true;
            }
            catch (Exception exception)
            {
                error = OmniL10n.Tr("The result JSON could not be read: {0}", exception.Message);
                return false;
            }
        }

        private static List<string> ExtractJsonFences(string text)
        {
            var blocks = new List<string>();
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            StringBuilder current = null;
            int openTicks = 0;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (current == null)
                {
                    int ticks = LeadingBackticks(line);
                    if (ticks >= 3 && line.Substring(ticks).Trim().Equals("json", StringComparison.OrdinalIgnoreCase))
                    {
                        current = new StringBuilder();
                        openTicks = ticks;
                    }
                }
                else
                {
                    int ticks = LeadingBackticks(line);
                    if (ticks >= openTicks && ticks == line.Length)
                    {
                        blocks.Add(current.ToString());
                        current = null;
                    }
                    else
                    {
                        current.Append(raw).Append('\n');
                    }
                }
            }

            return blocks;
        }

        private static int LeadingBackticks(string line)
        {
            int count = 0;
            while (count < line.Length && line[count] == '`') count++;
            return count;
        }

        // ── 検査 ────────────────────────────────────────────────────

        /// <summary>
        /// 取り込んでよい結果かを検査します。
        /// </summary>
        /// <param name="expectedSource">依頼した対象のプロジェクト相対パス。</param>
        /// <param name="allowedFiles">依頼が変更を許したプロジェクト相対パス。対象と同じフォルダの新しい .shader／.hlsl／.shadergraph も許す。</param>
        /// <param name="expectedAttempt">依頼の試行回数。0 なら比べない。</param>
        /// <param name="allowRouteI">実験的な振り分け I を許すか（実験的機能が有効な依頼のみ）。</param>
        public static bool TryValidate(OmniAiConversionResult result, string expectedSource,
            IEnumerable<string> allowedFiles, out string error, int expectedAttempt = 0, bool allowRouteI = true)
        {
            error = null;
            if (result == null)
            {
                error = OmniL10n.Tr("There is no result.");
                return false;
            }

            if (!string.Equals(result.schema, SchemaId, StringComparison.Ordinal))
            {
                error = OmniL10n.Tr("The schema must be \"{0}\".", SchemaId);
                return false;
            }

            if (!OmniAiPathRules.IsSafeProjectRelative(result.source, out string sourceProblem))
            {
                error = OmniL10n.Tr("The source path is not valid: {0}", sourceProblem);
                return false;
            }

            if (!OmniAiPathRules.AreSame(result.source, expectedSource))
            {
                error = OmniL10n.Tr("The result is for \"{0}\", but the request is for \"{1}\".", result.source, expectedSource);
                return false;
            }

            if (result.attempt < 1 || (expectedAttempt > 0 && result.attempt != expectedAttempt))
            {
                error = expectedAttempt > 0
                    ? OmniL10n.Tr("The result is for attempt {0}, but the current request is attempt {1}.", result.attempt, expectedAttempt)
                    : OmniL10n.Tr("The attempt number must be 1 or more.");
                return false;
            }

            if (string.IsNullOrEmpty(result.route) || result.route.Length != 1 || s_RouteLetters.IndexOf(result.route[0]) < 0)
            {
                error = OmniL10n.Tr("The route must be one letter from A to I.");
                return false;
            }

            if (result.route[0] == 'I' && !allowRouteI)
            {
                error = OmniL10n.Tr("Route I is only available when the experimental option is enabled.");
                return false;
            }

            bool modified = string.Equals(result.action, ActionModified, StringComparison.Ordinal);
            bool none = string.Equals(result.action, ActionNone, StringComparison.Ordinal);
            if (!modified && !none)
            {
                error = OmniL10n.Tr("The action must be \"modified\" or \"none\".");
                return false;
            }

            if (!ValidateModifiedFiles(result, expectedSource, allowedFiles, modified, out error)) return false;
            if (!ValidateRules(result, out error)) return false;
            return ValidateGraph(result, out error);
        }

        private static bool ValidateModifiedFiles(OmniAiConversionResult result, string expectedSource,
            IEnumerable<string> allowedFiles, bool modified, out string error)
        {
            error = null;
            List<string> files = result.modifiedFiles ?? new List<string>();
            if (!modified && files.Count > 0)
            {
                error = OmniL10n.Tr("The action is \"none\" but modifiedFiles is not empty.");
                return false;
            }

            if (modified && files.Count == 0)
            {
                error = OmniL10n.Tr("The action is \"modified\" but modifiedFiles is empty.");
                return false;
            }

            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (allowedFiles != null)
                foreach (string path in allowedFiles)
                    if (!string.IsNullOrEmpty(path)) allowed.Add(OmniAiPathRules.Normalize(path));

            foreach (string file in files)
            {
                if (!OmniAiPathRules.IsSafeProjectRelative(file, out string problem))
                {
                    error = OmniL10n.Tr("A modified file path is not valid ({0}): {1}", file ?? string.Empty, problem);
                    return false;
                }

                string normalized = OmniAiPathRules.Normalize(file);
                if (allowed.Contains(normalized)) continue;
                if (OmniAiPathRules.IsNewFileNextToSource(normalized, expectedSource)) continue;
                error = OmniL10n.Tr("The modified file \"{0}\" is outside the files the request allowed.", file);
                return false;
            }

            return true;
        }

        private static bool ValidateRules(OmniAiConversionResult result, out string error)
        {
            error = null;
            List<OmniAiRuleResult> rules = result.rules ?? new List<OmniAiRuleResult>();
            var seen = new bool[RuleCount + 1];
            foreach (OmniAiRuleResult rule in rules)
            {
                if (rule == null || rule.id < 1 || rule.id > RuleCount)
                {
                    error = OmniL10n.Tr("A rule id is out of range (1 to {0}).", RuleCount);
                    return false;
                }

                if (seen[rule.id])
                {
                    error = OmniL10n.Tr("Rule {0} appears more than once.", rule.id);
                    return false;
                }

                seen[rule.id] = true;
                if (Array.IndexOf(s_RuleResults, rule.result) < 0)
                {
                    error = OmniL10n.Tr("Rule {0} has an invalid result (use PASS, FAIL, UNKNOWN or N/A).", rule.id);
                    return false;
                }

                bool needsReason = rule.result == "FAIL" || rule.result == "UNKNOWN";
                if (needsReason && string.IsNullOrWhiteSpace(rule.reason))
                {
                    error = OmniL10n.Tr("Rule {0} is {1} but has no reason.", rule.id, rule.result);
                    return false;
                }
            }

            for (int id = 1; id <= RuleCount; id++)
            {
                if (seen[id]) continue;
                error = OmniL10n.Tr("Rule {0} is missing. All rules 1 to {1} are required.", id, RuleCount);
                return false;
            }

            return true;
        }

        private static bool ValidateGraph(OmniAiConversionResult result, out string error)
        {
            error = null;
            OmniAiGraphInfo graph = result.graph ?? new OmniAiGraphInfo();
            string mode = graph.mode ?? string.Empty;
            if (mode != string.Empty && mode != "direct" && mode != "manual")
            {
                error = OmniL10n.Tr("graph.mode must be \"direct\", \"manual\" or empty.");
                return false;
            }

            foreach (string file in graph.customFunctionFiles ?? new List<string>())
            {
                if (OmniAiPathRules.IsSafeProjectRelative(file, out string problem)) continue;
                error = OmniL10n.Tr("A customFunctionFiles path is not valid ({0}): {1}", file ?? string.Empty, problem);
                return false;
            }

            return true;
        }
    }

    /// <summary>AI が返す・Manager が扱うプロジェクト相対パスの規則です。</summary>
    public static class OmniAiPathRules
    {
        /// <summary>新しいファイルとして許す拡張子（対象と同じフォルダ）。</summary>
        public static readonly string[] AllowedNewFileExtensions = { ".shader", ".hlsl", ".shadergraph" };

        /// <summary>区切りを / にそろえ、先頭の ./ を外します。</summary>
        public static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            string normalized = path.Replace('\\', '/').Trim();
            while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized.Substring(2);
            return normalized;
        }

        public static bool AreSame(string a, string b) =>
            string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// プロジェクト相対パスとして安全か。空、絶対パス（/ 始まり、ドライブ名、UNC）、バックスラッシュ、<c>..</c>、
        /// 制御文字を含むものは拒否します。
        /// </summary>
        public static bool IsSafeProjectRelative(string path, out string problem)
        {
            problem = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                problem = OmniL10n.Tr("empty path");
                return false;
            }

            if (path.IndexOf('\\') >= 0)
            {
                problem = OmniL10n.Tr("backslashes are not allowed (use /)");
                return false;
            }

            if (path.StartsWith("/", StringComparison.Ordinal) || (path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0])))
            {
                problem = OmniL10n.Tr("absolute paths are not allowed");
                return false;
            }

            foreach (char c in path)
            {
                if (c < ' ' || c == ':')
                {
                    problem = OmniL10n.Tr("the path contains characters that are not allowed");
                    return false;
                }
            }

            foreach (string segment in path.Split('/'))
            {
                if (segment == "..")
                {
                    problem = OmniL10n.Tr("\"..\" is not allowed");
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 対象 Shader と同じフォルダにある、許可した拡張子の新しいファイルか（対象の下位フォルダや親フォルダは不可）。
        /// 既存か新規かは見ない（許可の範囲の判定だけ）。.meta は不可。
        /// </summary>
        public static bool IsNewFileNextToSource(string path, string source)
        {
            string normalized = Normalize(path);
            string sourceDirectory = DirectoryOf(Normalize(source));
            if (normalized.Length == 0 || sourceDirectory.Length == 0) return false;
            if (!string.Equals(DirectoryOf(normalized), sourceDirectory, StringComparison.OrdinalIgnoreCase)) return false;
            if (!OmniAiPromptBuilder.IsAiVisible(normalized)) return false;
            foreach (string extension in AllowedNewFileExtensions)
                if (normalized.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static string DirectoryOf(string normalizedPath)
        {
            int slash = normalizedPath.LastIndexOf('/');
            return slash < 0 ? string.Empty : normalizedPath.Substring(0, slash);
        }
    }
}
