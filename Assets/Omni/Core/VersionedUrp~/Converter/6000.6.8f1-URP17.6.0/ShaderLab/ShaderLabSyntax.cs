using System.Collections.Generic;

namespace Omni.Editor.Manager.ShaderLab
{
    /// <summary>ShaderLab のトークン種別です。</summary>
    /// <remarks>
    /// ShaderLab にはキーワード予約がありません（<c>Pass</c> はステンシル演算名でもあり、
    /// マテリアルプロパティ名にもなり得ます）。そのため語はすべて <see cref="Word"/> にまとめ、
    /// 「その語が何であるか」は構文上の位置——具体的には直後に <c>{</c> が続くか——で決めます。
    /// これが <c>Stencil { Pass Replace }</c> を Pass ブロックと誤認しないための要です。
    /// </remarks>
    internal enum ShaderLabTokenKind
    {
        Word,
        String,
        BraceOpen,
        BraceClose,
        BracketOpen,
        BracketClose,
        ParenOpen,
        ParenClose,
        Comma,
        Equals,
        /// <summary>HLSLPROGRAM…ENDHLSL 等。中身は不可分に扱います。</summary>
        Program,
        Other,
        EndOfFile,
    }

    internal enum ProgramKind
    {
        /// <summary>Pass ローカル。注入対象。</summary>
        HlslProgram,
        /// <summary>Pass ローカル。ビルトインパイプライン方言。</summary>
        CgProgram,
        /// <summary>スコープ内の全プログラムへ前置される共有ブロック。書き換え禁止。</summary>
        HlslInclude,
        /// <summary>同上（CG 族）。</summary>
        CgInclude,
    }

    /// <summary>ソース上の半開区間 [Start, End) です。</summary>
    internal readonly struct TextSpan
    {
        internal readonly int Start;
        internal readonly int End;

        internal TextSpan(int start, int end) { Start = start; End = end; }

        internal int Length => End - Start;
        internal bool IsEmpty => End <= Start;
        internal string Of(string source) => source.Substring(Start, End - Start);

        internal static readonly TextSpan Empty = new TextSpan(0, 0);
    }

    internal readonly struct ShaderLabToken
    {
        internal readonly ShaderLabTokenKind Kind;
        internal readonly TextSpan Span;

        /// <summary><see cref="ShaderLabTokenKind.Program"/> のときのみ意味を持ちます。</summary>
        internal readonly ProgramKind Program;
        /// <summary>プログラムブロックの本体（開始子と終了子の間）です。</summary>
        internal readonly TextSpan Body;

        internal ShaderLabToken(ShaderLabTokenKind kind, TextSpan span,
                                ProgramKind program = ProgramKind.HlslProgram,
                                TextSpan body = default)
        {
            Kind = kind; Span = span; Program = program; Body = body;
        }

        /// <summary>語トークンの中身を、大小無視で比較します。</summary>
        internal bool IsWord(string source, string word) =>
            Kind == ShaderLabTokenKind.Word &&
            Span.Length == word.Length &&
            string.Compare(source, Span.Start, word, 0, word.Length,
                           System.StringComparison.OrdinalIgnoreCase) == 0;

        /// <summary>文字列トークンの中身（引用符を除いた部分）です。</summary>
        internal TextSpan StringValue =>
            Kind == ShaderLabTokenKind.String && Span.Length >= 2
                ? new TextSpan(Span.Start + 1, Span.End - 1)
                : Span;
    }

    // ── CST ────────────────────────────────────────────────────────────

    internal sealed class ShaderLabDocument
    {
        internal string Source;
        internal ShaderNode Shader;
        /// <summary>字句・構文上の注意点（コメントアウトされた ENDHLSL 等）。</summary>
        internal readonly List<string> Notes = new List<string>();
    }

