using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>AI への依頼の記録（<c>request.json</c>）です。依頼のたびに上書きします。</summary>
    [Serializable]
    public sealed class OmniAiRequest
    {
        public const string SchemaId = "omni.ai-request/1";
        public const string ModeChat = "chat";
        public const string ModeAgent = "agent";
        public const string GraphDirect = "direct";
        public const string GraphManual = "manual";

        public string schema = SchemaId;

        /// <summary>対象 Shader のプロジェクト相対パス。</summary>
        public string source;

        /// <summary>"chat" か "agent"。</summary>
        public string mode;

        /// <summary>試行回数（1 始まり）。</summary>
        public int attempt = 1;

        /// <summary>Shader Graph の作業の形。"direct" か "manual"（ShaderLab のときは空）。</summary>
        public string graphMode = string.Empty;

        public bool experimental;

        /// <summary>依頼したときの元の指紋。</summary>
        public string sourceFingerprintAtRequest;

        /// <summary>保存を見張るプロジェクト相対パス。</summary>
        public List<string> watchedPaths = new List<string>();

        /// <summary>依頼した時刻（UTC、ISO 8601 の往復形式）。</summary>
        public string createdUtc;
    }

    /// <summary>退避した 1 ファイル。<c>sha256</c> が "absent" なら、退避した時点でファイルが無かった。</summary>
    [Serializable]
    public sealed class OmniAiSnapshotEntry
    {
        public string path;
        public string sha256;
    }

    /// <summary>依頼時の退避の一覧（<c>snapshots/&lt;attempt&gt;/manifest.json</c>）です。</summary>
    [Serializable]
    public sealed class OmniAiSnapshotManifest
    {
        public const string SchemaId = "omni.ai-snapshot/1";
        public const string Absent = "absent";

        public string schema = SchemaId;
        public int attempt;
        public string createdUtc;

        /// <summary>依頼時点の状態（退避の対象）。</summary>
        public List<OmniAiSnapshotEntry> files = new List<OmniAiSnapshotEntry>();

        /// <summary>AI が作業を終えた時点の状態（<see cref="OmniAiConversionStore.RecordAiOutput"/> が記録）。人が後で直したかの検出に使う。</summary>
        public List<OmniAiSnapshotEntry> afterAi = new List<OmniAiSnapshotEntry>();

        public bool afterAiRecorded;
    }

    /// <summary>退避との比較の種類。</summary>
    public enum OmniAiRestoreChange
    {
        /// <summary>今のファイルは退避と同じ（戻すことは無い）。</summary>
        Unchanged,

        /// <summary>退避のときにあったファイルが、今は内容が違う（戻すと上書きする）。</summary>
        Modified,

        /// <summary>退避のときには無かったファイルが、今は有る（AI が作った。戻すと Unity のごみ箱へ移す）。</summary>
        Created,

        /// <summary>退避のときにあったファイルが、今は無い（戻すと書き戻す）。</summary>
        Deleted,
    }

    /// <summary>退避から戻すときの 1 ファイルの説明です。</summary>
    public sealed class OmniAiRestoreItem
    {
        public string Path;
        public OmniAiRestoreChange Change;

        /// <summary>AI の作業の後の状態を記録してあり、今がそれと違う（AI の後に人が直した）。戻すと人の変更も失う。</summary>
        public bool HumanEditedAfterAi;

        /// <summary>AI の作業の後の状態を記録してある。false のときは <see cref="HumanEditedAfterAi"/> を判定できない。</summary>
        public bool AfterAiKnown;
    }

    /// <summary>戻した結果です。</summary>
    public sealed class OmniAiRestoreReport
    {
        public readonly List<string> Restored = new List<string>();
        public readonly List<string> Trashed = new List<string>();
        public readonly List<string> Failed = new List<string>();
        public bool Succeeded => Failed.Count == 0;
    }

    /// <summary>
    /// 個人の作業記録（Git の外）の読み書きです。置き場は <c>&lt;プロジェクト&gt;/UserSettings/Omni/AiConversion/&lt;sourceGuid&gt;/</c>。
    /// 読み込みは、ファイルが無い・壊れている・形式が違うときに null を返し、例外を投げません。書き込みは一時ファイルへ書いてから置き換えます。
    /// プロジェクトの場所はコンストラクタで差し替えられます（テスト用）。
    /// </summary>
    public sealed class OmniAiConversionStore
    {
        public const string RelativeBaseDirectory = "UserSettings/Omni/AiConversion";
        public const string RequestFileName = "request.json";
        public const string JudgeFileName = "judge.json";
        public const string ResultFileName = "result.json";

        private static OmniAiConversionStore s_Default;

        private readonly string m_ProjectRoot;

        public OmniAiConversionStore(string projectRoot)
        {
            if (string.IsNullOrEmpty(projectRoot)) throw new ArgumentException("projectRoot is empty.", nameof(projectRoot));
            m_ProjectRoot = Path.GetFullPath(projectRoot);
        }

        /// <summary>このプロジェクトの記録。最初の参照は main thread で行う（Application.dataPath を使うため）。</summary>
        public static OmniAiConversionStore Default
        {
            get
            {
                if (s_Default == null) s_Default = new OmniAiConversionStore(DetectProjectRoot());
                return s_Default;
            }
        }

        public static string DetectProjectRoot() => Directory.GetParent(Application.dataPath).FullName;

        public string ProjectRoot => m_ProjectRoot;

        // ── パス ────────────────────────────────────────────────────

        /// <summary>sourceGuid として使える文字列か（32 桁の 16 進）。パスの組み立てに使うので、それ以外は拒否する。</summary>
        public static bool IsValidGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid) || guid.Length != 32) return false;
            foreach (char c in guid)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }

            return true;
        }

        public string DirectoryFor(string guid)
        {
            RequireGuid(guid);
            return Path.Combine(m_ProjectRoot, "UserSettings", "Omni", "AiConversion", guid.ToLowerInvariant());
        }

        public string RequestPath(string guid) => Path.Combine(DirectoryFor(guid), RequestFileName);
        public string JudgePath(string guid) => Path.Combine(DirectoryFor(guid), JudgeFileName);
        public string ResultPath(string guid) => Path.Combine(DirectoryFor(guid), ResultFileName);
        public string SnapshotDirectory(string guid, int attempt) => Path.Combine(DirectoryFor(guid), "snapshots", attempt.ToString());

        /// <summary>エージェントへ渡す結果 JSON の書き先（プロジェクト相対、/ 区切り）。</summary>
        public static string ResultRelativePath(string guid)
        {
            RequireGuid(guid);
            return RelativeBaseDirectory + "/" + guid.ToLowerInvariant() + "/" + ResultFileName;
        }

        /// <summary>プロジェクト相対パスの絶対パス。安全でないパス（絶対、<c>..</c> を含む）は null。</summary>
        public string ToAbsolute(string projectRelativePath)
        {
            if (!OmniAiPathRules.IsSafeProjectRelative(projectRelativePath, out _)) return null;
            return Path.GetFullPath(Path.Combine(m_ProjectRoot, OmniAiPathRules.Normalize(projectRelativePath)));
        }

        // ── 依頼・判定・結果 ─────────────────────────────────────────

        public OmniAiRequest LoadRequest(string guid)
        {
            OmniAiRequest request = LoadJson<OmniAiRequest>(SafePath(guid, RequestFileName));
            if (request == null || request.schema != OmniAiRequest.SchemaId) return null;
            request.watchedPaths = request.watchedPaths ?? new List<string>();
            return request;
        }

        public bool SaveRequest(string guid, OmniAiRequest request) => SaveJson(SafePath(guid, RequestFileName), request);

        public OmniJudgeReport LoadJudge(string guid)
        {
            OmniJudgeReport report = LoadJson<OmniJudgeReport>(SafePath(guid, JudgeFileName));
            if (report == null || report.schema != OmniJudgeReport.SchemaId) return null;
            return report;
        }

        public bool SaveJudge(string guid, OmniJudgeReport report) => SaveJson(SafePath(guid, JudgeFileName), report);

        public OmniAiConversionResult LoadResult(string guid)
        {
            return TryReadResult(guid, out OmniAiConversionResult result, out _) &&
                result.schema == OmniAiConversionResult.SchemaId ? result : null;
        }

        // ファイルがまだ無い場合は、復元時にエラーを出さず返事を待てるようにする。
        internal bool TryReadResult(string guid, out OmniAiConversionResult result, out string error)
        {
            result = null;
            error = null;
            string path = SafePath(guid, ResultFileName);
            if (path == null) return false;
            try
            {
                string json = File.ReadAllText(FileSystemPath(path), Encoding.UTF8);
                if (json.Length > OmniAiConversionResult.MaxJsonChars)
                {
                    error = OmniL10n.Tr("result.json is too large (limit {0} characters).", OmniAiConversionResult.MaxJsonChars);
                    return false;
                }
                return OmniAiConversionResult.TryParse(json, out result, out error);
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (Exception exception)
            {
                error = OmniL10n.Tr("Could not read result.json: {0}", exception.Message);
                return false;
            }
        }

        /// <summary>結果 JSON を保存します（チャットの貼り付けを取り込むとき）。</summary>
        public bool SaveResult(string guid, OmniAiConversionResult result) => SaveJson(SafePath(guid, ResultFileName), result);

        /// <summary>結果 JSON の最終更新時刻（UTC）。ファイルが無ければ null。</summary>
        public DateTime? ResultLastWriteUtc(string guid)
        {
            try
            {
                string path = FileSystemPath(SafePath(guid, ResultFileName));
                return path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 現在の結果 JSON を <c>result.&lt;attempt&gt;.json</c> へ移し、新しい依頼の結果を検出できるようにします。
        /// 結果が無ければ何もしない。移せたら true。
        /// </summary>
        public bool ArchiveResult(string guid, int attempt)
        {
            try
            {
                string path = FileSystemPath(SafePath(guid, ResultFileName));
                if (path == null || !File.Exists(path)) return false;
                string archived = Path.Combine(Path.GetDirectoryName(path), "result." + attempt + ".json");
                if (File.Exists(archived)) File.Delete(archived);
                File.Move(path, archived);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ── 退避と戻し ──────────────────────────────────────────────

        /// <summary>退避の一覧を読む。無い・壊れているときは null。</summary>
        public OmniAiSnapshotManifest LoadManifest(string guid, int attempt)
        {
            string path = SnapshotPath(guid, attempt, "manifest.json");
            OmniAiSnapshotManifest manifest = LoadJson<OmniAiSnapshotManifest>(path);
            if (manifest == null || manifest.schema != OmniAiSnapshotManifest.SchemaId) return null;
            manifest.files = manifest.files ?? new List<OmniAiSnapshotEntry>();
            manifest.afterAi = manifest.afterAi ?? new List<OmniAiSnapshotEntry>();
            return manifest;
        }

        /// <summary>退避を作る。失敗は null（<see cref="TryCreateSnapshot"/> で理由が分かる）。</summary>
        public OmniAiSnapshotManifest CreateSnapshot(string guid, int attempt, IEnumerable<string> projectRelativePaths)
        {
            return TryCreateSnapshot(guid, attempt, projectRelativePaths, out OmniAiSnapshotManifest manifest, out _)
                ? manifest
                : null;
        }

        /// <summary>
        /// 依頼時のファイルを <c>snapshots/&lt;attempt&gt;/files/&lt;相対パス&gt;</c> へ写し、manifest（パスとハッシュ。無いファイルは "absent"）を書く。
        /// 同じ attempt の退避があれば作り直す。安全でないパスが 1 つでもあれば何も作らない。
        /// </summary>
        public bool TryCreateSnapshot(string guid, int attempt, IEnumerable<string> projectRelativePaths,
            out OmniAiSnapshotManifest manifest, out string error)
        {
            manifest = null;
            error = null;
            try
            {
                var paths = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (projectRelativePaths != null)
                {
                    foreach (string raw in projectRelativePaths)
                    {
                        if (!OmniAiPathRules.IsSafeProjectRelative(raw, out string problem))
                        {
                            error = OmniL10n.Tr("Cannot back up \"{0}\": {1}", raw ?? string.Empty, problem);
                            return false;
                        }

                        string normalized = OmniAiPathRules.Normalize(raw);
                        if (seen.Add(normalized)) paths.Add(normalized);
                    }
                }

                string snapshotDirectory = SnapshotDirectory(guid, attempt);
                string filesDirectory = Path.Combine(snapshotDirectory, "files");
                if (Directory.Exists(FileSystemPath(snapshotDirectory))) Directory.Delete(FileSystemPath(snapshotDirectory), true);
                Directory.CreateDirectory(FileSystemPath(filesDirectory));

                var created = new OmniAiSnapshotManifest
                {
                    attempt = attempt,
                    createdUtc = DateTime.UtcNow.ToString("o"),
                };
                foreach (string path in paths)
                {
                    string absolute = ToAbsolute(path);
                    var entry = new OmniAiSnapshotEntry { path = path };
                    if (File.Exists(FileSystemPath(absolute)))
                    {
                        byte[] bytes = File.ReadAllBytes(FileSystemPath(absolute));
                        entry.sha256 = Sha256Hex(bytes);
                        WriteAllBytesAtomic(Path.Combine(filesDirectory, path.Replace('/', Path.DirectorySeparatorChar)), bytes);
                    }
                    else
                    {
                        entry.sha256 = OmniAiSnapshotManifest.Absent;
                    }

                    created.files.Add(entry);
                }

                if (!SaveJson(Path.Combine(snapshotDirectory, "manifest.json"), created))
                {
                    error = OmniL10n.Tr("Could not write the backup list.");
                    return false;
                }

                manifest = created;
                return true;
            }
            catch (Exception exception)
            {
                error = OmniL10n.Tr("Could not back up the files: {0}", exception.Message);
                return false;
            }
        }

        /// <summary>
        /// AI が作業を終えた時点の各ファイルのハッシュを記録します（退避した各ファイルと <paramref name="extraPaths"/>）。
        /// 以後、<see cref="DescribeRestore"/> が「AI の後に人が直した」ファイルを検出できます。結果の取り込み時と、最初の再判定で呼びます。
        /// 既に記録済みなら上書きしません（<paramref name="overwrite"/> が true のときを除く）。
        /// </summary>
        public bool RecordAiOutput(string guid, int attempt, IEnumerable<string> extraPaths = null, bool overwrite = false)
        {
            try
            {
                OmniAiSnapshotManifest manifest = LoadManifest(guid, attempt);
                if (manifest == null) return false;
                if (manifest.afterAiRecorded && !overwrite) return true;

                var paths = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (OmniAiSnapshotEntry entry in manifest.files)
                    if (seen.Add(entry.path)) paths.Add(entry.path);
                if (extraPaths != null)
                {
                    foreach (string raw in extraPaths)
                    {
                        if (!OmniAiPathRules.IsSafeProjectRelative(raw, out _)) continue;
                        string normalized = OmniAiPathRules.Normalize(raw);
                        if (seen.Add(normalized)) paths.Add(normalized);
                    }
                }

                manifest.afterAi = new List<OmniAiSnapshotEntry>();
                foreach (string path in paths)
                    manifest.afterAi.Add(new OmniAiSnapshotEntry { path = path, sha256 = HashOf(ToAbsolute(path)) });
                manifest.afterAiRecorded = true;
                return SaveJson(SnapshotPath(guid, attempt, "manifest.json"), manifest);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 退避と今のファイルを比べ、ファイルごとの戻し方を説明します。退避が無ければ null。
        /// <paramref name="extraPaths"/> は退避に無いが AI が作った可能性のあるファイル（結果 JSON の modifiedFiles）。
        /// </summary>
        public IReadOnlyList<OmniAiRestoreItem> DescribeRestore(string guid, int attempt, IEnumerable<string> extraPaths = null)
        {
            OmniAiSnapshotManifest manifest = LoadManifest(guid, attempt);
            if (manifest == null) return null;

            var afterAi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (OmniAiSnapshotEntry entry in manifest.afterAi)
                if (entry != null && !string.IsNullOrEmpty(entry.path)) afterAi[OmniAiPathRules.Normalize(entry.path)] = entry.sha256;

            var originals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (OmniAiSnapshotEntry entry in manifest.files)
            {
                if (entry == null || string.IsNullOrEmpty(entry.path)) continue;
                string normalized = OmniAiPathRules.Normalize(entry.path);
                if (originals.ContainsKey(normalized)) continue;
                originals[normalized] = entry.sha256 ?? OmniAiSnapshotManifest.Absent;
                order.Add(normalized);
            }

            if (extraPaths != null)
            {
                foreach (string raw in extraPaths)
                {
                    if (!OmniAiPathRules.IsSafeProjectRelative(raw, out _)) continue;
                    string normalized = OmniAiPathRules.Normalize(raw);
                    if (originals.ContainsKey(normalized)) continue;
                    originals[normalized] = OmniAiSnapshotManifest.Absent;
                    order.Add(normalized);
                }
            }

            var items = new List<OmniAiRestoreItem>();
            foreach (string path in order)
            {
                string original = originals[path];
                string current = HashOf(ToAbsolute(path));
                bool existedBefore = original != OmniAiSnapshotManifest.Absent;
                bool existsNow = current != OmniAiSnapshotManifest.Absent;

                OmniAiRestoreChange change;
                if (!existedBefore) change = existsNow ? OmniAiRestoreChange.Created : OmniAiRestoreChange.Unchanged;
                else if (!existsNow) change = OmniAiRestoreChange.Deleted;
                else change = string.Equals(original, current, StringComparison.OrdinalIgnoreCase)
                    ? OmniAiRestoreChange.Unchanged
                    : OmniAiRestoreChange.Modified;

                bool afterKnown = manifest.afterAiRecorded && afterAi.ContainsKey(path);
                items.Add(new OmniAiRestoreItem
                {
                    Path = path,
                    Change = change,
                    AfterAiKnown = afterKnown,
                    HumanEditedAfterAi = afterKnown &&
                        !string.Equals(afterAi[path] ?? OmniAiSnapshotManifest.Absent, current, StringComparison.OrdinalIgnoreCase),
                });
            }

            return items;
        }

        /// <summary>
        /// 退避から戻します。変更・削除されたファイルは元の内容を書き戻し、AI が作ったファイルは
        /// <paramref name="moveToTrash"/>（既定は <see cref="AssetDatabase.MoveAssetToTrash"/>）で Unity のごみ箱へ移します。
        /// <paramref name="onlyPaths"/> が null なら変更のあるファイルすべて。書き戻した後は、呼び出し側で <c>AssetDatabase.Refresh</c> または各 <c>ImportAsset</c> が要ります。
        /// </summary>
        public OmniAiRestoreReport Restore(string guid, int attempt, IEnumerable<string> onlyPaths = null,
            IEnumerable<string> extraPaths = null, Func<string, bool> moveToTrash = null)
        {
            var report = new OmniAiRestoreReport();
            IReadOnlyList<OmniAiRestoreItem> items = DescribeRestore(guid, attempt, extraPaths);
            if (items == null)
            {
                report.Failed.Add(OmniL10n.Tr("No backup exists for attempt {0}.", attempt));
                return report;
            }

            HashSet<string> filter = null;
            if (onlyPaths != null)
            {
                filter = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in onlyPaths) filter.Add(OmniAiPathRules.Normalize(path));
            }

            Func<string, bool> trash = moveToTrash ?? AssetDatabase.MoveAssetToTrash;
            string filesDirectory = Path.Combine(SnapshotDirectory(guid, attempt), "files");
            foreach (OmniAiRestoreItem item in items)
            {
                if (item.Change == OmniAiRestoreChange.Unchanged) continue;
                if (filter != null && !filter.Contains(item.Path)) continue;

                try
                {
                    if (item.Change == OmniAiRestoreChange.Created)
                    {
                        // AI が作ったファイルは、AI に見せてよい場所のものだけごみ箱へ移す（想定外のパスを消さない）。
                        if (!OmniAiPromptBuilder.IsAiVisible(item.Path))
                        {
                            report.Failed.Add(item.Path);
                            continue;
                        }

                        if (trash(item.Path)) report.Trashed.Add(item.Path);
                        else report.Failed.Add(item.Path);
                        continue;
                    }

                    string copy = FileSystemPath(Path.Combine(filesDirectory, item.Path.Replace('/', Path.DirectorySeparatorChar)));
                    if (!File.Exists(copy))
                    {
                        report.Failed.Add(item.Path);
                        continue;
                    }

                    WriteAllBytesAtomic(ToAbsolute(item.Path), File.ReadAllBytes(copy));
                    report.Restored.Add(item.Path);
                }
                catch (Exception)
                {
                    report.Failed.Add(item.Path);
                }
            }

            return report;
        }

        // ── 共通の入出力 ─────────────────────────────────────────────

        /// <summary>内容の SHA-256（小文字の 16 進）。</summary>
        public static string Sha256Hex(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes ?? Array.Empty<byte>());
                var builder = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) builder.Append(b.ToString("x2"));
                return builder.ToString();
            }
        }

        private static string HashOf(string absolutePath)
        {
            absolutePath = FileSystemPath(absolutePath);
            if (absolutePath == null || !File.Exists(absolutePath)) return OmniAiSnapshotManifest.Absent;
            return Sha256Hex(File.ReadAllBytes(absolutePath));
        }

        /// <summary>一時ファイルへ書いてから置き換える（書きかけのファイルを残さない）。フォルダが無ければ作る。</summary>
        internal static void WriteAllBytesAtomic(string path, byte[] bytes)
        {
            path = FileSystemPath(path);
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try { File.Delete(temp); } catch (Exception) { /* 後始末の失敗で、元の書込例外を隠さない。 */ }
                }
            }
        }

        private static bool SaveJson(string path, object value)
        {
            if (path == null || value == null) return false;
            try
            {
                string json = JsonUtility.ToJson(value, true);
                WriteAllBytesAtomic(path, new UTF8Encoding(false).GetBytes(json));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static T LoadJson<T>(string path) where T : class
        {
            if (path == null) return null;
            try
            {
                path = FileSystemPath(path);
                if (!File.Exists(path)) return null;
                string text = File.ReadAllText(path, new UTF8Encoding(false));
                if (string.IsNullOrWhiteSpace(text)) return null;
                return JsonUtility.FromJson<T>(text);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private string SafePath(string guid, string fileName) => IsValidGuid(guid) ? Path.Combine(DirectoryFor(guid), fileName) : null;

        /// <summary>
        /// Windowsの退避階層とatomic一時名がMAX_PATHを超えても、同じ保存形式で読み書きする。
        /// 公開するプロジェクト相対パスやGUID別の配置は変更せず、検証済みパスのファイルI/O境界だけで拡張する。
        /// </summary>
        private static string FileSystemPath(string path)
        {
            if (path == null || Path.DirectorySeparatorChar != '\\' || path.StartsWith(@"\\?\", StringComparison.Ordinal))
                return path;
            string absolute = Path.GetFullPath(path);
            return absolute.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + absolute.Substring(2)
                : @"\\?\" + absolute;
        }

        private string SnapshotPath(string guid, int attempt, string fileName) =>
            IsValidGuid(guid) ? Path.Combine(SnapshotDirectory(guid, attempt), fileName) : null;

        private static void RequireGuid(string guid)
        {
            if (!IsValidGuid(guid)) throw new ArgumentException("sourceGuid must be 32 hex characters.", nameof(guid));
        }
    }
}
