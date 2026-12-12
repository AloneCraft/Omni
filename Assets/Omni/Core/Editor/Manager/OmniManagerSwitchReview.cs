using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Omni.Converter;
using Omni.Editor.Build;
using Omni.Editor.Manager.NativeDraw.Grass;
using Omni.Localization;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Mode = Omni.Editor.Manager.RadialRenderingSwitch.RenderingMode;

namespace Omni.Editor.Manager
{
    public sealed partial class OmniManagerWindow
    {
        private SwitchReview m_SwitchReview;
        /// <summary>
        /// 切替欄の「今できること」に出す結論です。判定を読み直したときだけ作り直します。
        /// 判定（<see cref="m_ProfileStatus"/>）は Domain Reload で消えるので、文も保存せず一緒に読み直します。
        /// </summary>
        [NonSerialized] private string m_ProfileConclusion;
        [NonSerialized] private string m_ProfileConclusionShort;
        private bool m_ShowReviewResources;
        private bool m_ShowReviewDetails;
        private Vector2 m_ReviewScroll;
        private OmniUrpProfiles.SwitchCandidate m_ProfileStatus;
        private bool m_ShowProfileDetails;
        private static string ProfileApprovalKey => "Omni.RenderingProfile.Approved." +
            UrpProfileManifestResolver.FileHash(Encoding.UTF8.GetBytes(Application.dataPath));
        private static string PendingProfileKey => ProfileApprovalKey + ".Pending";

        [Serializable]
        private sealed class PendingRenderingSwitch
        {
            public MaterialScanScope scope;
            public string stamp;
            public string review;
            public string[] diagnosticMaterials;
            public string journal;
            public bool requireConverter;
            public string grass;
        }

        /// <summary>確認画面に表示した対象と、適用前の再照合に使う状態です。</summary>
        private sealed class SwitchReview
        {
            internal Mode Mode;
            internal MaterialScanScope Scope;
            internal IReadOnlyList<MaterialEntry> Entries;
            internal IReadOnlyList<string> ShaderUpdates;
            internal string Current;
            internal string Target;
            internal string Materials;
            internal string Cameras;
            internal string MaterialCheck;
            internal string HardMaterialIssues;
            internal string[] DiagnosticMaterials;
            internal string BlockedReason;
            internal RendererResourceReview Resources;
            internal OmniUrpProfiles.SwitchCandidate Profile;
            internal bool ConfirmProfile;
            internal bool RequiresConverter;
            internal bool PrepareProfile;
            internal bool PrepareGrass;
            /// <summary>前に承認した環境があり、Unity・URP・変換器のどれかが変わったため確認し直すときです。</summary>
            internal bool EnvironmentChanged;
        }

        /// <summary>
        /// 変換器の判定を、利用者が読む一文にします。ID やハッシュは含めません。
        /// </summary>
        internal static string DescribeProfileConclusion(
            OmniUrpProfiles.SwitchCandidate profile, bool preparing, bool approved, bool approvedBefore)
        {
            if (preparing) return OmniL10n.Tr("Preparing the Omni converter. Assets are not changed until it is ready.");
            if (profile == null) return OmniL10n.Tr("Checking Omni compatibility…");
            string cause = OmniManagerProfileCause.Short(profile);
            if (cause != null)
                return OmniL10n.Tr("Cannot switch to logarithmic rendering: {0}", cause);
            if (profile.Problem != null)
                return profile.MatchCount >= 2
                    ? OmniL10n.Tr("Logarithmic rendering cannot start: more than one Omni converter matches.")
                    : OmniL10n.Tr("Logarithmic rendering cannot start yet: no usable Omni converter was identified.");
            if (approved) return OmniL10n.Tr("Logarithmic rendering is available.");
            return approvedBefore
                ? OmniL10n.Tr("Unity or URP changed. Confirm the Omni converter again before switching.")
                : OmniL10n.Tr("Logarithmic rendering is available. The first switch asks you to confirm the Omni converter.");
        }

        /// <summary>
        /// 切替欄の 1 行に収まる、短い結論です。全文（<see cref="DescribeProfileConclusion"/>）はツールチップと通知に出します。
        /// </summary>
        internal static string DescribeProfileConclusionShort(
            OmniUrpProfiles.SwitchCandidate profile, bool preparing, bool approved, bool approvedBefore)
        {
            if (preparing) return OmniL10n.Tr("Preparing the Omni converter");
            if (profile == null) return OmniL10n.Tr("Checking Omni compatibility…");
            string cause = OmniManagerProfileCause.Short(profile);
            if (cause != null) return cause;
            if (profile.Problem != null)
                return profile.MatchCount >= 2
                    ? OmniL10n.Tr("Cannot choose one Omni converter")
                    : OmniL10n.Tr("Cannot switch to logarithmic yet");
            if (approved) return OmniL10n.Tr("Logarithmic rendering is available");
            return approvedBefore
                ? OmniL10n.Tr("Available (confirm the converter again)")
                : OmniL10n.Tr("Available (confirm the converter first)");
        }

        private bool CanReviewSwitch(MaterialsTab materials, bool allowGrassResume = false) =>
            !m_SwitchPending && string.IsNullOrEmpty(SessionState.GetString(PendingProfileKey, "")) &&
            (allowGrassResume || !IsGrassResumePending) &&
            !EditorApplication.isPlayingOrWillChangePlaymode &&
            !EditorApplication.isCompiling && !EditorApplication.isUpdating &&
            materials != null && !materials.ScopeRefreshPending && !materials.SceneRefreshPending;

