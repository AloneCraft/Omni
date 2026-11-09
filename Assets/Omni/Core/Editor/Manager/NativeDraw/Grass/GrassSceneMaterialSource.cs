using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    // The versioned adapter supplies source-identity checks; this class never binds a vendor assembly.
    internal sealed class GrassSceneMaterialSource : IOmniExternalMaterialSource
    {
        internal sealed class Binding
        {
            internal ScriptableObject Settings;
            internal Material Material;
            internal ComputeShader Compute;
        }
        private readonly Func<MonoBehaviour, bool> isCandidate;
        private readonly Func<MonoBehaviour, bool> verifyController;
        private readonly Func<ScriptableObject, bool> verifySettings;

        internal GrassSceneMaterialSource(
            Func<MonoBehaviour, bool> isCandidate,
            Func<MonoBehaviour, bool> verifyController,
            Func<ScriptableObject, bool> verifySettings)
        {
            this.isCandidate = isCandidate ?? throw new ArgumentNullException(nameof(isCandidate));
            this.verifyController = verifyController ?? throw new ArgumentNullException(nameof(verifyController));
            this.verifySettings = verifySettings ?? throw new ArgumentNullException(nameof(verifySettings));
        }

        public IEnumerable<Material> EnumerateMaterials()
        {
            var result = new HashSet<Material>();
            foreach (Binding binding in EnumerateBindings()) result.Add(binding.Material);
            return result;
        }

        // 生成・復元側が Settings と依存資産を同じ対象として扱うための読み取り結果。
        internal IReadOnlyList<Binding> EnumerateBindings()
        {
            var result = new List<Binding>();
            var seen = new HashSet<ScriptableObject>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null || !isCandidate(component)) continue;
                    if (!verifyController(component))
                        throw new InvalidOperationException("Grass controller source does not match the selected adapter.");
                    var controller = new SerializedObject(component);
                    var settingsProperty = controller.FindProperty("_settings");
                    var settings = settingsProperty == null ? null : settingsProperty.objectReferenceValue as ScriptableObject;
                    Binding binding = BindSettings(settings);
                    if (seen.Add(settings)) result.Add(binding);
                }
            }
            return result;
        }

        /// <summary>指定された Project Settings を Scene と同じ参照・ソース検証で結び付ける。</summary>
        internal IReadOnlyList<Binding> EnumerateProjectBindings(IEnumerable<ScriptableObject> settingsAssets)
        {
            if (settingsAssets == null) throw new ArgumentNullException(nameof(settingsAssets));
            var result = new List<Binding>();
            var seen = new HashSet<ScriptableObject>();
            foreach (ScriptableObject settings in settingsAssets)
            {
                Binding binding = BindSettings(settings);
                if (seen.Add(settings)) result.Add(binding);
            }
            return result;
        }

        private Binding BindSettings(ScriptableObject settings)
        {
            if (settings == null || !EditorUtility.IsPersistent(settings) || !verifySettings(settings))
                throw new InvalidOperationException("Grass settings are missing or have an unrecognized source.");
            var serializedSettings = new SerializedObject(settings);
            var materialProperty = serializedSettings.FindProperty("Material");
            var material = materialProperty == null ? null : materialProperty.objectReferenceValue as Material;
            if (material == null || !EditorUtility.IsPersistent(material))
                throw new InvalidOperationException("Grass settings do not reference a persistent Material.");
            var computeProperty = serializedSettings.FindProperty("GrassComputeShader");
            var compute = computeProperty == null ? null : computeProperty.objectReferenceValue as ComputeShader;
            if (compute == null || !EditorUtility.IsPersistent(compute))
                throw new InvalidOperationException("Grass settings do not reference a persistent ComputeShader.");
            return new Binding { Settings = settings, Material = material, Compute = compute };
        }
    }
}
