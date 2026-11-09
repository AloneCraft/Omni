using System;
using System.Collections.Generic;
using System.Linq;
using Omni.NativeDraw.Generation;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>ロード済み Scene の Grass source を発見し、供給元を一括登録する。</summary>
    internal sealed class GrassSceneProviderBatch : IDisposable
    {
        private readonly List<GrassProviderRegistration> registrations = new List<GrassProviderRegistration>();
        private const string ControllerType = "Acetix.Grass.GrassInstancerController";
        private const string ControllerSuffix = "/Scripts/GrassInstancerController.cs";
        private const string SettingsType = "Acetix.Grass.GrassInstancerSettings";
        private const string SettingsSuffix = "/Scripts/GrassInstancerSettings.cs";

        internal static GrassSceneProviderBatch PrepareFromCatalog(
            IEnumerable<GrassEnvironmentSelection.Profile> profiles,
            string sourceProfile,
            string catalogPath,
            IReadOnlyDictionary<string, GrassIndirectPlan.Manifest> installations)
        {
            var fingerprints = GrassSourceProfileCatalog.Load(catalogPath, sourceProfile);
            return Prepare(profiles, sourceProfile, fingerprints, installations);
        }

        internal static GrassSceneProviderBatch Prepare(
            IEnumerable<GrassEnvironmentSelection.Profile> profiles,
            string sourceProfile,
            IReadOnlyDictionary<string, string> sourceFingerprints,
            IReadOnlyDictionary<string, GrassIndirectPlan.Manifest> installations)
        {
            if (profiles == null) throw new ArgumentNullException(nameof(profiles));
            if (sourceFingerprints == null) throw new ArgumentNullException(nameof(sourceFingerprints));
            var roots = DiscoverRoots();

            var batch = new GrassSceneProviderBatch();
            var profileList = profiles.ToArray();
            try
            {
                // 登録前に全 root と設定・生成資産を検証し、一部だけ登録された状態を作らない。
                foreach (string root in roots)
                {
                    GrassIndirectPlan.Manifest installed = null;
                    installations?.TryGetValue(root, out installed);
                    var binding = new GrassSceneSourceBinding(root, sourceProfile, sourceFingerprints, installed);
                    binding.CreateMaterialSource().EnumerateMaterials();
                }
                foreach (string root in roots)
                {
                    GrassIndirectPlan.Manifest installed = null;
                    installations?.TryGetValue(root, out installed);
                    batch.registrations.Add(installed != null
                        ? GrassProviderRegistration.PrepareInstalled(root, profileList, sourceProfile, sourceFingerprints, installed)
                        : GrassProviderRegistration.Prepare(root, profileList, sourceProfile, sourceFingerprints, null));
                }
                return batch;
            }
            catch
            {
                batch.Dispose();
                throw;
            }
        }

        /// <summary>ロード済み Scene の対象を列挙するだけで、供給元は登録しない。</summary>
        internal static IReadOnlyList<string> DiscoverRoots()
        {
            var roots = new SortedSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null || component.GetType().FullName != ControllerType) continue;
                    string path = AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(component));
                    if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                        !path.EndsWith(ControllerSuffix, StringComparison.Ordinal))
                        throw new InvalidOperationException("Grass controller source is not at a recognized project path.");
                    roots.Add(path.Substring(0, path.Length - ControllerSuffix.Length));
                }
            }

            return roots.ToArray();
        }

        /// <summary>未ロード Scene が参照し得る Settings アセットのソースを、登録せず列挙する。</summary>
        internal static IReadOnlyList<string> DiscoverProjectRoots()
        {
            var roots = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var item in DiscoverProjectInventory()) roots.Add(item.root);
            return roots.ToArray();
        }

        /// <summary>指定 source root に属する Project Settings を登録せず列挙する。</summary>
        internal static IReadOnlyList<ScriptableObject> DiscoverProjectSettings(string sourceRoot)
        {
            if (string.IsNullOrEmpty(sourceRoot)) throw new ArgumentException("Grass source root is required.");
            return DiscoverProjectInventory().Where(item => string.Equals(item.root, sourceRoot, StringComparison.Ordinal))
                .Select(item => item.settings).Distinct().ToArray();
        }

        private static List<(string root, ScriptableObject settings)> DiscoverProjectInventory()
        {
            var inventory = new List<(string root, ScriptableObject settings)>();
            foreach (string guid in AssetDatabase.FindAssets("t:" + SettingsType, new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
                    throw new InvalidOperationException("Grass Settings asset path is unavailable or outside project assets.");
                UnityEngine.Object[] objects = AssetDatabase.LoadAllAssetsAtPath(path);
                if (objects == null || objects.Length == 0)
                    throw new InvalidOperationException("Grass Settings asset could not be inspected: " + path);
                bool foundSettings = false;
                foreach (var asset in objects)
                {
                    if (asset == null)
                        throw new InvalidOperationException("Grass Settings asset contains an unresolved object: " + path);
                    if (!(asset is ScriptableObject settings) || settings.GetType().FullName != SettingsType) continue;
                    foundSettings = true;
                    string script = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(settings));
                    if (string.IsNullOrEmpty(script) || !script.StartsWith("Assets/", StringComparison.Ordinal) ||
                        !script.EndsWith(SettingsSuffix, StringComparison.Ordinal))
                        throw new InvalidOperationException("Grass Settings source is not at a recognized project path.");
                    inventory.Add((script.Substring(0, script.Length - SettingsSuffix.Length), settings));
                }
                if (!foundSettings)
                    throw new InvalidOperationException("Grass Settings search result contains no recognized Settings object: " + path);
            }
            return inventory;
        }

        public void Dispose()
        {
            for (int index = registrations.Count - 1; index >= 0; index--) registrations[index].Dispose();
            registrations.Clear();
        }
    }
}
