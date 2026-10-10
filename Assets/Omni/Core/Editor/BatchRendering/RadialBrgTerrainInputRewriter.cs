using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// Terrain系Radial ShaderのBRG sidecar用に、URPの <c>TerrainLitInput.hlsl</c> を
    /// そのShaderに対してSRP Batcher互換となる複製へ変換します。
    /// </summary>
    /// <remarks>
    /// URPはTerrain componentがlayer値を供給する前提で、<c>_Splat0_ST</c> や <c>_Metallic0</c> などの
    /// Material propertyを <c>UnityPerMaterial</c> ではなく <c>_Terrain</c> cbufferへ置きます。
    /// SRP Batcherが必須のBRGは、Material propertyが別cbufferにあるShaderの描画を拒否し、Terrain系
    /// ShaderをMeshRendererへ割り当てた物体がマゼンタになります。一方でSRP Batcherは
    /// <c>UnityPerMaterial</c> の全変数がShaderLabのPropertiesに宣言されていることも要求します。
    /// <para>
    /// そのため、対象ShaderのPropertiesに宣言された <c>_Terrain</c> の変数だけを
    /// <c>UnityPerMaterial</c> の末尾へ移し、Terrain componentが供給する宣言外の変数
    /// （<c>_SmoothnessSource0</c> など）は <c>_Terrain</c> に残します。MeshRendererではLegacy経路でも
    /// これらは供給されないため、描画結果は変わりません。Propertiesの組はShaderごとに違うため、
    /// 複製はRadial ShaderのGUIDごとに作ります。include guardは元と同じにし、後続のpackage includeを
    /// 無効化します。元のpackage fileとRadial製品Shaderは変更しません。
    /// </para>
    /// </remarks>
    internal static class RadialBrgTerrainInputRewriter
    {
        /// <summary>置き換え対象のURP includeです。</summary>
        internal const string SourceIncludePath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl";

        private const string GeneratedIncludeDirectory =
            "Assets/Radial/BRG/Hlsl/com.unity.render-pipelines.universal/Shaders/Terrain";

        private static readonly Regex s_IncludePattern = new Regex(
            @"(?m)^(?<prefix>[ \t]*#[ \t]*include(?:_with_pragmas)?[ \t]+)""" +
            Regex.Escape(SourceIncludePath) + @"""");

        private static readonly Regex s_AnyInclude = new Regex(
            @"(?m)^[ \t]*#[ \t]*include(?:_with_pragmas)?[ \t]+""(?<path>[^""]+)""");

        private static readonly Regex s_Declaration = new Regex(
            @"^(?<indent>\s*)(?<type>(?:half|float|int|uint|bool|min16float)(?:[1-4](?:x[1-4])?)?)" +
            @"\s+(?<names>[^;/]+);\s*(?<comment>//.*)?$");

        private static readonly Regex s_Identifier = new Regex(@"^[A-Za-z_]\w*$");

        private static readonly Regex s_PropertyDeclaration = new Regex(
            @"^\s*(?:\[[^\]]*\]\s*)*(?<name>[A-Za-z_]\w*)\s*\(\s*""[^""]*""\s*,\s*(?<type>[A-Za-z0-9]+)");

        private static readonly HashSet<string> s_TextureTypes = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase) { "2D", "3D", "Cube", "2DArray", "CubeArray", "Any" };

        /// <summary>Radial ShaderのGUIDごとに生成する複製のpathです。</summary>
        internal static string GetGeneratedIncludePath(string shaderGuid)
        {
            return GeneratedIncludeDirectory + "/TerrainLitInput_" + shaderGuid + ".hlsl";
        }

        /// <summary>本文がURPのTerrainLitInputをincludeしているかを返します。</summary>
        internal static bool ContainsSourceInclude(string shaderText)
        {
            return !string.IsNullOrEmpty(shaderText) && s_IncludePattern.IsMatch(shaderText);
        }

        /// <summary>
        /// Shader本文のURP TerrainLitInput includeを、指定したBRG用複製へ置き換えます。
        /// </summary>
        /// <param name="shaderText">BRG Shaderとして生成中の本文。</param>
        /// <param name="generatedIncludePath">置き換え先の複製path。</param>
        /// <param name="rewritten">1件以上置き換えた場合true。</param>
        internal static string RewriteIncludes(
            string shaderText,
            string generatedIncludePath,
            out bool rewritten)
        {
            rewritten = false;
            if (string.IsNullOrEmpty(shaderText))
            {
                return shaderText;
            }

            bool found = false;
            string result = s_IncludePattern.Replace(shaderText, match =>
            {
                found = true;
                // include_with_pragmasでも複製にはpragmaが無いため、通常のincludeにします。
                string prefix = match.Groups["prefix"].Value.Replace(
                    "#include_with_pragmas", "#include");
                return prefix + "\"" + generatedIncludePath + "\"";
            });
            rewritten = found;
            return result;
        }

        /// <summary>
        /// ShaderLabのPropertiesブロックに宣言されたproperty名を返します。Textureは
        /// <c>_ST</c> と <c>_TexelSize</c> も宣言済みとして扱います。
        /// </summary>
        internal static HashSet<string> ExtractDeclaredProperties(string shaderText)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(shaderText))
            {
                return result;
            }

            Match properties = Regex.Match(shaderText, @"\bProperties\s*\{");
            if (!properties.Success)
            {
                return result;
            }

            int open = properties.Index + properties.Length - 1;
            int depth = 0;
            int close = -1;
            for (int index = open; index < shaderText.Length; index++)
            {
                if (shaderText[index] == '{')
                {
                    depth++;
                }
                else if (shaderText[index] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        close = index;
                        break;
                    }
                }
            }

            if (close < 0)
            {
                return result;
            }

            string block = shaderText.Substring(open + 1, close - open - 1);
            foreach (string line in SplitLines(block))
            {
                Match declaration = s_PropertyDeclaration.Match(line);
                if (!declaration.Success)
                {
                    continue;
                }

                string name = declaration.Groups["name"].Value;
                result.Add(name);
                if (s_TextureTypes.Contains(declaration.Groups["type"].Value))
                {
                    result.Add(name + "_ST");
                    result.Add(name + "_TexelSize");
                }
            }

            return result;
        }

        /// <summary>
        /// URPのTerrainLitInput.hlsl本文から、指定Propertiesに対するBRG用複製を作ります。
        /// 構造が想定と違う場合は部分変換せず失敗します。
        /// </summary>
        /// <param name="sourceText">URP package内のTerrainLitInput.hlsl本文。</param>
        /// <param name="declaredProperties">対象ShaderのPropertiesに宣言された名前。</param>
        /// <param name="generated">成功時の複製本文。</param>
        /// <param name="movedProperties">UnityPerMaterialへ移した変数。0件なら複製は不要です。</param>
        /// <param name="reason">失敗理由。</param>
        internal static bool TryBuild(
            string sourceText,
            ISet<string> declaredProperties,
            out string generated,
            out List<string> movedProperties,
            out string reason)
        {
            generated = null;
            movedProperties = new List<string>();
            reason = string.Empty;
            if (string.IsNullOrEmpty(sourceText))
            {
                reason = "TerrainLitInput.hlsl is empty.";
                return false;
            }

            if (declaredProperties == null)
            {
                declaredProperties = new HashSet<string>();
            }

            string newline = "\n";
            if (sourceText.IndexOf("\r\n", StringComparison.Ordinal) >= 0)
            {
                newline = "\r\n";
            }

            foreach (Match include in s_AnyInclude.Matches(sourceText))
            {
                string path = include.Groups["path"].Value;
                if (!path.StartsWith("Packages/", StringComparison.Ordinal) &&
                    !path.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    reason = "TerrainLitInput.hlsl has a relative include that cannot be relocated: " +
                        path;
                    return false;
                }
            }

            List<string> lines = SplitLines(sourceText);
            if (!TryFindBlock(lines, "UnityPerMaterial", out int materialStart, out int materialEnd,
                    out reason) ||
                !TryFindBlock(lines, "_Terrain", out int terrainStart, out int terrainEnd,
                    out reason))
            {
                return false;
            }

            var moved = new List<string>();
            var terrainBody = new List<string>();
            int depth = 0;
            for (int index = terrainStart + 1; index < terrainEnd; index++)
            {
                string line = lines[index];
                string trimmed = line.Trim();
                if (trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    string directive = trimmed.Substring(1).TrimStart();
                    if (directive.StartsWith("if", StringComparison.Ordinal))
                    {
                        depth++;
                    }
                    else if (directive.StartsWith("endif", StringComparison.Ordinal))
                    {
                        depth--;
                        if (depth < 0)
                        {
                            reason = "Unbalanced #endif in the _Terrain cbuffer.";
                            return false;
                        }
                    }
                    else if (depth == 0)
                    {
                        reason = "Unsupported preprocessor directive in the _Terrain cbuffer: " +
                            trimmed;
                        return false;
                    }

                    terrainBody.Add(line);
                    continue;
                }

                string code = StripComment(trimmed);
                if (code.Length == 0)
                {
                    terrainBody.Add(line);
                    continue;
                }

                if (depth > 0)
                {
                    // 条件付きのMaterial propertyを移すとPassごとにUnityPerMaterialの形が変わるため、
                    // 推測で扱わず失敗します。
                    string conditionalProperty = FindDeclaredToken(code, declaredProperties);
                    if (conditionalProperty != null)
                    {
                        reason = "Material property " + conditionalProperty +
                            " is declared conditionally in the _Terrain cbuffer.";
                        return false;
                    }

                    terrainBody.Add(line);
                    continue;
                }

                Match declaration = s_Declaration.Match(line);
                if (!declaration.Success)
                {
                    string unknownProperty = FindDeclaredToken(code, declaredProperties);
                    if (unknownProperty != null)
                    {
                        reason = "Cannot parse the _Terrain declaration of Material property " +
                            unknownProperty + ": " + trimmed;
                        return false;
                    }

                    terrainBody.Add(line);
                    continue;
                }

                string indent = declaration.Groups["indent"].Value;
                string type = declaration.Groups["type"].Value;
                var kept = new List<string>();
                foreach (string rawName in declaration.Groups["names"].Value.Split(','))
                {
                    string name = rawName.Trim();
                    if (!s_Identifier.IsMatch(name))
                    {
                        reason = "Unsupported declaration in the _Terrain cbuffer: " + trimmed;
                        return false;
                    }

                    if (declaredProperties.Contains(name))
                    {
                        moved.Add(indent + type + " " + name + ";");
                        movedProperties.Add(name);
                    }
                    else
                    {
                        kept.Add(name);
                    }
                }

                if (kept.Count > 0)
                {
                    terrainBody.Add(indent + type + " " + string.Join(", ", kept) + ";");
                }
            }

            if (depth != 0)
            {
                reason = "Unbalanced #if in the _Terrain cbuffer.";
                return false;
            }

            var output = new List<string>();
            output.Add("// Generated by Omni RadialBrgTerrainInputRewriter for Scene BRG sidecars.");
            output.Add("// Source: " + SourceIncludePath);
            output.Add("// Material properties of the _Terrain cbuffer are moved into UnityPerMaterial");
            output.Add("// so that BatchRendererGroup accepts Terrain shaders on MeshRenderers. Do not edit.");
            for (int index = 0; index < lines.Count; index++)
            {
                if (index == materialEnd && moved.Count > 0)
                {
                    output.Add("    // Omni BRG: Material properties moved from the _Terrain cbuffer.");
                    output.AddRange(moved);
                    output.Add(lines[index]);
                    continue;
                }

                if (index == terrainStart)
                {
                    output.Add(lines[index]);
                    output.AddRange(terrainBody);
                    output.Add(lines[terrainEnd]);
                    index = terrainEnd;
                    continue;
                }

                output.Add(lines[index]);
            }

            generated = string.Join(newline, output);
            if (!generated.EndsWith(newline, StringComparison.Ordinal))
            {
                generated += newline;
            }

            return true;
        }

        private static string StripComment(string code)
        {
            int comment = code.IndexOf("//", StringComparison.Ordinal);
            if (comment < 0)
            {
                return code;
            }

            return code.Substring(0, comment).Trim();
        }

        private static string FindDeclaredToken(string code, ISet<string> declaredProperties)
        {
            foreach (Match token in Regex.Matches(code, @"[A-Za-z_]\w*"))
            {
                if (declaredProperties.Contains(token.Value))
                {
                    return token.Value;
                }
            }

            return null;
        }

        private static bool TryFindBlock(
            List<string> lines,
            string name,
            out int start,
            out int end,
            out string reason)
        {
            start = -1;
            end = -1;
            reason = string.Empty;
            var begin = new Regex(@"^\s*CBUFFER_START\s*\(\s*" + Regex.Escape(name) + @"\s*\)\s*$");
            for (int index = 0; index < lines.Count; index++)
            {
                if (!begin.IsMatch(lines[index]))
                {
                    continue;
                }

                if (start >= 0)
                {
                    reason = $"TerrainLitInput.hlsl declares CBUFFER_START({name}) more than once.";
                    return false;
                }

                start = index;
            }

            if (start < 0)
            {
                reason = $"TerrainLitInput.hlsl does not declare CBUFFER_START({name}).";
                return false;
            }

            for (int index = start + 1; index < lines.Count; index++)
            {
                string trimmed = lines[index].Trim();
                if (trimmed.StartsWith("CBUFFER_START", StringComparison.Ordinal))
                {
                    break;
                }

                if (trimmed == "CBUFFER_END")
                {
                    end = index;
                    return true;
                }
            }

            reason = $"CBUFFER_START({name}) in TerrainLitInput.hlsl has no CBUFFER_END.";
            return false;
        }

        private static List<string> SplitLines(string text)
        {
            var lines = new List<string>();
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }

            return lines;
        }
    }
}
