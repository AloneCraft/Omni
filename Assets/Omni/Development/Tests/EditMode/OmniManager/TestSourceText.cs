using System;
using System.IO;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 契約テストがソース文字列を読み、切り出し、数えるための共通処理です。
    /// 製品ソースの位置解決は <see cref="OmniTestContractResolver"/> が担います。
    /// </summary>
    internal static class TestSourceText
    {
        /// <summary>カレントディレクトリ基準の論理パスを読みます。無ければnullを返し、呼び出し側が前提不成立として扱います。</summary>
        internal static string ReadOrNull(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }

        /// <summary><paramref name="value"/>の重ならない出現回数を返します。</summary>
        internal static int CountOccurrences(string source, string value)
        {
            int count = 0;
            int index = source.IndexOf(value, StringComparison.Ordinal);
            while (index >= 0)
            {
                count++;
                index = source.IndexOf(value, index + value.Length, StringComparison.Ordinal);
            }
            return count;
        }

        /// <summary>開始マーカーから終了マーカーの直前までを返します。どちらも無ければ失敗させます。</summary>
        internal static string Slice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            NUnit.Framework.Assert.That(start, NUnit.Framework.Is.GreaterThanOrEqualTo(0), startMarker);
            int end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
            NUnit.Framework.Assert.That(end, NUnit.Framework.Is.GreaterThan(start), endMarker);
            return source.Substring(start, end - start);
        }
    }
}