        private static string ModeLabel(Mode mode) => mode == Mode.Logarithmic
            ? OmniL10n.Tr("Logarithmic Rendering")
            : OmniL10n.Tr("Standard Rendering");

        internal static string CameraRenderingLabel(in RadialRenderingSwitch.State cameras)
        {
            if (cameras.CamerasTotal == 0)
                return OmniL10n.Tr("No cameras");

            int logarithmic = cameras.CamerasWithRadialEnabled;
            int standard = cameras.CamerasTotal - logarithmic;
            string mode = logarithmic == 0 ? ModeLabel(Mode.Standard)
                : standard == 0 ? ModeLabel(Mode.Logarithmic)
                : OmniL10n.Tr("Mixed rendering");
            return OmniL10n.Tr("{0} (standard {1} / logarithmic {2})", mode, standard, logarithmic);
        }

        internal static string MaterialRenderingLabel(MaterialRenderingComposition composition)
        {
            string counts = OmniL10n.Tr("Standard {0} / Logarithmic {1}",
                composition.StandardMaterials, composition.RadialMaterials);
            if (composition.StandardMaterials > 0 && composition.RadialMaterials > 0)
                counts = OmniL10n.Tr("Mixed ({0})", counts);
            if (composition.DiagnosticMaterials > 0 || composition.UnresolvedMaterials > 0)
                return OmniL10n.Tr("{0} / Diagnostic {1} / Unresolved {2}", counts,
                    composition.DiagnosticMaterials, composition.UnresolvedMaterials);
            return counts;
        }

        private string CurrentRenderingLabel(MaterialsTab materials, in RadialRenderingSwitch.State cameras)
        {
            if (m_SwitchPending) return OmniL10n.Tr("Processing...");
            if (materials == null || materials.ScopeRefreshPending || materials.SceneRefreshPending)
                return OmniL10n.Tr("Scanning...");

            MaterialRenderingComposition composition = materials.RenderingCompositionSnapshot;
            if (IsRadialSelected(composition.IsRadialComplete, in cameras))
            {
                return composition.IsRadialWithWarnings
                    ? OmniL10n.Tr("Logarithmic (warnings {0})", composition.DiagnosticMaterials)
                    : ModeLabel(Mode.Logarithmic);
            }
            if (composition.IsFullyStandard && cameras.CamerasWithRadialEnabled == 0)
                return ModeLabel(Mode.Standard);
            if (composition.SwitchTargetMaterials == 0 && cameras.CamerasTotal == 0)
                return OmniL10n.Tr("No switch targets");
            return OmniL10n.Tr("Mixed rendering");
        }

        private void OpenSwitchReview(Mode mode, MaterialsTab materials)
        {
            if (!CanReviewSwitch(materials))
                return;

            m_ReviewScroll = Vector2.zero;
            m_ShowReviewResources = false;
            m_ShowReviewDetails = false;
            if (TryBuildSwitchReview(mode, materials))
                GUIUtility.ExitGUI();
        }

        private bool TryBuildSwitchReview(Mode mode, MaterialsTab materials)
        {
            try
            {
                BuildSwitchReview(mode, materials);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                ShowNotification(new GUIContent(OmniL10n.Tr("Review failed: {0}", exception.Message)));
                return false;
            }
        }

