using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Omni.Converter
{
    /// <summary>
    /// 複数のテキスト資産を並列に読みます。読み込みだけを並列にし、Unity のAPIや結果の解釈は呼び出し側が
    /// 主スレッドで行います。結果の順序は入力の順序と同じです。
    /// </summary>
    internal static class OmniParallelFileReader
    {
        /// <summary>
        /// 各ファイルを UTF-8 で読みます。読めなかったものは <paramref name="errors"/> に例外を入れ、
        /// <paramref name="texts"/> は null のままにします（呼び出し側が主スレッドで同じ読み込みをやり直せます）。
        /// </summary>
        internal static void ReadAll(IReadOnlyList<string> fullPaths, out string[] texts, out Exception[] errors)
        {
            int count = fullPaths.Count;
            var results = new string[count];
            var failures = new Exception[count];
            int degree = Math.Max(1, Math.Min(8, Environment.ProcessorCount / 2));
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = degree }, index =>
            {
                try
                {
                    results[index] = File.ReadAllText(fullPaths[index], Encoding.UTF8);
                }
                catch (Exception exception)
                {
                    failures[index] = exception;
                }
            });
            texts = results;
            errors = failures;
        }
    }
}
