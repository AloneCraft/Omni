using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// <c>Assets/Radial/</c> 配下の生成物パス→GUID の対応を記録する、
    /// Unity Assetではないプロジェクト設定マニフェストです。正本は
    /// <c>ProjectSettings/Omni/Generated.manifest.json</c>に置きます。
    /// <para>
    /// <c>Assets/Radial/</c> はディスク上のキャッシュとして丸ごと削除・
    /// 再生成できますが、削除後に再生成すると <see cref="AssetDatabase.CreateAsset"/>
    /// は新しい GUID を発行します。シーンファイルは committed であり、生成物への
    /// 参照が GUID で焼き込まれているため、削除→再生成のたびにシーン参照が
    /// 永久に壊れる事故が起きていました（2026-08-01 のTerminalScene破損の根本原因）。
    /// </para>
    /// <para>
    /// Unity は、アセットをインポートする前に <c>.meta</c> ファイルが既に存在していれば
    /// そこに書かれた GUID を採用します。このマニフェストは「このパスには過去このGUIDを
    /// 割り当てた」という記録を git 管理下に置き、次回生成時に同じ GUID の <c>.meta</c> を
    /// 先に書き込むことで、フォルダを丸ごと消して作り直しても GUID が再現されるようにします。
    /// </para>
    /// </summary>
    public static class OmniGuidManifest
    {
        private const string DefaultManifestPath = OmniGeneratedAssetPaths.GuidManifestPath;
        private const string DefaultLegacyManifestPath = OmniGeneratedAssetPaths.LegacyGuidManifestPath;
        private static string s_ManifestPathOverrideForTests;
        private static string s_LegacyManifestPathOverrideForTests;
        private static bool s_HasPathOverrideForTests;
        private static Func<string, Exception> s_PersistenceFailureForTests;

        private static string ManifestPath =>
            s_HasPathOverrideForTests
                ? s_ManifestPathOverrideForTests
                : DefaultManifestPath;

        private static string LegacyManifestPath =>
            s_HasPathOverrideForTests
                ? s_LegacyManifestPathOverrideForTests
                : DefaultLegacyManifestPath;

        public enum SaveIntent
        {
            BestEffortMetadata,
            RequiredForTransaction,
        }

        public enum SaveStatus
        {
            NotDirty,
            Saved,
            Deferred,
            Failed,
        }

        public enum SaveFailureKind
        {
            None,
            Io,
            Unauthorized,
            Serialization,
            Unknown,
        }

        public readonly struct SaveResult
        {
            internal SaveResult(SaveStatus status, SaveFailureKind failureKind, string reason)
            {
                Status = status;
                FailureKind = failureKind;
                Reason = reason ?? string.Empty;
            }

            public SaveStatus Status { get; }
            public SaveFailureKind FailureKind { get; }
            public string Reason { get; }
            public bool Succeeded => Status == SaveStatus.NotDirty || Status == SaveStatus.Saved;
            public bool IsDeferred => Status == SaveStatus.Deferred;
        }

        /// <summary>
        /// 現在のスキーマ版。旧ファイルには <c>version</c> が無く 0 として読まれます。
        /// </summary>
        private const int CurrentVersion = 2;

        [Serializable]
        private class Entry
        {
            public string path;
            public string guid;

            // ── v2 で追加: 元アセットへの逆引き ──
            //
            // v1 は「生成物のパスと GUID」しか持たず、元へ戻すときは生成物パスの
            // 文字列から元パスを *推測* するしかありませんでした。その推測は
            // 当時の Generated/User/（現在の Assets/Radial/User/）配下・unity_builtin_extra・.fbx 以外のコンテナに属する
            // 埋め込みマテリアルを構造的に扱えず、「復元完了と表示されて半分残る」
            // 原因になっていました。
            //
            // (guid, localId) は Unity 自身がシーン YAML に書く参照の同一性そのものなので、
            // リネーム・移動・サブアセットのいずれにも耐えます。
            public string sourceGuid;   // 空 = 未バックフィル
            public long sourceLocalId;  // 0 = 不明
            public string sourceName;   // localId が動いた場合のフォールバック
        }

        [Serializable]
        private class ManifestData
        {
            public int version;
            public List<Entry> entries = new();
        }

        /// <summary>生成物パス → エントリ。</summary>
        private static Dictionary<string, Entry> s_Lookup;
        private static bool s_Dirty;
        private static SaveResult s_LastSaveResult =
            new SaveResult(SaveStatus.NotDirty, SaveFailureKind.None, string.Empty);

        public static bool HasPendingChanges
        {
            get
            {
                EnsureLoaded();
                return s_Dirty;
            }
        }

        public static SaveResult LastSaveResult => s_LastSaveResult;

        internal static void SetManifestPathForTests(string path)
        {
            SetManifestPathsForTests(path, null);
        }

        internal static void SetManifestPathsForTests(string canonicalPath, string legacyPath)
        {
            s_HasPathOverrideForTests =
                canonicalPath != null || legacyPath != null;
            s_ManifestPathOverrideForTests = canonicalPath;
            s_LegacyManifestPathOverrideForTests = legacyPath;
            ResetLoadedState();
        }

        internal static void SetPersistenceFailureForTests(
            Func<string, Exception> failureFactory)
        {
            s_PersistenceFailureForTests = failureFactory;
        }

        private static void ResetLoadedState()
        {
            s_Lookup = null;
            s_Dirty = false;
            s_LastSaveResult =
                new SaveResult(SaveStatus.NotDirty, SaveFailureKind.None, string.Empty);
        }

        private static void EnsureLoaded()
        {
            if (s_Lookup != null)
            {
                return;
            }

            s_Lookup = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            string canonicalFullPath = Path.GetFullPath(ManifestPath);
            string loadPath = canonicalFullPath;
            bool loadedLegacy = false;

            if (!File.Exists(canonicalFullPath) &&
                !string.IsNullOrEmpty(LegacyManifestPath))
            {
                string legacyFullPath = Path.GetFullPath(LegacyManifestPath);
                if (File.Exists(legacyFullPath))
                {
                    loadPath = legacyFullPath;
                    loadedLegacy = true;
                }
            }

            if (!File.Exists(loadPath))
            {
                return;
            }

            try
            {
                // JsonUtility は未知フィールドを無視し、欠損フィールドを既定値で埋めるため、
                // v1（path + guid のみ）のファイルもそのまま読めます。
                var data = JsonUtility.FromJson<ManifestData>(File.ReadAllText(loadPath));
                if (data?.entries == null)
                {
                    return;
                }

                foreach (Entry entry in data.entries)
                {
                    if (!string.IsNullOrEmpty(entry.path) &&
                        !string.IsNullOrEmpty(entry.guid))
                    {
                        s_Lookup[entry.path] = entry;
                    }
                }

                // Legacy is a read-only migration source. A later explicit save creates
                // the canonical ProjectSettings file without touching the legacy JSON.
                s_Dirty = loadedLegacy;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[OmniGuidManifest] Failed to load the manifest. Treating it as empty: {0}",
                    ex.Message));
            }
        }

        /// <summary>
        /// 元AssetのGUIDとlocal idから既存生成物を検索し、現在の正規出力先へ移行します。
        /// 元Assetの移動・rename後も生成物GUIDを維持するため、生成ファイルを書き込む前に呼びます。
        /// </summary>
        /// <param name="destinationPath">現在の出力規則で求めた生成先pathです。</param>
        /// <param name="source">移動に追従する元Assetです。</param>
        /// <param name="migrated">Assetまたはmanifestのpathを変更した場合はtrueです。</param>
        /// <param name="error">GUID衝突などで安全に移行できない場合の理由です。</param>
        /// <returns>生成処理を続行してよい場合はtrueです。</returns>
        public static bool TryPrepareGeneratedPathForSource(
            string destinationPath,
            UnityEngine.Object source,
            out bool migrated,
            out string error)
        {
            EnsureLoaded();
            migrated = false;
            error = string.Empty;
            if (source == null || string.IsNullOrEmpty(destinationPath))
            {
                error = "Source or generated destination path is missing.";
                return false;
            }

            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    source,
                    out string sourceGuid,
                    out long sourceLocalId) ||
                string.IsNullOrEmpty(sourceGuid))
            {
                error = $"Source identity is unavailable: {source.name}";
                return false;
            }

            string recordedPath = null;
            Entry recordedEntry = null;
            foreach (KeyValuePair<string, Entry> pair in s_Lookup)
            {
                Entry candidate = pair.Value;
                if (candidate.sourceGuid == sourceGuid &&
                    candidate.sourceLocalId == sourceLocalId)
                {
                    if (string.Equals(
                            pair.Key,
                            destinationPath,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        recordedPath = pair.Key;
                        recordedEntry = candidate;
                        break;
                    }

                    if (recordedEntry == null ||
                        string.Compare(
                            pair.Key,
                            recordedPath,
                            StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        recordedPath = pair.Key;
                        recordedEntry = candidate;
                    }
                }
            }

            if (recordedEntry == null ||
                string.Equals(
                    recordedPath,
                    destinationPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string destinationGuid =
                AssetDatabase.AssetPathToGUID(destinationPath);
            if (!string.IsNullOrEmpty(destinationGuid) &&
                !string.Equals(
                    destinationGuid,
                    recordedEntry.guid,
                    StringComparison.OrdinalIgnoreCase))
            {
                error =
                    $"Generated destination is owned by another GUID: " +
                    $"path={destinationPath}, expected={recordedEntry.guid}, " +
                    $"actual={destinationGuid}";
                return false;
            }

            string livePath = AssetDatabase.GUIDToAssetPath(recordedEntry.guid);
            if (!string.IsNullOrEmpty(livePath) &&
                !string.Equals(
                    livePath,
                    destinationPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                EnsureAssetFolder(destinationPath);
                string moveError = AssetDatabase.MoveAsset(livePath, destinationPath);
                if (!string.IsNullOrEmpty(moveError))
                {
                    error =
                        $"Generated asset migration failed: {livePath} -> " +
                        $"{destinationPath}. {moveError}";
                    return false;
                }
            }

            s_Lookup.Remove(recordedPath);
            recordedEntry.path = destinationPath;
            s_Lookup[destinationPath] = recordedEntry;
            s_Dirty = true;
            migrated = true;
            return true;
        }

        /// <summary>元Assetのidentityに対応する記録済み生成pathを返します。</summary>
        public static bool TryGetGeneratedPathForSource(
            UnityEngine.Object source,
            out string generatedPath)
        {
            EnsureLoaded();
            generatedPath = null;
            if (source == null ||
                !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    source,
                    out string sourceGuid,
                    out long sourceLocalId))
            {
                return false;
            }

            foreach (KeyValuePair<string, Entry> pair in s_Lookup)
            {
                if (pair.Value.sourceGuid == sourceGuid &&
                    pair.Value.sourceLocalId == sourceLocalId)
                {
                    generatedPath = pair.Key;
                    return true;
                }
            }

            return false;
        }

        internal static void EnsureAssetFolder(string assetPath)
        {
            string folder = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string[] parts = folder.Split('/');
            if (parts.Length == 0 || !string.Equals(parts[0], "Assets", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Generated asset folder must be under Assets: {assetPath}");
            }

            string current = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                if (string.IsNullOrEmpty(parts[index]))
                {
                    continue;
                }

                string next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    // ディスクにだけあるフォルダーへ CreateFolder を呼ぶと、別名のフォルダーができます。
                    if (Directory.Exists(Path.GetFullPath(next))) AssetDatabase.ImportAsset(next);
                    else AssetDatabase.CreateFolder(current, parts[index]);
                }

                current = next;
            }
        }
        /// <summary>
        /// 出力先パスに記録済みの GUID があれば、生成前に <c>.meta</c> を書き込んで固定します。
        /// 既に <c>.meta</c> が存在する場合（既存アセットの上書き更新時）は何もしません。
        /// 生成本体（.mat / .shader ファイル自体）を書き込む<b>前</b>に呼ぶこと。
        /// </summary>
        public static void PinGuidIfKnown(string dstPath)
        {
            EnsureLoaded();
            if (!s_Lookup.TryGetValue(dstPath, out Entry entry))
                return;

            string guid = entry.guid;
            string metaPath = Path.GetFullPath(dstPath) + ".meta";
            if (File.Exists(metaPath))
                return;

            string ext = Path.GetExtension(dstPath);
            bool isShader = ext.Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".shadergraph", StringComparison.OrdinalIgnoreCase);
            string content = isShader ? BuildShaderMeta(guid) : BuildMaterialMeta(guid);

            File.WriteAllText(metaPath, content);
        }

        private static string BuildMaterialMeta(string guid) =>
            "fileFormatVersion: 2\n" +
            $"guid: {guid}\n" +
            "NativeFormatImporter:\n" +
            "  externalObjects: {}\n" +
            "  mainObjectFileID: 2100000\n" +
            "  userData: \n" +
            "  assetBundleName: \n" +
            "  assetBundleVariant: \n";

        private static string BuildShaderMeta(string guid) =>
            "fileFormatVersion: 2\n" +
            $"guid: {guid}\n" +
            "ShaderImporter:\n" +
            "  externalObjects: {}\n" +
            "  defaultTextures: []\n" +
            "  nonModifiableTextures: []\n" +
            "  userData: \n" +
            "  assetBundleName: \n" +
            "  assetBundleVariant: \n";

        /// <summary>
        /// 生成完了後、実際に割り当てられた GUID を記録します（新規・既存どちらでも呼んでよい。
        /// 既存アセットの上書き更新時に呼べば、まだマニフェストに無い過去の生成物を
        /// 自然に取り込んでいけます）。<see cref="SaveIfDirty"/> を呼ぶまでは
        /// メモリ上に保持されるだけです。
        /// </summary>
        public static void RecordGuid(string dstPath, UnityEngine.Object asset) =>
            RecordGuid(dstPath, asset, null);

        /// <summary>
        /// 生成物の GUID に加えて、<b>元アセットへの逆引き</b>も記録します。
        /// <para>
        /// <paramref name="source"/> を渡せる呼び出し（マテリアル変換など）は必ずこちらを使ってください。
        /// これが入っていないと Revert が生成物パスからの推測に頼ることになり、
        /// <c>Assets/Radial/User/</c> 配下や埋め込みマテリアルを戻せません。
        /// </para>
        /// </summary>
        public static void RecordGuid(string dstPath, UnityEngine.Object asset,
                                      UnityEngine.Object source)
        {
            EnsureLoaded();
            if (asset == null || string.IsNullOrEmpty(dstPath)) return;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long _))
                return;
            if (string.IsNullOrEmpty(guid)) return;

            string sourceGuid = null;
            long sourceLocalId = 0L;
            string sourceName = null;
            if (source != null &&
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string sg, out long sl) &&
                !string.IsNullOrEmpty(sg))
            {
                sourceGuid = sg;
                sourceLocalId = sl;
                sourceName = source.name;
            }

            if (s_Lookup.TryGetValue(dstPath, out Entry existing))
            {
                // 早期 return の条件に source を含めるのが要点です。GUID 一致だけで
                // 打ち切ると、既存の生成物には逆引き情報が永遠に入りません。
                bool sameGuid = existing.guid == guid;
                bool sameSource = sourceGuid == null ||
                    (existing.sourceGuid == sourceGuid &&
                     existing.sourceLocalId == sourceLocalId &&
                     existing.sourceName == sourceName);

                if (sameGuid && sameSource) return;

                existing.guid = guid;
                if (sourceGuid != null)
                {
                    existing.sourceGuid = sourceGuid;
                    existing.sourceLocalId = sourceLocalId;
                    existing.sourceName = sourceName;
                }
                s_Dirty = true;
                return;
            }

            s_Lookup[dstPath] = new Entry
            {
                path = dstPath,
                guid = guid,
                sourceGuid = sourceGuid,
                sourceLocalId = sourceLocalId,
                sourceName = sourceName,
            };
            s_Dirty = true;
        }

        /// <summary>
        /// 生成物パスから元アセットを解決します。<b>Revert の正規経路</b>です。
        /// <para>
        /// 解決順は「GUID + localId」→「GUID + 名前」の 2 段で、フォールスルーしません。
        /// どちらも駄目なら null を返します（呼び出し側が理由を報告できるように、
        /// 黙って別のものを返すことはしません）。
        /// </para>
        /// </summary>
        public static UnityEngine.Object ResolveSource(string generatedPath)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(generatedPath)) return null;
            if (!s_Lookup.TryGetValue(generatedPath, out Entry e)) return null;
            if (string.IsNullOrEmpty(e.sourceGuid)) return null;

            string sourcePath = AssetDatabase.GUIDToAssetPath(e.sourceGuid);
            if (string.IsNullOrEmpty(sourcePath)) return null;

            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(sourcePath);

            // 1. GUID + localId の完全一致
            foreach (UnityEngine.Object o in all)
            {
                if (o == null) continue;
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string _, out long lid) &&
                    lid == e.sourceLocalId)
                    return o;
            }

            // 2. 名前一致。DCC 側で作り直すと localId が変わるため。
            if (!string.IsNullOrEmpty(e.sourceName))
            {
                foreach (UnityEngine.Object o in all)
                {
                    if (o != null &&
                        string.Equals(o.name, e.sourceName, StringComparison.OrdinalIgnoreCase))
                        return o;
                }
            }

            return null;
        }

        /// <summary>
        /// この生成物パスのエントリが<b>存在するか</b>どうか。
        /// <para>
        /// <see cref="HasSourceInfo"/> とは別物です。エントリ自体が無い「孤児」の生成物は
        /// <see cref="EnumeratePaths"/> に現れないため、バックフィルの走査から漏れます。
        /// 「バックフィルを実行してください」と案内してよいのはエントリがある場合だけなので、
        /// 報告の出し分けにこちらを使ってください。
        /// </para>
        /// </summary>
        public static bool HasEntry(string generatedPath)
        {
            EnsureLoaded();
            return s_Lookup.ContainsKey(generatedPath);
        }

        /// <summary>
        /// この GUID が、記録済みの生成物の GUID かどうか。追跡される .mat / .unity が生成物を GUID で参照してよいのは、
        /// その GUID が（追跡された）台帳に載っていて、別の clone の再生成でも同じ GUID が与えられる場合だけです。
        /// </summary>
        public static bool IsRecordedGuid(string guid)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(guid))
            {
                return false;
            }

            foreach (Entry entry in s_Lookup.Values)
            {
                if (entry != null && string.Equals(entry.guid, guid, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>逆引き情報が入っているかどうか。バックフィルの対象判定に使います。</summary>
        public static bool HasSourceInfo(string generatedPath)
        {
            EnsureLoaded();
            return s_Lookup.TryGetValue(generatedPath, out Entry e) &&
                   !string.IsNullOrEmpty(e.sourceGuid);
        }

        /// <summary>記録済みの生成物パスを列挙します（バックフィル・検証用）。</summary>
        public static IEnumerable<string> EnumeratePaths()
        {
            EnsureLoaded();
            return new List<string>(s_Lookup.Keys);
        }

        /// <summary>
        /// 記録済みの元アセットGUIDを返します。<see cref="ResolveSource"/> と違い、元が消えていても
        /// GUIDを返すので、「元が消えた」と「逆引きが未記録」を区別できます。
        /// </summary>
        public static bool TryGetSourceGuid(string generatedPath, out string sourceGuid)
        {
            EnsureLoaded();
            sourceGuid = null;
            if (string.IsNullOrEmpty(generatedPath) ||
                !s_Lookup.TryGetValue(generatedPath, out Entry e) ||
                string.IsNullOrEmpty(e.sourceGuid))
            {
                return false;
            }

            sourceGuid = e.sourceGuid;
            return true;
        }

        /// <summary>
        /// 生成物のエントリを取り除きます。元が消えた生成物を削除した後だけに使います
        /// （元が残っている生成物のエントリを消すと、再生成でGUIDが変わりScene参照が壊れます）。
        /// </summary>
        public static bool RemoveEntry(string generatedPath)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(generatedPath) || !s_Lookup.Remove(generatedPath))
            {
                return false;
            }

            s_Dirty = true;
            return true;
        }

        /// <summary>
        /// 生成物が別のパスへ移ったとき、記録（GUID と元アセットへの逆引き）を新しいパスへ付け替えます。
        /// 新しいパスに別の記録が既にあるときは、何もせず false を返します（GUID を取り違えないため）。
        /// </summary>
        public static bool RenameEntry(string oldPath, string newPath)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath) ||
                string.Equals(oldPath, newPath, StringComparison.Ordinal) ||
                s_Lookup.ContainsKey(newPath) ||
                !s_Lookup.TryGetValue(oldPath, out Entry entry))
            {
                return false;
            }

            s_Lookup.Remove(oldPath);
            entry.path = newPath;
            s_Lookup[newPath] = entry;
            s_Dirty = true;
            return true;
        }

        /// <summary>
        /// 別の生成系が所有する元asset prefixに対応した製品manifest entryを除去します。
        /// 返した生成物pathの削除可否は、所有者側が参照を確認して判断します。
        /// </summary>
        public static IReadOnlyList<string> RemoveEntriesForSourcePathPrefix(
            string sourcePathPrefix)
        {
            EnsureLoaded();
            var removed = new List<string>();
            if (string.IsNullOrWhiteSpace(sourcePathPrefix))
            {
                return removed;
            }

            foreach (KeyValuePair<string, Entry> pair in
                     new List<KeyValuePair<string, Entry>>(s_Lookup))
            {
                Entry entry = pair.Value;
                if (entry == null || string.IsNullOrEmpty(entry.sourceGuid))
                {
                    continue;
                }

                string sourcePath = AssetDatabase.GUIDToAssetPath(entry.sourceGuid);
                if (!string.IsNullOrEmpty(sourcePath) &&
                    sourcePath.StartsWith(sourcePathPrefix,
                        StringComparison.OrdinalIgnoreCase))
                {
                    s_Lookup.Remove(pair.Key);
                    removed.Add(pair.Key);
                    s_Dirty = true;
                }
            }

            return removed;
        }

        /// <summary>逆引き情報だけを後から書き込みます（バックフィル用）。</summary>
        public static bool SetSourceInfo(string generatedPath, UnityEngine.Object source)
        {
            EnsureLoaded();
            if (source == null) return false;
            if (!s_Lookup.TryGetValue(generatedPath, out Entry e)) return false;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string sg, out long sl) ||
                string.IsNullOrEmpty(sg))
                return false;

            e.sourceGuid = sg;
            e.sourceLocalId = sl;
            e.sourceName = source.name;
            s_Dirty = true;
            return true;
        }

        /// <summary>
        /// 変更があれば正規manifestへ保存します。BestEffortの失敗はdirtyを保持して
        /// Deferredを返し、Requiredの失敗は呼出し元がトランザクションを失敗させるため
        /// Failedを返します。例外はこの境界から外へ送出しません。
        /// </summary>
        public static SaveResult SaveIfDirty(SaveIntent intent)
        {
            try
            {
                EnsureLoaded();
            }
            catch (UnauthorizedAccessException ex)
            {
                return RecordSaveFailure(intent, SaveFailureKind.Unauthorized, ex);
            }
            catch (IOException ex)
            {
                return RecordSaveFailure(intent, SaveFailureKind.Io, ex);
            }
            catch (Exception ex)
            {
                return RecordSaveFailure(intent, SaveFailureKind.Unknown, ex);
            }

            if (!s_Dirty)
            {
                s_LastSaveResult =
                    new SaveResult(SaveStatus.NotDirty, SaveFailureKind.None, string.Empty);
                return s_LastSaveResult;
            }

            string json;
            try
            {
                var data = new ManifestData { version = CurrentVersion };
                var paths = new List<string>(s_Lookup.Keys);
                paths.Sort(StringComparer.Ordinal);
                foreach (string path in paths)
                {
                    Entry entry = s_Lookup[path];
                    entry.path = path;
                    data.entries.Add(entry);
                }

                json = JsonUtility.ToJson(data, true);
                if (json == null)
                {
                    throw new InvalidOperationException(
                        "GUID manifest serialization returned null.");
                }
            }
            catch (Exception ex)
            {
                return RecordSaveFailure(intent, SaveFailureKind.Serialization, ex);
            }

            string temporaryPath = null;
            try
            {
                string fullPath = Path.GetFullPath(ManifestPath);
                temporaryPath = fullPath + ".tmp." + Guid.NewGuid().ToString("N");
                string directory = Path.GetDirectoryName(fullPath) ?? ".";
                Directory.CreateDirectory(directory);

                File.WriteAllText(
                    temporaryPath,
                    json,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                Exception injected = s_PersistenceFailureForTests?.Invoke(fullPath);
                if (injected != null)
                {
                    throw injected;
                }

                if (File.Exists(fullPath))
                {
                    File.Replace(temporaryPath, fullPath, null);
                }
                else
                {
                    File.Move(temporaryPath, fullPath);
                }

                s_Dirty = false;
                s_LastSaveResult =
                    new SaveResult(SaveStatus.Saved, SaveFailureKind.None, string.Empty);
                return s_LastSaveResult;
            }
            catch (UnauthorizedAccessException ex)
            {
                return RecordSaveFailure(intent, SaveFailureKind.Unauthorized, ex);
            }
            catch (IOException ex)
            {
                return RecordSaveFailure(intent, SaveFailureKind.Io, ex);
            }
            catch (Exception ex)
            {
                return RecordSaveFailure(intent, SaveFailureKind.Unknown, ex);
            }
            finally
            {
                try
                {
                    if (!string.IsNullOrEmpty(temporaryPath) &&
                        File.Exists(temporaryPath))
                    {
                        File.Delete(temporaryPath);
                    }
                }
                catch (Exception cleanupException)
                {
                    Debug.LogWarning(OmniL10n.Tr(
                        "[OmniGuidManifest] Failed to remove temporary manifest: {0}",
                        cleanupException.Message));
                }
            }
        }

        private static SaveResult RecordSaveFailure(
            SaveIntent intent,
            SaveFailureKind failureKind,
            Exception exception)
        {
            SaveStatus status = intent == SaveIntent.BestEffortMetadata
                ? SaveStatus.Deferred
                : SaveStatus.Failed;
            s_LastSaveResult = new SaveResult(
                status,
                failureKind,
                exception.GetType().Name + ": " + exception.Message);
            return s_LastSaveResult;
        }
    }
}
