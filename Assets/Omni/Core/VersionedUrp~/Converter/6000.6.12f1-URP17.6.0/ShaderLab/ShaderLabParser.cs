using System;
using System.Collections.Generic;
using Omni.Localization;

namespace Omni.Editor.Manager.ShaderLab
{
    /// <summary>
    /// ShaderLab の構文解析器です。トークン列から、変換に必要な構造だけを取り出します。
    /// <para>
    /// 語の役割は<b>直後に <c>{</c> が続くかどうか</b>で決めます。ShaderLab にはキーワード予約が
    /// 無いためで、この 1 点が <c>Stencil { Pass Replace }</c>・<c>Name "ScenePickingPass"</c>・
    /// <c>UsePass</c>・<c>// Pass</c> をすべて Pass ブロックと区別する根拠になっています。
    /// </para>
    /// <para>
    /// 知らないブロック（<c>Stencil</c> / <c>Blend</c> の引数 / 将来の新命令）は
    /// 波括弧の対応だけ取って丸ごと読み飛ばします。文法を網羅しないことで、
    /// Unity 側の文法追加に対して壊れにくくしています。
    /// </para>
    /// </summary>
    internal static class ShaderLabParser
    {
        internal static bool TryParse(string src, out ShaderLabDocument document, out string error,
                                      out int errorOffset)
        {
            document = null;
            error = null;
            errorOffset = 0;

            var doc = new ShaderLabDocument { Source = src };
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(src, doc.Notes);

            int i = 0;
            // 先頭の Shader 宣言を探します（コメントは字句段階で消えています）。
            while (i < tokens.Count && !tokens[i].IsWord(src, "Shader")) i++;

            if (i >= tokens.Count || tokens[i].Kind == ShaderLabTokenKind.EndOfFile)
            {
                error = OmniL10n.Tr("Could not find a Shader declaration.");
                errorOffset = 0;
                return false;
            }

            int shaderWord = i;
            i++;

            if (i >= tokens.Count || tokens[i].Kind != ShaderLabTokenKind.String)
            {
                error = OmniL10n.Tr("There is no name string immediately after Shader.");
                errorOffset = tokens[shaderWord].Span.Start;
                return false;
            }

            var shader = new ShaderNode { NameToken = tokens[i].Span };
            i++;

            if (i >= tokens.Count || tokens[i].Kind != ShaderLabTokenKind.BraceOpen)
            {
                error = OmniL10n.Tr("There is no '{' after the Shader name.");
                errorOffset = tokens[shaderWord].Span.Start;
                return false;
            }

            int close = FindMatchingBrace(tokens, i);
            if (close < 0)
            {
                error = OmniL10n.Tr("The Shader block's '}' does not match.");
                errorOffset = tokens[i].Span.Start;
                return false;
            }

            ParseShaderBody(src, tokens, i + 1, close, shader, doc);

            doc.Shader = shader;
            document = doc;
            return true;
        }

        // ── Shader スコープ ─────────────────────────────────────────

        private static void ParseShaderBody(string src, List<ShaderLabToken> tokens, int from, int to,
                                            ShaderNode shader, ShaderLabDocument doc)
        {
            int i = from;
            while (i < to)
            {
                ShaderLabToken t = tokens[i];

                if (t.Kind == ShaderLabTokenKind.Program)
                {
                    if (t.Program == ProgramKind.HlslInclude || t.Program == ProgramKind.CgInclude)
                        shader.IncludeBlocks.Add(MakeProgram(t));
                    else
                        doc.Notes.Add(OmniL10n.Tr(
                            "Found HLSLPROGRAM directly under Shader (invalid as ShaderLab). Ignored it."));
                    i++;
                    continue;
                }

                if (t.Kind == ShaderLabTokenKind.Word)
                {
                    if (t.IsWord(src, "Properties") && IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        if (end < 0) { i++; continue; }
                        shader.Properties = new PropertiesNode
                        {
                            OpenBrace = tokens[i + 1].Span.Start,
                            CloseBrace = tokens[end].Span.Start,
                        };
                        i = end + 1;
                        continue;
                    }

                    if (t.IsWord(src, "SubShader") && IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        if (end < 0) { i++; continue; }
                        var sub = new SubShaderNode
                        {
                            Index = shader.SubShaders.Count,
                            OpenBrace = tokens[i + 1].Span.Start,
                            CloseBrace = tokens[end].Span.Start,
                        };
                        ParseSubShaderBody(src, tokens, i + 2, end, sub, doc);
                        shader.SubShaders.Add(sub);
                        i = end + 1;
                        continue;
                    }

                    // Category は SubShader をまとめるだけの透過ノードです（レガシー）。
                    if (t.IsWord(src, "Category") && IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        if (end < 0) { i++; continue; }
                        ParseShaderBody(src, tokens, i + 2, end, shader, doc);
                        i = end + 1;
                        continue;
                    }

                    if (TryLeafCommand(src, tokens, ref i, shader.Leaves)) continue;

                    if (IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        i = end < 0 ? i + 1 : end + 1;
                        continue;
                    }
                }

                i++;
            }
        }

