using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Omni.VersionedConversion
{
    internal readonly struct UrpProfileVersion
    {
        private const string Number = "(0|[1-9][0-9]*)";
        private static readonly Regex ProfilePattern = new Regex(
            @"\A([0-9]{4})\." + Number + @"\." + Number + "([abfp])" + Number +
            "-URP" + Number + @"\." + Number + @"\." + Number +
            @"(-(?>[0-9A-Za-z-]+)(?:\.[0-9A-Za-z-]+)*)?(\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z",
            RegexOptions.CultureInvariant);

        private UrpProfileVersion(int major, int minor, int patch, int releaseOrder, int revision, bool preview)
        {
            Major = major; Minor = minor; Patch = patch; ReleaseOrder = releaseOrder; Revision = revision; Preview = preview;
        }

        public int Major { get; }
        public int Minor { get; }
        public int Patch { get; }
        public int ReleaseOrder { get; }
        public int Revision { get; }
        public bool Preview { get; }

        public bool SameSeries(UrpProfileVersion other) => Major == other.Major && Minor == other.Minor;
        public long PatchDistance(UrpProfileVersion other) => Math.Abs((long)Patch - other.Patch);
        public long RevisionDistance(UrpProfileVersion other) => Math.Abs((long)Revision - other.Revision);
        public bool IsNewer(UrpProfileVersion other) => (Patch, ReleaseOrder, Revision).CompareTo(
            (other.Patch, other.ReleaseOrder, other.Revision)) > 0;

        public static bool TryParseId(string id, out UrpProfileVersion unity, out UrpProfileVersion urp)
        {
            unity = default;
            urp = default;
            if (string.IsNullOrEmpty(id)) return false;
            Match match = ProfilePattern.Match(id);
            if (!match.Success) return false;
            var values = new int[9];
            foreach (int index in new[] { 1, 2, 3, 5, 6, 7, 8 })
            {
                if (!int.TryParse(match.Groups[index].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                        out values[index]))
                    return false;
            }
            int channel = "abfp".IndexOf(match.Groups[4].Value[0]);
            unity = new UrpProfileVersion(values[1], values[2], values[3], channel, values[5], channel < 2);
            urp = new UrpProfileVersion(values[6], values[7], values[8], 0, 0, match.Groups[9].Success);
            return true;
        }
    }

    [Serializable]
    public sealed class UrpProfileCompatibility
    {
        public const string Urp = "com.unity.render-pipelines.universal";
        public const string CoreRp = "com.unity.render-pipelines.core";
        public const string DigestSpecification = "package-tree-sha256-v1";

        [Serializable]
        public sealed class Dependency
        {
            public string name;
            public string version;
            public string contentSha256;
        }

        [Serializable]
        public sealed class Verification
        {
            public string unityVersion;
            public string unityRevision;
            public Dependency[] dependencies;
            public string converterResolvedHash;
            public string shadersResolvedHash;
            public string runtimeContract;
            public string injectionSha256;
            public int controllerInterfaceVersion;
            public string status;
            public string runId;
            // 正式全件受入を通過した Run の ID。描画確認だけの記録では空のままにする。
            public string formalAcceptanceRunId;
            public string[] testedCases;
            public string[] untestedCases;
            public string graphicsApi;
            public string gpu;
        }

        public int schemaVersion;
        public string profileId;
        public string unityVersion;
        public string converterManifest;
        public string shadersManifest;
        public string converterResolvedHash;
        public string shadersResolvedHash;
        public string dependencyHashSpecification;
        public Dependency[] dependencies;
        public string runtimeContract;
        public int controllerInterfaceVersion;
        public string[] requiredCapabilities;
        public string[] incompatibleFacts;
        public string[] features;
        public string injectionSha256;
        public string converterSettings;
        public string sourceCommit;
        public Verification[] verification;
    }

    public static class UrpProfileSelection
    {
        public enum Match { Unknown, Different, Matching }
        public enum Reason { ExactVerified, VerifiedHere, MatchingSources, SupportedDifference, VersionDistance, Detailed, Blocked }

        public sealed class Environment
        {
            public string UnityVersion;
            public string UnityRevision;
            public string RuntimeContract;
            public string InjectionSha256;
            public int ControllerInterfaceVersion;
            public IReadOnlyList<PackageIdentity> Packages;
            public IReadOnlyCollection<string> Capabilities;
            public IReadOnlyCollection<string> Facts;
        }

        public sealed class Candidate
        {
            public UrpProfileCompatibility Profile;
            public string ResolvedConverterHash;
            public string ResolvedShadersHash;
            public string IntegrityError;
            // 別環境との差分評価を行った呼び出し元の根拠。番号だけからは設定しません。
            public string DifferenceEvidence;
        }

        public sealed class RankedCandidate
        {
            internal (int, long, int, long, int, long, int, int) Distance;
            public Candidate Candidate { get; internal set; }
            public Reason RankReason { get; internal set; }
            public Match SourceMatch { get; internal set; }
            public bool VersionsMatch { get; internal set; }
            public string BlockingReason { get; internal set; }
            public UrpProfileCompatibility.Verification VerifiedHere { get; internal set; }
            public bool Selectable => RankReason != Reason.Blocked;
        }

        public static IReadOnlyList<RankedCandidate> Rank(IEnumerable<Candidate> candidates, Environment environment)
        {
            var packages = (environment.Packages ?? Array.Empty<PackageIdentity>()).Where(p => p != null)
                .ToLookup(p => p.Name, StringComparer.Ordinal);
            if (!packages.Contains(UrpProfileCompatibility.Urp)) return Array.Empty<RankedCandidate>();
            var items = candidates.ToArray();
            var duplicates = items.ToLookup(c => c?.Profile?.profileId, StringComparer.Ordinal);
            return items.Select(c => Evaluate(c, environment, packages, duplicates[c?.Profile?.profileId].Count() > 1))
                .OrderBy(c => c.RankReason).ThenBy(c => c.Distance)
                .ThenBy(c => c.Candidate?.Profile?.profileId, StringComparer.Ordinal).ToArray();
        }

        public static RankedCandidate SelectAutomatically(IReadOnlyList<RankedCandidate> ranked, string savedManualId)
        {
            if (!string.IsNullOrEmpty(savedManualId)) return null;
            var exact = ranked.Where(c => c.RankReason == Reason.ExactVerified).Take(2).ToArray();
            return exact.Length == 1 ? exact[0] : null;
        }

        public static bool HasFormalAcceptance(Candidate candidate, Environment environment)
        {
            var packages = (environment.Packages ?? Array.Empty<PackageIdentity>())
                .Where(package => package != null).ToLookup(package => package.Name, StringComparer.Ordinal);
            if (GetProblem(candidate, environment, packages, duplicate: false) != null)
                return false;

            UrpProfileCompatibility profile = candidate.Profile;
            return profile.unityVersion == environment.UnityVersion &&
                CompareDependencies(profile.dependencies, packages, out bool versionsMatch) == Match.Matching &&
                versionsMatch &&
                (profile.verification ?? Array.Empty<UrpProfileCompatibility.Verification>())
                    .Any(record => !string.IsNullOrWhiteSpace(record?.formalAcceptanceRunId) &&
                        IsVerifiedHere(record, profile, environment, packages));
        }

        private static RankedCandidate Evaluate(Candidate candidate, Environment environment,
            ILookup<string, PackageIdentity> packages, bool duplicate)
        {
            var result = new RankedCandidate { Candidate = candidate, RankReason = Reason.Blocked };
            UrpProfileCompatibility profile = candidate?.Profile;
            string problem = GetProblem(candidate, environment, packages, duplicate);
            if (problem != null)
            {
                result.BlockingReason = problem;
                return result;
            }

            PackageIdentity urp = packages[UrpProfileCompatibility.Urp].Single();
            var expectedUrp = profile.dependencies.Single(d => d.name == UrpProfileCompatibility.Urp);
            bool known = UrpProfileVersion.TryParseId(environment.UnityVersion + "-URP" + urp.Version,
                out var unity, out var urpVersion);
            UrpProfileVersion.TryParseId(profile.profileId, out var candidateUnity, out var candidateUrp);
            result.SourceMatch = CompareDependencies(profile.dependencies, packages, out bool dependencyVersionsMatch);
            bool unityMatches = profile.unityVersion == environment.UnityVersion;
            result.VersionsMatch = unityMatches && dependencyVersionsMatch;
            result.VerifiedHere = (profile.verification ?? Array.Empty<UrpProfileCompatibility.Verification>())
                .FirstOrDefault(v => IsVerifiedHere(v, profile, environment, packages));

            bool sameSeries = known && unity.SameSeries(candidateUnity) && urpVersion.SameSeries(candidateUrp) &&
                (unity.Preview || !candidateUnity.Preview) && (urpVersion.Preview || !candidateUrp.Preview);
            if (result.VerifiedHere != null)
                result.RankReason = result.VersionsMatch && result.SourceMatch == Match.Matching
                    ? Reason.ExactVerified : Reason.VerifiedHere;
            else if (!sameSeries) result.RankReason = Reason.Detailed;
            else if (result.SourceMatch == Match.Matching) result.RankReason = Reason.MatchingSources;
            else if (!string.IsNullOrWhiteSpace(candidate.DifferenceEvidence)) result.RankReason = Reason.SupportedDifference;
            else result.RankReason = Reason.VersionDistance;

            if (sameSeries)
                result.Distance = (expectedUrp.version == urp.Version ? 0 : 1, candidateUrp.PatchDistance(urpVersion),
                    unityMatches ? 0 : 1, candidateUnity.PatchDistance(unity),
                    Math.Abs(candidateUnity.ReleaseOrder - unity.ReleaseOrder), candidateUnity.RevisionDistance(unity),
                    candidateUrp.IsNewer(urpVersion) ? 1 : 0, candidateUnity.IsNewer(unity) ? 1 : 0);
            return result;
        }

        private static string GetProblem(Candidate candidate, Environment environment,
            ILookup<string, PackageIdentity> packages, bool duplicate)
        {
            UrpProfileCompatibility profile = candidate?.Profile;
            if (duplicate) return "Duplicate compatibility profile.";
            if (!string.IsNullOrEmpty(candidate?.IntegrityError)) return candidate.IntegrityError;
            if (profile == null || profile.schemaVersion != 1 ||
                !ValidDependencies(profile.dependencies) ||
                profile.dependencyHashSpecification != UrpProfileCompatibility.DigestSpecification ||
                !profile.dependencies.Any(d => d.name == UrpProfileCompatibility.CoreRp))
                return "Invalid compatibility manifest or dependency hash specification.";
            var urp = profile.dependencies.SingleOrDefault(d => d.name == UrpProfileCompatibility.Urp);
            if (urp == null || profile.profileId != profile.unityVersion + "-URP" + urp.version ||
                !UrpProfileVersion.TryParseId(profile.profileId, out _, out _) ||
                !UrpProfileManifestResolver.IsSha256(profile.converterResolvedHash) ||
                !UrpProfileManifestResolver.IsSha256(profile.shadersResolvedHash) ||
                !UrpProfileManifestResolver.HashesMatch(profile.converterResolvedHash, candidate.ResolvedConverterHash) ||
                !UrpProfileManifestResolver.HashesMatch(profile.shadersResolvedHash, candidate.ResolvedShadersHash))
                return "Converter or Shader manifest identity or content mismatch.";
            if (string.IsNullOrEmpty(profile.runtimeContract) || profile.runtimeContract != environment.RuntimeContract ||
                profile.controllerInterfaceVersion <= 0 || profile.controllerInterfaceVersion != environment.ControllerInterfaceVersion ||
                !UrpProfileManifestResolver.IsSha256(profile.injectionSha256) ||
                !UrpProfileManifestResolver.HashesMatch(profile.injectionSha256, environment.InjectionSha256))
                return "Omni Runtime, injection sources, or controller interface mismatch.";
            foreach (var dependency in profile.dependencies)
                if (packages[dependency.name].Count() != 1) return "Missing or duplicate package: " + dependency.name;
            foreach (string requirement in profile.requiredCapabilities ?? Array.Empty<string>())
                if (environment.Capabilities?.Contains(requirement) != true) return "Required capability unavailable: " + requirement;
            foreach (string condition in profile.incompatibleFacts ?? Array.Empty<string>())
                if (environment.Facts?.Contains(condition) == true) return "Known incompatibility: " + condition;
            return null;
        }

        private static bool ValidDependencies(UrpProfileCompatibility.Dependency[] dependencies) =>
            dependencies != null && dependencies.All(d => d != null && !string.IsNullOrWhiteSpace(d.name) &&
                !string.IsNullOrWhiteSpace(d.version) && UrpProfileManifestResolver.IsSha256(d.contentSha256)) &&
            dependencies.Select(d => d.name).Distinct(StringComparer.Ordinal).Count() == dependencies.Length;

        private static bool IsVerifiedHere(UrpProfileCompatibility.Verification record, UrpProfileCompatibility profile,
            Environment environment, ILookup<string, PackageIdentity> packages)
        {
            if (record == null || record.status != "rendered" || string.IsNullOrWhiteSpace(record.runId) ||
                record.testedCases == null || !record.testedCases.Any(c => !string.IsNullOrWhiteSpace(c)) ||
                record.unityVersion != environment.UnityVersion || string.IsNullOrEmpty(record.unityRevision) ||
                record.unityRevision != environment.UnityRevision || record.runtimeContract != profile.runtimeContract ||
                record.controllerInterfaceVersion != profile.controllerInterfaceVersion ||
                !UrpProfileManifestResolver.HashesMatch(record.injectionSha256, profile.injectionSha256) ||
                !UrpProfileManifestResolver.HashesMatch(record.converterResolvedHash, profile.converterResolvedHash) ||
                !UrpProfileManifestResolver.HashesMatch(record.shadersResolvedHash, profile.shadersResolvedHash) ||
                !ValidDependencies(record.dependencies) ||
                !new HashSet<string>(record.dependencies.Select(d => d.name), StringComparer.Ordinal)
                    .IsSupersetOf(profile.dependencies.Select(d => d.name)))
                return false;
            return CompareDependencies(record.dependencies, packages, out bool versionsMatch) == Match.Matching && versionsMatch;
        }

        private static Match CompareDependencies(IEnumerable<UrpProfileCompatibility.Dependency> expected,
            ILookup<string, PackageIdentity> packages, out bool versionsMatch)
        {
            versionsMatch = true;
            Match match = Match.Matching;
            foreach (var dependency in expected)
            {
                var current = packages[dependency.name].Take(2).ToArray();
                versionsMatch &= current.Length == 1 && current[0].Version == dependency.version;
                if (current.Length != 1 || !UrpProfileManifestResolver.IsSha256(current[0].ContentSha256))
                {
                    if (match != Match.Different) match = Match.Unknown;
                }
                else if (!UrpProfileManifestResolver.HashesMatch(dependency.contentSha256, current[0].ContentSha256))
                    match = Match.Different;
            }
            return match;
        }
    }
}
