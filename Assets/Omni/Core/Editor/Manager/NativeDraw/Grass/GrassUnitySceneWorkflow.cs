using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.NativeDraw.Generation;
using UnityEditor;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>明示的な Scene 生成と import 後の登録を、再読込み可能な manifest でつなぐ。</summary>
    internal static class GrassUnitySceneWorkflow
    {
        /// <summary>開発配置または解決済み UPM の本体から、同梱された Grass データを取得する。</summary>
        internal static string ResolveProductDataRoot()
        {
            string productRoot = OmniProductPaths.AbsoluteRoot;
            if (string.IsNullOrEmpty(productRoot) || !Path.IsPathRooted(productRoot))
                throw new InvalidOperationException("Omni product location is unavailable.");
            string dataRoot = Path.GetFullPath(Path.Combine(productRoot, "Editor", "Manager", "NativeDraw", "Grass", "Data~"));
            if (!File.Exists(Path.Combine(dataRoot, "environment-profiles.json")) ||
                !File.Exists(Path.Combine(dataRoot, "source-profiles.json")))
                throw new InvalidOperationException("Omni Grass adapter data is missing from the resolved product.");
            return dataRoot;
        }

        /// <summary>ロード済み Scene の対象を製品同梱の認定台帳で準備する。</summary>
        internal static void PreflightSceneFromProduct(string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath)
        {
            GrassUnityImportLifecycle.ValidateStart(manifestPath, logPath, checkpointPath);
            string dataRoot = ResolveProductDataRoot();
            var profiles = GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json"));
            var plan = PrepareCore(projectRoot, sourceRoot, outputRoot, dataRoot, profiles, false, out _);
            plan.ValidateApplicableState(projectRoot);
        }

        internal static void BeginSceneFromProduct(string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, bool deferRefresh = false)
        {
            string dataRoot = ResolveProductDataRoot();
            BeginCore(projectRoot, sourceRoot, outputRoot, dataRoot,
                GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json")),
                manifestPath, logPath, checkpointPath, false, deferRefresh);
        }

        internal static GrassProviderRegistration ResumeSceneFromProduct(string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, Func<string, string> journalPathForAsset)
        {
            string dataRoot = ResolveProductDataRoot();
            return Resume(projectRoot, sourceRoot, outputRoot, dataRoot,
                GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json")),
                manifestPath, logPath, checkpointPath, journalPathForAsset);
        }

        internal static void BeginProjectFromProduct(string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, bool deferRefresh = false)
        {
            string dataRoot = ResolveProductDataRoot();
            BeginCore(projectRoot, sourceRoot, outputRoot, dataRoot,
                GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json")),
                manifestPath, logPath, checkpointPath, true, deferRefresh);
        }

        internal static GrassProviderRegistration ResumeProjectFromProduct(string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, Func<string, string> journalPathForAsset) =>
            ResumeProjectFromCatalog(projectRoot, sourceRoot, outputRoot, ResolveProductDataRoot(), manifestPath, logPath, checkpointPath, journalPathForAsset);

        /// <summary>製品に同梱された台帳で環境を確認し、Project の復元と記録退避を行う。</summary>
        internal static void RestoreAndRetireProjectFromProduct(string projectRoot, string sourceRoot,
            string manifestPath, string checkpointPath, string manifestArchivePath, string checkpointArchivePath,
            Func<string, string> journalPathForAsset, Func<bool> externalReferencesClear)
        {
            string dataRoot = ResolveProductDataRoot();
            var profiles = GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json"));
            RestoreAndRetireProject(projectRoot, sourceRoot, dataRoot, profiles, manifestPath, checkpointPath,
                manifestArchivePath, checkpointArchivePath, journalPathForAsset, externalReferencesClear);
        }

        internal static void Begin(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath, string logPath, string checkpointPath) =>
            BeginCore(projectRoot, sourceRoot, outputRoot, dataRoot, qualifiedProfiles, manifestPath, logPath, checkpointPath, false);

        internal static void BeginProject(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath, string logPath, string checkpointPath) =>
            BeginCore(projectRoot, sourceRoot, outputRoot, dataRoot, qualifiedProfiles, manifestPath, logPath, checkpointPath, true);

        /// <summary>配布済み環境台帳から認定候補を読み、Project 全体の生成を開始する。</summary>
        internal static void BeginProjectFromCatalog(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            string manifestPath, string logPath, string checkpointPath) =>
            BeginProject(projectRoot, sourceRoot, outputRoot, dataRoot,
                GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json")), manifestPath, logPath, checkpointPath);

        /// <summary>要求を記録する前に、同じ Project 入力の生成前条件を副作用なく検査する。</summary>
        internal static void PreflightProjectFromProduct(string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath)
        {
            GrassUnityImportLifecycle.ValidateStart(manifestPath, logPath, checkpointPath);
            string dataRoot = ResolveProductDataRoot();
            var profiles = GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json"));
            var plan = PrepareCore(projectRoot, sourceRoot, outputRoot, dataRoot, profiles, true, out _);
            plan.ValidateApplicableState(projectRoot);
        }

        private static void BeginCore(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath, string logPath,
            string checkpointPath, bool projectAssets, bool deferRefresh = false)
        {
            var plan = PrepareCore(projectRoot, sourceRoot, outputRoot, dataRoot, qualifiedProfiles, projectAssets, out var environment);
            GrassUnityImportLifecycle.Begin(projectRoot, plan, manifestPath, logPath, checkpointPath, environment, deferRefresh);
        }

        private static GrassIndirectPlan PrepareCore(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, bool projectAssets, out GrassUnityEnvironment.Observation environment)
        {
            RequireSingleRoot(sourceRoot, projectAssets);
            var profiles = qualifiedProfiles?.ToArray() ?? throw new ArgumentNullException(nameof(qualifiedProfiles));
            var plan = GrassUnityConversionPreparation.Create(projectRoot, sourceRoot, outputRoot, dataRoot, profiles, out environment);
            var fingerprints = GrassSourceProfileCatalog.Load(Path.Combine(dataRoot, "source-profiles.json"), plan.Data.SourceProfile);
            var source = new GrassSceneSourceBinding(sourceRoot, plan.Data.SourceProfile, fingerprints, null);
            var bindings = projectAssets ? source.EnumerateProjectBindings() : source.CreateMaterialSource().EnumerateBindings();
            // asset 全体を保存するため、生成前に同じ asset の対象と未保存状態を確認する。
            var settingsByAsset = new Dictionary<string, HashSet<UnityEngine.ScriptableObject>>(StringComparer.OrdinalIgnoreCase);
            foreach (var binding in bindings)
            {
                string path = AssetDatabase.GetAssetPath(binding.Settings);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
                    throw new InvalidOperationException("Grass Settings path is unavailable or outside project assets.");
                if (EditorUtility.IsDirty(binding.Settings))
                    throw new InvalidOperationException("Grass Settings contains unsaved edits; save or discard them before generation.");
                if (!settingsByAsset.TryGetValue(path, out var group))
                    settingsByAsset.Add(path, group = new HashSet<UnityEngine.ScriptableObject>());
                group.Add(binding.Settings);
            }
            foreach (var pair in settingsByAsset)
                GrassSettingsAssetPreflight.Validate(pair.Key, pair.Value);
            if (bindings.Count == 0 || bindings.Any(binding =>
                AssetDatabase.GetAssetPath(binding.Compute) != sourceRoot + "/Shaders/GrassRenderer.compute" ||
                AssetDatabase.GetAssetPath(binding.Material.shader) != sourceRoot + "/Shaders/GrassBillboardIndirect.shader"))
                throw new InvalidOperationException("Grass Settings do not reference the verified native Shader and Compute assets.");
            return plan;
        }

        /// <summary>呼出し側は返された登録を切替と Scene 走査の間保持し、不要になったら解除する。</summary>
        internal static GrassProviderRegistration Resume(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath, string logPath, string checkpointPath,
            Func<string, string> journalPathForAsset) =>
            ResumeCore(projectRoot, sourceRoot, outputRoot, dataRoot, qualifiedProfiles, manifestPath, logPath, checkpointPath, journalPathForAsset, false);

        internal static GrassProviderRegistration ResumeProject(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath, string logPath, string checkpointPath,
            Func<string, string> journalPathForAsset) =>
            ResumeCore(projectRoot, sourceRoot, outputRoot, dataRoot, qualifiedProfiles, manifestPath, logPath, checkpointPath, journalPathForAsset, true);

        /// <summary>配布済み環境台帳で照合した生成物だけを Project 全体へ登録する。</summary>
        internal static GrassProviderRegistration ResumeProjectFromCatalog(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            string manifestPath, string logPath, string checkpointPath, Func<string, string> journalPathForAsset) =>
            ResumeProject(projectRoot, sourceRoot, outputRoot, dataRoot,
                GrassEnvironmentProfileCatalog.Load(Path.Combine(dataRoot, "environment-profiles.json")),
                manifestPath, logPath, checkpointPath, journalPathForAsset);

        private static GrassProviderRegistration ResumeCore(string projectRoot, string sourceRoot, string outputRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath, string logPath, string checkpointPath,
            Func<string, string> journalPathForAsset, bool projectAssets)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            RequireSingleRoot(sourceRoot, projectAssets);
            var profiles = qualifiedProfiles?.ToArray() ?? throw new ArgumentNullException(nameof(qualifiedProfiles));
            var environment = GrassUnityEnvironment.Resolve(profiles);
            var existing = GrassUnityManifestStore.Load(manifestPath);
            if (!string.Equals(environment.Profile.Id, existing.Data.SourceProfile, StringComparison.Ordinal))
                throw new InvalidOperationException("Grass environment no longer matches the applied source profile.");
            var plan = GrassUnityImportLifecycle.CaptureAfterImport(projectRoot, manifestPath, logPath, checkpointPath);
            var fingerprints = GrassSourceProfileCatalog.Load(Path.Combine(dataRoot, "source-profiles.json"), plan.Data.SourceProfile);
            var binding = new GrassSceneSourceBinding(sourceRoot, plan.Data.SourceProfile, fingerprints, plan.Data);
            var settings = projectAssets ? binding.EnumerateProjectBindings() : binding.CreateMaterialSource().EnumerateBindings();
            if (settings.Count == 0 || settings.Any(item => {
                string path = AssetDatabase.GetAssetPath(item.Material.shader);
                return path != sourceRoot + "/Shaders/GrassBillboardIndirect.shader" &&
                    path != outputRoot + "/GrassBillboardIndirect.shader";
            })) throw new InvalidOperationException("Grass Materials are missing or reference an unrecognized Shader.");
            string sourceShaderPath = sourceRoot + "/Shaders/GrassBillboardIndirect.shader";
            string targetShaderPath = outputRoot + "/GrassBillboardIndirect.shader";
            if (plan.Data.Changes.Count(change => !change.Existed &&
                string.Equals(change.Path, targetShaderPath, StringComparison.Ordinal)) != 1)
                throw new InvalidOperationException("Grass generated Shader is not owned by this manifest.");
            var sourceShader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(sourceShaderPath);
            var targetShader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(targetShaderPath);
            if (sourceShader == null || targetShader == null || !EditorUtility.IsPersistent(sourceShader) ||
                !EditorUtility.IsPersistent(targetShader))
                throw new InvalidOperationException("Grass source or generated Shader is unavailable.");
            var journalPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var selectedByAsset = new Dictionary<string, HashSet<UnityEngine.ScriptableObject>>(StringComparer.OrdinalIgnoreCase);
            var journals = new List<(string asset, string journal)>();
            foreach (var item in settings)
            {
                string assetPath = AssetDatabase.GetAssetPath(item.Settings);
                if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith("Assets/", StringComparison.Ordinal))
                    throw new InvalidOperationException("Grass Settings is outside project assets.");
                if (!selectedByAsset.TryGetValue(assetPath, out var selected))
                    selectedByAsset.Add(assetPath, selected = new HashSet<UnityEngine.ScriptableObject>());
                selected.Add(item.Settings);
                if (!assets.Add(assetPath)) continue;
                string journal = Path.GetFullPath(journalPathForAsset(assetPath));
                if (!journalPaths.Add(journal) || Directory.Exists(journal))
                    throw new InvalidOperationException("Grass reference journal is ambiguous.");
                journals.Add((assetPath, journal));
            }
            foreach (var pair in selectedByAsset)
                GrassSettingsAssetPreflight.Validate(pair.Key, pair.Value);
            // 全 Settings の journal 内容を検査するまで、どれも解消しない。
            foreach (var (assetPath, journal) in journals)
            {
                if (File.Exists(journal))
                    GrassUnityManifestStore.ValidateComputeJournal(projectRoot, assetPath, journal, plan, manifestPath);
            }
            // 解消直前にも再照合する。呼出し側は引き続き workspace と journal の排他を保持する。
            foreach (var (assetPath, journal) in journals)
            {
                if (File.Exists(journal))
                    GrassUnityManifestStore.RecoverComputeJournal(projectRoot, assetPath, journal, plan, manifestPath);
            }
            var registration = GrassProviderRegistration.PrepareInstalled(sourceRoot, profiles, plan.Data.SourceProfile, fingerprints, plan.Data, projectAssets);
            try
            {
                var journalByAsset = journals.ToDictionary(item => item.asset, item => item.journal, StringComparer.OrdinalIgnoreCase);
                GrassUnityManifestStore.PrepareCompute(projectRoot, sourceRoot, outputRoot, settings, plan, manifestPath,
                    assetPath => journalByAsset[assetPath]);
                return registration;
            }
            catch
            {
                registration.Dispose();
                throw;
            }
        }

        /// <summary>全 Project Settings と生成物への外部参照を検査してから、記録済み資産を復元する。</summary>
        /// <remarks>呼出し側は workspace と journal の排他を保持し、全資産の外部参照確認を提供する。</remarks>
        internal static void RestoreProject(string projectRoot, string sourceRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath,
            Func<string, string> journalPathForAsset, Func<bool> externalReferencesClear)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            if (externalReferencesClear == null) throw new ArgumentNullException(nameof(externalReferencesClear));
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Grass restoration requires an idle Editor outside Play mode.");
            RequireSingleRoot(sourceRoot, true);
            if (GrassProviderRegistration.HasActiveRoot(sourceRoot))
                throw new InvalidOperationException("Grass registration must be released before restoration.");
            var profiles = qualifiedProfiles?.ToArray() ?? throw new ArgumentNullException(nameof(qualifiedProfiles));
            var environment = GrassUnityEnvironment.Resolve(profiles);
            var plan = GrassUnityManifestStore.Load(manifestPath);
            if (!string.Equals(environment.Profile.Id, plan.Data.SourceProfile, StringComparison.Ordinal))
                throw new InvalidOperationException("Grass environment no longer matches the applied source profile.");
            plan.ValidateInstalledState(projectRoot);
            var fingerprints = GrassSourceProfileCatalog.Load(Path.Combine(dataRoot, "source-profiles.json"), plan.Data.SourceProfile);
            var settings = new GrassSceneSourceBinding(sourceRoot, plan.Data.SourceProfile, fingerprints, plan.Data).EnumerateProjectBindings();
            if (settings.Count == 0) throw new InvalidOperationException("No verified Grass Settings were found for restoration.");
            var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var journals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var selectedByAsset = new Dictionary<string, HashSet<UnityEngine.ScriptableObject>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in settings)
            {
                if (EditorUtility.IsDirty(item.Settings) || EditorUtility.IsDirty(item.Material) ||
                    AssetDatabase.GetAssetPath(item.Material.shader) != sourceRoot + "/Shaders/GrassBillboardIndirect.shader")
                    throw new InvalidOperationException("Grass Settings or Material has unsaved changes or has not been switched to its native Shader.");
                string asset = AssetDatabase.GetAssetPath(item.Settings);
                if (string.IsNullOrEmpty(asset) || !asset.StartsWith("Assets/", StringComparison.Ordinal))
                    throw new InvalidOperationException("Grass Settings path is unavailable or ambiguous.");
                if (!selectedByAsset.TryGetValue(asset, out var selected))
                    selectedByAsset.Add(asset, selected = new HashSet<UnityEngine.ScriptableObject>());
                selected.Add(item.Settings);
                string compute = AssetDatabase.GetAssetPath(item.Compute);
                if (compute != sourceRoot + "/Shaders/GrassRenderer.compute" &&
                    (!plan.Data.Changes.Any(change => change.Existed && string.Equals(change.Path, asset, StringComparison.Ordinal)) ||
                     !plan.Data.Changes.Any(change => !change.Existed && string.Equals(change.Path, compute, StringComparison.Ordinal) &&
                         change.Path.EndsWith("/GrassRenderer.compute", StringComparison.Ordinal))))
                    throw new InvalidOperationException("Grass Compute reference is not covered by the restoration manifest.");
                if (assets.Add(asset))
                {
                    string journal = Path.GetFullPath(journalPathForAsset(asset));
                    if (!journals.Add(journal) || File.Exists(journal) || Directory.Exists(journal))
                        throw new InvalidOperationException("Grass reference journal must be resolved before restoration.");
                }
            }
            foreach (var pair in selectedByAsset)
                GrassSettingsAssetPreflight.Validate(pair.Key, pair.Value);
            RequireNoSavedExternalReferences(plan);
            GrassLoadedReferenceCheck.RequireClear(plan);
            if (!externalReferencesClear())
                throw new InvalidOperationException("Grass generated assets still have external references or reference verification is unavailable.");
            AssetDatabase.StartAssetEditing();
            try { GrassUnityManifestStore.Restore(projectRoot, plan, manifestPath); }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.Refresh();
        }

        /// <summary>Project の復元と証跡の退避をつなぎ、中断後は復元済み状態から再開する。</summary>
        internal static void RestoreAndRetireProject(string projectRoot, string sourceRoot, string dataRoot,
            IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles, string manifestPath, string checkpointPath,
            string manifestArchivePath, string checkpointArchivePath, Func<string, string> journalPathForAsset,
            Func<bool> externalReferencesClear)
        {
            string manifest = Path.GetFullPath(manifestPath), checkpoint = Path.GetFullPath(checkpointPath);
            string manifestArchive = Path.GetFullPath(manifestArchivePath), checkpointArchive = Path.GetFullPath(checkpointArchivePath);
            string intent = checkpointArchive + ".retire-intent";
            var paths = new[] { manifest, checkpoint, manifestArchive, checkpointArchive, intent };
            if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length || paths.Any(Directory.Exists) ||
                !string.Equals(Path.GetDirectoryName(manifest), Path.GetDirectoryName(manifestArchive), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetDirectoryName(checkpoint), Path.GetDirectoryName(checkpointArchive), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass retirement paths are unsafe or ambiguous.");
            if (File.Exists(manifest))
            {
                var plan = GrassUnityManifestStore.Load(manifest);
                if (plan.Data.Applied)
                {
                    if (!File.Exists(checkpoint) || File.Exists(manifestArchive) || File.Exists(checkpointArchive) || File.Exists(intent))
                        throw new InvalidOperationException("Grass retirement destination is occupied or checkpoint is missing.");
                    GrassUnityCompilationCheckpoint.RequireAppliedMatch(manifest, plan, checkpoint);
                    RestoreProject(projectRoot, sourceRoot, dataRoot, qualifiedProfiles, manifest, journalPathForAsset, externalReferencesClear);
                }
            }
            // 既に復元済みなら asset を再変更せず、intent と実ファイルを再照合して退避を続ける。
            GrassUnityManifestStore.RetireRestoredPair(projectRoot, manifest, checkpoint, manifestArchive, checkpointArchive);
        }

        /// <summary>開始失敗後に復元済みの記録を退避し、次の生成を可能にする。</summary>
        internal static void ArchiveFailedStartProject(string projectRoot, string sourceRoot, string manifestPath,
            string checkpointPath, string manifestArchivePath, string checkpointArchivePath)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Grass recovery requires an idle Editor outside Play mode.");
            RequireSingleRoot(sourceRoot, true);
            if (GrassProviderRegistration.HasActiveRoot(sourceRoot))
                throw new InvalidOperationException("Grass registration must be released before recovery.");
            GrassUnityManifestStore.ArchiveRestoredWithoutCheckpoint(projectRoot, manifestPath, checkpointPath,
                manifestArchivePath, checkpointArchivePath);
        }

        // Compute の外部参照は通常のマテリアル切替では解消されないため、先に拒否できる。
        internal static void RequireNoSavedExternalComputeReferences(GrassIndirectPlan plan) =>
            RequireNoSavedExternalReferences(plan, computeOnly: true);

        // Unity の保存済み直接依存は確認できる。未保存・動的参照は呼出し側の追加検査を要する。
        private static void RequireNoSavedExternalReferences(GrassIndirectPlan plan, bool computeOnly = false)
        {
            var owned = new HashSet<string>(plan.Data.Changes.Select(change => change.Path), StringComparer.OrdinalIgnoreCase);
            var generated = new HashSet<string>(plan.Data.Changes.Where(change => !change.Existed &&
                !change.Path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) &&
                (!computeOnly || change.Path.EndsWith(".compute", StringComparison.OrdinalIgnoreCase)))
                .Select(change => change.Path), StringComparer.OrdinalIgnoreCase);
            string[] paths = AssetDatabase.GetAllAssetPaths();
            if (paths == null) throw new InvalidOperationException("Unity asset inventory is unavailable.");
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path) || owned.Contains(path) || AssetDatabase.IsValidFolder(path) ||
                    !(path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal)))
                    continue;
                string[] dependencies = AssetDatabase.GetDependencies(path, false);
                if (dependencies == null) throw new InvalidOperationException("Unity asset dependencies are unavailable: " + path);
                foreach (string dependency in dependencies)
                    if (generated.Contains(dependency))
                        throw new InvalidOperationException("Grass generated asset has an external saved reference: " + path + " -> " + dependency);
            }
        }

        private static void RequireSingleRoot(string expected, bool projectAssets)
        {
            var roots = projectAssets ? GrassSceneProviderBatch.DiscoverProjectRoots() : GrassSceneProviderBatch.DiscoverRoots();
            // 現行の生成型名は共通なので、複数 root を同時に適用すると型が衝突する。
            if (roots.Count != 1 || !string.Equals(roots[0], expected, StringComparison.Ordinal))
                throw new InvalidOperationException("Grass operation requires exactly one matching source root in the selected scope.");
        }
    }
}
