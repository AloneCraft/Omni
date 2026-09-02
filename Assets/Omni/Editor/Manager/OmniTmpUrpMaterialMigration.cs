using System;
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
    /// Active Sceneでは現在の表示モードに合うMaterialへ即時同期します。
    /// </summary>
    public static class OmniTmpUrpMaterialMigration
    {
        internal const string SourceShaderPath =
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph";
        internal const string SourceMaterialPath =
            "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/TMP_SDF_URP_Lit_LiberationSans.mat";
        private const string LegacyRadialMaterialPath =
            "Assets/Omni/Runtime/Sharders/RadialTMPSDF_LiberationSans.mat";

        /// <summary>
        /// Material Assetの移動は全参照へ波及します。Active SceneのワールドTMPだけは
        /// Undo可能に表示Materialを同期し、Sceneを保存せずDirtyにします。
        /// </summary>
        /// <returns>移行件数と生成先を含む診断文字列。</returns>
        [MenuItem("Omni/Migrate Active Scene World TextMeshPro Materials to URP")]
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

            bool radialActive = HasEnabledRadialCamera(scene);
            Material displayMaterial = radialActive ? radialMaterial : sourceMaterial;
            int changed = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
                changed += UpdateWorldTmpComponents(roots[i], displayMaterial);

            if (changed > 0) EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            return
                $"scene={scene.path}, source={SourceMaterialPath}, " +
                $"generated={AssetDatabase.GetAssetPath(radialMaterial)}, " +
                $"tmp={changed}, radialActive={radialActive}, sceneSaved=false";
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
                if (sharedMaterial == null || sharedMaterial.objectReferenceValue == material) continue;

                Undo.RecordObject(component, "Omni: Migrate World TMP Material to URP");
                sharedMaterial.objectReferenceValue = material;
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(component);

                MeshRenderer renderer = component.GetComponent<MeshRenderer>();
                if (renderer != null && renderer.sharedMaterial != material)
                {
                    Undo.RecordObject(renderer, "Omni: Migrate World TMP Material to URP");
                    renderer.sharedMaterial = material;
                    EditorUtility.SetDirty(renderer);
                }
                changed++;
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
