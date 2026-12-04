using System;
using System.Collections.Generic;
using Omni.Localization;

namespace Omni.Editor.Manager.ShaderLab
{
    /// <summary>
    /// ShaderLab の字句解析器です。
    /// <para>
    /// 設計の要は <b>HLSLPROGRAM…ENDHLSL を 1 個の不可分トークンとして切り出す</b>ことです。
    /// こうすると HLSL 内部の <c>{</c> <c>}</c> が ShaderLab の波括弧対応器に一切届きません。
    /// 旧実装が <c>FindMatchingBrace</c> で数え間違える余地は、この 1 点で消えます。
    /// </para>
    /// <para>
    /// コメント（<c>//</c> と <c>/* */</c>）と文字列リテラルも字句段階で処理するため、
    /// <c>_Foo("A { label", Float) = 0</c> のような括弧を含む文字列も、
    /// コメントアウトされた <c>// Pass</c> も、構文解析には現れません。
    /// </para>
    /// </summary>
    internal static class ShaderLabLexer
    {
        private const string HlslProgram = "HLSLPROGRAM";
        private const string CgProgram = "CGPROGRAM";
        private const string HlslInclude = "HLSLINCLUDE";
        private const string CgInclude = "CGINCLUDE";
        private const string EndHlsl = "ENDHLSL";
        private const string EndCg = "ENDCG";

        internal static List<ShaderLabToken> Tokenize(string src, List<string> notes = null)
        {
            var tokens = new List<ShaderLabToken>(Math.Max(64, src.Length / 8));
            int i = 0;

            while (i < src.Length)
            {
                char c = src[i];

                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') { i++; continue; }

                if (c == '/' && i + 1 < src.Length)
                {
                    if (src[i + 1] == '/') { i = SkipLineComment(src, i); continue; }
                    // C 形式コメントは入れ子にならない（C の規則どおり）
                    if (src[i + 1] == '*') { i = SkipBlockComment(src, i); continue; }
                }

                if (c == '"')
                {
                    int start = i;
                    i = SkipString(src, i);
                    tokens.Add(new ShaderLabToken(ShaderLabTokenKind.String, new TextSpan(start, i)));
                    continue;
                }

                if (IsWordStart(c))
                {
                    int start = i;
                    // 開始文字は必ず 1 文字消費します。'-' や '+' は語の開始にはなり得ても
                    // 語の続きにはならないため、ここで進めないと同じ位置を回り続けます。
                    i++;
                    while (i < src.Length && IsWordPart(src[i])) i++;
                    var span = new TextSpan(start, i);

                    ProgramKind kind;
                    if (TryProgramOpener(src, span, out kind))
                    {
                        int bodyStart = i;
                        int bodyEnd, blockEnd;
                        ScanProgramBody(src, bodyStart, out bodyEnd, out blockEnd, notes);
                        tokens.Add(new ShaderLabToken(
                            ShaderLabTokenKind.Program,
                            new TextSpan(start, blockEnd),
                            kind,
                            new TextSpan(bodyStart, bodyEnd)));
                        i = blockEnd;
                        continue;
                    }

                    tokens.Add(new ShaderLabToken(ShaderLabTokenKind.Word, span));
                    continue;
                }

                ShaderLabTokenKind punct;
                switch (c)
                {
                    case '{': punct = ShaderLabTokenKind.BraceOpen; break;
                    case '}': punct = ShaderLabTokenKind.BraceClose; break;
                    case '[': punct = ShaderLabTokenKind.BracketOpen; break;
                    case ']': punct = ShaderLabTokenKind.BracketClose; break;
                    case '(': punct = ShaderLabTokenKind.ParenOpen; break;
                    case ')': punct = ShaderLabTokenKind.ParenClose; break;
                    case ',': punct = ShaderLabTokenKind.Comma; break;
                    case '=': punct = ShaderLabTokenKind.Equals; break;
                    default: punct = ShaderLabTokenKind.Other; break;
                }
                tokens.Add(new ShaderLabToken(punct, new TextSpan(i, i + 1)));
                i++;
            }

            tokens.Add(new ShaderLabToken(ShaderLabTokenKind.EndOfFile,
                new TextSpan(src.Length, src.Length)));
            return tokens;
        }

        // ── プログラムブロック ──────────────────────────────────────

