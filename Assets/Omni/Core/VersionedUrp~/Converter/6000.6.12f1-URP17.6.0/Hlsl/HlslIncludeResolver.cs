using System;
using System.Collections.Generic;

namespace Omni.Editor.Manager.Hlsl
{
    internal enum IncludeKind
    {
        /// <summary><c>Assets/…</c> または <c>Packages/…</c> の論理パス。</summary>
        Logical,
        /// <summary>include 元のフォルダ基準の相対パス。</summary>
        Relative,
        /// <summary>Unity 組み込み（<c>UnityCG.cginc</c> 等）。中身は読みません。</summary>
        EngineBuiltin,
        /// <summary>解決できませんでした。閉包は不完全になります。</summary>
        Unresolved,
    }

    internal static class HlslIncludeResolver
    {
        /// <summary>
        /// <c>#include</c> の生パスを論理パスへ解決します。
        /// </summary>
        /// <param name="raw">引用符の中身。</param>
        /// <param name="includingFileDir">
        /// <b>include を書いているファイル自身</b>のフォルダ（論理パス）。シェーダーのフォルダでは
        /// ありません。パッケージ内の <c>.hlsl</c> が相対 include を書く例
        /// （<c>SpeedTree8Input.hlsl</c> の <c>SpeedTreeWind.cginc</c>）があるためです。
        /// </param>
        internal static IncludeKind Resolve(string raw, string includingFileDir,
                                            IShaderFileSystem fs, out string logical)
        {
            logical = null;
            if (string.IsNullOrEmpty(raw)) return IncludeKind.Unresolved;

            string p = raw.Replace('\\', '/');

            if (p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                logical = Normalize(p);
                return fs.Exists(logical) ? IncludeKind.Logical : IncludeKind.Unresolved;
            }

            if (!string.IsNullOrEmpty(includingFileDir))
            {
                string combined = Normalize(includingFileDir + "/" + p);
                if (fs.Exists(combined))
                {
                    logical = combined;
                    return IncludeKind.Relative;
                }
            }

            // 相対で見つからないものはエンジンの include パスで解決されます。
            if (fs.IsEngineInclude(p)) return IncludeKind.EngineBuiltin;

            return IncludeKind.Unresolved;
        }

        /// <summary><c>a/b/../c</c> のような相対要素を畳みます。</summary>
        internal static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.IndexOf('.') < 0 && path.IndexOf('\\') < 0)
                return path; // 高速路: 畳む要素が無い

            var parts = new List<string>();
            foreach (string seg in path.Replace('\\', '/').Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == ".." && parts.Count > 0 && parts[parts.Count - 1] != "..")
                {
                    parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(seg);
            }
            return string.Join("/", parts);
        }

        internal static string DirectoryOf(string logicalPath)
        {
            if (string.IsNullOrEmpty(logicalPath)) return null;
            int slash = logicalPath.LastIndexOf('/');
            return slash < 0 ? string.Empty : logicalPath.Substring(0, slash);
        }
    }
}
