using System;
using System.Collections.Generic;
using Omni.NativeDraw.Generation;
using UnityEditor.PackageManager;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    internal static class GrassUnityEnvironment
    {
        internal sealed class Observation
        {
            internal string EditorVersion;
            internal string FullEditorVersion;
            internal string UrpVersion;
            internal string UrpPath;
            internal string UrpSource;
            internal string UrpContentSha256;
            internal GrassEnvironmentSelection.Profile Profile;
        }

        // This scans files synchronously. Call only during explicit preparation with a stable shared-read package lease.
        // No name-only lookup is used: the package must own the URP assembly currently loaded by Unity.
        internal static Observation Resolve(IEnumerable<GrassEnvironmentSelection.Profile> profiles)
        {
            var result = Observe();
            result.Profile = GrassEnvironmentSelection.SelectForEditor(profiles, result.EditorVersion,
                result.FullEditorVersion, result.UrpVersion, result.UrpContentSha256);
            return result;
        }

        internal static Observation Observe()
        {
            PackageInfo package = PackageInfo.FindForAssembly(typeof(UniversalRenderPipeline).Assembly);
            if (package == null || package.name != "com.unity.render-pipelines.universal" ||
                string.IsNullOrWhiteSpace(package.version) || string.IsNullOrWhiteSpace(package.resolvedPath))
                throw new InvalidOperationException("The loaded URP assembly has no resolvable package identity.");
            var result = new Observation {
                EditorVersion = Application.unityVersion,
                FullEditorVersion = InternalEditorUtility.GetFullUnityVersion(),
                UrpVersion = package.version,
                UrpPath = package.resolvedPath,
                UrpSource = package.source.ToString(),
                UrpContentSha256 = GrassPackageDigest.Compute(package.resolvedPath)
            };
            return result;
        }

        internal static void RequireSame(Observation expected, Observation current)
        {
            if (expected == null || current == null || string.IsNullOrEmpty(expected.EditorVersion) ||
                string.IsNullOrWhiteSpace(expected.FullEditorVersion) ||
                string.IsNullOrEmpty(expected.UrpVersion) || string.IsNullOrEmpty(expected.UrpContentSha256) ||
                !string.Equals(expected.EditorVersion, current.EditorVersion, StringComparison.Ordinal) ||
                !string.Equals(expected.FullEditorVersion, current.FullEditorVersion, StringComparison.Ordinal) ||
                !string.Equals(expected.UrpVersion, current.UrpVersion, StringComparison.Ordinal) ||
                !string.Equals(expected.UrpContentSha256, current.UrpContentSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass environment changed since planning.");
        }
    }
}