        private void BuildSwitchReview(Mode mode, MaterialsTab materials)
        {
            MaterialScanScope scope = materials.ScanScope;
            MaterialRenderingComposition composition = materials.RenderingCompositionSnapshot;
            RadialSceneState materialState = materials.RadialSceneStateSnapshot;
            RadialRenderingSwitch.State cameras = RadialRenderingSwitch.ScanCameras(in materialState);
            bool logarithmic = mode == Mode.Logarithmic;
            int materialChanges = composition.RadialMaterials - composition.NativeMaterials +
                composition.DiagnosticMaterials;
            string materialCheck = string.Empty;
            string blockedReason = string.Empty;
            string hardMaterialIssues = string.Empty;
            string[] diagnosticMaterials = Array.Empty<string>();
            OmniUrpProfiles.SwitchCandidate profile = null;
            bool requiresConverter = false;
            bool prepareProfile = false;
            bool prepareGrass = false;
            if (logarithmic)
            {
                if (!OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(out string dotsReason))
                    blockedReason = dotsReason;
                else if (scope == MaterialScanScope.LoadedScenes &&
                    OmniComparisonAssets.TryFindLoadedComparisonScene(out string scene))
                    blockedReason = OmniL10n.Tr("Comparison Scene is open: {0}. Close it before applying logarithmic rendering.", scene);
                // 生成は適用時に行います。確認では変換候補と診断候補だけを数えます。
                OmniMaterialShaderSwitchService.Plan plan = scope == MaterialScanScope.ProjectAssets
                    ? OmniMaterialShaderSwitchService.Analyze(CollectProjectSwitchMaterials(materials))
                    : OmniMaterialShaderSwitchService.AnalyzeLoadedScenesForReview();
                materialChanges = plan.Items.Count + plan.BuiltInItems.Count + plan.DiagnosticItems.Count;
                if (plan.DiagnosticItems.Count != 0)
                {
                    materialCheck = OmniL10n.Tr("Diagnostic candidates before generation: {0}", plan.DiagnosticItems.Count);
                    diagnosticMaterials = plan.DiagnosticItems.Select(item => JsonUtility.ToJson(new ReviewMaterial
                    {
                        id = GlobalObjectId.GetGlobalObjectIdSlow(item.OriginalMaterial).ToString(),
                        content = item.StateHash,
                        locations = item.AssetPath,
                    })).ToArray();
                }
                if (plan.HardIssues.Count != 0)
                    materialCheck = hardMaterialIssues = string.Join("\n", plan.HardIssues);
                profile = OmniUrpProfiles.ReadSwitchCandidate(fresh: true);
                m_ProfileStatus = profile;
                UpdateProfileConclusion();
                if (!string.IsNullOrEmpty(profile.Problem))
                    blockedReason = profile.Problem;
                else
                {
                    var deployment = UrpProfileActivation.ReadStatus();
                    if (!string.IsNullOrEmpty(deployment.pendingJournal))
                        blockedReason = OmniL10n.Tr("A converter change is pending. Check its status before switching.");
                    else
                    {
                        var bundled = new HashSet<string>(profile.ResolveBundledShaders().Paths, StringComparer.Ordinal);
                        requiresConverter = RequiresConverter(plan, bundled) || materials.ShaderUpdatesSnapshot.Count != 0;
                        prepareProfile = deployment.activeProfile != profile.Profile.profileId ||
                            (requiresConverter && deployment.ConverterProfile != profile.Profile.profileId);
                        prepareGrass = GrassManagerOperation.NeedsPreparation(scope);
                    }
                }
            }

            m_SwitchReview = new SwitchReview
            {
                Mode = mode,
                Scope = scope,
                Entries = materials.MaterialEntriesForTesting,
                ShaderUpdates = logarithmic ? materials.ShaderUpdatesSnapshot : Array.Empty<string>(),
                Current = CurrentRenderingLabel(materials, in cameras),
                Target = DescribeLoadedSceneTarget(),
                Materials = logarithmic
                    ? OmniL10n.Tr("Materials to switch: {0}", materialChanges)
                    : OmniL10n.Tr("Materials to restore: {0}", materialChanges),
                Cameras = logarithmic
                    ? OmniL10n.Tr("RadialCamera: add to {0}, enable on {1}",
                        cameras.CamerasWithoutRadial, cameras.CamerasWithRadialDisabled)
                    : OmniL10n.Tr("RadialCamera: disable on {0}", cameras.CamerasWithRadialEnabled),
                MaterialCheck = materialCheck,
                HardMaterialIssues = hardMaterialIssues,
                DiagnosticMaterials = diagnosticMaterials,
                BlockedReason = blockedReason,
                Profile = profile,
                ConfirmProfile = profile?.Profile != null && (prepareProfile || !IsApprovedProfile(profile)),
                RequiresConverter = requiresConverter,
                PrepareProfile = prepareProfile,
                PrepareGrass = prepareGrass,
                EnvironmentChanged = profile?.Profile != null && !IsApprovedProfile(profile) &&
                    !string.IsNullOrEmpty(EditorPrefs.GetString(ProfileApprovalKey, "")),
                Resources = RendererResourceReview.Read(mode, restoreSharedResources:
                    scope == MaterialScanScope.LoadedScenes
                        ? !composition.IsFullyStandard || cameras.CamerasWithRadialEnabled > 0
                        : !composition.IsFullyStandard && materials.SwitchTargetCount > 0),
            };
        }

        private static bool RequiresConverter(OmniMaterialShaderSwitchService.Plan plan, HashSet<string> bundled)
        {
            const string root = OmniGeneratedAssetPaths.UserDataRoot + "/";
            bool ContainsOutput(string path) => !string.IsNullOrEmpty(path) && path.StartsWith(root, StringComparison.Ordinal) &&
                bundled.Contains(path.Substring(root.Length));

            bool HasBundledSource(Shader source)
            {
                string path = AssetDatabase.GetAssetPath(source);
                return !string.IsNullOrEmpty(path) && path.StartsWith("Packages/", StringComparison.Ordinal) &&
                    ContainsOutput(RadialMaterialConverter.GetOmniOutputPath(path));
            }

            return plan.Items.Any(item => !HasBundledSource(item.SourceShader) &&
                       !ContainsOutput(AssetDatabase.GetAssetPath(item.TargetShader))) ||
                plan.BuiltInItems.Any(item => !HasBundledSource(item.SourceShader) &&
                       !ContainsOutput(AssetDatabase.GetAssetPath(item.TargetShader))) ||
                plan.DiagnosticItems.Any(item => !HasBundledSource(item.SourceShader)) ||
                !ContainsOutput(RadialMaterialConverter.GetOmniOutputPath(OmniSsaoResourceAdapter.SourceShaderPath)) ||
                (OmniScreenSpaceShadowsAdapter.LoadAllFeatures().Count != 0 &&
                    !ContainsOutput(RadialMaterialConverter.GetOmniOutputPath(OmniScreenSpaceShadowsAdapter.SourceShaderPath)));
        }

        private static bool IsApprovedProfile(OmniUrpProfiles.SwitchCandidate candidate) =>
            candidate.Profile != null && candidate.Problem == null &&
            EditorPrefs.GetString(ProfileApprovalKey, "") == candidate.Stamp &&
            UrpProfileActivation.ReadStatus().activeProfile == candidate.Profile.profileId;

