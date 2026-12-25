using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;
using Omni.VersionedConversion;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 変換後のシェーダーに、写像後の位置のままで照明を計算する Pass が残っていないかを調べます。
    /// <para>
    /// Radial の <c>GetVertexPositionInputs</c> が返す <c>positionWS</c> は写像後の位置です。変換器は、URP の Pass ファイルの
    /// 写しの中でだけ、照明へ物理の位置を渡します。利用者が書いた照明は写しに替わらないので、影、点光源、反射の位置が
    /// 黙って誤ります。本文のファイル名ではなく、Pass ごとに include の先まで読み、入口から届く関数だけを見ます。
    /// </para>
    /// <para>
    /// 位置を使わない照明（影座標なしの <c>GetMainLight()</c>、法線だけの <c>SampleSH</c>）は、写像の影響を受けないので通します。
    /// </para>
    /// </summary>
    internal static class OmniUnconvertedLightingScanner
    {
        /// <summary>物理の位置を受け取れない照明の呼び出しです。</summary>
        internal readonly struct Finding
        {
            internal readonly string PassLabel;
            internal readonly string Function;
            internal readonly string File;

            internal Finding(string passLabel, string function, string file)
            {
                PassLabel = passLabel;
                Function = function;
                File = file;
            }
        }

        // 位置を持つ InputData を受け取る、URP の照明の入口です。頂点を写像しない Pass でも、変換の約束を確かめられないので断ります。
        private static readonly HashSet<string> s_LightingEntries = new HashSet<string>(StringComparer.Ordinal)
        {
            "UniversalFragmentPBR", "UniversalFragmentBlinnPhong", "LightingPhysicallyBased",
        };

        // ワールド位置、または位置から作る影座標を受け取る、URP の照明の関数です。
        private static readonly HashSet<string> s_PositionLighting = new HashSet<string>(StringComparer.Ordinal)
        {
            "UniversalFragmentBakedLit", "GetMainLight", "GetAdditionalLight", "GetAdditionalPerObjectLight",
            "MainLightRealtimeShadow", "MainLightShadow", "AdditionalLightRealtimeShadow", "AdditionalLightShadow",
            "TransformWorldToShadowCoord", "GetShadowCoord", "VertexLighting",
        };

        private static readonly HashSet<string> s_PositionLightData = new HashSet<string>(StringComparer.Ordinal)
        {
            "_AdditionalLightsPosition", "_AdditionalLightsBuffer",
        };

        // 物理の位置を返す Omni の関数と、頂点の物理の位置です。届く範囲で使っていれば、照明へ物理の位置を渡す専用の直しです。
        private static readonly HashSet<string> s_PhysicalPosition = new HashSet<string>(StringComparer.Ordinal)
        {
            "OmniRadialReconstructPhysicalWorldPosition", "OmniRadialShadowPhysicalPosition",
            "_OmniRadialTrueWS",
        };

        // URP の Pass ファイルの写しが持つ、InputData へ物理の位置を入れる関数です。
        private const string ForkInputData = "InitializeInputData";

        // 描画カメラの写像を受けない Pass、照明の結果を画面へ出さない Pass、変換器が使えなくした GBuffer の Pass です。
        private static readonly string[] s_ExemptLightModes =
        {
            "ShadowCaster", "Meta", "DepthOnly", "DepthNormals", "DepthNormalsOnly", "MotionVectors",
            "SceneSelectionPass", "Picking", "OmniRadialUnsupportedGBuffer",
        };

        private static readonly string[] s_LibraryPrefixes =
        {
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/",
            "Packages/com.unity.render-pipelines.core/",
        };

        private static readonly Regex s_EntryPragma = new Regex(
            @"^#\s*pragma\s+(?:vertex|fragment|geometry|hull|domain)\s+(?<name>\w+)", RegexOptions.CultureInvariant);
        private static readonly Regex s_Define = new Regex(
            @"^#\s*define\s+(?<name>\w+)(?:\([^)]*\))?", RegexOptions.CultureInvariant);

        private static readonly string s_RuntimeShaderRoot = OmniProductPaths.Combine("Runtime/Sharders/");

        /// <summary>変換後の本文を調べ、最初に見つけた、直せない照明を返します。</summary>
        /// <param name="patched">変換の結果。まだ書き出していない include の写しも、ここから読みます。</param>
        /// <param name="sourcePath">元のシェーダーの論理パス。</param>
        internal static bool TryFind(
            ShaderConversionResult patched, string sourcePath, IShaderFileSystem fs, out Finding finding)
        {
            finding = default;
            string text = patched?.Text;
            if (string.IsNullOrEmpty(text) ||
                !ShaderLabParser.TryParse(text, out ShaderLabDocument document, out _, out _))
                return false;

            var files = new FileReader(fs, patched.NestedIncludeSidecars);
            foreach (SubShaderNode subShader in document.Shader.SubShaders)
            {
                string pipeline = subShader.Tags?.Find("RenderPipeline");
                if (!string.IsNullOrWhiteSpace(pipeline) &&
                    !pipeline.StartsWith("Universal", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (PassNode pass in subShader.Passes)
                {
                    string lightMode = pass.LightMode ?? subShader.Tags?.Find("LightMode");
                    if (Array.Exists(s_ExemptLightModes, exempt =>
                            string.Equals(exempt, lightMode, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var program = new ProgramScan(files, sourcePath);
                    AddBlocks(program, text, document.Shader.IncludeBlocks);
                    AddBlocks(program, text, subShader.IncludeBlocks);
                    AddBlocks(program, text, pass.IncludeBlocks);
                    AddBlocks(program, text, pass.Programs);
                    if (!program.TryFindLighting(out string function, out string file)) continue;

                    finding = new Finding(pass.Label, function, file);
                    return true;
                }
            }

            return false;
        }

        private static void AddBlocks(ProgramScan program, string text, List<ProgramNode> blocks)
        {
            foreach (ProgramNode block in blocks)
                if (!block.IsCgFamily) program.Add(text, block.Body);
        }

        /// <summary>関数かマクロの本体、または入口に関係なく常に見る範囲です。</summary>
        private sealed class Body
        {
            internal string File;
            internal string Text;
            internal List<HlslToken> Tokens;
            internal int Start;
            internal int End;
        }

        /// <summary>1 ファイルから読み取った事実です。Pass の間で使い回します。</summary>
        private sealed class ScannedFile
        {
            internal readonly List<string> Includes = new List<string>();
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<KeyValuePair<string, Body>> Named = new List<KeyValuePair<string, Body>>();
            internal readonly List<Body> Always = new List<Body>();
        }

        private sealed class FileReader
        {
            internal readonly IShaderFileSystem Fs;
            private readonly Dictionary<string, string> _generated =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, ScannedFile> _scanned =
                new Dictionary<string, ScannedFile>(StringComparer.OrdinalIgnoreCase);

            internal FileReader(IShaderFileSystem fs, List<KeyValuePair<string, string>> sidecars)
            {
                Fs = fs;
                foreach (KeyValuePair<string, string> sidecar in sidecars) _generated[sidecar.Key] = sidecar.Value;
            }

            internal bool IsGenerated(string path) => _generated.ContainsKey(path);

            internal ScannedFile Read(string path)
            {
                if (_scanned.TryGetValue(path, out ScannedFile known)) return known;
                if (!_generated.TryGetValue(path, out string text)) text = Fs.ReadAllText(path);
                ScannedFile scanned = text == null ? null : Scan(text, new TextSpan(0, text.Length), path);
                _scanned[path] = scanned;
                return scanned;
            }
        }

        /// <summary>1 つの Pass のプログラムが読む全ファイルの、関数と呼び出しの対応です。</summary>
        private sealed class ProgramScan
        {
            private readonly FileReader _files;
            private readonly string _shaderPath;
            private readonly HashSet<string> _visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, List<Body>> _named =
                new Dictionary<string, List<Body>>(StringComparer.Ordinal);
            private readonly List<Body> _always = new List<Body>();
            private readonly HashSet<string> _entries = new HashSet<string>(StringComparer.Ordinal);
            private bool _projectsVertices;
            private bool _hasFork;

            internal ProgramScan(FileReader files, string shaderPath)
            {
                _files = files;
                _shaderPath = shaderPath;
            }

            internal void Add(string text, TextSpan span) =>
                Add(Scan(text, span, _shaderPath), HlslIncludeResolver.DirectoryOf(_shaderPath));

            private void Add(ScannedFile file, string directory)
            {
                if (file == null) return;
                foreach (string entry in file.Entries) _entries.Add(entry);
                foreach (KeyValuePair<string, Body> named in file.Named)
                {
                    if (!_named.TryGetValue(named.Key, out List<Body> bodies))
                        _named[named.Key] = bodies = new List<Body>();
                    bodies.Add(named.Value);
                }
                _always.AddRange(file.Always);
                foreach (string raw in file.Includes) AddInclude(raw, directory);
            }

            private void AddInclude(string raw, string directory)
            {
                string path = HlslIncludeResolver.Normalize(raw.Replace('\\', '/'));
                if (!_files.IsGenerated(path))
                {
                    // 写しは、書き出す前には実体がありません。場所で見分け、中は変換ずみなので読みません。
                    if (path.StartsWith(Omni.Converter.OmniGeneratedAssetPaths.UserHlslRoot.TrimEnd('/') + "/",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        _hasFork = true;
                        _projectsVertices = true;
                        return;
                    }
                    if (path.StartsWith(s_RuntimeShaderRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        _projectsVertices = true;
                        return;
                    }

                    IncludeKind kind = HlslIncludeResolver.Resolve(raw, directory, _files.Fs, out path);
                    if (kind != IncludeKind.Logical && kind != IncludeKind.Relative) return;
                }

                // URP のライブラリは関数の置き場です。呼ぶ側だけを見ます。
                if (Array.Exists(s_LibraryPrefixes, prefix =>
                        path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    return;
                if (!_visited.Add(path)) return;
                Add(_files.Read(path), HlslIncludeResolver.DirectoryOf(path));
            }

            internal bool TryFindLighting(out string function, out string file)
            {
                function = null;
                file = null;
                bool physical = false;
                var reached = new HashSet<string>(StringComparer.Ordinal);
                var pending = new Queue<Body>(_always);

                // 入口が読めた範囲に無いとき（写しの中、マクロで作る名前など）は、何が呼ばれるか分からないので全部を見ます。
                bool knowsEntries = _entries.Count > 0;
                foreach (string entry in _entries) knowsEntries &= _named.ContainsKey(entry);
                foreach (string name in knowsEntries ? (IEnumerable<string>)_entries : _named.Keys)
                    Reach(name, reached, pending);

                while (pending.Count > 0)
                {
                    Body body = pending.Dequeue();
                    for (int i = body.Start; i < body.End; i++)
                    {
                        if (body.Tokens[i].Kind != HlslTokenKind.Identifier) continue;
                        if (i > body.Start && body.Tokens[i - 1].Kind == HlslTokenKind.Dot) continue;
                        string name = body.Tokens[i].Span.Of(body.Text);
                        // 同じ名前を利用者が定義していれば、その中身で判断します。
                        if (_named.ContainsKey(name))
                        {
                            Reach(name, reached, pending);
                            continue;
                        }

                        bool called = i + 1 < body.End && body.Tokens[i + 1].Kind == HlslTokenKind.ParenOpen;
                        if (s_PhysicalPosition.Contains(name) || called && _hasFork && name == ForkInputData)
                            physical = true;
                        if (function != null || !IsLighting(body, i, name, called)) continue;
                        function = name;
                        file = body.File;
                    }
                }

                return function != null && !physical;
            }

            private bool IsLighting(Body body, int index, string name, bool called)
            {
                if (called && s_LightingEntries.Contains(name)) return true;
                if (!_projectsVertices) return false;
                if (s_PositionLightData.Contains(name)) return true;
                if (!called || !s_PositionLighting.Contains(name)) return false;
                return name != "GetMainLight" ||
                       index + 2 < body.End && body.Tokens[index + 2].Kind != HlslTokenKind.ParenClose;
            }

            private void Reach(string name, HashSet<string> reached, Queue<Body> pending)
            {
                if (!reached.Add(name)) return;
                foreach (Body body in _named[name]) pending.Enqueue(body);
            }
        }

        /// <summary>
        /// 関数とマクロの本体を名前ごとに分けます。プリプロセッサは評価せず、全部の分岐を含めます。
        /// 分岐で波かっこの数が合わず、関数の範囲を決められないファイルは、全体を常に見る範囲にします。
        /// </summary>
        private static ScannedFile Scan(string text, TextSpan span, string path)
        {
            var file = new ScannedFile();
            List<HlslToken> tokens = HlslLexer.Tokenize(text, span.Start, span.End);
            var functions = new List<KeyValuePair<string, Body>>();
            var structures = new List<Body>();
            var headerNames = new List<string>();
            int depth = 0;
            int parentheses = 0;
            int bodyStart = 0;
            bool balanced = true;
            for (int i = 0; i < tokens.Count; i++)
            {
                HlslToken token = tokens[i];
                switch (token.Kind)
                {
                    case HlslTokenKind.Directive:
                        ReadDirective(file, token, text, path);
                        break;
                    case HlslTokenKind.BraceOpen:
                        if (depth++ == 0) bodyStart = i + 1;
                        break;
                    case HlslTokenKind.BraceClose:
                        if (--depth < 0)
                        {
                            balanced = false;
                            depth = 0;
                        }
                        if (depth > 0) break;
                        var body = new Body { File = path, Text = text, Tokens = tokens, Start = bodyStart, End = i };
                        if (headerNames.Count == 0) structures.Add(body);
                        foreach (string name in headerNames)
                            functions.Add(new KeyValuePair<string, Body>(name, body));
                        headerNames.Clear();
                        parentheses = 0;
                        break;
                    case HlslTokenKind.ParenOpen:
                        if (depth == 0) parentheses++;
                        break;
                    case HlslTokenKind.ParenClose:
                        if (depth == 0) parentheses--;
                        break;
                    case HlslTokenKind.Semicolon:
                        if (depth == 0) headerNames.Clear();
                        break;
                    case HlslTokenKind.Identifier:
                        // 分岐で宣言だけが 2 つ並び、本体を共有する形もあるので、本体の前の名前は全部を結び付けます。
                        if (depth == 0 && parentheses == 0 && i + 1 < tokens.Count &&
                            tokens[i + 1].Kind == HlslTokenKind.ParenOpen)
                            headerNames.Add(token.Span.Of(text));
                        break;
                }
            }

            if (balanced && depth == 0)
            {
                file.Named.AddRange(functions);
                file.Always.AddRange(structures);
            }
            else
            {
                file.Always.Add(new Body { File = path, Text = text, Tokens = tokens, Start = 0, End = tokens.Count });
            }
            return file;
        }

        private static void ReadDirective(ScannedFile file, HlslToken token, string text, string path)
        {
            string line = token.Span.Of(text);
            switch (token.DirectiveKind)
            {
                case HlslDirectiveKind.Include:
                    int open = line.IndexOf('"');
                    int close = open < 0 ? -1 : line.IndexOf('"', open + 1);
                    if (close > open) file.Includes.Add(line.Substring(open + 1, close - open - 1));
                    break;
                case HlslDirectiveKind.Pragma:
                    Match entry = s_EntryPragma.Match(line);
                    if (entry.Success) file.Entries.Add(entry.Groups["name"].Value);
                    break;
                case HlslDirectiveKind.Define:
                    Match define = s_Define.Match(line);
                    if (!define.Success) break;
                    List<HlslToken> tokens = HlslLexer.Tokenize(
                        text, token.Span.Start + define.Length, token.Span.End);
                    file.Named.Add(new KeyValuePair<string, Body>(define.Groups["name"].Value,
                        new Body { File = path, Text = text, Tokens = tokens, Start = 0, End = tokens.Count }));
                    break;
            }
        }
    }
}
