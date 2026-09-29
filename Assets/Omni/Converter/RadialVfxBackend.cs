using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Converter
{
    public enum RadialVfxBackendState
    {
        Native,
        NeedsGeneration,
        Generating,
        Ready,
        Stale,
        Faulted,
    }

    public struct RadialVfxSceneState
    {
        public RadialVfxBackendState Backend;
        public int RequiredAssets;
        public int ReadyAssets;
        public int StaleAssets;
        public int FaultedAssets;
        public int ManagedRuntimeMaterials;
        public string LastError;

        public bool IsReady => RequiredAssets == 0 ||
            (Backend == RadialVfxBackendState.Ready && ReadyAssets == RequiredAssets);
    }

    /// <summary>
    /// VFX Graphのsimulation assetを変更せず、外部化されたpresentation shaderだけを
    /// Radial対応へ変換するEditor backendです。生成は明示切替時だけ実行します。
    /// </summary>
    public static class RadialVfxBackend
    {
        public const string ManifestPath = OmniGeneratedAssetPaths.ProductVfxManifestPath;
        private const int ManifestSchemaVersion = 6;
        private const string ExternalizationPreference = "VFX.allowShaderExternalization";
        private const string ShaderDirectory = "Shaders";
        private const string ShaderExtension = ".vfxshader";

        [Serializable]
        private sealed class Manifest
        {
            public int schemaVersion = ManifestSchemaVersion;
            public string unityVersion;
            public string vfxPackageVersion;
            public List<Entry> assets = new List<Entry>();
        }

        [Serializable]
        private sealed class Entry
        {
            public string assetPath;
            public string assetName;
            public string assetGuid;
            public string dependencyHash;
            public string generatedShaderHash;
            public int generatedShaderCount;
        }

        private static bool s_IsGenerating;
        private static string s_LastError;
        private static Func<string, string> s_ManifestPathResolver;

        /// <summary>
        /// 製品外の検証・サンプル所有者が、VFX asset pathに対応する専用manifestを登録します。
        /// nullまたは空文字を返したassetは製品manifestへ記録します。
        /// </summary>
        public static void RegisterManifestPathResolver(Func<string, string> resolver)
        {
            s_ManifestPathResolver = resolver;
        }

        public static bool IsManagedRuntimeMaterial(Renderer renderer, Material material)
        {
            return renderer != null && material != null &&
                string.IsNullOrEmpty(AssetDatabase.GetAssetPath(material)) && IsVfxRenderer(renderer);
        }

        public static bool IsVfxRenderer(Renderer renderer)
        {
            return renderer != null &&
                string.Equals(renderer.GetType().FullName, "UnityEngine.VFX.VFXRenderer",
                    StringComparison.Ordinal);
        }

        public static RadialVfxSceneState ScanLoadedScenes()
        {
            List<VisualEffectAsset> assets = CollectLoadedSceneAssets(out int managedMaterials);
            return ScanAssetGroups(assets, managedMaterials);
        }

        /// <summary>Build対象が参照するVFX asset path群の外部化準備状態を返します。</summary>
        public static RadialVfxSceneState ScanAssetPaths(IEnumerable<string> assetPaths)
        {
            return ScanAssetGroups(CollectAssetPathAssets(assetPaths), managedMaterials: 0);
        }

        /// <summary>指定 asset 群を、呼出し側が所有する manifest に対して検査します。</summary>
        public static RadialVfxSceneState ScanAssetPaths(
            IEnumerable<string> assetPaths,
            string manifestPath)
        {
            var assets = new List<VisualEffectAsset>();
            var seen = new HashSet<VisualEffectAsset>();
            if (assetPaths != null)
            {
                foreach (string assetPath in assetPaths)
                {
                    VisualEffectAsset asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(assetPath);
                    if (asset != null && seen.Add(asset)) assets.Add(asset);
                }
            }

            assets.Sort((left, right) => string.CompareOrdinal(
                AssetDatabase.GetAssetPath(left), AssetDatabase.GetAssetPath(right)));
            return ScanAssets(assets, managedMaterials: 0, manifestPath);
        }

        private static RadialVfxSceneState ScanAssets(
            List<VisualEffectAsset> assets,
            int managedMaterials,
            string manifestPath)
        {
            var state = new RadialVfxSceneState
            {
                RequiredAssets = assets.Count,
                ManagedRuntimeMaterials = managedMaterials,
                LastError = s_LastError,
            };

            if (s_IsGenerating)
            {
                state.Backend = RadialVfxBackendState.Generating;
                return state;
            }

            if (assets.Count == 0)
            {
                state.Backend = RadialVfxBackendState.Native;
                return state;
            }

            Manifest manifest = LoadManifest(manifestPath);
            string packageVersion = ResolveVfxPackageVersion();
            bool manifestCompatible = manifest != null &&
                manifest.schemaVersion == ManifestSchemaVersion &&
                string.Equals(manifest.unityVersion, Application.unityVersion, StringComparison.Ordinal) &&
                string.Equals(manifest.vfxPackageVersion, packageVersion, StringComparison.Ordinal);

            for (int i = 0; i < assets.Count; i++)
            {
                string path = AssetDatabase.GetAssetPath(assets[i]);
                Entry entry = manifestCompatible ? FindEntry(manifest, path) : null;
                if (entry == null)
                {
                    state.StaleAssets++;
                    continue;
                }

                string dependencyHash = ComputeStableDependencyHash(path, assets[i].name);
                string generatedDirectory = GetGeneratedDirectory(path, assets[i].name);
                if (!string.Equals(entry.assetGuid, AssetDatabase.AssetPathToGUID(path),
                        StringComparison.Ordinal) ||
                    !string.Equals(entry.dependencyHash, dependencyHash, StringComparison.Ordinal) ||
                    entry.generatedShaderCount <= 0 ||
                    !TryComputeGeneratedFilesHash(
                        generatedDirectory,
                        entry.generatedShaderCount,
                        out string generatedShaderHash) ||
                    !string.Equals(entry.generatedShaderHash, generatedShaderHash,
                        StringComparison.Ordinal))
                {
                    state.StaleAssets++;
                    continue;
                }

                state.ReadyAssets++;
            }

            if (!string.IsNullOrEmpty(s_LastError))
            {
                state.Backend = RadialVfxBackendState.Faulted;
                state.FaultedAssets = Math.Max(1, state.RequiredAssets - state.ReadyAssets);
            }
            else if (state.StaleAssets > 0)
            {
                state.Backend = manifest == null
                    ? RadialVfxBackendState.NeedsGeneration
                    : RadialVfxBackendState.Stale;
            }
            else
            {
                state.Backend = RadialVfxBackendState.Ready;
            }

            return state;
        }

        public static bool GenerateForLoadedScenes(out string error)
        {
            return GenerateAssetGroups(CollectLoadedSceneAssets(out _), out error);
        }

        /// <summary>指定されたVFX asset path群の外部化shaderをまとめて再生成します。</summary>
        public static bool GenerateForAssetPaths(
            IEnumerable<string> assetPaths,
            out string error)
        {
            return GenerateAssetGroups(CollectAssetPathAssets(assetPaths), out error);
        }

        /// <summary>指定manifestから、別所有ルートのVFX entryだけを除去します。</summary>
        public static int RemoveManifestEntriesForAssetPathPrefix(
            string manifestPath,
            string assetPathPrefix)
        {
            Manifest manifest = LoadManifest(manifestPath);
            if (manifest?.assets == null || string.IsNullOrWhiteSpace(assetPathPrefix))
            {
                return 0;
            }

            int removed = manifest.assets.RemoveAll(entry =>
                entry != null && !string.IsNullOrEmpty(entry.assetPath) &&
                entry.assetPath.StartsWith(assetPathPrefix, StringComparison.OrdinalIgnoreCase));
            if (removed <= 0)
            {
                return 0;
            }

            File.WriteAllText(
                manifestPath,
                JsonUtility.ToJson(manifest, true),
                new UTF8Encoding(false));
            AssetDatabase.ImportAsset(manifestPath, ImportAssetOptions.ForceUpdate);
            return removed;
        }

        private static RadialVfxSceneState ScanAssetGroups(
            List<VisualEffectAsset> assets,
            int managedMaterials)
        {
            if (assets.Count == 0)
            {
                return new RadialVfxSceneState
                {
                    Backend = RadialVfxBackendState.Native,
                    ManagedRuntimeMaterials = managedMaterials,
                    LastError = s_LastError,
                };
            }

            var aggregate = new RadialVfxSceneState
            {
                Backend = RadialVfxBackendState.Native,
                ManagedRuntimeMaterials = managedMaterials,
                LastError = s_LastError,
            };
            foreach (KeyValuePair<string, List<VisualEffectAsset>> pair in
                     GroupAssetsByManifest(assets))
            {
                RadialVfxSceneState state = ScanAssets(pair.Value, 0, pair.Key);
                aggregate.RequiredAssets += state.RequiredAssets;
                aggregate.ReadyAssets += state.ReadyAssets;
                aggregate.StaleAssets += state.StaleAssets;
                aggregate.FaultedAssets += state.FaultedAssets;
                if (BackendSeverity(state.Backend) > BackendSeverity(aggregate.Backend))
                {
                    aggregate.Backend = state.Backend;
                }
                if (string.IsNullOrEmpty(aggregate.LastError) &&
                    !string.IsNullOrEmpty(state.LastError))
                {
                    aggregate.LastError = state.LastError;
                }
            }

            return aggregate;
        }

        private static bool GenerateAssetGroups(
            List<VisualEffectAsset> assets,
            out string error)
        {
            error = null;
            foreach (KeyValuePair<string, List<VisualEffectAsset>> pair in
                     GroupAssetsByManifest(assets))
            {
                if (!GenerateAssets(pair.Value, pair.Key, out error))
                {
                    return false;
                }
            }

            return true;
        }

        private static Dictionary<string, List<VisualEffectAsset>> GroupAssetsByManifest(
            List<VisualEffectAsset> assets)
        {
            var groups = new Dictionary<string, List<VisualEffectAsset>>(
                StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < assets.Count; index++)
            {
                VisualEffectAsset asset = assets[index];
                string assetPath = AssetDatabase.GetAssetPath(asset);
                string manifestPath = s_ManifestPathResolver?.Invoke(assetPath);
                if (string.IsNullOrWhiteSpace(manifestPath))
                {
                    manifestPath = ManifestPath;
                }
                if (!groups.TryGetValue(manifestPath, out List<VisualEffectAsset> group))
                {
                    group = new List<VisualEffectAsset>();
                    groups.Add(manifestPath, group);
                }
                group.Add(asset);
            }
            return groups;
        }

        private static int BackendSeverity(RadialVfxBackendState state) => state switch
        {
            RadialVfxBackendState.Faulted => 6,
            RadialVfxBackendState.Generating => 5,
            RadialVfxBackendState.Stale => 4,
            RadialVfxBackendState.NeedsGeneration => 3,
            RadialVfxBackendState.Ready => 2,
            RadialVfxBackendState.Native => 1,
            _ => 0,
        };

        /// <summary>
        /// 指定 asset 群の生成結果を、呼出し側が所有する manifest へ保存します。
        /// 製品 manifest から検証・sample asset への逆参照を作りません。
        /// </summary>
        public static bool GenerateForAssetPaths(
            IEnumerable<string> assetPaths,
            string manifestPath,
            out string error)
        {
            return GenerateAssets(CollectAssetPathAssets(assetPaths), manifestPath, out error);
        }

        private static bool GenerateAssets(
            List<VisualEffectAsset> assets,
            string manifestPath,
            out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(manifestPath))
            {
                error = "VFX manifest path is empty.";
                return false;
            }
            if (s_IsGenerating)
            {
                error = "VFX shader generation is already running.";
                return false;
            }

            if (assets.Count == 0)
            {
                s_LastError = null;
                return true;
            }

            s_IsGenerating = true;
            bool previousExternalization = EditorPrefs.GetBool(ExternalizationPreference, false);
            var writtenFiles = new List<string>();
            var previousContents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                // 既存.vfxshaderはVisualEffectImporterがmemory-mapしており、直接上書きすると
                // Windows error 1224になる。まずnative内蔵sourceへ同期してhandleを解放する。
                EditorPrefs.SetBool(ExternalizationPreference, false);
                for (int i = 0; i < assets.Count; i++)
                {
                    AssetDatabase.ImportAsset(
                        AssetDatabase.GetAssetPath(assets[i]),
                        ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }

                var manifest = new Manifest
                {
                    unityVersion = Application.unityVersion,
                    vfxPackageVersion = ResolveVfxPackageVersion(),
                };

                for (int assetIndex = 0; assetIndex < assets.Count; assetIndex++)
                {
                    VisualEffectAsset asset = assets[assetIndex];
                    string assetPath = AssetDatabase.GetAssetPath(asset);
                    object resource = GetVfxResource(assetPath);
                    if (resource == null)
                    {
                        throw new InvalidOperationException("VFX resource could not be loaded: " + assetPath);
                    }

                    string directory = GetGeneratedDirectory(assetPath, asset.name);
                    Directory.CreateDirectory(directory);
                    PrepareGeneratedDirectoryForRewrite(
                        directory, writtenFiles, previousContents);
                    int shaderCount = InvokeResource<int>(resource, "GetShaderSourceCount");
                    int patchedCount = 0;
                    for (int shaderIndex = 0; shaderIndex < shaderCount; shaderIndex++)
                    {
                        string sourceName = InvokeResource<string>(
                            resource, "GetShaderSourceName", shaderIndex);
                        string source = InvokeResource<string>(
                            resource, "GetShaderSource", shaderIndex);
                        RadialVfxShaderPatcher.PatchResult patch = RadialVfxShaderPatcher.Patch(source);
                        if (!string.IsNullOrEmpty(patch.Error))
                        {
                            throw new InvalidOperationException(
                                $"{assetPath} / {sourceName}: {patch.Error}");
                        }

                        if (patch.Supported) patchedCount++;
                        string generatedSource = patch.Supported ? patch.Text : source;
                        string outputPath = Path.Combine(
                            directory, GetGeneratedShaderFileName(sourceName, shaderIndex));
                        Backup(outputPath, previousContents);
                        string externalized = "//" + sourceName + "," + shaderIndex + "\n" +
                            "//Don't delete the previous line or this one\n" + generatedSource;
                        File.WriteAllText(outputPath, externalized, new UTF8Encoding(false));
                        writtenFiles.Add(outputPath);
                    }

                    if (patchedCount == 0)
                    {
                        throw new InvalidOperationException(
                            "No VFX presentation shader was found: " + assetPath);
                    }

                    if (!TryComputeGeneratedFilesHash(
                            directory, shaderCount, out string generatedShaderHash))
                    {
                        throw new InvalidOperationException(
                            "Generated VFX shader set is incomplete: " + assetPath);
                    }

                    manifest.assets.Add(new Entry
                    {
                        assetPath = assetPath,
                        assetName = asset.name,
                        assetGuid = AssetDatabase.AssetPathToGUID(assetPath),
                        dependencyHash = ComputeStableDependencyHash(assetPath, asset.name),
                        generatedShaderHash = generatedShaderHash,
                        generatedShaderCount = shaderCount,
                    });
                }

                string manifestDirectory = Path.GetDirectoryName(manifestPath);
                Directory.CreateDirectory(manifestDirectory);
                Backup(manifestPath, previousContents);
                File.WriteAllText(
                    manifestPath, JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
                writtenFiles.Add(manifestPath);

                EditorPrefs.SetBool(ExternalizationPreference, true);
                for (int i = 0; i < assets.Count; i++)
                {
                    AssetDatabase.ImportAsset(
                        AssetDatabase.GetAssetPath(assets[i]),
                        ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }

                // .vfxshaderが依存閉包へ加わった後のhashを正本にします。
                // 外部化前のhashを保存すると、生成直後からStaleへ戻ってしまいます。
                for (int i = 0; i < manifest.assets.Count; i++)
                {
                    manifest.assets[i].dependencyHash = ComputeStableDependencyHash(
                        manifest.assets[i].assetPath,
                        manifest.assets[i].assetName);
                }
                File.WriteAllText(
                    manifestPath, JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
                AssetDatabase.ImportAsset(manifestPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                s_LastError = null;
                return true;
            }
            catch (Exception exception)
            {
                string failure=exception.Message;
                try
                {
                    RestoreFiles(writtenFiles, previousContents);
                }
                catch(Exception restoreException)
                {
                    failure+="; VFX file rollback failed: "+restoreException.Message;
                    Debug.LogError("[Omni VFX] Rollback failure: " + restoreException);
                }
                s_LastError = failure;
                error = failure;
                Debug.LogError("[Omni VFX] " + exception);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                return false;
            }
            finally
            {
                EditorPrefs.SetBool(ExternalizationPreference, previousExternalization);
                s_IsGenerating = false;
            }
        }

        internal static void ClearFault()
        {
            s_LastError = null;
        }

        private static List<VisualEffectAsset> CollectAssetPathAssets(
            IEnumerable<string> assetPaths)
        {
            var result = new List<VisualEffectAsset>();
            var seen = new HashSet<VisualEffectAsset>();
            if (assetPaths != null)
            {
                foreach (string assetPath in assetPaths)
                {
                    VisualEffectAsset asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(
                        assetPath);
                    if (asset != null && seen.Add(asset))
                    {
                        result.Add(asset);
                    }
                }
            }

            result.Sort((left, right) => string.CompareOrdinal(
                AssetDatabase.GetAssetPath(left), AssetDatabase.GetAssetPath(right)));
            return result;
        }
        private static List<VisualEffectAsset> CollectLoadedSceneAssets(out int managedMaterials)
        {
            managedMaterials = 0;
            var result = new List<VisualEffectAsset>();
            var seen = new HashSet<VisualEffectAsset>();
            VisualEffect[] effects = UnityEngine.Object.FindObjectsByType<VisualEffect>(
                FindObjectsInactive.Include);
            for (int i = 0; i < effects.Length; i++)
            {
                VisualEffect effect = effects[i];
                if (effect == null || EditorSceneManager.IsPreviewScene(effect.gameObject.scene) ||
                    !RadialSwitchSceneScope.Includes(effect.gameObject.scene)) continue;
                VisualEffectAsset asset = effect.visualEffectAsset;
                if (asset != null && seen.Add(asset)) result.Add(asset);

                Renderer renderer = effect.GetComponent<Renderer>();
                if (renderer == null) continue;
                Material[] materials = renderer.sharedMaterials;
                for (int materialIndex = 0; materials != null && materialIndex < materials.Length; materialIndex++)
                {
                    Material material = materials[materialIndex];
                    if (material != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(material)))
                        managedMaterials++;
                }
            }

            result.Sort((left, right) => string.CompareOrdinal(
                AssetDatabase.GetAssetPath(left), AssetDatabase.GetAssetPath(right)));
            return result;
        }

        private static Manifest LoadManifest(string manifestPath)
        {
            if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath)) return null;
            try
            {
                return JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
            }
            catch (Exception exception)
            {
                s_LastError = "VFX manifest could not be read: " + exception.Message;
                return null;
            }
        }

        private static Entry FindEntry(Manifest manifest, string assetPath)
        {
            if (manifest?.assets == null) return null;
            for (int i = 0; i < manifest.assets.Count; i++)
            {
                if (string.Equals(manifest.assets[i].assetPath, assetPath, StringComparison.Ordinal))
                    return manifest.assets[i];
            }
            return null;
        }

        private static string ResolveVfxPackageVersion()
        {
            UnityEditor.PackageManager.PackageInfo package =
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
                    "Packages/com.unity.visualeffectgraph");
            return package != null ? package.version : "unknown";
        }

        private static object GetVfxResource(string assetPath)
        {
            Type resourceType = Type.GetType(
                "UnityEditor.VFX.VisualEffectResource, UnityEditor.VFXModule", false);
            if (resourceType == null)
            {
                throw new InvalidOperationException(
                    "UnityEditor.VFX.VisualEffectResource is unavailable.");
            }

            MethodInfo method = resourceType.GetMethod(
                "GetResourceAtPath",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                throw new MissingMethodException(resourceType.FullName, "GetResourceAtPath");
            }

            return method.Invoke(null, new object[] { assetPath });
        }

        private static T InvokeResource<T>(object resource, string methodName, params object[] arguments)
        {
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            MethodInfo method = resource.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
                throw new MissingMethodException(resource.GetType().FullName, methodName);
            return (T)method.Invoke(resource, arguments);
        }

        private static string GetGeneratedDirectory(string assetPath, string assetName)
        {
            return Path.Combine(Path.GetDirectoryName(assetPath), ShaderDirectory, assetName);
        }

        /// <summary>
        /// VFX Graph は Strip 等で同じ sourceName を複数 shader index に返すことがあります。
        /// index を含め、全 presentation shader を一対一で外部化します。
        /// </summary>
        internal static string GetGeneratedShaderFileName(string sourceName, int shaderIndex)
        {
            string safeName = string.IsNullOrWhiteSpace(sourceName)
                ? "Shader"
                : sourceName;
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                safeName = safeName.Replace(invalid, '_');
            }
            safeName = safeName.Replace('/', '_').Replace('\\', '_');
            return safeName + "_" + shaderIndex.ToString("D4") + ShaderExtension;
        }

        private static void PrepareGeneratedDirectoryForRewrite(
            string directory,
            List<string> writtenFiles,
            Dictionary<string, byte[]> previousContents)
        {
            string[] existing = Directory.GetFiles(directory, "*" + ShaderExtension);
            for (int i = 0; i < existing.Length; i++)
            {
                string path = existing[i];
                Backup(path, previousContents);
                File.Delete(path);
                writtenFiles.Add(path);
            }
        }

        private static bool TryComputeGeneratedFilesHash(
            string directory,
            int expectedCount,
            out string hash)
        {
            hash = string.Empty;
            if (!Directory.Exists(directory)) return false;

            string[] files = Directory.GetFiles(directory, "*" + ShaderExtension);
            if (files.Length != expectedCount) return false;
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            var fingerprint = new StringBuilder();
            for (int i = 0; i < files.Length; i++)
            {
                fingerprint.Append(Path.GetFileName(files[i])).Append('\n');
                fingerprint.Append(Hash128.Compute(
                    File.ReadAllText(files[i], Encoding.UTF8))).Append('\n');
            }

            hash = Hash128.Compute(fingerprint.ToString()).ToString();
            return true;
        }

        private static string ComputeStableDependencyHash(string assetPath, string assetName)
        {
            string generatedPrefix = GetGeneratedDirectory(assetPath, assetName)
                .Replace('\\', '/')
                .TrimEnd('/') + "/";
            string[] dependencies = AssetDatabase.GetDependencies(assetPath, true);
            Array.Sort(dependencies, StringComparer.Ordinal);

            var fingerprint = new StringBuilder();
            for (int i = 0; i < dependencies.Length; i++)
            {
                string dependency = dependencies[i].Replace('\\', '/');
                if (dependency.StartsWith(generatedPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                fingerprint.Append(dependency).Append('\n');
                if (dependency.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(dependency))
                {
                    fingerprint.Append(Hash128.Compute(
                        File.ReadAllText(dependency, Encoding.UTF8)));
                }
                else
                {
                    fingerprint.Append(AssetDatabase.GetAssetDependencyHash(dependency));
                }
                fingerprint.Append('\n');
            }

            return Hash128.Compute(fingerprint.ToString()).ToString();
        }

        private static void Backup(string path, Dictionary<string, byte[]> previousContents)
        {
            if (!previousContents.ContainsKey(path))
                previousContents.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
        }

        private static void RestoreFiles(
            List<string> writtenFiles, Dictionary<string, byte[]> previousContents)
        {
            for (int i = writtenFiles.Count - 1; i >= 0; i--)
            {
                string path = writtenFiles[i];
                if (!previousContents.TryGetValue(path, out byte[] contents)) continue;
                if (contents == null)
                {
                    if (File.Exists(path)) File.Delete(path);
                }
                else
                {
                    File.WriteAllBytes(path, contents);
                }
            }
        }
    }
}
