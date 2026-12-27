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
    /// Omni Shader Variant Policy（DevelopmentDocs/ShaderVariantPolicy.md）の R09（fork は原本と同じ keyword 集合）と
    /// R01（Unity が宣言しない keyword は台帳に登録する）の検査に使います。
    /// </summary>
    internal static class OmniShaderKeywordInventory
    {
        internal const string LedgerPath = "ProjectSettings/Omni/ShaderKeywordLedger.json";

        internal static readonly ShaderType[] Stages = { ShaderType.Vertex, ShaderType.Fragment };

        private static readonly Regex s_PassStart = new Regex("\\bPass\\s*\\{", RegexOptions.Compiled);
        private static readonly Regex s_PassName = new Regex("Name\\s+\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex s_Target = new Regex("#pragma\\s+target\\s+([0-9.]+)", RegexOptions.Compiled);

        /// <summary>台帳（<see cref="LedgerPath"/>）。URP 原本と fork の差、Omni 由来の keyword を理由つきで許す。</summary>
        [Serializable]
        internal sealed class Ledger
        {
            public string[] omniKeywords = Array.Empty<string>();
            public AddedPass[] addedPasses = Array.Empty<AddedPass>();
            public ReplacedPass[] replacedPasses = Array.Empty<ReplacedPass>();
            public RaisedTarget[] raisedTargets = Array.Empty<RaisedTarget>();
        }

        [Serializable]
        internal sealed class AddedPass
        {
            public string pass;
            public string reason;
        }

        [Serializable]
        internal sealed class ReplacedPass
        {
            public string sourcePass;
            public string forkPass;
            public string reason;
        }

        [Serializable]
        internal sealed class RaisedTarget
        {
            public string to;
            public string reason;
        }

        internal static Ledger LoadLedger()
        {
            if (!File.Exists(LedgerPath))
            {
                throw new FileNotFoundException("Shader keyword ledger is missing: " + LedgerPath);
            }

            return JsonUtility.FromJson<Ledger>(File.ReadAllText(LedgerPath)) ?? new Ledger();
        }

        /// <summary>
        /// Shader 本文の Pass ごとの最大の <c>#pragma target</c> を返します（名前の無い Pass は番号、同じ名前は「名前~n」）。
        /// target は keyword の軸を増やしうるので（R15）、fork が原本より上げていないかを見るのに使います。
        /// </summary>
        internal static Dictionary<string, float> PassTargets(Shader shader)
        {
            var result = new Dictionary<string, float>(StringComparer.Ordinal);
            string path = shader != null ? AssetDatabase.GetAssetPath(shader) : null;
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                return result;
            }

            string physical = FileUtil.GetPhysicalPath(path);
            if (!File.Exists(physical))
            {
                return result;
            }

            string text = File.ReadAllText(physical);
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            int passIndex = 0;
            foreach (Match start in s_PassStart.Matches(text))
            {
                string rest = text.Substring(start.Index + start.Length);
                int end = rest.IndexOf("ENDHLSL", StringComparison.Ordinal);
                string body = end >= 0 ? rest.Substring(0, end) : rest;
                Match nameMatch = s_PassName.Match(body.Length > 400 ? body.Substring(0, 400) : body);
                string name = nameMatch.Success ? nameMatch.Groups[1].Value : "#" + passIndex;
                occurrences.TryGetValue(name, out int occurrence);
                occurrences[name] = occurrence + 1;
                if (occurrence > 0)
                {
                    name += "~" + (occurrence + 1);
                }

                float max = 0f;
                foreach (Match target in s_Target.Matches(body))
                {
                    if (float.TryParse(target.Groups[1].Value, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float value))
                    {
                        max = Math.Max(max, value);
                    }
                }

                result[name] = max;
                passIndex++;
            }

            return result;
        }

        private static readonly Regex s_Declaration = new Regex(
            "^\\s*#pragma\\s+(multi_compile|shader_feature)(_local)?(_vertex|_fragment)?\\s+(.+?)\\s*$",
            RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>1つの Pass の1つの stage の keyword 集合。</summary>
        internal sealed class PassStage
        {
            internal string Key;
            internal string PassName;
            internal int SubshaderIndex;
            internal ShaderType Stage;
            internal SortedSet<string> Keywords = new SortedSet<string>(StringComparer.Ordinal);
        }

        /// <summary>
        /// この Shader 自身が持つ SubShader の数。ShaderData と Shader.subshaderCount は Fallback 先の SubShader も数えるので、
        /// ShaderLab の本文なら最上位の <c>SubShader</c> ブロックを数え、Shader Graph などは Fallback 先の数を引く。
        /// </summary>
        private static int OwnSubshaderCount(Shader shader, ShaderData data)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            if (path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                string physical = FileUtil.GetPhysicalPath(path);
                if (File.Exists(physical))
                {
                    return CountTopLevelSubShaders(File.ReadAllText(physical));
                }
            }

            Shader fallback = Shader.Find(ShaderGraphFallbackName);
            int fallbackCount = fallback != null && fallback != shader ? ShaderUtil.GetShaderData(fallback).SubshaderCount : 0;
            return Math.Max(0, data.SubshaderCount - fallbackCount);
        }

        private const string ShaderGraphFallbackName = "Hidden/Shader Graph/FallbackError";

        private static readonly Regex s_UsePass = new Regex("^\\s*UsePass\\s+\"([^\"]+)\"", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>ShaderLab の本文の <c>UsePass "Shader/PASS"</c> で借りた Pass の名前（大文字小文字は区別しない）。</summary>
        private static HashSet<string> UsePassNames(Shader shader)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string path = AssetDatabase.GetAssetPath(shader);
            if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                return result;
            }

            string physical = FileUtil.GetPhysicalPath(path);
            if (!File.Exists(physical))
            {
                return result;
            }

            foreach (Match match in s_UsePass.Matches(File.ReadAllText(physical)))
            {
                string reference = match.Groups[1].Value;
                int slash = reference.LastIndexOf('/');
                result.Add(slash >= 0 ? reference.Substring(slash + 1) : reference);
            }

            return result;
        }

        /// <summary>コメントと文字列を飛ばし、Shader ブロック直下（波括弧の深さ 1）の SubShader を数える。</summary>
        private static int CountTopLevelSubShaders(string text)
        {
            int depth = 0;
            int count = 0;
            for (int index = 0; index < text.Length; index++)
            {
                char character = text[index];
                if (character == '/' && index + 1 < text.Length && text[index + 1] == '/')
                {
                    int end = text.IndexOf('\n', index);
                    index = end < 0 ? text.Length : end;
                    continue;
                }

                if (character == '/' && index + 1 < text.Length && text[index + 1] == '*')
                {
                    int end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    index = end < 0 ? text.Length : end + 1;
                    continue;
                }

                if (character == '"')
                {
                    int end = text.IndexOf('"', index + 1);
                    index = end < 0 ? text.Length : end;
                    continue;
                }

                if (character == '{')
                {
                    depth++;
                }
                else if (character == '}')
                {
                    depth--;
                }
                else if (depth == 1 && string.CompareOrdinal(text, index, "SubShader", 0, 9) == 0 &&
                         (index == 0 || !char.IsLetterOrDigit(text[index - 1])) &&
                         (index + 9 >= text.Length || !char.IsLetterOrDigit(text[index + 9])))
                {
                    count++;
                    index += 8;
                }
            }

            return count;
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
            // ShaderData は Fallback の Shader の SubShader も並べるが、PassIdentifier で指せるのはこの Shader 自身の
            // SubShader だけ（Fallback 側を指すと GetPassKeywords が「Invalid pass identifier」を出す）。
            int ownSubshaders = Math.Min(data.SubshaderCount, OwnSubshaderCount(shader, data));
            HashSet<string> borrowed = UsePassNames(shader);
            for (int subshaderIndex = 0; subshaderIndex < ownSubshaders; subshaderIndex++)
            {
                ShaderData.Subshader subshader = data.GetSubshader(subshaderIndex);
                var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
                {
                    ShaderData.Pass pass = subshader.GetPass(passIndex);
                    string name = string.IsNullOrEmpty(pass.Name) ? "#" + passIndex : pass.Name;
                    // GrabPass はプログラムを持たない。UsePass で他の Shader から借りた Pass は、この Shader に snippet が無く
                    // GetPassKeywords が「Snippet not found」を出す（keyword は借り先の Shader の側で数える）。
                    if (pass.IsGrabPass || borrowed.Contains(pass.Name ?? string.Empty))
                    {
                        continue;
                    }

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
                        // UsePass で他の Shader から借りた Pass などは stage を持たず、GetPassKeywords がエラーを出す。
                        if (!pass.HasShaderStage(stage))
                        {
                            continue;
                        }


                        var entry = new PassStage
                        {
                            Key = subshaderIndex + "/" + name + "/" + stage,
                            PassName = name,
                            SubshaderIndex = subshaderIndex,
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

        /// <summary>
        /// 目録の組（原本 → Radial fork）を比べます。原本に無い Pass（Omni が足した Pass）は ForkOnlyPasses に出します。
        /// fork は、原本の SubShader ごとに交点方式の SubShader を前へ足します。交点方式と、その次の奥行き対数補間の両方を、
        /// 同じ原本の SubShader と比べます。
        /// </summary>
        internal static PairComparison Compare(Shader source, Shader fork)
        {
            var comparison = new PairComparison { Source = source, Fork = fork };
            Dictionary<string, PassStage> sourceStages = Collect(source).ToDictionary(entry => entry.Key, StringComparer.Ordinal);
            // キーの先頭（SubShader 番号）は fork のもの。原本のどの SubShader に当たるかは、交点方式を数えずに決める。
            int sourceSubshader = 0;
            foreach (IGrouping<int, PassStage> group in Collect(fork).GroupBy(entry => entry.SubshaderIndex).OrderBy(group => group.Key))
            {
                string sourcePrefix = sourceSubshader + "/";
                Dictionary<string, PassStage> forkStages = group.ToDictionary(
                    entry => sourcePrefix + entry.PassName + "/" + entry.Stage, StringComparer.Ordinal);
                foreach (KeyValuePair<string, PassStage> pair in sourceStages.Where(pair => pair.Value.SubshaderIndex == sourceSubshader))
                {
                    string forkKey = group.Key + "/" + pair.Value.PassName + "/" + pair.Value.Stage;
                    if (!forkStages.TryGetValue(pair.Key, out PassStage forkStage))
                    {
                        comparison.SourceOnlyPasses.Add(forkKey);
                        continue;
                    }

                    comparison.ComparedPassStages++;
                    var difference = new Difference { Key = forkKey };
                    difference.OnlyFork.AddRange(forkStage.Keywords.Except(pair.Value.Keywords));
                    difference.OnlySource.AddRange(pair.Value.Keywords.Except(forkStage.Keywords));
                    if (difference.OnlyFork.Count > 0 || difference.OnlySource.Count > 0)
                    {
                        comparison.Differences.Add(difference);
                    }
                }

                comparison.ForkOnlyPasses.AddRange(forkStages.Where(pair => !sourceStages.ContainsKey(pair.Key))
                    .Select(pair => pair.Value.Key));
                if (!Omni.Editor.Build.OmniFacePlaneShaderStripper.IsFacePlaneSubShader(fork, group.Key)) sourceSubshader++;
            }

            // 対応する SubShader が fork に無い原本の SubShader。
            comparison.SourceOnlyPasses.AddRange(sourceStages.Where(pair => pair.Value.SubshaderIndex >= sourceSubshader)
                .Select(pair => pair.Key));
            return comparison;
        }

        /// <summary>標準URP Shaderと、利用者の環境に生成した対数版の全組を比べます。生成していない組は含みません。</summary>
        internal static List<PairComparison> CompareCatalog()
        {
            var result = new List<PairComparison>();
            foreach (string sourcePath in OmniShaderCatalogResolver.SourcePaths)
            {
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
                if (source != null && OmniShaderCatalogResolver.TryResolve(source, out Shader omni, out _))
                {
                    result.Add(Compare(source, omni));
                }
            }

            return result;
        }

        /// <summary>
        /// 標準URP Shader（対数版を生成する一覧）の原本が使う keyword の和集合です。手書き Shader の宣言のうち、これだけでできた行は URP の軸
        /// （Omni が所有しない）として Budget から除きます。
        /// </summary>
        internal static HashSet<string> UrpOwnedKeywords()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (string sourcePath in OmniShaderCatalogResolver.SourcePaths)
            {
                foreach (PassStage stage in Collect(AssetDatabase.LoadAssetAtPath<Shader>(sourcePath)))
                {
                    result.UnionWith(stage.Keywords);
                }
            }

            return result;
        }

        /// <summary>Unity が宣言する keyword を集める package。Unity 組込みの keyword（INSTANCING_ON など）もこれらの Shader に現れる。</summary>
        internal static readonly string[] UnityPackageShaderRoots =
        {
            "Packages/com.unity.render-pipelines.universal",
            "Packages/com.unity.render-pipelines.core",
            "Packages/com.unity.shadergraph",
            "Packages/com.unity.visualeffectgraph",
        };

        /// <summary>
        /// <see cref="UnityPackageShaderRoots"/> の全 Shader の keyword の和集合です。Omni の Shader の keyword のうち、
        /// これに無いものは Omni が書いた軸なので、台帳への登録が要ります（R01）。名前（OMNI／RADIAL など）では判定しません。
        /// </summary>
        internal static HashSet<string> UnityPackageKeywords()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", UnityPackageShaderRoots))
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
                if (shader == null || ShaderUtil.ShaderHasError(shader))
                {
                    continue;
                }

                foreach (PassStage stage in Collect(shader))
                {
                    result.UnionWith(stage.Keywords);
                }
            }

            return result;
        }

        /// <summary>
        /// Unity の package の keyword にも台帳にも無い keyword を「Shader 名 Pass・stage: keyword」で返します（R01）。
        /// </summary>
        internal static List<string> FindUnregisteredOmniKeywords(
            IEnumerable<(string ShaderName, PassStage Stage)> stages,
            ICollection<string> unityKeywords,
            ICollection<string> ledgerKeywords)
        {
            var result = new List<string>();
            foreach ((string shaderName, PassStage stage) in stages)
            {
                foreach (string keyword in stage.Keywords)
                {
                    if (!unityKeywords.Contains(keyword) && !ledgerKeywords.Contains(keyword))
                    {
                        result.Add(shaderName + " " + stage.Key + ": " + keyword);
                    }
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
