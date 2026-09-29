using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Development.ShaderManufacturing;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Omni Shader Variant Policy（Docs/ShaderVariantPolicy.md）の R09・R15・R01 を検査します。</summary>
    public sealed class OmniShaderKeywordInventoryTests
    {
        [Test]
        public void CompareCatalog()
        {
            OmniShaderKeywordInventory.Ledger ledger = OmniShaderKeywordInventory.LoadLedger();
            List<OmniShaderKeywordInventory.PairComparison> pairs = OmniShaderKeywordInventory.CompareCatalog();
            Assert.IsNotEmpty(pairs, "Omni Shader 目録がありません。");
            var added = new HashSet<string>(ledger.addedPasses.Select(pass => pass.pass), StringComparer.Ordinal);
            var replacedSource = new HashSet<string>(ledger.replacedPasses.Select(pass => pass.sourcePass), StringComparer.Ordinal);
            var replacedFork = new HashSet<string>(ledger.replacedPasses.Select(pass => pass.forkPass), StringComparer.Ordinal);
            {
                // R09: 原本にある Pass・stage の keyword 集合は、fork でも同じ（keyword は増やしも減らしもしない）
                var differences = pairs.SelectMany(pair => pair.Differences.Select(difference =>
                    pair.Fork.name + " " + difference.Key + ": fork だけ=[" + string.Join(" ", difference.OnlyFork) +
                    "] 原本だけ=[" + string.Join(" ", difference.OnlySource) + "]")).ToList();
                Assert.IsEmpty(differences, string.Join("\n", differences));
            }
            {
                // fork だけにある Pass と、原本から置き換えた Pass は、台帳に理由があるものだけ
                var unregistered = new List<string>();
                foreach (OmniShaderKeywordInventory.PairComparison pair in pairs)
                {
                    unregistered.AddRange(pair.ForkOnlyPasses
                        .Where(key => !added.Contains(PassName(key)) && !replacedFork.Contains(PassName(key)))
                        .Select(key => pair.Fork.name + " fork だけ " + key));
                    unregistered.AddRange(pair.SourceOnlyPasses
                        .Where(key => !replacedSource.Contains(PassName(key)))
                        .Select(key => pair.Fork.name + " 原本だけ " + key));
                }

                Assert.IsEmpty(unregistered, "台帳 " + OmniShaderKeywordInventory.LedgerPath + " にない Pass の差:\n" +
                    string.Join("\n", unregistered));
            }
            {
                // R15: fork が原本より上げた #pragma target は、台帳に理由がある値だけ
                var raised = new HashSet<string>(ledger.raisedTargets.Select(target => target.to), StringComparer.Ordinal);
                var unregistered = new List<string>();
                foreach (OmniShaderKeywordInventory.PairComparison pair in pairs)
                {
                    Dictionary<string, float> source = OmniShaderKeywordInventory.PassTargets(pair.Source);
                    foreach (KeyValuePair<string, float> fork in OmniShaderKeywordInventory.PassTargets(pair.Fork))
                    {
                        if (source.TryGetValue(fork.Key, out float original) && fork.Value > original &&
                            !raised.Contains(fork.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))
                        {
                            unregistered.Add(pair.Fork.name + " " + fork.Key + ": " + original + " -> " + fork.Value);
                        }
                    }
                }

                Assert.IsEmpty(unregistered, "台帳にない #pragma target の引き上げ:\n" + string.Join("\n", unregistered));
            }
        }

        [Test]
        public void Collect()
        {
            // R01: Omni の Shader に、名前に OMNI / RADIAL を含む keyword は、台帳にあるものだけ
            var allowed = new HashSet<string>(OmniShaderKeywordInventory.LoadLedger().omniKeywords, StringComparer.Ordinal);
            var unregistered = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets/Omni" }))
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (OmniShaderKeywordInventory.PassStage stage in OmniShaderKeywordInventory.Collect(shader))
                {
                    unregistered.AddRange(stage.Keywords
                        .Where(keyword => (keyword.IndexOf("OMNI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           keyword.IndexOf("RADIAL", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                          !allowed.Contains(keyword))
                        .Select(keyword => shader.name + " " + stage.Key + ": " + keyword));
                }
            }

            Assert.IsEmpty(unregistered.Distinct(), "台帳にない Omni 由来の keyword:\n" + string.Join("\n", unregistered.Distinct()));
        }

        /// <summary>「SubShader 番号/Pass 名/stage」から Pass 名（「~n」は除く）を取り出す。</summary>
        private static string PassName(string key)
        {
            string[] parts = key.Split('/');
            string name = parts.Length >= 3 ? string.Join("/", parts.Skip(1).Take(parts.Length - 2)) : key;
            int duplicate = name.IndexOf('~');
            return duplicate >= 0 ? name.Substring(0, duplicate) : name;
        }
    }
}