        private static string RequireApprovedRenderingProfile(bool requireConverter)
        {
            var candidate = OmniUrpProfiles.ReadSwitchCandidate(fresh: true);
            if (candidate.Problem != null)
                throw new InvalidOperationException(candidate.Problem);
            if (!IsApprovedProfile(candidate) || (requireConverter && UrpProfileActivation.ReadActiveConverter() == null))
                throw new InvalidOperationException(OmniL10n.Tr("Review the converter and rendering changes before switching."));
            return candidate.Stamp;
        }

        private void RefreshRenderingProfile()
        {
            if (this == null) return;
            m_ProfileStatus = OmniUrpProfiles.ReadSwitchCandidate(fresh: false);
            UpdateProfileConclusion();
            RefreshRendererResourceAttention();
            Repaint();
        }

        /// <summary>承認の照合はファイルを読むので、判定を読み直したときだけ行い、結果を覚えます。</summary>
        private void UpdateProfileConclusion()
        {
            OmniUrpProfiles.SwitchCandidate profile = m_ProfileStatus;
            bool approved = false;
            try { approved = profile?.Profile != null && profile.Problem == null && IsApprovedProfile(profile); }
            catch (Exception error) when (error is System.IO.IOException || error is InvalidOperationException ||
                error is System.IO.InvalidDataException || error is UnauthorizedAccessException)
            {
                approved = false;
            }
            bool approvedBefore = !string.IsNullOrEmpty(EditorPrefs.GetString(ProfileApprovalKey, ""));
            m_ProfileConclusion = DescribeProfileConclusion(profile, preparing: false, approved, approvedBefore);
            m_ProfileConclusionShort = DescribeProfileConclusionShort(profile, preparing: false, approved, approvedBefore);
        }

        private bool IsPreparingProfile => !string.IsNullOrEmpty(SessionState.GetString(PendingProfileKey, ""));

        private string ProfileConclusionText(bool shortForm)
        {
            if (IsPreparingProfile)
                return shortForm ? DescribeProfileConclusionShort(m_ProfileStatus, true, false, false)
                    : DescribeProfileConclusion(m_ProfileStatus, true, false, false);
            return shortForm
                ? m_ProfileConclusionShort ?? DescribeProfileConclusionShort(null, false, false, false)
                : m_ProfileConclusion ?? DescribeProfileConclusion(null, false, false, false);
        }

        /// <summary>
        /// 変換器を特定できないときの説明を通知パネルへ足します。切替欄は高さが固定なので、長い説明はここに出します。
        /// </summary>
        private void CollectRenderingProfileNotice(List<OmniManagerNotice> notices)
        {
            OmniUrpProfiles.SwitchCandidate profile = m_ProfileStatus;
            m_ProfileNotice = null;
            if (profile?.Problem == null || IsPreparingProfile) return;
            bool candidatesMissing = OmniUrpProfiles.IsDevelopmentCandidateRootMissing();
            OmniManagerProfileCause.Action action = OmniManagerProfileCause.ActionFor(profile, candidatesMissing);
            // 照合した環境の一覧（サポートへ伝える情報）は詳細に畳みます。通知のコピーには詳細も入ります。
            m_ProfileNotice = new OmniManagerNotice(OmniNoticeSeverity.Warning,
                OmniManagerProfileCause.Explain(profile, candidatesMissing),
                actionLabel: action.Label, action: action.Run, details: profile.Describe());
            notices.Add(m_ProfileNotice);
        }

        /// <summary>変換器を決められない理由の通知です。「理由と対処」で、通知パネルをこの項目まで送ります。</summary>
        [NonSerialized] private OmniManagerNotice m_ProfileNotice;
        [NonSerialized] private float m_ProfileNoticeY = -1f;

        private void ScrollToProfileNotice()
        {
            if (m_ProfileNoticeY >= 0f) m_NoticeScroll.y = m_ProfileNoticeY;
            Repaint();
        }

        private void RefreshRenderingProfileAfterPackagesChanged(UnityEditor.PackageManager.PackageRegistrationEventArgs _) =>
            ScheduleDelayCall(RefreshRenderingProfile);

