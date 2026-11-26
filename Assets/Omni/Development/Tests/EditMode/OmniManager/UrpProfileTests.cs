using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Omni.VersionedConversion;
using Profile = Omni.VersionedConversion.UrpProfileCompatibility;
using Selection = Omni.VersionedConversion.UrpProfileSelection;

namespace Omni.Editor.Manager.Tests
{
    public sealed class UrpProfileTests
    {
        private const string Full = "6000.6.9f1-URP17.0.0";
        private const string Branch = "6000.6.3f1-URP17.0.1";
        private const string Child = "6000.6.1p2-URP17.0.1-preview.10";
        private static readonly string Hash = new string('a', 64);
        private static readonly string DifferentHash = new string('b', 64);

        [Test]
        public void Resolve_UsesExplicitParentsForReplaceRemoveAddAndUnchanged()
        {
            var fixture = new StoreFixture();
            fixture.Add(Full, null, new[] { ("Core/A.cs", "old"), ("Core/B.cs", "keep") });
            fixture.Add(Branch, Full, new[] { ("Core/A.cs", "new"), ("Graph/C.cs", "added") }, "Core/B.cs");
            fixture.Add(Child, Branch, new (string, string)[0]);
            fixture.Add("7000.0.1f1-URP20.0.0", Full, new[] { ("Core/A.cs", "other branch") });

            var resolved = fixture.Resolve(Child);

            Assert.That(resolved.Paths, Is.EqualTo(new[] { "Core/A.cs", "Graph/C.cs" }));
            Assert.That(Encoding.UTF8.GetString(resolved.ReadFile("Core/A.cs")), Is.EqualTo("new"));
            Assert.That(resolved.Hash, Is.EqualTo(fixture.Manifests[Branch].resolvedHash));
        }

        [TestCase("missing")]
        [TestCase("cycle")]
        [TestCase("parent-hash")]
        [TestCase("payload-hash")]
        [TestCase("resolved-hash")]
        [TestCase("conflicting-edit")]
        [TestCase("case-collision")]
        [TestCase("directory-collision")]
        [TestCase("escape")]
        [TestCase("windows-device")]
        public void Resolve_InvalidLayerIsRejected(string corruption)
        {
            var fixture = new StoreFixture();
            fixture.Add(Full, null, new[] { ("Core/A.cs", "old") });
            fixture.Add(Child, Full, new[] { ("Core/B.cs", "new") });
            var child = fixture.Manifests[Child];
            switch (corruption)
            {
                case "missing": fixture.Manifests.Remove(Full); break;
                case "cycle": child.parent = Child; break;
                case "parent-hash": child.parentResolvedHash = DifferentHash; break;
                case "payload-hash": child.overrides[0].hash = DifferentHash; break;
                case "resolved-hash": child.resolvedHash = DifferentHash; break;
                case "conflicting-edit": child.deletes = new[] { "Core/B.cs" }; break;
                case "case-collision": fixture.Add(Child, Full, new[] { ("core/B.cs", "new") }); break;
                case "directory-collision": fixture.Add(Child, Full, new[] { ("Core", "new") }); break;
                case "escape": child.overrides[0].path = "Core/../outside.cs"; break;
                case "windows-device": child.overrides[0].path = "Core/CON.txt"; break;
            }
            Assert.Throws<InvalidDataException>(() => fixture.Resolve(Child));
        }

        [Test]
        public void Rank_UsesUrpThenDistanceAndPrefersEarlierVersionOnTie()
        {
            var environment = Environment();
            var candidates = new[] { Candidate("6000.6.2f1", "17.0.3"), Candidate("6000.6.3f1", "17.0.2"),
                Candidate("6000.6.1f1", "17.0.2"), Candidate("6000.6.2f1", "17.0.1"),
                Candidate("6000.6.10f1", "17.0.2") };
            var ranked = Selection.Rank(candidates, environment);
            Assert.That(ranked.Select(c => c.Candidate.Profile.profileId), Is.EqualTo(new[]
            {
                "6000.6.1f1-URP17.0.2", "6000.6.3f1-URP17.0.2", "6000.6.10f1-URP17.0.2",
                "6000.6.2f1-URP17.0.1", "6000.6.2f1-URP17.0.3"
            }));
            Assert.That(Selection.SelectAutomatically(ranked, null), Is.Null);
        }

        [Test]
        public void Rank_PreferredEvidenceBeatsDistanceAndKnownIncompatibilityBlocks()
        {
            var environment = Environment();
            var verified = Candidate("6000.7.4f1", "17.7.4");
            verified.Profile.verification = new[] { Verification(environment, verified.Profile) };
            var blocked = Candidate("6000.6.2f1", "17.0.2");
            blocked.Profile.requiredCapabilities = new[] { "missing-api" };
            var close = Candidate("6000.6.3f1", "17.0.2");
            var detailed = Candidate("6000.6.2b1", "17.0.2", Hash);

            var ranked = Selection.Rank(new[] { blocked, close, detailed, verified }, environment);

            Assert.That(ranked.Select(c => c.RankReason), Is.EqualTo(new[] { Selection.Reason.VerifiedHere,
                Selection.Reason.VersionDistance, Selection.Reason.Detailed, Selection.Reason.Blocked }));
            Assert.That(ranked.Last().BlockingReason, Does.Contain("missing-api"));
        }

