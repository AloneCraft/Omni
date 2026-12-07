using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// デモを 1 つだけ取り込んでも絵とデータが欠けないように、デモの資産とコードが、自分のデモとデモ共通の場所（Demos/Shared）だけを参照することを確かめます
    /// （DevelopmentDocs/Architecture.md の「層と組み合わせ」）。asmdef の参照の向き（<see cref="OmniEditorPolicyTests"/>）では見えない、Scene・材質・Prefab の GUID の参照と、
    /// コードやシェーダーに直書きした場所を調べます。Demos/Shared は、どのデモも参照しません。
    /// </summary>
    public sealed class DemoAssetLayerTests
    {
        private const string DemosRoot = "Assets/Omni/Demos";
        private const string SharedPart = "Shared";
        /// <summary>Demos の直下にある、どのデモにも属さない共通の材質の置き場（黒の材質など）。</summary>
        private const string CommonMaterialsPart = "Materials";

        private static readonly string[] AssetExtensions =
        {
            ".unity", ".prefab", ".mat", ".asset", ".shadergraph", ".shadersubgraph", ".vfx", ".playable", ".controller", ".overrideController", ".vgshader",
        };

        private static readonly string[] CodeExtensions = { ".cs", ".hlsl", ".shader", ".compute", ".cginc", ".vgshader" };

        private static readonly Regex DemoPathPattern = new Regex(@"Assets/Omni/Demos/([A-Za-z0-9_]+)/", RegexOptions.Compiled);

        [Test]
        public void DemoAssets_ReferenceOnlyTheirOwnDemoOrShared()
        {
            var violations = new List<string>();
            foreach (string part in DemoParts())
            {
                foreach (string path in Files(part, AssetExtensions))
                {
                    foreach (string dependency in AssetDatabase.GetDependencies(path, false))
                    {
                        string target = DemoPart(dependency);
                        if (target != null && !IsAllowed(part, target))
                        {
                            violations.Add(path + " -> " + dependency);
                        }
                    }
                }
            }
            Assert.That(violations, Is.Empty, "デモの資産がほかのデモの資産を参照しています（共通の物は Demos/Shared へ移してください）:\n" + string.Join("\n", violations.Take(40)));
        }

        [Test]
        public void DemoCode_DoesNotNameAnotherDemosFolder()
        {
            var violations = new List<string>();
            foreach (string part in DemoParts())
            {
                foreach (string path in Files(part, CodeExtensions))
                {
                    string text = File.ReadAllText(path);
                    foreach (Match match in DemoPathPattern.Matches(text))
                    {
                        string target = match.Groups[1].Value;
                        if (!IsAllowed(part, target))
                        {
                            violations.Add(path + ": " + match.Value);
                        }
                    }
                }
            }
            Assert.That(violations, Is.Empty, "デモのコードがほかのデモの場所を直書きしています:\n" + string.Join("\n", violations.Distinct().Take(40)));
        }

        /// <summary>検査が働くこと: ほかのデモの場所は許さず、自分と Shared は許す。Shared からはどのデモも許さない。</summary>
        [Test]
        public void AllowedReferences_FollowTheLayerRule()
        {
            Assert.That(IsAllowed("Moon", "Moon"), Is.True);
            Assert.That(IsAllowed("Moon", SharedPart), Is.True);
            Assert.That(IsAllowed("Moon", "EarthToMoon"), Is.False);
            Assert.That(IsAllowed(SharedPart, "CosmicScale"), Is.False);
            Assert.That(IsAllowed(SharedPart, SharedPart), Is.True);
            Assert.That(DemoPart("Assets/Omni/Demos/SolarSystem/Materials/Earth.mat"), Is.EqualTo("SolarSystem"));
            Assert.That(DemoPart("Assets/Omni/Core/Runtime/Radial.Runtime.asmdef"), Is.Null);
        }

        private static bool IsAllowed(string from, string to)
        {
            if (to == SharedPart || to == CommonMaterialsPart) return true;
            if (from == SharedPart || from == CommonMaterialsPart) return false;
            return from == to;
        }

        private static IEnumerable<string> DemoParts()
        {
            return Directory.GetDirectories(DemosRoot).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal);
        }

        private static IEnumerable<string> Files(string part, string[] extensions)
        {
            return Directory.GetFiles(DemosRoot + "/" + part, "*", SearchOption.AllDirectories)
                .Where(path => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                .Select(path => path.Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal);
        }

        /// <summary>Demos の直下の何という場所の資産か（Demos の外なら null）。</summary>
        private static string DemoPart(string assetPath)
        {
            if (!assetPath.StartsWith(DemosRoot + "/", StringComparison.Ordinal)) return null;
            string rest = assetPath.Substring(DemosRoot.Length + 1);
            int slash = rest.IndexOf('/');
            return slash < 0 ? null : rest.Substring(0, slash);
        }
    }
}