        /// <summary>
        /// シェーダータブの上に出す、変換器の判定です。結論は切替欄と同じ文で、詳しい説明は通知パネルにあります。
        /// ID とハッシュは「判定の詳細」を開いたときだけ出します。
        /// </summary>
        internal void DrawRenderingProfileStatus(OmniUrpProfiles manualProfiles = null)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var profile = m_ProfileStatus;
                string urp = profile?.Environment?.Packages.FirstOrDefault(p => p.Name == UrpProfileCompatibility.Urp)?.Version;
                DrawReviewLine(OmniL10n.Tr("Unity {0} · Project URP {1}", Application.unityVersion, urp ?? "—"));
                DrawReviewLine(ProfileConclusionText(shortForm: false));
                m_ShowProfileDetails = EditorGUILayout.Foldout(m_ShowProfileDetails, OmniL10n.Tr("Compatibility details"), true);
                if (m_ShowProfileDetails)
                {
                    DrawDetailLine(OmniL10n.Tr("Omni converter"), profile?.Profile?.profileId ?? (profile == null
                        ? OmniL10n.Tr("Checking…")
                        : profile.MatchCount >= 2 ? OmniL10n.Tr("Not identified (2 or more matches)")
                        : profile.MatchCount == 0 ? OmniL10n.Tr("Not identified (no matches)")
                        : OmniL10n.Tr("Not identified (could not check)")));
                    if (profile?.Environment != null)
                    {
                        DrawDetailLine(OmniL10n.Tr("Unity revision"), profile.Environment.UnityRevision);
                        // パッケージ名は長いので、名前の行の下に指紋を折り返して出します。
                        foreach (var package in profile.Environment.Packages)
                            EditorGUILayout.SelectableLabel(package.Name + " " + package.Version + "\n" + package.ContentSha256,
                                EditorStyles.wordWrappedMiniLabel, GUILayout.Height(EditorGUIUtility.singleLineHeight * 2f));
                    }
                    if (profile != null && GUILayout.Button(OmniL10n.Tr("Copy status"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        GUIUtility.systemCopyBuffer = profile.Describe();
                    manualProfiles?.Draw();
                }
            }
        }

        private static void DrawDetailLine(string label, string value) =>
            EditorGUILayout.LabelField(label, value, EditorStyles.wordWrappedMiniLabel);

        private static string ReviewFingerprint(SwitchReview review)
        {
            var entries = review.Entries.Where(entry => entry.SourceMaterial != null)
                .Select(entry => JsonUtility.ToJson(new ReviewMaterial
                {
                    id = GlobalObjectId.GetGlobalObjectIdSlow(entry.SourceMaterial).ToString(),
                    content = EditorJsonUtility.ToJson(entry.SourceMaterial),
                    locations = string.Join("\n", entry.UsageLocations.OrderBy(x => x, StringComparer.Ordinal)),
                })).OrderBy(x => x, StringComparer.Ordinal);
            var scenes = Enumerable.Range(0, UnityEngine.SceneManagement.SceneManager.sceneCount)
                .Select(UnityEngine.SceneManagement.SceneManager.GetSceneAt)
                .Select(scene => scene.handle + ":" + scene.path + ":" + scene.name);
            string text = string.Join("\n", review.Target, review.Materials, review.Cameras, review.HardMaterialIssues,
                review.Resources.Fingerprint(), string.Join("\n", scenes), string.Join("\n", entries),
                string.Join("\n", review.ShaderUpdates));
            return UrpProfileManifestResolver.FileHash(Encoding.UTF8.GetBytes(text));
        }

        /// <summary>同じ対象で、変換器の準備によって解消した診断候補だけは再確認を求めない。</summary>
        internal static bool CanResumePreparedReview(string previous, string current, string[] previousDiagnostics,
            string[] currentDiagnostics) =>
            previous == current && previousDiagnostics != null && currentDiagnostics != null &&
            new HashSet<string>(previousDiagnostics, StringComparer.Ordinal).IsSupersetOf(currentDiagnostics);

        [Serializable]
        private sealed class ReviewMaterial
        {
            public string id;
            public string content;
            public string locations;
        }

        private void ApplyReviewedProfile(SwitchReview review)
        {
            var pending = new PendingRenderingSwitch
            {
                stamp = review.Profile.Stamp,
                review = ReviewFingerprint(review),
                diagnosticMaterials = review.DiagnosticMaterials,
                scope = review.Scope,
                requireConverter = review.RequiresConverter,
            };
            m_SwitchPending = true;
            ScheduleDelayCall(() =>
            {
                if (this == null) return;
                try
                {
                    var materials = MaterialsTabForTesting;
                    if (materials == null || materials.ScanScope != pending.scope ||
                        materials.ScopeRefreshPending || materials.SceneRefreshPending ||
                        !ReferenceEquals(review.Entries, materials.MaterialEntriesForTesting))
                        throw new InvalidOperationException(OmniL10n.Tr("The changes were updated. Review them before applying."));
                    var candidate = OmniUrpProfiles.ReadSwitchCandidate(fresh: true);
                    if (candidate.Stamp != pending.stamp || candidate.Problem != null)
                        throw new InvalidOperationException(candidate.Problem ??
                            OmniL10n.Tr("The changes were updated. Review them before applying."));
                    if (review.PrepareProfile)
                    {
                        Action stageGrass = null;
                        if (review.PrepareGrass)
                        {
                            string scene = GrassResumeScene();
                            stageGrass = () =>
                            {
                                GrassManagerOperation.StagePreparation(pending.scope);
                                pending.grass = JsonUtility.ToJson(
                                    CaptureGrassResume(pending.scope, scene, pending.stamp, pending.requireConverter));
                            };
                        }
                        pending.journal = candidate.PrepareSwitch(review.RequiresConverter, stageGrass);
                    }
                    SessionState.SetString(PendingProfileKey, JsonUtility.ToJson(pending));
                }
                catch (Exception error)
                {
                    m_SwitchFailureReason = error.Message;
                }
                finally
                {
                    m_SwitchPending = false;
                    Repaint();
                }
            });
        }

        private void ContinueProfileSwitch()
        {
            string serialized = SessionState.GetString(PendingProfileKey, "");
            if (string.IsNullOrEmpty(serialized) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            var materials = MaterialsTabForTesting;
            if (materials == null || materials.ScopeRefreshPending || materials.SceneRefreshPending)
                return;
            try
            {
                var state = UrpProfileActivation.ReadStatus();
                if (!string.IsNullOrEmpty(state.pendingJournal) && state.phase != "recovery-failed")
                    return;
                var pending = JsonUtility.FromJson<PendingRenderingSwitch>(serialized);
                var candidate = OmniUrpProfiles.ReadSwitchCandidate(fresh: true);
                m_ProfileStatus = candidate;
                if (candidate.Problem != null || candidate.Stamp != pending.stamp ||
                    state.activeProfile != candidate.Profile.profileId ||
                    (!string.IsNullOrEmpty(pending.journal) && state.previousJournal != pending.journal) ||
                    !string.IsNullOrEmpty(state.pendingJournal) ||
                    (pending.requireConverter && UrpProfileActivation.ReadActiveConverter() == null))
                    throw new InvalidOperationException(candidate.Problem ??
                        OmniL10n.Tr("Omni converter preparation did not complete. Review the converter status before switching."));
                if (materials.ScanScope != pending.scope)
                {
                    materials.SetScanScope(pending.scope);
                    return;
                }
                BuildSwitchReview(Mode.Logarithmic, materials);
                SwitchReview review = m_SwitchReview;
                PendingGrassRenderingSwitch grass = null;
                if (!string.IsNullOrEmpty(pending.grass))
                {
                    grass = JsonUtility.FromJson<PendingGrassRenderingSwitch>(pending.grass);
                    if (grass.IsWaitingForReload(GrassResumeDomain)) return;
                    RequireMatchingGrassResume(grass, materials.ScanScope, candidate.Stamp);
                }
                EditorPrefs.SetString(ProfileApprovalKey, pending.stamp);
                SessionState.EraseString(PendingProfileKey);
                UpdateProfileConclusion();
                review.ConfirmProfile = !IsApprovedProfile(review.Profile);
                if (review.Profile.Stamp == pending.stamp && string.IsNullOrEmpty(review.BlockedReason) &&
                    (!review.RequiresConverter || pending.requireConverter) &&
                    CanResumePreparedReview(pending.review, ReviewFingerprint(review),
                        pending.diagnosticMaterials, review.DiagnosticMaterials))
                {
                    m_SwitchReview = null;
                    RequestSwitch(review.Mode, review.Scope, review.Entries, grass, pending.requireConverter, review.ShaderUpdates);
                }
                else
                {
                    m_SwitchFailureReason = OmniL10n.Tr("The changes were updated. Review them before applying.");
                }
            }
            catch (Exception error)
            {
                SessionState.EraseString(PendingProfileKey);
                m_SwitchReview = null;
                m_SwitchFailureReason = error.Message;
                UpdateProfileConclusion();
            }
            Repaint();
        }

        private void DrawSwitchReview()
        {
            SwitchReview review = m_SwitchReview;
            MaterialsTab materials = MaterialsTabForTesting;
            bool ready = CanReviewSwitch(materials) && materials.ScanScope == review.Scope;
            using (var scroll = new EditorGUILayout.ScrollViewScope(m_ReviewScroll))
            {
                m_ReviewScroll = scroll.scrollPosition;
                EditorGUILayout.Space(8);
                EditorGUILayout.LabelField(OmniL10n.Tr("Review rendering changes"), EditorStyles.largeLabel);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawReviewLine(OmniL10n.Tr("Current: {0}  →  After applying: {1}", review.Current, ModeLabel(review.Mode)));

                if (review.ConfirmProfile)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField(OmniL10n.Tr("Prepare Omni for this environment"), EditorStyles.boldLabel);
                        if (review.EnvironmentChanged)
                            DrawReviewLine(OmniL10n.Tr("Unity, URP or the Omni converter changed since you last confirmed."));
                        if (review.RequiresConverter && review.PrepareProfile)
                            DrawReviewLine(OmniL10n.Tr("Some targets need shader generation. Omni will prepare the converter for the project's URP."));
                        else
                            DrawReviewLine(OmniL10n.Tr("Omni will use the bundled shaders that match the project's URP."));
                        DrawReviewLine(OmniL10n.Tr("You will confirm again when the environment or converter changes."));
                    }
                }
                if (review.Mode == Mode.Logarithmic)
                {
                    if (review.PrepareGrass && review.RequiresConverter && review.PrepareProfile)
                        DrawReviewLine(OmniL10n.Tr("Unity recompiles once for the converter and Grass. The switch continues automatically."));
                    else if (review.PrepareGrass)
                        DrawReviewLine(OmniL10n.Tr("Unity recompiles for Grass. The switch continues automatically."));
                    else if (review.RequiresConverter && review.PrepareProfile)
                        DrawReviewLine(OmniL10n.Tr("Unity recompiles once for the converter. The switch continues automatically."));
                    else
                        DrawReviewLine(OmniL10n.Tr("Switching these targets does not recompile C# scripts."));
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("Switch target"), EditorStyles.boldLabel);
                    DrawReviewLine(review.Target);
                    DrawReviewLine(review.Materials);
                    if (review.ShaderUpdates.Count != 0)
                        DrawReviewLine(OmniL10n.Tr("Logarithmic Shaders to update: {0}", review.ShaderUpdates.Count) +
                            "\n" + string.Join("\n", review.ShaderUpdates));
                    if (review.Scope == MaterialScanScope.LoadedScenes)
                        DrawReviewLine(OmniL10n.Tr("Changes to shared Materials also affect other Scenes that use them."));
                    DrawReviewLine(review.Cameras);
                    if (!string.IsNullOrEmpty(review.MaterialCheck))
                        EditorGUILayout.HelpBox(review.MaterialCheck, MessageType.Warning);
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("Project-wide rendering settings"), EditorStyles.boldLabel);
                    DrawReviewLine(OmniL10n.Tr("These settings also affect other Scenes in the project."));
                    if ((OmniRenderingModeSettings.Mode == OmniRenderingModeSettings.RenderingMode.Logarithmic)
                        != (review.Mode == Mode.Logarithmic))
                    {
                        DrawReviewLine(review.Mode == Mode.Logarithmic
                            ? OmniL10n.Tr("Enable automatic RadialCamera setup for opening Scenes, Play and Build.")
                            : OmniL10n.Tr("Turn off automatic RadialCamera setup."));
                    }
                    if (review.Resources.HasShadowDetails)
                    {
                        m_ShowReviewResources = EditorGUILayout.Foldout(m_ShowReviewResources,
                            OmniL10n.Tr("Screen-space shadows"), true);
                        if (m_ShowReviewResources) review.Resources.DrawShadowDetails();
                    }
                }