        [TestCase("formal", true)]
        [TestCase("rendered-only", false)]
        [TestCase("different-unity-patch", false)]
        [TestCase("different-editor-revision", false)]
        [TestCase("different-urp", false)]
        [TestCase("different-core-rp", false)]
        public void FormalAcceptance_RequiresAnExactObservedEnvironment(string observation, bool expected)
        {
            var environment = Environment();
            var candidate = Candidate("6000.6.2f1", "17.0.2", Hash);
            var record = Verification(environment, candidate.Profile);
            candidate.Profile.verification = new[] { record };
            if (observation != "rendered-only")
                record.formalAcceptanceRunId = "release-run";
            if (observation == "different-unity-patch")
                environment.UnityVersion = "6000.6.3f1";
            if (observation == "different-editor-revision")
                environment.UnityRevision = "0123456789ab";
            if (observation == "different-urp" || observation == "different-core-rp")
                environment.Packages = new[] {
                    new PackageIdentity(Profile.Urp, observation == "different-urp" ? "17.0.3" : "17.0.2", Hash),
                    new PackageIdentity(Profile.CoreRp, "17.0.2", observation == "different-core-rp" ? DifferentHash : Hash)
                };

            Assert.That(Selection.HasFormalAcceptance(candidate, environment), Is.EqualTo(expected));
        }

