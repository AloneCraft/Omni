using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 規則 6（Docs/Plans/ShaderConversionGuarantee.md）の検査です。
    /// 追跡される資産の <c>m_Shader</c> / <c>m_Data</c> は、git 管理外の <c>Assets/Radial/</c>
    /// （Radial の生成物）を指してはなりません。解決できない参照も、生成物を失った状態として検出します。
    /// </summary>
    [TestFixture]
    public sealed class GeneratedShaderReferenceTests
    {
        private static readonly Regex s_ReferenceLine = new Regex(
            @"^\s*(m_Shader|m_Data): \{fileID: -?\d+, guid: ([0-9a-f]{32})",
            RegexOptions.Multiline);

        private static readonly string[] s_Extensions = { ".mat", ".unity", ".asset", ".prefab" };

        [Test]
        public void CommittedAssetsDoNotReferenceRadialGeneratedOutput()
        {
            var violations = new List<string>();
            string assetsRoot = Application.dataPath;
            string radialRoot = Path.Combine(assetsRoot, "Radial");

            foreach (string file in Directory.EnumerateFiles(assetsRoot, "*", SearchOption.AllDirectories))
            {
                if (System.Array.IndexOf(s_Extensions, Path.GetExtension(file).ToLowerInvariant()) < 0)
                {
                    continue;
                }

                string full = Path.GetFullPath(file);
                if (full.StartsWith(Path.GetFullPath(radialRoot), System.StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string text = File.ReadAllText(file, Encoding.UTF8);
                foreach (Match match in s_ReferenceLine.Matches(text))
                {
                    string guid = match.Groups[2].Value;
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(path) ||
                        path.StartsWith("Assets/Radial/", System.StringComparison.Ordinal))
                    {
                        violations.Add($"{ToProjectPath(file)}: {match.Groups[1].Value} -> {guid} ({(string.IsNullOrEmpty(path) ? "unresolved" : path)})");
                    }
                }
            }

            Assert.That(violations, Is.Empty,
                "Radial生成物または解決できない参照があります（最初の20件）:\n" +
                string.Join("\n", violations.GetRange(0, System.Math.Min(20, violations.Count))));
        }

        private static string ToProjectPath(string file)
        {
            string full = Path.GetFullPath(file).Replace('\\', '/');
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/') + "/";
            return full.StartsWith(root, System.StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : full;
        }
    }
}
