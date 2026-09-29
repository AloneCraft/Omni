using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Development.ShaderManufacturing
{
    /// <summary>
    /// Shader の Pass・stage ごとの keyword 集合を、コンパイラが見た形（<see cref="ShaderUtil.GetPassKeywords"/>）で集めます。
    /// 本文の <c>#pragma</c> 行ではなく、<c>#include_with_pragmas</c> や <c>#pragma target</c> で入る組込み keyword も含みます。
    /// Omni Shader Variant Policy（Docs/ShaderVariantPolicy.md）の R09（fork は原本と同じ keyword 集合）の検査に使います。
    /// </summary>
    internal static class OmniShaderKeywordInventory
    {
        internal static readonly ShaderType[] Stages = { ShaderType.Vertex, ShaderType.Fragment };

        private static readonly Regex s_Declaration = new Regex(
            "^\\s*#pragma\\s+(multi_compile|shader_feature)(_local)?(_vertex|_fragment)?\\s+(.+?)\\s*$",
            RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>1つの Pass の1つの stage の keyword 集合。</summary>
        internal sealed class PassStage
        {
            internal string Key;
            internal string PassName;
            internal ShaderType Stage;
            internal SortedSet<string> Keywords = new SortedSet<string>(StringComparer.Ordinal);
        }

        /// <summary>fork と原本の、同じ Pass・stage の差。</summary>
        internal sealed class Difference
        {
            internal string Key;
            internal List<string> OnlyFork = new List<string>();
            internal List<string> OnlySource = new List<string>();
        }

        /// <summary>fork と原本の比較結果。</summary>
        internal sealed class PairComparison
        {
            internal Shader Source;
            internal Shader Fork;
            internal List<Difference> Differences = new List<Difference>();
            internal List<string> ForkOnlyPasses = new List<string>();
            internal List<string> SourceOnlyPasses = new List<string>();
            internal int ComparedPassStages;

            internal bool Matches => this.Differences.Count == 0 && this.SourceOnlyPasses.Count == 0;
        }

        /// <summary>
        /// Shader の全 Pass・stage の keyword 集合を返します。キーは「SubShader 番号/Pass 名/stage」。名前の無い Pass は番号で、
        /// 同じ名前の2つ目以降は「名前~n」で表します。
        /// </summary>
        internal static List<PassStage> Collect(Shader shader)
        {
            var result = new List<PassStage>();
            if (shader == null)
            {
                return result;
            }

            ShaderData data = ShaderUtil.GetShaderData(shader);
            for (int subshaderIndex = 0; subshaderIndex < data.SubshaderCount; subshaderIndex++)
            {
                ShaderData.Subshader subshader = data.GetSubshader(subshaderIndex);
                var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
                {
                    ShaderData.Pass pass = subshader.GetPass(passIndex);
                    string name = string.IsNullOrEmpty(pass.Name) ? "#" + passIndex : pass.Name;
                    // 同じ名前の Pass が複数ある（LightMode だけ違う DepthNormalsOnly など）ので、出現順で区別する。
                    occurrences.TryGetValue(name, out int occurrence);
                    occurrences[name] = occurrence + 1;
                    if (occurrence > 0)
                    {
                        name += "~" + (occurrence + 1);
                    }
                    var id = new PassIdentifier((uint)subshaderIndex, (uint)passIndex);
                    foreach (ShaderType stage in Stages)
                    {
                        var entry = new PassStage
                        {
                            Key = subshaderIndex + "/" + name + "/" + stage,
                            PassName = name,
                            Stage = stage,
                        };
                        foreach (LocalKeyword keyword in ShaderUtil.GetPassKeywords(shader, in id, stage))
                        {
                            entry.Keywords.Add(keyword.name);
                        }

                        result.Add(entry);
                    }
                }
            }

            return result;
        }

        /// <summary>目録の組（原本 → Radial fork）を比べます。原本に無い Pass（Omni が足した Pass）は ForkOnlyPasses に出します。</summary>
        internal static PairComparison Compare(Shader source, Shader fork)
        {
            var comparison = new PairComparison { Source = source, Fork = fork };
            Dictionary<string, PassStage> sourceStages = Collect(source).ToDictionary(entry => entry.Key, StringComparer.Ordinal);
            Dictionary<string, PassStage> forkStages = Collect(fork).ToDictionary(entry => entry.Key, StringComparer.Ordinal);
            foreach (KeyValuePair<string, PassStage> pair in sourceStages)
            {
                if (!forkStages.TryGetValue(pair.Key, out PassStage forkStage))
                {
                    comparison.SourceOnlyPasses.Add(pair.Key);
                    continue;
                }

                comparison.ComparedPassStages++;
                var difference = new Difference { Key = pair.Key };
                difference.OnlyFork.AddRange(forkStage.Keywords.Except(pair.Value.Keywords));
                difference.OnlySource.AddRange(pair.Value.Keywords.Except(forkStage.Keywords));
                if (difference.OnlyFork.Count > 0 || difference.OnlySource.Count > 0)
                {
                    comparison.Differences.Add(difference);
                }
            }

            comparison.ForkOnlyPasses.AddRange(forkStages.Keys.Where(key => !sourceStages.ContainsKey(key)));
            return comparison;
        }

        /// <summary>目録（OmniShaderCatalog）の全組を比べます。目録が無ければ空。</summary>
        internal static List<PairComparison> CompareCatalog()
        {
            var result = new List<PairComparison>();
            OmniShaderCatalog catalog = OmniShaderCatalogResolver.Catalog;
            if (catalog == null)
            {
                return result;
            }

            foreach (OmniShaderCatalog.Entry entry in catalog.Entries)
            {
                if (entry?.SourceShader != null && entry.OmniShader != null)
                {
                    result.Add(Compare(entry.SourceShader, entry.OmniShader));
                }
            }

            return result;
        }

        /// <summary>
        /// 目録の URP 原本が使う keyword の和集合です。手書き Shader の宣言のうち、これだけでできた行は URP の軸
        /// （Omni が所有しない）として Budget から除きます。
        /// </summary>
        internal static HashSet<string> UrpOwnedKeywords()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            OmniShaderCatalog catalog = OmniShaderCatalogResolver.Catalog;
            if (catalog == null)
            {
                return result;
            }

            foreach (OmniShaderCatalog.Entry entry in catalog.Entries)
            {
                foreach (PassStage stage in Collect(entry?.SourceShader))
                {
                    result.UnionWith(stage.Keywords);
                }
            }

            return result;
        }

        /// <summary>
        /// 本文に書かれた keyword 宣言の、プログラム（HLSLPROGRAM）ごとの選択肢数の積を返します。include の宣言は含みません。
        /// <paramref name="urpOwned"/> を渡すと、その keyword だけでできた行（URP の軸）を除いた、Omni が書いた軸だけの積になります。
        /// 手書き Shader の Budget（宣言上の積）に使います。
        /// </summary>
        internal static List<KeyValuePair<string, long>> DeclaredProducts(string shaderPath, HashSet<string> urpOwned = null)
        {
            var result = new List<KeyValuePair<string, long>>();
            if (!File.Exists(shaderPath))
            {
                return result;
            }

            string text = File.ReadAllText(shaderPath);
            string[] programs = Regex.Split(text, "\\b(?:HLSLPROGRAM|CGPROGRAM)\\b");
            for (int index = 1; index < programs.Length; index++)
            {
                string body = programs[index];
                int end = body.IndexOf("ENDHLSL", StringComparison.Ordinal);
                if (end < 0)
                {
                    end = body.IndexOf("ENDCG", StringComparison.Ordinal);
                }

                if (end >= 0)
                {
                    body = body.Substring(0, end);
                }

                long product = 1;
                foreach (Match match in s_Declaration.Matches(body))
                {
                    string[] options = match.Groups[4].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (urpOwned != null &&
                        options.All(option => option.Trim('_').Length == 0 || urpOwned.Contains(option)))
                    {
                        continue;
                    }

                    int count = options.Length;
                    // shader_feature の 1語は「_ と その keyword」の 2 択。
                    if (match.Groups[1].Value == "shader_feature" && count == 1)
                    {
                        count = 2;
                    }

                    product *= Math.Max(1, count);
                }

                result.Add(new KeyValuePair<string, long>("program#" + index, product));
            }

            return result;
        }
    }
}