                if (!string.IsNullOrEmpty(review.BlockedReason))
                    EditorGUILayout.HelpBox(review.BlockedReason, MessageType.Error);

                m_ShowReviewDetails = EditorGUILayout.Foldout(m_ShowReviewDetails, OmniL10n.Tr("Detailed diagnostics"), true);
                if (m_ShowReviewDetails)
                {
                    RadialRenderingSwitch.State state = m_RadialSwitchStateCache?.State ?? default;
                    if (m_Notices == null || Event.current.type == EventType.Layout)
                        RebuildNotices(in state, materials, includeRendererSettings: false);
                    DrawNoticePanel(0, NoticePanelMinHeight);
                }
#if OMNI_DEVELOPMENT
                if (review.Mode == Mode.Logarithmic)
                    DrawReviewLine(OmniDevelopmentSwitchNotice.ConfirmationMessage());
#endif
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(OmniL10n.Tr("Back"), GUILayout.ExpandWidth(false)))
                {
                    m_SwitchReview = null;
                    GUIUtility.ExitGUI();
                }
                bool stale = !ready || !ReferenceEquals(review.Entries, materials.MaterialEntriesForTesting);
                bool rendererBlocked = review.Mode == Mode.Logarithmic && RendererResourcesBlockApply;
                if (rendererBlocked && GUILayout.Button(OmniL10n.Tr("See rendering settings notice"), GUILayout.ExpandWidth(false)))
                {
                    m_SwitchReview = null;
                    ScrollToRendererResourceNotice();
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(!ready || rendererBlocked || (!stale && !string.IsNullOrEmpty(review.BlockedReason))))
                {
                    string label = stale ? OmniL10n.Tr("Review latest changes")
                        : review.RequiresConverter && review.PrepareProfile ? OmniL10n.Tr("Apply converter and switch")
                        : review.Mode == Mode.Logarithmic ? OmniL10n.Tr("Apply Logarithmic Rendering")
                        : OmniL10n.Tr("Apply Standard Rendering");
                    Color previous = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.40f, 0.71f, 1f);
                    bool clicked = GUILayout.Button(label, GUILayout.ExpandWidth(false), GUILayout.Height(26f));
                    GUI.backgroundColor = previous;
                    if (clicked)
                    {
                        if (!TryBuildSwitchReview(review.Mode, materials))
                            return;
                        if (!stale && review.Target == m_SwitchReview.Target &&
                            review.Cameras == m_SwitchReview.Cameras &&
                            review.Materials == m_SwitchReview.Materials &&
                            review.MaterialCheck == m_SwitchReview.MaterialCheck &&
                            review.Profile?.Stamp == m_SwitchReview.Profile?.Stamp &&
                            review.ConfirmProfile == m_SwitchReview.ConfirmProfile &&
                            review.RequiresConverter == m_SwitchReview.RequiresConverter &&
                            review.PrepareProfile == m_SwitchReview.PrepareProfile &&
                            review.PrepareGrass == m_SwitchReview.PrepareGrass &&
                            string.IsNullOrEmpty(m_SwitchReview.BlockedReason) &&
                            review.Resources.Equals(m_SwitchReview.Resources))
                        {
                            if (review.ConfirmProfile) ApplyReviewedProfile(review);
                            else RequestSwitch(review.Mode, review.Scope, review.Entries, requireConverter: review.RequiresConverter,
                                reviewedShaderUpdates: review.ShaderUpdates);
                            m_SwitchReview = null;
                        }
                        else
                        {
                            ShowNotification(new GUIContent(OmniL10n.Tr("The changes were updated. Review them before applying.")));
                        }
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        private static void DrawReviewLine(string label) =>
            EditorGUILayout.LabelField(label, EditorStyles.wordWrappedLabel);
    }

