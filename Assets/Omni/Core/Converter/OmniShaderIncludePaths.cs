using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Omni.Converter
{
    /// <summary>
    /// ShaderLab／HLSL の <c>#include</c> のパスを扱います。本体のシェーダーは置き場所に依存しないよう、
    /// 同じ本体の中の HLSL を含むファイルからの相対パスで include します。本体のシェーダーの本文を別の場所
    /// （例: <c>Assets/Radial/BRG/Shaders</c> の sidecar）へ写すときは、相対パスが解決できなくなるので、
    /// 元のファイルの位置を基準にした資産パスへ直してから写します。
    /// </summary>
    public static class OmniShaderIncludePaths
    {
        private static readonly Regex s_IncludePattern = new Regex(
            @"(?m)^(?<head>[ \t]*#[ \t]*include(?:_with_pragmas)?[ \t]+"")(?<path>[^""\r\n]+)(?<tail>"")");

        /// <summary>
        /// <paramref name="text"/> の相対 <c>#include</c> を、<paramref name="sourceAssetPath"/>（本文の元のファイルの資産パス）
        /// を基準にした資産パス（<c>Assets/...</c>、<c>Packages/...</c>）へ直します。既に <c>Assets/</c>、<c>Packages/</c> で
        /// 始まる include は変えません。解決できない（根を越える）相対パスは、そのまま残します。
        /// </summary>
        /// <param name="exists">
        /// 直した先に実体があるかを返します。無い include（Unity が持つ <c>UnityCG.cginc</c> など）は変えません。null なら確かめません。
        /// </param>
        public static string AbsolutizeRelativeIncludes(
            string text, string sourceAssetPath, Func<string, bool> exists = null)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(sourceAssetPath))
            {
                return text;
            }

            string sourceDirectory = GetDirectory(sourceAssetPath);
            if (sourceDirectory.Length == 0)
            {
                return text;
            }

            return s_IncludePattern.Replace(text, match =>
            {
                string path = match.Groups["path"].Value;
                if (IsRooted(path))
                {
                    return match.Value;
                }

                string resolved = Resolve(sourceDirectory, path);
                return resolved == null || (exists != null && !exists(resolved))
                    ? match.Value
                    : match.Groups["head"].Value + resolved + match.Groups["tail"].Value;
            });
        }

        /// <summary><paramref name="includePath"/> が <c>Assets/</c> か <c>Packages/</c> で始まる資産パスなら true です。</summary>
        public static bool IsRooted(string includePath)
        {
            return includePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                   includePath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>ディレクトリ <paramref name="sourceDirectory"/> から見た相対パスを資産パスにします（根を越えるなら null）。</summary>
        internal static string Resolve(string sourceDirectory, string relativePath)
        {
            var segments = new List<string>(sourceDirectory.Split('/'));
            // Assets の中では、直下の別のフォルダーへも行けます。Packages は、パッケージの名前までを根とします。
            int rootLength = segments[0].Equals("Packages", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            foreach (string part in relativePath.Replace('\\', '/').Split('/'))
            {
                if (part.Length == 0 || part == ".")
                {
                    continue;
                }

                if (part == "..")
                {
                    if (segments.Count <= rootLength)
                    {
                        return null;
                    }

                    segments.RemoveAt(segments.Count - 1);
                    continue;
                }

                segments.Add(part);
            }

            return string.Join("/", segments);
        }

        private static string GetDirectory(string assetPath)
        {
            string normalized = assetPath.Replace('\\', '/');
            int slash = normalized.LastIndexOf('/');
            return slash < 0 ? string.Empty : normalized.Substring(0, slash);
        }
    }
}
