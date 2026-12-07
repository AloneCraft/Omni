using System.Linq;
using Omni.VersionedConversion;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 切替欄の二つのボタンを押せるかと、押せない理由の契約。
    /// 変換器を特定できないときも、標準へ戻す操作は塞がないことを固定します。
    /// </summary>
    public sealed class OmniSwitchAvailabilityTests
    {
        private static OmniUrpProfiles.SwitchCandidate Ready() =>
            new OmniUrpProfiles.SwitchCandidate { Profile = new Omni.VersionedConversion.UrpProfileCompatibility(), MatchCount = 1 };

        private static OmniUrpProfiles.SwitchCandidate NoMatch() =>
            new OmniUrpProfiles.SwitchCandidate { Problem = "none", MatchCount = 0 };

        [TestCase(0, "none")]
        [TestCase(2, "multiple")]
        [TestCase(-1, "environment unavailable")]
        public void UnusableConverter_BlocksOnlyTheLogarithmicSwitchAndShowsItsReason(int count, string reason)
        {
            var availability = OmniManagerWindow.DecideSwitchAvailability(
                busy: false, new OmniUrpProfiles.SwitchCandidate { MatchCount = count, Problem = reason },
                alreadyLogarithmic: false, alreadyStandard: false,
                openScenesOnly: true, stillLogarithmicRecords: 0);

            Assert.That(availability.LogarithmicReason, Is.EqualTo(reason));
            Assert.That(availability.StandardReason, Is.Null);
        }

        [Test]
        public void ObservedPackagesIncludeExtraDependenciesFromMatchingRenderingEvidence()
        {
            const string unity = "6000.6.8f1";
            var profile = new UrpProfileCompatibility
            {
                dependencies = new[] { Dependency("com.unity.shadergraph") },
                verification = new[]
                {
                    Record(unity, "rendered", "com.unity.ugui"),
                    Record(unity, "rendered", "com.unity.shadergraph"),
                    Record("6000.6.9f1", "rendered", "com.unity.visualeffectgraph"),
                    Record(unity, "imported", "com.unity.inputsystem"),
                }
            };

            var observed = OmniUrpProfiles.GetObservedPackageNames(
                new[] { new UrpProfileSelection.Candidate { Profile = profile } }, unity).ToArray();

            Assert.That(observed, Is.EquivalentTo(new[] { UrpProfileCompatibility.Urp, UrpProfileCompatibility.CoreRp,
                "com.unity.shadergraph", "com.unity.ugui" }));

            static UrpProfileCompatibility.Dependency Dependency(string name) => new() { name = name };
            static UrpProfileCompatibility.Verification Record(string editor, string status, string name) =>
                new() { unityVersion = editor, status = status, dependencies = new[] { Dependency(name) } };
        }

        [Test]
        public void AlreadyStandard_BlocksRestoreAndPointsToProjectWideWhenRecordsRemain()
        {
            var plain = OmniManagerWindow.DecideSwitchAvailability(
                false, Ready(), false, alreadyStandard: true, openScenesOnly: true, stillLogarithmicRecords: 0);
            var withRecords = OmniManagerWindow.DecideSwitchAvailability(
                false, Ready(), false, alreadyStandard: true, openScenesOnly: true, stillLogarithmicRecords: 2);
            var projectWide = OmniManagerWindow.DecideSwitchAvailability(
                false, Ready(), false, alreadyStandard: true, openScenesOnly: false, stillLogarithmicRecords: 2);

            Assert.That(plain.LogarithmicReason, Is.Null);
            Assert.That(plain.StandardReason, Is.Not.Null);
            Assert.That(withRecords.StandardReason, Is.Not.EqualTo(plain.StandardReason));
            Assert.That(projectWide.StandardReason, Is.EqualTo(plain.StandardReason));
        }

        [Test]
        public void AlreadyLogarithmic_BlocksOnlyTheLogarithmicSwitch()
        {
            var availability = OmniManagerWindow.DecideSwitchAvailability(
                false, Ready(), alreadyLogarithmic: true, alreadyStandard: false, openScenesOnly: true, stillLogarithmicRecords: 0);

            Assert.That(availability.LogarithmicReason, Is.Not.Null);
            Assert.That(availability.StandardReason, Is.Null);
        }

        [Test]
        public void Busy_BlocksBothWithOneReason()
        {
            var availability = OmniManagerWindow.DecideSwitchAvailability(
                busy: true, Ready(), false, false, true, 0);

            Assert.That(availability.LogarithmicReason, Is.Not.Null);
            Assert.That(availability.StandardReason, Is.EqualTo(availability.LogarithmicReason));
            Assert.That(availability.Describe(), Is.EqualTo(availability.LogarithmicReason));
        }

        [Test]
        public void BothAvailable_DescribesNothing()
        {
            var availability = OmniManagerWindow.DecideSwitchAvailability(false, Ready(), false, false, true, 0);

            Assert.That(availability.Describe(), Is.Empty);
        }

        [Test]
        public void Conclusion_NamesTheSituationWithoutIdentifiers()
        {
            string none = OmniManagerWindow.DescribeProfileConclusion(NoMatch(), false, false, false);
            string many = OmniManagerWindow.DescribeProfileConclusion(
                new OmniUrpProfiles.SwitchCandidate { Problem = "many", MatchCount = 2 }, false, false, false);
            string first = OmniManagerWindow.DescribeProfileConclusion(Ready(), false, approved: false, approvedBefore: false);
            string changed = OmniManagerWindow.DescribeProfileConclusion(Ready(), false, approved: false, approvedBefore: true);
            string approved = OmniManagerWindow.DescribeProfileConclusion(Ready(), false, approved: true, approvedBefore: true);

            Assert.That(new[] { none, many, first, changed, approved }, Is.Unique);
            Assert.That(none, Does.Not.Contain("none"));
            Assert.That(many, Does.Not.Contain("many"));
        }

        [Test]
        public void ShortConclusion_KeepsEverySituationDistinct()
        {
            string[] all =
            {
                OmniManagerWindow.DescribeProfileConclusionShort(NoMatch(), false, false, false),
                OmniManagerWindow.DescribeProfileConclusionShort(
                    new OmniUrpProfiles.SwitchCandidate { Problem = "many", MatchCount = 2 }, false, false, false),
                OmniManagerWindow.DescribeProfileConclusionShort(Ready(), false, false, false),
                OmniManagerWindow.DescribeProfileConclusionShort(Ready(), false, false, true),
                OmniManagerWindow.DescribeProfileConclusionShort(Ready(), false, true, true),
                OmniManagerWindow.DescribeProfileConclusionShort(Ready(), true, false, false),
                OmniManagerWindow.DescribeProfileConclusionShort(null, false, false, false),
            };

            Assert.That(all, Is.Unique);
        }

        [Test]
        public void UrpVersionCause_ShowsTheCauseEverywhereAndTellsWhichVersionToUse()
        {
            var profile = new OmniUrpProfiles.SwitchCandidate
            {
                Problem = "none", MatchCount = 0,
                Diagnosis = new UrpProfileSelection.Diagnosis
                {
                    Cause = UrpProfileSelection.Cause.Urp,
                    Differences = new[]
                    {
                        new UrpProfileSelection.Difference { Name = UrpProfileCompatibility.Urp, Expected = "17.6.0", Actual = "17.6.1" },
                    },
                },
            };

            string shortText = OmniManagerWindow.DescribeProfileConclusionShort(profile, false, false, false);
            string reason = OmniManagerWindow.DecideSwitchAvailability(false, profile, false, false, true, 0).LogarithmicReason;
            string notice = OmniManagerProfileCause.Explain(profile, developmentCandidatesMissing: false);

            Assert.That(shortText, Does.Contain("17.6.1"));
            Assert.That(reason, Is.EqualTo(shortText));
            Assert.That(OmniManagerWindow.DescribeProfileConclusion(profile, false, false, false), Does.Contain(shortText));
            Assert.That(notice, Does.Contain("17.6.0").And.Contain("17.6.1"));
            Assert.That(notice, Does.Not.Contain(UrpProfileCompatibility.Urp), "パッケージ名ではなく URP と書きます。");
            Assert.That(OmniManagerProfileCause.ActionFor(profile, false).Label, Is.Not.Null);
        }

        [Test]
        public void EveryCause_HasDistinctShortTextAndAnInstruction()
        {
            var causes = System.Enum.GetValues(typeof(UrpProfileSelection.Cause)).Cast<UrpProfileSelection.Cause>()
                .Where(cause => cause != UrpProfileSelection.Cause.None).ToArray();
            var texts = causes.Select(cause =>
            {
                var profile = new OmniUrpProfiles.SwitchCandidate
                {
                    Problem = "none",
                    Diagnosis = new UrpProfileSelection.Diagnosis
                    {
                        Cause = cause, Detail = "com.example.package",
                        Differences = new[]
                        {
                            new UrpProfileSelection.Difference
                            {
                                Name = "com.example.package", Expected = "1.0.0", Actual = "1.0.1",
                                ContentOnly = cause == UrpProfileSelection.Cause.UrpContents ||
                                    cause == UrpProfileSelection.Cause.PackageContents,
                            },
                        },
                    },
                };
                Assert.That(OmniManagerProfileCause.WhatToDo(profile, false), Is.Not.Empty, cause.ToString());
                Assert.That(OmniManagerProfileCause.Why(profile, false), Is.Not.EqualTo("none"), cause.ToString());
                return OmniManagerProfileCause.Short(profile);
            }).ToArray();

            Assert.That(texts, Has.None.Null);
            Assert.That(texts, Is.Unique);
        }

        [Test]
        public void RecordSummaryShort_OmitsEmptyKindsButKeepsTheTotal()
        {
            string text = OmniManagerWindow.DescribeRecordSummaryShort(new OmniSwitchRecordAudit.Summary(5, 0, 2, 3, 0));
            string empty = OmniManagerWindow.DescribeRecordSummaryShort(new OmniSwitchRecordAudit.Summary(0, 0, 0, 0, 0));

            Assert.That(text, Does.Contain("5"));
            Assert.That(text, Does.Contain("2"));
            Assert.That(text, Does.Contain("3"));
            Assert.That(text, Does.Not.Contain("0"));
            Assert.That(empty, Is.Not.Empty);
        }
    }
}
