using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Localization;
using UnityEditor;

namespace Omni.Converter.Guarantees
{
    /// <summary>
    /// Shader Graph と VFX の変換器が読む、パッケージの雛形の組です。
    /// 生成器の C# は重いので含めません（必要になったら IncludeGeneratorSources として足す拡張点です）。
    /// </summary>
    public static class OmniTemplateSets
    {
        public const string ShaderGraph17_6 = "sg-17_6";
        public const string Vfx17_6 = "vfx-17_6";

        private const string ShaderGraphPackage = "Packages/com.unity.shadergraph/";
        private const string UrpPackage = "Packages/com.unity.render-pipelines.universal/";
        private const string CorePackage = "Packages/com.unity.render-pipelines.core/";
        private const string VfxPackage = "Packages/com.unity.visualeffectgraph/";

        private static readonly string[] s_ShaderGraphRoots =
        {
            ShaderGraphPackage + "ShaderGraphLibrary",
            ShaderGraphPackage + "Editor/Generation/Templates",
            UrpPackage + "Editor/ShaderGraph",
            UrpPackage + "ShaderLibrary",
            CorePackage + "ShaderLibrary",
        };

        private static readonly string[] s_ShaderGraphExtensions = { ".hlsl", ".cginc", ".template", ".shadersubgraph" };

        // VFX の出力は URP と core の ShaderLibrary も include するので、組に含めます（含めないと偽の保証になります）。
        private static readonly string[] s_VfxRoots =
        {
            VfxPackage + "Shaders",
            UrpPackage + "Editor/VFXGraph/Shaders",
            UrpPackage + "ShaderLibrary",
            CorePackage + "ShaderLibrary",
        };

        private static readonly string[] s_VfxExtensions = { ".hlsl", ".cginc", ".template", ".compute", ".shader" };

        public static bool TryGetDefinition(string id, out IReadOnlyList<string> roots, out IReadOnlyList<string> extensions)
        {
            switch (id)
            {
                case ShaderGraph17_6:
                    roots = s_ShaderGraphRoots;
                    extensions = s_ShaderGraphExtensions;
                    return true;
                case Vfx17_6:
                    roots = s_VfxRoots;
                    extensions = s_VfxExtensions;
                    return true;
                default:
                    roots = null;
                    extensions = null;
                    return false;
            }
        }
    }

    /// <summary>
    /// 変換の元・出力の指紋を、決まった式（統合仕様 C 節）で取ります。
    /// ShaderLab の include の閉包は Omni.Manager の HLSL 解析が辿るので、Manager が起動時に
    /// <see cref="RegisterShaderLabClosure"/> で登録します（Converter は Manager を参照できないため）。
    /// </summary>
    public static class OmniSourceFingerprints
    {
        internal delegate bool ShaderLabClosure(string assetPath, ICollection<string> logicalPaths,
            ICollection<string> engineIncludes, ICollection<string> unresolvedIncludes, out string error);

        private const string ShaderLabKind = "urp-shaderlab";
        private const string ShaderGraphKind = "shadergraph";
        private const string VfxKind = "vfx";
        internal const string VfxHookAttribute = "hook=onCompileResource+onEarlyGetAuthoringCompileData";

        private static readonly HashSet<string> s_GraphDependencyExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".shadergraph", ".shadersubgraph", ".hlsl", ".cginc", ".hlslinc", ".shader", ".compute", ".template",
            };

