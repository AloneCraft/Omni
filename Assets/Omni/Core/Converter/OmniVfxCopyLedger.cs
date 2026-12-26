using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>対数用の VFX の写しの状態です。</summary>
    internal enum OmniVfxCopyState
    {
        /// <summary>写しがありません。</summary>
        Missing,
        /// <summary>元の VFX と、今の Omni・VFX Graph に合っています。</summary>
        Current,
        /// <summary>中身は合っていますが、まだ検査（<see cref="OmniVfxCopyInspector"/>）に通っていません。</summary>
        Unverified,
        /// <summary>元の VFX、使っている Shader Graph、足す HLSL、版のどれかが変わりました。作り直せます。</summary>
        Stale,
        /// <summary>写しが直接書き換えられています。上書きせずに止めます。</summary>
        Edited,
        /// <summary>写しの場所に、Omni が作っていないファイルがあります。</summary>
        Foreign,
        /// <summary>元の VFX に、写しを作れない部分があります。</summary>
        Unsupported,
    }

    /// <summary>
    /// 対数用の VFX の写し（<c>.vfx</c>）と、その写しが使う Shader Graph の写しの、置き場所・GUID・印を決めます。
    /// <para>
    /// GUID は元の資産の GUID から計算します。<c>Assets/Radial</c> を消して作り直しても、別の PC で作っても同じです。
    /// <see cref="OmniGuidManifest"/> には書きません。あの台帳は「同じ元の生成物は 1 つ」を前提に、元が同じ生成物を移動させるので、
    /// 同じ Shader Graph の Mesh 用の変換物と取り違えるためです。
    /// </para>
    /// <para>
    /// 印は写しの <c>.meta</c> の userData に書きます。元の GUID、作った時の環境（<see cref="Environment"/>）、書いた中身の hash です。
    /// 中身の hash が今のファイルと違えば、写しが直接書き換えられたと分かります。
    /// </para>
    /// </summary>
    internal static class OmniVfxCopyLedger
    {
        private const string StampName = "omni-vfx-copy";
        private static readonly string[] s_Packages =
        {
            "com.unity.visualeffectgraph", "com.unity.shadergraph", "com.unity.render-pipelines.universal",
        };
        private static readonly string[] s_EntryPoints =
        {
            "OmniVfxCopyBlock.hlsl", "OmniVfxCopyBlockDecal.hlsl", "OmniVfxSceneEye.hlsl",
        };
        private static readonly Regex s_Include = new Regex(
            "^\\s*#\\s*include(?:_with_pragmas)?\\s+\"([^\"]+)\"", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        private static readonly Regex s_MetaGuid = new Regex("^guid: [0-9a-f]{32}$", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        private static readonly Regex s_MetaUserData = new Regex("^  userData:.*$", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        private static readonly Regex s_MetaBundle = new Regex(
            "^  (assetBundleName|assetBundleVariant):.*$", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        private static readonly Regex s_MetaTemplate = new Regex("^  useAsTemplate: 1$", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        private static readonly Regex s_MetaLabels = new Regex("^labels:\n(?:- .*\n)+", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        private static readonly Regex s_ResourcesFolder = new Regex(
            "(?<=/)(Resources(?:_Omni)*)(?=/)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static string s_Environment;

        internal readonly struct Stamp
        {
            public readonly string SourceGuid, Environment, Output;

            public Stamp(string sourceGuid, string environment, string output)
            {
                SourceGuid = sourceGuid;
                Environment = environment;
                Output = output;
            }

            public override string ToString() => StampName + ";" + SourceGuid + ";" + Environment + ";" + Output;
        }

        /// <summary>元の資産のパスから、写しのパスを決めます（純関数）。</summary>
        internal static string GetCopyPath(string sourcePath)
        {
            string copyPath;
            if (RadialVfxUsage.IsVfxPath(sourcePath)) copyPath = RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            else if (sourcePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                copyPath = OmniGeneratedAssetPaths.VfxGraphRoot + "/Project/" + sourcePath.Substring("Assets/".Length);
            else if (sourcePath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                copyPath = OmniGeneratedAssetPaths.VfxGraphRoot + "/" + sourcePath;
            else throw new ArgumentException("Not a project asset path: " + sourcePath, nameof(sourcePath));
            // 写しの側に Resources フォルダーを作ると、Resources.LoadAll が元と写しの両方を返し、標準だけの Player にも写しが入ります。
            // 名前を変えて避けます。もとからこの形の名前にも 1 つ足すので、違う元が同じ写しのパスになることはありません。
            return s_ResourcesFolder.Replace(copyPath, "$1_Omni");
        }

        /// <summary>対数用の写しの置き場所にある VFX か、VFX 用の Shader Graph の写しか（純関数）。</summary>
        internal static bool IsCopyPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            path = path.Replace('\\', '/');
            return path.StartsWith(OmniGeneratedAssetPaths.VfxGraphRoot + "/", StringComparison.OrdinalIgnoreCase) ||
                (RadialVfxUsage.IsVfxPath(path) &&
                 path.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 写しなら元の資産のパスを、写しでなければそのままのパスを返します。元が見つからない写しは、写しのパスのまま返します。
        /// </summary>
        internal static string ToSourcePath(string path)
        {
            if (!IsCopyPath(path) || !TryReadStamp(path, out Stamp stamp)) return path;
            return FindSource(stamp) ?? path;
        }

        /// <summary>印に書かれた元の資産のパスです。消えていれば null です。</summary>
        internal static string FindSource(Stamp stamp)
        {
            // 消えた資産のパスを、GUIDToAssetPath がしばらく返すことがあるので、ファイルも確かめます。
            string path = AssetDatabase.GUIDToAssetPath(stamp.SourceGuid);
            return string.IsNullOrEmpty(path) || !File.Exists(UnityAssetPathResolver.GetFullPath(path)) ? null : path;
        }

        /// <summary>元の GUID から、写しの GUID を計算します（純関数）。</summary>
        internal static string GetCopyGuid(string sourceGuid) => Hash(StampName + "|" + sourceGuid);

        internal static string Hash(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(new UTF8Encoding(false).GetBytes(text));
                return BitConverter.ToString(bytes, 0, 16).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>
        /// 写しの元のほかに、写しの出来上がりを決めるものの hash です。写しを作るコードの版、足す HLSL（読み込むものを含む）、
        /// Unity・VFX Graph・Shader Graph・URP の版から作ります。
        /// </summary>
        internal static string Environment
        {
            get
            {
                if (s_Environment != null) return s_Environment;
                var inputs = new StringBuilder("builder=" + OmniVfxCopyBuilder.Version + "\nunity=" + Application.unityVersion + "\n");
                foreach (string package in s_Packages)
                    inputs.Append(package).Append('=')
                        .Append(UnityEditor.PackageManager.PackageInfo.FindForPackageName(package)?.version).Append('\n');
                s_Environment = Hash(inputs + DescribeIncludes(OmniProductPaths.CombineAbsolute("Runtime/Sharders")));
                return s_Environment;
            }
        }

        /// <summary>足す HLSL が変わったときに呼びます。</summary>
        internal static void InvalidateEnvironment() => s_Environment = null;

        /// <summary>入口の HLSL から読み込まれる、同じフォルダーの下の HLSL を全部たどります。</summary>
        private static string DescribeIncludes(string folder)
        {
            var pending = new Queue<string>();
            foreach (string name in s_EntryPoints) pending.Enqueue(folder + "/" + name);
            var visited = new SortedDictionary<string, string>(StringComparer.Ordinal);
            while (pending.Count > 0)
            {
                string path = Path.GetFullPath(pending.Dequeue()).Replace('\\', '/');
                if (visited.ContainsKey(path)) continue;
                string text = File.ReadAllText(path);
                visited.Add(path, Hash(text));
                foreach (Match match in s_Include.Matches(text))
                {
                    string include = match.Groups[1].Value;
                    if (include.StartsWith("Packages/com.unity.", StringComparison.OrdinalIgnoreCase)) continue;
                    string candidate = OmniProductPaths.IsUnder(include)
                        ? OmniProductPaths.ToAbsolute(include)
                        : Path.Combine(Path.GetDirectoryName(path) ?? folder, include);
                    if (File.Exists(candidate)) pending.Enqueue(candidate);
                }
            }

            string root = Path.GetFullPath(folder).Replace('\\', '/');
            var result = new StringBuilder();
            foreach (KeyValuePair<string, string> file in visited)
                result.Append(file.Key.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? file.Key.Substring(root.Length) : file.Key)
                    .Append('=').Append(file.Value).Append('\n');
            return result.ToString();
        }

        /// <summary>
        /// 写しの <c>.meta</c> を、元の <c>.meta</c> から作ります（純関数）。取り込みの設定は元と同じにし、GUID と印を入れ、
        /// AssetBundle への割り当てと「ひな型に使う」の設定は外します（同じ名前の bundle へ勝手に入れないため）。
        /// <para>
        /// 作り直しのときは <paramref name="copyMeta"/> に今ある写しの <c>.meta</c> を渡します。利用者が写しに付けた AssetBundle の割り当てと
        /// ラベルを引き継ぎます。Omni の印が無ければ使いません。
        /// </para>
        /// </summary>
        internal static string CreateMeta(string sourceMeta, string copyGuid, Stamp stamp, string copyMeta = null)
        {
            string text = sourceMeta.Replace("\r\n", "\n");
            if (s_MetaGuid.Matches(text).Count != 1 || s_MetaUserData.Matches(text).Count != 1)
                throw new InvalidDataException("The .meta file has an unexpected format.");
            text = s_MetaGuid.Replace(text, "guid: " + copyGuid);
            text = s_MetaUserData.Replace(text, "  userData: " + stamp);
            var bundles = new Dictionary<string, string>(StringComparer.Ordinal);
            if (copyMeta != null && TryParseStamp(copyMeta, out _))
            {
                copyMeta = copyMeta.Replace("\r\n", "\n");
                foreach (Match bundle in s_MetaBundle.Matches(copyMeta)) bundles[bundle.Groups[1].Value] = bundle.Value;
                text = s_MetaLabels.Replace(text, string.Empty);
                string guidLine = "guid: " + copyGuid + "\n";
                text = text.Insert(text.IndexOf(guidLine, StringComparison.Ordinal) + guidLine.Length, s_MetaLabels.Match(copyMeta).Value);
            }

            text = s_MetaBundle.Replace(text, match =>
                bundles.TryGetValue(match.Groups[1].Value, out string assigned) ? assigned : "  " + match.Groups[1].Value + ": ");
            return s_MetaTemplate.Replace(text, "  useAsTemplate: 0");
        }

        internal static bool TryReadStamp(string copyPath, out Stamp stamp)
        {
            string metaPath = IoPath(copyPath + ".meta");
            stamp = default;
            return File.Exists(metaPath) && TryParseStamp(File.ReadAllText(metaPath), out stamp);
        }

        internal static bool TryParseStamp(string meta, out Stamp stamp)
        {
            stamp = default;
            Match match = Regex.Match(meta, "^  userData: '?" + StampName + ";([0-9a-f]{32});([0-9a-f]{32});([0-9a-f]{32})'?\\r?$",
                RegexOptions.CultureInvariant | RegexOptions.Multiline);
            if (!match.Success) return false;
            stamp = new Stamp(match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
            return true;
        }

        /// <summary>
        /// 写しの状態を決めます（純関数）。<paramref name="currentText"/> は今のファイルの中身（無ければ null）、
        /// <paramref name="expectedText"/> は今作ると出来るはずの中身です。
        /// </summary>
        internal static OmniVfxCopyState Judge(string currentText, bool stamped, Stamp stamp, string expectedText, string environment)
        {
            if (currentText == null) return OmniVfxCopyState.Missing;
            if (stamped && string.Equals(stamp.Output, Hash(currentText), StringComparison.Ordinal))
            {
                return string.Equals(currentText, expectedText, StringComparison.Ordinal) &&
                    string.Equals(stamp.Environment, environment, StringComparison.Ordinal)
                    ? OmniVfxCopyState.Current
                    : OmniVfxCopyState.Stale;
            }

            // 中身は合っているのに印が合わないのは、写しを書いた直後に止まったときです。書き換えではないので、作り直せます。
            if (string.Equals(currentText, expectedText, StringComparison.Ordinal)) return OmniVfxCopyState.Stale;
            return stamped ? OmniVfxCopyState.Edited : OmniVfxCopyState.Foreign;
        }

        /// <summary>今ある VFX の写しのパスです（パスの順）。Shader Graph の写しは含みません。</summary>
        internal static List<string> EnumerateVfxCopies() =>
            EnumerateFiles("*.vfx", OmniGeneratedAssetPaths.GeneratedRoot + "/Project", OmniGeneratedAssetPaths.PackagesRoot);

        /// <summary>今ある、VFX 用の Shader Graph と副グラフの写しのパスです（パスの順）。</summary>
        internal static List<string> EnumerateGraphCopies() => EnumerateFiles("*.shader*graph", OmniGeneratedAssetPaths.VfxGraphRoot);

        private static List<string> EnumerateFiles(string pattern, params string[] roots)
        {
            var result = new List<string>();
            foreach (string root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (string file in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
                    result.Add(file.Replace('\\', '/'));
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }

        internal static string IoPath(string assetPath) => UnityAssetPathResolver.GetIoPath(Path.GetFullPath(assetPath));

        /// <summary>改行を LF にそろえて読みます。無ければ null です。</summary>
        internal static string ReadText(string fullPath) =>
            File.Exists(fullPath) ? File.ReadAllText(fullPath).Replace("\r\n", "\n") : null;
    }
}
