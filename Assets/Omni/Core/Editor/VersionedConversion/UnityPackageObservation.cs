using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditorInternal;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Omni.VersionedConversion
{
    /// <summary>URP 固有の型へ参照せず、Package Manager の解決結果を記録します。</summary>
    public static class UnityPackageObservation
    {
        private static readonly Dictionary<string, CachedDigest> Digests =
            new Dictionary<string, CachedDigest>(StringComparer.Ordinal);

        static UnityPackageObservation()
        {
            Events.registeredPackages += _ => ClearCache();
            AssemblyReloadEvents.beforeAssemblyReload += ClearCache;
            EditorApplication.quitting += ClearCache;
        }

        public sealed class ObservedPackage
        {
            public PackageIdentity Identity { get; internal set; }
            public string ResolvedPath { get; internal set; }
            public string Source { get; internal set; }
        }

        /// <summary>適用直前と検証記録の作成時に、解決済み実体を再ハッシュします。</summary>
        public static bool TryObserve(IEnumerable<string> requiredNames, out string editorVersion,
            out string editorRevision, out IReadOnlyList<ObservedPackage> observed, out string reason) =>
            TryObserve(requiredNames, refresh: true, out editorVersion, out editorRevision, out observed, out reason);

        /// <summary>候補表示用。依存の登録や監視中の内容が変わるまでハッシュを再利用します。</summary>
        public static bool TryObserveCached(IEnumerable<string> requiredNames, out string editorVersion,
            out string editorRevision, out IReadOnlyList<ObservedPackage> observed, out string reason) =>
            TryObserve(requiredNames, refresh: false, out editorVersion, out editorRevision, out observed, out reason);

        private static bool TryObserve(IEnumerable<string> requiredNames, bool refresh, out string editorVersion,
            out string editorRevision, out IReadOnlyList<ObservedPackage> observed, out string reason)
        {
            editorVersion = Application.unityVersion;
            editorRevision = null;
            observed = null;
            reason = null;
            if (!UrpProfileVersion.TryParseId(editorVersion + "-URP0.0.0", out _, out _))
            {
                reason = "Unsupported or unknown Unity Editor version: " + (editorVersion ?? "<missing>");
                return false;
            }
            if (requiredNames == null) { reason = "Required package names are missing."; return false; }
            try
            {
                string fullVersion = InternalEditorUtility.GetFullUnityVersion();
                Match revision = Regex.Match(fullVersion ?? "", @"\A" + Regex.Escape(editorVersion) + @" \(([0-9a-fA-F]{12})\)\z");
                if (!revision.Success)
                    throw new InvalidOperationException("Editor revision is missing or invalid.");
                editorRevision = revision.Groups[1].Value.ToLowerInvariant();
                var available = new Dictionary<string, PackageInfo>(StringComparer.Ordinal);
                foreach (PackageInfo package in PackageInfo.GetAllRegisteredPackages())
                {
                    if (package == null || string.IsNullOrWhiteSpace(package.name) || available.ContainsKey(package.name))
                        throw new InvalidOperationException("Registered packages contain an invalid or duplicate name.");
                    available.Add(package.name, package);
                }
                var names = new HashSet<string>(StringComparer.Ordinal);
                var result = new List<ObservedPackage>();
                foreach (string name in requiredNames)
                {
                    if (string.IsNullOrWhiteSpace(name) || !names.Add(name))
                        throw new InvalidOperationException("Required package names contain an invalid or duplicate entry.");
                    if (!available.TryGetValue(name, out PackageInfo package) ||
                        string.IsNullOrWhiteSpace(package.version) || string.IsNullOrWhiteSpace(package.resolvedPath))
                        throw new InvalidOperationException("Resolved package is missing or incomplete: " + name);
                    result.Add(new ObservedPackage {
                        Identity = new PackageIdentity(name, package.version, ObserveDigest(package, refresh)),
                        ResolvedPath = package.resolvedPath,
                        Source = package.source.ToString()
                    });
                }
                observed = result.AsReadOnly();
                return true;
            }
            catch (Exception error)
            {
                reason = "Package observation failed (" + error.GetType().Name + "): " + error.Message;
                return false;
            }
        }

        private static void ClearCache()
        {
            foreach (var entry in Digests.Values) entry.Dispose();
            Digests.Clear();
        }

        internal static void InvalidateImportedPackages(string[] paths)
        {
            if (Digests.Count == 0) return;
            const string prefix = "Packages/";
            foreach (string path in paths)
            {
                if (!path.StartsWith(prefix, StringComparison.Ordinal)) continue;
                int separator = path.IndexOf('/', prefix.Length);
                string name = separator < 0 ? path.Substring(prefix.Length) :
                    path.Substring(prefix.Length, separator - prefix.Length);
                if (!Digests.TryGetValue(name, out var entry)) continue;
                entry.Dispose();
                Digests.Remove(name);
            }
        }

        private static string ObserveDigest(PackageInfo package, bool refresh)
        {
            if (Digests.TryGetValue(package.name, out var cached) && !cached.CanReuseWatcher(package))
            {
                cached.Dispose();
                Digests.Remove(package.name);
                cached = null;
            }
            if (cached == null)
            {
                try
                {
                    cached = new CachedDigest(package);
                    Digests.Add(package.name, cached);
                }
                catch (Exception error) when (error is IOException || error is PlatformNotSupportedException ||
                    error is UnauthorizedAccessException || error is ArgumentException)
                {
                    return PackageContentDigest.Compute(package.resolvedPath);
                }
            }
            return cached.GetHash(refresh);
        }

        private sealed class CachedDigest : IDisposable
        {
            private readonly FileSystemWatcher watcher;
            private readonly string version;
            private readonly PackageSource source;
            private readonly string path;
            private readonly DateTime watchedRootCreation;
            private int changed;
            private int monitoringFailed;
            private int measuredChange;
            private (DateTime created, DateTime modified) measuredRoot;
            private string hash;

            internal CachedDigest(PackageInfo package)
            {
                version = package.version;
                source = package.source;
                path = package.resolvedPath;
                watchedRootCreation = Directory.GetCreationTimeUtc(path);
                watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite |
                        NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.Attributes
                };
                try
                {
                    watcher.Changed += (_, __) => Interlocked.Increment(ref changed);
                    watcher.Created += (_, __) => Interlocked.Increment(ref changed);
                    watcher.Deleted += (_, __) => Interlocked.Increment(ref changed);
                    watcher.Renamed += (_, __) => Interlocked.Increment(ref changed);
                    watcher.Error += (_, __) => Interlocked.Exchange(ref monitoringFailed, 1);
                    watcher.EnableRaisingEvents = true;
                }
                catch
                {
                    watcher.Dispose();
                    throw;
                }
            }

            internal bool CanReuseWatcher(PackageInfo package) =>
                version == package.version && source == package.source && path == package.resolvedPath &&
                Volatile.Read(ref monitoringFailed) == 0 && Directory.Exists(path) &&
                Directory.GetCreationTimeUtc(path) == watchedRootCreation;

            internal string GetHash(bool refresh)
            {
                int generation = Volatile.Read(ref changed);
                var root = ReadRoot();
                if (!refresh && hash != null && generation == measuredChange && root == measuredRoot &&
                    Volatile.Read(ref monitoringFailed) == 0)
                    return hash;

                hash = null;
                string refreshed = PackageContentDigest.Compute(path);
                if (generation != Volatile.Read(ref changed) || root != ReadRoot())
                    throw new IOException("Package changed during observation: " + path);
                if (Volatile.Read(ref monitoringFailed) == 0)
                {
                    hash = refreshed;
                    measuredChange = generation;
                    measuredRoot = root;
                }
                return refreshed;
            }

            private (DateTime created, DateTime modified) ReadRoot() =>
                (Directory.GetCreationTimeUtc(path), Directory.GetLastWriteTimeUtc(path));

            public void Dispose() => watcher.Dispose();
        }
    }

    internal sealed class PackageObservationPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            UnityPackageObservation.InvalidateImportedPackages(imported);
            UnityPackageObservation.InvalidateImportedPackages(deleted);
            UnityPackageObservation.InvalidateImportedPackages(moved);
            UnityPackageObservation.InvalidateImportedPackages(movedFrom);
        }
    }
}
