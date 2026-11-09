using System;
using System.Collections.Generic;
using UnityEditor.PackageManager;
using UnityEditorInternal;
using UnityEngine;

namespace Omni.VersionedConversion
{
    /// <summary>URP 固有の型へ参照せず、Package Manager の解決結果を記録します。</summary>
    public static class UnityPackageObservation
    {
        public sealed class ObservedPackage
        {
            public PackageIdentity Identity { get; internal set; }
            public string ResolvedPath { get; internal set; }
            public string Source { get; internal set; }
        }

        /// <summary>呼出し元は対象パッケージの安定した共有読み取りを確保してください。</summary>
        public static bool TryObserve(IEnumerable<string> requiredNames, out string editorVersion,
            out string editorRevision, out IReadOnlyList<ObservedPackage> observed, out string reason)
        {
            editorVersion = Application.unityVersion;
            editorRevision = null;
            observed = null;
            reason = null;
            if (!VersionedConverterSelection.TryGetFolderName(editorVersion, out _))
            {
                reason = "Unsupported or unknown Unity Editor version: " + (editorVersion ?? "<missing>");
                return false;
            }
            if (requiredNames == null) { reason = "Required package names are missing."; return false; }
            try
            {
                if (!VersionedConverterSelection.TryGetEditorRevision(editorVersion,
                        InternalEditorUtility.GetFullUnityVersion(), out editorRevision))
                    throw new InvalidOperationException("Editor revision is missing or invalid.");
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
                        Identity = new PackageIdentity(name, package.version, PackageContentDigest.Compute(package.resolvedPath)),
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
    }
}