        private static bool TryProgramOpener(string src, TextSpan span, out ProgramKind kind)
        {
            if (SpanEquals(src, span, HlslProgram)) { kind = ProgramKind.HlslProgram; return true; }
            if (SpanEquals(src, span, CgProgram)) { kind = ProgramKind.CgProgram; return true; }
            if (SpanEquals(src, span, HlslInclude)) { kind = ProgramKind.HlslInclude; return true; }
            if (SpanEquals(src, span, CgInclude)) { kind = ProgramKind.CgInclude; return true; }
            kind = ProgramKind.HlslProgram;
            return false;
        }

        /// <summary>
        /// 終了子（ENDHLSL / ENDCG）を探します。
        /// <para>
        /// 開始子と終了子の族が食い違っていても受け入れます（Unity 自身が寛容なため）。
        /// 終了子の探索は<b>コメントと文字列を認識して</b>行うので、
        /// <c>// ENDHLSL</c> のような記述で早期終了しません。
        /// これは旧実装の <c>(.*?)(ENDHLSL|ENDCG)</c> が持っていた誤スライスの余地を潰すためです。
        /// </para>
        /// </summary>
        private static void ScanProgramBody(string src, int from, out int bodyEnd, out int blockEnd,
                                            List<string> notes)
        {
            int i = from;
            while (i < src.Length)
            {
                char c = src[i];

                if (c == '/' && i + 1 < src.Length)
                {
                    if (src[i + 1] == '/')
                    {
                        int cs = i;
                        i = SkipLineComment(src, i);
                        NoteCommentedTerminator(src, cs, i, notes);
                        continue;
                    }
                    if (src[i + 1] == '*')
                    {
                        int cs = i;
                        i = SkipBlockComment(src, i);
                        NoteCommentedTerminator(src, cs, i, notes);
                        continue;
                    }
                }

                if (c == '"') { i = SkipString(src, i); continue; }

                if ((c == 'E' || c == 'e') && IsBoundary(src, i))
                {
                    if (MatchesAt(src, i, EndHlsl) && IsWordEnd(src, i + EndHlsl.Length))
                    {
                        bodyEnd = i; blockEnd = i + EndHlsl.Length; return;
                    }
                    if (MatchesAt(src, i, EndCg) && IsWordEnd(src, i + EndCg.Length))
                    {
                        bodyEnd = i; blockEnd = i + EndCg.Length; return;
                    }
                }

                i++;
            }

            // 終了子が無い（壊れたシェーダー）。ファイル末尾までを本体とみなします。
            notes?.Add(OmniL10n.Tr("Could not find the program block's terminator (ENDHLSL / ENDCG)."));
            bodyEnd = src.Length; blockEnd = src.Length;
        }

        private static void NoteCommentedTerminator(string src, int start, int end, List<string> notes)
        {
            if (notes == null) return;
            for (int k = start; k + EndCg.Length <= end; k++)
            {
                if (MatchesAt(src, k, EndHlsl) || MatchesAt(src, k, EndCg))
                {
                    notes.Add(OmniL10n.Tr(
                        "Found ENDHLSL / ENDCG inside a comment. The lexer ignored it as a comment."));
                    return;
                }
            }
        }

        // ── 低レベル ────────────────────────────────────────────────

        private static int SkipLineComment(string src, int i)
        {
            i += 2;
            while (i < src.Length && src[i] != '\n') i++;
            return i;
        }

        private static int SkipBlockComment(string src, int i)
        {
            i += 2;
            while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/')) i++;
            return i + 1 < src.Length ? i + 2 : src.Length;
        }

        /// <summary>
        /// ShaderLab の文字列にはエスケープシーケンスがありません（<c>\"</c> は書けない）。
        /// バックスラッシュを特別扱いしないのは Unity の挙動に合わせるためです。
        /// 改行で打ち切るのは、閉じ忘れがファイル全体を飲み込むのを避けるためです。
        /// </summary>
        private static int SkipString(string src, int i)
        {
            i++;
            while (i < src.Length && src[i] != '"' && src[i] != '\n') i++;
            return i < src.Length && src[i] == '"' ? i + 1 : i;
        }

        private static bool IsWordStart(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_' ||
            (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '+';

        private static bool IsWordPart(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
            c == '_' || c == '.';

        private static bool IsBoundary(string src, int i) =>
            i == 0 || !IsWordPart(src[i - 1]);

        private static bool IsWordEnd(string src, int i) =>
            i >= src.Length || !IsWordPart(src[i]);

        private static bool MatchesAt(string src, int i, string word) =>
            i + word.Length <= src.Length &&
            string.Compare(src, i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;

        private static bool SpanEquals(string src, TextSpan span, string word) =>
            span.Length == word.Length &&
            string.Compare(src, span.Start, word, 0, word.Length,
                           StringComparison.OrdinalIgnoreCase) == 0;
    }
}
