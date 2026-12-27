using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.VFX;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Shader Graphを本来の描画経路ごとに分類し、汎用Meshテストへ誤って混ぜないための回帰テストです。
    /// Garden/Oasis/Terminal/Cockpit等の生成Radial Materialを適用する前段で使われます。
    /// </summary>
    [TestFixture]
    public sealed class ShaderGraphDedicatedHarnessTests
    {
        private enum HarnessKind
        {
            Mesh,
            Decal,
            Fullscreen,
            Vfx,
            Terrain,
            Tmp,
            UnsupportedPipeline,
        }

        private readonly struct GraphCase
        {
            internal GraphCase(string path, string text, HarnessKind kind)
            {
                Path = path;
                Text = text;
                Kind = kind;
            }

            internal string Path { get; }
            internal string Text { get; }
            internal HarnessKind Kind { get; }
        }

        [Test]
        public void EveryShaderGraph_IsAssignedToExactlyOneDedicatedHarness()
        {
            List<GraphCase> graphs = CollectGraphs();
            var counts = new Dictionary<HarnessKind, int>();
            foreach (GraphCase graph in graphs)
            {
                counts.TryGetValue(graph.Kind, out int count);
                counts[graph.Kind] = count + 1;
            }

            Assert.Greater(graphs.Count, 0, "Shader Graphが見つかりません");
            AssertCategoryExists(counts, HarnessKind.Mesh);
            AssertCategoryExists(counts, HarnessKind.Decal);
            AssertCategoryExists(counts, HarnessKind.Fullscreen);
            AssertCategoryExists(counts, HarnessKind.Vfx);
            AssertCategoryExists(counts, HarnessKind.Terrain);
            AssertCategoryExists(counts, HarnessKind.Tmp);
        }

        [TestCaseSource(nameof(MeshGraphCases))]
        public void MeshGraphs_DedicatedMeshHarness_GenerateWithoutCompileErrors(
            string graphPath)
        {
            string text = File.ReadAllText(Path.GetFullPath(graphPath));
            GenerateAndAssertCompiles(new GraphCase(graphPath, text, HarnessKind.Mesh));
        }

        [Test]
        public void DecalGraphs_DedicatedProjectorHarness_PreservesPassContract()
        {
            foreach (GraphCase graph in CollectGraphs(HarnessKind.Decal))
            {
                Shader sourceShader =
                    AssetDatabase.LoadAssetAtPath<Shader>(graph.Path);
                Assert.IsNotNull(
                    sourceShader, graph.Path + " の元Shaderをロードできません");
                var sourceMaterial = new Material(sourceShader);
                bool sourceHasProjectorPass;
                int sourcePassCount;
                string sourcePasses;
                try
                {
                    sourceHasProjectorPass =
                        HasDecalProjectorPass(sourceMaterial);
                    sourcePassCount = sourceMaterial.passCount;
                    sourcePasses = DescribeDecalPasses(sourceMaterial);
                }
                finally
                {
                    Object.DestroyImmediate(sourceMaterial);
                }

                Shader shader = GenerateAndAssertCompiles(graph);
                var material = new Material(shader);
                var gameObject = new GameObject("Omni Decal ShaderGraph Test");
                try
                {
                    DecalProjector projector = gameObject.AddComponent<DecalProjector>();
                    projector.material = material;
                    projector.size = new Vector3(2.0f, 2.0f, 2.0f);
                    Assert.AreEqual(
                        sourcePassCount,
                        material.passCount,
                        graph.Path + " のpass数が変化しました。 Source=" +
                        sourcePasses + ", Generated=" + DescribeDecalPasses(material));
                    Assert.AreEqual(
                        sourceHasProjectorPass,
                        HasDecalProjectorPass(material),
                        graph.Path + " のDecal Projector pass契約が変化しました。 Source=" +
                        sourcePasses + ", Generated=" + DescribeDecalPasses(material));
                    Assert.AreEqual(
                        sourceHasProjectorPass,
                        projector.IsValid(),
                        graph.Path + " のDecalProjector.IsValid契約が変化しました");
                }
                finally
                {
                    Object.DestroyImmediate(gameObject);
                    Object.DestroyImmediate(material);
                }
            }
        }

        [Test]
        public void FullscreenGraphs_DedicatedBlitHarness_AreNotVertexWarpInjected()
        {
            foreach (GraphCase graph in CollectGraphs(HarnessKind.Fullscreen))
            {
                Shader shader = GenerateAndAssertCompiles(graph);
                string generatedPath =
                    Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(graph.Path);
                string generatedText = File.ReadAllText(
                    Path.GetFullPath(generatedPath));

                StringAssert.DoesNotContain(
                    "RadialKeepObjectPosition",
                    generatedText,
                    graph.Path + " はFullscreen専用であり、Object頂点Radial注入の対象外です");
                AssertFullscreenBlitProducesPixels(shader, graph.Path);
            }
        }

        [Test]
        public void VfxGraphs_DedicatedVisualEffectHarness_HaveReferencingEffects()
        {
            string[] vfxGuids = AssetDatabase.FindAssets(
                "t:VisualEffectAsset", new[] { "Assets" });
            foreach (GraphCase graph in CollectGraphs(HarnessKind.Vfx))
            {
                string graphGuid = AssetDatabase.AssetPathToGUID(graph.Path);
                VisualEffectAsset referencedAsset = null;
                for (int i = 0; i < vfxGuids.Length && referencedAsset == null; i++)
                {
                    string vfxPath = AssetDatabase.GUIDToAssetPath(vfxGuids[i]);
                    string[] dependencies = AssetDatabase.GetDependencies(vfxPath, true);
                    bool hasDependency = Array.IndexOf(dependencies, graph.Path) >= 0;
                    if (!hasDependency)
                    {
                        string vfxText = File.ReadAllText(Path.GetFullPath(vfxPath));
                        hasDependency = vfxText.IndexOf(
                            graphGuid, StringComparison.OrdinalIgnoreCase) >= 0;
                    }

                    if (hasDependency)
                    {
                        referencedAsset =
                            AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(vfxPath);
                    }
                }

                Assert.IsNotNull(referencedAsset,
                    graph.Path + " を参照するVisualEffectAssetがありません");

                var gameObject = new GameObject("Omni VFX ShaderGraph Test");
                try
                {
                    VisualEffect effect = gameObject.AddComponent<VisualEffect>();
                    effect.visualEffectAsset = referencedAsset;
                    effect.resetSeedOnPlay = false;
                    effect.startSeed = 1u;
                    effect.Reinit();
                    effect.pause = true;
                    effect.AdvanceOneFrame();
                    Assert.AreSame(referencedAsset, effect.visualEffectAsset);
                }
                finally
                {
                    Object.DestroyImmediate(gameObject);
                }
            }
        }

        [Test]
        public void TerrainGraphs_DedicatedTerrainHarness_AcceptsGeneratedMaterials()
        {
            foreach (GraphCase graph in CollectGraphs(HarnessKind.Terrain))
            {
                Shader shader = GenerateAndAssertCompiles(graph);
                var material = new Material(shader);
                var terrainData = new TerrainData
                {
                    heightmapResolution = 33,
                    size = new Vector3(32.0f, 4.0f, 32.0f),
                };
                GameObject terrainObject = Terrain.CreateTerrainGameObject(terrainData);
                try
                {
                    Terrain terrain = terrainObject.GetComponent<Terrain>();
                    terrain.materialTemplate = material;
                    terrain.Flush();
                    Assert.AreSame(material, terrain.materialTemplate, graph.Path);
                }
                finally
                {
                    Object.DestroyImmediate(terrainObject);
                    Object.DestroyImmediate(terrainData);
                    Object.DestroyImmediate(material);
                }
            }
        }

        [Test]
        public void TmpGraphs_DedicatedTextMeshProHarness_BuildGlyphMeshes()
        {
            TMP_FontAsset font = TMP_Settings.defaultFontAsset ??
                AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                    "Assets/SharedAssets/TextMeshPro/Resources/Fonts & Materials/LiberationSans SDF.asset");
            Assert.IsNotNull(font, "TMP専用テスト用Font Assetが見つかりません");

            foreach (GraphCase graph in CollectGraphs(HarnessKind.Tmp))
            {
                if (graph.Kind == HarnessKind.UnsupportedPipeline) continue;
                Shader shader = GenerateAndAssertCompiles(graph);
                var material = new Material(shader);
                var gameObject = new GameObject("Omni TMP ShaderGraph Test");
                try
                {
                    string[] requiredTmpProperties =
                    {
                        "_GradientScale", "_TextureWidth", "_TextureHeight",
                        "_WeightNormal", "_WeightBold", "_FaceDilate",
                    };
                    for (int propertyIndex = 0;
                         propertyIndex < requiredTmpProperties.Length;
                         propertyIndex++)
                    {
                        string propertyName = requiredTmpProperties[propertyIndex];
                        Assert.IsTrue(
                            material.HasProperty(propertyName),
                            graph.Path + " の生成ShaderにTMP必須プロパティ " +
                            propertyName + " がありません");
                    }

                    var text = gameObject.AddComponent<TextMeshPro>();
                    text.font = font;
                    text.text = "Omni 10²⁴";
                    text.fontSize = 4.0f;
                    text.fontSharedMaterial = material;
                    text.ForceMeshUpdate(ignoreActiveState: true, forceTextReparsing: true);
                    Assert.Greater(text.mesh.vertexCount, 0,
                        graph.Path + " のTMP専用ハーネスがGlyph Meshを生成できません");
                }
                finally
                {
                    Object.DestroyImmediate(gameObject);
                    Object.DestroyImmediate(material);
                }
            }
        }

        [Test]
        public void VertexDeformationGraph_InjectionPreservesOriginalPositionSource()
        {
            const string sourcePath =
                "Assets/Scenes/Garden/Shaders/VegetationSSS_Graph.shadergraph";
            string source = File.ReadAllText(Path.GetFullPath(sourcePath));
            string positionBlock = FindObjectIdBeforeMarkerByText(
                source, "\"m_SerializedDescriptor\": \"VertexDescription.Position\"");
            Assert.IsTrue(TryFindInputSourceByText(
                    source, positionBlock, out string sourceNode, out int sourceSlot),
                "前提: VegetationSSSに既存Vertex Position入力がありません");

            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Assert.IsNotNull(generatedPath);
            string generated = File.ReadAllText(Path.GetFullPath(generatedPath));
            string functionNode = FindObjectIdBeforeMarkerByText(
                generated, "\"m_FunctionName\":\"RadialKeepObjectPosition\"");

            Assert.IsTrue(HasEdgeByText(
                    generated, sourceNode, sourceSlot, functionNode, 0),
                "元の頂点変形出力がRadialKeepObjectPositionのPositionOSへ接続されていません");
        }

        private static IEnumerable<TestCaseData> MeshGraphCases()
        {
            foreach (GraphCase graph in CollectGraphs(HarnessKind.Mesh))
            {
                string name = Path.GetFileNameWithoutExtension(graph.Path)
                    .Replace(' ', '_');
                yield return new TestCaseData(graph.Path).SetName(
                    "MeshGraph_" + name + "_GeneratesWithoutCompileErrors");
            }
        }

        private static Shader GenerateAndAssertCompiles(GraphCase graph)
        {
            string generatedPath = OmniShaderGenerator.Generate(graph.Path);
            Assert.IsNotNull(generatedPath, graph.Path + " の生成に失敗しました");
            AssetDatabase.ImportAsset(
                generatedPath,
                ImportAssetOptions.ForceUpdate |
                ImportAssetOptions.ForceSynchronousImport);

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            if (shader == null)
            {
                Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(generatedPath);
                for (int i = 0; i < subAssets.Length && shader == null; i++)
                {
                    shader = subAssets[i] as Shader;
                }
            }

            Assert.IsNotNull(shader, graph.Path + " の生成Shaderをロードできません");
            if (ShaderUtil.ShaderHasError(shader))
            {
                ShaderMessage[] messages = ShaderUtil.GetShaderMessages(shader);
                var errors = new List<string>();
                for (int i = 0; i < messages.Length; i++)
                {
                    if (messages[i].severity ==
                        UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                    {
                        errors.Add(messages[i].message);
                    }
                }

                Assert.Fail(graph.Path + " の生成Shaderにコンパイルエラーがあります:\\n" +
                    string.Join("\\n", errors));
            }

            return shader;
        }

        private static void AssertFullscreenBlitProducesPixels(
            Shader shader, string sourcePath)
        {
            var input = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            var target = new RenderTexture(16, 16, 0, RenderTextureFormat.ARGB32);
            var material = new Material(shader);
            RenderTexture previous = RenderTexture.active;
            try
            {
                input.SetPixels(new[]
                {
                    Color.red, Color.green, Color.blue, Color.white,
                });
                input.Apply();
                material.SetTexture("_BlitTexture", input);
                material.SetVector("_BlitScaleBias", new Vector4(1, 1, 0, 0));
                Graphics.Blit(input, target, material);
                RenderTexture.active = target;
                var capture = new Texture2D(16, 16, TextureFormat.RGBA32, false, true);
                try
                {
                    capture.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
                    capture.Apply();
                    Color[] pixels = capture.GetPixels();
                    bool hasFinitePixel = false;
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        Color pixel = pixels[i];
                        if (float.IsFinite(pixel.r) && float.IsFinite(pixel.g) &&
                            float.IsFinite(pixel.b) && float.IsFinite(pixel.a))
                        {
                            hasFinitePixel = true;
                            break;
                        }
                    }

                    Assert.IsTrue(hasFinitePixel,
                        sourcePath + " のFullscreen専用Blitが有効な画素を生成しません");
                }
                finally
                {
                    Object.DestroyImmediate(capture);
                }
            }
            finally
            {
                RenderTexture.active = previous;
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(input);
                Object.DestroyImmediate(material);
            }
        }

        private static string DescribeDecalPasses(Material material)
        {
            return "Shader=" + material.shader.name +
                ", PassCount=" + material.passCount +
                ", DBufferProjector=" + material.FindPass("DBufferProjector") +
                ", ForwardEmissive=" +
                material.FindPass("DecalProjectorForwardEmissive") +
                ", ScreenSpace=" +
                material.FindPass("DecalScreenSpaceProjector") +
                ", GBuffer=" + material.FindPass("DecalGBufferProjector");
        }

        private static bool HasDecalProjectorPass(Material material)
        {
            return material.FindPass("DBufferProjector") >= 0 ||
                material.FindPass("DecalProjectorForwardEmissive") >= 0 ||
                material.FindPass("DecalScreenSpaceProjector") >= 0 ||
                material.FindPass("DecalGBufferProjector") >= 0;
        }

        /// <summary>
        /// Unityが取り込まない場所か（名前が「~」で終わる、または「.」で始まるフォルダーやファイル）。
        /// 配布用の変換済みの写し（VersionedUrp~）などは資産ではないので、Shaderとして読めません。
        /// </summary>
        private static bool IsIgnoredByUnity(string assetPath) =>
            Array.Exists(assetPath.Split('/'), part =>
                part.EndsWith("~", StringComparison.Ordinal) || part.StartsWith(".", StringComparison.Ordinal));

        private static List<GraphCase> CollectGraphs(HarnessKind? requested = null)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] files = Directory.GetFiles(
                Application.dataPath, "*.shadergraph", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                string normalized = files[i].Replace(
                    Path.DirectorySeparatorChar, '/');
                string path = "Assets" + normalized.Substring(
                    Application.dataPath.Length);
                if (Omni.Converter.RadialSourceResolver.IsGeneratedPath(path) || IsIgnoredByUnity(path))
                {
                    continue;
                }

                // Verification owns its Shader Graph generation through its own
                // builder and manifest. Including those graphs here makes this
                // generic harness depend on test execution order after ownership
                // is registered.
                if (path.StartsWith(
                        "Assets/Developer/Verification/Core/",
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                paths.Add(path);
            }

            var result = new List<GraphCase>();
            foreach (string path in paths)
            {
                string text = File.ReadAllText(Path.GetFullPath(path));
                HarnessKind kind = Classify(path, text);
                if (!requested.HasValue || kind == requested.Value)
                {
                    result.Add(new GraphCase(path, text, kind));
                }
            }

            result.Sort((left, right) =>
                string.CompareOrdinal(left.Path, right.Path));
            return result;
        }

        private static HarnessKind Classify(string path, string text)
        {
            bool urp = text.IndexOf(
                "UnityEditor.Rendering.Universal.ShaderGraph.",
                StringComparison.Ordinal) >= 0;
            if (!urp) return HarnessKind.UnsupportedPipeline;
            if (text.IndexOf("UniversalDecalSubTarget", StringComparison.Ordinal) >= 0)
                return HarnessKind.Decal;
            if (text.IndexOf("UniversalFullscreenSubTarget", StringComparison.Ordinal) >= 0)
                return HarnessKind.Fullscreen;
            string supportVfxMarker = JsonKey("m_SupportVFX") + ": true";
            if (text.IndexOf(supportVfxMarker, StringComparison.Ordinal) >= 0)
                return HarnessKind.Vfx;
            if (path.IndexOf("/TextMeshPro/", StringComparison.OrdinalIgnoreCase) >= 0)
                return HarnessKind.Tmp;
            if (path.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) >= 0)
                return HarnessKind.Terrain;
            return HarnessKind.Mesh;
        }

        private static void AssertCategoryExists(
            Dictionary<HarnessKind, int> counts, HarnessKind kind)
        {
            Assert.IsTrue(counts.TryGetValue(kind, out int count) && count > 0,
                kind + "専用ハーネスへ分類されたGraphがありません");
        }

        private static string FindObjectIdBeforeMarkerByText(
            string text, string marker)
        {
            int markerIndex = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.GreaterOrEqual(
                markerIndex, 0, "Shader Graph markerが見つかりません: " + marker);
            int idIndex = text.LastIndexOf(
                JsonKey("m_ObjectId"), markerIndex, StringComparison.Ordinal);
            Assert.GreaterOrEqual(
                idIndex, 0, marker + " のObject IDプロパティが見つかりません");
            Assert.IsTrue(
                TryReadStringProperty(
                    text, idIndex, markerIndex, "m_ObjectId", out string objectId),
                marker + " のObject IDを取得できません");
            return objectId;
        }

        private static string JsonKey(string name)
        {
            return ((char)34) + name + (char)34;
        }

        private static bool TryFindInputSourceByText(
            string graph, string inputNode, out string sourceNode, out int sourceSlot)
        {
            string outputMarker = JsonKey("m_OutputSlot");
            string inputMarker = JsonKey("m_InputSlot");
            int outputIndex = 0;
            while ((outputIndex = graph.IndexOf(
                       outputMarker, outputIndex, StringComparison.Ordinal)) >= 0)
            {
                int inputIndex = graph.IndexOf(
                    inputMarker, outputIndex, StringComparison.Ordinal);
                int nextOutputIndex = graph.IndexOf(
                    outputMarker,
                    outputIndex + outputMarker.Length,
                    StringComparison.Ordinal);
                if (inputIndex < 0 ||
                    (nextOutputIndex >= 0 && nextOutputIndex < inputIndex))
                {
                    outputIndex += outputMarker.Length;
                    continue;
                }

                int edgeEnd = nextOutputIndex >= 0 ? nextOutputIndex : graph.Length;
                if (TryReadStringProperty(
                        graph, inputIndex, edgeEnd, "m_Id", out string candidateInput) &&
                    string.Equals(candidateInput, inputNode, StringComparison.Ordinal) &&
                    TryReadStringProperty(
                        graph, outputIndex, inputIndex, "m_Id", out sourceNode) &&
                    TryReadIntProperty(
                        graph, outputIndex, inputIndex, "m_SlotId", out sourceSlot))
                {
                    return true;
                }

                outputIndex += outputMarker.Length;
            }

            sourceNode = null;
            sourceSlot = -1;
            return false;
        }

        private static bool HasEdgeByText(
            string graph,
            string outputNode,
            int outputSlot,
            string inputNode,
            int inputSlot)
        {
            string outputMarker = JsonKey("m_OutputSlot");
            string inputMarker = JsonKey("m_InputSlot");
            int outputIndex = 0;
            while ((outputIndex = graph.IndexOf(
                       outputMarker, outputIndex, StringComparison.Ordinal)) >= 0)
            {
                int inputIndex = graph.IndexOf(
                    inputMarker, outputIndex, StringComparison.Ordinal);
                int nextOutputIndex = graph.IndexOf(
                    outputMarker,
                    outputIndex + outputMarker.Length,
                    StringComparison.Ordinal);
                if (inputIndex < 0 ||
                    (nextOutputIndex >= 0 && nextOutputIndex < inputIndex))
                {
                    outputIndex += outputMarker.Length;
                    continue;
                }

                int edgeEnd = nextOutputIndex >= 0 ? nextOutputIndex : graph.Length;
                if (TryReadStringProperty(
                        graph, outputIndex, inputIndex, "m_Id", out string candidateOutput) &&
                    TryReadIntProperty(
                        graph, outputIndex, inputIndex, "m_SlotId", out int candidateOutputSlot) &&
                    TryReadStringProperty(
                        graph, inputIndex, edgeEnd, "m_Id", out string candidateInput) &&
                    TryReadIntProperty(
                        graph, inputIndex, edgeEnd, "m_SlotId", out int candidateInputSlot) &&
                    string.Equals(candidateOutput, outputNode, StringComparison.Ordinal) &&
                    candidateOutputSlot == outputSlot &&
                    string.Equals(candidateInput, inputNode, StringComparison.Ordinal) &&
                    candidateInputSlot == inputSlot)
                {
                    return true;
                }

                outputIndex += outputMarker.Length;
            }

            return false;
        }

        private static bool TryReadStringProperty(
            string text,
            int startIndex,
            int endIndex,
            string propertyName,
            out string value)
        {
            int propertyIndex = text.IndexOf(
                JsonKey(propertyName), startIndex, StringComparison.Ordinal);
            if (propertyIndex < 0 || propertyIndex >= endIndex)
            {
                value = null;
                return false;
            }

            int colonIndex = text.IndexOf(':', propertyIndex);
            int quoteStart = colonIndex >= 0 ? text.IndexOf((char)34, colonIndex + 1) : -1;
            int quoteEnd = quoteStart >= 0 ? text.IndexOf((char)34, quoteStart + 1) : -1;
            if (quoteStart < 0 || quoteEnd < 0 || quoteEnd >= endIndex)
            {
                value = null;
                return false;
            }

            value = text.Substring(quoteStart + 1, quoteEnd - quoteStart - 1);
            return true;
        }

        private static bool TryReadIntProperty(
            string text,
            int startIndex,
            int endIndex,
            string propertyName,
            out int value)
        {
            int propertyIndex = text.IndexOf(
                JsonKey(propertyName), startIndex, StringComparison.Ordinal);
            int colonIndex = propertyIndex >= 0 ? text.IndexOf(':', propertyIndex) : -1;
            if (colonIndex < 0 || colonIndex >= endIndex)
            {
                value = 0;
                return false;
            }

            int numberStart = colonIndex + 1;
            while (numberStart < endIndex && char.IsWhiteSpace(text[numberStart]))
            {
                numberStart++;
            }

            int numberEnd = numberStart;
            if (numberEnd < endIndex && text[numberEnd] == '-')
            {
                numberEnd++;
            }

            while (numberEnd < endIndex && char.IsDigit(text[numberEnd]))
            {
                numberEnd++;
            }

            return int.TryParse(
                text.Substring(numberStart, numberEnd - numberStart), out value);
        }

        // Scene BRGはShader Graphを元のまま参照するため、手書きShaderのBRG版が付けるOMNI_BRG_SIDECARが付かない。
        // 無いと遠いLogical物体（Unity側のposeを無効化したもの）が描かれない（2026-10-07、CosmicScaleの地球で確認）。
        // GPUでの確認はCosmicScaleのBRG Active Playで行う。ここでは契約の欠落だけを早期に検出する。
        [Test]
        public void GraphInclude_DefinesBrgSidecarContractForDotsVariants()
        {
            string text = File.ReadAllText("Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl");
            int define = text.IndexOf("#define OMNI_BRG_SIDECAR", StringComparison.Ordinal);
            // 本体のShaderは置き場所に依存しないよう、同じフォルダからの相対パスでincludeする（81077503）。
            // 本文を別の場所へ写すとき（BRGのsidecar）に、変換器が資産パスへ直す。
            int inject = text.IndexOf("#include \"RadialInject.hlsl\"", StringComparison.Ordinal);
            Assert.That(define, Is.GreaterThanOrEqualTo(0), "Graph include must define OMNI_BRG_SIDECAR for DOTS variants.");
            Assert.That(inject, Is.GreaterThan(define), "OMNI_BRG_SIDECAR must be defined before RadialInject.hlsl is included.");
            Assert.That(text.Substring(Math.Max(0, define - 120), 120), Does.Contain("DOTS_INSTANCING_ON"),
                "The definition must be limited to DOTS variants.");
        }
    }
}
