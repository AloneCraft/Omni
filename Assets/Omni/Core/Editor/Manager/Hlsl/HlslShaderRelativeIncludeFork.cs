using System;
using System.Collections.Generic;
using System.Text;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// 元シェーダーのフォルダ基準でしか解決できない入れ子の <c>#include</c> を、複製先でも解決できる形にします。
    /// <para>
    /// ShaderLab は <c>#include "X"</c> を、まず include を書いたファイルのフォルダ、次に<b>メインのシェーダーのフォルダ</b>
    /// から探します。生成物は別のフォルダに置かれるため、入れ子のファイルがメインのシェーダー基準で書いた
    /// 指定（例: <c>BuiltIn/BuiltInToonMode.hlsl</c> の <c>BuiltIn/UCTS_ShadingGradeMap.cginc</c>）は、
    /// 複製先では見つからなくなります。<see cref="HlslIncludeGraph"/> の対象外のURP標準ファイルなどは触らず、
    /// 同じパッケージ／フォルダ内で、該当する include だけを論理パスへ書き換えた複製（sidecar）へ差し替えます。
    /// </para>
    /// </summary>
    internal static class HlslShaderRelativeIncludeFork
    {
        internal sealed class Result
        {
            internal string Text;
            /// <summary>生成先の論理パスと、その内容です。</summary>
            internal readonly List<KeyValuePair<string, string>> Sidecars = new List<KeyValuePair<string, string>>();
        }

        private static readonly string[] EmptySymbols = new string[0];

        /// <summary>
        /// 変換後のシェーダー本文の include を辿り、必要な入れ子のファイルだけsidecarへ差し替えます。
        /// 副作用（ファイル出力）はありません。
        /// </summary>
        /// <param name="patchedText">変換後（相対includeを論理パスへ書き換え済み）の本文。</param>
        /// <param name="sourcePath">元シェーダーの論理パス。基準フォルダになります。</param>
        internal static Result Apply(string patchedText, string sourcePath, IShaderFileSystem fs)
        {
            var result = new Result { Text = patchedText };
            string shaderDir = HlslIncludeResolver.DirectoryOf(sourcePath);
            if (string.IsNullOrEmpty(patchedText) || string.IsNullOrEmpty(shaderDir)) return result;
            string root = PackageOrAssetRoot(shaderDir);
            // URP・Core自身のファイルは論理パスで書かれていて、この問題を持ちません。巨大な標準includeを辿らない。
            if (root.StartsWith("Packages/com.unity.render-pipelines.", StringComparison.OrdinalIgnoreCase)) return result;

            var memo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var edits = new List<(int Start, int End, string Text)>();
            HlslScanResult scan = HlslDirectiveScanner.Scan(patchedText, 0, patchedText.Length, null, EmptySymbols);
            foreach (HlslInclude include in scan.Includes)
            {
                string target = ResolveAbsolute(include.RawPath);
                if (target == null || !IsInside(target, root) || !fs.Exists(target)) continue;
                string forked = Fork(target, shaderDir, root, fs, memo, active, result.Sidecars);
                if (string.Equals(forked, target, StringComparison.OrdinalIgnoreCase)) continue;
                if (TryRawRange(patchedText, include, out int start, out int end)) edits.Add((start, end, forked));
            }

            result.Text = ApplyEdits(patchedText, edits);
            return result;
        }

        private static string Fork(string file, string shaderDir, string root, IShaderFileSystem fs,
            Dictionary<string, string> memo, HashSet<string> active, List<KeyValuePair<string, string>> sidecars)
        {
            if (memo.TryGetValue(file, out string known)) return known;
            if (!active.Add(file)) return file; // 循環include: 元のまま
            try
            {
                string text = fs.ReadAllText(file);
                string fileDir = HlslIncludeResolver.DirectoryOf(file);
                // 複製(sidecar)へ置き換える場合、自身のフォルダ基準だった相対includeも複製先からは解決できなくなるので、
                // 変更が1つでもあれば、解決できた相対includeは全て論理パスへ揃える。
                var required = new List<(int Start, int End, string Text)>();
                var optional = new List<(int Start, int End, string Text)>();
                if (!string.IsNullOrEmpty(text))
                {
                    HlslScanResult scan = HlslDirectiveScanner.Scan(text, 0, text.Length, null, EmptySymbols);
                    foreach (HlslInclude include in scan.Includes)
                    {
                        string raw = include.RawPath.Replace('\\', '/');
                        bool isLogical = raw.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                            raw.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
                        string child = null;
                        bool shaderRelative = false;
                        if (isLogical) child = HlslIncludeResolver.Normalize(raw);
                        else
                        {
                            string own = HlslIncludeResolver.Normalize(fileDir + "/" + raw);
                            if (fs.Exists(own)) child = own;
                            else
                            {
                                string fromShader = HlslIncludeResolver.Normalize(shaderDir + "/" + raw);
                                if (fs.Exists(fromShader)) { child = fromShader; shaderRelative = true; }
                            }
                        }

                        if (child == null || !fs.Exists(child)) continue;
                        string forkedChild = IsInside(child, root)
                            ? Fork(child, shaderDir, root, fs, memo, active, sidecars)
                            : child;
                        bool childChanged = !string.Equals(forkedChild, child, StringComparison.OrdinalIgnoreCase);
                        if (!TryRawRange(text, include, out int start, out int end)) continue;
                        if (shaderRelative || childChanged) required.Add((start, end, forkedChild));
                        else if (!isLogical) optional.Add((start, end, forkedChild));
                    }
                }

                var edits = new List<(int Start, int End, string Text)>(required);
                if (required.Count > 0) edits.AddRange(optional);
                string result = file;
                if (edits.Count > 0)
                {
                    result = HlslSidecarMaterializer.DestinationPathFor(file);
                    sidecars.Add(new KeyValuePair<string, string>(result, ApplyEdits(text, edits)));
                }

                memo[file] = result;
                return result;
            }
            finally
            {
                active.Remove(file);
            }
        }

        private static string ResolveAbsolute(string raw)
        {
            string p = raw.Replace('\\', '/');
            return p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                   p.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)
                ? HlslIncludeResolver.Normalize(p)
                : null;
        }

        /// <summary>パッケージ（<c>Packages/&lt;name&gt;</c>）またはAssets直下のフォルダ。そこより外へは辿りません。</summary>
        private static string PackageOrAssetRoot(string dir)
        {
            string[] parts = dir.Split('/');
            if (parts.Length >= 2 && parts[0].Equals("Packages", StringComparison.OrdinalIgnoreCase))
                return parts[0] + "/" + parts[1];
            return dir;
        }

        private static bool IsInside(string path, string root) =>
            path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);

        private static bool TryRawRange(string text, HlslInclude include, out int start, out int end)
        {
            start = end = 0;
            int q = text.IndexOf('"', include.LineStart);
            if (q < 0 || q >= include.LineEnd) return false;
            int q2 = text.IndexOf('"', q + 1);
            if (q2 < 0 || q2 >= include.LineEnd) return false;
            start = q + 1;
            end = q2;
            return true;
        }

        private static string ApplyEdits(string source, List<(int Start, int End, string Text)> edits)
        {
            if (edits.Count == 0) return source;
            edits.Sort((a, b) => b.Start.CompareTo(a.Start));
            var sb = new StringBuilder(source);
            foreach ((int start, int end, string text) in edits)
            {
                sb.Remove(start, end - start);
                sb.Insert(start, text);
            }

            return sb.ToString();
        }
    }
}
