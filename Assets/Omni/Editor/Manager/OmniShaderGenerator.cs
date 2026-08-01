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
    /// ラッパー方式: 元シェーダーから HLSL を抽出し、RadialWarp を注入したラッパーシェーダーを生成します。
    /// </summary>
    public static class OmniShaderGenerator
    {
        private static readonly string RadialProperties = @"
        [HideInInspector] _RadialGlobal_CameraPos(""_RadialGlobal_CameraPos"", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialScale(""_RadialGlobal_RadialScale"", Float) = 1
        [HideInInspector] _RadialGlobal_Mode(""_RadialGlobal_Mode"", Float) = 2
        [HideInInspector] _RadialGlobal_NearClip(""_RadialGlobal_NearClip"", Float) = 0.01
        [HideInInspector] _RadialGlobal_LinearRadius(""_RadialGlobal_LinearRadius"", Float) = 10
        [HideInInspector] _RadialGlobal_ViewScale(""_RadialGlobal_ViewScale"", Float) = 1
        [HideInInspector] _RadialGlobal_PrevCameraPos(""_RadialGlobal_PrevCameraPos"", Vector) = (0, 0, 0, 0)";

        private const string WarpDefine =
            "// SCALESPACE_RADIAL_REDIRECT_CLIP を有効にしてから RadialInject.hlsl を include すると\n" +
            "// TransformWorldToHClip(x) が自動で TransformWorldToHClip(RadialWarp(...)(x)) に置き換わる\n" +
            "#define SCALESPACE_RADIAL_REDIRECT_CLIP\n" +
            "#include \"Assets/Omni/Runtime/Sharders/RadialInject.hlsl\"\n";

        public static string Generate(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath)) return null;
            if (Omni.Converter.RadialMaterialConverter.ShouldSkip(shaderPath)) return null;

            if (shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return CopyOnly(shaderPath);
            if (!shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return null;

            if (IsStandardPipelineShader(shaderPath)) return GenerateStandardAlias(shaderPath);
            return GenerateWrapper(shaderPath);
        }

        private static string CopyOnly(string srcPath)
        {
            string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath);
            EnsureDir(dstPath);
            try
            {
                // 1. まずコピー
                File.Copy(Path.GetFullPath(srcPath), Path.GetFullPath(dstPath), overwrite: true);

                // 2. 注入（インポート前にファイルを編集）
                OmniShaderGraphInjector.InjectRadialWarp(dstPath);

                // 3. 注入完了後にインポート
                AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);

                return dstPath;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[OmniShaderGen] コピー失敗: {srcPath}\n{ex}");
                return null;
            }
        }

        // ── ラッパー生成 ─────────────────────────────────────

        private static string GenerateStandardAlias(string srcPath)
        {
            string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath);
            EnsureDir(dstPath);
            try
            {
                string source = File.ReadAllText(Path.GetFullPath("Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader"));
                string name = Path.GetFileNameWithoutExtension(srcPath);
                string alias = source.Replace("Shader \"Omni/RadialGlobalLit\"", "Shader \"Omni/Radial/" + name + "\"");
                if (WriteGeneratedText(dstPath, alias))
                {
                    AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                }
                return dstPath;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[OmniShaderGen] Standard alias generation failed: {srcPath}\n{ex}");
                return null;
            }
        }

        private static bool IsStandardPipelineShader(string shaderPath)
        {
            if (!shaderPath.StartsWith("Packages/com.unity.render-pipelines.universal/", StringComparison.OrdinalIgnoreCase))
                return false;

            string name = Path.GetFileNameWithoutExtension(shaderPath);
            return name.Equals("Lit", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("SimpleLit", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("BakedLit", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("ComplexLit", StringComparison.OrdinalIgnoreCase);
        }

        private static string GenerateWrapper(string srcPath)
        {
            string srcFull = Path.GetFullPath(srcPath);
            string dstPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath);
            EnsureDir(dstPath);

            try
            {
                string srcText = File.ReadAllText(srcFull);

                // 1. HLSL ブロックを抽出して .hlsl ファイルに保存
                var hlslBlocks = ExtractHlslBlocks(srcText);
                string hlslDir = Path.GetDirectoryName(dstPath);
                string baseName = Path.GetFileNameWithoutExtension(srcPath);
                var hlslPaths = new List<string>();

                for (int i = 0; i < hlslBlocks.Count; i++)
                {
                    string hlslPath = Path.Combine(hlslDir, $"{baseName}_Pass{i}.hlsl")
                        .Replace('\\', '/');
                    if (WriteGeneratedText(hlslPath, hlslBlocks[i].Content))
                    {
                        AssetDatabase.ImportAsset(hlslPath, ImportAssetOptions.ForceUpdate);
                    }
                    hlslPaths.Add(hlslPath);
                }

                // 2. Properties 抽出
                string properties = ExtractProperties(srcText);

                // 3. HLSL ブロックがなければコピーのみ（空パス等）
                if (hlslBlocks.Count == 0)
                {
                    if (CopyGeneratedFile(srcFull, dstPath))
                    {
                        AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                    }
                    return dstPath;
                }

                // 4. ラッパーシェーダー生成
                // シェーダー名は元シェーダー内部の "Shader "..."" 宣言の末尾セグメントだけを
                // 使うと衝突する（例: "Universal Render Pipeline/Lit" と
                // "Universal Render Pipeline/Particles/Lit" が両方 "Lit" になり、
                // 生成物が同名 "Omni/Radial/Lit" を名乗って一方が他方を上書き/混同される）。
                // ソースファイルパスに由来する一意な名前を使う。
                string uniqueShaderName = GetUniqueShaderName(srcPath);
                string wrapper = BuildWrapper(uniqueShaderName, properties, hlslBlocks, hlslPaths, srcText);
                if (WriteGeneratedText(dstPath, wrapper))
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

        // ── HLSL ブロック抽出 ───────────────────────────────

        private struct HlslBlock
        {
            public string PragmaLine;  // #pragma vertex/fragment 行
            public string Content;    // HLSL コード（#pragma 含む）
            public string PassTags;   // パスの Tags { } 内の文字列
        }

        private static List<HlslBlock> ExtractHlslBlocks(string src)
        {
            var blocks = new List<HlslBlock>();
            var matches = Regex.Matches(src,
                @"(HLSLPROGRAM|CGPROGRAM)\s*\n(.*?)\n\s*(ENDHLSL|ENDCG)",
                RegexOptions.Singleline);

            for (int i = 0; i < matches.Count; i++)
            {
                string content = matches[i].Groups[2].Value;

                // #pragma 行を探す
                string pragmaLine = "";
                var pragmaMatch = Regex.Match(content,
                    @"^.*#pragma\s+(vertex|fragment).*$", RegexOptions.Multiline);
                if (pragmaMatch.Success) pragmaLine = pragmaMatch.Value;

                blocks.Add(new HlslBlock
                {
                    PragmaLine = pragmaLine,
                    Content = content,
                });
            }

            return blocks;
        }

        // ── Properties 抽出 ──────────────────────────────────

        private static string ExtractProperties(string src)
        {
            int propBrace = FindBlockStart(src, "Properties");
            if (propBrace < 0) return "";

            int propEnd = FindMatchingBrace(src, propBrace);
            if (propEnd < 0) return "";

            string props = src.Substring(propBrace + 1, propEnd - propBrace - 1).Trim();
            // コメント行を除去
            props = Regex.Replace(props, @"^\s*//.*$", "", RegexOptions.Multiline);
            props = props.Trim();
            return props;
        }

        // ── ラッパー構築 ─────────────────────────────────────

        private static string BuildWrapper(
            string shaderName, string properties,
            List<HlslBlock> blocks, List<string> hlslPaths, string srcText)
        {
            var sb = new StringBuilder();

            // ヘッダー
            sb.AppendLine("// <auto-generated>");
            sb.AppendLine("// Omni Radial ラッパーシェーダー（自動生成）");
            sb.AppendLine("// 元シェーダー: " + shaderName);
            sb.AppendLine("// このファイルの HLSL 部分は編集しないでください。");
            sb.AppendLine("// HLSL コードは同フォルダの *_PassN.hlsl に抽出されています。");
            sb.AppendLine("// </auto-generated>");
            sb.AppendLine();

            // Shader 名
            sb.AppendLine($"Shader \"Omni/Radial/{shaderName}\"");
            sb.AppendLine("{");

            // Properties
            sb.AppendLine("    Properties");
            sb.AppendLine("    {");
            if (!string.IsNullOrEmpty(properties))
            {
                string[] propLines = properties.Split('\n');
                for (int i = 0; i < propLines.Length; i++)
                {
                    string line = propLines[i].Trim();
                    if (!string.IsNullOrEmpty(line))
                        sb.AppendLine($"        {line}");
                }
            }
            sb.AppendLine(RadialProperties.TrimEnd());
            sb.AppendLine("    }");
            sb.AppendLine();

            // SubShader — 元シェーダーの Tags を引き継ぎ ScaleSpaceRadial を追加
            string originalTags = ExtractSubShaderTags(srcText);
            sb.AppendLine("    SubShader");
            sb.AppendLine("    {");
            sb.Append("        Tags { ");
            if (!string.IsNullOrEmpty(originalTags))
            {
                sb.Append(originalTags);
                sb.Append(" ");
            }
            sb.AppendLine("\"ScaleSpaceRadial\" = \"True\" }");
            sb.AppendLine();

            // LOD / Cull 等を元から抽出
            string lod = ExtractSimpleTag(srcText, "LOD");
            if (!string.IsNullOrEmpty(lod))
                sb.AppendLine($"        {lod}");

            for (int i = 0; i < blocks.Count; i++)
            {
                sb.AppendLine("        Pass");
                sb.AppendLine("        {");

                // 元パスの Tags と状態を抽出
                string passTags = ExtractPassState(srcText, i);
                if (!string.IsNullOrEmpty(passTags))
                {
                    string[] lines = passTags.Split('\n');
                    for (int j = 0; j < lines.Length; j++)
                    {
                        string line = lines[j].Trim();
                        if (!string.IsNullOrEmpty(line))
                            sb.AppendLine($"            {line}");
                    }
                }
                else
                {
                    sb.AppendLine("            Cull Back");
                    sb.AppendLine("            ZTest LEqual");
                    sb.AppendLine("            ZWrite On");
                }

                sb.AppendLine();
                sb.AppendLine("            HLSLPROGRAM");
                sb.AppendLine(WarpDefine);
                sb.AppendLine();

                // 元の #pragma をコピー
                string hlslPath = hlslPaths[i];
                sb.AppendLine($"            #include \"{hlslPath}\"");
                sb.AppendLine("            ENDHLSL");
                sb.AppendLine("        }");
                sb.AppendLine();
            }

            sb.AppendLine("    }");  // SubShader
            sb.AppendLine();

            // Fallback
            string fallback = ExtractSimpleTag(srcText, "FallBack");
            if (!string.IsNullOrEmpty(fallback))
                sb.AppendLine($"    {fallback}");
            else
                sb.AppendLine("    FallBack \"Hidden/Universal Render Pipeline/FallbackError\"");

            // CustomEditor（URP Lit の ShaderGUI を引き継ぐ）
            string customEditor = ExtractSimpleTag(srcText, "CustomEditor");
            if (!string.IsNullOrEmpty(customEditor))
                sb.AppendLine($"    {customEditor}");

            sb.AppendLine("}");

            return sb.ToString();
        }

        // ── 元シェーダーから情報抽出 ────────────────────────

        /// <summary>
        /// 元シェーダーの SubShader Tags { } 内のキー・バリューを抽出します。
        /// </summary>
        private static string ExtractSubShaderTags(string src)
        {
            // SubShader { ... Tags { ... } ... } — Tags の { } はネストなし
            var match = Regex.Match(src,
                @"SubShader\s*\{.*?Tags\s*\{([^}]*)\}",
                RegexOptions.Singleline);
            if (!match.Success) return "";

            string tagsContent = match.Groups[1].Value.Trim();
            if (string.IsNullOrEmpty(tagsContent)) return "";

            // キー・バリューを抽出し、ScaleSpaceRadial のみ除去する（後段で必ず付け足すため）。
            // RenderPipeline は除去しない: URPはSubShaderの互換性判定にこのタグを使うため、
            // 落とすとSubShaderが非互換とみなされFallbackError（単色ピンク）に落ちる。
            var filtered = new System.Text.StringBuilder();
            var pairRegex = Regex.Matches(tagsContent,
                @"""([^""]+)""\s*=\s*""([^""]*)""");
            for (int i = 0; i < pairRegex.Count; i++)
            {
                string key = pairRegex[i].Groups[1].Value.Trim();
                string value = pairRegex[i].Groups[2].Value.Trim();
                if (key.Equals("ScaleSpaceRadial", StringComparison.OrdinalIgnoreCase)) continue;

                if (filtered.Length > 0) filtered.Append(" ");
                filtered.Append($"\"{key}\" = \"{value}\"");
            }

            return filtered.ToString();
        }

        /// <summary>
        /// ソースファイルパスに由来する一意なシェーダー名を生成します
        /// （"Packages/" / "Assets/" プレフィックスと拡張子を除いたパス）。
        /// 元シェーダー内部の宣言名（末尾セグメントのみ）を使うと、
        /// 異なるフォルダの同名シェーダー（例: Lit と Particles/Lit）が
        /// 衝突して同じ "Omni/Radial/X" 名を名乗ってしまう。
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

        private static string ExtractSimpleTag(string src, string tagName)
        {
            var match = Regex.Match(src, $@"^\s*{tagName}\s+.+$", RegexOptions.Multiline);
            return match.Success ? match.Value.Trim() : "";
        }

        private static string ExtractPassState(string src, int passIndex)
        {
            // 各 Pass の Tags { }, Cull, ZTest, ZWrite 等を抽出
            var passMatches = Regex.Matches(src,
                @"Pass\s*\{([^}]*(?:\{[^}]*\}[^}]*)*)\}",
                RegexOptions.Singleline);
            // 上記はネストが不完全。簡易版: Pass { ... } の外側だけ
            // 実用的には、HLSLPROGRAM の位置でパスを数えて前後の状態行を拾う

            var hlslMatches = Regex.Matches(src,
                @"(HLSLPROGRAM|CGPROGRAM)", RegexOptions.Multiline);
            if (passIndex >= hlslMatches.Count) return "";

            int hlslPos = hlslMatches[passIndex].Index;

            // この HLSLPROGRAM より前で、直前の Pass { から Cull/ZTest/ZWrite/ColorMask/Stencil 等を
            string before = src.Substring(0, hlslPos);
            int passStart = before.LastIndexOf("Pass", StringComparison.Ordinal);
            if (passStart < 0) return "";

            string passHeader = before.Substring(passStart);
            var stateLines = new List<string>();
            var stateRegex = new Regex(@"^\s*(Cull|ZTest|ZWrite|ZClip|ColorMask|Stencil)\s+.+$",
                RegexOptions.Multiline);
            var sm = stateRegex.Matches(passHeader);
            for (int i = 0; i < sm.Count; i++)
                stateLines.Add(sm[i].Value);

            return string.Join("\n", stateLines);
        }

        private static bool CopyGeneratedFile(string sourcePath, string destinationPath)
        {
            return WriteGeneratedText(destinationPath, File.ReadAllText(Path.GetFullPath(sourcePath)));
        }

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
            int nameIdx = src.IndexOf(blockName, StringComparison.OrdinalIgnoreCase);
            if (nameIdx < 0) return -1;
            int brace = src.IndexOf('{', nameIdx);
            return brace;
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