        private static readonly Regex s_VfxOutputType = new Regex(
            @"^\s*m_EditorClassIdentifier:\s*[^\s:]*::(UnityEditor\.VFX(?:\.URP)?\.\w+Output)\s*$",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private const string VfxSubOutputType = "UnityEditor.VFX.URP.VFXURPSubOutput";

        private static ShaderLabClosure s_ShaderLabClosure;
        private static readonly Dictionary<string, OmniFingerprint> s_TemplateSets =
            new Dictionary<string, OmniFingerprint>(StringComparer.Ordinal);

        internal static void RegisterShaderLabClosure(ShaderLabClosure closure)
        {
            s_ShaderLabClosure = closure;
        }

        public static bool TryShaderLabSource(IReadOnlyList<string> unitSources, out OmniFingerprint fp, out string error,
            bool projectAssets = false)
        {
            fp = null;
            var entries = new List<OmniFingerprintEntry>();
            if (!TryAddShaderLabUnit(unitSources, false, entries, out error, projectAssets)) return false;
            return OmniFingerprint.TryCompose("source", ShaderLabKind, entries, out fp, out error);
        }

        public static bool TryShaderLabOutput(IReadOnlyList<string> unitOutputs, string outputFormat, out OmniFingerprint fp, out string error,
            bool projectAssets = false)
        {
            fp = null;
            var entries = new List<OmniFingerprintEntry>();
            if (!TryAddFormat(outputFormat, entries, out error)) return false;
            if (!TryAddShaderLabUnit(unitOutputs, true, entries, out error, projectAssets)) return false;
            return OmniFingerprint.TryCompose("output", ShaderLabKind, entries, out fp, out error);
        }

        public static bool TryGraphSource(string graphPath, string templateSetId, out OmniFingerprint fp, out string error,
            bool projectAssets = false)
        {
            fp = null;
            if (string.IsNullOrEmpty(graphPath))
            {
                error = OmniL10n.Tr("Fingerprint input path is empty.");
                return false;
            }

            string graph = graphPath.Replace('\\', '/');
            string baseDir = projectAssets ? null : DirectoryOf(graph);
            var entries = new List<OmniFingerprintEntry>();
            if (!TryAddAssetFile(graph, baseDir, false, entries, out error, projectAssets)) return false;

            foreach (string dependency in AssetDatabase.GetDependencies(graph, true))
            {
                string path = dependency.Replace('\\', '/');
                if (string.Equals(path, graph, StringComparison.Ordinal)) continue;
                // 画像などの依存は変換器が読まないので数えません。
                if (!s_GraphDependencyExtensions.Contains(Path.GetExtension(path))) continue;
                if (!TryAddClosureFile(path, baseDir, entries, out error, projectAssets)) return false;
            }

            if (!TryTemplateSet(templateSetId, out OmniFingerprint templates, out error)) return false;
            entries.AddRange(templates.Entries);
            return OmniFingerprint.TryCompose("source", ShaderGraphKind, entries, out fp, out error);
        }

        public static bool TryGraphOutput(string generatedGraphPath, string outputFormat, out OmniFingerprint fp, out string error,
            bool projectAssets = false)
        {
            fp = null;
            var entries = new List<OmniFingerprintEntry>();
            if (!TryAddFormat(outputFormat, entries, out error)) return false;
            if (!TryAddAssetFile(generatedGraphPath, null, true, entries, out error, projectAssets)) return false;
            return OmniFingerprint.TryCompose("output", ShaderGraphKind, entries, out fp, out error);
        }

        public static bool TryTemplateSet(string templateSetId, out OmniFingerprint fp, out string error)
        {
            fp = null;
            error = null;
            if (templateSetId != null && s_TemplateSets.TryGetValue(templateSetId, out fp)) return true;

            if (!OmniTemplateSets.TryGetDefinition(templateSetId, out IReadOnlyList<string> roots,
                    out IReadOnlyList<string> extensions))
            {
                error = OmniL10n.Tr("Unknown template set: {0}", templateSetId);
                return false;
            }

            var allowed = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
            var entries = new List<OmniFingerprintEntry>();
            foreach (string root in roots)
            {
                if (!TryResolvePackageDirectory(root, out string directory, out error)) return false;

                string[] files;
                try
                {
                    files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    error = OmniL10n.Tr("Cannot read {0}: {1}", root, exception.Message);
                    return false;
                }

                string prefix = directory.Replace('\\', '/').TrimEnd('/') + "/";
                foreach (string file in files)
                {
                    if (!allowed.Contains(Path.GetExtension(file))) continue;
                    string full = file.Replace('\\', '/');
                    if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        error = OmniL10n.Tr("File is outside its fingerprint root: {0}", file);
                        return false;
                    }

                    string key = root + "/" + full.Substring(prefix.Length);
                    if (!OmniFingerprintText.TryHashFile(file, false, out string hash, out error)) return false;
                    entries.Add(new OmniFingerprintEntry(OmniFingerprintEntryKind.File, key, hash));
                }
            }

            if (!OmniFingerprint.TryCompose("templates", templateSetId, entries, out fp, out error)) return false;
            // パッケージが変わるとドメインが読み直されるので、ドメインに1回で足ります。失敗は覚えません。
            s_TemplateSets[templateSetId] = fp;
            return true;
        }

