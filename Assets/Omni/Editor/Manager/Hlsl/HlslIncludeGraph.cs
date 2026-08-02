using System;
using System.Collections.Generic;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>1 ファイルとその include 閉包について判明した事実です。</summary>
    internal readonly struct FileFacts
    {
        /// <summary>
        /// <b>無条件 include のみ</b>を辿った閉包が、ガードマクロを無条件に定義するか。
        /// 早まって「ガードが立っている」と主張しないための、保守側に倒した判定です。
        /// </summary>
        internal readonly bool DefinesGuard;

        /// <summary>
        /// <b>全分岐</b>を辿った閉包のどこかで乗っ取り対象を呼んでいるか。
        /// 呼び出し元を取りこぼさないための、逆向きに保守的な判定です。
        /// </summary>
        internal readonly bool ReferencesHook;

        /// <summary>乗っ取り対象の <c>#define</c> / <c>#undef</c> が閉包内にあるか。</summary>
        internal readonly bool RedefinesHook;

        /// <summary>閉包が URP パッケージへ到達するか。非 URP パスを無言で外すのに使います。</summary>
        internal readonly bool ReachesPipelinePackage;

        /// <summary>
        /// 閉包がフルスクリーン描画（ポストプロセス・Blit）の目印ヘッダへ到達するか。
        /// 真ならワープ対象外です。
        /// </summary>
        internal readonly bool ReachesFullscreenMarker;

        /// <summary>
        /// <b>無条件辺だけを辿った</b>閉包を全部読めたか。false なら判断を保留（fail-closed）します。
        /// <para>
        /// 条件付き include が解決できないのは正常なので、ここには数えません。URP の
        /// <c>Common.hlsl</c> は <c>#if defined(SHADER_API_PSSL)</c> の中で
        /// <c>Packages/com.unity.render-pipelines.ps5/…/PSSL.hlsl</c> を include しており、
        /// PS5 パッケージを入れていない環境では当然解決できません。これを不完全扱いにすると
        /// URP のほぼ全シェーダーが注入対象から外れます。
        /// </para>
        /// <para>
        /// 安全性の根拠: ガード判定はそもそも無条件辺しか辿りません。呼び出し判定は
        /// 取りこぼす可能性が残りますが、この形の未解決 include はプラットフォーム API
        /// ヘッダ（組み込み関数とマクロの定義）であり、乗っ取り対象を呼びません。
        /// </para>
        /// </summary>
        internal readonly bool Complete;

        internal FileFacts(bool definesGuard, bool referencesHook, bool redefinesHook,
                           bool reachesPipelinePackage, bool reachesFullscreenMarker, bool complete)
        {
            DefinesGuard = definesGuard;
            ReferencesHook = referencesHook;
            RedefinesHook = redefinesHook;
            ReachesPipelinePackage = reachesPipelinePackage;
            ReachesFullscreenMarker = reachesFullscreenMarker;
            Complete = complete;
        }

        internal static readonly FileFacts Neutral =
            new FileFacts(false, false, false, false, false, true);
    }

    /// <summary>
    /// <c>#include</c> の有向グラフ上で、2 つの真偽値だけを求めるものです。
    /// <para>
    /// これが「HLSL の AST が要らない」ことの核心です。マクロ乗っ取り方式では
    /// 頂点関数の本体を書き換えないため、必要な判断は「どの include がガードを確定させるか」
    /// 「どの include が乗っ取り対象を呼ぶか」の 2 点に尽きます。HLSL の式・型・
    /// 関数本体を解釈する必要は一度も生じません。
    /// </para>
    /// </summary>
    internal sealed class HlslIncludeGraph
    {
        /// <summary>暴走防止の上限。壊れた（または巨大すぎる）入力で固まらないようにします。</summary>
        private const int MaxNodes = 4000;
        private const int MaxTotalChars = 16 * 1024 * 1024;

        private readonly IShaderFileSystem _fs;
        private readonly string _guardMacro;
        private readonly IReadOnlyList<string> _hookSymbols;
        private readonly string[] _pipelinePackagePrefixes;
        private readonly string[] _fullscreenMarkers;

        private readonly Dictionary<string, FileFacts> _cache =
            new Dictionary<string, FileFacts>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _inProgress =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private int _nodes;
        private long _chars;

        /// <summary>解決できなかった include の生パス（診断に使います）。</summary>
        internal readonly List<string> Unresolved = new List<string>();

        internal HlslIncludeGraph(IShaderFileSystem fs, string guardMacro,
                                  IReadOnlyList<string> hookSymbols,
                                  string[] pipelinePackagePrefixes,
                                  string[] fullscreenMarkers = null)
        {
            _fs = fs;
            _guardMacro = guardMacro;
            _hookSymbols = hookSymbols;
            _pipelinePackagePrefixes = pipelinePackagePrefixes;
            _fullscreenMarkers = fullscreenMarkers ?? new string[0];
        }

        /// <summary>キャッシュを捨てます。アセットが変わったときに呼びます。</summary>
        internal void Invalidate()
        {
            _cache.Clear();
            _inProgress.Clear();
            Unresolved.Clear();
            _nodes = 0;
            _chars = 0;
        }

        /// <summary>1 本の <c>#include</c> が指す先の事実を求めます。</summary>
        internal FileFacts FactsForInclude(string rawPath, string includingFileDir)
        {
            string logical;
            IncludeKind kind = HlslIncludeResolver.Resolve(rawPath, includingFileDir, _fs, out logical);

            switch (kind)
            {
                case IncludeKind.EngineBuiltin:
                    // 中身を読まずに中立で打ち切ります。ビルトインパイプラインの
                    // ヘッダは URP のガードも乗っ取り対象も持ちません。
                    return FileFacts.Neutral;

                case IncludeKind.Unresolved:
                    if (!Unresolved.Contains(rawPath)) Unresolved.Add(rawPath);
                    return new FileFacts(false, false, false, false, false, complete: false);

                default:
                    return FactsForFile(logical);
            }
        }

        /// <summary>1 ファイル（とその閉包）の事実を求めます。メモ化・循環安全・上限つき。</summary>
        internal FileFacts FactsForFile(string logicalPath)
        {
            if (string.IsNullOrEmpty(logicalPath))
                return new FileFacts(false, false, false, false, false, complete: false);

            FileFacts cached;
            if (_cache.TryGetValue(logicalPath, out cached)) return cached;

            // 循環。ヘッダガードにより実際の再 include は no-op なので、
            // 中立値で打ち切るのが正しい近似です。
            if (_inProgress.Contains(logicalPath)) return FileFacts.Neutral;

            if (_nodes >= MaxNodes || _chars >= MaxTotalChars)
                return new FileFacts(false, false, false, false, false, complete: false);

            string text = _fs.ReadAllText(logicalPath);
            if (text == null)
            {
                var missing = new FileFacts(false, false, false, false, false, complete: false);
                _cache[logicalPath] = missing;
                return missing;
            }

            _nodes++;
            _chars += text.Length;
            _inProgress.Add(logicalPath);
            try
            {
                HlslScanResult scan = HlslDirectiveScanner.Scan(
                    text, 0, text.Length, _guardMacro, _hookSymbols);

                bool definesGuard = scan.DefinesGuardUnconditional;
                bool referencesHook = scan.HasHookRef;
                bool redefinesHook = scan.HookMacroEvents.Count > 0;
                bool reachesPipeline = IsPipelinePackagePath(logicalPath);
                bool reachesFullscreen = IsFullscreenMarker(logicalPath);
                bool complete = true;

                string dir = HlslIncludeResolver.DirectoryOf(logicalPath);

                foreach (HlslInclude inc in scan.Includes)
                {
                    FileFacts child = FactsForInclude(inc.RawPath, dir);

                    // ガード判定は「無条件辺のみ」。条件付き include の先で
                    // 立つガードは、立たない variant があり得るので数えません。
                    if (inc.Unconditional && child.DefinesGuard) definesGuard = true;

                    // 呼び出し判定と競合判定は「全分岐の和」。取りこぼすと
                    // 挿入位置が呼び出しより後ろになってしまいます。
                    if (child.ReferencesHook) referencesHook = true;
                    if (child.RedefinesHook) redefinesHook = true;
                    if (child.ReachesPipelinePackage) reachesPipeline = true;
                    if (child.ReachesFullscreenMarker) reachesFullscreen = true;

                    // 不完全さも無条件辺からのみ伝播させます（上の Complete のコメント参照）。
                    if (inc.Unconditional && !child.Complete) complete = false;
                }

                var facts = new FileFacts(definesGuard, referencesHook, redefinesHook,
                                          reachesPipeline, reachesFullscreen, complete);
                _cache[logicalPath] = facts;
                return facts;
            }
            finally
            {
                _inProgress.Remove(logicalPath);
            }
        }

        private bool IsPipelinePackagePath(string logicalPath)
        {
            if (_pipelinePackagePrefixes == null) return false;
            for (int i = 0; i < _pipelinePackagePrefixes.Length; i++)
                if (logicalPath.StartsWith(_pipelinePackagePrefixes[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private bool IsFullscreenMarker(string logicalPath)
        {
            for (int i = 0; i < _fullscreenMarkers.Length; i++)
                if (string.Equals(logicalPath, _fullscreenMarkers[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }
}