    internal sealed class ShaderNode
    {
        /// <summary><c>Shader</c> の直後にある名前の文字列トークン（引用符を含む範囲）です。</summary>
        internal TextSpan NameToken;
        internal PropertiesNode Properties;
        internal readonly List<SubShaderNode> SubShaders = new List<SubShaderNode>();
        /// <summary>シェーダースコープの HLSLINCLUDE / CGINCLUDE。</summary>
        internal readonly List<ProgramNode> IncludeBlocks = new List<ProgramNode>();
        /// <summary><c>Fallback</c> / <c>Dependency</c> / <c>CustomEditor</c> 等の葉コマンド。</summary>
        internal readonly List<LeafCommand> Leaves = new List<LeafCommand>();
    }

    internal sealed class PropertiesNode
    {
        internal int OpenBrace;
        internal int CloseBrace;
    }

    internal sealed class SubShaderNode
    {
        internal int Index;
        internal int OpenBrace;
        internal int CloseBrace;
        internal TagsNode Tags;
        internal readonly List<PassNode> Passes = new List<PassNode>();
        internal readonly List<ProgramNode> IncludeBlocks = new List<ProgramNode>();
        /// <summary>
        /// Surface Shader などが使う SubShader 直下の CGPROGRAM/HLSLPROGRAM です。
        /// Pass 外でも相対 include の絶対化対象として保持します。
        /// </summary>
        internal readonly List<ProgramNode> Programs = new List<ProgramNode>();
        internal readonly List<LeafCommand> Leaves = new List<LeafCommand>();
    }

    internal sealed class TagsNode
    {
        internal int OpenBrace;
        internal int CloseBrace;
        /// <summary>キーと値。ShaderLab は値を小文字化して保持しますが、ここでは原文のままです。</summary>
        internal readonly List<KeyValuePair<string, string>> Entries =
            new List<KeyValuePair<string, string>>();

        internal string Find(string key)
        {
            foreach (KeyValuePair<string, string> e in Entries)
                if (string.Equals(e.Key, key, System.StringComparison.OrdinalIgnoreCase))
                    return e.Value;
            return null;
        }
    }

    internal sealed class PassNode
    {
        internal int Index;
        internal int OpenBrace;
        internal int CloseBrace;
        internal TagsNode Tags;
        internal string Name;
        internal readonly List<ProgramNode> Programs = new List<ProgramNode>();
        internal readonly List<ProgramNode> IncludeBlocks = new List<ProgramNode>();

        internal string LightMode => Tags?.Find("LightMode");

        /// <summary>診断メッセージ用の人間可読なラベルです。</summary>
        internal string Label
        {
            get
            {
                if (!string.IsNullOrEmpty(Name)) return Name;
                string lm = LightMode;
                return !string.IsNullOrEmpty(lm) ? "LightMode=" + lm : "Pass#" + Index;
            }
        }
    }

    internal sealed class ProgramNode
    {
        internal ProgramKind Kind;
        /// <summary>開始子（HLSLPROGRAM 等）を含む全体の範囲です。</summary>
        internal TextSpan Span;
        /// <summary>開始子と終了子の間の本体です。ここへ include を挿します。</summary>
        internal TextSpan Body;

        internal bool IsIncludeBlock =>
            Kind == ProgramKind.HlslInclude || Kind == ProgramKind.CgInclude;

        /// <summary>
        /// CG 族か。CGPROGRAM は <c>UnityCG.cginc</c> を暗黙に読み込むビルトインパイプライン方言で、
        /// URP の乗っ取り対象とは前提が異なります。
        /// </summary>
        internal bool IsCgFamily =>
            Kind == ProgramKind.CgProgram || Kind == ProgramKind.CgInclude;
    }

    /// <summary>
    /// <c>UsePass</c> / <c>Fallback</c> / <c>Dependency</c> / <c>CustomEditor</c> など、
    /// 「別シェーダーを名前で参照する」葉コマンドです。
    /// <para>
    /// これらの参照先は複製＋パッチの射程外（原シェーダーがそのまま使われる）なので、
    /// 直せませんが<b>報告はします</b>。例: TerrainLit の Dependency は Hidden シェーダーを指すため、
    /// 5 レイヤー以上の地形は未ワープで描画されます。
    /// </para>
    /// </summary>
    internal sealed class LeafCommand
    {
        internal string Keyword;
        internal string Argument;
    }
}
