using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// 指定した論理パスの HLSL ファイルを、自身が持つ相対 <c>#include</c> を絶対パスへ
    /// 書き換えた上でテキストとして返します（Phase 3: サイドカー生成・恒等書き換え）。
    /// <para>
    /// マクロ乗っ取り（<c>RadialVertexInject.hlsl</c>）は関数名の差し替えしかできず、
    /// <c>struct Varyings</c> へのフィールド追加や、同名呼び出しの1箇所だけを狙った
    /// 書き換えには原理的に届きません。そのコードが読み取り専用のパッケージファイル
    /// （例: <c>Packages/.../Shaders/LitForwardPass.hlsl</c>）の中にある場合、
    /// このファイルをプロジェクトへ複製してから書き換える以外に方法がありません。
    /// </para>
    /// <para>
    /// この段階では書き換えルールを<b>一切適用しません</b>。生成物は「自身の相対
    /// include が絶対化されている」以外、元ファイルとバイト単位で同一です。
    /// ファイル配管（複製・include差し替え）が正しく動くことを、実際の書き換え
    /// ロジック（Phase 5）とは独立に検証するための足場です。
    /// </para>
    /// <para>
    /// <c>OmniShaderPatcher</c> と同じ設計方針で、<b>ファイルI/Oを一切行いません</b>
    /// （<see cref="IShaderFileSystem"/> 越しに読み、テキストを返すだけ）。実際にディスクへ
    /// 書き出す・生成シェーダー側の include を差し替える判断は呼び出し元
    /// （<c>OmniShaderGenerator</c>）の責務です。
    /// </para>
    /// </summary>
    internal static class HlslSidecarMaterializer
    {
        internal sealed class MaterializeResult
        {
            internal string Text;
            internal bool Failed;
            internal string FailureReason;
        }

        private static readonly string[] EmptyHookSymbols = Array.Empty<string>();

        /// <summary>
        /// <paramref name="logicalPath"/> を読み込み、相対 include を絶対パスへ書き換えた
        /// テキストを返します。
        /// </summary>
        internal static MaterializeResult Materialize(string logicalPath, IShaderFileSystem fs)
        {
            string source = fs.ReadAllText(logicalPath);
            if (source == null)
            {
                return new MaterializeResult
                {
                    Failed = true,
                    FailureReason = OmniL10n.Tr("Could not read: {0}", logicalPath),
                };
            }

            string sourceDir = HlslIncludeResolver.DirectoryOf(logicalPath);
            // guardMacro/hookSymbols は include 抽出にしか使わないので渡す必要が無い。
            HlslScanResult scan = HlslDirectiveScanner.Scan(source, 0, source.Length, null, EmptyHookSymbols);

            var edits = new List<(int Start, int End, string Text)>();
            foreach (HlslInclude inc in scan.Includes)
            {
                IncludeKind kind = HlslIncludeResolver.Resolve(inc.RawPath, sourceDir, fs, out string resolved);
                if (kind != IncludeKind.Relative) continue; // 既に論理パス／組み込み／未解決はそのまま残す

                int q = source.IndexOf('"', inc.LineStart);
                if (q < 0 || q >= inc.LineEnd) continue;
                int q2 = source.IndexOf('"', q + 1);
                if (q2 < 0 || q2 >= inc.LineEnd) continue;

                edits.Add((q + 1, q2, resolved));
            }

            return new MaterializeResult { Text = ApplyEdits(source, edits) };
        }

        /// <summary>
        /// 生成先の論理パスを、元の論理パスから決定的に導出します。同じ入力からは常に
        /// 同じ出力パスになります（<c>Packages/</c> と <c>Assets/</c> の両方を、元の
        /// プレフィックスごと <c>Assets/Omni/Generated/Hlsl/</c> 配下へ鏡映するため、
        /// 異なる由来のファイル同士が衝突することもありません）。
        /// </summary>
        internal static string DestinationPathFor(string logicalPath) =>
            "Assets/Omni/Generated/Hlsl/" + logicalPath;

        private static string ApplyEdits(string source, List<(int Start, int End, string Text)> edits)
        {
            if (edits.Count == 0) return source;

            edits.Sort((a, b) => b.Start.CompareTo(a.Start));

            var sb = new StringBuilder(source.Length + 256);
            sb.Append(source);
            foreach ((int start, int end, string text) in edits)
            {
                sb.Remove(start, end - start);
                sb.Insert(start, text);
            }
            return sb.ToString();
        }
    }
}