        // ── SubShader スコープ ──────────────────────────────────────

        private static void ParseSubShaderBody(string src, List<ShaderLabToken> tokens, int from, int to,
                                               SubShaderNode sub, ShaderLabDocument doc)
        {
            int i = from;
            while (i < to)
            {
                ShaderLabToken t = tokens[i];

                if (t.Kind == ShaderLabTokenKind.Program)
                {
                    if (t.Program == ProgramKind.HlslInclude || t.Program == ProgramKind.CgInclude)
                        sub.IncludeBlocks.Add(MakeProgram(t));
                    else
                        sub.Programs.Add(MakeProgram(t));
                    i++;
                    continue;
                }

                if (t.Kind == ShaderLabTokenKind.Word)
                {
                    if (t.IsWord(src, "Tags") && IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        if (end < 0) { i++; continue; }
                        // SubShader 直下の Tags は最初の 1 つだけを採ります（複数書けますが慣習上 1 つ）。
                        if (sub.Tags == null) sub.Tags = ParseTags(src, tokens, i + 1, end);
                        i = end + 1;
                        continue;
                    }

                    if (t.IsWord(src, "Pass") && IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        if (end < 0) { i++; continue; }
                        var pass = new PassNode
                        {
                            Index = sub.Passes.Count,
                            OpenBrace = tokens[i + 1].Span.Start,
                            CloseBrace = tokens[end].Span.Start,
                        };
                        ParsePassBody(src, tokens, i + 2, end, pass);
                        sub.Passes.Add(pass);
                        i = end + 1;
                        continue;
                    }

                    if (TryLeafCommand(src, tokens, ref i, sub.Leaves)) continue;

                    if (IsBraceAt(tokens, i + 1))
                    {
                        // Stencil { … } などの未知ブロック。中の "Pass Replace" はここで丸ごと飛びます。
                        int end = FindMatchingBrace(tokens, i + 1);
                        i = end < 0 ? i + 1 : end + 1;
                        continue;
                    }
                }

                i++;
            }
        }

        // ── Pass スコープ ───────────────────────────────────────────

        private static void ParsePassBody(string src, List<ShaderLabToken> tokens, int from, int to,
                                          PassNode pass)
        {
            int i = from;
            while (i < to)
            {
                ShaderLabToken t = tokens[i];

                if (t.Kind == ShaderLabTokenKind.Program)
                {
                    ProgramNode node = MakeProgram(t);
                    if (node.IsIncludeBlock) pass.IncludeBlocks.Add(node);
                    else pass.Programs.Add(node);
                    i++;
                    continue;
                }

                if (t.Kind == ShaderLabTokenKind.Word)
                {
                    if (t.IsWord(src, "Tags") && IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        if (end < 0) { i++; continue; }
                        if (pass.Tags == null) pass.Tags = ParseTags(src, tokens, i + 1, end);
                        i = end + 1;
                        continue;
                    }

                    if (t.IsWord(src, "Name") && i + 1 < to &&
                        tokens[i + 1].Kind == ShaderLabTokenKind.String)
                    {
                        pass.Name = tokens[i + 1].StringValue.Of(src);
                        i += 2;
                        continue;
                    }

                    if (IsBraceAt(tokens, i + 1))
                    {
                        int end = FindMatchingBrace(tokens, i + 1);
                        i = end < 0 ? i + 1 : end + 1;
                        continue;
                    }
                }

                i++;
            }
        }

        // ── 共通部品 ────────────────────────────────────────────────

