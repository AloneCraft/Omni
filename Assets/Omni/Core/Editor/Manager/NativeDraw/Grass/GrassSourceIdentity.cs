using System;
using System.Collections.Generic;
using System.Linq;

namespace Omni.NativeDraw.Generation
{
    // Identifies source bytes only. The caller must independently verify the Unity/URP environment.
    public static class GrassSourceIdentity
    {
        public static void Validate(
            string assetRoot,
            string profile,
            IReadOnlyDictionary<string, string> expected,
            IReadOnlyDictionary<string, byte[]> actual,
            GrassIndirectPlan.Manifest installed = null)
        {
            if (string.IsNullOrWhiteSpace(assetRoot) || string.IsNullOrWhiteSpace(profile) ||
                expected == null || expected.Count == 0 || actual == null)
                throw new ArgumentException("Grass source identity is incomplete.");

            var expectedPaths = new HashSet<string>(expected.Keys, StringComparer.Ordinal);
            if (actual.Count != expectedPaths.Count || actual.Keys.Any(path => !expectedPaths.Contains(path)))
                throw new InvalidOperationException("Grass source file inventory differs from the selected profile.");

            GrassIndirectPlan.Manifest verified = null;
            if (installed != null)
            {
                verified = GrassIndirectPlan.FromManifest(installed).Data;
                if (!verified.Applied || verified.SourceProfile != profile)
                    throw new InvalidOperationException("Grass installation does not match the selected source profile.");
                string identity = string.Join("\n", expected.OrderBy(x => x.Key, StringComparer.Ordinal)
                    .Select(x => x.Key + ":" + x.Value));
                string prefix = assetRoot.TrimEnd('/') + "/";
                // 別配置や異なる fingerprint の manifest を現在の source と誤認しない。
                if (verified.SourceIdentity != identity || !verified.Changes.Any(item =>
                    item.Existed && item.Path.StartsWith(prefix, StringComparison.Ordinal) &&
                    expected.ContainsKey(item.Path.Substring(prefix.Length))))
                    throw new InvalidOperationException("Grass installation does not belong to this source root and identity.");
            }

            foreach (var entry in expected)
            {
                if (!actual.TryGetValue(entry.Key, out var bytes) || bytes == null)
                    throw new InvalidOperationException("Grass source file is missing: " + entry.Key);
                string hash = GrassIndirectPlan.Hash(bytes);
                string path = assetRoot.TrimEnd('/') + "/" + entry.Key;
                var change = verified?.Changes.SingleOrDefault(item =>
                    string.Equals(item.Path, path, StringComparison.Ordinal));
                // 導入済みの変更箇所は、元の内容へ部分復元された状態も不整合として拒否する。
                bool matches = change == null
                    ? hash == entry.Value
                    : change.Existed && change.OriginalSha256 == entry.Value && change.GeneratedSha256 == hash;
                if (!matches)
                    throw new InvalidOperationException("Grass source content differs from the selected profile: " + entry.Key);
            }
        }
    }
}
