using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Converter
{
    /// <summary>Scene 1つが対数（Radial）レンダリングを使うかの判定です。</summary>
    public enum OmniSceneRadialUsage
    {
        /// <summary>有効な RadialCamera も、対数用に生成した資産の参照も無い。</summary>
        Standard,

        /// <summary>対数を使う。</summary>
        Radial,

        /// <summary>判定できない（Scene が読めない等）。Fail Closed で対数を使うものとして扱う。</summary>
        Undetermined,
    }

    /// <summary>Scene 1つの判定と、その理由です。</summary>
    public readonly struct OmniSceneRadialClassification
    {
        public OmniSceneRadialClassification(OmniSceneRadialUsage usage, string reason)
        {
            Usage = usage;
            Reason = reason ?? string.Empty;
        }

        public OmniSceneRadialUsage Usage { get; }

        public string Reason { get; }
    }

    /// <summary>Player Build 1回分の判定です。</summary>
    public sealed class OmniBuildRadialDecision
    {
        internal OmniBuildRadialDecision(bool usesRadial, bool determined, string reason, IReadOnlyList<string> scenes)
        {
            UsesRadial = usesRadial;
            Determined = determined;
            Reason = reason ?? string.Empty;
            Scenes = scenes ?? Array.Empty<string>();
        }

        /// <summary>対数を使うなら true です。判定できなかったときも true です（Fail Closed）。</summary>
        public bool UsesRadial { get; }

        /// <summary>判定できたなら true です。false のとき <see cref="UsesRadial"/> は Fail Closed の true です。</summary>
        public bool Determined { get; }

        /// <summary>判定の理由です（ビルドログと拒否文に使います）。</summary>
        public string Reason { get; }

        /// <summary>判定に使ったビルドの Scene です。</summary>
        public IReadOnlyList<string> Scenes { get; }

        internal bool Contains(string scenePath)
        {
            for (int index = 0; index < Scenes.Count; index++)
            {
                if (string.Equals(Scenes[index], scenePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Player Build が対数（Radial）レンダリングを使うかの判定を 1 か所にまとめます。
    /// 標準 Player は既定で準備・検査を行いません。Windows x64 で Scene BRG を明示的に選んだ場合も
    /// この判定は標準のままです。BRG の準備と variant の保持は各ビルド処理で判定します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 対数を使うビルドは、ビルドする Scene のどれかが次のどれかに当たるものです。Omni Manager が対数を記録している（ビルドの Scene の写しへ
    /// RadialCamera を付ける、<c>OmniRenderingModeSceneProcessor</c>）／有効な RadialCamera を持つ（Component の有効だけを見て、GameObject の
    /// 有効は見ない。実行中に有効にされ得るため）／RadialCameraToggle を持つ（実行中に RadialCamera を有効にする）／RadialCamera を含む Prefab などの
    /// 資産を参照する（Scene ファイルからは有効かどうかを読まない）／<c>Assets/Radial</c> の生成物を参照する。
    /// 標準へ戻す切替は RadialCamera を消さずに無効にするので、無効な RadialCamera だけを持つ Scene は対数を使わないものとして扱います。
    /// </para>
    /// <para>
    /// Scene は開きません。<see cref="AssetDatabase.GetDependencies(string, bool)"/>（取り込み済みの依存の記録。Prefab の入れ子と
    /// バイナリの Scene も含む）で RadialCamera の script と生成物の参照を調べ、RadialCamera があるときだけ、保存された Scene の YAML から
    /// その Component の <c>m_Enabled</c> を読みます。Scene を Preview や Additive で開くと、全ての資産を読み込み、[ExecuteAlways] の
    /// OnEnable（RadialCamera の有効化の通知から Scene BRG の検査し直し）が走り、Additive では利用者の Scene の構成まで変わるためです。
    /// </para>
    /// <para>
    /// 判定は Fail Closed です。Scene が見つからない・テキストで保存されていない・RadialCamera の script が見つからない・Component の
    /// 有効を読めない、のどれかなら、対数を使うものとみなして従来どおり準備と検査をします。
    /// </para>
    /// <para>
    /// ビルドの Scene は <see cref="BuildPlayerProcessor"/> の <see cref="BuildPlayerContext.BuildPlayerOptions"/> から取ります（Build Settings
    /// からのビルドも、<c>BuildPipeline.BuildPlayer</c> を直接呼ぶビルドも同じ）。取れなかったときは、Build Settings の有効な Scene と、
    /// <c>OmniRadialBuildPreparation.Prepare</c> が受けた Scene の和で判定します。どちらでも、対数を使わないと判定したビルドで実際に処理された
    /// Scene が対数を使うと分かったら、ビルドを止めます（<see cref="OmniBuildRadialSceneBackstop"/>）。
    /// </para>
    /// </remarks>
    public static class OmniBuildRadialScope
    {
        private const string LogPrefix = "[Omni][Build] ";
        private const string RadialCameraToggleTypeName = "Omni.RadialCameraToggle";

        private static readonly HashSet<string> s_PreparedScenes = new(StringComparer.OrdinalIgnoreCase);
        // Component 自身の項目は 2 文字の字下げです（入れ子の同名の項目と区別する）。
        private static readonly Regex s_EnabledLine = new(@"^  m_Enabled:[ \t]*(\d+)[ \t]*\r?$", RegexOptions.Multiline);

        private static Func<bool> s_RadialModeProbe;
        private static Func<string, OmniSceneRadialClassification> s_ClassifierOverride;
        private static string s_RadialCameraScriptPath;
        private static string s_RadialCameraToggleScriptPath;

        // ビルドの Scene（BuildPlayerProcessor で受け、最初の判定で消費します）と、このビルドの判定。
        private static bool s_HasRequestedScenes;
        private static string[] s_RequestedScenes;
        private static OmniBuildRadialDecision s_Current;
        private static string s_CurrentBuild;

        /// <summary>
        /// 対数の描画方式が記録されているかを返す関数を登録します（Omni.Manager が登録します。記録されている間は、ビルドの Scene の写しへ
        /// RadialCamera が付くため、ビルドは対数を使います）。
        /// </summary>
        public static void RegisterRadialModeProbe(Func<bool> probe)
        {
            s_RadialModeProbe = probe;
        }

        /// <summary>
        /// <c>OmniRadialBuildPreparation.Prepare</c> が受けた Scene を覚えます。ビルドの Scene が取れなかったときの判定に加えます。
        /// 資産として無い Scene（ビルドできない）は覚えません。
        /// </summary>
        public static void NotePreparedScenes(IEnumerable<string> scenePaths)
        {
            if (scenePaths == null)
            {
                return;
            }

            foreach (string scenePath in scenePaths)
            {
                if (!string.IsNullOrEmpty(scenePath) && !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(scenePath)))
                {
                    s_PreparedScenes.Add(scenePath);
                }
            }
        }

        /// <summary>
        /// ビルドの Scene が分からないときに判定する Scene です。<see cref="NotePreparedScenes"/> で覚えた Scene と、Build Settings の有効な Scene の和です。
        /// </summary>
        public static List<string> ScenesWithoutBuildOptions()
        {
            var scenes = new List<string>(s_PreparedScenes);
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene != null && scene.enabled && !string.IsNullOrEmpty(scene.path) && !ContainsPath(scenes, scene.path))
                {
                    scenes.Add(scene.path);
                }
            }

            return scenes;
        }

        /// <summary>
        /// Player Build で、対数を使わないと判定したビルドなら true です（入口はこのとき何もせずに戻ります）。
        /// <paramref name="report"/> が null（Play の開始、テストからの直接の呼び出し）や AssetBundle のビルドでは false で、従来どおりです。
        /// </summary>
        public static bool IsStandardPlayerBuild(BuildReport report)
        {
            return IsPlayerBuild(report) && !ForBuild(report).UsesRadial;
        }

        /// <summary>
        /// Player のビルドなら true です。AssetBundle と ContentDirectory のビルドでは、Player のビルドの途中で呼ばれたものでも false です。
        /// </summary>
        internal static bool IsPlayerContent(BuildReport report) =>
            IsPlayerBuild(report) && report.summary.buildType != BuildType.AssetBundle &&
            report.summary.buildType != BuildType.ContentDirectory;

        /// <summary>
        /// ビルドで処理中の Scene が対数を使うかを判定します。Player はビルド全体で決めます。AssetBundle には Scene の一覧が無いので、
        /// Build Settings を見ずに、その Scene だけで決めます。
        /// </summary>
        internal static bool UsesRadial(BuildReport report, Scene scene) =>
            IsPlayerContent(report) ? ForBuild(report).UsesRadial : UsesRadial(scene);

        /// <summary>Scene 1 つだけの判定です（保存されたファイルを読みます）。</summary>
        internal static bool UsesRadial(Scene scene) => Evaluate(new[] { scene.path }).UsesRadial;

        /// <summary>
        /// このビルドの判定です。同じビルドの中では同じ結果を返します。<paramref name="report"/> が null なら、
        /// <see cref="ScenesWithoutBuildOptions"/> をその場で判定します（覚えません）。
        /// </summary>
        public static OmniBuildRadialDecision ForBuild(BuildReport report)
        {
            if (report == null)
            {
                return Evaluate(ScenesWithoutBuildOptions());
            }

            // ビルドの GUID です。まだ振られていない（全て 0）ときは、同じビルドとみなします。
            string build = report.summary.guid.ToString();
            bool unknownBuild = string.IsNullOrEmpty(build) || build.Trim('0', '-').Length == 0;
            if (s_HasRequestedScenes)
            {
                // このビルドの BuildPlayerProcessor が受けた Scene で判定します。
                string[] requested = s_RequestedScenes;
                s_HasRequestedScenes = false;
                s_RequestedScenes = null;
                return Bind(build, Evaluate(ResolveRequestedScenes(requested)));
            }

            if (s_Current != null && (unknownBuild || string.Equals(build, s_CurrentBuild, StringComparison.Ordinal)))
            {
                return s_Current;
            }

            // BuildPlayerProcessor を通らなかったビルドです。Build Settings と Prepare が受けた Scene で判定します。
            return Bind(build, Evaluate(ScenesWithoutBuildOptions()));
        }

        /// <summary>
        /// 指定した Scene のビルドが対数を使うかを判定します。<paramref name="scenePaths"/> はそのまま使います（null や空は判定できない）。
        /// </summary>
        public static OmniBuildRadialDecision Evaluate(IReadOnlyList<string> scenePaths)
        {
            Func<bool> probe = s_RadialModeProbe;
            return Evaluate(
                scenePaths,
                probe != null && probe(),
                s_ClassifierOverride ?? ClassifyScene);
        }

        /// <summary>判定の本体です（テストは記録の有無と Scene の判定を差し替えます）。</summary>
        internal static OmniBuildRadialDecision Evaluate(
            IReadOnlyList<string> scenePaths,
            bool radialModeRecorded,
            Func<string, OmniSceneRadialClassification> classify)
        {
            var scenes = new List<string>();
            if (scenePaths != null)
            {
                for (int index = 0; index < scenePaths.Count; index++)
                {
                    if (!ContainsPath(scenes, scenePaths[index] ?? string.Empty))
                    {
                        scenes.Add(scenePaths[index] ?? string.Empty);
                    }
                }
            }

            if (radialModeRecorded)
            {
                return new OmniBuildRadialDecision(
                    true, true, OmniL10n.Tr("Omni Manager records logarithmic rendering"), scenes);
            }

            if (scenes.Count == 0)
            {
                return new OmniBuildRadialDecision(
                    true, false, Undetermined("<no scene>", "the build has no scene to judge").Reason, scenes);
            }

            string undetermined = null;
            foreach (string scene in scenes)
            {
                OmniSceneRadialClassification classification = classify(scene);
                if (classification.Usage == OmniSceneRadialUsage.Radial)
                {
                    return new OmniBuildRadialDecision(true, true, classification.Reason, scenes);
                }

                if (classification.Usage == OmniSceneRadialUsage.Undetermined && undetermined == null)
                {
                    undetermined = classification.Reason;
                }
            }

            if (undetermined != null)
            {
                return new OmniBuildRadialDecision(true, false, undetermined, scenes);
            }

            return new OmniBuildRadialDecision(
                false,
                true,
                OmniL10n.Tr("no enabled RadialCamera in {0} scene(s)", scenes.Count),
                scenes);
        }

        /// <summary>
        /// Scene 1つを、開かずに判定します。依存の記録で RadialCamera・RadialCameraToggle・生成物の参照を調べ、RadialCamera が Scene ファイル
        /// 自身にあるときだけ、保存された YAML から <c>m_Enabled</c> を読みます。
        /// </summary>
        public static OmniSceneRadialClassification ClassifyScene(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath))
            {
                return Undetermined("<unsaved scene>", "the scene has no saved path");
            }

            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(scenePath)) || !File.Exists(scenePath))
            {
                return Undetermined(scenePath, "the scene file was not found");
            }

            string[] dependencies = AssetDatabase.GetDependencies(scenePath, true);
            if (dependencies == null || dependencies.Length == 0)
            {
                return Undetermined(scenePath, "the AssetDatabase has no dependency record for the scene");
            }

            string generatedRoot = OmniGeneratedAssetPaths.UserDataRoot + "/";
            foreach (string dependency in dependencies)
            {
                // 依存には Scene 自身も入ります（Scene 自身の置き場所は判定に使わない）。
                if (!string.Equals(dependency, scenePath, StringComparison.OrdinalIgnoreCase) &&
                    dependency.StartsWith(generatedRoot, StringComparison.Ordinal))
                {
                    return new OmniSceneRadialClassification(
                        OmniSceneRadialUsage.Radial,
                        OmniL10n.Tr("{0} references an asset generated for logarithmic rendering: {1}", scenePath, dependency));
                }
            }

            string cameraScript = RadialCameraScriptPath();
            if (cameraScript == null)
            {
                return Undetermined(scenePath, "the RadialCamera script was not found");
            }

            string toggleScript = RadialCameraToggleScriptPath();
            bool hasCamera = false;
            foreach (string dependency in dependencies)
            {
                if (toggleScript != null && string.Equals(dependency, toggleScript, StringComparison.Ordinal))
                {
                    return new OmniSceneRadialClassification(
                        OmniSceneRadialUsage.Radial,
                        OmniL10n.Tr("{0} uses RadialCameraToggle, which can enable RadialCamera while the Player runs", scenePath));
                }

                hasCamera |= string.Equals(dependency, cameraScript, StringComparison.Ordinal);
            }

            if (!hasCamera)
            {
                return new OmniSceneRadialClassification(OmniSceneRadialUsage.Standard, "no RadialCamera");
            }

            // RadialCamera が Prefab などの資産から来るなら、有効かどうかは Scene ファイルからは読めない（上書きと入れ子）ので、対数とみなします。
            foreach (string direct in AssetDatabase.GetDependencies(scenePath, false))
            {
                if (string.Equals(direct, scenePath, StringComparison.OrdinalIgnoreCase) ||
                    direct.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Array.IndexOf(AssetDatabase.GetDependencies(direct, true), cameraScript) >= 0)
                {
                    return new OmniSceneRadialClassification(
                        OmniSceneRadialUsage.Radial,
                        OmniL10n.Tr("{0} references {1}, which contains RadialCamera", scenePath, direct));
                }
            }

            string text;
            try
            {
                text = File.ReadAllText(scenePath);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return Undetermined(scenePath, exception.Message);
            }

            return ClassifySceneText(scenePath, text, AssetDatabase.AssetPathToGUID(cameraScript));
        }

        /// <summary>
        /// 保存された Scene の YAML から、RadialCamera（script の GUID が <paramref name="radialCameraGuid"/> の MonoBehaviour）の有効を読みます。
        /// 1つでも有効なら対数、全て無効なら標準、読めなければ判定できない、です。
        /// </summary>
        internal static OmniSceneRadialClassification ClassifySceneText(string scenePath, string text, string radialCameraGuid)
        {
            if (text == null || !text.StartsWith("%YAML", StringComparison.Ordinal))
            {
                return Undetermined(scenePath, "the scene is not saved as text (Asset Serialization: Force Text)");
            }

            if (string.IsNullOrEmpty(radialCameraGuid))
            {
                return Undetermined(scenePath, "the RadialCamera script has no GUID");
            }

            var scriptLine = new Regex(
                @"^  m_Script:[ \t]*\{[^}\n]*guid:[ \t]*" + Regex.Escape(radialCameraGuid) + @"\b",
                RegexOptions.Multiline | RegexOptions.IgnoreCase);
            const string MonoBehaviourHeader = "--- !u!114 ";
            int components = 0;
            int index = 0;
            while ((index = text.IndexOf(MonoBehaviourHeader, index, StringComparison.Ordinal)) >= 0)
            {
                if (index > 0 && text[index - 1] != '\n')
                {
                    index += MonoBehaviourHeader.Length;
                    continue;
                }

                int headerEnd = text.IndexOf('\n', index);
                if (headerEnd < 0)
                {
                    headerEnd = text.Length;
                }

                int next = text.IndexOf("\n--- ", headerEnd, StringComparison.Ordinal);
                if (next < 0)
                {
                    next = text.Length;
                }

                string header = text.Substring(index, headerEnd - index).TrimEnd('\r', ' ');
                string body = text.Substring(headerEnd, next - headerEnd);
                index = next;
                if (!scriptLine.IsMatch(body))
                {
                    continue;
                }

                components++;
                if (header.EndsWith(" stripped", StringComparison.Ordinal))
                {
                    return Undetermined(scenePath, "a RadialCamera of a prefab instance is referenced");
                }

                Match enabled = s_EnabledLine.Match(body);
                if (!enabled.Success)
                {
                    return Undetermined(scenePath, "m_Enabled of a RadialCamera was not found");
                }

                if (enabled.Groups[1].Value != "0")
                {
                    return new OmniSceneRadialClassification(
                        OmniSceneRadialUsage.Radial, OmniL10n.Tr("{0} uses RadialCamera", scenePath));
                }
            }

            if (components == 0)
            {
                return Undetermined(scenePath, "the scene depends on RadialCamera, but no RadialCamera component is in the scene file");
            }

            return new OmniSceneRadialClassification(
                OmniSceneRadialUsage.Standard, "every RadialCamera (" + components + ") is disabled");
        }

        /// <summary>
        /// 対数を使わないと判定したビルドで、処理中の Scene が対数を使うと分かったら止めます（判定の Scene とビルドの Scene の食い違い、
        /// ビルドの途中で RadialCamera を付ける処理など）。対数の準備と検査を通っていないビルドを、そのまま作らないためです。
        /// </summary>
        internal static void ThrowIfSceneUsesRadial(Scene scene, OmniBuildRadialDecision decision)
        {
            string detail = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (RadialCamera camera in root.GetComponentsInChildren<RadialCamera>(true))
                {
                    if (camera != null && camera.enabled)
                    {
                        detail = OmniL10n.Tr("{0} uses RadialCamera", string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
                        break;
                    }
                }

                if (detail != null)
                {
                    break;
                }
            }

            if (detail == null && !decision.Contains(scene.path))
            {
                OmniSceneRadialClassification classification = (s_ClassifierOverride ?? ClassifyScene)(scene.path);
                if (classification.Usage != OmniSceneRadialUsage.Standard)
                {
                    detail = classification.Reason;
                }
            }

            if (detail == null)
            {
                return;
            }

            throw new BuildFailedException(OmniL10n.Tr(
                "Omni judged this Player build not to use logarithmic rendering ({0}), but a scene being built uses it: {1}. " +
                "The logarithmic preparation and checks did not run, so the build was stopped. Put the scenes in " +
                "BuildPlayerOptions.scenes (or Build Settings) so that Omni can judge them before the build.",
                decision.Reason, detail));
        }

        /// <summary>Scene の判定を差し替えます（テスト用）。Dispose で戻します。</summary>
        internal static IDisposable OverrideClassifierForTests(Func<string, OmniSceneRadialClassification> classify)
        {
            Func<string, OmniSceneRadialClassification> previous = s_ClassifierOverride;
            s_ClassifierOverride = classify;
            return new Restore(() => s_ClassifierOverride = previous);
        }

        /// <summary>このビルドの BuildPlayerOptions の Scene を受けます（<see cref="OmniBuildRadialScenesRecorder"/>）。</summary>
        internal static void RecordRequestedScenes(string[] scenes)
        {
            s_RequestedScenes = scenes != null ? (string[])scenes.Clone() : Array.Empty<string>();
            s_HasRequestedScenes = true;
        }

        /// <summary>覚えたビルドの判定と、受けた Scene を捨てます（テスト用）。</summary>
        internal static void ResetBuildStateForTests()
        {
            s_HasRequestedScenes = false;
            s_RequestedScenes = null;
            s_Current = null;
            s_CurrentBuild = null;
        }

        internal static bool IsPlayerBuild(BuildReport report)
        {
            return report != null &&
                   (BuildPipeline.isBuildingPlayer || report.summary.buildType == BuildType.Player);
        }

        private static OmniBuildRadialDecision Bind(string build, OmniBuildRadialDecision decision)
        {
            s_Current = decision;
            s_CurrentBuild = build;
            if (!decision.UsesRadial)
            {
                Debug.Log(LogPrefix + OmniL10n.Tr(
                    "This Player build uses standard projection ({0}). Scene BRG is a separate build option.",
                    decision.Reason));
            }
            else if (!decision.Determined)
            {
                Debug.LogWarning(LogPrefix + OmniL10n.Tr(
                    "Omni could not judge whether this Player build uses logarithmic rendering, so it prepares and checks " +
                    "the build as logarithmic: {0}",
                    decision.Reason));
            }
            else
            {
                Debug.Log(LogPrefix + OmniL10n.Tr(
                    "This Player build uses logarithmic rendering ({0}). Omni prepares and checks it.", decision.Reason));
            }

            return decision;
        }

        /// <summary>
        /// BuildPlayerOptions の Scene です。空のとき Unity は開いている Scene をビルドするので、読み込み済みの Scene と、
        /// 念のため Build Settings の有効な Scene も加えます（多く判定する側へ倒す）。
        /// </summary>
        public static List<string> ResolveRequestedScenes(string[] requested)
        {
            var scenes = new List<string>();
            if (requested != null && requested.Length > 0)
            {
                foreach (string scene in requested)
                {
                    if (!ContainsPath(scenes, scene ?? string.Empty))
                    {
                        scenes.Add(scene ?? string.Empty);
                    }
                }

                return scenes;
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene loaded = SceneManager.GetSceneAt(index);
                if (loaded.IsValid() && !EditorSceneManager.IsPreviewScene(loaded) && !ContainsPath(scenes, loaded.path))
                {
                    scenes.Add(loaded.path ?? string.Empty);
                }
            }

            foreach (string scene in ScenesWithoutBuildOptions())
            {
                if (!ContainsPath(scenes, scene))
                {
                    scenes.Add(scene);
                }
            }

            return scenes;
        }

        private static OmniSceneRadialClassification Undetermined(string scenePath, string detail)
        {
            return new OmniSceneRadialClassification(
                OmniSceneRadialUsage.Undetermined,
                OmniL10n.Tr("could not judge {0} ({1}), so it is treated as using logarithmic rendering", scenePath, detail));
        }

        private static string RadialCameraScriptPath()
        {
            string cached = s_RadialCameraScriptPath;
            if (cached != null && IsScriptOf(cached, typeof(RadialCamera).FullName))
            {
                return cached;
            }

            // 見つからなかった値（null）は、次の呼び出しで引き直します（Library の作り直しの途中などの値を固定しない）。
            s_RadialCameraScriptPath = ScriptPath(typeof(RadialCamera).FullName);
            return s_RadialCameraScriptPath;
        }

        /// <summary>RadialCameraToggle の script です。Omni.RadialCameraToggle の無い構成では null です（その Scene も無い）。</summary>
        private static string RadialCameraToggleScriptPath()
        {
            string cached = s_RadialCameraToggleScriptPath;
            if (cached != null && IsScriptOf(cached, RadialCameraToggleTypeName))
            {
                return cached;
            }

            s_RadialCameraToggleScriptPath = ScriptPath(RadialCameraToggleTypeName);
            return s_RadialCameraToggleScriptPath;
        }

        /// <summary>型の完全名から MonoScript の資産パスを引きます。見つからなければ null です。</summary>
        private static string ScriptPath(string fullName)
        {
            int dot = fullName.LastIndexOf('.');
            string name = dot >= 0 ? fullName.Substring(dot + 1) : fullName;
            foreach (string guid in AssetDatabase.FindAssets(name + " t:MonoScript"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (IsScriptOf(path, fullName))
                {
                    return path;
                }
            }

            return null;
        }

        private static bool IsScriptOf(string path, string fullName)
        {
            MonoScript script = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            Type type = script != null ? script.GetClass() : null;
            return type != null && string.Equals(type.FullName, fullName, StringComparison.Ordinal);
        }

        private static bool ContainsPath(List<string> scenes, string scenePath)
        {
            foreach (string scene in scenes)
            {
                if (string.Equals(scene, scenePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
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
    }

    /// <summary>
    /// ビルドの BuildPlayerOptions の Scene を受けます。Build Settings からのビルドも <c>BuildPipeline.BuildPlayer</c> も、
    /// Unity の native のビルドが <c>BuildPipeline.PreparePlayerBuild</c> から呼びます。
    /// </summary>
    internal sealed class OmniBuildRadialScenesRecorder : BuildPlayerProcessor
    {
        public override int callbackOrder => int.MinValue;

        public override void PrepareForBuild(BuildPlayerContext buildPlayerContext)
        {
            OmniBuildRadialScope.RecordRequestedScenes(buildPlayerContext?.BuildPlayerOptions.scenes);
        }
    }

    /// <summary>ビルドの最初に判定し、ビルドログへ 1 行出します（他の入口より先）。</summary>
    internal sealed class OmniBuildRadialScopeBinder : IPreprocessBuildWithReport
    {
        public int callbackOrder => int.MinValue;

        public void OnPreprocessBuild(BuildReport report)
        {
            OmniBuildRadialScope.ForBuild(report);
        }
    }

    /// <summary>
    /// 対数を使わないと判定したビルドで、実際に処理された Scene が対数を使うと分かったら止めます（Fail Closed の最後の砦）。
    /// 他のどの Scene の処理より後に動きます。
    /// </summary>
    internal sealed class OmniBuildRadialSceneBackstop : IProcessSceneWithReport
    {
        public int callbackOrder => int.MaxValue;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (!OmniBuildRadialScope.IsStandardPlayerBuild(report) || !scene.IsValid() || !scene.isLoaded)
            {
                return;
            }

            OmniBuildRadialScope.ThrowIfSceneUsesRadial(scene, OmniBuildRadialScope.ForBuild(report));
        }
    }
}
