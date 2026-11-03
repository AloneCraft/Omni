using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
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
        internal static Result Apply()
        {
            var diagnostics = new List<string>();
            int terrains = 0, bound = 0;
            var cache = new Dictionary<Material, Material>();
            var failed = new Dictionary<Material, string>();
            foreach (Terrain terrain in Converter.RadialSceneMaterialState.EnumerateTerrains())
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
                            foreach (MeshRenderer renderer in tree.prefab.GetComponentsInChildren<MeshRenderer>(true))
                                foreach (Material material in renderer.sharedMaterials)
                                    if (material != null && !sources.Contains(material)) sources.Add(material);
                        }
                    }

                    DetailPrototype[] details = data.detailPrototypes;
                    var detailMaterials = new Material[details.Length];
                    var grassMaterials = new Material[details.Length];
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
                    binding.Configure(data, pairs.ToArray(), detailRadial);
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
    }
}
