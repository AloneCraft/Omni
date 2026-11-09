using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni.Editor.Manager.Hlsl;
using Omni.VersionedConversion;
using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// <see cref="IShaderFileSystem"/> の Unity Editor 実装です。
    /// <para>
    /// <c>Path.GetFullPath("Packages/&lt;name&gt;/…")</c> は Editor 内でそのまま解決します
    /// （<c>Library/PackageCache/&lt;name&gt;@&lt;hash&gt;</c> への読み替えは Unity が行います）。
    /// 解決できない場合の保険として <c>PackageInfo.resolvedPath</c> を使います。
    /// <b>ハッシュ付きディレクトリ名を決め打ちしてはいけません</b>——パッケージ更新で変わります。
    /// </para>
    /// <para>
    /// キャッシュは静的に持たず、このインスタンスの寿命（＝1 回の生成バッチ）に限定します。
    /// ドメインリロードや <c>AssetPostprocessor</c> を跨いだ無効化を考えなくて済むためです。
    /// </para>
    /// </summary>
    internal sealed class UnityShaderFileSystem : IShaderFileSystem, IShaderSourceAccess
    {
        private readonly Dictionary<string, string> _fullPathCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _textCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private string _cgIncludesDir;

        public bool Exists(string logicalPath)
        {
            string full = ToFullPath(logicalPath);
            return full != null && File.Exists(full);
        }

        public string ReadAllText(string logicalPath)
        {
            string cached;
            if (_textCache.TryGetValue(logicalPath, out cached)) return cached;

            string text = null;
            try
            {
                string full = ToFullPath(logicalPath);
                if (full != null && File.Exists(full)) text = File.ReadAllText(full);
            }
            catch (IOException)
            {
                text = null;
            }

            _textCache[logicalPath] = text;
            return text;
        }

        public bool IsEngineInclude(string rawIncludePath)
        {
            if (string.IsNullOrEmpty(rawIncludePath)) return false;

            if (_cgIncludesDir == null)
            {
                _cgIncludesDir = Path.Combine(EditorApplication.applicationContentsPath, "CGIncludes");
                if (!Directory.Exists(_cgIncludesDir)) _cgIncludesDir = string.Empty;
            }
            if (_cgIncludesDir.Length == 0) return false;

            string leaf = Path.GetFileName(rawIncludePath);
            return leaf.Length > 0 && File.Exists(Path.Combine(_cgIncludesDir, leaf));
        }

        private string ToFullPath(string logicalPath)
        {
            if (string.IsNullOrEmpty(logicalPath)) return null;

            string cached;
            if (_fullPathCache.TryGetValue(logicalPath, out cached)) return cached;

            string full = null;
            try
            {
                full = UnityAssetPathResolver.GetFullPath(logicalPath);
            }
            catch (ArgumentException)
            {
                full = null;
            }

            _fullPathCache[logicalPath] = full;
            return full;
        }

    }
}
