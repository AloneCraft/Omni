using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 元のShader／Materialが消えた<c>Assets/Radial</c>の生成物を、アセット変更後の
    /// Editorのアイドル時に調べ、参照がないものをOSのごみ箱へ移します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>許可リスト方式。</b>旧コピーMaterial（Project／Packages／User の <c>*_Materials</c>）、
    /// User生成Shader、BRG sidecar／BRG Shader、管理Material（ManagedBuiltIn／Diagnostic）だけを
    /// 対象にします。Bake、Resources、Mappings、PlanetSurfaceBuild などには触れません。
    /// </para>
    /// <para>
    /// <b>削除は元の消失を証明できたときだけ。</b>判定できないもの（コンテナはあるが名前が一致
    /// しない、Package自体が見つからない等）は残して報告します。
    /// </para>
    /// <para>
    /// <b>参照中は残す。</b>候補以外のアセット、ロード済みScene（未保存状態を含む）、Prefab Stage
    /// から参照される候補は削除せず、参照元と一緒に報告します。参照中の孤児は
    /// <see cref="RadialOrphanSourceRestorer"/> で元を作り直せる場合があります。
    /// 候補どうしの参照は数えないため、孤児Materialだけが使う孤児Shaderはまとめて削除されます。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    public static class RadialOrphanGeneratedAssetSweeper
    {
        private const string Root = OmniGeneratedAssetPaths.GeneratedRoot + "/";
        private const string ProjectPrefix = Root + "Project/";
        private const string PackagesPrefix = Root + "Packages/";
        private const string UserPrefix = Root + "User/";
        private const string BrgMaterialsPrefix = Root + "BRG/Materials/";
        private const string BrgShadersPrefix = Root + "BRG/Shaders/";
        private const string ManagedBuiltInPrefix =
            OmniGeneratedAssetPaths.ManagedBuiltInMaterialRoot + "/";
        private const string ManagedDiagnosticPrefix =
            OmniGeneratedAssetPaths.ManagedDiagnosticMaterialRoot + "/";
        // RadialSceneBrgEditorIntegration.ManifestPath と同じ場所です（private のため複製）。
        private const string BrgManifestPath = Root + "BRG/Editor/RadialBrgMaterialManifest.asset";
        private const string BrgSuffix = "_BRG";
        private const string EmbeddedSuffix = "_Materials";
        private const string PendingChangesKey = "Omni.RadialOrphanSweep.PendingChanges";
        private const string PendingSourcesKey = "Omni.RadialOrphanSweep.PendingSources";
        private const double IdleDelaySeconds = 1;

        [Flags]
        private enum Change
        {
            None = 0,
            Source = 1,
            Mapping = 2,
        }

        [Serializable]
        private sealed class AssetChange
        {
            public string Path;
            public string Guid;
        }

        [Serializable]
        private sealed class AssetChanges
        {
            public List<AssetChange> Sources = new List<AssetChange>();
        }

        public enum Kind
        {
            LegacyMaterialCopy,
            UserShader,
            BrgSidecar,
            BrgShader,
            ManagedMaterial,
        }

        public enum Decision
        {
            /// <summary>元が消えており、どこからも参照されていない。ごみ箱へ移す。</summary>
            Delete,
            /// <summary>元は消えているが参照されているため残す。</summary>
            KeptReferenced,
            /// <summary>元の有無を確定できないため残す。</summary>
            Unverifiable,
        }

        public sealed class Item
        {
            public string Path;
            public Kind Kind;
            public Decision Decision;
            public string Reason;
            public readonly List<string> Referrers = new List<string>();
            internal string Guid;
            internal Hash128 ApprovedDependencyHash;
        }

        public sealed class Plan
        {
            public readonly List<Item> Items = new List<Item>();

            /// <summary>生成物も元も消えたGUID manifestのエントリです。</summary>
            public readonly List<string> ManifestEntriesToRemove = new List<string>();

            /// <summary>元Materialが消えた台帳の記録数（ファイルを伴わないもの）です。</summary>
            public int StoreRecordsToRemove;
            internal List<object> OrphanStoreRecords;

            /// <summary>実行しない理由。null なら実行できます。</summary>
            public string SkipReason;

            public int Count(Decision decision)
            {
                int count = 0;
                foreach (Item item in Items)
                    if (item.Decision == decision) count++;
                return count;
            }
        }

        public sealed class Result
        {
            public readonly List<string> Trashed = new List<string>();
            public readonly List<string> Failed = new List<string>();
            public int KeptReferenced;
            public int Unverifiable;
            public int RecordsRemoved;
            public string SkipReason;

            public bool HasWork =>
                Trashed.Count > 0 || Failed.Count > 0 || KeptReferenced > 0 || RecordsRemoved > 0;
        }

        private enum SourceState
        {
            Missing,
            Present,
            Unverifiable,
        }

        private sealed class Probe
        {
            public SourceState State;
            public string SourcePath;
            public string Reason;
        }

        private static OmniMaterialShaderMappingStore s_StoreOverrideForTests;
        private static bool s_HasStoreOverrideForTests;
        private static string[] s_PathFiltersForTests;
        private static Func<string[], List<string>, bool> s_TrashOverrideForTests;
        private static Change s_PendingChanges;
        private static readonly Dictionary<string, AssetChange> s_PendingSources =
            new Dictionary<string, AssetChange>(StringComparer.OrdinalIgnoreCase);
        private static double s_NextAttempt;
        private static bool s_Reloading;
        private static bool s_Running;
        private static bool s_TestRunActive;

        static RadialOrphanGeneratedAssetSweeper()
        {
            s_PendingChanges = (Change)SessionState.GetInt(PendingChangesKey, 0);
            string sources = SessionState.GetString(PendingSourcesKey, string.Empty);
            if (sources.Length > 0)
            {
                foreach (AssetChange source in JsonUtility.FromJson<AssetChanges>(sources).Sources)
                    s_PendingSources[source.Path + "|" + source.Guid] = source;
            }
            if (s_PendingChanges != Change.None && !Application.isBatchMode)
                ScheduleUpdate();
            AssemblyReloadEvents.beforeAssemblyReload += () => s_Reloading = true;
            OmniMaterialShaderMappingStore.ManagedReplacementRemoved += QueueManagedReplacementRemoval;
        }

        /// <summary>直近の実行結果です。Manager上部の表示に使います。</summary>
        public static Result LastResult { get; private set; }

        internal static event Action Finished;
        internal static int ProjectScanCount { get; private set; }

        /// <summary>テスト用アセットの変更を本番の保守要求へ混ぜないために使います。</summary>
        internal static void SetTestRunActive(bool active) => s_TestRunActive = active;

        internal static void SetStoreForTests(OmniMaterialShaderMappingStore store, bool active)
        {
            s_StoreOverrideForTests = store;
            s_HasStoreOverrideForTests = active;
        }

        /// <summary>テストが作った生成物だけを対象にするための接頭辞です。null で解除します。</summary>
        internal static void SetPathFiltersForTests(params string[] prefixes)
        {
            s_PathFiltersForTests = prefixes != null && prefixes.Length > 0 ? prefixes : null;
        }

        /// <summary>テストでOSのごみ箱を汚さないための削除処理の差し替えです。</summary>
        internal static void SetTrashOverrideForTests(Func<string[], List<string>, bool> trash)
        {
            s_TrashOverrideForTests = trash;
        }

        /// <summary>インポート処理中は保守要求だけを記録します。</summary>
        internal static void QueueAssetChanges(string[] imported, string[] deleted, string[] movedTo, string[] movedFrom)
        {
            if (s_Running || IsAutomaticSuppressed)
                return;

            int previousCount = s_PendingSources.Count;
            foreach (string path in deleted)
                RememberSource(path, path);
            for (int i = 0; i < movedFrom.Length; i++)
                RememberSource(movedFrom[i], movedTo[i]);

            Change changes = Change.None;
            if (s_PendingSources.Count != previousCount)
            {
                var pending = new AssetChanges { Sources = new List<AssetChange>(s_PendingSources.Values) };
                SessionState.SetString(PendingSourcesKey, JsonUtility.ToJson(pending));
                changes |= Change.Source;
            }
            if ((!OmniSwitchActivity.IsActive && Array.Exists(imported, IsMappingPath)) ||
                Array.Exists(deleted, IsMappingPath) || Array.Exists(movedFrom, IsMappingPath))
            {
                changes |= Change.Mapping;
            }
            QueueChanges(changes);
        }

        private static void RememberSource(string oldPath, string guidPath)
        {
            if (IsMappingPath(oldPath) || (!StartsWith(oldPath, "Assets/") && !StartsWith(oldPath, "Packages/")))
                return;

            if (StartsWith(oldPath, Root) && (!TryClassify(oldPath, out Kind kind) ||
                kind == Kind.BrgSidecar || kind == Kind.BrgShader))
                return;

            string guid = AssetDatabase.AssetPathToGUID(guidPath, AssetPathToGUIDOptions.IncludeRecentlyDeletedAssets);
            s_PendingSources[oldPath + "|" + guid] = new AssetChange { Path = oldPath, Guid = guid };
        }

        /// <summary>Inspector等で保存した対応表を次の保守処理へ取り込みます。</summary>
        internal static void QueueSavedMappings(string[] paths)
        {
            // 通常の切替は復元状態を保存します。管理Materialの対応を外すときは専用の通知が来ます。
            if (!OmniSwitchActivity.IsActive && Array.Exists(paths, IsMappingPath))
                QueueChanges(Change.Mapping);
        }

        private static bool IsMappingPath(string path) =>
            string.Equals(path, OmniGeneratedAssetPaths.MaterialMappingPath, StringComparison.OrdinalIgnoreCase);

        private static void QueueManagedReplacementRemoval(OmniMaterialShaderMappingStore store)
        {
            if (EditorUtility.IsPersistent(store) && IsMappingPath(AssetDatabase.GetAssetPath(store)))
                QueueChanges(Change.Mapping);
        }

        private static bool IsAutomaticSuppressed => Application.isBatchMode || s_TestRunActive ||
            s_HasStoreOverrideForTests || s_PathFiltersForTests != null || s_TrashOverrideForTests != null ||
            RadialSwitchSceneScope.IsLimited || BuildPipeline.isBuildingPlayer;

        private static void QueueChanges(Change changes)
        {
            if (changes == Change.None || s_Running || IsAutomaticSuppressed)
                return;

            s_PendingChanges |= changes;
            SessionState.SetInt(PendingChangesKey, (int)s_PendingChanges);
            ScheduleUpdate();
        }

        private static void ScheduleUpdate()
        {
            s_NextAttempt = EditorApplication.timeSinceStartup + IdleDelaySeconds;
            EditorApplication.update -= RunWhenIdle;
            EditorApplication.update += RunWhenIdle;
        }

        private static void RunWhenIdle()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < s_NextAttempt)
                return;

            if (IsAutomaticSuppressed || GetBusyReason() != null)
            {
                s_NextAttempt = now + IdleDelaySeconds;
                return;
            }

            OmniMaterialShaderMappingStore store = GetStore();
            if (GetMetadataSkipReason(store) != null)
            {
                s_NextAttempt = now + IdleDelaySeconds;
                return;
            }

            Change changes = s_PendingChanges;
            var sources = new List<AssetChange>(s_PendingSources.Values);
            EditorApplication.update -= RunWhenIdle;
            s_PendingChanges = Change.None;
            s_PendingSources.Clear();
            SessionState.EraseInt(PendingChangesKey);
            SessionState.EraseString(PendingSourcesKey);
            RunSweep(store, () => CollectChangedSources(store, sources, (changes & Change.Mapping) != 0),
                changes.ToString(), sources.Count);
        }

        /// <summary>
        /// 既存のEditor拡張から明示的に全件保守を実行する互換入口です。
        /// </summary>
        public static Result RunAfterRadialSwitch()
        {
            OmniMaterialShaderMappingStore store = GetStore();
            return RunSweep(store, () => CollectPlan(store, null, true), "Explicit", 0);
        }

        private static Result RunSweep(
            OmniMaterialShaderMappingStore store, Func<Plan> collect, string changes, int sourceChangeCount)
        {
            string skip = GetBusyReason() ?? GetMetadataSkipReason(store);
            if (skip != null)
                return new Result { SkipReason = skip };

            s_Running = true;
            int scansBefore = ProjectScanCount;
            Stopwatch elapsed = Stopwatch.StartNew();
            int checkedItems = 0;
            try
            {
                Plan plan = collect();
                checkedItems = plan.Items.Count;
                Result result = ApplyPlan(plan, store);
                LastResult = result;
                Report(plan, result);
            }
            catch (Exception exception)
            {
                Debug.LogError(OmniL10n.Tr(
                    "[RadialOrphanSweep] Cleanup of orphaned generated assets failed: {0}", exception.Message));
                LastResult = new Result { SkipReason = exception.Message };
            }
            finally
            {
                s_Running = false;
                Debug.Log($"[RadialOrphanSweep] utc={DateTime.UtcNow:O} changes={changes} " +
                    $"durationMs={elapsed.ElapsedMilliseconds} sourceChanges={sourceChangeCount} candidates={checkedItems} " +
                    $"projectScans={ProjectScanCount - scansBefore} trashed={LastResult.Trashed.Count} " +
                    $"kept={LastResult.KeptReferenced} unverifiable={LastResult.Unverifiable} failed={LastResult.Failed.Count}");
                Finished?.Invoke();
            }
            return LastResult;
        }

        /// <summary>プロジェクト全体の判定結果を返します。アセットは変更しません。</summary>
        public static Plan CollectPlan()
        {
            Plan plan = CollectPlan(GetStore(), null, true);
            // 呼び出し元が後からExecuteする計画にだけ、承認時の資産内容を記録します。
            foreach (Item item in plan.Items)
            {
                if (item.Decision == Decision.Delete)
                    item.ApprovedDependencyHash = AssetDatabase.GetAssetDependencyHash(item.Path);
            }
            return plan;
        }

        internal static Plan CollectSourceChangePlanForTests(string path, string guid) =>
            CollectChangedSources(GetStore(), new[] { new AssetChange { Path = path, Guid = guid } }, false);

        /// <summary>変更前のパス、GUIDと管理Materialの対応から候補を絞ります。</summary>
        private static Plan CollectChangedSources(
            OmniMaterialShaderMappingStore store, IReadOnlyList<AssetChange> sources, bool mappingChanged)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sourceGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sourcePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AssetChange change in sources)
            {
                sourcePaths.Add(change.Path);
                AddBrgOutputs(change.Guid);
                if (!string.IsNullOrEmpty(change.Guid))
                    sourceGuids.Add(change.Guid);

                if (StartsWith(change.Path, Root)) continue;
                bool package = StartsWith(change.Path, "Packages/");
                string relative = change.Path.Substring(package ? "Packages/".Length : "Assets/".Length);
                AddMirroredOutputs((package ? PackagesPrefix : ProjectPrefix) + relative);
                AddMirroredOutputs(UserPrefix + relative);
            }

            if (sourceGuids.Count > 0)
            {
                foreach (string generated in OmniGuidManifest.EnumeratePaths())
                {
                    if (OmniGuidManifest.TryGetSourceGuid(generated, out string guid) && sourceGuids.Contains(guid))
                        paths.Add(generated);
                }
            }

            if (mappingChanged)
            {
                paths.UnionWith(EnumerateManagedPaths());
            }
            else if (store != null)
            {
                foreach ((Material managed, Material _, string identity) in EnumerateReplacements(store))
                {
                    if (managed != null && MatchesSourcePath(IdentityPath(identity)))
                        paths.Add(PathOf(managed));
                }
            }

            // 派生BRGの元が生成物のときも、元と派生先を同じ計画で判定します。
            foreach (string path in new List<string>(paths))
                AddBrgOutputs(ExistingGuid(path));

            return CollectPlan(store, paths, true, paths, mappingChanged ? null : IsAffectedRecord);

            void AddBrgOutputs(string guid)
            {
                if (string.IsNullOrEmpty(guid)) return;
                paths.Add(BrgMaterialsPrefix + guid + BrgSuffix + ".mat");
                paths.Add(BrgShadersPrefix + guid + BrgSuffix + ".shader");
            }

            void AddMirroredOutputs(string path)
            {
                if (TryClassify(path, out _)) paths.Add(path);
                AddFolder(path);
                AddFolder(Path.ChangeExtension(path, null) + EmbeddedSuffix);
            }

            void AddFolder(string path)
            {
                if (!AssetDatabase.IsValidFolder(path)) return;
                foreach (string guid in AssetDatabase.FindAssets(string.Empty, new[] { path }))
                    paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            }

            bool MatchesSourcePath(string path)
            {
                while (!string.IsNullOrEmpty(path))
                {
                    if (sourcePaths.Contains(path)) return true;
                    int separator = path.LastIndexOf('/');
                    if (separator < 0) return false;
                    path = path.Substring(0, separator);
                }
                return false;
            }

            bool IsAffectedRecord(object record)
            {
                switch (record)
                {
                    case OmniMaterialShaderMappingStore.Entry entry:
                        return sourceGuids.Contains(entry.MaterialGuid);
                    case OmniMaterialShaderMappingStore.BuiltInReplacement builtIn:
                        return MatchesSourcePath(IdentityPath(builtIn.SourceIdentity));
                    case OmniMaterialShaderMappingStore.DiagnosticReplacement diagnostic:
                        return MatchesSourcePath(IdentityPath(diagnostic.SourceIdentity));
                    default:
                        return false;
                }
            }
        }

        private static Plan CollectPlan(
            OmniMaterialShaderMappingStore store, IEnumerable<string> paths, bool includeManifest,
            HashSet<string> manifestFilter = null, Predicate<object> storeFilter = null)
        {
            var plan = new Plan { SkipReason = GetBusyReason() ?? GetMetadataSkipReason(store) };

            var items = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
            var probes = new Dictionary<string, Probe>(StringComparer.OrdinalIgnoreCase);
            string[] allPaths = paths == null ? GetProjectPaths() : null;
            foreach (string path in paths ?? allPaths)
            {
                if (!TryClassify(path, out Kind kind) || !PassesTestFilter(path))
                    continue;

                string guid = ExistingGuid(path);
                if (string.IsNullOrEmpty(guid)) continue;

                Probe probe = ProbeSource(path, kind, store);
                if (probe.State == SourceState.Present &&
                    !RadialSourceResolver.IsGeneratedPath(probe.SourcePath))
                {
                    continue;
                }

                probes[path] = probe;
                items[path] = new Item
                {
                    Path = path,
                    Kind = kind,
                    Decision = probe.State == SourceState.Unverifiable
                        ? Decision.Unverifiable
                        : Decision.Delete,
                    Reason = probe.Reason,
                    Guid = guid,
                };
            }

            ResolveCandidates(items, probes, allPaths);

            var sorted = new List<Item>(items.Values);
            sorted.Sort(static (a, b) => string.CompareOrdinal(a.Path, b.Path));
            plan.Items.AddRange(sorted);

            if (includeManifest)
                CollectManifestEntriesToRemove(plan, manifestFilter);
            plan.OrphanStoreRecords = CollectOrphanStoreRecords(store);
            if (storeFilter != null)
                plan.OrphanStoreRecords.RemoveAll(record => !storeFilter(record));
            plan.StoreRecordsToRemove = plan.OrphanStoreRecords.Count;
            return plan;
        }

        private static string[] GetProjectPaths()
        {
            ProjectScanCount++;
            return AssetDatabase.GetAllAssetPaths();
        }

        private static IEnumerable<string> EnumerateManagedPaths()
        {
            foreach (string folder in new[]
                     {
                         OmniGeneratedAssetPaths.ManagedBuiltInMaterialRoot,
                         OmniGeneratedAssetPaths.ManagedDiagnosticMaterialRoot,
                     })
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
                    yield return AssetDatabase.GUIDToAssetPath(guid);
            }
        }

        /// <summary>
        /// <see cref="Decision.Delete"/> の生成物をごみ箱へ移し、削除に成功した分だけ
        /// GUID manifest、台帳、BRG manifest から記録を取り除きます。
        /// </summary>
        public static Result Execute(Plan plan)
        {
            OmniMaterialShaderMappingStore store = GetStore();
            string skip = plan.SkipReason ?? GetBusyReason() ?? GetMetadataSkipReason(store);
            if (skip != null)
                return new Result { SkipReason = skip };

            var approved = new List<string>();
            foreach (Item item in plan.Items)
            {
                if (item.Decision == Decision.Delete && !string.IsNullOrEmpty(item.Guid) &&
                    item.ApprovedDependencyHash.isValid &&
                    string.Equals(item.Guid, ExistingGuid(item.Path), StringComparison.OrdinalIgnoreCase) &&
                    item.ApprovedDependencyHash == AssetDatabase.GetAssetDependencyHash(item.Path))
                    approved.Add(item.Path);
            }
            // 元が復元された候補とその依存先を含め、現在のアセットと未保存状態から判定し直します。
            Plan current = CollectPlan(store, approved, plan.ManifestEntriesToRemove.Count > 0);
            var approvedManifest = new HashSet<string>(plan.ManifestEntriesToRemove, StringComparer.OrdinalIgnoreCase);
            current.ManifestEntriesToRemove.RemoveAll(path => !approvedManifest.Contains(path));
            foreach (Item item in plan.Items)
            {
                if (item.Decision != Decision.Delete)
                    current.Items.Add(item);
            }
            return ApplyPlan(current, store);
        }

        private static Result ApplyPlan(Plan plan, OmniMaterialShaderMappingStore store)
        {
            var result = new Result
            {
                KeptReferenced = plan.Count(Decision.KeptReferenced),
                Unverifiable = plan.Count(Decision.Unverifiable),
            };
            string skip = plan.SkipReason ?? GetBusyReason() ?? GetMetadataSkipReason(store);
            if (skip != null)
            {
                result.SkipReason = skip;
                return result;
            }

            var deletePaths = new List<string>();
            foreach (Item item in plan.Items)
            {
                if (item.Decision == Decision.Delete)
                    deletePaths.Add(item.Path);
            }

            // 削除するとManagedMaterialの参照がnullになり台帳の記録を特定できなくなるため、先に控えます。
            var managedPathByRecord = new Dictionary<object, string>();
            if (store != null)
            {
                foreach (OmniMaterialShaderMappingStore.BuiltInReplacement record in store.BuiltInReplacements)
                    managedPathByRecord[record] = PathOf(record.ManagedMaterial);
                foreach (OmniMaterialShaderMappingStore.DiagnosticReplacement record in store.DiagnosticReplacements)
                    managedPathByRecord[record] = PathOf(record.ManagedMaterial);
            }

            RadialBrgMaterialManifest brgManifest = GetBrgManifest();
            var sidecarPathByEntry = new Dictionary<RadialBrgMaterialManifestEntry, string>();
            if (brgManifest != null)
            {
                foreach (RadialBrgMaterialManifestEntry entry in brgManifest.Entries)
                    if (entry != null)
                        sidecarPathByEntry[entry] = PathOf(entry.SidecarMaterial);
            }

            if (deletePaths.Count > 0)
            {
                var failed = new List<string>();
                if (s_TrashOverrideForTests != null)
                    s_TrashOverrideForTests(deletePaths.ToArray(), failed);
                else
                    AssetDatabase.MoveAssetsToTrash(deletePaths.ToArray(), failed);

                var failedSet = new HashSet<string>(failed, StringComparer.OrdinalIgnoreCase);
                foreach (string path in deletePaths)
                {
                    if (failedSet.Contains(path) || AssetExists(path))
                        result.Failed.Add(path);
                    else
                        result.Trashed.Add(path);
                }
            }

            var trashed = new HashSet<string>(result.Trashed, StringComparer.OrdinalIgnoreCase);
            foreach (string path in trashed)
            {
                if (OmniGuidManifest.RemoveEntry(path)) result.RecordsRemoved++;
            }

            foreach (string path in plan.ManifestEntriesToRemove)
            {
                if (!AssetExists(path) && OmniGuidManifest.RemoveEntry(path)) result.RecordsRemoved++;
            }

            if (store != null)
            {
                List<object> records = plan.OrphanStoreRecords;
                foreach (KeyValuePair<object, string> pair in managedPathByRecord)
                {
                    if (!string.IsNullOrEmpty(pair.Value) && trashed.Contains(pair.Value) &&
                        !records.Contains(pair.Key))
                        records.Add(pair.Key);
                }

                foreach (object record in records)
                {
                    switch (record)
                    {
                        case OmniMaterialShaderMappingStore.Entry entry:
                            store.Remove(entry);
                            break;
                        case OmniMaterialShaderMappingStore.BuiltInReplacement builtIn:
                            store.Remove(builtIn);
                            break;
                        case OmniMaterialShaderMappingStore.DiagnosticReplacement diagnostic:
                            store.Remove(diagnostic);
                            break;
                    }
                }

                if (records.Count > 0)
                {
                    result.RecordsRemoved += records.Count;
                    EditorUtility.SetDirty(store);
                    if (EditorUtility.IsPersistent(store)) AssetDatabase.SaveAssetIfDirty(store);
                }
            }

            if (brgManifest != null && trashed.Count > 0)
            {
                var kept = new List<RadialBrgMaterialManifestEntry>();
                int removed = 0;
                foreach (RadialBrgMaterialManifestEntry entry in brgManifest.Entries)
                {
                    if (entry != null && sidecarPathByEntry.TryGetValue(entry, out string sidecarPath) &&
                        !string.IsNullOrEmpty(sidecarPath) && trashed.Contains(sidecarPath))
                    {
                        removed++;
                        continue;
                    }

                    kept.Add(entry);
                }

                if (removed > 0)
                {
                    brgManifest.ReplaceEntries(kept);
                    EditorUtility.SetDirty(brgManifest);
                    AssetDatabase.SaveAssetIfDirty(brgManifest);
                    result.RecordsRemoved += removed;
                }
            }

            OmniGuidManifest.SaveIfDirty(OmniGuidManifest.SaveIntent.BestEffortMetadata);
            return result;
        }

        private static string GetBusyReason()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return OmniL10n.Tr("Play Mode is active.");
            if (s_Reloading || EditorApplication.isCompiling || EditorApplication.isUpdating)
                return OmniL10n.Tr("Scripts are compiling or assets are being imported.");
            if (BuildPipeline.isBuildingPlayer)
                return OmniL10n.Tr("A Player build is in progress.");
            if (OmniSwitchActivity.IsActive)
                return OmniL10n.Tr("A material switch transaction is still in progress.");
            return null;
        }

        private static string GetMetadataSkipReason(OmniMaterialShaderMappingStore store)
        {
            if (store != null && store.TransactionInProgress)
                return OmniL10n.Tr("A material switch transaction is still in progress.");

            RadialBrgMaterialManifest brgManifest = GetBrgManifest();
            if ((store != null && EditorUtility.IsPersistent(store) && EditorUtility.IsDirty(store)) ||
                (brgManifest != null && EditorUtility.IsDirty(brgManifest)))
                return OmniL10n.Tr("The material mapping or BRG manifest has unsaved changes.");

            return null;
        }

        private static RadialBrgMaterialManifest GetBrgManifest() => s_HasStoreOverrideForTests
            ? null
            : AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(BrgManifestPath);

        private static OmniMaterialShaderMappingStore GetStore()
        {
            if (s_HasStoreOverrideForTests) return s_StoreOverrideForTests;
            return AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(
                OmniGeneratedAssetPaths.MaterialMappingPath);
        }

        private static bool PassesTestFilter(string path)
        {
            if (s_PathFiltersForTests == null) return true;
            foreach (string prefix in s_PathFiltersForTests)
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>許可リストの分類に当てはまるパスだけを true にします。</summary>
        internal static bool TryClassify(string path, out Kind kind)
        {
            kind = default;
            if (string.IsNullOrEmpty(path) || !path.StartsWith(Root, StringComparison.OrdinalIgnoreCase))
                return false;

            string extension = Path.GetExtension(path);
            bool isMaterial = extension.Equals(".mat", StringComparison.OrdinalIgnoreCase);
            if (isMaterial && (StartsWith(path, ProjectPrefix) || StartsWith(path, PackagesPrefix)))
            {
                kind = Kind.LegacyMaterialCopy;
                return true;
            }

            // Packages 由来の Shader／Shader Graph は Packages/ に置く（GetOmniOutputPath）。元は Packages/ だけ。
            if (StartsWith(path, PackagesPrefix) &&
                (extension.Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                 extension.Equals(".shadergraph", StringComparison.OrdinalIgnoreCase)))
            {
                kind = Kind.UserShader;
                return true;
            }

            if (StartsWith(path, UserPrefix))
            {
                if (isMaterial && ParentFolderName(path).EndsWith(EmbeddedSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    kind = Kind.LegacyMaterialCopy;
                    return true;
                }

                if (extension.Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    kind = Kind.UserShader;
                    return true;
                }

                return false;
            }

            if (isMaterial && IsDirectChild(path, BrgMaterialsPrefix) && TryGetBrgGuid(path, out _))
            {
                kind = Kind.BrgSidecar;
                return true;
            }

            if (extension.Equals(".shader", StringComparison.OrdinalIgnoreCase) &&
                IsDirectChild(path, BrgShadersPrefix) && TryGetBrgGuid(path, out _))
            {
                kind = Kind.BrgShader;
                return true;
            }

            if (isMaterial && (IsDirectChild(path, ManagedBuiltInPrefix) ||
                               IsDirectChild(path, ManagedDiagnosticPrefix)))
            {
                kind = Kind.ManagedMaterial;
                return true;
            }

            return false;
        }

        private static Probe ProbeSource(string path, Kind kind, OmniMaterialShaderMappingStore store)
        {
            switch (kind)
            {
                case Kind.LegacyMaterialCopy:
                    return ProbeLegacyMaterialCopy(path);
                case Kind.UserShader:
                    return FromPathRule(path, null);
                case Kind.BrgSidecar:
                case Kind.BrgShader:
                    TryGetBrgGuid(path, out string guid);
                    return ProbeGuid(guid,
                        OmniL10n.Tr("The source asset of GUID {0} no longer exists.", guid));
                default:
                    return ProbeManagedMaterial(path, store);
            }
        }

        private static Probe ProbeLegacyMaterialCopy(string path)
        {
            if (OmniGuidManifest.TryGetSourceGuid(path, out string sourceGuid))
            {
                UnityEngine.Object source = OmniGuidManifest.ResolveSource(path);
                if (source != null)
                    return Present(AssetDatabase.GetAssetPath(source));

                string sourcePath = AssetDatabase.GUIDToAssetPath(sourceGuid);
                if (!GuidResolves(sourceGuid))
                {
                    return Missing(OmniL10n.Tr(
                        "The recorded source asset (GUID {0}) no longer exists.", sourceGuid));
                }

                if (AssetDatabase.LoadAllAssetsAtPath(sourcePath).Length == 0)
                {
                    return Unverifiable(OmniL10n.Tr(
                        "The recorded source asset could not be loaded: {0}", sourcePath));
                }

                return Missing(OmniL10n.Tr(
                    "The recorded source material no longer exists inside {0}.", sourcePath));
            }

            var generated = AssetDatabase.LoadAssetAtPath<Material>(path);
            return FromPathRule(path, generated != null ? generated.name : Path.GetFileNameWithoutExtension(path));
        }

        private static Probe FromPathRule(string path, string materialName)
        {
            switch (RadialSourceResolver.ProbeSourceByPathRule(path, materialName, out string sourcePath))
            {
                case RadialSourceResolver.PathRuleSourceProbe.Found:
                    return Present(sourcePath);
                case RadialSourceResolver.PathRuleSourceProbe.Missing:
                    return Missing(OmniL10n.Tr("No source asset exists at the path the generated asset mirrors."));
                default:
                    return Unverifiable(OmniL10n.Tr(
                        "A source candidate exists but does not match, or its package is not available."));
            }
        }

        private static Probe ProbeGuid(string guid, string missingReason)
        {
            return GuidResolves(guid)
                ? Present(AssetDatabase.GUIDToAssetPath(guid))
                : Missing(missingReason);
        }

        private static Probe ProbeManagedMaterial(string path, OmniMaterialShaderMappingStore store)
        {
            if (store == null)
            {
                return Unverifiable(OmniL10n.Tr(
                    "The material mapping store is missing, so the source cannot be determined."));
            }

            var managed = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool recorded = false;
            bool unverifiable = false;
            foreach ((Material managedMaterial, Material original, string identity) in EnumerateReplacements(store))
            {
                if (managed == null || managedMaterial != managed) continue;
                recorded = true;
                if (original != null) return Present(AssetDatabase.GetAssetPath(original));
                if (!IdentityPathIsGone(identity)) unverifiable = true;
            }

            if (!recorded)
                return Missing(OmniL10n.Tr("No record in the material mapping store refers to this managed material."));
            if (unverifiable)
                return Unverifiable(OmniL10n.Tr(
                    "The recorded source material is missing, but the asset it came from still exists."));
            return Missing(OmniL10n.Tr("The source material of this managed material no longer exists."));
        }

        private static IEnumerable<(Material managed, Material original, string identity)> EnumerateReplacements(
            OmniMaterialShaderMappingStore store)
        {
            foreach (OmniMaterialShaderMappingStore.BuiltInReplacement record in store.BuiltInReplacements)
                yield return (record.ManagedMaterial, record.OriginalMaterial, record.SourceIdentity);
            foreach (OmniMaterialShaderMappingStore.DiagnosticReplacement record in store.DiagnosticReplacements)
                yield return (record.ManagedMaterial, record.OriginalMaterial, record.SourceIdentity);
        }

        /// <summary>
        /// 台帳の記録のうち、元Materialが消えていると確定できるものを返します。
        /// 管理Materialがまだ残っている記録は、管理Materialの削除と同時にだけ取り除きます。
        /// </summary>
        private static List<object> CollectOrphanStoreRecords(OmniMaterialShaderMappingStore store)
        {
            var records = new List<object>();
            if (store == null) return records;

            foreach (OmniMaterialShaderMappingStore.Entry entry in store.Entries)
            {
                if (entry.Material == null && !string.IsNullOrEmpty(entry.MaterialGuid) &&
                    !GuidResolves(entry.MaterialGuid))
                    records.Add(entry);
            }

            foreach (OmniMaterialShaderMappingStore.BuiltInReplacement record in store.BuiltInReplacements)
            {
                if (record.ManagedMaterial == null && record.OriginalMaterial == null &&
                    IdentityPathIsGone(record.SourceIdentity))
                    records.Add(record);
            }

            foreach (OmniMaterialShaderMappingStore.DiagnosticReplacement record in store.DiagnosticReplacements)
            {
                if (record.ManagedMaterial == null && record.OriginalMaterial == null &&
                    IdentityPathIsGone(record.SourceIdentity))
                    records.Add(record);
            }

            return records;
        }

        private static void CollectManifestEntriesToRemove(Plan plan, HashSet<string> filter)
        {
            IEnumerable<string> paths = filter ?? OmniGuidManifest.EnumeratePaths();
            foreach (string path in paths)
            {
                if (!PassesTestFilter(path) || AssetExists(path)) continue;
                // 生成物が消えたエントリのうち、許可リストの分類で元も消えたものだけです。
                // 元が残っていれば、再生成で同じGUIDを使うためにエントリを残します。
                if (!TryClassify(path, out Kind kind) || kind != Kind.LegacyMaterialCopy) continue;
                if (OmniGuidManifest.TryGetSourceGuid(path, out string sourceGuid) && !GuidResolves(sourceGuid))
                    plan.ManifestEntriesToRemove.Add(path);
            }

            plan.ManifestEntriesToRemove.Sort(StringComparer.Ordinal);
        }

        /// <summary>
        /// 不動点で削除候補を確定します。元が候補に含まれるもの（候補から派生した生成物）は
        /// 元が候補であり続ける間だけ候補です。候補以外から参照される候補は残します。
        /// </summary>
        private static void ResolveCandidates(
            Dictionary<string, Item> items, Dictionary<string, Probe> probes, string[] allPaths)
        {
            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Item item in items.Values)
                if (item.Decision == Decision.Delete) candidates.Add(item.Path);
            if (candidates.Count == 0) return;

            Dictionary<string, List<string>> referrers = CollectReferrers(candidates, allPaths ?? GetProjectPaths());
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (string path in new List<string>(candidates))
                {
                    Item item = items[path];
                    Probe probe = probes[path];
                    if (probe.State == SourceState.Present && !candidates.Contains(probe.SourcePath))
                    {
                        // 元が生成物で、その元が残ることになった。元は存在するので削除しない。
                        items.Remove(path);
                        candidates.Remove(path);
                        changed = true;
                        continue;
                    }

                    if (probe.State == SourceState.Present)
                    {
                        item.Reason = OmniL10n.Tr(
                            "Its source {0} is also an orphan being removed.", probe.SourcePath);
                    }

                    if (!referrers.TryGetValue(path, out List<string> from)) continue;
                    var outside = new List<string>();
                    foreach (string referrer in from)
                        if (!candidates.Contains(referrer)) outside.Add(referrer);
                    if (outside.Count == 0) continue;

                    item.Decision = Decision.KeptReferenced;
                    item.Referrers.AddRange(outside);
                    candidates.Remove(path);
                    changed = true;
                }
            }
        }

        /// <summary>
        /// 候補ごとの参照元を集めます。保存済みアセットは依存関係データベース、ロード済みSceneと
        /// Prefab Stageは未保存の状態から、ProjectSettingsはGUIDの文字列で調べます。
        /// </summary>
        private static Dictionary<string, List<string>> CollectReferrers(
            HashSet<string> candidates, string[] allPaths)
        {
            var referrers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            void Add(string candidate, string referrer)
            {
                if (string.Equals(candidate, referrer, StringComparison.OrdinalIgnoreCase)) return;
                if (!referrers.TryGetValue(candidate, out List<string> list))
                    referrers[candidate] = list = new List<string>();
                if (!list.Contains(referrer)) list.Add(referrer);
            }

            foreach (string path in allPaths)
            {
                if ((!StartsWith(path, "Assets/") && !StartsWith(path, "Packages/")) ||
                    !PassesTestFilter(path) || AssetDatabase.IsValidFolder(path) || IsSweepMetadata(path))
                {
                    continue;
                }

                foreach (string dependency in AssetDatabase.GetDependencies(path, false))
                    if (candidates.Contains(dependency)) Add(dependency, path);
            }

            var roots = new List<UnityEngine.Object>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (!scene.isLoaded) continue;
                roots.Clear();
                roots.AddRange(scene.GetRootGameObjects());
                AddObjectReferrers(roots, OmniL10n.Tr("Loaded Scene '{0}'", scene.name));
            }

            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null)
            {
                AddObjectReferrers(new List<UnityEngine.Object> { stage.prefabContentsRoot },
                    OmniL10n.Tr("Prefab Stage '{0}'", stage.assetPath));
            }

            // 保存済み依存関係には、Inspector等で加えた未保存のアセット参照が含まれません。
            foreach (UnityEngine.Object asset in Resources.FindObjectsOfTypeAll<UnityEngine.Object>())
            {
                if (asset == null || !EditorUtility.IsPersistent(asset) || !EditorUtility.IsDirty(asset)) continue;
                string path = AssetDatabase.GetAssetPath(asset);
                if (string.IsNullOrEmpty(path) || !PassesTestFilter(path) || IsSweepMetadata(path)) continue;
                roots.Clear();
                roots.Add(asset);
                AddObjectReferrers(roots, path);
            }

            AddProjectSettingsReferrers();
            return referrers;

            void AddObjectReferrers(List<UnityEngine.Object> objects, string label)
            {
                if (objects.Count == 0) return;
                foreach (UnityEngine.Object dependency in EditorUtility.CollectDependencies(objects.ToArray()))
                {
                    string assetPath = dependency != null ? AssetDatabase.GetAssetPath(dependency) : null;
                    if (!string.IsNullOrEmpty(assetPath) && candidates.Contains(assetPath))
                        Add(assetPath, label);
                }
            }

            void AddProjectSettingsReferrers()
            {
                string directory = Path.GetFullPath("ProjectSettings");
                if (!Directory.Exists(directory)) return;
                var guids = new Dictionary<string, string>();
                foreach (string candidate in candidates)
                {
                    string guid = AssetDatabase.AssetPathToGUID(candidate);
                    if (!string.IsNullOrEmpty(guid)) guids[guid] = candidate;
                }

                foreach (string file in Directory.EnumerateFiles(directory, "*.asset", SearchOption.AllDirectories))
                {
                    string text = File.ReadAllText(file);
                    foreach (KeyValuePair<string, string> pair in guids)
                        if (text.IndexOf(pair.Key, StringComparison.Ordinal) >= 0)
                            Add(pair.Value, "ProjectSettings/" + Path.GetRelativePath(directory, file).Replace('\\', '/'));
                }
            }
        }

        private static bool IsSweepMetadata(string path) => IsMappingPath(path) ||
            string.Equals(path, BrgManifestPath, StringComparison.OrdinalIgnoreCase);

        private static void Report(Plan plan, Result result)
        {
            if (result.SkipReason != null)
            {
                Debug.Log(OmniL10n.Tr(
                    "[RadialOrphanSweep] Skipped the cleanup of orphaned generated assets: {0}", result.SkipReason));
                return;
            }

            if (!result.HasWork && result.Unverifiable == 0) return;

            var sb = new StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "[RadialOrphanSweep] Orphaned generated assets: moved to trash {0} / kept (referenced) {1} / " +
                "unverifiable {2} / failed {3} / records removed {4}",
                result.Trashed.Count, result.KeptReferenced, result.Unverifiable, result.Failed.Count,
                result.RecordsRemoved));
            var trashed = new HashSet<string>(result.Trashed, StringComparer.OrdinalIgnoreCase);
            foreach (Item item in plan.Items)
            {
                if (item.Decision == Decision.Delete && trashed.Contains(item.Path))
                    sb.AppendLine(OmniL10n.Tr("  Moved to trash: {0} ({1})", item.Path, item.Reason));
            }

            foreach (Item item in plan.Items)
            {
                if (item.Decision == Decision.KeptReferenced)
                {
                    sb.AppendLine(OmniL10n.Tr("  Kept because it is referenced: {0} <- {1}",
                        item.Path, string.Join(", ", item.Referrers)));
                }
            }

            foreach (Item item in plan.Items)
            {
                if (item.Decision == Decision.Unverifiable)
                    sb.AppendLine(OmniL10n.Tr("  Kept (cannot verify the source): {0} ({1})", item.Path, item.Reason));
            }

            foreach (string path in result.Failed)
                sb.AppendLine(OmniL10n.Tr("  Could not move to trash: {0}", path));

            if (result.KeptReferenced > 0)
            {
                sb.AppendLine(OmniL10n.Tr(
                    "Referenced orphans may be recoverable with Restore Orphaned Sources. " +
                    "You can also replace the references to keep the project usable."));
            }

            if (result.Failed.Count > 0 || result.KeptReferenced > 0)
                Debug.LogWarning(sb.ToString());
            else
                Debug.Log(sb.ToString());
        }

        private static Probe Present(string sourcePath) =>
            new Probe { State = SourceState.Present, SourcePath = sourcePath };

        private static Probe Missing(string reason) =>
            new Probe { State = SourceState.Missing, Reason = reason };

        private static Probe Unverifiable(string reason) =>
            new Probe { State = SourceState.Unverifiable, Reason = reason };

        private static bool GuidResolves(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return false;
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) return false;
            // 組込みリソース（unity_builtin_extra 等）はAssetパスとして存在判定できません。
            if (path.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Library/", StringComparison.OrdinalIgnoreCase))
                return true;
            return AssetExists(path);
        }

        private static string PathOf(UnityEngine.Object asset) =>
            asset != null ? AssetDatabase.GetAssetPath(asset) : null;

        private static bool AssetExists(string path) => !string.IsNullOrEmpty(ExistingGuid(path));

        private static string ExistingGuid(string path) => string.IsNullOrEmpty(path)
            ? null
            : AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);

        /// <summary>
        /// 台帳の SourceIdentity（<c>パス|名前|Shader名</c>）のパスが消えていれば true。
        /// 識別子が無い、または組込みリソースの場合は消えたと言えないので false です。
        /// </summary>
        private static bool IdentityPathIsGone(string identity)
        {
            string path = IdentityPath(identity);
            if (string.IsNullOrEmpty(path) ||
                path.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Library/", StringComparison.OrdinalIgnoreCase))
                return false;
            return !AssetExists(path);
        }

        private static string IdentityPath(string identity)
        {
            if (string.IsNullOrEmpty(identity)) return null;
            int separator = identity.IndexOf('|');
            return separator >= 0 ? identity.Substring(0, separator) : identity;
        }

        private static bool TryGetBrgGuid(string path, out string guid)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            guid = name.EndsWith(BrgSuffix, StringComparison.Ordinal)
                ? name.Substring(0, name.Length - BrgSuffix.Length)
                : null;
            return guid != null && guid.Length == 32 && IsHex(guid);
        }

        private static bool IsHex(string text)
        {
            foreach (char c in text)
                if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        private static bool StartsWith(string path, string prefix) =>
            path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        private static bool IsDirectChild(string path, string prefix) =>
            StartsWith(path, prefix) && path.IndexOf('/', prefix.Length) < 0;

        private static string ParentFolderName(string path) =>
            Path.GetFileName(Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty);
    }

    /// <summary>削除・移動と対応表の取込みを、アイドル時の保守要求へまとめます。</summary>
    internal sealed class RadialOrphanSweepAssetChanges : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            RadialOrphanGeneratedAssetSweeper.QueueAssetChanges(importedAssets, deletedAssets, movedAssets, movedFromAssetPaths);
        }
    }

    /// <summary>対応表が保存されたときに保守を予約します。</summary>
    internal sealed class RadialOrphanSweepMappingSave : AssetModificationProcessor
    {
        private static string[] OnWillSaveAssets(string[] paths)
        {
            RadialOrphanGeneratedAssetSweeper.QueueSavedMappings(paths);
            return paths;
        }
    }
}