        public static bool TryVfxSource(string templateSetId, int patchSchema, out OmniFingerprint fp, out string error)
        {
            fp = null;
            if (!TryTemplateSet(templateSetId, out OmniFingerprint templates, out error)) return false;
            var entries = new List<OmniFingerprintEntry>(templates.Entries)
            {
                Attribute("patch-schema=" + patchSchema.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            };
            return OmniFingerprint.TryCompose("source", VfxKind, entries, out fp, out error);
        }

        public static OmniFingerprint VfxOutput(int patchSchema)
        {
            var entries = new[]
            {
                Attribute("format=vfx-patch-schema=" +
                    patchSchema.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                Attribute(RadialVfxImportHook.UsesImportOnlyContract
                    ? "hook=onCompileResource;authoring=separate-vfx17.7" : VfxHookAttribute),
            };
            if (!OmniFingerprint.TryCompose("output", VfxKind, entries, out OmniFingerprint fp, out string error))
                throw new InvalidOperationException(error);
            return fp;
        }

        public static bool TryVfxOutputTypes(string vfxAssetPath, out IReadOnlyList<string> outputTypes, out string error)
        {
            outputTypes = null;
            error = null;
            string full = string.IsNullOrEmpty(vfxAssetPath) ? null : UnityAssetPathResolver.GetFullPath(vfxAssetPath);
            if (full == null || !File.Exists(full))
            {
                error = OmniL10n.Tr("File not found: {0}", vfxAssetPath);
                return false;
            }

            try
            {
                outputTypes = ParseVfxOutputTypes(File.ReadAllText(full, Encoding.UTF8));
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = OmniL10n.Tr("Cannot read {0}: {1}", vfxAssetPath, exception.Message);
                return false;
            }
        }

        /// <summary>
        /// .vfx の本文から出力の種類を拾います。URP の SubOutput はどの出力にも付く設定の部品なので数えません。
        /// </summary>
        internal static IReadOnlyList<string> ParseVfxOutputTypes(string vfxText)
        {
            var types = new SortedSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(vfxText))
            {
                foreach (Match match in s_VfxOutputType.Matches(OmniFingerprintText.Normalize(vfxText)))
                {
                    string type = match.Groups[1].Value;
                    if (!string.Equals(type, VfxSubOutputType, StringComparison.Ordinal)) types.Add(type);
                }
            }
            return new List<string>(types).AsReadOnly();
        }

        internal static void ClearCachesForTests()
        {
            s_TemplateSets.Clear();
            OmniFingerprintText.ClearCacheForTests();
        }

        private static bool TryAddShaderLabUnit(IReadOnlyList<string> unitPaths, bool output,
            List<OmniFingerprintEntry> entries, out string error, bool projectAssets = false)
        {
            error = null;
            if (unitPaths == null || unitPaths.Count == 0)
            {
                error = OmniL10n.Tr("ShaderLab unit is empty.");
                return false;
            }

            ShaderLabClosure closure = s_ShaderLabClosure;
            if (closure == null)
            {
                error = OmniL10n.Tr("ShaderLab include closure collector is not registered.");
                return false;
            }

            foreach (string unitPath in unitPaths)
            {
                if (string.IsNullOrEmpty(unitPath))
                {
                    error = OmniL10n.Tr("Fingerprint input path is empty.");
                    return false;
                }

                string path = unitPath.Replace('\\', '/');
                // 出力は本体の根を本文へ書くので、根を置き換えてから取ります。元は置き換えません。
                if (!TryAddAssetFile(path, null, output, entries, out error, projectAssets)) return false;

                var logicalPaths = new List<string>();
                var engineIncludes = new List<string>();
                var unresolvedIncludes = new List<string>();
                if (!closure(path, logicalPaths, engineIncludes, unresolvedIncludes, out error))
                {
                    error = OmniL10n.Tr("ShaderLab include closure failed for {0}: {1}", path, error);
                    return false;
                }

                foreach (string logical in logicalPaths)
                    if (!TryAddClosureFile(logical, null, entries, out error, projectAssets)) return false;
                foreach (string raw in engineIncludes)
                    entries.Add(new OmniFingerprintEntry(OmniFingerprintEntryKind.Engine, raw, null));
                foreach (string raw in unresolvedIncludes)
                    entries.Add(new OmniFingerprintEntry(OmniFingerprintEntryKind.Unresolved, raw, null));
            }

            return true;
        }

        /// <summary>
        /// 閉包のファイルを足します。本体（omni:）のファイルは元と出力に入れず約束の版だけに入れるので、ここでは飛ばします。
        /// 生成物（Assets/Radial/）は本体の根を本文へ書くので、根を置き換えて取ります。
        /// </summary>
        private static bool TryAddClosureFile(string assetPath, string baseDir, List<OmniFingerprintEntry> entries,
            out string error, bool projectAssets = false)
        {
            if (!OmniLogicalKey.TryFromAssetPath(assetPath, baseDir, projectAssets, out string key, out error)) return false;
            if (key.StartsWith(OmniLogicalKey.OmniPrefix, StringComparison.Ordinal)) return true;
            bool replaceRoot = key.StartsWith(OmniLogicalKey.GeneratedPrefix, StringComparison.Ordinal);
            return TryAddHashedFile(assetPath, key, replaceRoot, entries, out error);
        }

        private static bool TryAddAssetFile(string assetPath, string baseDir, bool replaceOmniRoot,
            List<OmniFingerprintEntry> entries, out string error, bool projectAssets = false)
        {
            if (!OmniLogicalKey.TryFromAssetPath(assetPath, baseDir, projectAssets, out string key, out error)) return false;
            return TryAddHashedFile(assetPath, key, replaceOmniRoot, entries, out error);
        }

        private static bool TryAddHashedFile(string assetPath, string key, bool replaceOmniRoot,
            List<OmniFingerprintEntry> entries, out string error)
        {
            string full = UnityAssetPathResolver.GetFullPath(assetPath);
            if (full == null)
            {
                error = OmniL10n.Tr("File not found: {0}", assetPath);
                return false;
            }

            if (!OmniFingerprintText.TryHashFile(full, replaceOmniRoot, out string hash, out error)) return false;
            entries.Add(new OmniFingerprintEntry(OmniFingerprintEntryKind.File, key, hash));
            return true;
        }

        private static bool TryAddFormat(string outputFormat, List<OmniFingerprintEntry> entries, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(outputFormat))
            {
                error = OmniL10n.Tr("Output format is empty.");
                return false;
            }
            entries.Add(Attribute("format=" + outputFormat));
            return true;
        }

        private static bool TryResolvePackageDirectory(string logicalRoot, out string directory, out string error)
        {
            directory = null;
            error = null;
            UnityEditor.PackageManager.PackageInfo info =
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath(logicalRoot);
            if (info == null || string.IsNullOrEmpty(info.resolvedPath))
            {
                error = OmniL10n.Tr("Fingerprint folder is missing: {0}", logicalRoot);
                return false;
            }

            string rest = logicalRoot.Substring("Packages/".Length);
            int slash = rest.IndexOf('/');
            directory = slash < 0
                ? info.resolvedPath
                : Path.Combine(info.resolvedPath, rest.Substring(slash + 1).Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(directory))
            {
                error = OmniL10n.Tr("Fingerprint folder is missing: {0}", logicalRoot);
                directory = null;
                return false;
            }
            return true;
        }

        private static OmniFingerprintEntry Attribute(string keyValue)
        {
            return new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, keyValue, null);
        }

        private static string DirectoryOf(string assetPath)
        {
            int slash = assetPath.LastIndexOf('/');
            return slash < 0 ? null : assetPath.Substring(0, slash);
        }
    }
}
