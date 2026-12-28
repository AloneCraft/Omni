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

        [TestCase("17.6.0", false)]
        [TestCase("17.0.1", true)]
        public void SameEditorAndUrpSelectOneProfileForTheResolvedConfig(string configVersion, bool useAlternate)
        {
            var environment = Environment();
            var stock = Candidate(environment.UnityVersion, "17.0.2", Hash);
            var embedded = Candidate(environment.UnityVersion, "17.0.2", Hash);
            stock.Profile.dependencies = stock.Profile.dependencies.Append(
                Dependency(Profile.UrpConfig, "17.6.0", Hash)).ToArray();
            embedded.Profile.dependencies = embedded.Profile.dependencies.Append(
                Dependency(Profile.UrpConfig, "17.0.1", DifferentHash)).ToArray();
            embedded.Profile.profileId += "@" + DifferentHash;
            environment.Packages = environment.Packages.Append(
                new PackageIdentity(Profile.UrpConfig, "17.6.0", Hash)).ToArray();
            stock.Profile.verification = new[] { Verification(environment, stock.Profile) };
            environment.Packages = environment.Packages.Take(2).Append(
                new PackageIdentity(Profile.UrpConfig, "17.0.1", DifferentHash)).ToArray();
            embedded.Profile.verification = new[] { Verification(environment, embedded.Profile) };
            environment.Packages = environment.Packages.Take(2).Append(
                new PackageIdentity(Profile.UrpConfig, configVersion, useAlternate ? DifferentHash : Hash)).ToArray();

            var candidates = new[] { stock, embedded };
            Assert.That(Selection.SelectAutomatically(Selection.Rank(candidates, environment), null)?.Candidate,
                Is.SameAs(useAlternate ? embedded : stock));
            embedded.Profile.profileId = stock.Profile.profileId + "@" + Hash;
            Assert.That(Selection.Rank(candidates, environment).Single(row => row.Candidate == embedded).RankReason,
                Is.EqualTo(Selection.Reason.Blocked));
        }

        [TestCase("valid", Selection.Match.Matching, true)]
        [TestCase("modified", Selection.Match.Different, false)]
        [TestCase("unknown", Selection.Match.Unknown, false)]
        [TestCase("compiled", Selection.Match.Matching, false)]
        [TestCase("stale-output", Selection.Match.Matching, false)]
        [TestCase("stale-injection", Selection.Match.Matching, false)]
        [TestCase("verified-extra-dependency", Selection.Match.Matching, true)]
        [TestCase("changed-extra-dependency", Selection.Match.Matching, false)]
        [TestCase("missing-extra-dependency", Selection.Match.Matching, false)]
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
            if (observation.EndsWith("-extra-dependency", System.StringComparison.Ordinal))
            {
                const string extra = "com.unity.ugui";
                verification.dependencies = verification.dependencies.Concat(new[] { new Profile.Dependency
                    { name = extra, version = "2.6.0", contentSha256 = Hash } }).ToArray();
                if (observation != "missing-extra-dependency")
                    environment.Packages = environment.Packages.Concat(new[] { new PackageIdentity(extra, "2.6.0",
                        observation == "changed-extra-dependency" ? DifferentHash : Hash) }).ToArray();
            }
            if (observation == "unknown" || observation == "modified")
                environment.Packages = new[] { new PackageIdentity(Profile.Urp, "17.0.2",
                    observation == "unknown" ? null : DifferentHash), new PackageIdentity(Profile.CoreRp, "17.0.2", Hash) };

            var ranked = Selection.Rank(new[] { candidate }, environment);
            Assert.That(ranked[0].VersionsMatch, Is.True);
            Assert.That(ranked[0].SourceMatch, Is.EqualTo(expected));
            Assert.That(Selection.SelectAutomatically(ranked, null) != null, Is.EqualTo(automatic));
            Assert.That(Selection.SelectAutomatically(ranked, "saved-manual-selection"), Is.Null);
        }

        [TestCase("unqualified", 0)]
        [TestCase("exact", 1)]
        [TestCase("duplicate", 2)]
        [TestCase("other-editor", 0)]
        [TestCase("other-revision", 0)]
        public void SwitchMatchCountDistinguishesExactUnavailableAndDuplicateCandidates(string scenario, int expected)
        {
            var environment = Environment();
            var candidate = Candidate(environment.UnityVersion, "17.0.2", Hash);
            if (scenario != "unqualified")
                candidate.Profile.verification = new[] { Verification(environment, candidate.Profile) };
            if (scenario == "other-editor")
                environment.UnityVersion = "6000.6.3f1";
            if (scenario == "other-revision")
                environment.UnityRevision = "0123456789ab";
            var records = scenario == "duplicate" ? new[] { candidate, candidate } : new[] { candidate };

            Assert.That(OmniUrpProfiles.FindExactSwitchMatches(records, environment), Has.Length.EqualTo(expected));
        }

        /// <summary>
        /// 変換器を 1 つに決められない原因を、利用者が直せる単位で 1 つに分類することを固定します。
        /// 違う値は、確認済みの値と今の値を組で返します。
        /// </summary>
        [TestCase("none", Selection.Cause.NoCandidates, null, null, null)]
        [TestCase("exact", Selection.Cause.None, null, null, null)]
        [TestCase("duplicate", Selection.Cause.Multiple, null, null, null)]
        [TestCase("no-urp", Selection.Cause.UrpMissing, null, null, null)]
        [TestCase("damaged", Selection.Cause.Damaged, null, null, null)]
        [TestCase("omni-changed", Selection.Cause.OmniChanged, null, null, null)]
        [TestCase("missing-core", Selection.Cause.PackageMissing, null, null, null)]
        [TestCase("other-editor", Selection.Cause.Unity, "Unity", "6000.6.2f1", "6000.6.3f1")]
        [TestCase("other-urp", Selection.Cause.Urp, Profile.Urp, "17.0.2", "17.0.3")]
        [TestCase("urp-contents", Selection.Cause.UrpContents, Profile.Urp, "17.0.2", "17.0.2")]
        [TestCase("core-version", Selection.Cause.Package, Profile.CoreRp, "17.0.2", "17.0.3")]
        [TestCase("other-revision", Selection.Cause.Unverified, "Unity revision", "123456789abc", "0123456789ab")]
        public void Diagnose_NamesOneFixableCauseAndTheDifferingValues(
            string scenario, Selection.Cause expected, string name, string verified, string actual)
        {
            var environment = Environment();
            var candidate = Candidate(environment.UnityVersion, "17.0.2", Hash);
            candidate.Profile.verification = new[] { Verification(environment, candidate.Profile) };
            var records = new List<Selection.Candidate> { candidate };
            if (scenario == "none") records.Clear();
            if (scenario == "duplicate") records.Add(candidate);
            if (scenario == "damaged") candidate.IntegrityError = "corrupt payload";
            if (scenario == "omni-changed") environment.InjectionSha256 = DifferentHash;
            if (scenario == "other-editor") environment.UnityVersion = "6000.6.3f1";
            if (scenario == "other-revision") environment.UnityRevision = "0123456789ab";
            if (scenario == "no-urp") environment.Packages = environment.Packages.Where(p => p.Name != Profile.Urp).ToArray();
            if (scenario == "missing-core") environment.Packages = environment.Packages.Where(p => p.Name != Profile.CoreRp).ToArray();
            if (scenario == "other-urp" || scenario == "urp-contents" || scenario == "core-version")
                environment.Packages = new[]
                {
                    new PackageIdentity(Profile.Urp, scenario == "other-urp" ? "17.0.3" : "17.0.2",
                        scenario == "urp-contents" ? DifferentHash : Hash),
                    new PackageIdentity(Profile.CoreRp, scenario == "core-version" ? "17.0.3" : "17.0.2", Hash),
                };

            var diagnosis = Selection.Diagnose(records, environment);

            Assert.That(diagnosis.Cause, Is.EqualTo(expected));
            if (scenario == "missing-core") Assert.That(diagnosis.Detail, Is.EqualTo(Profile.CoreRp));
            if (name == null) return;
            var first = diagnosis.Differences.First();
            Assert.That((first.Name, first.Expected, first.Actual), Is.EqualTo((name, verified, actual)));
            Assert.That(first.ContentOnly, Is.EqualTo(scenario == "urp-contents"));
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

        /// <summary>保存先のフォルダー名だけを短くし、manifest の名前とハッシュは変えません。</summary>
        [Test]
        public void Store_KeepsManifestNamesWhileShorteningTheUrpFolderOnDisk()
        {
            const string Name = "Hlsl/FacePlane/Packages/com.unity.render-pipelines.universal/Shaders/Lit.hlsl";
            const string Id = "6000.6.2f1-URP17.0.2";
            const string Manifest = "Shaders/URP/" + Id + "/manifest.json";
            Assert.That(UrpProfileStore.ToDiskPath(Name), Is.EqualTo("Hlsl/FacePlane/Urp/Shaders/Lit.hlsl"));
            Assert.That(UrpProfileStore.ToDiskPath("Packages/com.unity.render-pipelines.universal/Runtime/Materials/A/A.shadergraph"),
                Is.EqualTo("UrpMat/A/A.shadergraph"));
            Assert.That(UrpProfileStore.ToDiskPath("Packages/com.unity.render-pipelines.universal.other/a"),
                Is.EqualTo("Packages/com.unity.render-pipelines.universal.other/a"));
            string root = Path.Combine("Temp", "UrpProfileTests-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                string hash = WriteLayer(root, Manifest, Id, "shaders", Name);
                string folder = Path.Combine(root, "Shaders/URP", Id);
                string shortened = Path.Combine(folder, "Hlsl/FacePlane/Urp/Shaders/Lit.hlsl");
                Directory.CreateDirectory(Path.GetDirectoryName(shortened));
                File.Move(Path.Combine(folder, Name), shortened);

                var files = new UrpProfileStore(root).Resolve(Manifest, "shaders");

                Assert.That(files.Paths, Is.EqualTo(new[] { Name }));
                Assert.That(files.Hash, Is.EqualTo(hash));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        /// <summary>同梱の版別ファイルは、Asset Store のパス長の上限（150 文字未満）に収めます。</summary>
        [Test]
        public void BundledProfiles_StayBelowTheAssetStorePathLimit()
        {
            string core = Omni.OmniProductPaths.AbsoluteRoot;
            string profiles = Path.GetFullPath(Path.Combine(core, "VersionedUrp~"));
            var names = Directory.EnumerateFiles(profiles, "*", SearchOption.AllDirectories)
                .Select(path => "com.alonecraft.omni/VersionedUrp~" + path.Substring(profiles.Length).Replace('\\', '/')).ToArray();
            Assert.That(names, Is.Not.Empty);
            Assert.That(names.Where(name => name.Length >= 150), Is.Empty);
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

        [TestCase("same", true)]
        [TestCase("other-unity", false)]
        [TestCase("other-urp-content", false)]
        [TestCase("other-omni", false)]
        [TestCase("not-included", false)]
        public void ActiveProfile_IsAcceptedOnlyForTheSameVersions(string scenario, bool accepted)
        {
            var environment = Environment();
            var candidate = Candidate("6000.6.2f1", "17.0.2", Hash);
            if (scenario == "other-unity") environment.UnityVersion = "6000.6.3f1";
            if (scenario == "other-urp-content") candidate = Candidate("6000.6.2f1", "17.0.2", DifferentHash);
            if (scenario == "other-omni") environment.InjectionSha256 = DifferentHash;
            string active = scenario == "not-included" ? "6000.6.2f1-URP17.0.9" : candidate.Profile.profileId;

            string problem = OmniUrpProfiles.DescribeStaleProfile(active, new[] { candidate }, environment);

            Assert.That(problem == null, Is.EqualTo(accepted), problem);
        }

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
