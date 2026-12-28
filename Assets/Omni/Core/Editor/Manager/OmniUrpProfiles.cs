using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Converter.Guarantees;
using Omni.Localization;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Omni.Editor.Manager
{
    internal sealed class OmniUrpProfiles
    {
        internal const int InterfaceVersion = 1;
        internal static string RuntimeContract => "omni-radial/" + OmniRadialContractVersion.Epoch;
        internal static string InjectionDirectory => OmniProductPaths.CombineAbsolute(OmniRadialContractVersion.RelativeDirectory);
        internal const string LocalCandidateRoot = "ProjectSettings/Omni/UrpProfileCandidates~";

        private IReadOnlyList<UrpProfileSelection.RankedCandidate> candidates;
        private UrpProfileStore store;
        private UrpProfileSelection.Candidate[] records;
        private UrpProfileSelection.Environment shownEnvironment;
        private string selectedId;
        private string activeId;
        private string environmentLabel;
        private bool expanded;
        private bool pending;
        private bool canRestore;
        private string status;
        private static string PreferenceKey => "Omni.UrpProfileSelection." +
            UrpProfileManifestResolver.FileHash(Encoding.UTF8.GetBytes(Application.dataPath));

        internal sealed class SwitchCandidate
        {
            internal UrpProfileStore Store;
            internal UrpProfileSelection.Environment Environment;
            internal UrpProfileCompatibility Profile;
            internal string Problem;
            /// <summary>厳密に適合した候補の数です。2 は「2 件以上」、-1 は判定できなかったことを表します。</summary>
            internal int MatchCount;
            /// <summary>適合が 1 件に決まらなかった原因です。判定そのものに失敗したときは null です。</summary>
            internal UrpProfileSelection.Diagnosis Diagnosis;
            internal string Stamp => Profile == null ? null : SelectionStamp(Environment, Profile);

            /// <summary>サポートへ伝えるための、照合した環境と結果の文です。</summary>
            internal string Describe()
            {
                var text = new StringBuilder();
                text.AppendLine("Unity " + Application.unityVersion + (Environment != null ? " (" + Environment.UnityRevision + ")" : ""));
                if (Environment != null)
                    foreach (var package in Environment.Packages)
                        text.AppendLine(package.Name + " " + package.Version + " " + package.ContentSha256);
                text.AppendLine("Omni converter: " + (Profile?.profileId ?? "none") + " (matches: " +
                    (MatchCount < 0 ? "unknown" : MatchCount >= 2 ? "2+" : MatchCount.ToString()) + ")");
                if (!string.IsNullOrEmpty(Problem)) text.AppendLine(Problem);
                text.Append("Candidates: " + CandidateRoot);
                return text.ToString();
            }

            internal ResolvedUrpProfileFiles ResolveBundledShaders()
            {
                var shaders = Store.Resolve(Profile.shadersManifest, "shaders");
                if (!UrpProfileManifestResolver.HashesMatch(shaders.Hash, Profile.shadersResolvedHash))
                    throw new InvalidDataException("The candidate files changed during profile validation.");
                return shaders;
            }

            internal string Activate() => PrepareSwitch(includeConverter: true, stageAdditionalScripts: null);

            internal string PrepareSwitch(bool includeConverter, Action stageAdditionalScripts)
            {
                var shaders = ResolveBundledShaders();
                var converter = includeConverter ? Store.Resolve(Profile.converterManifest, "converter") : null;
                if (converter != null && !UrpProfileManifestResolver.HashesMatch(converter.Hash, Profile.converterResolvedHash))
                    throw new InvalidDataException("The candidate files changed during profile validation.");
                return OmniUrpProfiles.Activate(Profile.profileId, converter, shaders, stageAdditionalScripts);
            }
        }

        private static string Activate(string profileId, ResolvedUrpProfileFiles converter, ResolvedUrpProfileFiles shaders,
            Action stageAdditionalScripts = null)
        {
            try { return UrpProfileActivation.Activate(profileId, converter, shaders, stageAdditionalScripts); }
            catch (RenumberedShaderInUseException error)
            {
                throw new InvalidOperationException(OmniL10n.Tr(
                    "Logarithmic shaders made by an earlier Omni version are still used by {0}. Switch the project to the standard " +
                    "display, save it, and then switch to the logarithmic display again.", error.User), error);
            }
        }

        [InitializeOnLoadMethod]
        private static void RegisterActiveProfileGate() => Omni.Converter.OmniActiveProfileGate.Check = ActiveProfileProblem;

        /// <summary>有効にした写しが今の環境に合わない理由を返します。写しを有効にしていなければ null です。</summary>
        private static string ActiveProfileProblem()
        {
            try
            {
                string active = UrpProfileActivation.ReadStatus().activeProfile;
                if (string.IsNullOrEmpty(active)) return null;
                var records = new UrpProfileStore(FindProfileRoot()).ReadCandidates().ToArray();
                return DescribeStaleProfile(active, records, Observe(records, fresh: true));
            }
            catch (Exception error)
            {
                return OmniL10n.Tr("Could not check Omni compatibility: {0}", error.Message);
            }
        }

        /// <summary>
        /// 版(Unity と依存パッケージ)と Omni の中身が、有効にした写しと同じかを調べます。描画の確認の記録は問いません。
        /// </summary>
        internal static string DescribeStaleProfile(string activeProfile,
            IEnumerable<UrpProfileSelection.Candidate> records, UrpProfileSelection.Environment environment)
        {
            var ranked = UrpProfileSelection.Rank(
                records.Where(record => record?.Profile?.profileId == activeProfile), environment).FirstOrDefault();
            if (ranked != null && ranked.Selectable && ranked.VersionsMatch &&
                ranked.SourceMatch == UrpProfileSelection.Match.Matching)
                return null;
            string reason = ranked?.BlockingReason ?? (ranked == null
                ? OmniL10n.Tr("This Omni version does not include it.")
                : OmniL10n.Tr("Unity or a dependency package differs from the one it was made for."));
            return OmniL10n.Tr(
                "The active logarithmic shader copies ({0}) do not match this project. {1} Switch the project to the " +
                "standard display, then switch to the logarithmic display again with a matching Omni version.",
                activeProfile, reason);
        }

        internal static SwitchCandidate ReadSwitchCandidate(bool fresh)
        {
            var result = new SwitchCandidate();
            try
            {
                result.Store = new UrpProfileStore(FindProfileRoot());
                var records = result.Store.ReadCandidates().ToArray();
                result.Environment = Observe(records, fresh);
                var exact = FindExactSwitchMatches(records, result.Environment);
                result.MatchCount = exact.Length;
                if (exact.Length == 1)
                    result.Profile = exact[0];
                else
                {
                    result.Diagnosis = UrpProfileSelection.Diagnose(records, result.Environment);
                    result.Problem = exact.Length == 0
                        ? OmniL10n.Tr("No verified Omni converter matches this Unity and the resolved URP dependencies.")
                        : OmniL10n.Tr("Multiple verified Omni converters match this project.");
                }
            }
            catch (Exception error)
            {
                result.MatchCount = -1;
                result.Problem = OmniL10n.Tr("Could not check Omni compatibility: {0}", error.Message);
            }
            return result;
        }

        internal static UrpProfileCompatibility[] FindExactSwitchMatches(
            IEnumerable<UrpProfileSelection.Candidate> records, UrpProfileSelection.Environment environment) =>
            // 同一 ID の重複も候補数に含め、切り替えを止めます。
            records.SelectMany(record => UrpProfileSelection.Rank(new[] { record }, environment))
                .Where(candidate => candidate.RankReason == UrpProfileSelection.Reason.ExactVerified)
                .Select(candidate => candidate.Candidate.Profile).Take(2).ToArray();

        /// <summary>候補を読む場所です。開発リポジトリでは、製造器が作る作業用の置き場です。</summary>
        internal static string CandidateRoot => FindProfileRoot();

        /// <summary>
        /// 開発リポジトリで、候補の置き場がまだ作られていないかを返します。
        /// この置き場は <c>OmniUrpProfileCandidateBuilder</c> が作るため、作る前は候補が 0 件になります。
        /// </summary>
        internal static bool IsDevelopmentCandidateRootMissing()
        {
#if OMNI_DEVELOPMENT
            if (!OmniProductPaths.IsPackage)
                return !Directory.Exists(Path.Combine(FindProfileRoot(), "Compatibility"));
#endif
            return false;
        }

        internal void Draw()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                expanded = EditorGUILayout.Foldout(expanded, OmniL10n.Tr("For developers: choose an Omni converter manually"), true);
                if (!expanded) return;
                if (GUILayout.Button(OmniL10n.Tr("Check available profiles")))
                    EditorApplication.delayCall += Refresh;
                if (!string.IsNullOrEmpty(environmentLabel))
                    EditorGUILayout.LabelField(environmentLabel, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(activeId))
                    EditorGUILayout.LabelField(OmniL10n.Tr("Active profile"), activeId);
                if (!string.IsNullOrEmpty(status))
                    EditorGUILayout.HelpBox(status, MessageType.Info);
                using (new EditorGUI.DisabledScope(pending || EditorApplication.isCompiling ||
                    EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (candidates?.Count > 0) DrawCandidateSelection();
                    if (selectedId != null && GUILayout.Button(OmniL10n.Tr("Activate selected profile")))
                        EditorApplication.delayCall += ActivateSelected;
                    if (canRestore && GUILayout.Button(OmniL10n.Tr("Restore previous URP profile")))
                        EditorApplication.delayCall += RestorePrevious;
                }
            }
        }

        private void DrawCandidateSelection()
        {
            var rect = EditorGUILayout.GetControlRect();
            if (EditorGUI.DropdownButton(rect, new GUIContent(selectedId ?? OmniL10n.Tr("Select a URP profile")), FocusType.Keyboard))
            {
                var menu = new GenericMenu();
                foreach (var ranked in candidates)
                {
                    string id = ranked.Candidate?.Profile?.profileId ?? OmniL10n.Tr("Invalid profile");
                    string label = id + "  ·  " + ReasonLabel(ranked.RankReason);
                    if (ranked.RankReason == UrpProfileSelection.Reason.Detailed)
                        label = OmniL10n.Tr("Experimental candidates") + "/" + label;
                    if (ranked.Selectable)
                        menu.AddItem(new GUIContent(label), id == selectedId, () =>
                        {
                            selectedId = id;
                            EditorPrefs.SetString(PreferenceKey, id + "\n" + SelectionStamp(shownEnvironment, ranked.Candidate.Profile));
                        });
                    else
                        menu.AddDisabledItem(new GUIContent(label));
                }
                menu.DropDown(rect);
            }

            foreach (var blocked in candidates.Where(c => !c.Selectable))
                EditorGUILayout.LabelField($"{blocked.Candidate?.Profile?.profileId ?? OmniL10n.Tr("Invalid profile")}  ·  {blocked.BlockingReason}",
                    EditorStyles.wordWrappedMiniLabel);
            var selected = candidates.FirstOrDefault(c => c.Selectable && c.Candidate.Profile.profileId == selectedId);
            if (selected == null) return;
            string content = selected.SourceMatch == UrpProfileSelection.Match.Matching
                ? OmniL10n.Tr("Dependency contents match")
                : selected.SourceMatch == UrpProfileSelection.Match.Different
                    ? OmniL10n.Tr("Dependency contents differ") : OmniL10n.Tr("Dependency contents are unknown");
            EditorGUILayout.LabelField(ReasonLabel(selected.RankReason) + "  ·  " + content, EditorStyles.wordWrappedMiniLabel);
            if (selected.VerifiedHere != null)
                EditorGUILayout.LabelField(OmniL10n.Tr("Verified rendering cases") + "  " +
                    string.Join(", ", selected.VerifiedHere.testedCases), EditorStyles.wordWrappedMiniLabel);
        }

        private static string ReasonLabel(UrpProfileSelection.Reason reason)
        {
            switch (reason)
            {
                case UrpProfileSelection.Reason.ExactVerified: return OmniL10n.Tr("Exact match and rendering verified");
                case UrpProfileSelection.Reason.VerifiedHere: return OmniL10n.Tr("Rendering verified in this environment");
                case UrpProfileSelection.Reason.MatchingSources: return OmniL10n.Tr("Same dependency contents, rendering unverified");
                case UrpProfileSelection.Reason.SupportedDifference: return OmniL10n.Tr("Compatibility evidence available");
                case UrpProfileSelection.Reason.VersionDistance: return OmniL10n.Tr("Suggested by version proximity");
                case UrpProfileSelection.Reason.Detailed: return OmniL10n.Tr("Experimental candidate");
                default: return OmniL10n.Tr("Unavailable");
            }
        }

        private static string FindProfileRoot()
        {
#if OMNI_DEVELOPMENT
            if (!OmniProductPaths.IsPackage) return Path.GetFullPath(LocalCandidateRoot);
#endif
            return OmniProductPaths.CombineAbsolute("VersionedUrp~");
        }

        private void Refresh()
        {
            try
            {
                var active = UrpProfileActivation.ReadStatus();
                activeId = string.IsNullOrEmpty(active.activeProfile) ? "Legacy" : active.activeProfile;
                canRestore = !string.IsNullOrEmpty(active.previousJournal) || active.phase == "recovery-failed";
                pending = !string.IsNullOrEmpty(active.pendingJournal) && active.phase != "recovery-failed";
                store = new UrpProfileStore(FindProfileRoot());
                records = store.ReadCandidates().ToArray();
                var environment = shownEnvironment = Observe(records, fresh: false);
                environmentLabel = environment.UnityVersion + " · " + string.Join(" / ", environment.Packages
                    .Where(p => p.Name == UrpProfileCompatibility.Urp || p.Name == UrpProfileCompatibility.CoreRp)
                    .Select(p => (p.Name == UrpProfileCompatibility.Urp ? "URP " : "Core RP ") + p.Version));
                candidates = UrpProfileSelection.Rank(records, environment);
                status = candidates.Count == 0 ? OmniL10n.Tr("No URP profiles are available for this project.") : null;
                string saved = EditorPrefs.GetString(PreferenceKey, "");
                string id = saved.Split('\n')[0];
                var selected = string.IsNullOrEmpty(id)
                    ? UrpProfileSelection.SelectAutomatically(candidates, null)
                    : candidates.FirstOrDefault(c => c.Selectable && c.Candidate.Profile.profileId == id &&
                        saved == id + "\n" + SelectionStamp(environment, c.Candidate.Profile));
                selectedId = selected?.Candidate.Profile.profileId;
                if (selectedId == null && !string.IsNullOrEmpty(id))
                    status = OmniL10n.Tr("The saved profile or its environment changed. Select a profile again.");
            }
            catch (Exception error)
            {
                candidates = null;
                selectedId = null;
                status = error.Message;
            }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private void RestorePrevious()
        {
            try
            {
                if (!EditorUtility.DisplayDialog(OmniL10n.Tr("Restore previous URP profile"),
                    OmniL10n.Tr("Restore the previous Converter and Shader files. Material assignments are handled by the rendering controls."),
                    OmniL10n.Tr("Restore"), OmniL10n.Tr("Cancel")))
                    return;
                UrpProfileActivation.RestorePrevious();
                Refresh();
            }
            catch (Exception error) { status = error.Message; }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private void ActivateSelected()
        {
            try
            {
                var shown = candidates.Single(c => c.Selectable && c.Candidate.Profile.profileId == selectedId);
                bool hadRenderingEvidence = shown.VerifiedHere != null;
                if (!hadRenderingEvidence && !EditorUtility.DisplayDialog(OmniL10n.Tr("Activate URP profile"),
                    OmniL10n.Tr("This profile has no rendering verification for the current Unity and dependencies. Activate it for evaluation?"),
                    OmniL10n.Tr("Activate"), OmniL10n.Tr("Cancel")))
                    return;

                var candidate = store.ReadCandidate(selectedId);
                var observed = Observe(records, fresh: true);
                var ranked = UrpProfileSelection.Rank(new[] { candidate }, observed).SingleOrDefault();
                if (ranked?.Selectable != true)
                    throw new InvalidOperationException(ranked?.BlockingReason ?? "The selected profile cannot be used.");
                if (SelectionStamp(shownEnvironment, shown.Candidate.Profile) != SelectionStamp(observed, candidate.Profile) ||
                    (hadRenderingEvidence && ranked.VerifiedHere == null))
                {
                    Refresh();
                    status = OmniL10n.Tr("The selected profile or its environment changed. Review the candidates again.");
                    return;
                }
                var profile = candidate.Profile;
                var converter = store.Resolve(profile.converterManifest, "converter");
                var shaders = store.Resolve(profile.shadersManifest, "shaders");
                if (!UrpProfileManifestResolver.HashesMatch(converter.Hash, profile.converterResolvedHash) ||
                    !UrpProfileManifestResolver.HashesMatch(shaders.Hash, profile.shadersResolvedHash))
                    throw new InvalidDataException("The candidate files changed during profile validation.");
                Activate(profile.profileId, converter, shaders);
                status = OmniL10n.Tr("URP profile activation requested.");
                pending = !string.IsNullOrEmpty(UrpProfileActivation.ReadStatus().pendingJournal);
                if (!pending) Refresh();
            }
            catch (Exception error) { status = error.Message; }
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private static string SelectionStamp(UrpProfileSelection.Environment environment, UrpProfileCompatibility profile)
        {
            var parts = environment.Packages.OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => p.Name + "@" + p.Version + ":" + p.ContentSha256);
            string text = profile.profileId + "\n" + environment.UnityVersion + "\n" + environment.UnityRevision + "\n" +
                environment.RuntimeContract + "\n" + environment.InjectionSha256 + "\n" +
                profile.converterResolvedHash + "\n" + profile.shadersResolvedHash + "\n" + string.Join("\n", parts);
            return UrpProfileManifestResolver.FileHash(Encoding.UTF8.GetBytes(text));
        }

        internal static UrpProfileSelection.Environment Observe(IEnumerable<UrpProfileSelection.Candidate> records, bool fresh)
        {
            var available = new HashSet<string>(PackageInfo.GetAllRegisteredPackages().Select(p => p.name), StringComparer.Ordinal);
            var names = GetObservedPackageNames(records, Application.unityVersion).Where(available.Contains);
            var success = fresh
                ? UnityPackageObservation.TryObserve(names, out string version, out string revision, out var packages, out string error)
                : UnityPackageObservation.TryObserveCached(names, out version, out revision, out packages, out error);
            if (!success) throw new InvalidOperationException(error);
            return new UrpProfileSelection.Environment
            {
                UnityVersion = version, UnityRevision = revision, RuntimeContract = RuntimeContract,
                InjectionSha256 = PackageContentDigest.Compute(InjectionDirectory), ControllerInterfaceVersion = InterfaceVersion,
                Packages = packages.Select(p => p.Identity).ToArray()
            };
        }

        internal static IEnumerable<string> GetObservedPackageNames(IEnumerable<UrpProfileSelection.Candidate> records, string unity)
        {
            var profiles = records.Select(record => record?.Profile).Where(profile => profile != null).ToArray();
            var declared = profiles.SelectMany(profile => profile.dependencies ?? Array.Empty<UrpProfileCompatibility.Dependency>());
            // 描画記録には、変換器の配布に必要なパッケージ以外の試験用依存も含められます。
            var verified = profiles.SelectMany(profile => profile.verification ?? Array.Empty<UrpProfileCompatibility.Verification>())
                .Where(record => record?.status == "rendered" && record.unityVersion == unity)
                .SelectMany(record => record.dependencies ?? Array.Empty<UrpProfileCompatibility.Dependency>());
            return new[] { UrpProfileCompatibility.Urp, UrpProfileCompatibility.CoreRp }
                .Concat(declared.Concat(verified).Where(dependency => dependency != null).Select(dependency => dependency.name))
                .Distinct(StringComparer.Ordinal);
        }
    }
}
