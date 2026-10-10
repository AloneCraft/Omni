using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>
    /// 自作 Shader が「生成には成功するが、黙ってワープされない」書き方（機械判定の J3）を検出します。
    /// <para>
    /// 変換器は <c>GetVertexPositionInputs</c>／<c>TransformObjectToHClip</c> を <c>#define</c> で乗っ取ってワープを入れます。
    /// 自前のクリップ変換（<c>mul(UNITY_MATRIX_VP, …)</c> など）は乗っ取れないので、Pass は未ワープのまま描かれます。
    /// パッチャの診断（J2）が拾えるのは「乗っ取る先が1つも無い」形だけなので、ここで文字列の形からも探します。
    /// </para>
    /// <para>
    /// 対象は、ShadowCaster／Meta 以外（<see cref="RadialPipelineProfile.SkipLightModes"/> と同じ除外）の Pass の本体、
    /// そこから見える HLSLINCLUDE（Shader・SubShader・Pass の各階層）、それらから届く自作の include です。
    /// ある Pass からしか届かない include は、その Pass が除外対象なら調べません。
    /// コメントと文字列は <see cref="HlslLexer"/> が飛ばします。<c>#define</c> の本文は調べます（マクロ経由の変換を見落とさないため）。
    /// </para>
    /// <para>
    /// ファイルの取得は <see cref="IShaderFileSystem"/> 越しなので、Unity なしで検証できます。誤検出は利用者が承認でき、
    /// 承認は検出箇所の指紋（<see cref="OmniJudgeSilentHit.fingerprint"/>）で記録します。
    /// </para>
    /// </summary>
    internal static class OmniSilentWarpScanner
    {
        // パターン名は judge.json と承認の指紋に入るので、変えると過去の承認が外れます。
        internal const string PatternMulVp = "mul(UNITY_MATRIX_VP,";
        internal const string PatternMulMvp = "mul(UNITY_MATRIX_MVP,";
        internal const string PatternMulMatrixVp = "mul(unity_MatrixVP,";
        internal const string PatternMulMatrixMvp = "mul(unity_MatrixMVP,";
        internal const string PatternMulVpSecond = "mul(,UNITY_MATRIX_VP)";
        internal const string PatternMulMvpSecond = "mul(,UNITY_MATRIX_MVP)";
        internal const string PatternMulMatrixVpSecond = "mul(,unity_MatrixVP)";
        internal const string PatternMulMatrixMvpSecond = "mul(,unity_MatrixMVP)";
        internal const string PatternObjectToClipPos = "UnityObjectToClipPos";
        internal const string PatternParticleInputs = "GetParticleVertexPositionInputs";
        internal const string PatternWorldToHClip = "TransformWorldToHClip";

        // HLSLINCLUDE（共有部）の中の頂点フックの呼び出しです。変換器は本体の先頭へフックを注入するため、共有部の関数は
        // 乗っ取れません（Pass には Injected と出るのに、その関数のワープは黙って効きません）。
        internal const string PatternHookInInclude = "@HLSLINCLUDE:";

        private static readonly string[] s_VpNames = { "UNITY_MATRIX_VP", "unity_MatrixVP" };
        private static readonly string[] s_MvpNames = { "UNITY_MATRIX_MVP", "unity_MatrixMVP" };
        private static readonly string[] s_HookSymbolsInInclude = { "GetVertexPositionInputs", "TransformObjectToHClip" };

        /// <summary>走査の設定です。</summary>
        internal sealed class ScanOptions
        {
            /// <summary>
            /// 調べる include かどうか。null なら <see cref="DefaultIsUserOwnedInclude"/> です。
            /// 偽を返すファイルは中身を読まず、そこから先の include も辿りません（パッケージの include は利用者のファイルへ届かないため）。
            /// </summary>
            internal Func<string, bool> IsUserOwnedInclude;

            /// <summary>利用者が「この検出は誤り」と承認済みの検出箇所の指紋。null なら承認なし。</summary>
            internal ISet<string> ApprovedFingerprints;
        }

        /// <summary>
        /// 既定の「調べる include」です。Assets の下（生成物 Assets/Radial を除く）と、Unity 標準でも Omni 本体でもない package の下
        /// （埋め込み・ローカル package の自作 Shader を含む）。Omni 本体の include は変換器が足すので調べません。
        /// </summary>
        internal static bool DefaultIsUserOwnedInclude(string logicalPath)
        {
            if (string.IsNullOrEmpty(logicalPath)) return false;
            string path = logicalPath.Replace('\\', '/');
            if (path.StartsWith("Assets/Radial/", StringComparison.OrdinalIgnoreCase)) return false;
            if (path.StartsWith("Packages/com.unity.", StringComparison.OrdinalIgnoreCase)) return false;
            string productRoot = OmniProductPaths.Root;
            if (!string.IsNullOrEmpty(productRoot) &&
                path.StartsWith(productRoot + "/", StringComparison.OrdinalIgnoreCase))
                return false;
            return path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Shader Graph が書き出した ShaderLab かどうか。Graph が生成するコードは <c>TransformWorldToHClip</c> を呼びますが、
        /// 変換器はそれを前提に動くので、<c>TransformWorldToHClip</c> は検出から除きます。
        /// </summary>
        internal static bool IsShaderGraphGenerated(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("Shader \"Shader Graphs/", StringComparison.Ordinal) >= 0 ||
                   text.IndexOf("UnityEditor.ShaderGraph", StringComparison.Ordinal) >= 0 ||
                   text.IndexOf("com.unity.shadergraph/ShaderGraphLibrary", StringComparison.Ordinal) >= 0;
        }

        /// <summary>
        /// URP が実際に使う SubShader だけを選びます。URP は最初の「RenderPipeline タグが UniversalPipeline か無い」SubShader を使うので
        /// （<c>OmniUrpSubshader</c> と同じ規則）、UniversalPipeline のタグを持つ SubShader と、それより前のタグ無しの SubShader を返します。
        /// 後ろにある Built-in の予備の SubShader（CGPROGRAM）は URP では使われないので除きます。
        /// UniversalPipeline のタグを持つ SubShader が1つも無いときは、他のパイプラインを明示していない全ての SubShader を返します。
        /// </summary>
        internal static List<SubShaderNode> SelectUrpSubShaders(ShaderLabDocument document)
        {
            var selected = new List<SubShaderNode>();
            if (document?.Shader == null) return selected;
            List<SubShaderNode> all = document.Shader.SubShaders;
            int firstUrp = -1;
            for (int i = 0; i < all.Count; i++)
            {
                if (IsUniversalPipeline(all[i].Tags?.Find("RenderPipeline")))
                {
                    firstUrp = i;
                    break;
                }
            }

            for (int i = 0; i < all.Count; i++)
            {
                string pipeline = all[i].Tags?.Find("RenderPipeline");
                bool untagged = string.IsNullOrWhiteSpace(pipeline);
                if (IsUniversalPipeline(pipeline))
                {
                    selected.Add(all[i]);
                }
                else if (untagged && (firstUrp < 0 || i < firstUrp))
                {
                    selected.Add(all[i]);
                }
            }

            return selected;
        }

        private static bool IsUniversalPipeline(string pipeline)
        {
            return string.Equals(pipeline?.Trim(), "UniversalPipeline", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>ShadowCaster／Meta のように、ワープを入れない LightMode の Pass かどうか（パッチャと同じ除外）。</summary>
        internal static bool IsExemptLightMode(string lightMode, RadialPipelineProfile profile = null)
        {
            if (string.IsNullOrWhiteSpace(lightMode)) return false;
            profile = profile ?? RadialPipelineProfile.Universal;
            foreach (string skip in profile.SkipLightModes)
            {
                if (string.Equals(lightMode.Trim(), skip, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>
        /// Shader の全文から検出を集めます。ShaderLab として読めないときは空です（J1／J2 が失敗として扱います）。
        /// </summary>
        internal static List<OmniJudgeSilentHit> Scan(
            string shaderPath, string shaderText, IShaderFileSystem fs, ScanOptions options = null)
        {
            var hits = new List<OmniJudgeSilentHit>();
            if (fs == null) throw new ArgumentNullException(nameof(fs));
            if (string.IsNullOrEmpty(shaderText)) return hits;
            if (!ShaderLabParser.TryParse(shaderText, out ShaderLabDocument document, out _, out _)) return hits;

            options = options ?? new ScanOptions();
            var context = new Context(shaderPath, shaderText, fs, options);
            RadialPipelineProfile profile = RadialPipelineProfile.Universal;
            foreach (SubShaderNode subShader in SelectUrpSubShaders(document))
            {
                foreach (PassNode pass in subShader.Passes)
                {
                    if (IsExemptLightMode(pass.LightMode, profile)) continue;
                    string label = "SubShader#" + subShader.Index + " " + pass.Label;
                    foreach (ProgramNode program in pass.Programs) context.ScanBlock(program, false, label);
                    foreach (ProgramNode include in pass.IncludeBlocks) context.ScanBlock(include, true, label);
                    foreach (ProgramNode include in subShader.IncludeBlocks) context.ScanBlock(include, true, label);
                    foreach (ProgramNode include in document.Shader.IncludeBlocks) context.ScanBlock(include, true, label);
                }

                // Surface Shader 型の、Pass の外のプログラムです。
                string direct = "SubShader#" + subShader.Index;
                foreach (ProgramNode program in subShader.Programs) context.ScanBlock(program, false, direct);
            }

            return context.ToHits();
        }

        // ── 走査の状態 ───────────────────────────────────────

        internal sealed class RawHit
        {
            internal int Offset;
            internal int Line;
            internal string Pattern;
            internal string Fingerprint;
        }

        private sealed class HitAccumulator
        {
            internal string File;
            internal RawHit Raw;
            internal readonly SortedSet<string> Passes = new SortedSet<string>(StringComparer.Ordinal);
        }

        private sealed class Context
        {
            private readonly string _shaderPath;
            private readonly string _shaderText;
            private readonly IShaderFileSystem _fs;
            private readonly ScanOptions _options;
            private readonly Func<string, bool> _isUserOwned;
            private readonly bool _shaderGraphGenerated;
            private readonly Dictionary<string, HitAccumulator> _accumulated = new Dictionary<string, HitAccumulator>(StringComparer.Ordinal);
            private readonly Dictionary<string, List<RawHit>> _rangeHits = new Dictionary<string, List<RawHit>>(StringComparer.Ordinal);
            private readonly Dictionary<string, List<string>> _closures = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            internal Context(string shaderPath, string shaderText, IShaderFileSystem fs, ScanOptions options)
            {
                _shaderPath = (shaderPath ?? string.Empty).Replace('\\', '/');
                _shaderText = shaderText;
                _fs = fs;
                _options = options;
                _isUserOwned = options.IsUserOwnedInclude ?? DefaultIsUserOwnedInclude;
                _shaderGraphGenerated = IsShaderGraphGenerated(shaderText);
            }

            /// <summary>Shader 本体のプログラムブロックと、そこから届く自作 include を調べます。</summary>
            internal void ScanBlock(ProgramNode block, bool prelude, string passLabel)
            {
                AddRange(_shaderPath, _shaderText, block.Body.Start, block.Body.End, prelude,
                    _shaderGraphGenerated, passLabel);

                string includerDirectory = HlslIncludeResolver.DirectoryOf(_shaderPath);
                HlslScanResult scan = HlslDirectiveScanner.Scan(
                    _shaderText, block.Body.Start, block.Body.End,
                    OmniShaderLabClosureCollector.NoGuardMacro, Array.Empty<string>());
                foreach (HlslInclude include in scan.Includes)
                {
                    IncludeKind kind = HlslIncludeResolver.Resolve(include.RawPath, includerDirectory, _fs, out string logical);
                    if (kind != IncludeKind.Logical && kind != IncludeKind.Relative) continue;
                    foreach (string file in ClosureOf(logical))
                    {
                        string text = _fs.ReadAllText(file);
                        if (text == null) continue;
                        AddRange(file, text, 0, text.Length, prelude, IsShaderGraphGenerated(text), passLabel);
                    }
                }
            }

            private List<string> ClosureOf(string root)
            {
                if (_closures.TryGetValue(root, out List<string> cached)) return cached;
                var files = new List<string>();
                // 利用者のファイルでない include（URP の Core.hlsl など）は、そこから利用者のファイルへ届かないので辿りません。
                if (_isUserOwned(root))
                {
                    files.Add(root);
                    var logical = new List<string>();
                    var engine = new List<string>();
                    var unresolved = new List<string>();
                    if (OmniShaderLabClosureCollector.Collect(_fs, root, logical, engine, unresolved, out _))
                    {
                        foreach (string path in logical)
                        {
                            if (_isUserOwned(path)) files.Add(path);
                        }
                    }
                }

                _closures[root] = files;
                return files;
            }

            private void AddRange(string file, string text, int start, int end, bool prelude, bool graphGenerated,
                string passLabel)
            {
                string key = file + "|" + start + "|" + end + "|" + (prelude ? "p" : "b") + (graphGenerated ? "g" : "u");
                if (!_rangeHits.TryGetValue(key, out List<RawHit> raw))
                {
                    raw = ScanText(text, start, end, prelude, graphGenerated);
                    _rangeHits[key] = raw;
                }

                foreach (RawHit hit in raw)
                {
                    string id = file + "|" + hit.Offset + "|" + hit.Pattern;
                    if (!_accumulated.TryGetValue(id, out HitAccumulator accumulator))
                    {
                        accumulator = new HitAccumulator { File = file, Raw = hit };
                        _accumulated[id] = accumulator;
                    }

                    accumulator.Passes.Add(passLabel);
                }
            }

            internal List<OmniJudgeSilentHit> ToHits()
            {
                var list = new List<HitAccumulator>(_accumulated.Values);
                list.Sort((a, b) =>
                {
                    int byFile = string.CompareOrdinal(a.File, b.File);
                    return byFile != 0 ? byFile : a.Raw.Offset.CompareTo(b.Raw.Offset);
                });
                var hits = new List<OmniJudgeSilentHit>(list.Count);
                foreach (HitAccumulator accumulator in list)
                {
                    hits.Add(new OmniJudgeSilentHit
                    {
                        file = accumulator.File,
                        line = accumulator.Raw.Line,
                        pattern = accumulator.Raw.Pattern,
                        pass = string.Join(" / ", accumulator.Passes),
                        fingerprint = accumulator.Raw.Fingerprint,
                        approved = _options.ApprovedFingerprints != null &&
                                   _options.ApprovedFingerprints.Contains(accumulator.Raw.Fingerprint),
                    });
                }

                return hits;
            }
        }

        // ── 字句の走査 ───────────────────────────────────────

        /// <summary>
        /// 範囲 [start, end) の字句から検出を集めます。純粋な関数です（テストが直接呼べます）。
        /// <paramref name="prelude"/> が真（HLSLINCLUDE の中身とそこから届く include）のときは、頂点フックの呼び出しも検出します。
        /// </summary>
        internal static List<RawHit> ScanText(string text, int start, int end, bool prelude, bool shaderGraphGenerated)
        {
            var hits = new List<RawHit>();
            List<HlslToken> tokens = HlslLexer.Tokenize(text, start, end);
            ScanTokens(text, tokens, prelude, shaderGraphGenerated, hits);
            return hits;
        }

        private static void ScanTokens(string text, List<HlslToken> tokens, bool prelude, bool shaderGraphGenerated,
            List<RawHit> hits)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                HlslToken token = tokens[i];
                if (token.Kind == HlslTokenKind.Directive)
                {
                    // #define の本文だけ調べます（#include と条件式は調べません）。
                    if (token.DirectiveKind == HlslDirectiveKind.Define && !token.ConditionSpan.IsEmpty)
                    {
                        List<HlslToken> body = HlslLexer.Tokenize(text, token.ConditionSpan.Start, token.ConditionSpan.End);
                        ScanTokens(text, body, prelude, shaderGraphGenerated, hits);
                    }

                    continue;
                }

                if (token.Kind != HlslTokenKind.Identifier) continue;
                string word = text.Substring(token.Span.Start, token.Span.Length);
                string pattern = null;

                if (word == "mul")
                {
                    pattern = MatchMulFirstArgument(text, tokens, i);
                }
                else if (IsOneOf(word, s_VpNames) || IsOneOf(word, s_MvpNames))
                {
                    pattern = MatchMulSecondArgument(text, tokens, i, word);
                }
                else if (word == "UnityObjectToClipPos" && IsCall(tokens, i))
                {
                    pattern = PatternObjectToClipPos;
                }
                else if (word == "GetParticleVertexPositionInputs" && IsCall(tokens, i))
                {
                    pattern = PatternParticleInputs;
                }
                else if (word == "TransformWorldToHClip" && !shaderGraphGenerated && IsCall(tokens, i))
                {
                    pattern = PatternWorldToHClip;
                }
                else if (prelude && IsOneOf(word, s_HookSymbolsInInclude) && IsCall(tokens, i))
                {
                    pattern = PatternHookInInclude + word;
                }

                if (pattern == null) continue;
                hits.Add(new RawHit
                {
                    Offset = token.Span.Start,
                    Line = LineOf(text, token.Span.Start),
                    Pattern = pattern,
                    Fingerprint = Fingerprint(pattern, StatementOf(text, tokens, i)),
                });
            }
        }

        private static bool IsOneOf(string word, string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(word, names[i], StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static bool IsCall(List<HlslToken> tokens, int index)
        {
            return index + 1 < tokens.Count && tokens[index + 1].Kind == HlslTokenKind.ParenOpen;
        }

        // mul(UNITY_MATRIX_VP, …) の形（行列が第1引数）。
        private static string MatchMulFirstArgument(string text, List<HlslToken> tokens, int index)
        {
            if (index + 3 >= tokens.Count) return null;
            if (tokens[index + 1].Kind != HlslTokenKind.ParenOpen) return null;
            if (tokens[index + 2].Kind != HlslTokenKind.Identifier) return null;
            if (tokens[index + 3].Kind != HlslTokenKind.Comma) return null;
            string name = text.Substring(tokens[index + 2].Span.Start, tokens[index + 2].Span.Length);
            if (name == s_VpNames[0]) return PatternMulVp;
            if (name == s_MvpNames[0]) return PatternMulMvp;
            if (name == s_VpNames[1]) return PatternMulMatrixVp;
            if (name == s_MvpNames[1]) return PatternMulMatrixMvp;
            return null;
        }

        // mul(…, UNITY_MATRIX_VP) の形（行列が第2引数）。第1引数は括弧の対応を見て飛ばします。
        private static string MatchMulSecondArgument(string text, List<HlslToken> tokens, int index, string name)
        {
            if (index < 2 || index + 1 >= tokens.Count) return null;
            if (tokens[index - 1].Kind != HlslTokenKind.Comma) return null;
            if (tokens[index + 1].Kind != HlslTokenKind.ParenClose) return null;
            int depth = 0;
            int cursor = index - 2;
            while (cursor >= 0)
            {
                HlslTokenKind kind = tokens[cursor].Kind;
                if (kind == HlslTokenKind.ParenClose)
                {
                    depth++;
                }
                else if (kind == HlslTokenKind.ParenOpen)
                {
                    if (depth == 0) break;
                    depth--;
                }
                else if (kind == HlslTokenKind.Semicolon || kind == HlslTokenKind.BraceOpen || kind == HlslTokenKind.BraceClose)
                {
                    return null;
                }

                cursor--;
            }

            if (cursor < 1 || tokens[cursor - 1].Kind != HlslTokenKind.Identifier) return null;
            if (text.Substring(tokens[cursor - 1].Span.Start, tokens[cursor - 1].Span.Length) != "mul") return null;
            if (name == s_VpNames[0]) return PatternMulVpSecond;
            if (name == s_MvpNames[0]) return PatternMulMvpSecond;
            if (name == s_VpNames[1]) return PatternMulMatrixVpSecond;
            return PatternMulMatrixMvpSecond;
        }

        /// <summary>検出を含む文を、コメントと空白を除いたトークンの列として1行に正規化します。</summary>
        private static string StatementOf(string text, List<HlslToken> tokens, int index)
        {
            int first = index;
            while (first > 0)
            {
                HlslTokenKind kind = tokens[first - 1].Kind;
                if (kind == HlslTokenKind.Semicolon || kind == HlslTokenKind.BraceOpen ||
                    kind == HlslTokenKind.BraceClose || kind == HlslTokenKind.Directive)
                    break;
                first--;
            }

            int last = index;
            while (last + 1 < tokens.Count)
            {
                HlslTokenKind kind = tokens[last + 1].Kind;
                if (kind == HlslTokenKind.EndOfFile || kind == HlslTokenKind.BraceOpen ||
                    kind == HlslTokenKind.BraceClose || kind == HlslTokenKind.Directive)
                    break;
                last++;
                if (kind == HlslTokenKind.Semicolon) break;
            }

            var builder = new StringBuilder();
            for (int i = first; i <= last; i++)
            {
                if (builder.Length > 0) builder.Append(' ');
                builder.Append(text, tokens[i].Span.Start, tokens[i].Span.Length);
            }

            return builder.ToString();
        }

        /// <summary>検出箇所の指紋。パターンと正規化した文だけから作るので、ファイルの位置や行番号が動いても変わりません。</summary>
        internal static string Fingerprint(string pattern, string normalizedStatement)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(new UTF8Encoding(false).GetBytes(pattern + "\n" + normalizedStatement));
                var builder = new StringBuilder(bytes.Length * 2);
                for (int i = 0; i < bytes.Length; i++) builder.Append(bytes[i].ToString("x2"));
                return builder.ToString();
            }
        }

        private static int LineOf(string text, int offset)
        {
            int line = 1;
            int limit = Math.Min(offset, text.Length);
            for (int i = 0; i < limit; i++)
            {
                if (text[i] == '\n') line++;
            }

            return line;
        }
    }
}
