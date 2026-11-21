using System;
using System.Collections.Generic;
using System.Globalization;

namespace Omni.Editor.Manager.Hlsl
{
    internal readonly struct HlslInclude
    {
        /// <summary>ディレクティブ行の開始オフセット（行頭の空白を含む）。</summary>
        internal readonly int LineStart;
        /// <summary>ディレクティブ行の終端オフセット（改行の直前）。ここが挿入点になります。</summary>
        internal readonly int LineEnd;
        /// <summary>引用符の中身。まだ解決していない生のパスです。</summary>
        internal readonly string RawPath;
        /// <summary><c>#include_with_pragmas</c> かどうか。</summary>
        internal readonly bool WithPragmas;
        /// <summary><c>#if</c> の外（またはヘッダガード直下）にあるかどうか。</summary>
        internal readonly bool Unconditional;

        internal HlslInclude(int lineStart, int lineEnd, string rawPath, bool withPragmas,
                             bool unconditional)
        {
            LineStart = lineStart; LineEnd = lineEnd; RawPath = rawPath;
            WithPragmas = withPragmas; Unconditional = unconditional;
        }
    }

    /// <summary>乗っ取り対象シンボルに対する <c>#define</c> / <c>#undef</c> です。</summary>
    internal readonly struct HookMacroEvent
    {
        internal readonly int Offset;
        internal readonly string Symbol;
        internal readonly bool IsUndef;

        internal HookMacroEvent(int offset, string symbol, bool isUndef)
        {
            Offset = offset; Symbol = symbol; IsUndef = isUndef;
        }
    }

    internal sealed class HlslScanResult
    {
        /// <summary>コメントを除外して採取した#pragma targetの数値部分。条件付き指定も保持します。</summary>
        internal readonly List<(int Start, int End, float Version)> Targets = new();
        internal readonly List<(string Name, bool Unconditional)> VertexEntries = new();
        internal readonly List<HlslInclude> Includes = new List<HlslInclude>();
        /// <summary>乗っ取り対象シンボルが「呼び出しとして」現れたオフセット。</summary>
        internal readonly List<int> HookRefOffsets = new List<int>();
        /// <summary>乗っ取り対象シンボルの再定義・取り消し。競合検出に使います。</summary>
        internal readonly List<HookMacroEvent> HookMacroEvents = new List<HookMacroEvent>();
        /// <summary>ガードマクロを無条件に <c>#define</c> しているか。</summary>
        internal bool DefinesGuardUnconditional;

        internal bool HasHookRef => HookRefOffsets.Count > 0;
    }

    /// <summary>
    /// HLSL テキストを 1 パス走査し、変換に必要な事実だけを採取します。
    /// コメントと文字列リテラルを認識するので、<c>//#include "…"</c> や
    /// 文字列中の識別子を拾いません。
    /// <para>
    /// <b>プリプロセッサは評価しません。</b><c>#pragma multi_compile</c> により 1 つの
    /// プログラムは複数の define 環境へ同時にコンパイルされるため、「この Pass の
    /// define 環境」という単一の物が存在しないからです。代わりに各 <c>#include</c> へ
    /// 「<c>#if</c> の外にあるか」だけを記録し、利用側が向きの違う 2 つの保守的な閉包
    /// （ガード判定は無条件辺のみ／呼び出し判定は全分岐の和）を取ります。
    /// これにより全 variant で同時に安全側へ倒れます。
    /// </para>
    /// </summary>
    internal static class HlslDirectiveScanner
    {
        internal static HlslScanResult Scan(string src, int start, int end, string guardMacro,
                                            IReadOnlyList<string> hookSymbols)
        {
            var result = new HlslScanResult();
            if (src == null) return result;
            if (end > src.Length) end = src.Length;
            if (start < 0) start = 0;

            int depth = 0;
            // ヘッダガード定型 (#ifndef X / #define X) の内側を無条件とみなすための下駄。
            // これが無いと Core.hlsl の #define UNIVERSAL_PIPELINE_CORE_INCLUDED が
            // 「条件付き」と判定され、仕組み全体が機能しません。
            int unconditionalDepth = 0;
            int directiveOrdinal = 0;
            string pendingGuardName = null;

            int i = start;
            while (i < end)
            {
                char c = src[i];

                if (c == '/' && i + 1 < end)
                {
                    if (src[i + 1] == '/') { i = SkipLineComment(src, i, end); continue; }
                    if (src[i + 1] == '*') { i = SkipBlockComment(src, i, end); continue; }
                }

                if (c == '"') { i = SkipString(src, i, end); continue; }

                if (c == '#' && IsAtLineStart(src, i, start))
                {
                    int lineStart = LineStartOf(src, i, start);
                    int lineEnd = DirectiveEnd(src, i, end);
                    ParseDirective(src, i, lineEnd, lineStart, guardMacro, hookSymbols, result,
                                   ref depth, ref unconditionalDepth, ref directiveOrdinal,
                                   ref pendingGuardName);
                    i = lineEnd;
                    continue;
                }

                if (IsIdentStart(c))
                {
                    int idStart = i;
                    while (i < end && IsIdentPart(src[i])) i++;
                    int len = i - idStart;

                    for (int h = 0; h < hookSymbols.Count; h++)
                    {
                        string sym = hookSymbols[h];
                        if (sym.Length == len &&
                            string.CompareOrdinal(src, idStart, sym, 0, len) == 0)
                        {
                            result.HookRefOffsets.Add(idStart);
                            break;
                        }
                    }
                    continue;
                }

                i++;
            }

            return result;
        }

