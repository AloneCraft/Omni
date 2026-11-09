using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.NativeDraw.Generation;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>検証済み Grass Settings の Compute 参照を、復元情報を残して切り替える。</summary>
    internal static class GrassComputeReferencePreparation
    {
        private sealed class AssetGroup
        {
            internal string Path;
            internal string Journal;
            internal byte[] Original;
            internal bool AlreadyGenerated;
            internal readonly List<ScriptableObject> Settings = new List<ScriptableObject>();
        }
        /// <summary>
        /// 呼出し側は workspace の排他と AssetDatabase の編集境界を保持し、manifest 保存を永続化する。
        /// 失敗時に journal が残る場合は変更を推測して戻さず、呼出し側に未完了として返す。
        /// </summary>
        internal static int Apply(string projectRoot, string sourceRoot, string generatedRoot,
            IReadOnlyList<GrassSceneMaterialSource.Binding> bindings, GrassIndirectPlan plan,
            Func<string, string> journalPathForAsset, Action<GrassIndirectPlan.Manifest> persistManifest)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            if (persistManifest == null) throw new ArgumentNullException(nameof(persistManifest));
            plan.ValidateInstalledState(projectRoot);

            string nativePath = sourceRoot.TrimEnd('/') + "/Shaders/GrassRenderer.compute";
            string generatedPath = generatedRoot.TrimEnd('/') + "/GrassRenderer.compute";
            if (plan.Data.Changes.Count(change => !change.Existed &&
                string.Equals(change.Path, generatedPath, StringComparison.Ordinal)) != 1)
                throw new InvalidOperationException("Grass ComputeShader is not the generated asset owned by this manifest.");
            var generated = AssetDatabase.LoadAssetAtPath<ComputeShader>(generatedPath);
            if (generated == null || !EditorUtility.IsPersistent(generated))
                throw new InvalidOperationException("Generated Grass ComputeShader is unavailable.");
            var seen = new HashSet<ScriptableObject>();
            var journals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var groups = new Dictionary<string, AssetGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var binding in bindings)
            {
                if (binding == null || binding.Settings == null || binding.Material == null || binding.Compute == null ||
                    !EditorUtility.IsPersistent(binding.Settings) || !EditorUtility.IsPersistent(binding.Material) ||
                    !EditorUtility.IsPersistent(binding.Compute))
                    throw new InvalidOperationException("Grass binding is incomplete or not persistent.");
                if (!seen.Add(binding.Settings)) continue;
                if (EditorUtility.IsDirty(binding.Settings))
                    throw new InvalidOperationException("Grass Settings contains unsaved edits.");
                string path = AssetDatabase.GetAssetPath(binding.Settings);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
                    throw new InvalidOperationException("Grass Settings is outside the writable project assets.");
                var serialized = new SerializedObject(binding.Settings);
                var property = serialized.FindProperty("GrassComputeShader");
                if (property == null || property.objectReferenceValue != binding.Compute)
                    throw new InvalidOperationException("Grass ComputeShader reference changed since discovery.");
                string currentPath = AssetDatabase.GetAssetPath(binding.Compute);
                bool alreadyGenerated = currentPath == generatedPath;
                if (alreadyGenerated)
                {
                    if (!plan.Data.Changes.Any(change => change.Existed && string.Equals(change.Path, path, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException("Generated Grass Compute reference has no restoration record.");
                }
                else if (currentPath != nativePath)
                    throw new InvalidOperationException("Grass Settings refers to an unrecognized ComputeShader.");
                if (!alreadyGenerated && plan.Data.Changes.Any(change => string.Equals(change.Path, path, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Grass Settings is already owned by the conversion manifest.");
                if (!groups.TryGetValue(path, out var group))
                {
                    group = new AssetGroup { Path = path, AlreadyGenerated = alreadyGenerated };
                    if (!alreadyGenerated)
                    {
                        RequireCleanAsset(path);
                        group.Journal = Path.GetFullPath(journalPathForAsset(path));
                        if (!journals.Add(group.Journal) || File.Exists(group.Journal) || Directory.Exists(group.Journal) ||
                            !Directory.Exists(Path.GetDirectoryName(group.Journal)))
                            throw new InvalidOperationException("Grass reference journal is already present or ambiguous.");
                        group.Original = File.ReadAllBytes(Path.Combine(projectRoot, path.Replace('/', Path.DirectorySeparatorChar)));
                    }
                    groups.Add(path, group);
                }
                else if (group.AlreadyGenerated != alreadyGenerated)
                    throw new InvalidOperationException("Grass Settings in one asset have inconsistent Compute references.");
                group.Settings.Add(binding.Settings);
            }

            // asset 全体を保存・復元するため、同型 Settings が対象から漏れていないことを確認する。
            foreach (var group in groups.Values) RequireCompleteSettings(group);
            int updated = 0;
            foreach (var item in groups.Values.Where(group => !group.AlreadyGenerated))
            {
                string assetFile = Path.Combine(projectRoot, item.Path.Replace('/', Path.DirectorySeparatorChar));
                if (!item.Original.SequenceEqual(File.ReadAllBytes(assetFile)))
                    throw new InvalidOperationException("Grass Settings file changed since preflight.");
                string transaction = plan.BeginSerializedAssetChange(projectRoot, item.Path, item.Journal);
                // asset 単位の保存に含まれる、Grass 以外の sub-asset の未保存変更も保護する。
                RequireCleanAsset(item.Path);
                RequireCompleteSettings(item);
                var changes = new List<(SerializedObject serialized, SerializedProperty property)>();
                foreach (var settings in item.Settings)
                {
                    var serialized = new SerializedObject(settings);
                    var property = serialized.FindProperty("GrassComputeShader");
                    // どの sub-asset も変更する前に、全参照と元ファイルを再確認する。
                    if (property == null || AssetDatabase.GetAssetPath(property.objectReferenceValue) != nativePath ||
                        EditorUtility.IsDirty(settings) || !item.Original.SequenceEqual(File.ReadAllBytes(assetFile)))
                        throw new InvalidOperationException("Grass Compute reference changed during preparation; journal retained.");
                    changes.Add((serialized, property));
                }
                foreach (var change in changes)
                {
                    change.property.objectReferenceValue = generated;
                    change.serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.SaveAssetIfDirty(item.Settings[0]);
                if (item.Original.SequenceEqual(File.ReadAllBytes(assetFile)))
                    throw new InvalidOperationException("Grass Compute reference was not persisted; journal retained.");
                plan.CompleteSerializedAssetChange(projectRoot, item.Path, item.Journal, transaction, persistManifest);
                updated += item.Settings.Count;
            }
            return updated;
        }

        private static void RequireCleanAsset(string path)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(path);
            if (assets == null || assets.Length == 0 || assets.Any(asset => asset == null ||
                !EditorUtility.IsPersistent(asset) || EditorUtility.IsDirty(asset)))
                throw new InvalidOperationException("Grass Settings asset contains unavailable or unsaved objects.");
        }

        private static void RequireCompleteSettings(AssetGroup group)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(group.Path);
            if (assets == null || assets.Any(asset => asset == null))
                throw new InvalidOperationException("Grass Settings asset inventory is unavailable.");
            var types = new HashSet<Type>(group.Settings.Select(settings => settings.GetType()));
            var found = assets.OfType<ScriptableObject>().Where(asset => types.Contains(asset.GetType())).ToArray();
            if (found.Length != group.Settings.Count || !new HashSet<ScriptableObject>(found).SetEquals(group.Settings))
                throw new InvalidOperationException("Grass Settings asset includes an unselected or missing Settings object.");
        }
    }
}
