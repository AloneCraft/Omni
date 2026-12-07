using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniRuntimeShaderLookupsTests
    {
        private static readonly Regex s_Find = new Regex("Shader\\.Find\\(\\s*\"([^\"]+)\"\\s*\\)");

        [Test]
        public void All()
        {
            IReadOnlyList<OmniRuntimeShaderLookups.Lookup> all = OmniRuntimeShaderLookups.All;
            {
                // 宣言はすべて実在する Shader に解決できる
                foreach (OmniRuntimeShaderLookups.Lookup lookup in all)
                {
                    Assert.IsNotNull(Shader.Find(lookup.ShaderName), lookup.AssemblyName + ": " + lookup.ShaderName);
                }
            }
            {
                // Player に入るコードの Shader.Find("...") は、そのファイルのアセンブリの宣言に含まれる
                var missing = new List<string>();
                foreach (string file in System.Linq.Enumerable.SelectMany(
                             new[] { "Assets/Omni/Core", "Assets/Omni/Demos" },
                             root => Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)))
                {
                    string path = file.Replace('\\', '/');
                    string assembly = PlayerAssemblyOf(path);
                    if (assembly == null)
                    {
                        continue;
                    }

                    var declared = new HashSet<string>(
                        all.Where(lookup => lookup.AssemblyName == assembly).Select(lookup => lookup.ShaderName),
                        StringComparer.Ordinal);
                    foreach (Match match in s_Find.Matches(File.ReadAllText(path)))
                    {
                        if (!declared.Contains(match.Groups[1].Value))
                        {
                            missing.Add(path + " (" + assembly + "): " + match.Groups[1].Value);
                        }
                    }
                }

                Assert.IsEmpty(missing,
                    "[assembly: OmniRuntimeShaderLookup] の宣言がありません:\n" + string.Join("\n", missing));
            }
        }

        /// <summary>Player に入るコードならアセンブリ名、Editor フォルダや Editor 専用 asmdef の配下なら null。</summary>
        private static string PlayerAssemblyOf(string path)
        {
            if (path.Contains("/Editor/"))
            {
                return null;
            }

            for (string directory = Path.GetDirectoryName(path)?.Replace('\\', '/');
                 !string.IsNullOrEmpty(directory) && directory.StartsWith("Assets", StringComparison.Ordinal);
                 directory = Path.GetDirectoryName(directory)?.Replace('\\', '/'))
            {
                string[] asmdefs = Directory.GetFiles(directory, "*.asmdef");
                if (asmdefs.Length == 0)
                {
                    continue;
                }

                string text = File.ReadAllText(asmdefs[0]);
                Match platforms = Regex.Match(text, "\"includePlatforms\"\\s*:\\s*\\[([^\\]]*)\\]");
                if (platforms.Success && platforms.Groups[1].Value.Contains("\"Editor\""))
                {
                    return null;
                }

                return Regex.Match(text, "\"name\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            }

            return "Assembly-CSharp";
        }
    }
}