        private static void ParseDirective(string src, int hash, int lineEnd, int lineStart,
                                           string guardMacro, IReadOnlyList<string> hookSymbols,
                                           HlslScanResult result, ref int depth,
                                           ref int unconditionalDepth, ref int directiveOrdinal,
                                           ref string pendingGuardName)
        {
            int p = hash + 1;
            while (p < lineEnd && (src[p] == ' ' || src[p] == '\t')) p++;
            int wordStart = p;
            while (p < lineEnd && IsIdentPart(src[p])) p++;
            string word = src.Substring(wordStart, p - wordStart);

            directiveOrdinal++;
            bool unconditional = depth <= unconditionalDepth;

            switch (word)
            {
                case "pragma":
                {
                    pendingGuardName = null;
                    while (p < lineEnd && char.IsWhiteSpace(src[p])) p++;
                    int nameStart = p;
                    while (p < lineEnd && IsIdentPart(src[p])) p++;
                    string pragma = src.Substring(nameStart, p - nameStart);
                    if (pragma == "vertex")
                    {
                        while (p < lineEnd && char.IsWhiteSpace(src[p])) p++;
                        int entryStart = p;
                        while (p < lineEnd && IsIdentPart(src[p])) p++;
                        if (p > entryStart) result.VertexEntries.Add((src.Substring(entryStart, p - entryStart), unconditional));
                        return;
                    }
                    if (pragma != "target") return;
                    while (p < lineEnd && char.IsWhiteSpace(src[p])) p++;
                    int numberStart = p;
                    while (p < lineEnd && (char.IsDigit(src[p]) || src[p] == '.')) p++;
                    if (float.TryParse(src.Substring(numberStart, p - numberStart),
                        NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float version))
                        result.Targets.Add((numberStart, p, version));
                    return;
                }
                case "ifndef":
                {
                    string name = ReadIdentifier(src, p, lineEnd);
                    depth++;
                    // 最初のディレクティブが #ifndef X なら、続く #define X を見て
                    // ヘッダガードと判定する候補にします。
                    if (directiveOrdinal == 1 && name != null) pendingGuardName = name;
                    return;
                }
                case "if":
                case "ifdef":
                    depth++;
                    pendingGuardName = null;
                    return;

                case "elif":
                case "else":
                    // 分岐が変わった時点で、この階層は「無条件」とはみなせません。
                    if (unconditionalDepth >= depth) unconditionalDepth = depth - 1;
                    pendingGuardName = null;
                    return;

                case "endif":
                    if (depth > 0) depth--;
                    if (unconditionalDepth > depth) unconditionalDepth = depth;
                    return;

                case "define":
                {
                    string name = ReadIdentifier(src, p, lineEnd);
                    if (name == null) return;

                    if (pendingGuardName != null && name == pendingGuardName && depth == 1)
                    {
                        // ヘッダガード定型を確認。以降 depth 1 を無条件として扱います。
                        unconditionalDepth = 1;
                        unconditional = true;
                    }
                    pendingGuardName = null;

                    if (name == guardMacro && unconditional)
                        result.DefinesGuardUnconditional = true;

                    for (int h = 0; h < hookSymbols.Count; h++)
                        if (name == hookSymbols[h])
                            result.HookMacroEvents.Add(new HookMacroEvent(lineStart, name, false));
                    return;
                }

                case "undef":
                {
                    string name = ReadIdentifier(src, p, lineEnd);
                    if (name == null) return;
                    for (int h = 0; h < hookSymbols.Count; h++)
                        if (name == hookSymbols[h])
                            result.HookMacroEvents.Add(new HookMacroEvent(lineStart, name, true));
                    return;
                }

                case "include":
                case "include_with_pragmas":
                {
                    pendingGuardName = null;
                    int q = src.IndexOf('"', p);
                    if (q < 0 || q >= lineEnd) return;
                    int q2 = src.IndexOf('"', q + 1);
                    if (q2 < 0 || q2 >= lineEnd) return;

                    result.Includes.Add(new HlslInclude(
                        lineStart, lineEnd,
                        src.Substring(q + 1, q2 - q - 1),
                        word.Length > "include".Length,
                        unconditional));
                    return;
                }

                default:
                    pendingGuardName = null;
                    return;
            }
        }

