using System;
using System.Collections.Generic;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// HLSL 島パーサーの字句解析器です。
    /// <para>
    /// トリビア（空白・コメント）はトークンとして出しません。ShaderLabLexer と同じく、
    /// ラウンドトリップは字句解析ではなく<b>構文木側の隙間埋め</b>（親ノードの
    /// <c>FullSpan</c> を子＋<see cref="OpaqueSpanNode"/> で完全に敷き詰める）で保証します。
    /// </para>
    /// <para>
    /// コメント・文字列・行継続の判定は <see cref="HlslDirectiveScanner"/> の低レベル
    /// ヘルパーをそのまま呼びます（複製すると2つの判定が食い違う余地が生まれるため）。
    /// </para>
    /// </summary>
    internal static class HlslLexer
    {
        internal static List<HlslToken> Tokenize(string src, int start, int end)
        {
            var tokens = new List<HlslToken>(Math.Max(64, (end - start) / 6));
            int i = start;

            while (i < end)
            {
                char c = src[i];

                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') { i++; continue; }

                if (c == '/' && i + 1 < end)
                {
                    if (src[i + 1] == '/') { i = HlslDirectiveScanner.SkipLineComment(src, i, end); continue; }
                    if (src[i + 1] == '*') { i = HlslDirectiveScanner.SkipBlockComment(src, i, end); continue; }
                }

                if (c == '#' && HlslDirectiveScanner.IsAtLineStart(src, i, start))
                {
                    int lineStart = i;
                    int lineEnd = HlslDirectiveScanner.DirectiveEnd(src, i, end);
                    HlslDirectiveKind kind;
                    TextSpan conditionSpan;
                    ClassifyDirective(src, i, lineEnd, out kind, out conditionSpan);
                    tokens.Add(new HlslToken(HlslTokenKind.Directive, new TextSpan(lineStart, lineEnd),
                        kind, conditionSpan));
                    i = lineEnd;
                    continue;
                }

                if (c == '"')
                {
                    int s = i;
                    i = HlslDirectiveScanner.SkipString(src, i, end);
                    tokens.Add(new HlslToken(HlslTokenKind.String, new TextSpan(s, i)));
                    continue;
                }

                if (IsDigit(c) || (c == '.' && i + 1 < end && IsDigit(src[i + 1])))
                {
                    int s = i;
                    i = ScanNumber(src, i, end);
                    tokens.Add(new HlslToken(HlslTokenKind.Number, new TextSpan(s, i)));
                    continue;
                }

                if (HlslDirectiveScanner.IsIdentStart(c))
                {
                    int s = i;
                    i++;
                    while (i < end && HlslDirectiveScanner.IsIdentPart(src[i])) i++;
                    tokens.Add(new HlslToken(HlslTokenKind.Identifier, new TextSpan(s, i)));
                    continue;
                }

                // ── 記号 ──
                switch (c)
                {
                    case '{': tokens.Add(Simple(HlslTokenKind.BraceOpen, i)); i++; continue;
                    case '}': tokens.Add(Simple(HlslTokenKind.BraceClose, i)); i++; continue;
                    case '(': tokens.Add(Simple(HlslTokenKind.ParenOpen, i)); i++; continue;
                    case ')': tokens.Add(Simple(HlslTokenKind.ParenClose, i)); i++; continue;
                    case '[': tokens.Add(Simple(HlslTokenKind.BracketOpen, i)); i++; continue;
                    case ']': tokens.Add(Simple(HlslTokenKind.BracketClose, i)); i++; continue;
                    case ';': tokens.Add(Simple(HlslTokenKind.Semicolon, i)); i++; continue;
                    case ',': tokens.Add(Simple(HlslTokenKind.Comma, i)); i++; continue;
                    case ':': tokens.Add(Simple(HlslTokenKind.Colon, i)); i++; continue;
                    case '.': tokens.Add(Simple(HlslTokenKind.Dot, i)); i++; continue;
                }

                // '=' は '==' でなければ代入。代入文検出（Equals トークン）の唯一の入口にするため、
                // 複合演算子（==, !=, <=, >=, +=, -=, &&, ++ 等）は先読みで 1 個の Punct へまとめる。
                if (c == '=')
                {
                    if (i + 1 < end && src[i + 1] == '=')
                    {
                        tokens.Add(new HlslToken(HlslTokenKind.Punct, new TextSpan(i, i + 2)));
                        i += 2;
                        continue;
                    }
                    tokens.Add(Simple(HlslTokenKind.Equals, i));
                    i++;
                    continue;
                }

                if ("!<>+-*/%&|^".IndexOf(c) >= 0)
                {
                    if (i + 1 < end && src[i + 1] == '=')
                    {
                        tokens.Add(new HlslToken(HlslTokenKind.Punct, new TextSpan(i, i + 2)));
                        i += 2;
                        continue;
                    }
                    if (i + 1 < end && src[i + 1] == c &&
                        (c == '&' || c == '|' || c == '<' || c == '>' || c == '+' || c == '-'))
                    {
                        tokens.Add(new HlslToken(HlslTokenKind.Punct, new TextSpan(i, i + 2)));
                        i += 2;
                        continue;
                    }
                    tokens.Add(new HlslToken(HlslTokenKind.Punct, new TextSpan(i, i + 1)));
                    i++;
                    continue;
                }

                // 未分類の記号（?, ~, 全角文字の残骸等）もバイト単位で必ず消費する。
                tokens.Add(new HlslToken(HlslTokenKind.Punct, new TextSpan(i, i + 1)));
                i++;
            }

            tokens.Add(new HlslToken(HlslTokenKind.EndOfFile, new TextSpan(end, end)));
            return tokens;
        }

        private static HlslToken Simple(HlslTokenKind kind, int i) =>
            new HlslToken(kind, new TextSpan(i, i + 1));

        // ── ディレクティブの分類 ────────────────────────────────────
        //
        // 条件式・マクロ名は一切評価しません。生テキストのスパンを切り出すだけです。

        private static void ClassifyDirective(string src, int hash, int lineEnd,
            out HlslDirectiveKind kind, out TextSpan conditionSpan)
        {
            int p = hash + 1;
            while (p < lineEnd && (src[p] == ' ' || src[p] == '\t')) p++;
            int wordStart = p;
            while (p < lineEnd && HlslDirectiveScanner.IsIdentPart(src[p])) p++;
            string word = src.Substring(wordStart, p - wordStart);

            int restStart = p;
            while (restStart < lineEnd && (src[restStart] == ' ' || src[restStart] == '\t')) restStart++;
            conditionSpan = new TextSpan(restStart, lineEnd);

            switch (word)
            {
                case "if": kind = HlslDirectiveKind.If; return;
                case "ifdef": kind = HlslDirectiveKind.Ifdef; return;
                case "ifndef": kind = HlslDirectiveKind.Ifndef; return;
                case "elif": kind = HlslDirectiveKind.Elif; return;
                case "else": kind = HlslDirectiveKind.Else; return;
                case "endif": kind = HlslDirectiveKind.Endif; return;
                case "define": kind = HlslDirectiveKind.Define; return;
                case "undef": kind = HlslDirectiveKind.Undef; return;
                case "include":
                case "include_with_pragmas": kind = HlslDirectiveKind.Include; return;
                case "pragma": kind = HlslDirectiveKind.Pragma; return;
                default: kind = HlslDirectiveKind.Other; return;
            }
        }

        // ── 数値リテラル ────────────────────────────────────────────
        //
        // 型情報としては使わないので、寛容に「数値らしきものを全部消費できればよい」
        // 実装です。16進数・指数・接尾辞（f/F/h/H/u/U/l/L）を許容します。

        private static int ScanNumber(string src, int i, int end)
        {
            if (src[i] == '0' && i + 1 < end && (src[i + 1] == 'x' || src[i + 1] == 'X'))
            {
                i += 2;
                while (i < end && IsHexDigit(src[i])) i++;
                return SkipNumberSuffix(src, i, end);
            }

            while (i < end && IsDigit(src[i])) i++;

            if (i < end && src[i] == '.')
            {
                i++;
                while (i < end && IsDigit(src[i])) i++;
            }

            if (i < end && (src[i] == 'e' || src[i] == 'E'))
            {
                int save = i;
                int j = i + 1;
                if (j < end && (src[j] == '+' || src[j] == '-')) j++;
                if (j < end && IsDigit(src[j]))
                {
                    j++;
                    while (j < end && IsDigit(src[j])) j++;
                    i = j;
                }
                else
                {
                    i = save; // 'e' が指数でない（識別子の一部等）ならここでは進めない
                }
            }

            return SkipNumberSuffix(src, i, end);
        }

        private static int SkipNumberSuffix(string src, int i, int end)
        {
            while (i < end && "fFhHuUlL".IndexOf(src[i]) >= 0) i++;
            return i;
        }

        private static bool IsDigit(char c) => c >= '0' && c <= '9';

        private static bool IsHexDigit(char c) =>
            IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    }
}
