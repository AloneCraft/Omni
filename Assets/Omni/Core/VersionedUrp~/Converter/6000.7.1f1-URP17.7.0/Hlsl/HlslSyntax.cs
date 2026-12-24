using System.Collections.Generic;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>HLSL 島パーサーのトークン種別です。</summary>
    /// <remarks>
    /// 型・キーワードは持ちません。<c>float4</c> も <c>if</c> も等しく <see cref="Identifier"/> です。
    /// 「これが構造体宣言か」「これが代入文か」は <see cref="HlslIslandParser"/> が
    /// トークン列の並びだけから判定します（ShaderLabParser が予約語なしで
    /// 中括弧の有無だけから Pass を判定するのと同じ設計）。
    /// </remarks>
    internal enum HlslTokenKind
    {
        Identifier,
        Number,
        String,
        BraceOpen,
        BraceClose,
        ParenOpen,
        ParenClose,
        BracketOpen,
        BracketClose,
        Semicolon,
        Comma,
        Colon,
        Dot,
        Equals,
        /// <summary><c>#…</c> の1行全体（行継続を含む）を表す不可分トークンです。</summary>
        Directive,
        /// <summary>上記以外の演算子・記号（2文字演算子はまとめて1トークン）。中身は解釈しません。</summary>
        Punct,
        EndOfFile,
    }

    /// <summary><see cref="HlslTokenKind.Directive"/> の分類です。</summary>
    internal enum HlslDirectiveKind
    {
        If,
        Ifdef,
        Ifndef,
        Elif,
        Else,
        Endif,
        Define,
        Undef,
        Include,
        Pragma,
        Other,
    }

    internal readonly struct HlslToken
    {
        internal readonly HlslTokenKind Kind;
        internal readonly TextSpan Span;

        /// <summary><see cref="HlslTokenKind.Directive"/> のときのみ意味を持ちます。</summary>
        internal readonly HlslDirectiveKind DirectiveKind;
        /// <summary>
        /// ディレクティブキーワードに続く残り（条件式・マクロ名等）の生スパンです。
        /// <b>一切解釈・評価しません</b>——<c>HlslDirectiveScanner</c> と同じ理由で、
        /// <c>#pragma multi_compile</c> がある限り単一の define 環境は存在しないためです。
        /// </summary>
        internal readonly TextSpan ConditionSpan;

        internal HlslToken(HlslTokenKind kind, TextSpan span,
            HlslDirectiveKind directiveKind = HlslDirectiveKind.Other,
            TextSpan conditionSpan = default)
        {
            Kind = kind; Span = span; DirectiveKind = directiveKind; ConditionSpan = conditionSpan;
        }
    }

    // ── #if 領域ツリー ────────────────────────────────────────────────
    //
    // 構文木とは別の並行ツリーです。条件式は複製こそすれ、決して評価しません
    // （HlslDirectiveScanner と同じ設計判断）。ルールが仮定してよいのは
    // 「この文はどの分岐の中にあるか」「各分岐の条件式の生テキスト」
    // 「同一チェーン内の分岐は排他」の3点だけです。

    /// <summary>1つの <c>#if</c>～<c>#endif</c> チェーンです。</summary>
    internal sealed class PreprocRegion
    {
        /// <summary>この領域が字句的に属する外側の分岐（トップレベルなら null）。</summary>
        internal PreprocBranch ParentBranch;
        internal readonly List<PreprocBranch> Branches = new List<PreprocBranch>();
        /// <summary><c>#if</c> 行の先頭から <c>#endif</c> 行の末尾まで。</summary>
        internal TextSpan FullSpan;
        /// <summary>
        /// 各分岐の中括弧の深さが揃っているか。将来の拡張点として型だけ用意した予約フィールドで、
        /// 現状は初期値 true のまま運用され、これを読んで分岐する書き換えルールはありません。
        /// 中括弧の深さが食い違う病的なソースは、現状 <see cref="HlslDocument.Malformed"/> による
        /// 領域全体の不透明化に頼ります（<see cref="HlslIslandParser"/> のクラス doc 参照）。
        /// </summary>
        internal bool BraceBalanced = true;
        /// <summary><c>#endif</c> が見つからずファイル末尾まで読んだ（壊れたソース）。</summary>
        internal bool Unterminated;
    }

    /// <summary><c>#if</c> / <c>#ifdef</c> / <c>#ifndef</c> / <c>#elif</c> / <c>#else</c> の1分岐です。</summary>
    internal sealed class PreprocBranch
    {
        internal PreprocRegion Owner;
        internal HlslDirectiveKind Kind;
        /// <summary>この分岐条件の生テキスト（<c>#ifdef</c>/<c>#ifndef</c> はマクロ名のみ）。</summary>
        internal TextSpan ConditionSpan;
        /// <summary>この分岐の本文（次の分岐または <c>#endif</c> の直前まで）。</summary>
        internal TextSpan BodySpan;
        /// <summary>チェーン内での位置（0始まり）。</summary>
        internal int Index;
        /// <summary>この分岐の本文中に現れる、さらにネストした <c>#if</c> 領域。</summary>
        internal readonly List<PreprocRegion> Children = new List<PreprocRegion>();
    }

    // ── 構文木（島パーサー） ────────────────────────────────────────────

    internal enum HlslNodeKind
    {
        Struct,
        StructMember,
        Function,
        Assignment,
        Directive,
        Opaque,
    }

    /// <summary>
    /// 全ノードの共通基底です。<see cref="FullSpan"/> は子（またはフィラーの
    /// <see cref="OpaqueSpanNode"/>）で完全に敷き詰められている必要があります
    /// ——これがラウンドトリップ契約の実体です。
    /// </summary>
    internal abstract class HlslNode
    {
        internal abstract HlslNodeKind NodeKind { get; }
        internal TextSpan FullSpan;
        /// <summary>このノードが属する最内の #if 分岐。無条件なら null。</summary>
        internal PreprocBranch Region;
    }

    /// <summary>
    /// 島パーサーが構造として理解できなかった範囲です。マクロ呼び出し・制御構文
    /// （if/for/while 等）・複雑な式は、理解を試みずすべてここへ落とします。
    /// </summary>
    internal sealed class OpaqueSpanNode : HlslNode
    {
        internal override HlslNodeKind NodeKind => HlslNodeKind.Opaque;
        internal string Reason;
    }

    /// <summary>プリプロセッサディレクティブ行そのものを表す構文木側のノードです。</summary>
    internal sealed class DirectiveSyntaxNode : HlslNode
    {
        internal override HlslNodeKind NodeKind => HlslNodeKind.Directive;
        internal HlslDirectiveKind Kind;
        internal TextSpan ConditionSpan;
    }

    internal sealed class StructDecl : HlslNode
    {
        internal override HlslNodeKind NodeKind => HlslNodeKind.Struct;
        internal TextSpan NameSpan;
        internal TextSpan OpenBrace;
        internal TextSpan CloseBrace;
        /// <summary><see cref="StructMember"/> / <see cref="DirectiveSyntaxNode"/> / <see cref="OpaqueSpanNode"/> のみ。</summary>
        internal readonly List<HlslNode> Members = new List<HlslNode>();
    }

    internal sealed class StructMember : HlslNode
    {
        internal override HlslNodeKind NodeKind => HlslNodeKind.StructMember;
        internal TextSpan TypeSpan;
        internal TextSpan NameSpan;
        internal bool HasSemantic;
        internal TextSpan SemanticSpan;
        /// <summary>
        /// <c>DECLARE_LIGHTMAP_OR_SH(a,b,8);</c> のような、型名に見える語の直後が
        /// <c>(</c> になっているマクロ呼び出しメンバです。<see cref="NameSpan"/> は無意味
        /// （<see cref="TypeSpan"/> がマクロ名を指すだけ）なので、書き換えルールは
        /// このフラグが立ったメンバの意味を仮定してはいけません。
        /// </summary>
        internal bool IsMacroMember;
    }

    internal sealed class ParamDecl
    {
        internal TextSpan TypeSpan;
        internal TextSpan NameSpan;
        internal TextSpan FullSpan;
    }

    internal sealed class FunctionDecl : HlslNode
    {
        internal override HlslNodeKind NodeKind => HlslNodeKind.Function;
        internal TextSpan ReturnTypeSpan;
        internal TextSpan NameSpan;
        internal readonly List<ParamDecl> Params = new List<ParamDecl>();
        internal bool ParameterListUnderstood;
        internal TextSpan ReturnSemanticSpan;
        internal TextSpan OpenBrace;
        internal TextSpan CloseBrace;
        /// <summary><see cref="AssignStmt"/> / <see cref="DirectiveSyntaxNode"/> / <see cref="OpaqueSpanNode"/> のみ。</summary>
        internal readonly List<HlslNode> Statements = new List<HlslNode>();
    }

    /// <summary><c>a.b.c</c> のようなメンバアクセス連鎖です。型解決はしません。</summary>
    internal sealed class AccessPath
    {
        internal readonly List<TextSpan> Parts = new List<TextSpan>();
        internal TextSpan FullSpan;
    }

    internal sealed class AssignStmt : HlslNode
    {
        internal override HlslNodeKind NodeKind => HlslNodeKind.Assignment;
        internal AccessPath Lhs;
        /// <summary>
        /// 右辺の生スパン（<c>=</c> の次から <c>;</c> の手前まで）。未解析です。
        /// 関数呼び出しとして解釈したい場合は <see cref="HlslIslandParser.TryParseCallExpr"/> を使います。
        /// </summary>
        internal TextSpan RhsSpan;
    }

    /// <summary>
    /// 呼び出し式です。一般式文法の一部としてではなく、<see cref="AssignStmt.RhsSpan"/> 等の
    /// 既知のスパンを「これは1個の呼び出しか？」と狙い撃ちで解釈するためだけに使います。
    /// </summary>
    internal sealed class CallExpr
    {
        internal AccessPath Callee;
        /// <summary>トップレベルのカンマで分割した引数の生スパン（括弧・角括弧の中は分割しません）。</summary>
        internal readonly List<TextSpan> Args = new List<TextSpan>();
        internal TextSpan FullSpan;
    }

    /// <summary>
    /// 島パーサーの解析結果です。<see cref="Items"/> の各要素の <c>FullSpan</c> を
    /// 出現順に連結すると、渡した範囲のソースへバイト単位で一致します
    /// （<see cref="HlslIslandParserTests"/> のラウンドトリップ契約）。
    /// </summary>
    internal sealed class HlslDocument
    {
        internal string Source;
        internal TextSpan Span;
        internal readonly List<HlslNode> Items = new List<HlslNode>();
        /// <summary>トップレベル（どの関数・構造体の中でもない）に開いた #if 領域。</summary>
        internal readonly List<PreprocRegion> TopRegions = new List<PreprocRegion>();
        internal readonly List<string> Notes = new List<string>();
        /// <summary>
        /// <c>#if</c> チェーンの中括弧深さ不整合や、コンテナを跨ぐ <c>#endif</c> を検出した場合に立ちます。
        /// この場合、該当領域は丸ごと不透明として扱われ、書き換えルールは対象にできません。
        /// </summary>
        internal bool Malformed;
    }
}