        [TestCase("valid", Selection.Match.Matching, true)]
        [TestCase("modified", Selection.Match.Different, false)]
        [TestCase("unknown", Selection.Match.Unknown, false)]
        [TestCase("compiled", Selection.Match.Matching, false)]
        [TestCase("stale-output", Selection.Match.Matching, false)]
        [TestCase("stale-injection", Selection.Match.Matching, false)]
        public void ExactSelection_RequiresCurrentInputAndMatchingRenderingEvidence(
            string observation, Selection.Match expected, bool automatic)
        {
            var environment = Environment();
            var candidate = Candidate("6000.6.2f1", "17.0.2", Hash);
            var verification = Verification(environment, candidate.Profile);
            candidate.Profile.verification = new[] { verification };
            if (observation == "compiled") verification.status = "compiled";
            if (observation == "stale-output") verification.shadersResolvedHash = DifferentHash;
            if (observation == "stale-injection") verification.injectionSha256 = DifferentHash;
            if (observation == "unknown" || observation == "modified")
                environment.Packages = new[] { new PackageIdentity(Profile.Urp, "17.0.2",
                    observation == "unknown" ? null : DifferentHash), new PackageIdentity(Profile.CoreRp, "17.0.2", Hash) };

            var ranked = Selection.Rank(new[] { candidate }, environment);
            Assert.That(ranked[0].VersionsMatch, Is.True);
            Assert.That(ranked[0].SourceMatch, Is.EqualTo(expected));
            Assert.That(Selection.SelectAutomatically(ranked, null) != null, Is.EqualTo(automatic));
            Assert.That(Selection.SelectAutomatically(ranked, "saved-manual-selection"), Is.Null);
        }

#if UNITY_EDITOR
        [Test]
        public void Store_ResolvesJsonFromDiskAndRejectsCorruptedShaderPayload()
        {
            var root = Path.Combine("Temp", "UrpProfileTests-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var candidate = Candidate("6000.6.2f1", "17.0.2", Hash);
                Profile profile = candidate.Profile;
                profile.converterManifest = "Converter/" + profile.profileId + "/manifest.json";
                profile.shadersManifest = "Shaders/URP/" + profile.profileId + "/manifest.json";
                profile.converterResolvedHash = WriteLayer(root, profile.converterManifest, profile.profileId, "converter", "Core/Parser.cs");
                profile.shadersResolvedHash = WriteLayer(root, profile.shadersManifest, profile.profileId, "shaders", "Packages/urp/Lit.shader");
                Directory.CreateDirectory(Path.Combine(root, "Compatibility"));
                File.WriteAllText(Path.Combine(root, "Compatibility", profile.profileId + ".json"), UnityEngine.JsonUtility.ToJson(profile));
                var store = new UrpProfileStore(root);
                var read = store.ReadCandidates().Single();
                Assert.That(read.IntegrityError, Is.Null);
                Assert.That(read.ResolvedConverterHash, Is.EqualTo(profile.converterResolvedHash));
                Assert.That(read.ResolvedShadersHash, Is.EqualTo(profile.shadersResolvedHash));

                File.WriteAllText(Path.Combine(root, Path.GetDirectoryName(profile.shadersManifest), "Packages/urp/Lit.shader"), "changed");

                Assert.That(store.ReadCandidate(profile.profileId).IntegrityError, Does.Contain("corrupt payload"));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static string WriteLayer(string root, string relativeManifest, string id, string kind, string relativePath)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(kind);
            string digest = UrpProfileManifestResolver.ComputeHash(new Dictionary<string, byte[]> { { relativePath, bytes } });
            string manifestPath = Path.Combine(root, relativeManifest);
            string outputPath = Path.Combine(Path.GetDirectoryName(manifestPath), relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllBytes(outputPath, bytes);
            var manifest = new UrpProfileManifest
            {
                schemaVersion = 1, profileId = id, kind = kind, mode = "full", resolvedHash = digest,
                deletes = new string[0], overrides = new[] { new UrpProfileManifest.Override
                    { path = relativePath, hash = UrpProfileManifestResolver.FileHash(bytes) } }
            };
            File.WriteAllText(manifestPath, UnityEngine.JsonUtility.ToJson(manifest));
            return digest;
        }
#endif

        private static Selection.Environment Environment() => new Selection.Environment
        {
            UnityVersion = "6000.6.2f1", UnityRevision = "123456789abc", ControllerInterfaceVersion = 1,
            RuntimeContract = "test-runtime", InjectionSha256 = Hash,
            Packages = new[] { new PackageIdentity(Profile.Urp, "17.0.2", Hash),
                new PackageIdentity(Profile.CoreRp, "17.0.2", Hash) }
        };

        private static Selection.Candidate Candidate(string unity, string urp, string content = null)
        {
            var profile = new Profile
            {
                schemaVersion = 1, profileId = unity + "-URP" + urp, unityVersion = unity,
                runtimeContract = "test-runtime", injectionSha256 = Hash, controllerInterfaceVersion = 1,
                dependencyHashSpecification = Profile.DigestSpecification, converterResolvedHash = Hash, shadersResolvedHash = Hash,
                dependencies = new[] { Dependency(Profile.Urp, urp, content ?? DifferentHash),
                    Dependency(Profile.CoreRp, "17.0.2", Hash) }
            };
            return new Selection.Candidate { Profile = profile, ResolvedConverterHash = Hash, ResolvedShadersHash = Hash };
        }

        private static Profile.Verification Verification(Selection.Environment environment, Profile profile) => new Profile.Verification
        {
            unityVersion = environment.UnityVersion, unityRevision = environment.UnityRevision, runtimeContract = profile.runtimeContract,
            injectionSha256 = profile.injectionSha256, controllerInterfaceVersion = profile.controllerInterfaceVersion,
            converterResolvedHash = Hash, shadersResolvedHash = Hash, runId = "fixture", status = "rendered",
            testedCases = new[] { "Lit" },
            dependencies = environment.Packages.Select(p => Dependency(p.Name, p.Version, p.ContentSha256)).ToArray()
        };

        private static Profile.Dependency Dependency(string name, string version, string content) =>
            new Profile.Dependency { name = name, version = version, contentSha256 = content };

        private sealed class StoreFixture
        {
            public readonly Dictionary<string, UrpProfileManifest> Manifests = new Dictionary<string, UrpProfileManifest>();
            private readonly Dictionary<string, Dictionary<string, byte[]>> layers = new Dictionary<string, Dictionary<string, byte[]>>();
            private readonly Dictionary<string, Dictionary<string, byte[]>> completed = new Dictionary<string, Dictionary<string, byte[]>>();

            public void Add(string id, string parent, (string path, string text)[] files, params string[] deletes)
            {
                var overrides = files.ToDictionary(f => f.path, f => Encoding.UTF8.GetBytes(f.text));
                var result = parent == null ? new Dictionary<string, byte[]>() : new Dictionary<string, byte[]>(completed[parent]);
                foreach (string path in deletes) result.Remove(path);
                foreach (var file in overrides) result[file.Key] = file.Value;
                layers[id] = overrides;
                completed[id] = result;
                Manifests[id] = new UrpProfileManifest
                {
                    schemaVersion = 1, profileId = id, kind = "converter", mode = parent == null ? "full" : "delta", parent = parent,
                    parentResolvedHash = parent == null ? null : Manifests[parent].resolvedHash, deletes = deletes,
                    overrides = overrides.Select(f => new UrpProfileManifest.Override
                        { path = f.Key, hash = UrpProfileManifestResolver.FileHash(f.Value) }).ToArray(),
                    resolvedHash = UrpProfileManifestResolver.ComputeHash(result)
                };
            }

            public ResolvedUrpProfileFiles Resolve(string id) => UrpProfileManifestResolver.Resolve("converter", id,
                (_, profile) => Manifests.TryGetValue(profile, out var manifest) ? manifest : null,
                (_, profile, path) => layers[profile][path]);
        }
    }
}
