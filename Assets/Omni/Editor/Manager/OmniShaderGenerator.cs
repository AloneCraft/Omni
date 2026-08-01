using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 元シェーダーを<b>そのまま複製し、テキストで最小限だけパッチ</b>して Radial 対応版を生成します。
    /// <para>
    /// 旧実装は HLSL ブロックを正規表現で抽出して別ファイルへ出し、シェーダー本体を組み立て直して
    /// いました。その方式は <c>Blend [_SrcBlend][_DstBlend]</c> のような SubShader レベルの
    /// レンダーステート、Pass の <c>Name</c> / <c>LightMode</c> タグ、シェーダー自身のフォルダを
    /// 基準にした相対 include を落としてしまい、生成物が壊れます
    /// （半透明が不透明になる、URP が目的のパスを見つけられない、include が解決できない等）。
    /// </para>
    /// <para>
    /// 複製＋パッチ方式なら原文の構造がそのまま残るため、これらの取りこぼしが原理的に発生しません。
    /// </para>
    /// </summary>
    public static class OmniShaderGenerator
    {
        /// <summary>
        /// Radial ワープのパラメータ。MaterialPropertyBlock / Material.SetXxx が GPU の uniform へ
        /// 届くには Properties 宣言が要る（未宣言だと HasProperty=false で書き込みが黙って無視される）。
        /// </summary>
        private const string RadialProperties = @"
        [HideInInspector] _RadialGlobal_CameraPos(""_RadialGlobal_CameraPos"", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialScale(""_RadialGlobal_RadialScale"", Float) = 1
        [HideInInspector] _RadialGlobal_Mode(""_RadialGlobal_Mode"", Float) = 2
        [HideInInspector] _RadialGlobal_NearClip(""_RadialGlobal_NearClip"", Float) = 0.01
        [HideInInspector] _RadialGlobal_LinearRadius(""_RadialGlobal_LinearRadius"", Float) = 10
        [HideInInspector] _RadialGlobal_ViewScale(""_RadialGlobal_ViewScale"", Float) = 1
        [HideInInspector] _RadialGlobal_PrevCameraPos(""_RadialGlobal_PrevCameraPos"", Vector) = (0, 0, 0, 0)";

        private const string VertexInjectPath =
            "Assets/Omni/Runtime/Sharders/RadialVertexInject.hlsl";

        private const string RadialTag = "\"ScaleSpaceRadial\" = \"True\"";

        /// <summary>
        /// ワープを注入してはいけないパスの LightMode です。
        /// ShadowCaster はライト視点、Meta はライトマップベイク用で、どちらも
        /// 「描画カメラからの距離」という概念が成立しません。
        /// </summary>
        private static readonly HashSet<string> s_SkipLightModes =
            new(StringComparer.OrdinalIgnoreCase) { "ShadowCaster", "Meta" };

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
        /// </summary>
        public static bool IsHiddenShader(string shaderPath)
        {
            try
            {
                string text = File.ReadAllText(Path.GetFullPath(shaderPath));
                Match m = Regex.Match(text, "^\\s*Shader\\s+\"([^\"]+)\"", RegexOptions.Multiline);
                return m.Success &&
                    m.Groups[1].Value.TrimStart().StartsWith("Hidden/", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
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

                text = PatchShaderName(text, GetUniqueShaderName(srcPath));
                text = PatchProperties(text);
                text = PatchSubShaderTags(text);
                text = RewriteRelativeIncludes(text, srcPath);
                text = InjectVertexHook(text, out int unanchoredPasses);

                if (unanchoredPasses > 0)
                {
                    // 位置を特定できなかったパスは壊れないが、ワープも効かない。
                    // 黙って無効化されると気づけないので、必ず知らせる。
                    Debug.LogWarning(
                        $"[OmniShaderGen] {srcPath}: {unanchoredPasses} パスで頂点フックの挿入位置" +
                        "（*Input.hlsl）を特定できませんでした。該当パスは描画されますが" +
                        "Radial ワープはかかりません。");
                }

                if (WriteGeneratedText(dstPath, text))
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

        /// <summary>先頭の <c>Shader "..."</c> 宣言名だけを差し替えます。</summary>
        private static string PatchShaderName(string text, string uniqueName)
        {
            return Regex.Replace(
                text,
                "^(\\s*Shader\\s+)\"[^\"]+\"",
                "$1\"Omni/Radial/" + uniqueName.Replace("$", "$$") + "\"",
                RegexOptions.Multiline);
        }

        /// <summary>Properties ブロックの閉じ括弧の直前へ Radial プロパティを差し込みます。</summary>
        private static string PatchProperties(string text)
        {
            int brace = FindBlockStart(text, "Properties");
            if (brace < 0) return text;

            int end = FindMatchingBrace(text, brace);
            if (end < 0) return text;

            return text.Insert(end, RadialProperties.TrimEnd() + "\n    ");
        }

        /// <summary>
        /// 最初の SubShader の Tags ブロックへ <c>"ScaleSpaceRadial" = "True"</c> を足します。
        /// <para>
        /// RadialGlobalRenderSystem はこのタグで「ワープ対象の Renderer」を収集します。
        /// 原文の他のタグ（特に <c>"RenderPipeline" = "UniversalPipeline"</c>）には一切触りません。
        /// このタグを落とすと URP が SubShader を非互換と判定し FallbackError（マゼンタ）になります。
        /// </para>
        /// </summary>
        private static string PatchSubShaderTags(string text)
        {
            if (text.Contains("ScaleSpaceRadial")) return text;

            Match sub = Regex.Match(text, "SubShader\\s*\\{", RegexOptions.Singleline);
            if (!sub.Success) return text;

            // SubShader 直下の Tags ブロック（Pass の中の Tags を拾わないよう、
            // 最初の Pass より手前にあるものだけを対象にする）
            int passIndex = text.IndexOf("Pass", sub.Index, StringComparison.Ordinal);
            Match tags = Regex.Match(text.Substring(sub.Index), "Tags\\s*\\{([^}]*)\\}",
                RegexOptions.Singleline);

            if (tags.Success && (passIndex < 0 || sub.Index + tags.Index < passIndex))
            {
                int insertAt = sub.Index + tags.Index + tags.Length - 1; // 閉じ '}' の直前
                return text.Insert(insertAt, " " + RadialTag + " ");
            }

            // Tags ブロックが無い SubShader には新規に作る
            return text.Insert(sub.Index + sub.Length, "\n        Tags { " + RadialTag + " }\n");
        }

        /// <summary>
        /// シェーダー自身のフォルダを基準にした相対 include を、絶対パスへ書き換えます。
        /// <para>
        /// 生成物は元と別のフォルダに置かれるため、<c>#include "SpeedTree8Passes.hlsl"</c> のような
        /// 相対指定はそのままでは解決できません（URP では SpeedTree 系・SpatialMapping 系など
        /// 7 ファイルが該当）。
        /// </para>
        /// </summary>
        private static string RewriteRelativeIncludes(string text, string srcPath)
        {
            string srcDir = Path.GetDirectoryName(srcPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(srcDir)) return text;

            return Regex.Replace(
                text,
                "(#include(?:_with_pragmas)?\\s*\")([^\"]+)(\")",
                m =>
                {
                    string path = m.Groups[2].Value;
                    if (path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                    {
                        return m.Value;
                    }

                    // 元シェーダーの隣に実体がある場合だけ書き換える。
                    // Unity 組み込みの UnityCG.cginc などは相対ではなくエンジンの
                    // include パスで解決されるため、書き換えると逆に壊れる。
                    string combined = NormalizePath(srcDir + "/" + path);
                    if (!File.Exists(Path.GetFullPath(combined)))
                    {
                        return m.Value;
                    }

                    return m.Groups[1].Value + combined + m.Groups[3].Value;
                });
        }

        /// <summary><c>a/b/../c</c> のような相対要素を畳んで正規化します。</summary>
        private static string NormalizePath(string path)
        {
            var parts = new List<string>();
            foreach (string seg in path.Replace('\\', '/').Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == ".." && parts.Count > 0 && parts[^1] != "..")
                {
                    parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(seg);
            }
            return string.Join("/", parts);
        }

        /// <summary>
        /// 各 <c>HLSLPROGRAM</c> ブロックの<b>最後の <c>*Input.hlsl</c> include の直後</b>へ
        /// RadialVertexInject.hlsl の include を差し込みます。
        /// <para>
        /// SRP のパスは「<c>Xxx*Input*.hlsl</c>（この中で Core.hlsl が読まれる）→
        /// <c>Xxx*Pass*.hlsl</c>（頂点関数を定義）」の順で書かれる慣習があり、
        /// この位置が「Core.hlsl の後・頂点関数の前」という RadialVertexInject.hlsl の要件を満たします。
        /// </para>
        /// <para>
        /// 「最後の include の直前」ではいけません。例えば URP <c>Unlit.shader</c> の GBuffer パスは
        /// <c>UnlitInput.hlsl</c> → <c>UnlitGBufferPass.hlsl</c> → <c>GBufferOutputFormat.hlsl</c>
        /// の順で、最後の include の手前だと<b>頂点関数の定義より後ろ</b>に入ってしまいます。
        /// </para>
        /// <para>
        /// なお位置を外しても<b>コンパイルエラーにはならず、ワープが黙って無効になります</b>
        /// （RadialVertexInject.hlsl の URP ブロックが <c>UNIVERSAL_PIPELINE_CORE_INCLUDED</c> で
        /// 守られているため）。そのため <c>*Input.hlsl</c> が見つからないパスは警告を出して
        /// 気づけるようにしています。
        /// </para>
        /// </summary>
        private static string InjectVertexHook(string text, out int unanchoredPasses)
        {
            var sb = new StringBuilder();
            int cursor = 0;
            unanchoredPasses = 0;

            foreach (Match program in Regex.Matches(
                         text, "(HLSLPROGRAM|CGPROGRAM)(.*?)(ENDHLSL|ENDCG)", RegexOptions.Singleline))
            {
                string body = program.Groups[2].Value;

                sb.Append(text, cursor, program.Index - cursor);
                cursor = program.Index + program.Length;

                if (ShouldSkipPass(text, program.Index) || body.Contains(VertexInjectPath))
                {
                    sb.Append(program.Value);
                    continue;
                }

                sb.Append(program.Groups[1].Value);

                // Core.hlsl を引き込むのは *Input.hlsl なので、その最後の 1 本の直後を狙う。
                Match anchor = null;
                foreach (Match inc in Regex.Matches(
                             body,
                             "^[^\\S\\n]*#include(?:_with_pragmas)?\\s*\"[^\"]*Input\\.hlsl\"[^\\n]*$",
                             RegexOptions.Multiline | RegexOptions.IgnoreCase))
                {
                    anchor = inc;
                }

                if (anchor == null)
                {
                    // 判定できないパスは素通しする（ワープはかからないが壊しもしない）。
                    sb.Append(body);
                    unanchoredPasses++;
                }
                else
                {
                    int insertAt = anchor.Index + anchor.Length;
                    sb.Append(body, 0, insertAt);
                    sb.Append("\n#include \"").Append(VertexInjectPath).Append("\"");
                    sb.Append(body, insertAt, body.Length - insertAt);
                }

                sb.Append(program.Groups[3].Value);
            }

            sb.Append(text, cursor, text.Length - cursor);
            return sb.ToString();
        }

        /// <summary>
        /// この HLSLPROGRAM を含む Pass が ShadowCaster / Meta かどうかを、
        /// 直前に現れる LightMode タグから判定します。
        /// </summary>
        private static bool ShouldSkipPass(string text, int programIndex)
        {
            int passStart = text.LastIndexOf("Pass", programIndex, StringComparison.Ordinal);
            if (passStart < 0) passStart = 0;

            string header = text.Substring(passStart, programIndex - passStart);
            Match lightMode = Regex.Match(header,
                "\"LightMode\"\\s*=\\s*\"([^\"]+)\"", RegexOptions.Singleline);

            return lightMode.Success && s_SkipLightModes.Contains(lightMode.Groups[1].Value.Trim());
        }

        /// <summary>
        /// ソースパス由来の一意なシェーダー名を作ります。
        /// 元シェーダー内部の宣言名の末尾だけを使うと、異なるフォルダの同名シェーダー
        /// （例: <c>Lit</c> と <c>Particles/Lit</c>）が同じ <c>Omni/Radial/Lit</c> を取り合って
        /// 一方が他方を上書きしてしまいます。
        /// </summary>
        private static string GetUniqueShaderName(string srcPath)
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

        private static int FindBlockStart(string src, string blockName)
        {
            Match m = Regex.Match(src, "\\b" + Regex.Escape(blockName) + "\\b");
            if (!m.Success) return -1;
            return src.IndexOf('{', m.Index);
        }

        private static int FindMatchingBrace(string src, int openBracePos)
        {
            int depth = 0;
            for (int i = openBracePos; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}') { depth--; if (depth == 0) return i; }
            }
            return -1;
        }
    }
}
