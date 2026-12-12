using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>確認済みボタンの出し方。</summary>
    internal enum OmniAiConfirmButton
    {
        /// <summary>出さない（機械判定に合格していない）。</summary>
        Hidden,

        /// <summary>「確認済みにする」（青のとき）。</summary>
        Confirm,

        /// <summary>「確認を外す」（緑のとき）。</summary>
        Unconfirm,
    }

    /// <summary>パネルの文言と判断の純粋な関数です（Unity の GUI を使わない）。</summary>
    internal static class OmniAiPanelText
    {
        /// <summary>確認のダイアログに並べるファイルの最大数。</summary>
        internal const int MaxListedFiles = 20;

        /// <summary>
        /// 詳細欄の見出しの 1 行。確定していない合格（事前判定の合格、コンパイルを飛ばした合格）は、「変換済み」と言わず、
        /// 「コンパイルまでは未確認」と説明する。
        /// </summary>
        internal static string Headline(OmniAiShaderView view)
        {
            if (view == null) return OmniAiConversionStatusText.Label(OmniAiConversionStatus.None);
            if (view.Status == OmniAiConversionStatus.None && view.Report != null && view.Report.passed)
                return OmniL10n.Tr("Not judged in full (the preliminary checks passed)");
            string label = OmniAiConversionStatusText.Label(view.Status, view.Attempt);
            if (view.ShowsBeta) label += " (β)";
            return label;
        }

        /// <summary>
        /// 一覧の状態アイコンのツールチップ。状態名と最初の失敗の理由に、生成物があるのに機械判定に合格していない（状態の文字は「Done」のまま）ときの補足を足す。
        /// </summary>
        internal static string RowTooltip(OmniAiShaderView view, bool generatedFileExists)
        {
            if (view == null) return string.Empty;
            string tooltip = view.StatusTooltip ?? string.Empty;
            bool failing = view.Status == OmniAiConversionStatus.Unconvertible || view.Status == OmniAiConversionStatus.AiFailedAgain;
            if (generatedFileExists && failing)
                tooltip += "\n" + OmniL10n.Tr("A generated Shader exists, but it did not pass the machine judgement.");
            return tooltip;
        }

        internal static string RepairInstructions(OmniAiConversionResult result)
        {
            var text = new StringBuilder();
            int number = 0;
            foreach (string step in result.graph.steps)
            {
                if (string.IsNullOrWhiteSpace(step)) continue;
                if (text.Length > 0) text.AppendLine().AppendLine();
                text.Append(++number).Append(". ").Append(step.Trim());
            }
            return text.ToString();
        }

        internal static string ImportError(OmniAiShaderView view) => string.IsNullOrEmpty(view?.ResultError)
            ? null : OmniL10n.Tr("The AI result was not imported: {0}", view.ResultError);

        internal static bool IsViewDirectionStage(OmniJudgeStage stage) => stage?.id == OmniCustomShaderJudge.StageG3;

        /// <summary>見出しの下に出す、失敗や対応不可の説明。無ければ null（出さない）。</summary>
        internal static string FailureText(OmniAiShaderView view)
        {
            if (view == null) return null;
            switch (view.Status)
            {
                case OmniAiConversionStatus.AiNotApplicable:
                    return NotApplicableText(view);
                case OmniAiConversionStatus.Unconvertible:
                case OmniAiConversionStatus.AiFailedAgain:
                case OmniAiConversionStatus.AiPending:
                    return string.IsNullOrEmpty(view.FirstFailure)
                        ? null
                        : OmniL10n.Tr("First failure: {0}", view.FirstFailure);
                default:
                    return null;
            }
        }

        /// <summary>灰色の「AI判定: 対応不可」の説明（振り分けと理由、人が判断すべき箇所）。</summary>
        internal static string NotApplicableText(OmniAiShaderView view)
        {
            OmniAiConversionResult result = view?.Result;
            if (result == null) return OmniL10n.Tr("The AI answered that this Shader cannot be handled.");
            var text = new StringBuilder();
            text.Append(OmniL10n.Tr("The AI answered that this Shader cannot be handled (route {0}).", result.route));
            if (!string.IsNullOrWhiteSpace(result.routeReason)) text.Append('\n').Append(result.routeReason.Trim());
            OmniAiRuleResult failed = result.FirstFailedRule();
            if (failed != null)
                text.Append('\n').Append(OmniL10n.Tr("Rule {0}: {1}", failed.id, failed.reason));
            if (result.humanDecisions != null)
            {
                foreach (OmniAiHumanDecision decision in result.humanDecisions)
                {
                    if (decision == null) continue;
                    text.Append('\n').Append(OmniL10n.Tr("Needs a human decision: {0} {1} {2}", decision.kind, decision.location, decision.detail));
                }
            }

            return text.ToString();
        }

        /// <summary>依頼のボタンを使えない理由。使えるなら null。</summary>
        internal static string RequestDisabledReason(OmniAiShaderView view, bool blocked, bool failedDuringSwitch = false)
        {
            if (view == null) return OmniL10n.Tr("This Shader has not been checked yet.");
            if (blocked) return OmniL10n.Tr("Cannot run during Play Mode or compilation.");
            if (view.JudgeQueued) return OmniL10n.Tr("Judging…");
            if (!failedDuringSwitch &&
                (view.Status == OmniAiConversionStatus.ConvertedUnconfirmed || view.Status == OmniAiConversionStatus.Confirmed))
                return OmniL10n.Tr("The Shader already passed the machine judgement.");
            return null;
        }

        internal static OmniAiConfirmButton ConfirmButton(OmniAiShaderView view)
        {
            if (view == null) return OmniAiConfirmButton.Hidden;
            if (view.Status == OmniAiConversionStatus.ConvertedUnconfirmed) return OmniAiConfirmButton.Confirm;
            if (view.Status == OmniAiConversionStatus.Confirmed) return OmniAiConfirmButton.Unconfirm;
            return OmniAiConfirmButton.Hidden;
        }

        /// <summary>青のときの補足（確認の後に内容が変わった、生成物が判定の後に変わった）。無ければ null。</summary>
        internal static string ConfirmationHint(OmniAiShaderView view)
        {
            if (view == null) return null;
            if (view.Status == OmniAiConversionStatus.ConvertedUnconfirmed &&
                view.Confirmation == Omni.Converter.OmniCustomShaderConversionConfirmations.State.Changed)
                return OmniL10n.Tr("This Shader was marked as confirmed, but it (or its generated file) changed afterwards. Check the result again and confirm it.");
            if (view.OutputDrifted)
                return OmniL10n.Tr("The generated Shader changed after the last judgement. Judge again to check the new content.");
            return null;
        }

        /// <summary>判定の段の 1 行（最初の行だけ）。</summary>
        internal static string StageLine(OmniJudgeStage stage)
        {
            if (stage == null) return string.Empty;
            string detail = stage.detail ?? string.Empty;
            int newline = detail.IndexOfAny(new[] { '\r', '\n' });
            if (newline >= 0) detail = detail.Substring(0, newline);
            return (stage.ok ? "[OK] " : "[NG] ") + stage.id + "  " + detail;
        }

        /// <summary>失敗した段の 2 行目以降（検出行やコンパイルエラーなど）。無ければ空。</summary>
        internal static string StageRest(OmniJudgeStage stage)
        {
            if (stage == null || stage.ok || string.IsNullOrEmpty(stage.detail)) return string.Empty;
            int newline = stage.detail.IndexOfAny(new[] { '\r', '\n' });
            return newline < 0 ? string.Empty : stage.detail.Substring(newline + 1).Trim();
        }

        internal static string PassLine(OmniJudgePass pass)
        {
            if (pass == null) return string.Empty;
            string lightMode = string.IsNullOrEmpty(pass.lightMode) ? "-" : pass.lightMode;
            string line = "SubShader " + pass.subShader + " / \"" + pass.pass + "\" / LightMode=" + lightMode + " / " + pass.outcome;
            if (!string.IsNullOrWhiteSpace(pass.detail))
            {
                string detail = pass.detail.Replace("\r", " ").Replace('\n', ' ').Trim();
                line += " — " + detail;
            }

            return line;
        }

        internal static string SilentHitLine(OmniJudgeSilentHit hit)
        {
            if (hit == null) return string.Empty;
            string line = hit.file + ":" + hit.line + "  " + hit.pattern;
            if (!string.IsNullOrEmpty(hit.pass)) line += "  [" + hit.pass + "]";
            return line;
        }

        internal static string CompileLine(OmniJudgeCompileMessage message)
        {
            if (message == null) return string.Empty;
            string line = message.pass + " " + message.stage;
            if (message.line > 0) line += ":" + message.line;
            return line + ": " + message.message;
        }

        /// <summary>戻し方の説明（1 ファイルぶん）。</summary>
        internal static string DescribeRestoreChange(OmniAiRestoreChange change)
        {
            switch (change)
            {
                case OmniAiRestoreChange.Modified:
                    return OmniL10n.Tr("overwrite with the backup");
                case OmniAiRestoreChange.Created:
                    return OmniL10n.Tr("move to the trash (created after the request)");
                case OmniAiRestoreChange.Deleted:
                    return OmniL10n.Tr("write back (deleted after the request)");
                default:
                    return OmniL10n.Tr("no change");
            }
        }

        /// <summary>戻すときの確認ダイアログの本文。AI の後に人が直したファイルは警告する。</summary>
        internal static string RestoreConfirmMessage(IReadOnlyList<OmniAiRestoreItem> items)
        {
            var text = new StringBuilder();
            int changed = 0;
            int humanEdited = 0;
            var lines = new List<string>();
            foreach (OmniAiRestoreItem item in items)
            {
                if (item.Change == OmniAiRestoreChange.Unchanged) continue;
                changed++;
                if (item.HumanEditedAfterAi) humanEdited++;
                string line = "- " + item.Path + ": " + DescribeRestoreChange(item.Change);
                if (item.HumanEditedAfterAi) line += " " + OmniL10n.Tr("(edited by hand after the AI finished)");
                lines.Add(line);
            }

            text.Append(OmniL10n.Tr("Restore {0} file(s) to the state when the request was made?", changed)).Append('\n');
            for (int i = 0; i < lines.Count && i < MaxListedFiles; i++) text.Append(lines[i]).Append('\n');
            if (lines.Count > MaxListedFiles)
                text.Append(OmniL10n.Tr("… {0} more", lines.Count - MaxListedFiles)).Append('\n');
            if (humanEdited > 0)
                text.Append('\n').Append(OmniL10n.Tr("{0} file(s) were edited by hand after the AI finished. Restoring loses those edits too.", humanEdited)).Append('\n');
            text.Append('\n').Append(OmniL10n.Tr("Files the AI created are moved to the Unity trash. The AI request is withdrawn."));
            return text.ToString();
        }

        /// <summary>戻すものがあるか（退避と同じファイルだけなら戻す意味がない）。</summary>
        internal static int CountRestorable(IReadOnlyList<OmniAiRestoreItem> items)
        {
            int count = 0;
            if (items == null) return 0;
            foreach (OmniAiRestoreItem item in items)
            {
                if (item.Change != OmniAiRestoreChange.Unchanged) count++;
            }

            return count;
        }

        /// <summary>コピー前の確認ダイアログの本文。含めるファイル、除いたファイル、警告を見せる。</summary>
        internal static string PromptConfirmMessage(OmniAiPreparedRequest prepared)
        {
            var text = new StringBuilder();
            bool chat = prepared.Mode == OmniAiRequest.ModeChat;
            OmniAiPrompt prompt = prepared.Prompt;
            text.Append(chat
                ? OmniL10n.Tr("The text includes the contents of these {0} file(s). Check them before pasting it into a chat:", prompt.IncludedFiles.Count)
                : OmniL10n.Tr("The prompt lets the agent edit these {0} file(s) (paths only, no contents):", prompt.IncludedFiles.Count)).Append('\n');
            AppendFiles(text, prompt.IncludedFiles);
            if (prompt.ExcludedFiles.Count > 0)
            {
                text.Append('\n').Append(OmniL10n.Tr("Not included (outside the files an AI may see or edit): {0}", prompt.ExcludedFiles.Count)).Append('\n');
                AppendFiles(text, prompt.ExcludedFiles);
            }

            if (prompt.Warnings.Count > 0)
            {
                text.Append('\n').Append(OmniL10n.Tr("Warnings:")).Append('\n');
                foreach (string warning in prompt.Warnings) text.Append("- ").Append(warning).Append('\n');
            }

            text.Append('\n').Append(OmniL10n.Tr("Copying records this request (attempt {0}) and backs up the files above so you can restore them.", prepared.Attempt));
            return text.ToString();
        }

        private static void AppendFiles(StringBuilder text, IReadOnlyList<string> files)
        {
            for (int i = 0; i < files.Count && i < MaxListedFiles; i++) text.Append("- ").Append(files[i]).Append('\n');
            if (files.Count > MaxListedFiles) text.Append(OmniL10n.Tr("… {0} more", files.Count - MaxListedFiles)).Append('\n');
        }
    }

    /// <summary>一覧の選択行から、現在の依頼の手順を読むためのポップアップ。</summary>
    internal sealed class OmniAiRepairInstructionsPopup : PopupWindowContent
    {
        private readonly OmniAiConversionResult m_Result;
        private readonly string m_Instructions;
        private Vector2 m_Scroll;

        internal OmniAiRepairInstructionsPopup(OmniAiConversionResult result)
        {
            m_Result = result;
            m_Instructions = OmniAiPanelText.RepairInstructions(result);
        }

        public override Vector2 GetWindowSize() => new Vector2(540f, 340f);

        public override void OnGUI(Rect rect)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Repair instructions"), EditorStyles.boldLabel);
                if (GUILayout.Button(OmniL10n.Tr("Copy instructions"), GUILayout.ExpandWidth(false)))
                    EditorGUIUtility.systemCopyBuffer = m_Instructions;
            }

            EditorGUILayout.LabelField(new GUIContent(m_Result.source, m_Result.source), EditorStyles.miniLabel);
            using (var scroll = new EditorGUILayout.ScrollViewScope(m_Scroll))
            {
                m_Scroll = scroll.scrollPosition;
                GUILayout.Label(m_Instructions, EditorStyles.wordWrappedLabel);
                foreach (OmniAiHumanDecision decision in m_Result.humanDecisions)
                {
                    if (decision == null) continue;
                    EditorGUILayout.LabelField(OmniL10n.Tr("Needs a human decision: {0} {1} {2}",
                        decision.kind, decision.location, decision.detail), EditorStyles.wordWrappedLabel);
                }
                foreach (string item in m_Result.unverified)
                {
                    if (string.IsNullOrWhiteSpace(item)) continue;
                    EditorGUILayout.LabelField(OmniL10n.Tr("Unverified: {0}", item), EditorStyles.wordWrappedLabel);
                }
            }
        }
    }

    /// <summary>状態アイコンの描画です（Shaders タブの一覧の状態セルと、詳細欄の見出しで使う）。</summary>
    internal static class OmniAiConversionIcons
    {
        /// <summary>色の分類を実際の色にする。青以外は Unity 組込みアイコンが元から持つ色なので、色を掛けない。</summary>
        internal static Color TintOf(OmniAiConversionIconColor color)
        {
            switch (color)
            {
                case OmniAiConversionIconColor.Blue:
                    return new Color(0.35f, 0.6f, 1f, 1f);
                default:
                    return Color.white;
            }
        }

        /// <summary>
        /// 状態アイコンを描き、同じ矩形にツールチップを付ける。実験的な経路は「β」、n 回目の失敗は数字を重ねる。
        /// 青は組込みの灰色の丸（TestNormal）を青で着色する（緑の TestPassed に青を掛けると青緑になるため）。
        /// </summary>
        internal static void Draw(Rect rect, OmniAiConversionStatus status, bool beta, int attempt, string tooltip)
        {
            string name = OmniAiConversionStatusText.IconName(status);
            if (string.IsNullOrEmpty(name)) return;
            OmniAiConversionIconColor color = OmniAiConversionStatusText.ColorOf(status);
            Texture image = null;
            if (color == OmniAiConversionIconColor.Blue) image = EditorGUIUtility.IconContent("TestNormal").image;
            if (image == null) image = EditorGUIUtility.IconContent(name).image;

            if (Event.current.type == EventType.Repaint && image != null)
                GUI.DrawTexture(rect, image, ScaleMode.ScaleToFit, true, 0f, TintOf(color), 0f, 0f);
            GUI.Label(rect, new GUIContent(string.Empty, tooltip ?? string.Empty));

            // アイコンの角に重ねる。β は左下、n 回目は右下。
            if (beta) DrawBadge(new Rect(rect.x - 4f, rect.yMax - 11f, 12f, 12f), "β");
            if (OmniAiConversionStatusText.ShowsAttempt(status) && attempt > 0)
                DrawBadge(new Rect(rect.xMax - 8f, rect.yMax - 11f, 12f, 12f), attempt.ToString());
        }

        private static void DrawBadge(Rect rect, string text)
        {
            var style = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 9,
                padding = new RectOffset(0, 0, 0, 0),
            };
            style.normal.textColor = Color.white;
            GUI.Label(rect, text, style);
        }
    }

    /// <summary>
    /// Shaders タブの詳細欄に出す、自作 Shader の「AI 変換依頼」欄です。状態の見出し、最初の失敗、判定の詳細、チャット用・エージェント用のコピー、
    /// AI の返事の取り込み、再判定、確認済み、検出の承認、退避から戻す、実験的な Deferred の切替を持ちます。
    /// <para>
    /// 契約: 描画中に判定・走査・入出力をしません（状態は <see cref="OmniAiConversionCoordinator"/> が覚えた結果を読むだけ）。
    /// ボタンの動作は <c>EditorApplication.delayCall</c> へ回し、描画の途中で欄の構成が変わらないようにします。
    /// 欄は一覧の下に出るので、欄の内容が変わっても一覧の位置は動きません。
    /// </para>
    /// </summary>
    internal sealed class OmniAiConversionPanel
    {
        private readonly OmniAiConversionCoordinator m_Coordinator;
        private readonly Action<string> m_Log;
        private readonly Func<EditorWindow> m_Host;
        private string m_PanelPath;
        private bool m_ShowDetails;
        private bool m_ShowPaste;
        private bool m_ShowExperimentalNote;
        private string m_PasteText = string.Empty;
        private bool m_ActionQueued;

        internal OmniAiConversionPanel(OmniAiConversionCoordinator coordinator, Action<string> log, Func<EditorWindow> host)
        {
            m_Coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            m_Log = log ?? (_ => { });
            m_Host = host ?? (() => null);
        }

        /// <summary>この Shader の欄を描く。ScrollView の中で呼ぶ。</summary>
        internal string SwitchFailure { private get; set; }
        internal bool ShowsViewDiagnosticInShaderDetails { private get; set; }

        internal void Draw(string sourcePath)
        {
            if (!string.Equals(m_PanelPath, sourcePath, StringComparison.OrdinalIgnoreCase))
            {
                m_PanelPath = sourcePath;
                m_PasteText = string.Empty;
            }

            OmniAiShaderView view = m_Coordinator.TryGetView(sourcePath);
            // 構成に関わる設定は、描画の最初に 1 度だけ読む（クリックで変わっても、同じ描画の中の欄の数は変えない）。
            bool experimental = OmniManagerUserSettings.ExperimentalDeferredConversion;

            EditorGUILayout.LabelField(OmniL10n.Tr("AI Conversion"), EditorStyles.boldLabel);
            if (view == null)
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Not judged yet. Refresh the tab to judge."), EditorStyles.miniLabel);
                DrawExperimental(experimental);
                return;
            }

            bool blocked = Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating;
            DrawStatusRow(view);
            DrawNotes(view);
            DrawSilentHits(view);
            DrawDetails(view);
            DrawRequestButtons(view, blocked);
            DrawPaste(view);
            DrawConfirmAndRestore(view);
            DrawExperimental(experimental);
        }

        private void DrawStatusRow(OmniAiShaderView view)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                Rect iconRect = GUILayoutUtility.GetRect(18f, 18f, GUILayout.Width(18f), GUILayout.Height(18f));
                OmniAiConversionIcons.Draw(iconRect, view.Status, view.ShowsBeta, view.Attempt, view.StatusTooltip);
                EditorGUILayout.LabelField(
                    new GUIContent(OmniAiPanelText.Headline(view), view.StatusTooltip ?? string.Empty), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(view.JudgeQueued))
                {
                    var content = new GUIContent(
                        view.JudgeQueued ? OmniL10n.Tr("Judging…") : OmniL10n.Tr("Judge Again"),
                        OmniL10n.Tr("Run the full machine judgement again: Omni converts the Shader and compiles every Pass. It can take a while for a large Shader."));
                    if (GUILayout.Button(content, GUILayout.ExpandWidth(false)))
                    {
                        string path = view.Path;
                        Defer(() => m_Coordinator.RequestJudge(path, full: true));
                    }
                }
            }
        }

        private void DrawNotes(OmniAiShaderView view)
        {
            string failure = OmniAiPanelText.FailureText(view);
            if (!string.IsNullOrEmpty(failure))
            {
                EditorGUILayout.HelpBox(
                    failure, view.Status == OmniAiConversionStatus.AiNotApplicable ? MessageType.Info : MessageType.Warning);
            }

            string hint = OmniAiPanelText.ConfirmationHint(view);
            if (!string.IsNullOrEmpty(hint)) EditorGUILayout.HelpBox(hint, MessageType.Info);
            if (!string.IsNullOrEmpty(view.Message)) EditorGUILayout.HelpBox(view.Message, MessageType.Info);
        }

        // 検出（黙って未ワープになる書き方）は、承認の操作があるので折りたたまず出す。
        private void DrawSilentHits(OmniAiShaderView view)
        {
            if (view.Report == null || view.Report.silent == null || view.Report.silent.Count == 0) return;
            EditorGUILayout.LabelField(OmniL10n.Tr("Detections that are drawn without the warp:"), EditorStyles.miniBoldLabel);
            foreach (OmniJudgeSilentHit hit in view.Report.silent)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(
                        (hit.approved ? "[" + OmniL10n.Tr("approved") + "] " : string.Empty) + OmniAiPanelText.SilentHitLine(hit),
                        EditorStyles.wordWrappedMiniLabel);
                    using (new EditorGUI.DisabledScope(view.JudgeQueued || string.IsNullOrEmpty(hit.fingerprint)))
                    {
                        string path = view.Path;
                        string fingerprint = hit.fingerprint;
                        if (hit.approved)
                        {
                            if (GUILayout.Button(OmniL10n.Tr("Revoke Approval"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                                Defer(() => Report(m_Coordinator.RevokeSilentHit(path, fingerprint)));
                        }
                        else if (GUILayout.Button(
                                     OmniL10n.TrContent("Approve as False Positive",
                                         "Treat this detection as a mistake of the checker. The approval is saved in a project asset (shared through version control) and applies only to this exact code."),
                                     EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        {
                            Defer(() => Report(m_Coordinator.ApproveSilentHit(path, fingerprint)));
                        }
                    }
                }
            }
        }

        private void DrawDetails(OmniAiShaderView view)
        {
            if (view.Report == null) return;
            m_ShowDetails = EditorGUILayout.Foldout(m_ShowDetails, OmniL10n.Tr("Judgement details"), true);
            if (!m_ShowDetails) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                foreach (OmniJudgeStage stage in view.Report.stages)
                {
                    if (ShowsViewDiagnosticInShaderDetails && OmniAiPanelText.IsViewDirectionStage(stage)) continue;
                    EditorGUILayout.LabelField(OmniAiPanelText.StageLine(stage), EditorStyles.wordWrappedMiniLabel);
                    string rest = OmniAiPanelText.StageRest(stage);
                    if (!string.IsNullOrEmpty(rest))
                        EditorGUILayout.LabelField(rest, EditorStyles.wordWrappedMiniLabel);
                }

                if (view.Report.passes != null && view.Report.passes.Count > 0)
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("Passes:"), EditorStyles.miniBoldLabel);
                    foreach (OmniJudgePass pass in view.Report.passes)
                        EditorGUILayout.LabelField(OmniAiPanelText.PassLine(pass), EditorStyles.wordWrappedMiniLabel);
                }

                if (view.Report.compile != null && view.Report.compile.Count > 0)
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("Compile messages:"), EditorStyles.miniBoldLabel);
                    foreach (OmniJudgeCompileMessage message in view.Report.compile)
                        EditorGUILayout.LabelField(OmniAiPanelText.CompileLine(message), EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        private void DrawRequestButtons(OmniAiShaderView view, bool blocked)
        {
            string switchFailure = SwitchFailure;
            string disabledReason = OmniAiPanelText.RequestDisabledReason(view, blocked, !string.IsNullOrEmpty(switchFailure));
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(disabledReason != null))
                {
                    if (GUILayout.Button(
                            OmniL10n.TrContent("Copy for Chat",
                                "Copy a prompt that includes the full text of the Shader and the files it includes. Paste it into any AI chat, then paste the AI's reply back here."),
                            GUILayout.ExpandWidth(false)))
                    {
                        string path = view.Path;
                        Defer(() => CopyPrompt(path, OmniAiRequest.ModeChat, switchFailure));
                    }

                    if (GUILayout.Button(
                            OmniL10n.TrContent("Copy for Agent",
                                "Copy a prompt that names the files by project-relative path. An AI agent that can edit files works in this project, writes its result JSON to the given path, and Omni judges again when it saves."),
                            GUILayout.ExpandWidth(false)))
                    {
                        string path = view.Path;
                        Defer(() => CopyPrompt(path, OmniAiRequest.ModeAgent, switchFailure));
                    }
                }
            }

            if (disabledReason != null) EditorGUILayout.LabelField(disabledReason, EditorStyles.miniLabel);
        }

        private void DrawPaste(OmniAiShaderView view)
        {
            m_ShowPaste = EditorGUILayout.Foldout(m_ShowPaste, OmniL10n.Tr("Import the AI's Reply"), true);
            string error = OmniAiPanelText.ImportError(view);
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Warning);
            if (!m_ShowPaste) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Paste the AI's whole reply (or just its result JSON). For an agent request Omni reads result.json by itself; the button below reads it now."),
                    EditorStyles.wordWrappedMiniLabel);
                m_PasteText = EditorGUILayout.TextArea(m_PasteText ?? string.Empty, GUILayout.MinHeight(64f));
                bool canImport = view.Request != null;
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!canImport || string.IsNullOrWhiteSpace(m_PasteText)))
                    {
                        if (GUILayout.Button(OmniL10n.Tr("Import Pasted Reply"), GUILayout.ExpandWidth(false)))
                        {
                            string path = view.Path;
                            string pasted = m_PasteText;
                            Defer(() => ImportPasted(path, pasted));
                        }
                    }

                    using (new EditorGUI.DisabledScope(!canImport))
                    {
                        if (GUILayout.Button(OmniL10n.Tr("Read result.json"), GUILayout.ExpandWidth(false)))
                        {
                            string path = view.Path;
                            Defer(() => ImportPasted(path, null));
                        }
                    }

                    if (GUILayout.Button(OmniL10n.Tr("Clear"), GUILayout.ExpandWidth(false)))
                    {
                        Defer(() =>
                        {
                            m_PasteText = string.Empty;
                            GUI.FocusControl(null);
                        });
                    }
                }

                if (!canImport)
                    EditorGUILayout.LabelField(OmniL10n.Tr("Copy a prompt first. The reply is checked against that request."), EditorStyles.miniLabel);
            }
        }

        private void DrawConfirmAndRestore(OmniAiShaderView view)
        {
            OmniAiConfirmButton confirm = OmniAiPanelText.ConfirmButton(view);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (confirm == OmniAiConfirmButton.Confirm)
                {
                    if (GUILayout.Button(
                            OmniL10n.TrContent("Mark as Confirmed",
                                "Record that you checked the converted Shader (the machine judgement passed; only you can judge the look). The mark is saved in a project asset (shared through version control); editing the Shader or its output brings it back to \"Converted, not confirmed\"."),
                            GUILayout.ExpandWidth(false)))
                    {
                        string path = view.Path;
                        Defer(() => Report(m_Coordinator.Confirm(path)));
                    }
                }
                else if (confirm == OmniAiConfirmButton.Unconfirm)
                {
                    if (GUILayout.Button(OmniL10n.Tr("Remove Confirmation"), GUILayout.ExpandWidth(false)))
                    {
                        string path = view.Path;
                        Defer(() => Report(m_Coordinator.Unconfirm(path)));
                    }
                }

                using (new EditorGUI.DisabledScope(view.Request == null))
                {
                    if (GUILayout.Button(
                            OmniL10n.TrContent("Restore from Backup…",
                                "Put the files back to the state when the last AI request was made. Files the AI created are moved to the Unity trash."),
                            GUILayout.ExpandWidth(false)))
                    {
                        string path = view.Path;
                        Defer(() => RestoreFromBackup(path));
                    }
                }
            }
        }

        private void DrawExperimental(bool experimental)
        {
            bool next = EditorGUILayout.ToggleLeft(
                OmniL10n.TrContent("Experimental: add a Forward Pass to Deferred-only Shaders (β)",
                    "Lets the AI add a UniversalForward Pass to a URP Shader that has only a GBuffer Pass. Off by default; results are marked with β."),
                experimental);
            if (next != experimental) OmniManagerUserSettings.ExperimentalDeferredConversion = next;
            if (!experimental) return;

            m_ShowExperimentalNote = EditorGUILayout.Foldout(m_ShowExperimentalNote, OmniL10n.Tr("About the Deferred experiment"), true);
            if (m_ShowExperimentalNote)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr("Omni draws with Forward / Forward+ only. With this option on, the prompt lets the AI add a UniversalForward Pass that copies the lighting of the GBuffer Pass to a Shader that has no Forward-capable Pass. The result is experimental: Omni can only judge that the Shader converts and compiles, not that it looks like the Deferred original. Check the look yourself before you confirm it."),
                    MessageType.Info);
            }
        }

        // ── ボタンの動作（描画の外で実行する） ──────────────────────

        private void Defer(Action action)
        {
            if (m_ActionQueued) return;
            m_ActionQueued = true;
            EditorApplication.delayCall += () =>
            {
                m_ActionQueued = false;
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    m_Log(exception.Message);
                }

                m_Host()?.Repaint();
            };
        }

        private void Report(OmniAiOperationResult result)
        {
            if (!string.IsNullOrEmpty(result.Message)) m_Log(result.Message);
        }

        private void CopyPrompt(string path, string mode, string switchFailure)
        {
            OmniAiPreparedRequest prepared =
                m_Coordinator.PrepareRequest(path, mode, OmniManagerUserSettings.ExperimentalDeferredConversion, switchFailure);
            if (!prepared.Success)
            {
                m_Log(prepared.Error);
                EditorUtility.DisplayDialog(OmniL10n.Tr("Copy AI Prompt"), prepared.Error, OmniL10n.Tr("OK"));
                return;
            }

            if (!EditorUtility.DisplayDialog(
                    OmniL10n.Tr("Copy AI Prompt"), OmniAiPanelText.PromptConfirmMessage(prepared),
                    OmniL10n.Tr("Copy"), OmniL10n.Tr("Cancel")))
            {
                return;
            }

            OmniAiOperationResult committed = m_Coordinator.CommitRequest(prepared);
            if (!committed.Ok)
            {
                m_Log(committed.Message);
                EditorUtility.DisplayDialog(OmniL10n.Tr("Copy AI Prompt"), committed.Message, OmniL10n.Tr("OK"));
                return;
            }

            GUIUtility.systemCopyBuffer = prepared.Prompt.Text;
            m_Log(OmniL10n.Tr("Copied the {0} prompt of {1} ({2} characters). {3}",
                mode == OmniAiRequest.ModeChat ? OmniL10n.Tr("chat") : OmniL10n.Tr("agent"),
                path, prepared.Prompt.Text.Length, committed.Message));
        }

        private void ImportPasted(string path, string pasted)
        {
            OmniAiOperationResult result = m_Coordinator.IngestResult(path, pasted);
            if (result.Ok) m_PasteText = string.Empty;
            m_Log(result.Message);
        }

        private void RestoreFromBackup(string path)
        {
            IReadOnlyList<OmniAiRestoreItem> items = m_Coordinator.DescribeRestore(path);
            if (items == null)
            {
                EditorUtility.DisplayDialog(OmniL10n.Tr("Restore from Backup"),
                    OmniL10n.Tr("No backup was found for the last request."), OmniL10n.Tr("OK"));
                return;
            }

            if (OmniAiPanelText.CountRestorable(items) == 0)
            {
                EditorUtility.DisplayDialog(OmniL10n.Tr("Restore from Backup"),
                    OmniL10n.Tr("Every file is already the same as the backup. There is nothing to restore."), OmniL10n.Tr("OK"));
                return;
            }

            if (!EditorUtility.DisplayDialog(OmniL10n.Tr("Restore from Backup"), OmniAiPanelText.RestoreConfirmMessage(items),
                    OmniL10n.Tr("Restore"), OmniL10n.Tr("Cancel")))
            {
                return;
            }

            Report(m_Coordinator.Restore(path));
        }
    }
}
