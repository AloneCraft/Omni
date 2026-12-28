using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using Omni.Localization;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 対数描画への切替で、読み込み済みSceneのTerrainへ植生用の <see cref="RadialTerrainVegetationBinding"/> を付けます。
    /// 元のTerrainData・木のPrefab・元Materialは変更しません。木のPrefabとmesh detailが使う元Materialごとに、
    /// Radial版のMaterial（<see cref="MaterialFolder"/> の永続asset）を生成して対応表へ保持します。
    /// 生成できない素材（非対応Shader、永続でないMaterial、Shaderエラー）は、その素材だけを対応表から外し、
    /// 理由を診断として返します。<see cref="RadialTerrainVegetationBackend"/> はその素材を使う木・detailだけを描かず、
    /// 他の植生は描画します。標準へ戻す切替では <see cref="Remove"/> でBindingを外します。
    /// </summary>
    internal static class OmniTerrainVegetationBinder
    {
        internal const string MaterialFolder = "Assets/Radial/TerrainVegetation";

        internal readonly struct Result
        {
            internal Result(int terrains, int bound, IReadOnlyList<string> diagnostics)
            {
                Terrains = terrains; Bound = bound; Diagnostics = diagnostics;
            }
            internal int Terrains { get; }
            internal int Bound { get; }
            internal IReadOnlyList<string> Diagnostics { get; }
        }

        /// <summary>読み込み済みSceneの植生を持つTerrainへBindingを付けます。例外は投げず、失敗は診断に載せます。</summary>
        internal static Result Apply() => Apply(Converter.RadialSceneMaterialState.EnumerateTerrains());

        /// <summary>指定の Terrain に植生の Binding を付けます。</summary>
        internal static Result Apply(IEnumerable<Terrain> targets)
        {
            var diagnostics = new List<string>();
            int terrains = 0, bound = 0;
            var cache = new Dictionary<Material, Material>();
            var detailLitCache = new Dictionary<Material, Material>();
            var failed = new Dictionary<Material, string>();
            var readableMeshes = new Dictionary<Mesh, Mesh>();
            foreach (Terrain terrain in targets)
            {
                TerrainData data = terrain != null ? terrain.terrainData : null;
                if (data == null) continue;
                bool hasTrees = data.treeInstanceCount > 0 && data.treePrototypes.Length > 0;
                bool hasDetails = data.detailPrototypes.Length > 0;
                if (!hasTrees && !hasDetails) continue;
                terrains++;
                try
                {
                    var sources = new List<Material>();
                    if (hasTrees)
                    {
                        foreach (TreePrototype tree in data.treePrototypes)
                        {
                            if (tree.prefab == null) continue;
                            CollectTreeMaterials(tree.prefab, sources);
                        }
                    }

                    DetailPrototype[] details = data.detailPrototypes;
                    var detailMaterials = new Material[details.Length];
                    var grassMaterials = new Material[details.Length];
                    var detailMeshes = new RadialTerrainVegetationBinding.DetailMeshPair[details.Length];
                    for (int index = 0; index < details.Length; ++index)
                    {
                        DetailPrototype prototype = details[index];
                        if (!prototype.usePrototypeMesh)
                        {
                            // texture grass / billboard grass: 手書きの Omni/RadialTerrainGrass（風・波打ち・billboard展開・
                            // alpha clip・両面）で、prototypeのTexture・色とTerrainDataの風設定から材質を作る。
                            if (prototype.prototypeTexture == null)
                            {
                                diagnostics.Add(OmniL10n.Tr(
                                    "Terrain {0}: detail prototype {1} has no texture; it is not drawn in Radial rendering.",
                                    terrain.name, index));
                            }
                            else if (!TryCreateGrassMaterial(data, prototype, out grassMaterials[index], out string grassReason))
                            {
                                diagnostics.Add(OmniL10n.Tr(
                                    "Terrain {0}: texture grass prototype {1} is not converted ({2}); it is not drawn.",
                                    terrain.name, index, grassReason));
                            }
                            continue;
                        }
                        if (prototype.prototype == null)
                        {
                            diagnostics.Add(OmniL10n.Tr(
                                "Terrain {0}: detail prototype {1} has no mesh prefab.", terrain.name, index));
                            continue;
                        }
                        MeshRenderer meshRenderer = prototype.prototype.GetComponent<MeshRenderer>();
                        Material source = meshRenderer != null ? meshRenderer.sharedMaterial : null;
                        if (source == null)
                        {
                            diagnostics.Add(OmniL10n.Tr(
                                "Terrain {0}: detail prototype {1} has no mesh material.", terrain.name, index));
                            continue;
                        }
                        MeshFilter filter = prototype.prototype.GetComponent<MeshFilter>();
                        Mesh mesh = filter != null ? filter.sharedMesh : null;
                        if (mesh == null || mesh.subMeshCount != 1 || mesh.vertexCount == 0)
                        {
                            diagnostics.Add(OmniL10n.Tr(
                                "Terrain {0}: detail prototype {1} requires one root mesh and one submesh.", terrain.name, index));
                            continue;
                        }
                        if (!mesh.isReadable)
                        {
                            if (!readableMeshes.TryGetValue(mesh, out Mesh readable))
                            {
                                try
                                {
                                    readable = CreateReadableDetailMesh(mesh);
                                    readableMeshes.Add(mesh, readable);
                                }
                                catch (Exception exception)
                                {
                                    diagnostics.Add(OmniL10n.Tr(
                                        "Terrain {0}: detail prototype {1} cannot prepare a readable Player mesh ({2}).",
                                        terrain.name, index, exception.Message));
                                    continue;
                                }
                            }
                            detailMeshes[index] = new RadialTerrainVegetationBinding.DetailMeshPair
                            {
                                Source = mesh,
                                Readable = readable,
                            };
                        }
                        // インスタンスを使わない Vertex Lit の小物は、標準と同じ小物のShaderで描きます。
                        // 材質は、同じ元を使う木やほかの小物の対数版とは別に作ります。
                        if (RadialTerrainVegetationBackend.UsesDetailLit(prototype))
                        {
                            if (!detailLitCache.TryGetValue(source, out grassMaterials[index]))
                            {
                                if (!TryCreateDetailLitMaterial(source, out grassMaterials[index], out string litReason))
                                {
                                    diagnostics.Add(OmniL10n.Tr(
                                        "Terrain {0}: vegetation material {1} is not converted ({2}); trees/details using it are not drawn.",
                                        terrain.name, source.name, litReason));
                                    continue;
                                }
                                detailLitCache.Add(source, grassMaterials[index]);
                            }
                            continue;
                        }
                        if (!sources.Contains(source)) sources.Add(source);
                        detailMaterials[index] = source;
                    }

                    var pairs = new List<RadialTerrainVegetationBinding.MaterialPair>();
                    var resolved = new Dictionary<Material, Material>();
                    foreach (Material source in sources)
                    {
                        if (failed.TryGetValue(source, out string earlier))
                        {
                            diagnostics.Add(earlier);
                            continue;
                        }
                        if (!cache.TryGetValue(source, out Material radial))
                        {
                            if (!TryGenerate(source, out radial, out string reason))
                            {
                                string message = OmniL10n.Tr(
                                    "Terrain {0}: vegetation material {1} is not converted ({2}); trees/details using it are not drawn.",
                                    terrain.name, source != null ? source.name : "null", reason);
                                failed.Add(source, message);
                                diagnostics.Add(message);
                                continue;
                            }
                            cache.Add(source, radial);
                        }
                        resolved.Add(source, radial);
                        pairs.Add(new RadialTerrainVegetationBinding.MaterialPair { Source = source, Radial = radial });
                    }

                    var detailRadial = new Material[details.Length];
                    for (int index = 0; index < details.Length; ++index)
                    {
                        if (grassMaterials[index] != null) detailRadial[index] = grassMaterials[index];
                        else if (detailMaterials[index] != null) resolved.TryGetValue(detailMaterials[index], out detailRadial[index]);
                    }

                    var binding = terrain.GetComponent<RadialTerrainVegetationBinding>();
                    if (binding == null) binding = Undo.AddComponent<RadialTerrainVegetationBinding>(terrain.gameObject);
                    else Undo.RecordObject(binding, "Omni: Terrain vegetation binding");
                    binding.Configure(data, pairs.ToArray(), detailRadial, detailMeshes);
                    EditorUtility.SetDirty(binding);
                    bound++;
                }
                catch (Exception exception)
                {
                    diagnostics.Add(OmniL10n.Tr("Terrain {0}: vegetation conversion failed: {1}", terrain.name, exception.Message));
                }
            }

            return new Result(terrains, bound, diagnostics);
        }

        private static Mesh CreateReadableDetailMesh(Mesh source)
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId) ||
                string.IsNullOrEmpty(guid))
                throw new InvalidOperationException("The mesh is not a persistent asset.");

            Directory.CreateDirectory(MaterialFolder);
            string path = MaterialFolder + "/" + guid + "_" + localId + "_DetailMesh.asset";
            var fresh = new Mesh { name = source.name + "_OmniDetail" };
            try
            {
                // Player needs CPU-readable input for CombineMeshes. Copy the imported
                // vertex/index buffers in Editor without changing the ModelImporter.
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(source);
                Mesh.MeshData data = snapshot[0];
                const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds;
                fresh.SetVertexBufferParams(data.vertexCount, source.GetVertexAttributes());
                for (int stream = 0; stream < data.vertexBufferCount; stream++)
                {
                    var bytes = data.GetVertexData<byte>(stream);
                    fresh.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream, flags);
                }
                var indices = data.GetIndexData<byte>();
                int indexSize = data.indexFormat == IndexFormat.UInt16 ? 2 : 4;
                fresh.SetIndexBufferParams(indices.Length / indexSize, data.indexFormat);
                fresh.SetIndexBufferData(indices, 0, 0, indices.Length, flags);
                fresh.subMeshCount = data.subMeshCount;
                for (int index = 0; index < data.subMeshCount; index++)
                    fresh.SetSubMesh(index, data.GetSubMesh(index), flags);
                fresh.bounds = source.bounds;

                if (AssetDatabase.LoadMainAssetAtPath(path) is Mesh existing)
                {
                    EditorUtility.CopySerialized(fresh, existing);
                    EditorUtility.SetDirty(existing);
                    return existing;
                }
                if (File.Exists(path) || File.Exists(path + ".meta"))
                    throw new IOException("The generated mesh path is already occupied: " + path);
                AssetDatabase.CreateAsset(fresh, path);
                return fresh;
            }
            finally
            {
                if (!AssetDatabase.Contains(fresh))
                    Object.DestroyImmediate(fresh);
            }
        }

        internal static void CollectTreeMaterials(GameObject prefab, List<Material> sources)
        {
            foreach (MeshRenderer renderer in prefab.GetComponentsInChildren<MeshRenderer>(true))
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null && !sources.Contains(material)) sources.Add(material);
            foreach (BillboardRenderer renderer in prefab.GetComponentsInChildren<BillboardRenderer>(true))
            {
                Material material = renderer.billboard != null ? renderer.billboard.material : null;
                if (material != null && !sources.Contains(material)) sources.Add(material);
            }
        }

        /// <summary>読み込み済みSceneのBindingを外し、植生用の一時描画物を解放します。生成Materialはassetとして残します。</summary>
        internal static int Remove()
        {
            int removed = 0;
            foreach (Terrain terrain in Converter.RadialSceneMaterialState.EnumerateTerrains())
            {
                if (terrain == null) continue;
                var binding = terrain.GetComponent<RadialTerrainVegetationBinding>();
                if (binding == null) continue;
                Undo.DestroyObjectImmediate(binding);
                RadialTerrainVegetationBackend.Release(terrain);
                removed++;
            }

            return removed;
        }

        private static bool TryCreateDetailLitMaterial(Material source, out Material radial, out string reason)
        {
            radial = null;
            reason = null;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId) ||
                string.IsNullOrEmpty(guid) || !AssetDatabase.Contains(source))
            {
                reason = "the source material is not a persistent asset";
                return false;
            }

            string generated = OmniShaderGenerator.Generate(Converter.OmniStandardUrpSources.TerrainDetailLit);
            Shader shader = string.IsNullOrEmpty(generated) ? null : AssetDatabase.LoadAssetAtPath<Shader>(generated);
            if (shader == null || ShaderUtil.ShaderHasError(shader)) { reason = "the detail shader cannot be generated"; return false; }

            // 標準の小物は、Prefab の材質の主テクスチャだけを読みます。
            Texture texture = null;
            foreach (string property in new[] { "_BaseMap", "_MainTex" })
                if (texture == null && source.HasProperty(property)) texture = source.GetTexture(property);
            var fresh = new Material(shader) { name = source.name + "_RadialDetail" };
            fresh.SetTexture("_MainTex", texture);

            Directory.CreateDirectory(MaterialFolder);
            string path = MaterialFolder + "/" + guid + "_" + localId + "_Detail.mat";
            radial = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (radial == null)
            {
                AssetDatabase.CreateAsset(fresh, path);
                radial = fresh;
            }
            else
            {
                EditorUtility.CopySerialized(fresh, radial);
                Object.DestroyImmediate(fresh);
                EditorUtility.SetDirty(radial);
            }

            return true;
        }

        private static bool TryCreateGrassMaterial(
            TerrainData data, DetailPrototype prototype, out Material radial, out string reason)
        {
            radial = null;
            reason = null;
            Shader shader = Shader.Find("Omni/RadialTerrainGrass");
            if (shader == null || ShaderUtil.ShaderHasError(shader)) { reason = "Omni/RadialTerrainGrass is unavailable"; return false; }
            string textureGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prototype.prototypeTexture));
            if (string.IsNullOrEmpty(textureGuid)) { reason = "the grass texture is not a persistent asset"; return false; }

            bool billboard = prototype.renderMode == DetailRenderMode.GrassBillboard;
            // 風はTerrainData単位の設定。材質名に設定値の署名を入れ、同じ設定のTerrainだけが材質を共有する。
            var wave = new Vector4(data.wavingGrassSpeed, data.wavingGrassAmount, data.wavingGrassStrength, billboard ? 1f : 0f);
            Color tint = data.wavingGrassTint;
            string signature = textureGuid + "_" + wave.x.ToString("R") + "_" + wave.y.ToString("R") + "_" + wave.z.ToString("R") +
                "_" + (billboard ? "b" : "g") + "_" + ColorUtility.ToHtmlStringRGBA(tint) + "_" + ColorUtility.ToHtmlStringRGBA(prototype.healthyColor);
            string name = "Grass_" + Hash128.Compute(signature).ToString();

            var fresh = new Material(shader) { name = name };
            fresh.SetTexture("_BaseMap", prototype.prototypeTexture);
            fresh.SetColor("_BaseColor", Color.white);
            fresh.SetFloat("_Cutoff", 0.5f);
            fresh.SetFloat("_Smoothness", 0f);
            fresh.SetFloat("_Metallic", 0f);
            fresh.SetFloat("_Cull", 0f);
            fresh.SetFloat("_AlphaClip", 1f);
            fresh.EnableKeyword("_ALPHATEST_ON");
            fresh.SetVector("_GrassWave", wave);
            fresh.SetColor("_GrassTint", tint);

            Directory.CreateDirectory(MaterialFolder);
            string path = MaterialFolder + "/" + name + ".mat";
            radial = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (radial == null)
            {
                AssetDatabase.CreateAsset(fresh, path);
                radial = fresh;
            }
            else
            {
                EditorUtility.CopySerialized(fresh, radial);
                Object.DestroyImmediate(fresh);
                EditorUtility.SetDirty(radial);
            }

            return true;
        }

        private static bool TryGenerate(Material source, out Material radial, out string reason)
        {
            radial = null;
            reason = null;
            if (source == null || source.shader == null) { reason = "missing material or shader"; return false; }
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId) ||
                string.IsNullOrEmpty(guid) || !AssetDatabase.Contains(source))
            {
                reason = "the source material is not a persistent asset";
                return false;
            }

            // Scene material switching can already have changed a shared tree material in place.
            // A generated Radial shader is deliberately excluded from the generator, so attempting
            // to generate it again drops the whole tree prototype. Reuse the verified material;
            // the normal scene switch owns its restoration and this binding only references it.
            if (Converter.RadialSourceResolver.IsRadialInjected(source))
            {
                if (ShaderUtil.ShaderHasError(source.shader) &&
                    !TryValidateOrdinaryGraphPasses(source, out reason))
                {
                    return false;
                }
                radial = source;
                return true;
            }

            string shaderPath = AssetDatabase.GetAssetPath(source.shader);
            if (string.IsNullOrEmpty(shaderPath)) { reason = "the shader is not an asset"; return false; }
            string generated = OmniShaderGenerator.Generate(shaderPath);
            if (string.IsNullOrEmpty(generated)) { reason = "the shader cannot be converted: " + shaderPath; return false; }
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generated);
            if (shader == null || ShaderUtil.ShaderHasError(shader)) { reason = "the generated shader failed: " + generated; return false; }

            Directory.CreateDirectory(MaterialFolder);
            string path = MaterialFolder + "/" + guid + "_" + localId + ".mat";
            var fresh = new Material(source) { shader = shader, name = source.name + "_Radial" };
            radial = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (radial == null)
            {
                AssetDatabase.CreateAsset(fresh, path);
                radial = fresh;
            }
            else
            {
                EditorUtility.CopySerialized(fresh, radial);
                Object.DestroyImmediate(fresh);
                EditorUtility.SetDirty(radial);
            }

            return true;
        }

        // ShaderHasError is shared by all variants of one Shader. BRG's DOTS variant may have
        // failed even though this material uses ordinary drawing. Import a byte-identical graph
        // as a separate asset and compile its actual non-DOTS material passes without clearing
        // the original or copied diagnostics. Any ambiguous or unsupported case fails closed.
        private static bool TryValidateOrdinaryGraphPasses(Material source, out string reason)
        {
            reason = "ordinary Radial shader validation could not establish a safe result";
            string sourcePath = AssetDatabase.GetAssetPath(source.shader);
            if (source.IsKeywordEnabled("DOTS_INSTANCING_ON") ||
                !sourcePath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                !sourcePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                !source.shader.isSupported)
                return false;

            string temporary = AssetDatabase.GenerateUniqueAssetPath(
                Path.Combine(Path.GetDirectoryName(sourcePath), "OmniTerrainValidation.shadergraph").Replace('\\', '/'));
            string previous = Shader.globalRenderPipeline;
            Material probe = null;
            bool created = false;
            try
            {
                byte[] original = File.ReadAllBytes(sourcePath);
                if (!AssetDatabase.CopyAsset(sourcePath, temporary))
                    throw new InvalidOperationException("could not copy the Shader Graph for validation");
                created = true;
                AssetDatabase.ImportAsset(temporary, ImportAssetOptions.ForceSynchronousImport);
                if (!original.SequenceEqual(File.ReadAllBytes(temporary)) ||
                    !original.SequenceEqual(File.ReadAllBytes(sourcePath)))
                    throw new InvalidOperationException("Shader Graph changed during validation");
                Shader shader = AssetDatabase.LoadAllAssetsAtPath(temporary).OfType<Shader>().Single();
                if (shader == source.shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("the isolated Shader Graph is not clean and supported");
                probe = new Material(source) { shader = shader };
                probe.shaderKeywords = source.shaderKeywords;
                if (probe.IsKeywordEnabled("DOTS_INSTANCING_ON"))
                    throw new InvalidOperationException("the ordinary material enabled DOTS instancing");
                Shader.globalRenderPipeline = "UniversalPipeline";
                int count = probe.passCount;
                if (count == 0) throw new InvalidOperationException("the ordinary URP shader has no passes");
                for (int pass = 0; pass < count; pass++)
                {
                    ShaderUtil.CompilePass(probe, pass, true);
                    foreach (var message in ShaderUtil.GetShaderMessages(shader))
                        if (message.severity == ShaderCompilerMessageSeverity.Error)
                            throw new InvalidOperationException("ordinary pass " + probe.GetPassName(pass) + ": " + message.message);
                }
                if (ShaderUtil.ShaderHasError(shader) || !original.SequenceEqual(File.ReadAllBytes(sourcePath)))
                    throw new InvalidOperationException("ordinary Shader Graph validation failed or its source changed");
                reason = null;
                return true;
            }
            catch (Exception exception)
            {
                reason = "the existing Radial shader has errors and its ordinary passes could not be validated: " + exception.Message;
                return false;
            }
            finally
            {
                Shader.globalRenderPipeline = previous;
                if (probe != null) Object.DestroyImmediate(probe);
                if (created && !AssetDatabase.DeleteAsset(temporary))
                    throw new InvalidOperationException("Could not remove temporary Terrain Shader Graph validation asset: " + temporary);
            }
        }
    }
}
