using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Omni.NativeDraw.Generation
{
    // Configuration must name independently qualified environments; version labels alone do not prove package contents.
    public static class GrassEnvironmentSelection
    {
        public sealed class Profile
        {
            public string Id;
            public string EditorVersion;
            public string EditorFullVersion;
            public string UrpVersion;
            public string UrpContentSha256;
            public bool Qualified;
        }

        /// <summary>Editor 実体の完全版が、検証済みプロファイルの revision と一致することを確認する。</summary>
        public static void RequireFullEditorVersion(Profile profile, string fullEditorVersion)
        {
            if (profile == null || !profile.Qualified || string.IsNullOrWhiteSpace(profile.EditorVersion) ||
                string.IsNullOrWhiteSpace(profile.EditorFullVersion) || string.IsNullOrWhiteSpace(fullEditorVersion) ||
                !profile.EditorFullVersion.Contains(profile.EditorVersion) ||
                !Regex.IsMatch(profile.EditorFullVersion, @"(?<![0-9a-fA-F])[0-9a-fA-F]{12}(?![0-9a-fA-F])") ||
                !string.Equals(profile.EditorFullVersion, fullEditorVersion, StringComparison.Ordinal))
                throw new InvalidOperationException("No qualified Grass adapter matches the full Editor version and revision.");
        }

        public static Profile Select(IEnumerable<Profile> profiles, string editorVersion,
            string urpVersion, string urpContentSha256) =>
            SelectCore(profiles, editorVersion, urpVersion, urpContentSha256, null, false);

        /// <summary>完全版を含む実 Editor 環境から、該当する認証済みプロファイルを一意に選択する。</summary>
        public static Profile SelectForEditor(IEnumerable<Profile> profiles, string editorVersion,
            string fullEditorVersion, string urpVersion, string urpContentSha256)
        {
            if (string.IsNullOrWhiteSpace(fullEditorVersion))
                throw new InvalidOperationException("Grass full Editor version is missing.");
            return SelectCore(profiles, editorVersion, urpVersion, urpContentSha256, fullEditorVersion, true);
        }

        private static Profile SelectCore(IEnumerable<Profile> profiles, string editorVersion,
            string urpVersion, string urpContentSha256, string fullEditorVersion, bool requireFullVersion)
        {
            if (profiles == null) throw new ArgumentNullException(nameof(profiles));
            if (string.IsNullOrWhiteSpace(editorVersion) || string.IsNullOrWhiteSpace(urpVersion) ||
                !IsSha256(urpContentSha256))
                throw new InvalidOperationException("Grass environment identity is incomplete.");
            Profile selected = null;
            foreach (var profile in profiles)
            {
                if (profile == null || string.IsNullOrWhiteSpace(profile.Id) ||
                    string.IsNullOrWhiteSpace(profile.EditorVersion) || string.IsNullOrWhiteSpace(profile.UrpVersion) ||
                    !IsSha256(profile.UrpContentSha256))
                    throw new InvalidOperationException("Grass environment profile is invalid.");
                if (!profile.Qualified ||
                    !string.Equals(profile.EditorVersion, editorVersion, StringComparison.Ordinal) ||
                    !string.Equals(profile.UrpVersion, urpVersion, StringComparison.Ordinal) ||
                    !string.Equals(profile.UrpContentSha256, urpContentSha256, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (requireFullVersion)
                {
                    if (!string.Equals(profile.EditorFullVersion, fullEditorVersion, StringComparison.Ordinal)) continue;
                    RequireFullEditorVersion(profile, fullEditorVersion);
                }
                if (selected != null)
                    throw new InvalidOperationException("More than one Grass adapter matches the actual environment.");
                selected = profile;
            }
            return selected ?? throw new InvalidOperationException("No qualified Grass adapter matches the actual environment.");
        }

        private static bool IsSha256(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (char c in value)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    return false;
            return true;
        }
    }
}
