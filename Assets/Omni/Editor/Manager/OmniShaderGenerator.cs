using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 元シェーダーを<b>そのまま複製し、テキストで最小限だけパッチ</b>して Radial 対応版を生成します。
    /// <para>
    /// さらに昔の実装は HLSL ブロックを正規表現で抽出して別ファイルへ出し、シェーダー本体を
    /// 組み立て直していました。その方式は <c>Blend [_SrcBlend][_DstBlend]</c> のような SubShader
    /// レベルのレンダーステート、Pass の <c>Name</c> / <c>LightMode</c> タグ、相対 include を
    /// 落としてしまい、生成物が壊れます。複製＋パッチなら原文の構造がそのまま残るため、
    /// これらの取りこぼしが原理的に発生しません。
    /// </para>
    /// <para>
    /// パッチの当て方は<b>正規表現から構文解析へ移行済み</b>です。ShaderLab の構造は
    /// <see cref="ShaderLabParser"/> が、頂点フックの挿入位置は
    /// <see cref="Omni.Editor.Manager.Hlsl.HlslIncludeGraph"/> が決めます。
    /// なぜ HLSL パーサーを導入しないのか、その前提が崩れる条件、対応できないシェーダーが
    /// 出たときの手順は <see cref="OmniShaderPatcher"/> の冒頭コメントにまとめてあります。
    /// <b>ここに正規表現を足して個別対応しないでください。</b>
    /// </para>
    /// </summary>
    public static class OmniShaderGenerator
    {
        public static string Generate(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath)) return null;
            if (Omni.Converter.RadialMaterialConverter.ShouldSkip(shaderPath)) return null;

            if (shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return CopyShaderGraph(shaderPath);
            if (!shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return null;

            return GenerateWrapper(shaderPath);
        }

        /// <summary>
        /// シェーダー宣言名が <c>Hidden/</c> で始まるかを、ファイルを読むだけで判定します。
        /// Blit / CopyDepth / ポストプロセス等の内部ユーティリティが該当し、これらを変換すると
        /// レンダーパイプライン自体が壊れるため一括生成の対象から外します。
        /// <para>
        /// 注意: <c>Hidden/</c> はあくまで慣習であり、これだけでは足りません。URP の
        /// <c>OnTileUberPost.shader</c> はフルスクリーンのポストプロセスでありながら
        /// <c>Hidden/</c> が付いていません。実際にワープを入れるかどうかは
        /// <see cref="OmniShaderPatcher"/> がパス単位で判断します。
        /// </para>
        /// </summary>
        public static bool IsHiddenShader(string shaderPath)
        {
            try
            {
                string text = File.ReadAllText(Path.GetFullPath(shaderPath));
                string name = ReadDeclaredShaderName(text);
                return name != null &&
                       name.TrimStart().StartsWith("Hidden/", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 宣言名（<c>Shader "…"</c>）を返します。字句解析を通すので、コメントアウトされた
        /// 宣言や文字列中の <c>Shader</c> に釣られません。
        /// </summary>
        internal static string ReadDeclaredShaderName(string text)
        {
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(text);
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                if (tokens[i].IsWord(text, "Shader") &&
                    tokens[i + 1].Kind == ShaderLabTokenKind.String)
                {
                    return tokens[i + 1].StringValue.Of(text);
                }
            }
            return null;
        }

        // ── ShaderGraph ─────────────────────────────────────

        private static string CopyShaderGraph(string srcPath)
        {
            string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath);
            EnsureDir(dstPath);
            try
            {
                File.Copy(Path.GetFullPath(srcPath), Path.GetFullPath(dstPath), overwrite: true);
                OmniShaderGraphInjector.InjectRadialWarp(dstPath);
                AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                return dstPath;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[OmniShaderGen] ShaderGraph コピー失敗: {srcPath}\n{ex}");
                return null;
            }
        }

        // ── 手書き .shader の複製＋パッチ ────────────────────

        private static string GenerateWrapper(string srcPath)
        {
            string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath);
            EnsureDir(dstPath);

            try
            {
                string text = File.ReadAllText(Path.GetFullPath(srcPath));

                OmniShaderPatcher.PatchResult result = PatchText(text, srcPath);
                ReportDiagnostics(srcPath, result);

                if (WriteGeneratedText(dstPath, result.Text))
                {
                    AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                }

                return dstPath;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[OmniShaderGen] ラッパー生成失敗: {srcPath}\n{ex}");
                return null;
            }
        }

        /// <summary>
        /// テキスト変換だけを行います（ファイル入出力なし）。テストからも使います。
        /// </summary>
        internal static OmniShaderPatcher.PatchResult PatchText(string sourceText, string srcLogicalPath)
        {
            return OmniShaderPatcher.Patch(
                sourceText,
                srcLogicalPath,
                GetUniqueShaderName(srcLogicalPath),
                new UnityShaderFileSystem(),
                RadialPipelineProfile.Universal);
        }

        /// <summary>
        /// 注目すべき診断だけをコンソールへ出します。
        /// <para>
        /// 「注入されなかった」こと自体は正常な場合が多い（ShadowCaster、非 URP、
        /// フルスクリーンパス）ので、それらは黙らせます。旧実装は非 URP シェーダーにも
        /// 一律で警告を出しており、本当に見るべき警告が埋もれていました。
        /// </para>
        /// </summary>
        private static void ReportDiagnostics(string srcPath, OmniShaderPatcher.PatchResult result)
        {
            var noteworthy = new List<OmniShaderPatcher.PassDiagnostic>();
            bool anyError = false;

            foreach (OmniShaderPatcher.PassDiagnostic d in result.Diagnostics)
            {
                if (!d.IsNoteworthy) continue;
                noteworthy.Add(d);
                if (d.IsError) anyError = true;
            }

            if (noteworthy.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"[OmniShaderGen] {srcPath}");
                foreach (OmniShaderPatcher.PassDiagnostic d in noteworthy) sb.AppendLine("  " + d);
                sb.Append("  → 対処の指針は OmniShaderPatcher の冒頭コメントを参照してください。");

                if (anyError) Debug.LogError(sb.ToString());
                else Debug.LogWarning(sb.ToString());
            }

            if (result.UnreachableReferences.Count > 0)
            {
                // 直せない構造なので Info に留めます。知らずに「なぜか一部だけ
                // ワープしない」と悩むのを防ぐのが目的です。
                var sb = new StringBuilder();
                sb.AppendLine($"[OmniShaderGen] {srcPath}: 別シェーダーを名前で参照している箇所があります。" +
                              "参照先は複製の対象外なので、そこは未ワープで描画されます。");
                foreach (string r in result.UnreachableReferences) sb.AppendLine("  " + r);
                Debug.Log(sb.ToString());
            }
        }

        /// <summary>
        /// ソースパス由来の一意なシェーダー名を作ります。
        /// 元シェーダー内部の宣言名の末尾だけを使うと、異なるフォルダの同名シェーダー
        /// （例: <c>Lit</c> と <c>Particles/Lit</c>）が同じ <c>Omni/Radial/Lit</c> を取り合って
        /// 一方が他方を上書きしてしまいます。
        /// </summary>
        internal static string GetUniqueShaderName(string srcPath)
        {
            string path = srcPath.Replace('\\', '/');
            if (path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                path = path.Substring("Packages/".Length);
            else if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                path = path.Substring("Assets/".Length);

            string ext = Path.GetExtension(path);
            if (!string.IsNullOrEmpty(ext))
                path = path.Substring(0, path.Length - ext.Length);

            return path;
        }

        // ── ファイル入出力 ───────────────────────────────────

        private static bool WriteGeneratedText(string assetPath, string content)
        {
            string fullPath = Path.GetFullPath(assetPath);
            string normalized = NormalizeLineEndings(content ?? string.Empty);
            if (File.Exists(fullPath) &&
                string.Equals(File.ReadAllText(fullPath), normalized, StringComparison.Ordinal))
            {
                return false;
            }

            File.WriteAllText(fullPath, normalized, new UTF8Encoding(false));
            return true;
        }

        private static string NormalizeLineEndings(string text)
        {
            return text.Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", Environment.NewLine);
        }

        private static void EnsureDir(string assetPath)
        {
            string dir = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(Path.GetFullPath(dir)))
                Directory.CreateDirectory(Path.GetFullPath(dir));
        }
    }
}