        private static string ReadIdentifier(string src, int from, int to)
        {
            int p = from;
            while (p < to && (src[p] == ' ' || src[p] == '\t')) p++;
            int s = p;
            while (p < to && IsIdentPart(src[p])) p++;
            return p > s ? src.Substring(s, p - s) : null;
        }

        // ── 低レベル ────────────────────────────────────────────────
        //
        // 以下は HlslLexer.cs（HLSL島パーサーの字句解析器）からも再利用します。
        // コメント／文字列／行継続の扱いは、このスキャナが最初に確立した規則と
        // 常に一致していなければならない（さもないと同じソースに対して
        // ディレクティブ判定とトークン化が食い違う）ため、複製せずここへ集約します。

        /// <summary><c>#</c> の手前が空白のみ（＝行頭のディレクティブ）かどうか。</summary>
        internal static bool IsAtLineStart(string src, int i, int lowerBound)
        {
            for (int k = i - 1; k >= lowerBound; k--)
            {
                char c = src[k];
                if (c == '\n') return true;
                if (c != ' ' && c != '\t' && c != '\r') return false;
            }
            return true;
        }

        private static int LineStartOf(string src, int i, int lowerBound)
        {
            int k = i;
            while (k > lowerBound && src[k - 1] != '\n') k--;
            return k;
        }

        /// <summary>
        /// ディレクティブの終端（改行の直前）を返します。
        /// 行末のバックスラッシュによる継続行を辿ります（複数行 <c>#define</c> 対策）。
        /// </summary>
        internal static int DirectiveEnd(string src, int i, int end)
        {
            int k = i;
            while (k < end)
            {
                if (src[k] == '\n')
                {
                    int back = k - 1;
                    while (back >= i && (src[back] == '\r' || src[back] == ' ' || src[back] == '\t')) back--;
                    if (back >= i && src[back] == '\\') { k++; continue; }

                    int e = k;
                    if (e > i && src[e - 1] == '\r') e--;
                    return e;
                }
                k++;
            }
            return end;
        }

        internal static int SkipLineComment(string src, int i, int end)
        {
            i += 2;
            while (i < end && src[i] != '\n') i++;
            return i;
        }

        internal static int SkipBlockComment(string src, int i, int end)
        {
            i += 2;
            while (i + 1 < end && !(src[i] == '*' && src[i + 1] == '/')) i++;
            return i + 1 < end ? i + 2 : end;
        }

        internal static int SkipString(string src, int i, int end)
        {
            i++;
            while (i < end && src[i] != '"' && src[i] != '\n')
            {
                if (src[i] == '\\' && i + 1 < end) i++;
                i++;
            }
            return i < end && src[i] == '"' ? i + 1 : i;
        }

        internal static bool IsIdentStart(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';

        internal static bool IsIdentPart(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
    }
}