        /// <summary>
        /// 別シェーダーを名前で参照する葉コマンドを拾います。
        /// これらの参照先は複製＋パッチの射程外なので、変換はできませんが報告はします。
        /// </summary>
        private static bool TryLeafCommand(string src, List<ShaderLabToken> tokens, ref int i,
                                           List<LeafCommand> sink)
        {
            ShaderLabToken t = tokens[i];

            if (t.IsWord(src, "UsePass") || t.IsWord(src, "Fallback") || t.IsWord(src, "FallBack") ||
                t.IsWord(src, "CustomEditor") || t.IsWord(src, "CustomEditorForRenderPipeline"))
            {
                string keyword = t.Span.Of(src);
                string arg = null;
                if (i + 1 < tokens.Count && tokens[i + 1].Kind == ShaderLabTokenKind.String)
                {
                    arg = tokens[i + 1].StringValue.Of(src);
                    i += 2;
                }
                else
                {
                    // Fallback Off のような裸の語
                    if (i + 1 < tokens.Count && tokens[i + 1].Kind == ShaderLabTokenKind.Word)
                    {
                        arg = tokens[i + 1].Span.Of(src);
                        i += 2;
                    }
                    else i += 1;
                }
                sink.Add(new LeafCommand { Keyword = keyword, Argument = arg });
                return true;
            }

            // Dependency "Key" = "Value"
            if (t.IsWord(src, "Dependency"))
            {
                string arg = null;
                int j = i + 1;
                if (j < tokens.Count && tokens[j].Kind == ShaderLabTokenKind.String)
                {
                    string key = tokens[j].StringValue.Of(src);
                    j++;
                    if (j < tokens.Count && tokens[j].Kind == ShaderLabTokenKind.Equals) j++;
                    if (j < tokens.Count && tokens[j].Kind == ShaderLabTokenKind.String)
                    {
                        arg = key + " = " + tokens[j].StringValue.Of(src);
                        j++;
                    }
                    else arg = key;
                }
                sink.Add(new LeafCommand { Keyword = "Dependency", Argument = arg });
                i = j;
                return true;
            }

            // GrabPass は本体を持つこともあります。ブロックごと読み飛ばします。
            if (t.IsWord(src, "GrabPass"))
            {
                sink.Add(new LeafCommand { Keyword = "GrabPass", Argument = null });
                if (IsBraceAt(tokens, i + 1))
                {
                    int end = FindMatchingBrace(tokens, i + 1);
                    i = end < 0 ? i + 1 : end + 1;
                }
                else i += 1;
                return true;
            }

            return false;
        }

        private static TagsNode ParseTags(string src, List<ShaderLabToken> tokens, int openBrace,
                                          int closeBrace)
        {
            var tags = new TagsNode
            {
                OpenBrace = tokens[openBrace].Span.Start,
                CloseBrace = tokens[closeBrace].Span.Start,
            };

            int i = openBrace + 1;
            while (i < closeBrace)
            {
                if (tokens[i].Kind != ShaderLabTokenKind.String) { i++; continue; }

                string key = tokens[i].StringValue.Of(src);
                int j = i + 1;
                if (j < closeBrace && tokens[j].Kind == ShaderLabTokenKind.Equals) j++;

                if (j < closeBrace && tokens[j].Kind == ShaderLabTokenKind.String)
                {
                    tags.Entries.Add(new KeyValuePair<string, string>(
                        key, tokens[j].StringValue.Of(src)));
                    i = j + 1;
                }
                else i++;
            }

            return tags;
        }

        private static ProgramNode MakeProgram(ShaderLabToken t) => new ProgramNode
        {
            Kind = t.Program,
            Span = t.Span,
            Body = t.Body,
        };

        private static bool IsBraceAt(List<ShaderLabToken> tokens, int i) =>
            i < tokens.Count && tokens[i].Kind == ShaderLabTokenKind.BraceOpen;

        /// <summary>
        /// 対応する <c>}</c> のトークン添字を返します。
        /// HLSL ブロックは 1 トークンに畳まれているため、その中の波括弧はここへ届きません。
        /// </summary>
        private static int FindMatchingBrace(List<ShaderLabToken> tokens, int openBraceIndex)
        {
            int depth = 0;
            for (int i = openBraceIndex; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == ShaderLabTokenKind.BraceOpen) depth++;
                else if (tokens[i].Kind == ShaderLabTokenKind.BraceClose)
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }
    }
}
