using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Converter;
using Omni.Editor.Manager.Radial;
using Omni.Localization;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>プロンプトに入れる自作 Shader の 1 ファイル。チャット用は本文（<see cref="Content"/>）が要り、エージェント用はパスだけを使います。</summary>
    public sealed class OmniAiOwnedFile
    {
        public OmniAiOwnedFile(string path, string content = null)
        {
            Path = path;
            Content = content;
        }

        /// <summary>プロジェクト相対パス（/ 区切り）。</summary>
        public string Path { get; }

        public string Content { get; }
    }

    /// <summary>プロンプトを組み立てるための事実です。閉包の収集（<c>OmniShaderLabClosureCollector.Collect</c>）と、本文・失敗の取得は呼び出し側が行います。</summary>
    public sealed class OmniAiPromptRequest
    {
        /// <summary>対象 Shader のプロジェクト相対パス。</summary>
        public string SourcePath;

        /// <summary>対象の Shader 名（"Custom/Foo" など）。分からなければ空。</summary>
        public string ShaderName;

        public bool IsGraph;

        /// <summary>対象と、それが届く自作ファイルの閉包（対象を含む）。AI に見せてよいかは <see cref="OmniAiPromptBuilder.IsAiVisible"/> で絞ります。</summary>
        public List<OmniAiOwnedFile> OwnedFiles = new List<OmniAiOwnedFile>();

        /// <summary>Unity の版（"6000.6.4f1" など）。<see cref="OmniAiPromptBuilder.DetectVersions"/> で取れる。</summary>
        public string UnityVersion;

        /// <summary>URP の版（"17.6.0" など）。</summary>
        public string UrpVersion;

        /// <summary>最新の機械判定。失敗の段・Pass・検出行をプロンプトに入れます。</summary>
        public OmniJudgeReport Judge;
        /// <summary>統合切替で実際に発生した生成・更新の診断。</summary>
        internal string SwitchFailure;

        /// <summary>この依頼の試行回数（1 始まり）。</summary>
        public int Attempt = 1;

        /// <summary>前回の AI の結果。2 回目以降に入れます。</summary>
        public OmniAiConversionResult PreviousResult;

        /// <summary>Shader Graph の作業の形（"direct"＝直接編集、"manual"＝手順書）。チャット用は常に手順書になります。</summary>
        public string GraphMode = OmniAiRequest.GraphDirect;

        /// <summary>Shader Graph のノード要約（呼び出し側が作る。JSON 全文は入れない）。</summary>
        public string GraphSummary;

        /// <summary>実験的な振り分け I（Deferred 専用の Shader に UniversalForward Pass を足す）を有効にするか。</summary>
        public bool ExperimentalDeferred;

        /// <summary>結果 JSON の書き先（プロジェクト相対、/ 区切り）。エージェント用で使う。</summary>
        public string ResultJsonPath;

        /// <summary>「私の目的」の文。空なら既定の文。</summary>
        public string Purpose;
    }

    /// <summary>組み立てたプロンプトと、コピー前に利用者へ見せる情報です。</summary>
    public sealed class OmniAiPrompt
    {
        public bool Success;

        /// <summary>失敗の理由（<see cref="Success"/> が false のとき。ローカライズ済み）。</summary>
        public string Error;

        public string Text = string.Empty;

        /// <summary>プロンプトに入れた（エージェント用では「変更してよい」と示した）ファイル。順序は対象が先頭。</summary>
        public readonly List<string> IncludedFiles = new List<string>();

        /// <summary>AI に見せてはいけない場所のため、除いたファイル（Packages の非埋め込み、Omni 本体、Assets/Radial など）。</summary>
        public readonly List<string> ExcludedFiles = new List<string>();

        /// <summary>結果 JSON の modifiedFiles に許す範囲（<see cref="IncludedFiles"/> と同じ）。</summary>
        public IReadOnlyList<string> EditableFiles => IncludedFiles;

        /// <summary>チャット用: 入れたファイル本文の合計（UTF-8 のバイト数）。</summary>
        public long ContentBytes;

        /// <summary>コピー前に利用者へ見せる注意（大きさ、個人情報らしき文字列など）。</summary>
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// AI 変換依頼のプロンプトを組み立てます。単一の正本は <c>Documentation/CustomShaderAiPrompt.md</c>（<see cref="OmniAiPromptSource"/>）で、
    /// 「守る規則」「状況別の振り分け」「してはいけないこと」「出力の形式」と結果 JSON の節はそこから取ります。
    /// 「対象」「今回の状況」「Omni が機械判定する条件」「ヒント」とファイル本文は、依頼ごとにここで組み立てます（日本語のみ）。
    /// </summary>
    public static class OmniAiPromptBuilder
    {
        /// <summary>チャット用に埋め込む本文の合計がこれを超えたら警告する（バイト）。</summary>
        public const int ChatSizeWarningBytes = 200 * 1024;

        private const string DefaultPurpose =
            "距離10 km以上の遠景でも崩れずに描けるよう、Omniの変換器が通せるURPのHLSLに整える。";

        // テストで差し替える。通常は PackageManager に問い合わせる。
        internal static Func<string, bool> EditablePackageOverride;

        // ── 公開 ────────────────────────────────────────────────────

        public static OmniAiPrompt BuildChat(OmniAiPromptRequest request)
        {
            if (!OmniAiPromptSource.TryLoad(out OmniAiPromptSource source, out string error)) return Failure(error);
            return BuildChat(request, source);
        }

        public static OmniAiPrompt BuildAgent(OmniAiPromptRequest request)
        {
            if (!OmniAiPromptSource.TryLoad(out OmniAiPromptSource source, out string error)) return Failure(error);
            return BuildAgent(request, source);
        }

        public static OmniAiPrompt BuildChat(OmniAiPromptRequest request, OmniAiPromptSource source) =>
            Build(request, source, true);

        public static OmniAiPrompt BuildAgent(OmniAiPromptRequest request, OmniAiPromptSource source) =>
            Build(request, source, false);

        /// <summary>
        /// AI に見せてよいパスか。プロジェクト相対の <c>Assets/</c> と <c>Packages/</c> のうち、埋め込み／ローカル package 以外の Packages、
        /// Omni 本体（<see cref="OmniProductPaths.IsUnder"/>）、<c>Assets/Radial</c>（生成物）、.meta を除きます。
        /// </summary>
        public static bool IsAiVisible(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string normalized = OmniAiPathRules.Normalize(path);
            if (!OmniAiPathRules.IsSafeProjectRelative(normalized, out _)) return false;
            if (normalized.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) return false;

            bool inAssets = normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase);
            bool inPackages = normalized.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
            if (!inAssets && !inPackages) return false;
            if (normalized.StartsWith("Assets/Radial/", StringComparison.OrdinalIgnoreCase)) return false;
            if (OmniProductPaths.IsUnder(normalized)) return false;
            if (inPackages && !IsEditablePackage(normalized)) return false;
            return true;
        }

        /// <summary>Unity と URP の版を取ります（取れなければ空）。</summary>
        public static void DetectVersions(out string unityVersion, out string urpVersion)
        {
            unityVersion = Application.unityVersion ?? string.Empty;
            urpVersion = string.Empty;
            try
            {
                PackageInfo urp = PackageInfo.FindForAssembly(typeof(UniversalRenderPipeline).Assembly);
                if (urp != null) urpVersion = urp.version ?? string.Empty;
            }
            catch (Exception)
            {
                // 版が取れなくても、プロンプトは作れる（版の行を「不明」にする）。
            }
        }

        /// <summary>個人のパスや利用者名らしき文字列を探します（ドライブ名つきの絶対パス、Users／home 配下、実行中の利用者名）。</summary>
        public static IReadOnlyList<string> FindPersonalMarkers(string text)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(text)) return found;

            foreach (Match match in s_DriveRegex.Matches(text))
                AddDistinct(found, match.Value);
            foreach (string marker in s_UserFolderMarkers)
                if (text.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0) AddDistinct(found, marker);

            // 実行中の利用者名（短い名前は普通の単語と区別できないので、4 文字以上で、単語として現れたときだけ）。
            string user = Environment.UserName;
            if (!string.IsNullOrEmpty(user) && user.Length >= 4 &&
                Regex.IsMatch(text, @"(?<![A-Za-z0-9_])" + Regex.Escape(user) + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase))
                AddDistinct(found, user);
            return found;
        }

        // ── 機械判定の条件・ヒント（コードから生成） ──────────────────────

        /// <summary>手書きの ShaderLab で、頂点入口の関数をワープする差し替えが効くか（<c>RadialVertexHooks.hlsl</c> の定義と対応）。</summary>
        internal static readonly Dictionary<string, bool> HookWarpsShaderLab = new Dictionary<string, bool>
        {
            { "GetVertexPositionInputs", true },
            { "TransformObjectToHClip", true },
            // Shader Graph の変換経路（OMNI_RADIAL_SHADERGRAPH_PATH）だけで差し替わる。手書きの Pass で使うとワープされずに通る。
            { "TransformWorldToHClip", false },
        };

        internal static readonly Dictionary<GraphViewHazardKind, string> HazardDescriptions =
            new Dictionary<GraphViewHazardKind, string>
            {
                { GraphViewHazardKind.TangentViewDirection, "Tangent空間のView Directionノード（接空間の基底が要るため、Omniは差し替えない）" },
                { GraphViewHazardKind.ViewVector, "View Vectorノード（正規化しない距離つきの視線。巨大な座標では溢れる）" },
                { GraphViewHazardKind.Parallax, "Parallax MappingとParallax Occlusion Mappingのノード（ノードの中のコードが視線を読み、視線をつなぐ口が無い）" },
                { GraphViewHazardKind.SubGraph, "Sub Graphの中で視線を使うもの（Omniは中のSub Graphを書き換えない）" },
            };

        /// <summary>「Omni が機械判定する条件」の節の本文（見出しを除く）。</summary>
        public static string BuildMachineConditions(bool isGraph)
        {
            var text = new StringBuilder();
            if (!isGraph)
            {
                text.Append("次を、Omniが自動で、この順に判定する。すべて満たすと「変換済み・未確認」になる。\n");
                text.Append("- J1: ShaderLabとして読め、Omniの形の検査（Shader名、Pass、Core.hlslのinclude、相対includeなど）を通ること。\n");
                text.Append("- J2: Omniの変換器がShaderを変換し、ShadowCasterとMeta以外のすべてのPassにワープが差し込まれること（差し込めないPass、差し込みが黙って効かないPassがあれば失敗）。UsePassとDependencyがあれば失敗。固定機能だけのShaderは、変換された固定機能のPassがあること。\n");
                text.Append("- J3: ShadowCasterとMeta以外のPassで、`mul(UNITY_MATRIX_VP, …)`、`mul(UNITY_MATRIX_MVP, …)`、`UnityObjectToClipPos`、`GetParticleVertexPositionInputs`、`TransformWorldToHClip`を使っていないこと（コメントと文字列は除く。Pass本体、HLSLINCLUDE、Passから届く自作.hlslが対象）。誤検出は、人が「この検出は誤り」と承認できる。\n");
                text.Append("- J4: Omniの変換の生成が成功すること。\n");
                text.Append("- J5: 生成されたShaderが、変換器の出力と一致すること。\n");
                text.Append("- J6: 生成されたShaderが、Unityで、全Passの頂点とfragmentを既定のkeywordでコンパイルできること。\n");
            }
            else
            {
                text.Append("次を、Omniが自動で判定する。G1〜G4をすべて満たすと「変換済み・未確認」になる。\n");
                text.Append("- G1: Shader Graphとして読め、Omniの形の検査を通ること。\n");
                text.Append("- G2: Omniが対数描画用の変換（Graphへの注入）に成功すること。\n");
                text.Append("- G3: 視線の使い方の警告（Omniが直せない箇所）が残っていないこと。直せない箇所は、次の「ヒント」に挙げる。\n");
                text.Append("- G4: 生成されたShaderが、Unityでコンパイルできること。\n");
                text.Append("- G5（警告だけで、失敗にはしない）: Custom Function Nodeの自作.hlslが、`_WorldSpaceCameraPos`などの物理カメラ位置を直接使っていないこと。\n");
            }

            text.Append("機械判定が成功しても、見た目は人が確かめる。AIが「合格」と断言してはいけない。");
            return text.ToString();
        }

        /// <summary>「ヒント」の節の本文（見出しを除く）。変換器の定義から生成するので、定義が変われば自動で変わります。</summary>
        public static string BuildHints(bool isGraph)
        {
            var text = new StringBuilder();
            RadialPipelineProfile profile = RadialPipelineProfile.Universal;

            text.Append("## 変換器が頂点入口で差し替える関数\n");
            var hooked = new List<string>();
            var notHooked = new List<string>();
            foreach (string symbol in profile.HookSymbols)
            {
                bool warps = HookWarpsShaderLab.TryGetValue(symbol, out bool value) && value;
                (warps ? hooked : notHooked).Add("`" + symbol + "`");
            }

            text.Append("- 変換器が差し替え対象にしている関数: ").Append(string.Join("、", ToList(profile.HookSymbols, true))).Append("。\n");
            if (hooked.Count > 0)
                text.Append("- 手書きのShader（ShaderLab）で、実際にワープが差し込まれるのは: ").Append(string.Join("、", hooked)).Append("。\n");
            if (notHooked.Count > 0)
                text.Append("- 次はShader Graphの変換経路でだけ差し替わる。手書きのPassで使っても、ワープされないまま通る（そのため規則5で禁止している）: ")
                    .Append(string.Join("、", notHooked)).Append("。\n");
            text.Append("- 差し替えは、Core.hlslを読み込んだ後のコードにだけ効く。頂点関数は、Core.hlslをincludeした後のPass本体に書く（規則4）。\n");

            if (!isGraph)
            {
                text.Append("\n## 変換器が自動で複製へ差し替えるURPのPassファイル\n");
                text.Append("次のURPのファイルをincludeしている場合、Omniが対応する複製へ差し替える。includeの書き方を、手で変えなくてよい（パスはURPのShadersフォルダからの相対）:\n");
                const string shaderRoot = "Packages/com.unity.render-pipelines.universal/Shaders/";
                var forks = new List<string>(profile.PassFileForks.Keys);
                forks.Sort(StringComparer.Ordinal);
                foreach (string path in forks)
                {
                    string shortPath = path.StartsWith(shaderRoot, StringComparison.Ordinal) ? path.Substring(shaderRoot.Length) : path;
                    text.Append("- ").Append(shortPath).Append('\n');
                }
            }

            if (isGraph)
            {
                text.Append("\n## Shader Graphで、Omniが自動で扱うもの、直せないもの\n");
                text.Append("- 自動で論理視線へ差し替わる: Tangent以外のView Directionノード、視線の入力が未接続のFresnel Effect、Reflection Probe、Sample Reflected Cubemap。\n");
                text.Append("- 変換器では自動修正できない。『Shader Graphの視線の直し方』に従い、利用者の判断が要る点をhumanDecisionsに書く:\n");
                foreach (GraphViewHazardKind kind in (GraphViewHazardKind[])Enum.GetValues(typeof(GraphViewHazardKind)))
                {
                    HazardDescriptions.TryGetValue(kind, out string description);
                    text.Append("  - ").Append(description ?? kind.ToString()).Append('\n');
                }
            }

            return text.ToString().TrimEnd('\n');
        }

        // ── 組み立て ────────────────────────────────────────────────

        private static OmniAiPrompt Build(OmniAiPromptRequest request, OmniAiPromptSource source, bool chat)
        {
            if (request == null) return Failure(OmniL10n.Tr("There is no request."));
            if (source == null) return Failure(OmniL10n.Tr("The AI prompt document is not available."));
            if (!OmniAiPathRules.IsSafeProjectRelative(request.SourcePath, out string pathProblem))
                return Failure(OmniL10n.Tr("The source path is not valid: {0}", pathProblem));
            if (!IsAiVisible(request.SourcePath))
                return Failure(OmniL10n.Tr("This Shader is not an editable custom Shader, so no AI request can be made: {0}", request.SourcePath));
            if (!chat && string.IsNullOrEmpty(request.ResultJsonPath))
                return Failure(OmniL10n.Tr("The result JSON path is missing."));
            if (!chat && !OmniAiPathRules.IsSafeProjectRelative(request.ResultJsonPath, out string resultProblem))
                return Failure(OmniL10n.Tr("The result JSON path is not valid: {0}", resultProblem));

            var prompt = new OmniAiPrompt();
            string sourcePath = OmniAiPathRules.Normalize(request.SourcePath);

            // 閉包を AI に見せてよいものへ絞る。対象を先頭にする。
            var included = new List<OmniAiOwnedFile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (OmniAiOwnedFile file in request.OwnedFiles ?? new List<OmniAiOwnedFile>())
            {
                if (file == null || string.IsNullOrEmpty(file.Path)) continue;
                string path = OmniAiPathRules.Normalize(file.Path);
                if (!seen.Add(path)) continue;
                if (IsAiVisible(path)) included.Add(new OmniAiOwnedFile(path, file.Content));
                else prompt.ExcludedFiles.Add(path);
            }

            if (!included.Exists(f => OmniAiPathRules.AreSame(f.Path, sourcePath)))
                included.Insert(0, new OmniAiOwnedFile(sourcePath, null));
            else
            {
                int index = included.FindIndex(f => OmniAiPathRules.AreSame(f.Path, sourcePath));
                OmniAiOwnedFile self = included[index];
                included.RemoveAt(index);
                included.Insert(0, self);
            }

            foreach (OmniAiOwnedFile file in included) prompt.IncludedFiles.Add(file.Path);

            string graphMode = chat || !string.Equals(request.GraphMode, OmniAiRequest.GraphDirect, StringComparison.Ordinal)
                ? OmniAiRequest.GraphManual
                : OmniAiRequest.GraphDirect;

            // 指示の部分（ファイル本文を除く）。
            var sections = new List<string>();
            sections.Add(source.Preamble);
            sections.Add(BuildTarget(request, source, sourcePath, included, chat));
            sections.Add(BuildStatus(request, graphMode));
            sections.Add(source.Main(OmniAiPromptSource.SectionRules).ToText());
            sections.Add(source.Main(OmniAiPromptSource.SectionRouting).ToText() + ExperimentalAddition(request, source));
            sections.Add(source.Main(OmniAiPromptSource.SectionForbidden).ToText());
            sections.Add("# Omniが機械判定する条件\n" + BuildMachineConditions(request.IsGraph));
            sections.Add("# ヒント\n" + BuildHints(request.IsGraph));
            if (request.IsGraph)
            {
                sections.Add("# Graphのノード要約\n" + (string.IsNullOrWhiteSpace(request.GraphSummary)
                    ? "（要約は取れていない。ファイルを読んで確かめる。）"
                    : request.GraphSummary.Trim()));
                sections.Add(source.Manager(OmniAiPromptSource.SectionGraphViewFix).ToText());
                if (graphMode == OmniAiRequest.GraphDirect)
                    sections.Add(source.Manager(OmniAiPromptSource.SectionGraphDirect).ToText());
                sections.Add(source.Manager(OmniAiPromptSource.SectionGraphManual).ToText());
            }

            string instructionsHead = string.Join("\n\n", sections);

            // 後半の固定の節。チャット用は、この前にファイル本文が入る。
            string fixedTail = chat
                ? source.Main(OmniAiPromptSource.SectionOutput).ToText() + "\n\n" +
                  source.Manager(OmniAiPromptSource.SectionChatAnswer).ToText() + "\n\n" +
                  source.Manager(OmniAiPromptSource.SectionResultJson).ToText()
                : source.Manager(OmniAiPromptSource.SectionAgentWork).ToText() + "\n\n" +
                  source.Manager(OmniAiPromptSource.SectionResultJson).ToText();
            string filesPart = chat ? BuildFilesSection(request, included, prompt) + "\n\n" : string.Empty;

            // 個人情報の検査。指示の部分に有れば止める（ファイル本文は利用者のものなので、警告にとどめる）。
            IReadOnlyList<string> markers = FindPersonalMarkers(instructionsHead + "\n\n" + fixedTail);
            if (markers.Count > 0)
                return Failure(OmniL10n.Tr("The prompt would contain a personal path or name (\"{0}\"), so it was not built.", markers[0]));

            prompt.Text = instructionsHead + "\n\n" + filesPart + fixedTail;
            if (chat && prompt.ContentBytes > ChatSizeWarningBytes)
            {
                prompt.Warnings.Add(OmniL10n.Tr("The files total {0} KB, which is large for a chat. Consider the agent version.",
                    (prompt.ContentBytes / 1024).ToString(CultureInfo.InvariantCulture)));
            }

            prompt.Success = true;
            return prompt;
        }

        private static string ExperimentalAddition(OmniAiPromptRequest request, OmniAiPromptSource source)
        {
            if (!request.ExperimentalDeferred) return string.Empty;
            OmniAiPromptSection route = source.Experimental(OmniAiPromptSource.SectionExperimentalRoute);
            return route == null ? string.Empty : "\n\n" + route.ToText();
        }

        private static string BuildTarget(OmniAiPromptRequest request, OmniAiPromptSource source, string sourcePath,
            List<OmniAiOwnedFile> included, bool chat)
        {
            var text = new StringBuilder();
            text.Append("# 対象\n");
            text.Append("- 対象のShader: ").Append(sourcePath);
            if (!string.IsNullOrWhiteSpace(request.ShaderName)) text.Append("（Shader名: ").Append(request.ShaderName.Trim()).Append('）');
            if (request.IsGraph) text.Append("。Shader Graph。ノードの要約は「Graphのノード要約」に示す");
            text.Append('\n');

            string directory = OmniAiPathRules.DirectoryOf(sourcePath);
            if (chat)
            {
                text.Append("- 変更してよい範囲: 下の「対象のファイル」に示したファイルだけ。変更後の内容は、返事に書く。\n");
            }
            else
            {
                text.Append("- このUnityプロジェクトをワークスペースとして開いたCodexなどの作業エージェントへの依頼。対象と診断を調べ、許可範囲で安全に修正できる場合は提案だけで終えず、対象の資産を実際に編集して保存する。手順書へ切り替える条件は下の規則に従う。\n");
                text.Append("- 変更してよい範囲: 次のファイルだけ（プロジェクトからの相対パス）。\n");
                foreach (OmniAiOwnedFile file in included) text.Append("  - ").Append(file.Path).Append('\n');
            }

            text.Append("  新しいファイルは、対象と同じフォルダ（").Append(directory)
                .Append("）に、拡張子が.shader／.hlsl／.shadergraphのものだけ作ってよい。\n");
            text.Append("  共有Sub Graphの利用先は、GraphとSub Graphの参照を読み取り専用で調べる。共有資産や許可外の利用先は編集範囲に追加しない。\n");
            text.Append("  他のMaterial、Scene、Assets/Radialの生成物は、変更も参照もしない。Packages内やOmniのパッケージ内のファイルは、編集も複製もしない（#includeで読み込むのは構わない）。\n");
            text.Append(source.InvariantsBullet()).Append('\n');
            text.Append("- 私の目的: ").Append(string.IsNullOrWhiteSpace(request.Purpose) ? DefaultPurpose : request.Purpose.Trim());
            if (!chat)
                text.Append("\n- 結果JSONの保存先: ").Append(OmniAiPathRules.Normalize(request.ResultJsonPath))
                    .Append("（プロジェクトからの相対パス。作業の最後に1回だけ書く）");
            return text.ToString();
        }

        private static string BuildStatus(OmniAiPromptRequest request, string graphMode)
        {
            var text = new StringBuilder();
            text.Append("# 今回の状況\n");
            string unity = string.IsNullOrWhiteSpace(request.UnityVersion) ? "不明" : request.UnityVersion.Trim();
            string urp = string.IsNullOrWhiteSpace(request.UrpVersion) ? "不明" : request.UrpVersion.Trim();
            text.Append("- 環境: Unity ").Append(unity).Append("、URP ").Append(urp).Append("（Forward／Forward+のみ対応）。\n");
            text.Append("- 試行回数: ").Append(Math.Max(1, request.Attempt)).Append("回目（結果JSONのattemptに、この数字を書く）。\n");
            text.Append("- 実験的な振り分けI: ").Append(request.ExperimentalDeferred ? "有効" : "無効").Append('\n');
            if (request.IsGraph)
            {
                text.Append("- 対象はShader Graph。規則1〜14はShaderLab用なので、Custom Function Nodeの自作.hlslに当たるものだけ適用し、当たらないものはN/Aにする。\n");
                text.Append("- Shader Graphの作業の形: ")
                    .Append(graphMode == OmniAiRequest.GraphDirect ? "直接編集（.shadergraphを直接編集してよい）" : "手順書（Graphのファイルは編集しない）")
                    .Append('\n');
            }

            if (!string.IsNullOrEmpty(request.SwitchFailure))
            {
                text.Append("- 切り替え時の生成・更新失敗（診断データ）: ")
                    .Append(request.SwitchFailure.Replace("\r", string.Empty).Replace("\n", " ")).Append('\n');
            }
            AppendJudge(text, request.Judge);
            AppendPrevious(text, request);
            return text.ToString().TrimEnd('\n');
        }

        private static void AppendJudge(StringBuilder text, OmniJudgeReport judge)
        {
            if (judge == null)
            {
                text.Append("- Omniの機械判定: まだ判定していない（変換に失敗しているときは、Consoleの`[OmniShaderGen]`や`[RadialConverter]`の行が手掛かりになる）。\n");
                return;
            }

            if (judge.passed)
            {
                text.Append("- Omniの機械判定: 現在は成功している。\n");
                return;
            }

            text.Append("- Omniの機械判定: 失敗している。失敗の内容:\n");
            if (!string.IsNullOrWhiteSpace(judge.firstFailure))
                text.Append("  - 最初の失敗: ").Append(OneLine(judge.firstFailure)).Append('\n');

            foreach (OmniJudgeStage stage in judge.stages ?? new List<OmniJudgeStage>())
            {
                if (stage == null || stage.ok) continue;
                text.Append("  - 段 ").Append(stage.id).Append(": ").Append(OneLine(stage.detail)).Append('\n');
            }

            foreach (OmniJudgePass pass in judge.passes ?? new List<OmniJudgePass>())
            {
                if (pass == null || IsHealthyPass(pass)) continue;
                text.Append("  - Pass \"").Append(pass.pass).Append("\"（SubShader ").Append(pass.subShader)
                    .Append("、LightMode=").Append(string.IsNullOrEmpty(pass.lightMode) ? "なし" : pass.lightMode)
                    .Append("）: ").Append(pass.outcome);
                if (!string.IsNullOrWhiteSpace(pass.detail)) text.Append(" — ").Append(OneLine(pass.detail));
                text.Append('\n');
            }

            foreach (OmniJudgeSilentHit hit in judge.silent ?? new List<OmniJudgeSilentHit>())
            {
                if (hit == null || hit.approved) continue;
                text.Append("  - ワープされない書き方の検出: ").Append(hit.file).Append(':').Append(hit.line)
                    .Append(" `").Append(hit.pattern).Append('`');
                if (!string.IsNullOrEmpty(hit.pass)) text.Append("（Pass \"").Append(hit.pass).Append("\"）");
                text.Append('\n');
            }

            foreach (OmniJudgeCompileMessage message in judge.compile ?? new List<OmniJudgeCompileMessage>())
            {
                if (message == null) continue;
                text.Append("  - コンパイルエラー: Pass \"").Append(message.pass).Append("\"（").Append(message.stage).Append("）");
                if (message.line > 0) text.Append(" 行").Append(message.line);
                text.Append(": ").Append(OneLine(message.message)).Append('\n');
            }
        }

        private static bool IsHealthyPass(OmniJudgePass pass)
        {
            string lightMode = pass.lightMode ?? string.Empty;
            if (string.Equals(lightMode, "ShadowCaster", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lightMode, "Meta", StringComparison.OrdinalIgnoreCase)) return true;
            return string.Equals(pass.outcome, "Injected", StringComparison.Ordinal) ||
                   string.Equals(pass.outcome, "SkippedAlreadyInjected", StringComparison.Ordinal);
        }

        private static void AppendPrevious(StringBuilder text, OmniAiPromptRequest request)
        {
            if (request.Attempt <= 1) return;
            if (request.PreviousResult == null)
            {
                text.Append("- 前回の依頼の結果JSONは取り込めていない。対象のファイルは、前回の編集が入っているかもしれないので、今の内容を読む。\n");
                return;
            }

            text.Append("- 前回（").Append(request.Attempt - 1).Append("回目）のあなたの結果JSONは、次のとおり。その後も、Omniの判定は成功していない。")
                .Append("同じ修正を繰り返さず、上の失敗の内容に合わせて直す。直せないときは、書き換えず、理由を報告する。\n");
            text.Append(Fence(request.PreviousResult.ToJson(), "json")).Append('\n');
        }

        private static string BuildFilesSection(OmniAiPromptRequest request, List<OmniAiOwnedFile> included, OmniAiPrompt prompt)
        {
            var text = new StringBuilder();
            text.Append("# 対象のファイル\n");
            text.Append("次が、変更してよいファイルの現在の内容。\n");
            foreach (OmniAiOwnedFile file in included)
            {
                bool isGraphSource = request.IsGraph && OmniAiPathRules.AreSame(file.Path, request.SourcePath);
                text.Append("\n## ").Append(file.Path).Append('\n');
                if (isGraphSource)
                {
                    text.Append("（Shader Graphは、JSONの全文を入れない。上の「Graphのノード要約」を使う。）\n");
                    continue;
                }

                if (file.Content == null)
                {
                    prompt.Warnings.Add(OmniL10n.Tr("The content of \"{0}\" was not provided.", file.Path));
                    text.Append("（内容は渡されていない。）\n");
                    continue;
                }

                string content = StripBom(file.Content).Replace("\r\n", "\n");
                prompt.ContentBytes += Encoding.UTF8.GetByteCount(content);
                IReadOnlyList<string> markers = FindPersonalMarkers(content);
                if (markers.Count > 0)
                    prompt.Warnings.Add(OmniL10n.Tr("\"{0}\" seems to contain a personal path or name (\"{1}\"). Check it before pasting.", file.Path, markers[0]));
                text.Append(Fence(content, "text")).Append('\n');
            }

            return text.ToString().TrimEnd('\n');
        }

        // ── 小道具 ──────────────────────────────────────────────────

        private static readonly Regex s_DriveRegex = new Regex(@"(?<![A-Za-z0-9])[A-Za-z]:[\\/][^\s""'`]*", RegexOptions.Compiled);

        private static readonly string[] s_UserFolderMarkers = { "/Users/", "\\Users\\", "/home/" };

        private static void AddDistinct(List<string> list, string value)
        {
            if (!list.Contains(value)) list.Add(value);
        }

        private static List<string> ToList(string[] symbols, bool quote)
        {
            var list = new List<string>();
            foreach (string symbol in symbols) list.Add(quote ? "`" + symbol + "`" : symbol);
            return list;
        }

        private static string OneLine(string text) =>
            string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\r", " ").Replace('\n', ' ').Trim();

        private static string StripBom(string text) => text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text;

        /// <summary>本文のどの連続よりも長い柵で囲む（本文に ``` があっても囲みが崩れない）。</summary>
        internal static string Fence(string content, string language)
        {
            int longest = 0;
            int run = 0;
            foreach (char c in content ?? string.Empty)
            {
                run = c == '`' ? run + 1 : 0;
                if (run > longest) longest = run;
            }

            string fence = new string('`', Math.Max(3, longest + 1));
            return fence + language + "\n" + (content ?? string.Empty).TrimEnd('\n') + "\n" + fence;
        }

        private static bool IsEditablePackage(string path)
        {
            if (EditablePackageOverride != null) return EditablePackageOverride(path);
            try
            {
                PackageInfo info = PackageInfo.FindForAssetPath(path);
                return info != null && (info.source == PackageSource.Embedded || info.source == PackageSource.Local);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static OmniAiPrompt Failure(string error) => new OmniAiPrompt { Success = false, Error = error };
    }
}
