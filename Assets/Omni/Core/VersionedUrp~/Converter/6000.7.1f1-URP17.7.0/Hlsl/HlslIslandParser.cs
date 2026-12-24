using System.Collections.Generic;
using Omni.Editor.Manager.ShaderLab;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// HLSL の「島パーサー」です。struct 宣言・関数定義の境界と引数名・代入文・
    /// メンバアクセス連鎖・関数呼び出しの5種類だけを構造として解析します。
    /// <para>
    /// それ以外（マクロ呼び出し、if/for/while 等の制御構文、複雑な式、型推論、
    /// 演算子優先順位、シンボルテーブル）は<b>一切理解を試みません</b>。理解できない
    /// 範囲は <see cref="OpaqueSpanNode"/> として原文のまま保持します。
    /// </para>
    /// <para>
    /// ── ラウンドトリップ契約 ──────────────────────────────────────
    /// 各コンテナ（<see cref="HlslDocument"/> 自身、<see cref="StructDecl.Members"/>、
    /// <see cref="FunctionDecl.Statements"/>）の子ノードは、出現順に
    /// <c>FullSpan</c> を連結すると、そのコンテナが担当する範囲のソースへ
    /// バイト単位で一致しなければなりません。認識に失敗した範囲は必ず
    /// <see cref="OpaqueSpanNode"/> で埋め、隙間を残しません
    /// （<see cref="TryVerifyRoundTrip"/> が機械的に検証します）。
    /// </para>
    /// <para>
    /// ── 失敗の哲学 ────────────────────────────────────────────────
    /// 個々の <c>TryParseXxx</c> は、認識に失敗したら <b>false を返すだけ</b>で、
    /// カーソル位置の巻き戻しは呼び出し元（<see cref="ParseItemSequence"/>）が
    /// 一括して行います。これにより各認識器は「駄目なら派手に進めて false を返す」
    /// だけを気にすればよく、巻き戻し忘れという頻出バグの余地が構造的に消えます。
    /// </para>
    /// <para>
    /// ── この前提が崩れる条件 ──────────────────────────────────────
    /// 1. 関数本体の中の if/for/while ブロックの<b>内部</b>にある代入文を書き換え対象に
    ///    したくなったとき。現状はネストした <c>{}</c> をブロックごと不透明にします
    ///    （実際の書き換え対象——InitializeInputData の shadowCoord 代入等——は
    ///    いずれも関数直下にあり、制御構文の中に無いため、現時点では不要です）。
    /// 2. <c>#if</c> チェーンの分岐間で中括弧の深さが食い違う病的なソースが実際に
    ///    現れたとき。現状は非対応で <see cref="HlslDocument.Malformed"/> に頼ります
    ///    （<see cref="PreprocRegion.BraceBalanced"/> は将来の拡張点として型だけ用意）。
    /// </para>
    /// </summary>
    internal static class HlslIslandParser
    {
        internal static HlslDocument Parse(string src, int start, int end)
        {
            var doc = new HlslDocument { Source = src, Span = new TextSpan(start, end) };
            List<HlslToken> tokens = HlslLexer.Tokenize(src, start, end);
            var cur = new Cursor(tokens);
            var st = new ParseState { Source = src, Doc = doc };

            ParseItemSequence(st, cur, doc.Items, start, HlslTokenKind.EndOfFile, TryRecognizeTopLevel);

            if (st.OpenRegions.Count > 0)
            {
                doc.Malformed = true;
                doc.Notes.Add(OmniL10n.Tr(
                    "Reached the end without a matching #if ({0} unclosed).", st.OpenRegions.Count));
                foreach (PreprocRegion r in st.OpenRegions) r.Unterminated = true;
            }

            return doc;
        }

        // ── ラウンドトリップ検証（テスト支援） ────────────────────────

        /// <summary>
        /// <paramref name="doc"/> の全コンテナが自分の範囲を隙間なく敷き詰めているかを
        /// 再帰的に検証します。テスト（<c>HlslIslandParserTests</c>）専用の入口です。
        /// </summary>
        internal static bool TryVerifyRoundTrip(HlslDocument doc, out string mismatchDetail)
        {
            if (!VerifyTiling(doc.Span, doc.Items, out mismatchDetail)) return false;

            foreach (HlslNode item in doc.Items)
                if (!VerifyNodeInternals(item, out mismatchDetail)) return false;

            return true;
        }

        private static bool VerifyNodeInternals(HlslNode node, out string detail)
        {
            detail = null;
            if (node is StructDecl sd)
            {
                var inner = new TextSpan(sd.OpenBrace.End, sd.CloseBrace.Start);
                if (!VerifyTiling(inner, sd.Members, out detail)) return false;
                foreach (HlslNode m in sd.Members)
                    if (!VerifyNodeInternals(m, out detail)) return false;
            }
            else if (node is FunctionDecl fd)
            {
                var inner = new TextSpan(fd.OpenBrace.End, fd.CloseBrace.Start);
                if (!VerifyTiling(inner, fd.Statements, out detail)) return false;
                foreach (HlslNode s in fd.Statements)
                    if (!VerifyNodeInternals(s, out detail)) return false;
            }
            return true;
        }

        private static bool VerifyTiling(TextSpan container, List<HlslNode> children, out string detail)
        {
            detail = null;
            int cursor = container.Start;
            foreach (HlslNode child in children)
            {
                if (child.FullSpan.Start != cursor)
                {
                    detail = $"隙間または重なり: 期待オフセット {cursor}, 実際 {child.FullSpan.Start} " +
                             $"（{child.NodeKind}）";
                    return false;
                }
                cursor = child.FullSpan.End;
            }
            if (cursor != container.End)
            {
                detail = $"末尾まで届いていません: 期待オフセット {container.End}, 実際 {cursor}";
                return false;
            }
            return true;
        }

        // ── 呼び出し式の狙い撃ち解析（書き換えルール向け） ──────────────

        /// <summary>
        /// 任意のスパインが「単一の呼び出し式」（<c>callee(arg, arg, ...)</c>）として
        /// 解釈できるかを試みます。一般式文法の一部としてではなく、
        /// <see cref="AssignStmt.RhsSpan"/> のような既知のスパンをピンポイントで
        /// 覗くためだけに使う、狭い用途のヘルパーです。
        /// </summary>
        internal static bool TryParseCallExpr(string src, TextSpan span, out CallExpr call)
        {
            call = null;
            List<HlslToken> tokens = HlslLexer.Tokenize(src, span.Start, span.End);
            var cur = new Cursor(tokens);

            if (!TryParseAccessPath(cur, out AccessPath callee)) return false;
            if (cur.Current.Kind != HlslTokenKind.ParenOpen) return false;
            cur.Advance();

            var args = new List<TextSpan>();
            if (cur.Current.Kind != HlslTokenKind.ParenClose)
            {
                int argStart = cur.Current.Span.Start;
                int depth = 0;
                while (true)
                {
                    HlslToken t = cur.Current;
                    if (t.Kind == HlslTokenKind.EndOfFile) return false;
                    if (t.Kind == HlslTokenKind.ParenClose && depth == 0)
                    {
                        args.Add(new TextSpan(argStart, t.Span.Start));
                        break;
                    }
                    if (t.Kind == HlslTokenKind.Comma && depth == 0)
                    {
                        args.Add(new TextSpan(argStart, t.Span.Start));
                        cur.Advance();
                        argStart = cur.Current.Span.Start;
                        continue;
                    }
                    if (IsOpener(t.Kind)) depth++;
                    else if (IsCloser(t.Kind)) depth--;
                    cur.Advance();
                }
            }

            if (cur.Current.Kind != HlslTokenKind.ParenClose) return false;
            int closeEnd = cur.Current.Span.End;
            cur.Advance();

            // span 全体をちょうど1個の呼び出し式で使い切っていることを要求する
            // （末尾にゴミが残るなら「呼び出し式そのもの」ではない）。
            if (cur.Current.Kind != HlslTokenKind.EndOfFile) return false;

            call = new CallExpr { Callee = callee };
            call.Args.AddRange(args);
            call.FullSpan = new TextSpan(callee.FullSpan.Start, closeEnd);
            return true;
        }

        // ── パーサー内部状態 ────────────────────────────────────────

        private sealed class ParseState
        {
            internal string Source;
            internal HlslDocument Doc;
            internal readonly Stack<PreprocBranch> RegionStack = new Stack<PreprocBranch>();
            internal readonly Stack<PreprocRegion> OpenRegions = new Stack<PreprocRegion>();
            internal PreprocBranch CurrentBranch => RegionStack.Count > 0 ? RegionStack.Peek() : null;
        }

        private sealed class Cursor
        {
            private readonly List<HlslToken> _tokens;
            internal int Position;

            internal Cursor(List<HlslToken> tokens) { _tokens = tokens; Position = 0; }

            internal HlslToken Current => _tokens[Position];
            internal HlslToken Previous => _tokens[Position > 0 ? Position - 1 : 0];

            internal void Advance()
            {
                if (Position < _tokens.Count - 1) Position++;
            }
        }

        private delegate HlslNode TryRecognize(ParseState st, Cursor cur);

        // ── 汎用の「列」パーサー ──────────────────────────────────────
        //
        // トップレベル文書・struct 本体・関数本体は、いずれも
        // 「ディレクティブ／認識できた構造／不透明ラン」の並びとして同じ骨格で
        // 扱えます。認識規則（struct/function か、メンバか、代入文か）だけが違います。
        //
        // ── 隙間埋めは「直前ノードの終端」だけを唯一の真実源にする ──
        // トークン化の段階で空白・改行はどのトークンにも属さず消えます（見た目上の
        // トリビアなので）。したがって、たとえ2つのディレクティブが連続していて
        // 「認識できない範囲」が一度も無くても、両者の間の改行1文字は誰の担当にも
        // ならず消えてしまいます。これを避けるため、新しいノードを1個追加する
        // 直前に必ず「lastEnd から今回の開始位置までに隙間が無いか」を確認し、
        // あれば OpaqueSpanNode で埋めてから追加します。認識に失敗したトークンの
        // 取り扱い（不透明ランとして飲み込む）と完全に同じ経路を通るため、
        // 「認識できた場合だけ特別扱いして隙間を見落とす」という事故が構造的に
        // 起きません。
        private static void ParseItemSequence(ParseState st, Cursor cur, List<HlslNode> outItems,
            int containerStart, HlslTokenKind closerKind, TryRecognize tryRecognize)
        {
            int lastEnd = containerStart;

            void EmitGapIfAny(int upTo)
            {
                if (upTo <= lastEnd) return;
                outItems.Add(new OpaqueSpanNode
                {
                    FullSpan = new TextSpan(lastEnd, upTo),
                    Reason = "unrecognized",
                    Region = st.CurrentBranch,
                });
            }

            while (true)
            {
                HlslToken t = cur.Current;

                if (t.Kind == HlslTokenKind.EndOfFile)
                {
                    EmitGapIfAny(t.Span.Start);
                    if (closerKind != HlslTokenKind.EndOfFile)
                        st.Doc.Malformed = true; // 閉じ括弧を見つけられないまま終端した
                    return;
                }

                if (closerKind != HlslTokenKind.EndOfFile && t.Kind == closerKind)
                {
                    EmitGapIfAny(t.Span.Start);
                    return; // 閉じトークン自体は呼び出し元が消費する
                }

                if (t.Kind == HlslTokenKind.Directive)
                {
                    EmitGapIfAny(t.Span.Start);
                    cur.Advance();
                    HlslNode dirNode = HandleDirective(st, t);
                    outItems.Add(dirNode);
                    lastEnd = dirNode.FullSpan.End;
                    continue;
                }

                int before = cur.Position;
                HlslNode recognized = tryRecognize(st, cur);
                if (recognized != null)
                {
                    EmitGapIfAny(recognized.FullSpan.Start);
                    recognized.Region = st.CurrentBranch;
                    outItems.Add(recognized);
                    lastEnd = recognized.FullSpan.End;
                    continue;
                }
                cur.Position = before;

                // 認識できなかった。1単位だけ飲み込み、次のループでまた認識を試みる。
                // 実際に OpaqueSpanNode を追加するのは、次に何か（ディレクティブ・
                // 認識できた構造・閉じトークン・EOF）が見つかった瞬間の
                // EmitGapIfAny 呼び出しであり、ここでは行わない
                // （連続する不透明トークンを1個のノードへ自然に併合するため）。
                SkipOneOpaqueUnit(cur);
            }
        }

        /// <summary>
        /// 不透明ランへ1単位取り込みます。開き括弧なら対応する閉じ括弧まで丸ごと
        /// （ネストを保ったまま）飲み込み、それ以外は1トークンだけ進めます。
        /// </summary>
        private static void SkipOneOpaqueUnit(Cursor cur)
        {
            HlslToken t = cur.Current;
            switch (t.Kind)
            {
                case HlslTokenKind.ParenOpen:
                    cur.Advance();
                    SkipBalanced(cur, HlslTokenKind.ParenOpen, HlslTokenKind.ParenClose);
                    return;
                case HlslTokenKind.BracketOpen:
                    cur.Advance();
                    SkipBalanced(cur, HlslTokenKind.BracketOpen, HlslTokenKind.BracketClose);
                    return;
                case HlslTokenKind.BraceOpen:
                    cur.Advance();
                    SkipBalanced(cur, HlslTokenKind.BraceOpen, HlslTokenKind.BraceClose);
                    return;
                default:
                    cur.Advance();
                    return;
            }
        }

        /// <summary>
        /// 単一種類の開き/閉じ括弧の対応を取ります。異種の括弧が中に現れても、
        /// 自分が数えているのと同じ種類の対応さえ取れれば正しく止まります
        /// （標準的な括弧マッチングと同じ理屈）。
        /// </summary>
        private static void SkipBalanced(Cursor cur, HlslTokenKind openKind, HlslTokenKind closeKind)
        {
            int depth = 1;
            while (depth > 0)
            {
                HlslToken t = cur.Current;
                if (t.Kind == HlslTokenKind.EndOfFile) return; // 壊れている。呼び出し元が Malformed を検出する。
                if (t.Kind == openKind) depth++;
                else if (t.Kind == closeKind) depth--;
                cur.Advance();
            }
        }

        private static bool IsOpener(HlslTokenKind k) =>
            k == HlslTokenKind.ParenOpen || k == HlslTokenKind.BracketOpen || k == HlslTokenKind.BraceOpen;

        private static bool IsCloser(HlslTokenKind k) =>
            k == HlslTokenKind.ParenClose || k == HlslTokenKind.BracketClose || k == HlslTokenKind.BraceClose;

        // ── #if 領域ツリーの構築 ──────────────────────────────────────

        private static HlslNode HandleDirective(ParseState st, HlslToken tok)
        {
            var node = new DirectiveSyntaxNode
            {
                FullSpan = tok.Span,
                Kind = tok.DirectiveKind,
                ConditionSpan = tok.ConditionSpan,
                Region = st.CurrentBranch,
            };

            switch (tok.DirectiveKind)
            {
                case HlslDirectiveKind.If:
                case HlslDirectiveKind.Ifdef:
                case HlslDirectiveKind.Ifndef:
                {
                    var region = new PreprocRegion { ParentBranch = st.CurrentBranch, FullSpan = tok.Span };
                    if (st.CurrentBranch != null) st.CurrentBranch.Children.Add(region);
                    else st.Doc.TopRegions.Add(region);

                    var branch = new PreprocBranch
                    {
                        Owner = region,
                        Kind = tok.DirectiveKind,
                        ConditionSpan = tok.ConditionSpan,
                        BodySpan = new TextSpan(tok.Span.End, tok.Span.End),
                        Index = 0,
                    };
                    region.Branches.Add(branch);

                    st.OpenRegions.Push(region);
                    st.RegionStack.Push(branch);
                    break;
                }

                case HlslDirectiveKind.Elif:
                case HlslDirectiveKind.Else:
                {
                    if (st.RegionStack.Count == 0 || st.OpenRegions.Count == 0)
                    {
                        st.Doc.Malformed = true;
                        st.Doc.Notes.Add(OmniL10n.Tr("Found #elif/#else with no matching #if."));
                        break;
                    }
                    PreprocBranch closing = st.RegionStack.Pop();
                    closing.BodySpan = new TextSpan(closing.BodySpan.Start, tok.Span.Start);
                    PreprocRegion region = st.OpenRegions.Peek();

                    var branch = new PreprocBranch
                    {
                        Owner = region,
                        Kind = tok.DirectiveKind,
                        ConditionSpan = tok.ConditionSpan,
                        BodySpan = new TextSpan(tok.Span.End, tok.Span.End),
                        Index = region.Branches.Count,
                    };
                    region.Branches.Add(branch);
                    st.RegionStack.Push(branch);
                    break;
                }

                case HlslDirectiveKind.Endif:
                {
                    if (st.RegionStack.Count == 0 || st.OpenRegions.Count == 0)
                    {
                        st.Doc.Malformed = true;
                        st.Doc.Notes.Add(OmniL10n.Tr("Found #endif with no matching #if."));
                        break;
                    }
                    PreprocBranch closing = st.RegionStack.Pop();
                    closing.BodySpan = new TextSpan(closing.BodySpan.Start, tok.Span.Start);
                    PreprocRegion region = st.OpenRegions.Pop();
                    region.FullSpan = new TextSpan(region.FullSpan.Start, tok.Span.End);
                    break;
                }
            }

            return node;
        }

        // ── トップレベル: struct / 関数定義 ─────────────────────────────

        private static HlslNode TryRecognizeTopLevel(ParseState st, Cursor cur)
        {
            int start = cur.Position;

            if (TryParseStruct(st, cur, out StructDecl sd)) return sd;
            cur.Position = start;

            if (TryParseFunction(st, cur, out FunctionDecl fd)) return fd;
            cur.Position = start;

            return null;
        }

        /// <summary><c>struct NAME { ... } ;?</c> を認識します。</summary>
        private static bool TryParseStruct(ParseState st, Cursor cur, out StructDecl decl)
        {
            decl = null;
            HlslToken kw = cur.Current;
            if (kw.Kind != HlslTokenKind.Identifier || !SpanIs(st.Source, kw.Span, "struct")) return false;
            int structStart = kw.Span.Start;
            cur.Advance();

            HlslToken nameTok = cur.Current;
            if (nameTok.Kind != HlslTokenKind.Identifier) return false;
            cur.Advance();

            HlslToken brace = cur.Current;
            if (brace.Kind != HlslTokenKind.BraceOpen) return false;
            cur.Advance();

            decl = new StructDecl { NameSpan = nameTok.Span, OpenBrace = brace.Span };
            ParseItemSequence(st, cur, decl.Members, brace.Span.End, HlslTokenKind.BraceClose,
                TryRecognizeStructMember);

            if (cur.Current.Kind != HlslTokenKind.BraceClose) { decl = null; return false; }
            decl.CloseBrace = cur.Current.Span;
            int endOffset = cur.Current.Span.End;
            cur.Advance();

            // struct 定義の慣習的な末尾 ';' を吸収する。
            if (cur.Current.Kind == HlslTokenKind.Semicolon)
            {
                endOffset = cur.Current.Span.End;
                cur.Advance();
            }

            decl.FullSpan = new TextSpan(structStart, endOffset);
            return true;
        }

        /// <summary><c>RETTYPE NAME ( ... ) { ... }</c> を認識します（本体無しの前方宣言は非対応）。</summary>
        private static bool TryParseFunction(ParseState st, Cursor cur, out FunctionDecl decl)
        {
            decl = null;
            HlslToken retTok = cur.Current;
            if (retTok.Kind != HlslTokenKind.Identifier) return false;
            int funcStart = retTok.Span.Start;
            cur.Advance();

            HlslToken nameTok = cur.Current;
            if (nameTok.Kind != HlslTokenKind.Identifier) return false;
            cur.Advance();

            if (cur.Current.Kind != HlslTokenKind.ParenOpen) return false;
            int paramsStart = cur.Current.Span.End;
            cur.Advance();
            SkipBalanced(cur, HlslTokenKind.ParenOpen, HlslTokenKind.ParenClose);
            if (cur.Previous.Kind != HlslTokenKind.ParenClose) return false;
            int paramsEnd = cur.Previous.Span.Start;
            TextSpan returnSemantic = TextSpan.Empty;
            if (cur.Current.Kind == HlslTokenKind.Colon)
            {
                cur.Advance();
                if (cur.Current.Kind != HlslTokenKind.Identifier) return false;
                returnSemantic = cur.Current.Span;
                cur.Advance();
            }

            if (cur.Current.Kind != HlslTokenKind.BraceOpen) return false;
            TextSpan openBrace = cur.Current.Span;
            cur.Advance();

            decl = new FunctionDecl { ReturnTypeSpan = retTok.Span, NameSpan = nameTok.Span,
                OpenBrace = openBrace, ReturnSemanticSpan = returnSemantic };
            decl.ParameterListUnderstood = TryParseSimpleParameters(st.Source, paramsStart, paramsEnd, decl.Params);
            ParseItemSequence(st, cur, decl.Statements, openBrace.End, HlslTokenKind.BraceClose,
                TryRecognizeStatement);

            if (cur.Current.Kind != HlslTokenKind.BraceClose) { decl = null; return false; }
            decl.CloseBrace = cur.Current.Span;
            int endOffset = cur.Current.Span.End;
            cur.Advance();

            decl.FullSpan = new TextSpan(funcStart, endOffset);
            return true;
        }

        // 不確実な宣言は部分的に公開せず、関数自体は既存どおり保持する。
        private static bool TryParseSimpleParameters(string source, int start, int end, List<ParamDecl> output)
        {
            var tokens = HlslLexer.Tokenize(source, start, end);
            var cursor = new Cursor(tokens);
            var found = new List<ParamDecl>();
            if (cursor.Current.Kind == HlslTokenKind.EndOfFile) return true;
            while (cursor.Current.Kind != HlslTokenKind.EndOfFile)
            {
                int paramStart = cursor.Current.Span.Start;
                while (cursor.Current.Kind == HlslTokenKind.Identifier &&
                    (SpanIs(source, cursor.Current.Span, "in") || SpanIs(source, cursor.Current.Span, "out") ||
                     SpanIs(source, cursor.Current.Span, "inout") || SpanIs(source, cursor.Current.Span, "const")))
                    cursor.Advance();
                if (cursor.Current.Kind != HlslTokenKind.Identifier) return false;
                var type = cursor.Current.Span;
                cursor.Advance();
                if (cursor.Current.Kind != HlslTokenKind.Identifier) return false;
                var name = cursor.Current.Span;
                int paramEnd = cursor.Current.Span.End;
                cursor.Advance();
                if (cursor.Current.Kind == HlslTokenKind.Colon)
                {
                    cursor.Advance();
                    if (cursor.Current.Kind != HlslTokenKind.Identifier) return false;
                    paramEnd = cursor.Current.Span.End;
                    cursor.Advance();
                }
                found.Add(new ParamDecl { TypeSpan = type, NameSpan = name, FullSpan = new TextSpan(paramStart, paramEnd) });
                if (cursor.Current.Kind == HlslTokenKind.EndOfFile) break;
                if (cursor.Current.Kind != HlslTokenKind.Comma) return false;
                cursor.Advance();
                if (cursor.Current.Kind == HlslTokenKind.EndOfFile) return false;
            }
            output.AddRange(found);
            return true;
        }

        // ── struct メンバ ────────────────────────────────────────────

        private static HlslNode TryRecognizeStructMember(ParseState st, Cursor cur) =>
            TryParseStructMember(st, cur, out HlslNode member) ? member : null;

        private static readonly string[] s_Qualifiers =
        {
            "const", "precise", "row_major", "column_major", "static",
            "nointerpolation", "linear", "centroid", "noperspective", "sample",
        };

        /// <summary>
        /// <c>[修飾子...] TYPE NAME [配列]* [: SEMANTIC] ;</c>、または
        /// マクロ呼び出しメンバ <c>TYPE( ... ) ;</c> を認識します。
        /// <c>UNITY_VERTEX_INPUT_INSTANCE_ID</c> のような、括弧もセミコロンも
        /// 持たない裸のマクロメンバは<b>意図的に認識しません</b>——語1つだけでは
        /// 「これがメンバ全体だ」と確信できる根拠が無いため、不透明ランへ委ねます。
        /// </summary>
        private static bool TryParseStructMember(ParseState st, Cursor cur, out HlslNode node)
        {
            string src = st.Source;
            node = null;
            int memberStart = cur.Current.Span.Start;

            while (cur.Current.Kind == HlslTokenKind.Identifier && IsKnownQualifier(src, cur.Current.Span))
                cur.Advance();

            HlslToken typeTok = cur.Current;
            if (typeTok.Kind != HlslTokenKind.Identifier) return false;
            cur.Advance();

            if (cur.Current.Kind == HlslTokenKind.ParenOpen)
            {
                cur.Advance();
                SkipBalanced(cur, HlslTokenKind.ParenOpen, HlslTokenKind.ParenClose);
                int endOffset = cur.Previous.Span.End;
                if (cur.Current.Kind == HlslTokenKind.Semicolon)
                {
                    endOffset = cur.Current.Span.End;
                    cur.Advance();
                }

                node = new StructMember
                {
                    TypeSpan = typeTok.Span,
                    IsMacroMember = true,
                    FullSpan = new TextSpan(memberStart, endOffset),
                };
                return true;
            }

            HlslToken nameTok = cur.Current;
            if (nameTok.Kind != HlslTokenKind.Identifier) return false;
            cur.Advance();

            while (cur.Current.Kind == HlslTokenKind.BracketOpen)
            {
                cur.Advance();
                SkipBalanced(cur, HlslTokenKind.BracketOpen, HlslTokenKind.BracketClose);
            }

            bool hasSemantic = false;
            TextSpan semanticSpan = default;
            if (cur.Current.Kind == HlslTokenKind.Colon)
            {
                cur.Advance();
                if (cur.Current.Kind != HlslTokenKind.Identifier) return false;
                semanticSpan = cur.Current.Span;
                hasSemantic = true;
                cur.Advance();
            }

            if (cur.Current.Kind != HlslTokenKind.Semicolon) return false;
            int memberEnd = cur.Current.Span.End;
            cur.Advance();

            node = new StructMember
            {
                TypeSpan = typeTok.Span,
                NameSpan = nameTok.Span,
                HasSemantic = hasSemantic,
                SemanticSpan = semanticSpan,
                FullSpan = new TextSpan(memberStart, memberEnd),
            };
            return true;
        }

        private static bool IsKnownQualifier(string src, TextSpan span)
        {
            foreach (string q in s_Qualifiers)
                if (SpanIs(src, span, q)) return true;
            return false;
        }

        // ── 関数本体: 代入文 ──────────────────────────────────────────

        private static HlslNode TryRecognizeStatement(ParseState st, Cursor cur) =>
            TryParseAssignStmt(st, cur, out HlslNode stmt) ? stmt : null;

        /// <summary>
        /// <c>path.to.member = 右辺 ;</c> を認識します。左辺がメンバアクセス連鎖に
        /// なっておらず、かつトップレベルの <c>=</c>（<c>==</c> ではない）が続く形だけを
        /// 対象にします。制御構文（if/for/while 等）はこの形に決してマッチしないため、
        /// 自然に不透明ランへ落ちます。
        /// </summary>
        private static bool TryParseAssignStmt(ParseState st, Cursor cur, out HlslNode node)
        {
            node = null;
            int stmtStart = cur.Current.Span.Start;

            if (!TryParseAccessPath(cur, out AccessPath lhs)) return false;
            if (cur.Current.Kind != HlslTokenKind.Equals) return false;
            cur.Advance();

            int rhsStart = cur.Current.Span.Start;
            if (!TryScanUntilTopLevelSemicolon(cur, out int rhsEnd, out int semiEnd)) return false;

            node = new AssignStmt
            {
                Lhs = lhs,
                RhsSpan = new TextSpan(rhsStart, rhsEnd),
                FullSpan = new TextSpan(stmtStart, semiEnd),
            };
            return true;
        }

        private static bool TryParseAccessPath(Cursor cur, out AccessPath path)
        {
            path = null;
            if (cur.Current.Kind != HlslTokenKind.Identifier) return false;
            int start = cur.Current.Span.Start;
            var parts = new List<TextSpan> { cur.Current.Span };
            cur.Advance();

            while (cur.Current.Kind == HlslTokenKind.Dot)
            {
                cur.Advance();
                if (cur.Current.Kind != HlslTokenKind.Identifier) return false;
                parts.Add(cur.Current.Span);
                cur.Advance();
            }

            int end = cur.Previous.Span.End;

            // 添字は経路の意味には含めないが、末尾を追い越さないよう先に読み進める。
            while (cur.Current.Kind == HlslTokenKind.BracketOpen)
            {
                cur.Advance();
                SkipBalanced(cur, HlslTokenKind.BracketOpen, HlslTokenKind.BracketClose);
                end = cur.Previous.Span.End;
            }

            path = new AccessPath { FullSpan = new TextSpan(start, end) };
            path.Parts.AddRange(parts);
            return true;
        }

        /// <summary>
        /// 括弧の対応を保ったまま、トップレベル（深さ0）の <c>;</c> まで読み進めます。
        /// 深さ0で自分が開いていない <c>}</c>（＝呼び出し元コンテナの閉じ括弧）に
        /// 達したら失敗を返します——それは「この代入文には終端が無かった」という
        /// ことなので、丸ごと不透明ランへ委ねるのが安全です。
        /// </summary>
        private static bool TryScanUntilTopLevelSemicolon(Cursor cur, out int spanEndExclusive, out int semicolonEnd)
        {
            int depth = 0;
            while (true)
            {
                HlslToken t = cur.Current;

                if (t.Kind == HlslTokenKind.EndOfFile)
                {
                    spanEndExclusive = t.Span.Start;
                    semicolonEnd = t.Span.Start;
                    return false;
                }
                if (t.Kind == HlslTokenKind.BraceClose && depth == 0)
                {
                    spanEndExclusive = t.Span.Start;
                    semicolonEnd = t.Span.Start;
                    return false;
                }
                if (t.Kind == HlslTokenKind.Semicolon && depth == 0)
                {
                    spanEndExclusive = t.Span.Start;
                    semicolonEnd = t.Span.End;
                    cur.Advance();
                    return true;
                }

                if (IsOpener(t.Kind)) depth++;
                else if (IsCloser(t.Kind)) depth--;
                cur.Advance();
            }
        }

        // ── 小物 ────────────────────────────────────────────────────

        private static bool SpanIs(string src, TextSpan span, string word) =>
            span.Length == word.Length &&
            string.CompareOrdinal(src, span.Start, word, 0, word.Length) == 0;
    }
}