    /// <summary>変換や保存を行わずに、共有描画設定の現在値と適用予定を読み取ります。</summary>
    internal readonly struct RendererResourceReview
    {
        private readonly string m_Motion;
        private readonly string m_Ssao;
        private readonly string m_Shadows;
        private readonly int m_Changes;
        internal string MotionIssue { get; }
        internal string SsaoIssue { get; }
        internal UniversalRendererData SsaoRenderer { get; }
        internal bool MotionReady { get; }
        internal bool SsaoReady { get; }
        internal bool NeedsAutomaticConfiguration { get; }
        internal Shader MotionOverride { get; }
        internal Shader SsaoOverride { get; }
        internal bool HasShadowDetails => m_Shadows != null;
        internal string Fingerprint() => string.Join("\n", m_Motion, m_Ssao, m_Shadows, m_Changes);

        private RendererResourceReview(string motion, string ssao, string shadows, int changes,
            bool motionReady = false, bool ssaoReady = false, string motionIssue = null, string ssaoIssue = null,
            UniversalRendererData ssaoRenderer = null, bool needsAutomaticConfiguration = false,
            Shader motionOverride = null, Shader ssaoOverride = null)
        {
            m_Motion = motion;
            m_Ssao = ssao;
            m_Shadows = shadows;
            m_Changes = changes;
            MotionReady = motionReady;
            SsaoReady = ssaoReady;
            MotionIssue = motionIssue;
            SsaoIssue = ssaoIssue;
            SsaoRenderer = ssaoRenderer;
            NeedsAutomaticConfiguration = needsAutomaticConfiguration;
            MotionOverride = motionOverride;
            SsaoOverride = ssaoOverride;
        }

        internal static RendererResourceReview Read(Mode mode, bool restoreSharedResources = true,
            bool includeShadows = true)
        {
            string installed = OmniL10n.Tr("Configured");
            string automatic = OmniL10n.Tr("Configured automatically on switch");
            string retained = OmniL10n.Tr("Keep current setting");
            string restore = OmniL10n.Tr("Restore URP version on switch");
            bool motionReady = OmniUniversalRendererResourceInstaller.TryValidateInstalled(out string motionError);
            bool ssaoReady = OmniSsaoResourceAdapter.TryValidateInstalled(out _);
            bool ssaoConnected = ssaoReady || OmniSsaoResourceAdapter.IsConnectedToGenerated();
            List<ScriptableRendererFeature> shadows = includeShadows
                ? OmniScreenSpaceShadowsAdapter.LoadAllFeatures() : null;
            int shadowChanges = 0;
            string shadowError = null;
            if (shadows != null)
            {
                foreach (ScriptableRendererFeature feature in shadows)
                {
                    bool connected = OmniScreenSpaceShadowsAdapter.IsConnected(feature);
                    if (mode == Mode.Standard ? connected : !connected)
                        shadowChanges++;
                    if (mode == Mode.Logarithmic && !connected &&
                        OmniScreenSpaceShadowsAdapter.GetShader(feature) is Shader shader &&
                        AssetDatabase.GetAssetPath(shader) != OmniScreenSpaceShadowsAdapter.SourceShaderPath)
                        shadowError = OmniL10n.Tr("A custom Shader is assigned: {0}", AssetDatabase.GetAssetPath(shader));
                }
            }

            if (mode == Mode.Standard)
            {
                return new RendererResourceReview(retained,
                    restoreSharedResources && ssaoConnected ? restore : retained,
                    restoreSharedResources && shadowChanges > 0 ? restore : null,
                    restoreSharedResources ? (ssaoConnected ? 1 : 0) + (shadowChanges > 0 ? 1 : 0) : 0);
            }

            Shader motionOverride = null;
            if (!motionReady && GraphicsSettings.TryGetRenderPipelineSettings(out UniversalRendererResources resources) &&
                resources != null)
            {
                string path = AssetDatabase.GetAssetPath(resources.cameraMotionVector);
                if (string.IsNullOrEmpty(path) || path == OmniUniversalRendererResourceInstaller.DefaultCameraMotionShaderPath)
                {
                    motionError = AssetDatabase.LoadAssetAtPath<Shader>(
                        OmniUniversalRendererResourceInstaller.RadialCameraMotionShaderPath) != null
                        ? null : OmniL10n.Tr("The Omni motion vector Shader is missing.");
                }
                else if (path != OmniUniversalRendererResourceInstaller.RadialCameraMotionShaderPath)
                {
                    motionOverride = resources.cameraMotionVector;
                    motionError = OmniL10n.Tr("A custom Shader is assigned: {0}", path);
                }
            }
            string ssaoError = null;
            if (!ssaoReady)
                OmniSsaoResourceAdapter.CanInstallFromCurrentResource(out ssaoError);
            UniversalRendererData ssaoRenderer = null;
            bool urp = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
            {
                foreach (ScriptableRendererData candidate in pipeline.rendererDataList)
                {
                    if (candidate is not UniversalRendererData renderer ||
                        !renderer.rendererFeatures.Any(feature => feature is ScreenSpaceAmbientOcclusion && feature.isActive))
                        continue;
                    ssaoRenderer = renderer;
                    break;
                }
            }
            return new RendererResourceReview(
                motionReady ? installed : ResourceAction(motionError, automatic),
                ssaoReady ? installed : ResourceAction(ssaoError, automatic),
                shadows == null || shadows.Count == 0 ? null
                    : shadowChanges == 0 ? installed : ResourceAction(shadowError, automatic),
                (!motionReady && string.IsNullOrEmpty(motionError) ? 1 : 0) +
                (!ssaoReady && string.IsNullOrEmpty(ssaoError) ? 1 : 0) +
                (shadowChanges > 0 && string.IsNullOrEmpty(shadowError) ? 1 : 0),
                motionReady, ssaoReady,
                urp && !motionReady && !string.IsNullOrEmpty(motionError) ? motionError : null,
                ssaoRenderer != null && !ssaoReady && !string.IsNullOrEmpty(ssaoError) ? ssaoError : null,
                ssaoRenderer, urp && ((!motionReady && string.IsNullOrEmpty(motionError)) ||
                    (ssaoRenderer != null && !ssaoReady && string.IsNullOrEmpty(ssaoError))),
                motionOverride, ssaoRenderer != null && !ssaoReady ? OmniSsaoResourceAdapter.ReadCustomOverride() : null);
        }

        private static string ResourceAction(string error, string action) => string.IsNullOrEmpty(error)
            ? action : OmniL10n.Tr("Check required: {0}", error);

        internal void DrawShadowDetails() => DrawRow(OmniL10n.Tr("Screen-space shadows"), m_Shadows);

        private static void DrawRow(string name, string status)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(name, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);
            }
        }
    }
}
