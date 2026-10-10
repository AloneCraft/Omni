using System;
using System.Collections.Generic;
using Omni.Converter.Guarantees;
using Omni.Editor.Manager.Hlsl;
using Omni.Localization;
using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// ShaderLab の元・出力が include するファイルの閉包を、変換保証の指紋のために集めます。
    /// <para>
    /// 変換器と同じ解決規則（<see cref="HlslIncludeResolver"/>）で辿り、条件付きの include も全ての分岐を含めます。
    /// どの variant が使われても、入力の違いを指紋が見落とさないためです。解決できない include と
    /// エンジンの include は失敗にせず、生のパスを記録します（PS5 のような未導入プラットフォームの分岐があるため）。
    /// </para>
    /// <para>
    /// Converter は Manager を参照できないので、ドメインの読み込み時にここから登録します。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniShaderLabClosureCollector
    {
        // ガードの判定は使わないので、どのファイルにも現れない名前を渡します。
        internal const string NoGuardMacro = "OMNI_FP_NO_GUARD";
        internal const int MaxFiles = 4000;

        private static readonly string[] s_NoHookSymbols = new string[0];

        static OmniShaderLabClosureCollector()
        {
            OmniSourceFingerprints.RegisterShaderLabClosure(Collect);
        }

        internal static bool Collect(string assetPath, ICollection<string> logicalPaths,
            ICollection<string> engineIncludes, ICollection<string> unresolvedIncludes, out string error)
        {
            return Collect(new UnityShaderFileSystem(), assetPath, logicalPaths, engineIncludes,
                unresolvedIncludes, out error);
        }

        internal static bool Collect(IShaderFileSystem fs, string assetPath, ICollection<string> logicalPaths,
            ICollection<string> engineIncludes, ICollection<string> unresolvedIncludes, out string error)
        {
            if (fs == null) throw new ArgumentNullException(nameof(fs));
            if (logicalPaths == null) throw new ArgumentNullException(nameof(logicalPaths));
            if (engineIncludes == null) throw new ArgumentNullException(nameof(engineIncludes));
            if (unresolvedIncludes == null) throw new ArgumentNullException(nameof(unresolvedIncludes));

            error = null;
            if (string.IsNullOrEmpty(assetPath))
            {
                error = OmniL10n.Tr("Fingerprint input path is empty.");
                return false;
            }

            string root = HlslIncludeResolver.Normalize(assetPath.Replace('\\', '/'));
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
            var engineSeen = new HashSet<string>(StringComparer.Ordinal);
            var unresolvedSeen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                string current = pending.Pop();
                string text = fs.ReadAllText(current);
                if (text == null)
                {
                    error = OmniL10n.Tr("Cannot read include file: {0}", current);
                    return false;
                }

                HlslScanResult scan = HlslDirectiveScanner.Scan(text, 0, text.Length, NoGuardMacro, s_NoHookSymbols);
                string directory = HlslIncludeResolver.DirectoryOf(current);
                foreach (HlslInclude include in scan.Includes)
                {
                    IncludeKind kind = HlslIncludeResolver.Resolve(include.RawPath, directory, fs, out string logical);
                    switch (kind)
                    {
                        case IncludeKind.EngineBuiltin:
                            if (engineSeen.Add(include.RawPath)) engineIncludes.Add(include.RawPath);
                            break;
                        case IncludeKind.Unresolved:
                            if (unresolvedSeen.Add(include.RawPath)) unresolvedIncludes.Add(include.RawPath);
                            break;
                        default:
                            if (!visited.Add(logical)) break;
                            if (visited.Count > MaxFiles)
                            {
                                error = OmniL10n.Tr("Include closure of {1} exceeds {0} files.", MaxFiles, root);
                                return false;
                            }
                            logicalPaths.Add(logical);
                            pending.Push(logical);
                            break;
                    }
                }
            }

            return true;
        }
    }
}
