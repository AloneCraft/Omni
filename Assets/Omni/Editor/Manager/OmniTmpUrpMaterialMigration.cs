using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 既存TMP MaterialをGUIDを維持したまま公式URP原本へ移行し、Omni Managerの
    /// 共通経路でRadial版を生成します。GUID参照のため全Scene/Prefabへ一括波及し、
    /// Active Sceneでは表示モードに依存せず、BRG Manifestが解決できるURP
    /// Authoring正本へ即時同期します。Radial生成物はsidecarとして使用します。
    /// </summary>
    public static class OmniTmpUrpMaterialMigration
    {
        internal const string MainFontAssetPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset";
        internal const string SourceShaderPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph";
        internal const string SourceUnlitShaderPath = "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph";
        internal const string SourceMaterialPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/TMP_SDF_URP_Lit_LiberationSans.mat";
        private const string LegacyTmpShaderFileName = "TMP_SDF-Mobile.shader";
        private const string LegacyRadialMaterialPath =
            "Assets/Omni/Runtime/Sharders/RadialTMPSDF_LiberationSans.mat";

        /// <summary>
        /// Material Assetの移動は全参照へ波及します。Active SceneのワールドTMPだけは
        /// Undo可能に表示Materialを同期し、Sceneを保存せずDirtyにします。
        /// </summary>
        /// <returns>移行件数と生成先を含む診断文字列。</returns>
        public static string MigrateActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene))
                throw new InvalidOperationException("The active Scene is not a writable normal Scene.");

            Material sourceMaterial = EnsureSourceMaterial();
            if (sourceMaterial == null)
                throw new InvalidOperationException("Could not create the URP TMP source Material.");

            Material radialMaterial = OmniMaterialGenerator.Generate(sourceMaterial);
            if (radialMaterial == null)
                throw new InvalidOperationException(
                    "Omni Manager failed to generate the Radial TMP Material from the URP source.");

            Material embeddedRadialMaterial = MigrateMainFontAssetEmbeddedMaterial();

            int migratedLegacy = MigrateReferencedLegacyTmpMaterials(scene);

            bool radialActive = HasEnabledRadialCamera(scene);
            // BRG/Legacy のどちらでも、Scene/Rendererが保持するMaterialは
            // 常にURPのAuthoring正本に固定します。生成Radial Materialを直接
            // 参照させると、BRG Manifestのsource→sidecar対応が切れ、Play中
            // のruntime clone辞書が存在しないEditor/SceneViewで登録不能になります。
            // 生成物はOmni Managerのsidecar/変換出力としてのみ使用します。
            Material displayMaterial = sourceMaterial;
            int changed = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
                changed += UpdateWorldTmpComponents(roots[i], displayMaterial);

            if (changed > 0) EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            return
                $"scene={scene.path}, source={SourceMaterialPath}, " +
                $"generated={AssetDatabase.GetAssetPath(radialMaterial)}, " +
                $"embeddedGenerated={AssetDatabase.GetAssetPath(embeddedRadialMaterial)}, " +
                $"tmp={changed}, legacyTmp={migratedLegacy}, " +
                $"radialActive={radialActive}, sceneSaved=false";
        }

        /// <summary>
        /// Active Scene の Renderer が直接または生成物経由で参照している旧BRP版TMPを、
        /// 公式URP Lit Graphへ置き換えます。生成MaterialのGUIDは変更せず、
        /// <see cref="OmniMaterialGenerator.Regenerate"/> を通してRadial sidecarも更新します。
        /// </summary>
        private static int MigrateReferencedLegacyTmpMaterials(Scene scene)
        {
            Shader urpShader = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (urpShader == null)
                throw new InvalidOperationException(
                    "The official URP TMP Lit Shader Graph could not be loaded: " +
                    SourceShaderPath);

            List<Material> legacySources = CollectReferencedLegacyTmpMaterials(scene);
            int migrated = 0;
            for (int index = 0; index < legacySources.Count; index++)
            {
                Material source = legacySources[index];
                if (!TryMigrateLegacyTmpMaterial(source, urpShader, out string reason))
                    throw new InvalidOperationException(reason);
                migrated++;
            }

            if (migrated > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            }

            return migrated;
        }

        /// <summary>
        /// SceneのMeshRendererとTextMeshProのserialized Material参照を正本として、
        /// 旧TMP Shaderを持つsource Materialだけを一意に集めます。
        /// </summary>
        private static List<Material> CollectReferencedLegacyTmpMaterials(Scene scene)
        {
            var result = new List<Material>();
            var seen = new HashSet<Material>();
            if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene))
                return result;

            GameObject[] roots = scene.GetRootGameObjects();
            for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
            {
                MeshRenderer[] renderers =
                    roots[rootIndex].GetComponentsInChildren<MeshRenderer>(true);
                for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
                {
                    Material[] materials = renderers[rendererIndex].sharedMaterials;
                    for (int materialIndex = 0;
                         materials != null && materialIndex < materials.Length;
                         materialIndex++)
                    {
                        TryAddLegacySource(materials[materialIndex], seen, result);
                    }
                }

                MonoBehaviour[] components =
                    roots[rootIndex].GetComponentsInChildren<MonoBehaviour>(true);
                for (int componentIndex = 0;
                     componentIndex < components.Length;
                     componentIndex++)
                {
                    MonoBehaviour component = components[componentIndex];
                    if (component == null || !string.Equals(
                            component.GetType().FullName,
                            "TMPro.TextMeshPro",
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var serialized = new SerializedObject(component);
                    SerializedProperty sharedMaterial =
                        serialized.FindProperty("m_sharedMaterial");
                    if (sharedMaterial != null &&
                        sharedMaterial.objectReferenceValue is Material material)
                    {
                        TryAddLegacySource(material, seen, result);
                    }
                }
            }

            return result;
        }

        private static void TryAddLegacySource(
            Material referenced,
            HashSet<Material> seen,
            List<Material> result)
        {
            if (referenced == null || referenced.shader == null ||
                !IsLegacyTmpShaderPath(AssetDatabase.GetAssetPath(referenced.shader)))
            {
                return;
            }

            Material source = referenced;
            string materialPath = AssetDatabase.GetAssetPath(referenced);
            if (RadialSourceResolver.IsGeneratedPath(materialPath))
            {
                source = RadialSourceResolver.ResolveSourceMaterial(
                    referenced,
                    out string resolveReason);
                if (source == null)
                {
                    throw new InvalidOperationException(
                        "Legacy generated TMP Material has no resolvable source: " +
                        materialPath + ". " + resolveReason);
                }
            }

            if (source != null && seen.Add(source)) result.Add(source);
        }

        private static bool TryMigrateLegacyTmpMaterial(
            Material source,
            Shader urpShader,
            out string reason)
        {
            reason = null;
            if (source == null || urpShader == null)
            {
                reason = "Legacy TMP migration received a null Material or URP Shader.";
                return false;
            }

            string sourcePath = AssetDatabase.GetAssetPath(source);
            if (!EditorUtility.IsPersistent(source) || string.IsNullOrEmpty(sourcePath))
            {
                reason = "Legacy TMP Material is not a persistent asset: " + source.name;
                return false;
            }

            Material snapshot = new Material(source);
            try
            {
                // Graph側に存在する同名プロパティ値だけを引き継ぎ、最後にShaderを
                // 明示的に戻します。BRP専用キーワードを残してGraphを不正状態に
                // しないため、キーワードはURP側のimport結果に任せます。
                source.shader = urpShader;
                source.CopyPropertiesFromMaterial(snapshot);
                source.shader = urpShader;
                EditorUtility.SetDirty(source);

                Material radial = OmniMaterialGenerator.Regenerate(source);
                if (radial == null)
                {
                    reason =
                        "Omni Manager could not regenerate the Radial TMP Material: " +
                        sourcePath;
                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                reason =
                    "Legacy TMP Material migration failed: " + sourcePath + "\n" +
                    exception.Message;
                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(snapshot);
            }
        }

        /// <summary>旧TMP Shader判定をテストと診断で共有します。</summary>
        internal static bool IsLegacyTmpShaderPathForTests(string shaderPath) =>
            IsLegacyTmpShaderPath(shaderPath);

        /// <summary>指定Sceneで旧TMP sourceが残っている数をテストします。</summary>
        internal static int CountReferencedLegacyTmpMaterialsForTests(Scene scene) =>
            CollectReferencedLegacyTmpMaterials(scene).Count;

        private static bool IsLegacyTmpShaderPath(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath)) return false;
            string normalized = shaderPath.Replace('\\', '/');
            return normalized.EndsWith(
                "/" + LegacyTmpShaderFileName,
                StringComparison.OrdinalIgnoreCase);
        }

        internal static Material FindMainFontAssetEmbeddedMaterialForTests()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(
                MainFontAssetPath);
            for (int index = 0; index < assets.Length; index++)
            {
                if (assets[index] is Material material)
                    return material;
            }

            return null;
        }

        private static Material MigrateMainFontAssetEmbeddedMaterial()
        {
            Shader sourceShader = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (sourceShader == null)
                throw new InvalidOperationException(
                    "The official URP TMP Lit Shader Graph could not be loaded: " +
                    SourceShaderPath);

            Material embedded = FindMainFontAssetEmbeddedMaterialForTests();
            if (embedded == null)
                throw new InvalidOperationException(
                    "The main TMP FontAsset does not contain a Material: " +
                    MainFontAssetPath);

            if (embedded.shader != sourceShader)
            {
                Material snapshot = new Material(embedded);
                embedded.shader = sourceShader;
                embedded.CopyPropertiesFromMaterial(snapshot);
                embedded.shader = sourceShader;
                UnityEngine.Object.DestroyImmediate(snapshot);
                EditorUtility.SetDirty(embedded);
                EditorUtility.SetDirty(AssetDatabase.LoadMainAssetAtPath(MainFontAssetPath));
            }

            Material radial = OmniMaterialGenerator.Regenerate(embedded);
            if (radial == null)
                throw new InvalidOperationException(
                    "Omni Manager could not regenerate the Radial Material for: " +
                    MainFontAssetPath);
            return radial;
        }

        private static Material EnsureSourceMaterial()
        {
            Shader sourceShader = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (sourceShader == null) return null;

            Material material = AssetDatabase.LoadAssetAtPath<Material>(SourceMaterialPath);
            if (material == null)
            {
                Material legacy =
                    AssetDatabase.LoadAssetAtPath<Material>(LegacyRadialMaterialPath);
                if (legacy == null)
                {
                    throw new InvalidOperationException(
                        "Neither the migrated URP TMP Material nor the legacy Radial TMP " +
                        "Material exists.");
                }

                string moveError =
                    AssetDatabase.MoveAsset(LegacyRadialMaterialPath, SourceMaterialPath);
                if (!string.IsNullOrEmpty(moveError))
                    throw new InvalidOperationException(moveError);
                material = AssetDatabase.LoadAssetAtPath<Material>(SourceMaterialPath);
            }

            // Asset移動でGUIDを維持するため、PrefabとSceneの大量参照は書き換えません。
            // 公式TMP Graphは標準property名を維持するので、既存Atlas/SDF係数を再利用できます。
            material.shader = sourceShader;
            material.name = "TMP_SDF_URP_Lit_LiberationSans";
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static int UpdateWorldTmpComponents(GameObject root, Material material)
        {
            int changed = 0;
            MonoBehaviour[] components = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < components.Length; i++)
            {
                MonoBehaviour component = components[i];
                if (component == null || !string.Equals(
                        component.GetType().FullName,
                        "TMPro.TextMeshPro",
                        StringComparison.Ordinal))
                {
                    continue;
                }

                var serialized = new SerializedObject(component);
                SerializedProperty sharedMaterial = serialized.FindProperty("m_sharedMaterial");
                bool componentChanged = sharedMaterial != null &&
                    sharedMaterial.objectReferenceValue != material;
                if (componentChanged)
                {
                    Undo.RecordObject(component, "Omni: Migrate World TMP Material to URP");
                    sharedMaterial.objectReferenceValue = material;
                    serialized.ApplyModifiedProperties();
                    EditorUtility.SetDirty(component);
                }

                MeshRenderer renderer = component.GetComponent<MeshRenderer>();
                bool rendererChanged = renderer != null && renderer.sharedMaterial != material;
                if (rendererChanged)
                {
                    Undo.RecordObject(renderer, "Omni: Migrate World TMP Material to URP");
                    renderer.sharedMaterial = material;
                    EditorUtility.SetDirty(renderer);
                }
                if (componentChanged || rendererChanged) changed++;
            }
            return changed;
        }

        private static bool HasEnabledRadialCamera(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                Camera[] cameras = roots[i].GetComponentsInChildren<Camera>(true);
                for (int c = 0; c < cameras.Length; c++)
                {
                    RadialCamera radial = cameras[c].GetComponent<RadialCamera>();
                    if (radial != null && radial.enabled) return true;
                }
            }
            return false;
        }
    }
}
