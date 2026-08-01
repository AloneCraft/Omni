using System;
using System.IO;
using System.Collections.Generic;
using ScaleSpace;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Converter
{
    /// <summary>
    /// シーン内の全 Renderer/Terrain のマテリアルを Omni 変換版に一括差し替え、
    /// または元に戻す Editor ツールです。
    /// 変換先マテリアルは <see cref="RadialMaterialConverter.GetOmniOutputPath"/> の
    /// ルールで解決されます。
    /// </summary>
    public static class RadialMaterialApplier
    {

        // 差し替え前のオリジナルマテリアルを記録（Undo 用）
        private static readonly Dictionary<Object, Material[]> s_OriginalRenderers = new();
        private static readonly Dictionary<Terrain, Material> s_OriginalTerrains = new();

        /// <summary>
        /// 現在アクティブなシーンの全 Renderer と Terrain のマテリアルを
        /// Omni 変換版に差し替えます。
        /// </summary>
        /// <returns>差し替えた Renderer 数と Terrain 数。</returns>
        public static (int renderers, int terrains) ApplyToScene()
        {
            s_OriginalRenderers.Clear();
            s_OriginalTerrains.Clear();

            int rendererCount = 0;
            int terrainCount = 0;

            // Renderer
            Renderer[] renderers = Object.FindObjectsByType<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                Material[] originals = r.sharedMaterials;
                if (originals == null || originals.Length == 0) continue;

                bool hasChange = false;
                Material[] replacements = new Material[originals.Length];

                for (int j = 0; j < originals.Length; j++)
                {
                    Material orig = originals[j];
                    replacements[j] = orig;

                    if (orig == null) continue;

                    Material radial = ResolveRadialMaterial(orig);
                    if (radial != null && radial != orig)
                    {
                        replacements[j] = radial;
                        hasChange = true;
                    }
                }

                if (hasChange)
                {
                    s_OriginalRenderers[r] = (Material[])originals.Clone();
                    Undo.RecordObject(r, "Apply Radial Materials");
                    r.sharedMaterials = replacements;
                    EditorUtility.SetDirty(r);
                    rendererCount++;
                }
            }

            // Terrain
            Terrain[] terrains = Object.FindObjectsByType<Terrain>();
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain t = terrains[i];
                if (t == null || t.materialTemplate == null) continue;

                Material orig = t.materialTemplate;
                Material radial = ResolveRadialMaterial(orig);
                if (radial != null && radial != orig)
                {
                    s_OriginalTerrains[t] = orig;
                    Undo.RecordObject(t, "Apply Radial Terrain Material");
                    t.materialTemplate = radial;
                    EditorUtility.SetDirty(t);
                    terrainCount++;
                }
            }

            if (rendererCount > 0 || terrainCount > 0)
            {
                Undo.IncrementCurrentGroup();
                Debug.Log(
                    $"[RadialApplier] 適用: Renderer {rendererCount}件, Terrain {terrainCount}件");
            }
            else
            {
                Debug.Log("[RadialApplier] 差し替え対象が見つかりませんでした。");
            }

            return (rendererCount, terrainCount);
        }

        /// <summary>
        /// 最後に <see cref="ApplyToScene"/> で差し替えたマテリアルを元に戻します。
        /// </summary>
        public static void Revert()
        {
            // Renderer
            foreach (KeyValuePair<Object, Material[]> kv in s_OriginalRenderers)
            {
                Renderer r = kv.Key as Renderer;
                if (r != null)
                {
                    Undo.RecordObject(r, "Revert Radial Materials");
                    r.sharedMaterials = kv.Value;
                    EditorUtility.SetDirty(r);
                }
            }

            // Terrain
            foreach (KeyValuePair<Terrain, Material> kv in s_OriginalTerrains)
            {
                Terrain t = kv.Key;
                if (t != null)
                {
                    Undo.RecordObject(t, "Revert Radial Terrain Material");
                    t.materialTemplate = kv.Value;
                    EditorUtility.SetDirty(t);
                }
            }

            Undo.IncrementCurrentGroup();

            Debug.Log(
                $"[RadialApplier] 復元: Renderer {s_OriginalRenderers.Count}件, " +
                $"Terrain {s_OriginalTerrains.Count}件");

            s_OriginalRenderers.Clear();
            s_OriginalTerrains.Clear();
        }

        /// <summary>
        /// キャッシュを使わず、シーン内の Omni マテリアルを元に戻します。
        /// Unity 再コンパイルでキャッシュが消えた後の復元用です。
        /// </summary>
        public static (int renderers, int terrains) ForceRevert()
        {
            int rCount = 0, tCount = 0;

            Renderer[] renderers = Object.FindObjectsByType<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                Material[] mats = r.sharedMaterials;
                bool changed = false;
                Material[] restored = new Material[mats.Length];

                for (int j = 0; j < mats.Length; j++)
                {
                    restored[j] = mats[j];
                    if (mats[j] == null) continue;

                    string omniPath = AssetDatabase.GetAssetPath(mats[j]);
                    string originalPath = GetSourcePath(omniPath);
                    if (originalPath == null) continue;

                    var original = LoadSourceMaterial(originalPath, mats[j].name);
                    if (original != null && original != mats[j])
                    {
                        restored[j] = original;
                        changed = true;
                    }
                }

                if (changed)
                {
                    Undo.RecordObject(r, "Force Revert Radial Materials");
                    r.sharedMaterials = restored;
                    EditorUtility.SetDirty(r);
                    rCount++;
                }
            }

            // Terrain
            Terrain[] terrains = Object.FindObjectsByType<Terrain>();
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain t = terrains[i];
                if (t == null || t.materialTemplate == null) continue;

                string omniPath = AssetDatabase.GetAssetPath(t.materialTemplate);
                string originalPath = GetSourcePath(omniPath);
                if (originalPath == null) continue;

                var original = LoadSourceMaterial(originalPath, t.materialTemplate.name);
                if (original != null && original != t.materialTemplate)
                {
                    Undo.RecordObject(t, "Force Revert Terrain Material");
                    t.materialTemplate = original;
                    EditorUtility.SetDirty(t);
                    tCount++;
                }
            }

            Undo.IncrementCurrentGroup();
            Debug.Log($"[RadialApplier] ForceRevert: Renderer {rCount}件, Terrain {tCount}件");
            return (rCount, tCount);
        }

        /// <summary>
        /// Omni 出力パスから元のソースパスを逆引きします。
        /// Assets/Omni/Project/X → Assets/X, Assets/Omni/Packages/X → Packages/X
        /// </summary>
        private static Material LoadSourceMaterial(string sourcePath, string materialName)
        {
            if (string.IsNullOrEmpty(sourcePath))
                return null;

            Material direct = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            if (direct != null)
                return direct;

            if (string.IsNullOrEmpty(materialName))
                return null;

            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(sourcePath);
            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i] is Material candidate &&
                    string.Equals(candidate.name, materialName, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }

            return null;
        }
        private static string ResolveGeneratedSourcePath(string relativePath, string prefix)
        {
            string normalized = relativePath.Replace('\\', '/');
            string directory = System.IO.Path.GetDirectoryName(normalized)?.Replace('\\', '/');
            string directoryName = directory != null ? System.IO.Path.GetFileName(directory) : null;
            const string embeddedSuffix = "_Materials";
            if (!string.IsNullOrEmpty(directoryName) &&
                directoryName.EndsWith(embeddedSuffix, StringComparison.OrdinalIgnoreCase))
            {
                string containerName = directoryName.Substring(0, directoryName.Length - embeddedSuffix.Length);
                string parent = System.IO.Path.GetDirectoryName(directory)?.Replace('\\', '/');
                string sourceRelative = string.IsNullOrEmpty(parent)
                    ? containerName + ".fbx"
                    : parent + "/" + containerName + ".fbx";
                return prefix + sourceRelative;
            }

            return prefix + normalized;
        }
        private static string GetSourcePath(string omniPath)
        {
            if (string.IsNullOrEmpty(omniPath)) return null;

            const string projectPrefix = "Assets/Omni/Generated/Project/";
            const string packagesPrefix = "Assets/Omni/Generated/Packages/";

            if (omniPath.StartsWith(projectPrefix, StringComparison.OrdinalIgnoreCase))
                return ResolveGeneratedSourcePath(omniPath.Substring(projectPrefix.Length), "Assets/");
            if (omniPath.StartsWith(packagesPrefix, StringComparison.OrdinalIgnoreCase))
                return ResolveGeneratedSourcePath(omniPath.Substring(packagesPrefix.Length), "Packages/");

            return null;
        }

        /// <summary>
        /// シーン内の全 Renderer/Terrain のマテリアルを検査し、
        /// 差し替え可能かどうかのレポートを返します。
        /// </summary>
        public static string Validate()
        {
            var lines = new List<string>();
            lines.Add("=== Radial Material Validation ===");
            lines.Add("");

            int ok = 0;
            int missingRadial = 0;
            int noMaterial = 0;

            Renderer[] renderers = Object.FindObjectsByType<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0)
                {
                    noMaterial++;
                    continue;
                }

                for (int j = 0; j < mats.Length; j++)
                {
                    Material orig = mats[j];
                    if (orig == null) continue;

                    Material radial = ResolveRadialMaterial(orig);
                    if ((radial != null && radial != orig) || IsGeneratedRadialMaterial(orig))
                    {
                        ok++;
                    }
                    else if (radial == null && NeedsRadial(orig))
                    {
                        missingRadial++;
                        lines.Add(
                            $"❌ 変換版なし: {r.name}[{j}] = {orig.name} " +
                            $"(Shader: {orig.shader?.name})");
                    }
                }
            }

            lines.Add("");
            lines.Add($"✅ 差し替え可能: {ok}");
            lines.Add($"❌ 変換版が不足: {missingRadial}");
            lines.Add($"ℹ️ マテリアルなし: {noMaterial}");

            if (missingRadial > 0)
            {
                lines.Add("");
                lines.Add("→ Tools > Omni > Converter > Convert All Materials で変換してください。");
            }

            return string.Join("\n", lines);
        }

        /// <summary>
        /// マテリアルに対応する Omni 変換版を解決します。
        /// </summary>
        private static Material ResolveRadialMaterial(Material original)
        {
            if (original == null) return null;

            string srcPath = AssetDatabase.GetAssetPath(original);
            if (string.IsNullOrEmpty(srcPath)) return null;


            // Already generated Omni material: it is already the radial target.
            if (srcPath.StartsWith("Assets/Omni/Generated/", StringComparison.OrdinalIgnoreCase))
                return original;

            string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(original);
            return AssetDatabase.LoadAssetAtPath<Material>(omniPath);
        }

        /// <summary>
        /// このマテリアルが Radial 化できる対象かどうかを返します。
        /// </summary>
        private static bool IsGeneratedRadialMaterial(Material material)
        {
            if (material == null) return false;
            string path = AssetDatabase.GetAssetPath(material);
            return !string.IsNullOrEmpty(path) &&
                   path.StartsWith("Assets/Omni/Generated/", StringComparison.OrdinalIgnoreCase);
        }

        private static bool NeedsRadial(Material material)
        {
            if (material == null || material.shader == null) return false;

            string shaderName = material.shader.name;

            // URP 標準シェーダー
            if (shaderName.StartsWith("Universal Render Pipeline/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // ShaderGraph
            string shaderPath = AssetDatabase.GetAssetPath(material.shader);
            if (!string.IsNullOrEmpty(shaderPath) &&
                shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// アクティブシーンの MainCamera に <see cref="RadialCamera"/> が
        /// 付いていることを確認し、なければ追加します。
        /// </summary>
        public static RadialCamera EnsureRadialCameraOnMain()
        {
            Camera main = Camera.main;
            if (main == null)
            {
                Debug.LogWarning("[RadialApplier] MainCamera が見つかりません。");
                return null;
            }

            return RadialCamera.GetOrAdd(main);
        }

        // ── Menu Items ──────────────────────────────────────────

        [MenuItem("Tools/Omni/Converter/Scan Scene Materials (一時的)")]
        private static void MenuScan()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string folder = $"Assets/Scenes/{scene.name}";
            var materials = RadialMaterialConverter.ScanMaterials(folder);
            string report = RadialMaterialConverter.GenerateReport(materials);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Radial Scan", report, "OK");
        }

        [MenuItem("Tools/Omni/Converter/Convert All Materials (一時的)")]
        private static void MenuConvertAll()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string folder = $"Assets/Scenes/{scene.name}";

            // 1. ShaderGraph を先に変換
            List<string> sgPaths = RadialMaterialConverter.ScanShaderGraphs(folder);
            int sgConverted = 0;
            for (int i = 0; i < sgPaths.Count; i++)
            {
                string result = RadialMaterialConverter.ConvertShaderGraph(sgPaths[i]);
                if (result != null) sgConverted++;
            }

            // 2. マテリアルを変換
            var materials = RadialMaterialConverter.ScanMaterials(folder);
            int matConverted = 0;
            for (int i = 0; i < materials.Count; i++)
            {
                Material result = RadialMaterialConverter.ConvertMaterial(materials[i]);
                if (result != null) matConverted++;
            }

            RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog(
                "Convert Complete",
                $"ShaderGraph: {sgConverted}/{sgPaths.Count} 変換\n" +
                $"Material:   {matConverted}/{materials.Count} 変換\n\n" +
                "→ 次に Tools > Omni > Converter > Apply Radial to Scene でシーンに適用してください。",
                "OK");
        }

        [MenuItem("Tools/Omni/Converter/Apply Radial to Scene (一時的)")]
        private static void MenuApplyToScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            (int r, int t) = ApplyToScene();
            EnsureRadialCameraOnMain();

            EditorUtility.DisplayDialog(
                "Apply Complete",
                $"Renderer: {r}件\nTerrain: {t}件\n\n" +
                "RadialCamera を MainCamera に確認しました。",
                "OK");
        }

        [MenuItem("Tools/Omni/Converter/Revert Radial from Scene (一時的)")]
        private static void MenuRevert()
        {
            Revert();
            EditorUtility.DisplayDialog("Revert Complete", "マテリアルを元に戻しました。", "OK");
        }

        [MenuItem("Tools/Omni/Converter/Validate Scene (一時的)")]
        private static void MenuValidate()
        {
            string report = Validate();
            Debug.Log(report);
            EditorUtility.DisplayDialog("Radial Validation", report, "OK");
        }
    }
}