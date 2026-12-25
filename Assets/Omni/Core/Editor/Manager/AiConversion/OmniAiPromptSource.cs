using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Localization;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>プロンプトの 1 つの節（最上位の <c># 見出し</c> から次の見出しの前まで）。</summary>
    public sealed class OmniAiPromptSection
    {
        public OmniAiPromptSection(string title, string body)
        {
            Title = title;
            Body = body;
            int paren = title.IndexOf('（');
            Name = (paren >= 0 ? title.Substring(0, paren) : title).Trim();
        }

        /// <summary>見出しの全文（<c># </c> を除く）。前文（最初の見出しの前）は空文字。</summary>
        public string Title { get; }

        /// <summary>見出しの名前。全角の括弧の開き（の前の部分で、括弧の中の補足を除く。節の検索はこの名前で行う。</summary>
        public string Name { get; }

        /// <summary>見出しの行を除く本文（前後の空行は除く、改行は LF）。</summary>
        public string Body { get; }

        /// <summary>見出し付きの全文。前文は本文だけ。</summary>
        public string ToText() => Title.Length == 0 ? Body : "# " + Title + "\n" + Body;
    }

    /// <summary>
    /// <c>Documentation/CustomShaderAiPrompt.md</c> のプロンプトを、目印の間から取り出して節に分けます（プロンプトの単一の正本）。
    /// 目印は 3 組あります: 本体 <c>omni:ai-prompt</c>、Manager が足す節 <c>omni:ai-prompt-manager</c>、実験的な振り分け <c>omni:ai-prompt-experimental</c>。
    /// 各目印の間の <c>````text</c> で囲んだ内側が本文で、最上位の <c># </c> 見出しで節に分けます。
    /// 読み込めない・形が崩れているときは例外ではなく理由を返します（呼び出し側はコピーを無効にして理由を出す）。
    /// </summary>
    public sealed class OmniAiPromptSource
    {
        public const string RelativePath = "Documentation/CustomShaderAiPrompt.md";

        public const string MainRegion = "omni:ai-prompt";
        public const string ManagerRegion = "omni:ai-prompt-manager";
        public const string ExperimentalRegion = "omni:ai-prompt-experimental";

        // 本体の節。
        public const string SectionTarget = "対象";
        public const string SectionRules = "守る規則";
        public const string SectionRouting = "状況別の振り分け";
        public const string SectionForbidden = "してはいけないこと";
        public const string SectionOutput = "出力の形式";

        // Manager が足す節。
        public const string SectionAgentWork = "エージェントとして作業するとき";
        public const string SectionChatAnswer = "チャットで答えるとき";
        public const string SectionResultJson = "結果JSONの形式";
        public const string SectionGraphViewFix = "Shader Graphの視線の直し方";
        public const string SectionGraphDirect = "Shader Graphを直接編集するとき";
        public const string SectionGraphManual = "Shader Graphの手順書";

        // 実験的な振り分け。
        public const string SectionExperimentalRoute = "実験的な振り分けI";

        /// <summary>対象の節の中で、そのまま使う「不変にするもの」の項目の先頭。</summary>
        public const string InvariantsBulletPrefix = "- 不変にするもの";

        private static readonly string[] s_RequiredMain =
            { SectionTarget, SectionRules, SectionRouting, SectionForbidden, SectionOutput };

        private static readonly string[] s_RequiredManager =
            { SectionAgentWork, SectionChatAnswer, SectionResultJson, SectionGraphViewFix, SectionGraphDirect, SectionGraphManual };

        private readonly List<OmniAiPromptSection> m_Main;
        private readonly List<OmniAiPromptSection> m_Manager;
        private readonly List<OmniAiPromptSection> m_Experimental;

        private OmniAiPromptSource(List<OmniAiPromptSection> main, List<OmniAiPromptSection> manager,
            List<OmniAiPromptSection> experimental)
        {
            m_Main = main;
            m_Manager = manager;
            m_Experimental = experimental;
        }

        /// <summary>本体の前文（最初の見出しの前。役割の説明）。</summary>
        public string Preamble => FindIn(m_Main, string.Empty)?.Body ?? string.Empty;

        public IReadOnlyList<OmniAiPromptSection> MainSections => m_Main;
        public IReadOnlyList<OmniAiPromptSection> ManagerSections => m_Manager;
        public IReadOnlyList<OmniAiPromptSection> ExperimentalSections => m_Experimental;

        /// <summary>本体の節。無ければ null。</summary>
        public OmniAiPromptSection Main(string title) => FindIn(m_Main, title);

        /// <summary>Manager が足す節。無ければ null。</summary>
        public OmniAiPromptSection Manager(string title) => FindIn(m_Manager, title);

        /// <summary>実験的な振り分けの節。無ければ null。</summary>
        public OmniAiPromptSection Experimental(string title) => FindIn(m_Experimental, title);

        /// <summary>「対象」の節にある「不変にするもの」の項目（次の項目の前まで）。</summary>
        public string InvariantsBullet()
        {
            OmniAiPromptSection target = Main(SectionTarget);
            return target == null ? null : ExtractBullet(target.Body, InvariantsBulletPrefix);
        }

        // ── 読み込み ────────────────────────────────────────────────

        /// <summary>製品の置き場（開発: Assets/Omni、UPM: Packages/com.alonecraft.omni）から読む。</summary>
        public static bool TryLoad(out OmniAiPromptSource source, out string error)
        {
            source = null;
            string path;
            try
            {
                path = OmniProductPaths.CombineAbsolute(RelativePath);
            }
            catch (Exception exception)
            {
                error = OmniL10n.Tr("Could not locate the AI prompt document: {0}", exception.Message);
                return false;
            }

            return TryLoadFile(path, out source, out error);
        }

        public static bool TryLoadFile(string absolutePath, out OmniAiPromptSource source, out string error)
        {
            source = null;
            if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
            {
                error = OmniL10n.Tr("The AI prompt document was not found: {0}", RelativePath);
                return false;
            }

            string text;
            try
            {
                text = File.ReadAllText(absolutePath, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                error = OmniL10n.Tr("Could not read the AI prompt document: {0}", exception.Message);
                return false;
            }

            return TryParse(text, out source, out error);
        }

        /// <summary>文書の全文から取り出す（テストからも使う）。</summary>
        public static bool TryParse(string markdown, out OmniAiPromptSource source, out string error)
        {
            source = null;
            error = null;
            if (string.IsNullOrEmpty(markdown))
            {
                error = OmniL10n.Tr("The AI prompt document is empty.");
                return false;
            }

            string[] lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            if (!TryExtractRegion(lines, MainRegion, true, out string mainText, out error)) return false;
            if (!TryExtractRegion(lines, ManagerRegion, true, out string managerText, out error)) return false;
            if (!TryExtractRegion(lines, ExperimentalRegion, true, out string experimentalText, out error)) return false;

            List<OmniAiPromptSection> main = Split(mainText);
            List<OmniAiPromptSection> manager = Split(managerText);
            List<OmniAiPromptSection> experimental = Split(experimentalText);

            foreach (string title in s_RequiredMain)
            {
                if (FindIn(main, title) != null) continue;
                error = OmniL10n.Tr("The AI prompt document has no \"{0}\" section.", title);
                return false;
            }

            foreach (string title in s_RequiredManager)
            {
                if (FindIn(manager, title) != null) continue;
                error = OmniL10n.Tr("The AI prompt document has no \"{0}\" section (Omni Manager part).", title);
                return false;
            }

            if (FindIn(experimental, SectionExperimentalRoute) == null)
            {
                error = OmniL10n.Tr("The AI prompt document has no \"{0}\" section (experimental part).", SectionExperimentalRoute);
                return false;
            }

            if (string.IsNullOrWhiteSpace(FindIn(main, string.Empty)?.Body))
            {
                error = OmniL10n.Tr("The AI prompt document has no introduction before the first heading.");
                return false;
            }

            if (!CoversRulesAndRoutes(main, out error)) return false;

            var parsed = new OmniAiPromptSource(main, manager, experimental);
            if (string.IsNullOrEmpty(parsed.InvariantsBullet()))
            {
                error = OmniL10n.Tr("The \"{0}\" section has no item starting with \"{1}\".", SectionTarget, InvariantsBulletPrefix);
                return false;
            }

            source = parsed;
            return true;
        }

        // ── 内部 ────────────────────────────────────────────────────

        private static bool CoversRulesAndRoutes(List<OmniAiPromptSection> main, out string error)
        {
            error = null;
            string rules = FindIn(main, SectionRules).Body;
            for (int number = 1; number <= OmniAiConversionResult.RuleCount; number++)
            {
                if (Regex.IsMatch(rules, "(?m)^" + number + "\\. ")) continue;
                error = OmniL10n.Tr("The rules section is missing rule {0}.", number);
                return false;
            }

            string routing = FindIn(main, SectionRouting).Body;
            foreach (char route in "ABCDEFGH")
            {
                if (Regex.IsMatch(routing, "(?m)^- " + route + "\\. ")) continue;
                error = OmniL10n.Tr("The routing section is missing route {0}.", route);
                return false;
            }

            return true;
        }

        private static OmniAiPromptSection FindIn(List<OmniAiPromptSection> sections, string title)
        {
            foreach (OmniAiPromptSection section in sections)
                if (string.Equals(section.Name, title, StringComparison.Ordinal)) return section;
            return null;
        }

        /// <summary>
        /// 目印の行（行全体が <c>&lt;!-- name begin --&gt;</c> と <c>&lt;!-- name end --&gt;</c>）の間を取り出し、囲みの柵（```` 以上）があれば内側だけにする。
        /// </summary>
        private static bool TryExtractRegion(string[] lines, string name, bool required, out string text, out string error)
        {
            text = null;
            error = null;
            string begin = "<!-- " + name + " begin -->";
            string end = "<!-- " + name + " end -->";
            int beginIndex = -1;
            int endIndex = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (beginIndex < 0 && trimmed == begin) beginIndex = i;
                else if (beginIndex >= 0 && trimmed == end)
                {
                    endIndex = i;
                    break;
                }
            }

            if (beginIndex < 0 || endIndex < 0)
            {
                if (!required)
                {
                    text = string.Empty;
                    return true;
                }

                error = OmniL10n.Tr("The AI prompt document has no region marked \"{0}\".", name);
                return false;
            }

            var inner = new List<string>();
            for (int i = beginIndex + 1; i < endIndex; i++) inner.Add(lines[i]);

            int fenceStart = -1;
            int fenceTicks = 0;
            for (int i = 0; i < inner.Count; i++)
            {
                string trimmed = inner[i].TrimStart();
                int ticks = 0;
                while (ticks < trimmed.Length && trimmed[ticks] == '`') ticks++;
                if (ticks >= 3) { fenceStart = i; fenceTicks = ticks; break; }
            }

            if (fenceStart < 0)
            {
                text = string.Join("\n", inner);
                return true;
            }

            var body = new List<string>();
            for (int i = fenceStart + 1; i < inner.Count; i++)
            {
                string trimmed = inner[i].Trim();
                int ticks = 0;
                while (ticks < trimmed.Length && trimmed[ticks] == '`') ticks++;
                if (ticks >= fenceTicks && ticks == trimmed.Length) break;
                body.Add(inner[i]);
            }

            text = string.Join("\n", body);
            return true;
        }

        private static List<OmniAiPromptSection> Split(string text)
        {
            var sections = new List<OmniAiPromptSection>();
            string title = string.Empty;
            var body = new StringBuilder();
            bool any = false;
            foreach (string line in (text ?? string.Empty).Split('\n'))
            {
                if (line.StartsWith("# ", StringComparison.Ordinal))
                {
                    Flush(sections, title, body, any);
                    title = line.Substring(2).Trim();
                    body.Clear();
                    any = true;
                    continue;
                }

                body.Append(line).Append('\n');
                any = true;
            }

            Flush(sections, title, body, any);
            return sections;
        }

        private static void Flush(List<OmniAiPromptSection> sections, string title, StringBuilder body, bool any)
        {
            string trimmed = body.ToString().Trim('\n', ' ');
            // 前文が空のときは節として数えない。
            if (!any || (title.Length == 0 && trimmed.Length == 0)) return;
            sections.Add(new OmniAiPromptSection(title, trimmed));
        }

        /// <summary>「- 見出し…」で始まる項目を、次の最上位の項目（行頭が「- 」）の前まで取り出す。</summary>
        internal static string ExtractBullet(string sectionBody, string prefix)
        {
            string[] lines = (sectionBody ?? string.Empty).Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(prefix, StringComparison.Ordinal)) { start = i; break; }
            }

            if (start < 0) return null;
            var result = new List<string> { lines[start] };
            for (int i = start + 1; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("- ", StringComparison.Ordinal)) break;
                result.Add(lines[i]);
            }

            return string.Join("\n", result).TrimEnd();
        }
    }
}
