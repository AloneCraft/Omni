using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// このProjectにある全てのDecal Shader Graph（URP標準、URP Package Samples、Garden、Oasis、Terminal、SharedAssets）が、
    /// Radial版へ変換でき、変換後のGraphがDecal Projectorの契約（<c>TryValidateDecalProjectorGraph</c>）を満たすことを確かめます。
    /// 変換できないDecal素材が現実に存在すると、対数への切替が止まります（<see cref="DecalMixedStateTests"/>）。
    /// 変換できるかを、素材ごとに先に知るための台帳でもあります。
    /// </summary>
    public sealed class DecalGraphCorpusConversionTests
    {
        private const string TempRoot = "Assets/Omni/Development/Tests/Temp/DecalGraphCorpus";
        private const string PackageDecalGraph = "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";

        [OneTimeTearDown]
        public void RemoveOutputs()
        {
            AssetDatabase.DeleteAsset(TempRoot);
        }

        private static IEnumerable<string> DecalGraphPaths()
        {
            yield return PackageDecalGraph;
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".shadergraph", System.StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith("Assets/Radial/", System.StringComparison.Ordinal) ||
                    path.StartsWith("Assets/Omni/Development/Tests/Temp/", System.StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(Path.GetFullPath(path));
                if (text.IndexOf("UniversalDecalSubTarget", System.StringComparison.Ordinal) >= 0)
                {
                    yield return path;
                }
            }
        }

        [Test]
        public void EveryDecalShaderGraphInTheProject_ConvertsToAValidRadialProjectorGraph()
        {
            string[] paths = DecalGraphPaths().Distinct().ToArray();
            Assert.That(paths.Length, Is.GreaterThan(1), "The corpus must include project decal graphs, not only the package graph.");
            Directory.CreateDirectory(Path.GetFullPath(TempRoot));
            AssetDatabase.Refresh();

            var failures = new List<string>();
            for (int index = 0; index < paths.Length; index++)
            {
                string source = paths[index];
                string destination = $"{TempRoot}/{index:00}_{Path.GetFileNameWithoutExtension(source)}.shadergraph";
                string converted;
                try
                {
                    converted = Converter.RadialMaterialConverter.ConvertShaderGraphForTests(source, destination);
                }
                catch (System.Exception exception)
                {
                    failures.Add($"{source}: conversion threw {exception.GetType().Name}: {exception.Message}");
                    continue;
                }

                if (converted == null)
                {
                    failures.Add($"{source}: conversion returned null");
                    continue;
                }

                string text = File.ReadAllText(Path.GetFullPath(converted));
                if (!Converter.OmniShaderGraphInjector.TryValidateDecalProjectorGraph(text, out string reason))
                {
                    failures.Add($"{source}: converted graph violates the Decal Projector contract: {reason}");
                }
            }

            Assert.That(failures, Is.Empty,
                $"{failures.Count} of {paths.Length} decal graphs cannot be used with the logarithmic switch:\n" +
                string.Join("\n", failures));
            TestContext.WriteLine($"{paths.Length} decal graphs converted:\n" + string.Join("\n", paths));
        }
    }
}
