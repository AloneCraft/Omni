using System;
using System.Collections.Generic;
using System.Text;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Player Buildの前に、対数（Radial）版の標準URP Shaderが利用者の環境に揃っていることを保証します。
    /// 標準URP Shaderの対数版は、Unity と URP の組ごとに同梱していて、対数への切替のときに<c>Assets/Radial</c>へ入ります。
    /// ビルドの前には、入っている物が同梱の記録と同じで、エラーが無いことを確かめます。自作のShaderの対数版は、
    /// <c>Assets/Radial</c>を入れずに取得したプロジェクトやCIの作業ツリーでは、ここで作ります。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 入口は2つあります。通常のビルド（Build Settings／Build And Run）は、<see cref="BuildPlayerWindow"/>のハンドラが
    /// 自動で<see cref="Prepare"/>を呼びます。CIやデモのビルダーが<c>BuildPipeline.BuildPlayer</c>を直接呼ぶときは、
    /// その前に<see cref="Prepare"/>を呼びます。
    /// </para>
    /// <para>
    /// <see cref="Prepare"/>を通らずに足りない状態でビルドを始めると、<see cref="OmniRadialBuildPreparationGuard"/>が
    /// 理由を示してビルドを止めます（Fail Closed）。「変換不能」の判定があるときも止めます。ビルドの最中には生成しません。
    /// </para>
    /// <para>
    /// 変換保証の判定（保証済み／検査のみ合格／変換不能）は、ビルドログの<c>[Omni][Build Preparation]</c>に系統ごとの1行で出します。
    /// 「検査のみ合格」ではビルドを止めません。
    /// </para>
    /// <para>
    /// 対数が要るかは<see cref="OmniBuildRadialScope"/>の判定で決めます（Managerが対数を記録している／ビルドするSceneが有効な
    /// RadialCameraやRadialCameraToggleを持つ／<c>Assets/Radial</c>の生成物を参照している、のどれか。判定できないSceneは対数とみなす）。
    /// 対数を使わないビルドでは何もしません（Omniはそのビルドに関与しない）。
    /// </para>
    /// </remarks>
    public static class OmniRadialBuildPreparation
    {
        /// <summary>
        /// 対数の描画方式が記録されているかを返す関数を登録します（Omni.Managerが登録します。Omni.EditorはManagerを参照しないため）。
        /// 判定は<see cref="OmniBuildRadialScope"/>が持ちます。
        /// </summary>
        public static void RegisterRadialModeProbe(Func<bool> probe)
        {
            OmniBuildRadialScope.RegisterRadialModeProbe(probe);
        }

        /// <summary>
        /// 指定したSceneのビルドに対数が要るかを返します（<see cref="OmniBuildRadialScope.Evaluate"/>）。<paramref name="scenePaths"/>が
        /// nullまたは空なら、Build Settingsで有効なSceneを使います。判定できないSceneがあれば、対数が要るものとして理由つきでtrueを返します。
        /// </summary>
        public static bool RequiresRadial(IReadOnlyList<string> scenePaths, out string why)
        {
            OmniBuildRadialDecision decision = OmniBuildRadialScope.Evaluate(ResolveScenes(scenePaths));
            why = decision.UsesRadial ? decision.Reason : string.Empty;
            return decision.UsesRadial;
        }

        /// <summary>
        /// 対数が要るビルドの前に、標準URP Shaderの対数版が使えることを確かめ、変換保証の判定をビルドログへ系統ごとに1行で出し、
        /// 読み込み済みのSSAO featureのshader cacheを共有resourceへ揃えます。
        /// 生成できない、「変換不能」がある、または生成後も揃わないときは<see cref="BuildFailedException"/>を投げます
        /// （ビルドを始めてはいけません）。「検査のみ合格」では止めません。対数が要らなければ何もしません。
        /// </summary>
        /// <param name="scenePaths">ビルドするScene。nullまたは空ならBuild Settingsで有効なSceneです。</param>
        public static void Prepare(IReadOnlyList<string> scenePaths = null)
        {
            List<string> scenes = ResolveScenes(scenePaths);
            OmniBuildRadialScope.NotePreparedScenes(scenes);

            if (!RequiresRadial(scenes, out string why))
            {
                return;
            }

            string profileProblem = Omni.Converter.OmniActiveProfileGate.Problem();
            if (profileProblem != null)
            {
                throw new BuildFailedException(profileProblem);
            }

            // 旧配置（User/<パッケージ名>）の生成物が残っていれば、先に新配置へ移す（GUID を保つため移動する）。
            OmniRadialOutputMigration.EnsureMigrated();
            OmniMissingShaderCopies.Restore();
            OmniMaterialShaderSwitchService.RestoreMissingCopies(OmniMaterialShaderSwitchService.ReferenceScope.ProjectAssets);

            // 揃っていても、生成の入口を通します。同梱の対数版は、作り直さずに中身を照合して使います（変わっていれば止めます）。
            // 同梱に無い物は、今の変換器で作り直し、変換保証の判定を付けます。Editorのドメインにつき1回です。
            Debug.Log(OmniL10n.Tr(
                "[Omni][Build Preparation] Preparing the logarithmic versions of the standard URP Shaders (reason: {0}).",
                why));
            var failures = new List<string>();
            var sources = new List<string>(EnumerateSources());
            foreach (string source in sources)
            {
                if (EnsureGenerated(source.Substring(OmniStandardUrpSources.UrpPrefix.Length), out string reason) == null)
                {
                    failures.Add($"{source}: {reason}");
                }
            }

            // 標準の一覧の外でも、ビルドするSceneが生成物を参照している保証表の対象（URP同梱のGraph 5本、TMPの原本）は、
            // 同じく作り直して判定を付けます（古い変換器の出力や、変換不能と記録された元の生成物をビルドに入れないため）。
            List<string> sceneSources = CollectClassifiedSceneSources(scenes);
            foreach (string source in sceneSources)
            {
                if (!EnsureClassifiedGenerated(source, out string reason))
                {
                    failures.Add($"{source}: {reason}");
                }
            }

            // SSAOはSceneではなくURPの共有resourceから使われます。生成物が接続されているなら、このドメインで作り直して判定を付けます。
            // 接続の検査（featureのcacheを含む）はビルドの検査（OmniForwardRenderingPathValidator）が行うので、ここは作り直しだけです
            // （featureのcacheは、保存の後で揃えます）。
            bool ssaoConnected = OmniSsaoResourceAdapter.IsConnectedToGenerated();
            if (ssaoConnected && !OmniSsaoResourceAdapter.TryRegenerateConnected(out string ssaoError))
            {
                failures.Add($"{OmniStandardUrpSources.Ssao}: {ssaoError}");
            }

            // ScreenSpaceShadowsのFeatureも、Radial対応のShaderへ接続済みなら、このドメインで作り直して接続し直します。
            // 接続していないFeatureは、ビルドの検査（OmniForwardRenderingPathValidator）が止めます。
            if (OmniScreenSpaceShadowsAdapter.IsAnyConnected() &&
                !OmniScreenSpaceShadowsAdapter.TryInstall(out string screenSpaceShadowsError))
            {
                failures.Add($"{OmniScreenSpaceShadowsAdapter.SourceShaderPath}: {screenSpaceShadowsError}");
            }

            List<string> vfxAssets = CollectRadialBuildVfxAssets(scenes);
            if (vfxAssets.Count > 0)
            {
                // ビルドするSceneが使うVFXの、対数用の写しを作ります。作れないVFXがあれば、名前と理由を付けて止めます。
                if (!RadialVfxBackend.GenerateForAssetPaths(vfxAssets, out Dictionary<string, string> vfxFailures))
                {
                    foreach (KeyValuePair<string, string> failure in vfxFailures)
                    {
                        failures.Add($"{failure.Key}: {failure.Value}");
                    }
                }

                OmniConversionGuarantee.EvaluateVfxAssets(vfxAssets);
            }

            AssetDatabase.SaveAssets();
            // 読み込み済みのSSAO featureのshader cacheを共有resourceへ揃えます。通常の同期は描画の直前なので、描画の起きない
            // 背面のEditorやbatchmodeでは古いまま残り、ビルドの検査（OmniForwardRenderingPathValidator）で止まります。
            // 上の作り直しの書き込みはprojectChangedで揃え直しの印を立て直し、その揃え直しは次の描画まで起きないので、
            // 作り直しの前ではなく、作り直しと保存の後（ビルドの検査の前の最後）で1回だけ揃えます。
            OmniSsaoResourceAdapter.SynchronizeLoadedFeatures();
            var items = new List<string>(sources);
            items.AddRange(sceneSources);
            if (ssaoConnected)
            {
                items.Add(OmniStandardUrpSources.Ssao);
            }

            items.AddRange(vfxAssets);
            VerdictSummary verdicts = CollectVerdicts(items);
            LogVerdicts(verdicts);

            string verifyReason = string.Empty;
            if (failures.Count == 0 && verdicts.Unconvertible.Count == 0 && TryVerify(out verifyReason))
            {
                Debug.Log(OmniL10n.Tr(
                    "[Omni][Build Preparation] The logarithmic versions of the standard URP Shaders are ready."));
                return;
            }

            var message = new StringBuilder(OmniL10n.Tr(
                "The Player build was stopped because the logarithmic versions of the standard URP Shaders and VFX " +
                "could not be prepared."));
            foreach (string failure in failures)
            {
                message.Append("\n  ・").Append(failure);
            }

            AppendUnconvertible(message, verdicts, failures);
            if (failures.Count == 0 && verdicts.Unconvertible.Count == 0)
            {
                message.Append('\n').Append(verifyReason);
            }

            throw new BuildFailedException(message.ToString());
        }

        /// <summary>生成器を差し替えるテスト用の型です（<see cref="OmniStandardUrpSources.EnsureGenerated"/>と同じ形）。</summary>
        internal delegate Shader GenerateForTests(string urpRelativePath, out string reason);

        private static GenerateForTests s_GenerateOverride;
        private static Func<string, OmniConversionVerdict> s_VerdictOverride;

        /// <summary>
        /// 生成器と判定の読み先を差し替えます。null の引数は差し替えません。Dispose で元に戻します。
        /// </summary>
        internal static IDisposable OverrideForTests(GenerateForTests generate, Func<string, OmniConversionVerdict> verdicts)
        {
            GenerateForTests previousGenerate = s_GenerateOverride;
            Func<string, OmniConversionVerdict> previousVerdicts = s_VerdictOverride;
            if (generate != null) s_GenerateOverride = generate;
            if (verdicts != null) s_VerdictOverride = verdicts;
            return new Restore(() =>
            {
                s_GenerateOverride = previousGenerate;
                s_VerdictOverride = previousVerdicts;
            });
        }

        /// <summary>ビルドの項目ごとの判定です。判定が無い項目は<see cref="Missing"/>に入ります。</summary>
        internal sealed class VerdictSummary
        {
            public readonly List<OmniConversionVerdict> Verdicts = new List<OmniConversionVerdict>();
            public readonly List<OmniConversionVerdict> Unconvertible = new List<OmniConversionVerdict>();
            public readonly List<string> Missing = new List<string>();
        }

        /// <summary>判定の写しを読むだけで、生成も指紋の計算もしません（Guardからも呼びます）。</summary>
        internal static VerdictSummary CollectVerdicts(IEnumerable<string> items)
        {
            var summary = new VerdictSummary();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string item in items)
            {
                if (string.IsNullOrEmpty(item) || !seen.Add(item)) continue;
                OmniConversionVerdict verdict = LookupVerdict(item);
                if (verdict == null)
                {
                    summary.Missing.Add(item);
                    continue;
                }

                summary.Verdicts.Add(verdict);
                if (verdict.kind == OmniConversionVerdictKind.Unconvertible) summary.Unconvertible.Add(verdict);
            }

            return summary;
        }

        /// <summary>系統ごとに1行、判定の無い項目があれば警告を1行出します。</summary>
        internal static void LogVerdicts(VerdictSummary summary)
        {
            var families = new List<OmniConversionFamily>();
            foreach (OmniConversionVerdict verdict in summary.Verdicts)
            {
                if (!families.Contains(verdict.family)) families.Add(verdict.family);
            }

            families.Sort();
            foreach (OmniConversionFamily family in families)
            {
                Debug.Log(OmniConversionReport.BuildLogLine(family, summary.Verdicts));
            }

            if (summary.Missing.Count > 0)
            {
                Debug.LogWarning(MissingVerdictsMessage(summary.Missing));
            }
        }

        internal static string MissingVerdictsMessage(List<string> missing)
        {
            var message = new StringBuilder(OmniL10n.Tr(
                "[Omni][Build Preparation] No conversion guarantee verdict for {0} item(s); they are not treated as " +
                "guaranteed. OmniRadialBuildPreparation.Prepare() generates them and records the verdicts:",
                missing.Count));
            int shown = Math.Min(missing.Count, 5);
            for (int index = 0; index < shown; index++)
            {
                message.Append("\n  ・").Append(missing[index]);
            }

            if (missing.Count > shown)
            {
                message.Append("\n  ・").Append(OmniL10n.Tr("… ({0} more)", missing.Count - shown));
            }

            return message.ToString();
        }

        internal static void AppendUnconvertible(StringBuilder message, VerdictSummary summary, List<string> alreadyListed)
        {
            foreach (OmniConversionVerdict verdict in summary.Unconvertible)
            {
                string prefix = verdict.item + ":";
                if (alreadyListed != null && alreadyListed.Exists(line => line.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    continue;
                }

                message.Append("\n  ・").Append(string.IsNullOrEmpty(verdict.ruleId)
                    ? OmniL10n.Tr("{0}: unconvertible ({1})",
                        verdict.item, OmniConversionReport.FamilyLabel(verdict.family))
                    : OmniL10n.Tr("{0}: unconvertible ({1}, {2})",
                        verdict.item, OmniConversionReport.FamilyLabel(verdict.family), verdict.ruleId));
                if (!string.IsNullOrEmpty(verdict.detail)) message.Append(" ").Append(verdict.detail);
            }
        }

        /// <summary>
        /// 対数のビルドに入る、元の<c>.vfx</c>です。渡した全部のSceneが参照するものと、Resourcesからたどれるものです。
        /// RadialCameraの無いSceneも対象です。カメラのあるSceneに足して読み込むと、対数で描かれるためです。
        /// VFXの検査（<c>RadialVfxBuildValidator</c>）も同じ範囲を調べます。
        /// </summary>
        internal static List<string> CollectRadialBuildVfxAssets(IReadOnlyList<string> scenes)
        {
            var assets = new List<string>();
            var candidates = new List<string>(OmniVfxSceneProcessor.CollectResourceEffects());
            foreach (string scenePath in scenes) candidates.AddRange(AssetDatabase.GetDependencies(scenePath, true));
            foreach (string candidate in candidates)
            {
                string path = OmniVfxCopyLedger.ToSourcePath(candidate);
                if (path.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase) && !assets.Contains(path)) assets.Add(path);
            }

            assets.Sort(StringComparer.Ordinal);
            return assets;
        }

        /// <summary>
        /// Guardが判定を読む項目です。標準URPの元、ビルドするSceneが生成物を参照する保証表の対象（Graph 5本、TMPの原本）、
        /// 共有resourceへ接続したSSAO、ビルドに入るVFXです。
        /// </summary>
        internal static List<string> ItemsForGuard(IReadOnlyList<string> scenes)
        {
            var items = new List<string>(EnumerateSources());
            items.AddRange(CollectClassifiedSceneSources(scenes));
            if (OmniSsaoResourceAdapter.IsConnectedToGenerated())
            {
                items.Add(OmniStandardUrpSources.Ssao);
            }

            items.AddRange(CollectRadialBuildVfxAssets(scenes));
            return items;
        }

        /// <summary>
        /// ビルドするSceneが参照する対数の生成物（<c>Assets/Radial/User</c>）のうち、標準の一覧（<see cref="EnumerateSources"/>）の外にある、
        /// 保証表の対象の元です（URP同梱のGraph 5本、TMPの原本）。生成先の規則
        /// （<see cref="RadialMaterialConverter.GetOmniOutputPath"/>）から元を逆に引き、規則で同じ生成先に戻るものだけを数えます。
        /// SSAOはSceneから参照されず共有resourceで使うので、ここには入れません（汎用の生成器はSSAOを生成しないため）。
        /// </summary>
        internal static List<string> CollectClassifiedSceneSources(IReadOnlyList<string> scenes)
        {
            var standard = new HashSet<string>(EnumerateSources(), StringComparer.OrdinalIgnoreCase);
            var sources = new SortedSet<string>(StringComparer.Ordinal);
            // 出力は元の根を写す: User/ は Assets/ 由来、Packages/ は Packages/ 由来（GetOmniOutputPath）。
            // 規則で同じ生成先に戻らない候補（旧配置を含む）は、下の照合で外れる。
            string userRoot = OmniGeneratedAssetPaths.UserShaderRoot + "/";
            string packagesRoot = OmniGeneratedAssetPaths.PackagesRoot + "/";
            foreach (string scenePath in scenes ?? Array.Empty<string>())
            {
                if (string.IsNullOrEmpty(scenePath))
                {
                    continue;
                }

                foreach (string dependency in AssetDatabase.GetDependencies(scenePath, true))
                {
                    string[] candidates;
                    if (dependency.StartsWith(userRoot, StringComparison.Ordinal))
                    {
                        candidates = new[] { "Assets/" + dependency.Substring(userRoot.Length) };
                    }
                    else if (dependency.StartsWith(packagesRoot, StringComparison.Ordinal))
                    {
                        candidates = new[] { "Packages/" + dependency.Substring(packagesRoot.Length) };
                    }
                    else
                    {
                        continue;
                    }

                    foreach (string candidate in candidates)
                    {
                        if (standard.Contains(candidate) ||
                            string.Equals(candidate, OmniStandardUrpSources.Ssao, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(RadialMaterialConverter.GetOmniOutputPath(candidate), dependency,
                                StringComparison.Ordinal) ||
                            !OmniConversionRuleRegistry.TryClassify(candidate, out OmniConversionItem item))
                        {
                            continue;
                        }

                        sources.Add(item.Item);
                    }
                }
            }

            return new List<string>(sources);
        }

        private static bool EnsureClassifiedGenerated(string source, out string reason)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(source);
            if (shader == null)
            {
                reason = "The source shader is missing: " + source;
                return false;
            }

            return RadialMaterialPreparationService.TryResolveRadialShader(shader, true, out _, out _, out reason);
        }

        private static Shader EnsureGenerated(string urpRelativePath, out string reason)
        {
            return s_GenerateOverride != null
                ? s_GenerateOverride(urpRelativePath, out reason)
                : OmniStandardUrpSources.EnsureGenerated(urpRelativePath, out reason);
        }

        private static OmniConversionVerdict LookupVerdict(string item)
        {
            if (s_VerdictOverride != null) return s_VerdictOverride(item);
            return OmniConversionGuarantee.TryGetVerdict(item, out OmniConversionVerdict verdict) ? verdict : null;
        }

        private sealed class Restore : IDisposable
        {
            private Action m_Restore;

            public Restore(Action restore)
            {
                m_Restore = restore;
            }

            public void Dispose()
            {
                m_Restore?.Invoke();
                m_Restore = null;
            }
        }

        /// <summary>生成物が揃っていて、生成を伴わずにビルドを始められるかを返します（生成はしません）。</summary>
        internal static bool TryVerify(out string reason, IEnumerable<string> sources = null)
        {
            var missing = new List<string>();
            foreach (string source in sources ?? EnumerateSources())
            {
                string output = RadialMaterialConverter.GetOmniOutputPath(source);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(output);
                if (shader == null)
                {
                    missing.Add(OmniL10n.Tr("{0} (missing)", output));
                }
                else if (ShaderUtil.ShaderHasError(shader))
                {
                    missing.Add(OmniL10n.Tr("{0} (the Shader has errors)", output));
                }
            }

            if (missing.Count == 0)
            {
                reason = string.Empty;
                return true;
            }

            var message = new StringBuilder(OmniL10n.Tr(
                "The logarithmic versions of the standard URP Shaders are incomplete:"));
            foreach (string item in missing)
            {
                message.Append("\n  ・").Append(item);
            }

            reason = message.ToString();
            return false;
        }

        /// <summary>
        /// ビルドに入るSceneとResourcesのうち、消えている対数用ShaderかMaterialの複製を指すファイルです。そのままビルドすると、
        /// Playerでその部品が正しく出ません。標準の一覧（<see cref="TryVerify"/>）では分からない、自作のShaderと複製を見ます。
        /// </summary>
        internal static List<string> CollectFilesWithMissingOutputs(IReadOnlyList<string> scenes)
        {
            var roots = new List<string>(scenes);
            foreach (string path in AssetDatabase.GetAllAssetPaths())
            {
                if (OmniVfxSceneProcessor.IsResource(path))
                {
                    roots.Add(path);
                }
            }

            return OmniMaterialShaderSwitchService.FindFilesWithMissingOutputs(roots);
        }

        /// <summary>Guardが検査するSceneです。Build Settingsで有効なSceneと、<see cref="Prepare"/>が受けたSceneの和集合です。</summary>
        internal static List<string> ScenesForGuard()
        {
            return OmniBuildRadialScope.ScenesWithoutBuildOptions();
        }

        private static IEnumerable<string> EnumerateSources()
        {
            foreach (string source in OmniStandardUrpSources.ModuleSources)
            {
                yield return source;
            }

            yield return OmniStandardUrpSources.DecalGraph;
        }

        internal static List<string> ResolveScenes(IReadOnlyList<string> scenePaths)
        {
            var scenes = new List<string>();
            if (scenePaths != null && scenePaths.Count > 0)
            {
                for (int index = 0; index < scenePaths.Count; index++)
                {
                    if (!string.IsNullOrEmpty(scenePaths[index]) && !scenes.Contains(scenePaths[index]))
                    {
                        scenes.Add(scenePaths[index]);
                    }
                }

                return scenes;
            }

            // Sceneが空のとき、Unityは開いているSceneをビルドします。ビルド本体の判定（OmniBuildRadialScope.ForBuild）と同じく、
            // 読み込み済みのSceneとBuild Settingsで有効なSceneで判定します（空のまま判定すると「判定できない」として
            // 標準のビルドにも対数の準備が走り、ビルドの判定と食い違う）。
            return OmniBuildRadialScope.ResolveRequestedScenes(null);
        }

        [InitializeOnLoadMethod]
        private static void RegisterBuildPlayerHandler()
        {
            try
            {
                BuildPlayerWindow.RegisterBuildPlayerHandler(options =>
                {
                    try
                    {
                        Prepare(options.scenes);
                    }
                    catch (BuildFailedException exception)
                    {
                        Debug.LogError("[Omni][Build Preparation] " + exception.Message);
                        return;
                    }

                    BuildPlayerWindow.DefaultBuildMethods.BuildPlayer(options);
                });
            }
            catch (Exception exception)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[Omni][Build Preparation] Could not register the BuildPlayerWindow handler. Call " +
                    "OmniRadialBuildPreparation.Prepare() before building: {0}",
                    exception.Message));
            }
        }
    }

    /// <summary>
    /// 対数が要るビルドで、対数版の標準URP Shaderが揃っていない、ビルドに入るSceneが消えた対数用ShaderやMaterialの複製を
    /// 指している、または「変換不能」の判定があればビルドを止めます（Fail Closed）。
    /// 生成も判定の計算もしません。<see cref="OmniRadialBuildPreparation.Prepare"/>を先に呼びます。
    /// 対数が要るかは、このビルドの判定（<see cref="OmniBuildRadialScope.ForBuild"/>、ビルドのScene）で決めます。
    /// </summary>
    internal sealed class OmniRadialBuildPreparationGuard : IPreprocessBuildWithReport
    {
        // 費用の大きい検査（Shader variantの集計など）より前に止める。
        public int callbackOrder => -10000;

        public void OnPreprocessBuild(BuildReport report)
        {
            OmniBuildRadialDecision decision = OmniBuildRadialScope.ForBuild(report);
            if (!decision.UsesRadial)
            {
                return;
            }

            string profileProblem = Omni.Converter.OmniActiveProfileGate.Problem();
            if (profileProblem != null)
            {
                throw new BuildFailedException(profileProblem);
            }

            string why = decision.Reason;
            List<string> scenes = OmniRadialBuildPreparation.ScenesForGuard();

            if (!OmniRadialBuildPreparation.TryVerify(out string reason))
            {
                throw new BuildFailedException(OmniL10n.Tr(
                    "The Player build was stopped because the logarithmic versions of the standard URP Shaders are " +
                    "incomplete (reason: {0}).\n{1}\nCall OmniRadialBuildPreparation.Prepare() before building, or " +
                    "build from Build Settings.",
                    why, reason));
            }

            List<string> broken = OmniRadialBuildPreparation.CollectFilesWithMissingOutputs(scenes);
            if (broken.Count > 0)
            {
                throw new BuildFailedException(OmniL10n.Tr(
                    "The Player build was stopped because these files refer to logarithmic Shaders or Omni copies of " +
                    "Materials that do not exist (reason: {0}).\n{1}\nCall OmniRadialBuildPreparation.Prepare() before " +
                    "building, or build from Build Settings. If the build still stops, the original Material no longer " +
                    "exists in the Project. Assign another Material.",
                    why, string.Join("\n", broken)));
            }

            // 判定は読むだけです。判定が無い（Prepareを通っていない）ときは、既存のBuildPlayerの流れを壊さないよう警告に留めます。
            OmniRadialBuildPreparation.VerdictSummary verdicts =
                OmniRadialBuildPreparation.CollectVerdicts(OmniRadialBuildPreparation.ItemsForGuard(scenes));
            if (verdicts.Unconvertible.Count > 0)
            {
                var message = new StringBuilder(OmniL10n.Tr(
                    "The Player build was stopped because some items cannot be converted to logarithmic rendering " +
                    "(reason: {0}).",
                    why));
                OmniRadialBuildPreparation.AppendUnconvertible(message, verdicts, null);
                message.Append('\n').Append(OmniL10n.Tr(
                    "See [OmniShaderGen] in the Console for the anchors that failed."));
                throw new BuildFailedException(message.ToString());
            }

            if (verdicts.Missing.Count > 0)
            {
                Debug.LogWarning(OmniRadialBuildPreparation.MissingVerdictsMessage(verdicts.Missing));
            }
        }
    }
}
