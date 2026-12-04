using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Omni.Localization;
using Omni.VersionedConversion;
using UnityEngine;
using Cause = Omni.VersionedConversion.UrpProfileSelection.Cause;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 変換器を 1 つに決められなかったとき、原因（なぜ）と対処（どうすればよいか）を利用者の言葉にします。
    /// 判定は <see cref="UrpProfileSelection.Diagnose"/> が行い、ここは文と操作だけを決めます。
    /// </summary>
    internal static class OmniManagerProfileCause
    {
        /// <summary>開発リポジトリで候補の置き場を作るコマンドです。</summary>
        internal const string BuildCandidatesCommand =
            "Tools/Invoke-OmniOpenEditorCommand.ps1 -Command build-urp-profile-candidate:" + OmniUrpProfiles.LocalCandidateRoot;

        /// <summary>原因を伝えるときに見せる操作です。Label が null なら、操作はありません。</summary>
        internal readonly struct Action
        {
            internal Action(string label, System.Action run) { Label = label; Run = run; }
            internal string Label { get; }
            internal System.Action Run { get; }
        }

        /// <summary>切替欄の 1 行に収まる原因です。判定の結果がなければ null を返します。</summary>
        internal static string Short(OmniUrpProfiles.SwitchCandidate profile)
        {
            if (profile?.Problem == null) return null;
            UrpProfileSelection.Diagnosis diagnosis = profile.Diagnosis;
            if (diagnosis == null)
                return profile.MatchCount < 0 ? OmniL10n.Tr("Could not check compatibility") : null;
            UrpProfileSelection.Difference first = diagnosis.Differences.FirstOrDefault();
            switch (diagnosis.Cause)
            {
                case Cause.NoCandidates: return OmniL10n.Tr("No Omni compatibility list");
                case Cause.UrpMissing: return OmniL10n.Tr("URP is not installed");
                case Cause.Multiple: return OmniL10n.Tr("Possible Omni bug");
                case Cause.Damaged: return OmniL10n.Tr("Cannot read the compatibility list");
                case Cause.OmniChanged: return OmniL10n.Tr("Omni differs from its compatibility list");
                case Cause.PackageMissing: return OmniL10n.Tr("{0} is not installed", PackageLabel(diagnosis.Detail));
                case Cause.Incompatible: return OmniL10n.Tr("Meets an unsupported condition");
                case Cause.Unity: return OmniL10n.Tr("Unity {0} is not verified", first?.Actual);
                case Cause.Urp: return OmniL10n.Tr("URP {0} is not verified", first?.Actual);
                case Cause.UrpContents: return OmniL10n.Tr("URP contents differ from the verified ones");
                case Cause.Package:
                    var package = diagnosis.Differences.First(d => !d.ContentOnly);
                    return OmniL10n.Tr("{0} {1} is not verified", PackageLabel(package.Name), package.Actual);
                case Cause.PackageContents:
                    return OmniL10n.Tr("{0} contents differ from the verified ones", PackageLabel(first?.Name));
                case Cause.Unverified: return OmniL10n.Tr("Not verified in this exact environment");
                default: return null;
            }
        }

        /// <summary>
        /// 通知に出す全文です。何が起きたか、なぜ（違う値の並び）、どうすればよいか、の順に書きます。
        /// </summary>
        internal static string Explain(OmniUrpProfiles.SwitchCandidate profile, bool developmentCandidatesMissing)
        {
            var text = new StringBuilder();
            text.AppendLine(OmniL10n.Tr("Cannot switch to logarithmic rendering."));
            text.AppendLine(OmniL10n.Tr("Why: {0}", Why(profile, developmentCandidatesMissing)));
            foreach (UrpProfileSelection.Difference difference in profile.Diagnosis?.Differences ??
                Array.Empty<UrpProfileSelection.Difference>())
                text.AppendLine("  " + DifferenceLine(difference));
            text.AppendLine(OmniL10n.Tr("What to do: {0}", WhatToDo(profile, developmentCandidatesMissing)));
            text.Append(OmniL10n.Tr("Standard rendering still works as it is. While this lasts, Omni does not change any assets."));
            return text.ToString();
        }

        internal static string Why(OmniUrpProfiles.SwitchCandidate profile, bool developmentCandidatesMissing)
        {
            UrpProfileSelection.Diagnosis diagnosis = profile.Diagnosis;
            if (diagnosis == null) return profile.Problem;
            switch (diagnosis.Cause)
            {
                case Cause.NoCandidates:
                    return developmentCandidatesMissing
                        ? OmniL10n.Tr("The candidate folder of this development repository has not been built: {0}",
                            OmniUrpProfiles.LocalCandidateRoot)
                        : OmniL10n.Tr("Omni could not find its list of verified Unity and URP combinations.");
                case Cause.UrpMissing: return OmniL10n.Tr("This project has no URP package.");
                case Cause.Multiple:
                    return OmniL10n.Tr("More than one verified Omni converter matches this project, so Omni cannot choose one.");
                case Cause.Damaged:
                    return OmniL10n.Tr("The Omni compatibility list is damaged or does not match its files: {0}", diagnosis.Detail);
                case Cause.OmniChanged:
                    return OmniL10n.Tr("The Omni files differ from the ones the compatibility list was made for.");
                case Cause.PackageMissing:
                    return OmniL10n.Tr("The package {0} that Omni was verified with is not installed.", PackageLabel(diagnosis.Detail));
                case Cause.Incompatible:
                    return OmniL10n.Tr("This project meets a condition that Omni does not support: {0}", diagnosis.Detail);
                case Cause.Unity:
                case Cause.Urp:
                case Cause.Package:
                    return OmniL10n.Tr("Omni has not been verified with this version yet.");
                case Cause.UrpContents:
                case Cause.PackageContents:
                    return OmniL10n.Tr("The version is the same, but the package contents differ from the ones Omni verified. The package may have been edited or copied into the project.");
                case Cause.Unverified:
                    return OmniL10n.Tr("The versions and contents match, but Omni has no rendering verification for this exact Unity build.");
                default: return profile.Problem;
            }
        }

        internal static string WhatToDo(OmniUrpProfiles.SwitchCandidate profile, bool developmentCandidatesMissing)
        {
            UrpProfileSelection.Diagnosis diagnosis = profile.Diagnosis;
            if (diagnosis == null)
                return OmniL10n.Tr("Press \"Check again\". If it continues, report it with the copied status.");
            UrpProfileSelection.Difference first = diagnosis.Differences.FirstOrDefault();
            switch (diagnosis.Cause)
            {
                case Cause.NoCandidates:
                    return developmentCandidatesMissing
                        ? OmniL10n.Tr("Build the candidates with this command: {0}", BuildCandidatesCommand)
                        : OmniL10n.Tr("Reinstall Omni.");
                case Cause.OmniChanged:
                    return OmniProductPaths.IsPackage
                        ? OmniL10n.Tr("Reinstall Omni.")
                        : OmniL10n.Tr("Build the candidates again with this command: {0}", BuildCandidatesCommand);
                case Cause.UrpMissing:
                case Cause.PackageMissing:
                    return OmniL10n.Tr("Add {0} in Package Manager.", PackageLabel(diagnosis.Detail));
                case Cause.Multiple:
                    return OmniL10n.Tr("Report it with the copied status.");
                case Cause.Damaged:
                    return OmniL10n.Tr("Reinstall Omni. If it continues, report it with the copied status.");
                case Cause.Incompatible:
                    return OmniL10n.Tr("Change that setting, or keep using standard rendering.");
                case Cause.Unity:
                    return OmniL10n.Tr("Use Unity {0}, or wait for an Omni version that supports Unity {1}.", first.Expected, first.Actual);
                case Cause.Urp:
                    return OmniL10n.Tr("Set URP to {0} in Package Manager, or wait for an Omni version that supports URP {1}.",
                        first.Expected, first.Actual);
                case Cause.Package:
                    var package = diagnosis.Differences.First(d => !d.ContentOnly);
                    return OmniL10n.Tr("Set {0} to {1} in Package Manager.", PackageLabel(package.Name), package.Expected);
                case Cause.UrpContents:
                case Cause.PackageContents:
                    return OmniL10n.Tr("Restore the original package: remove the edited or copied package, and install it again from Package Manager.");
                case Cause.Unverified:
                    return OmniL10n.Tr("Use the Unity build that Omni verified, or wait for an Omni update.");
                default:
                    return OmniL10n.Tr("Report it with the copied status.");
            }
        }

        /// <summary>原因に合う操作です。コピーは通知のどれにも付くので、ここでは扱いません。</summary>
        internal static Action ActionFor(OmniUrpProfiles.SwitchCandidate profile, bool developmentCandidatesMissing)
        {
            UrpProfileSelection.Diagnosis diagnosis = profile?.Diagnosis;
            if (diagnosis == null) return default;
            string package = PackageToOpen(diagnosis);
            if (package != null)
                return new Action(OmniL10n.Tr("Open Package Manager"),
                    () => UnityEditor.PackageManager.UI.Window.Open(package));
            bool buildCandidates = diagnosis.Cause == Cause.NoCandidates && developmentCandidatesMissing ||
                diagnosis.Cause == Cause.OmniChanged && !OmniProductPaths.IsPackage;
            if (buildCandidates)
                return new Action(OmniL10n.Tr("Copy command"), () => GUIUtility.systemCopyBuffer = BuildCandidatesCommand);
            return default;
        }

        private static string PackageToOpen(UrpProfileSelection.Diagnosis diagnosis)
        {
            switch (diagnosis.Cause)
            {
                case Cause.UrpMissing:
                case Cause.PackageMissing:
                    return diagnosis.Detail;
                case Cause.Urp:
                case Cause.UrpContents:
                    return UrpProfileCompatibility.Urp;
                case Cause.Package:
                case Cause.PackageContents:
                    return diagnosis.Differences.FirstOrDefault(d => d.Name != "Unity")?.Name;
                default:
                    return null;
            }
        }

        internal static string DifferenceLine(UrpProfileSelection.Difference difference)
        {
            string name = PackageLabel(difference.Name);
            return difference.ContentOnly
                ? OmniL10n.Tr("{0} {1}: contents differ from the verified ones", name, difference.Actual)
                : OmniL10n.Tr("{0}: verified {1} / this project {2}", name, difference.Expected, difference.Actual);
        }

        private static readonly Dictionary<string, string> PackageLabels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { UrpProfileCompatibility.Urp, "URP" },
            { UrpProfileCompatibility.CoreRp, "Core RP" },
            { "com.unity.shadergraph", "Shader Graph" },
            { "com.unity.visualeffectgraph", "Visual Effect Graph" },
        };

        /// <summary>よく出るパッケージは短い名前にします。それ以外はパッケージ名のまま出します。</summary>
        internal static string PackageLabel(string name) =>
            name != null && PackageLabels.TryGetValue(name, out string label) ? label : name;
    }
}
