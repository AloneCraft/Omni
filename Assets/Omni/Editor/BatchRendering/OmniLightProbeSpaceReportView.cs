using System;
using Omni.Lighting;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// Light Probe空間診断の結果を表示する共通部品です。自動通知のウィンドウと
    /// <see cref="OmniLightProbeSpace"/> のInspectorが同じ表示と修復導線を使います。
    /// 表示だけではSceneを変更せず、修復は確認ダイアログの後だけ実行します。
    /// </summary>
    internal static class OmniLightProbeSpaceReportView
    {
        /// <summary>
        /// 診断結果を <paramref name="container"/> へ描き直します。
        /// </summary>
        /// <param name="container">既存の子要素を消してから描く親要素です。</param>
        /// <param name="report">表示する診断結果です。nullなら未診断として表示します。</param>
        /// <param name="afterRepair">修復を試みた後に呼ぶ再診断です。成功時の通知文を渡します。</param>
        internal static void Build(
            VisualElement container,
            OmniLightProbeSpaceValidationReport report,
            Action<string> afterRepair)
        {
            container.Clear();
            if (report == null)
            {
                AddWrappedLabel(container, "診断結果がありません。", true);
                return;
            }

            string sceneIdentity = string.IsNullOrEmpty(report.Scene.path)
                ? report.Scene.name
                : report.Scene.path;
            AddWrappedLabel(container, $"Scene: {sceneIdentity}", true);
            AddWrappedLabel(container, $"状態: {FormatStatus(report.Status)}", true);
            AddWrappedLabel(container, $"対象Renderer数: {report.AffectedRendererCount}");
            AddWrappedLabel(container, "理由: " + report.Reason);

            if (report.CandidateRoot != null)
            {
                AddWrappedLabel(
                    container,
                    "追加先表示Root: " + GetHierarchyPath(report.CandidateRoot));
                Transform candidate = report.CandidateRoot;
                var selectRoot = new Button(() => Selection.activeTransform = candidate)
                {
                    text = "候補Rootを選択"
                };
                selectRoot.style.alignSelf = Align.FlexStart;
                selectRoot.style.marginBottom = 8.0f;
                container.Add(selectRoot);
            }

            if (report.HasProbeBounds)
            {
                AddWrappedLabel(container, "Probe範囲: " + FormatBounds(report.ProbeBounds));
            }
            if (report.HasCurrentSampleBounds)
            {
                AddWrappedLabel(
                    container,
                    "現在のsample範囲: " + FormatBounds(report.CurrentSampleBounds));
            }
            if (report.HasRepairedSampleBounds)
            {
                AddWrappedLabel(
                    container,
                    "修復後のsample予測範囲: " + FormatBounds(report.RepairedSampleBounds));
            }

            if (report.Status == OmniLightProbeSpaceStatus.MissingAmbiguous)
            {
                AddWrappedLabel(
                    container,
                    "候補が一意でないため自動追加は無効です。焼成Rootと表示Rootを" +
                    "確認してからOmniLightProbeSpaceを明示的に構成してください。",
                    true);
            }
            else if (report.Status == OmniLightProbeSpaceStatus.ContractViolation)
            {
                AddWrappedLabel(
                    container,
                    "明示契約が壊れています。この状態のSceneをPlayer Buildへ含めると" +
                    "Buildを停止します。",
                    true);
            }

            if (report.IsFixable)
            {
                AddWrappedLabel(
                    container,
                    "自動修復はexpectedBakedSpaceRootをUnityワールド原点(null)として、" +
                    "OmniLightProbeSpaceとRequirementを同じRootへ追加します。" +
                    "Sceneはdirtyになりますが自動保存しません。",
                    true);
                var repair = new Button(() => ConfirmAndRepair(report, afterRepair))
                {
                    text = "確認してLight Probe空間を追加…"
                };
                repair.style.alignSelf = Align.FlexStart;
                repair.SetEnabled(
                    !EditorApplication.isPlayingOrWillChangePlaymode &&
                    !EditorApplication.isCompiling &&
                    !Application.isBatchMode);
                container.Add(repair);
            }
        }

        /// <summary>診断状態の表示名です。</summary>
        internal static string FormatStatus(OmniLightProbeSpaceStatus status)
        {
            return status switch
            {
                OmniLightProbeSpaceStatus.NotApplicable => "対象外",
                OmniLightProbeSpaceStatus.Valid => "正常",
                OmniLightProbeSpaceStatus.MissingFixable => "不足（安全に修復可能）",
                OmniLightProbeSpaceStatus.MissingAmbiguous => "不足候補（要手動確認）",
                OmniLightProbeSpaceStatus.ContractViolation => "明示契約違反",
                _ => status.ToString(),
            };
        }

        private static void ConfirmAndRepair(
            OmniLightProbeSpaceValidationReport report,
            Action<string> afterRepair)
        {
            if (report == null || !report.IsFixable || report.CandidateRoot == null)
            {
                return;
            }

            string message =
                $"Scene: {report.Scene.name}\n" +
                $"追加先: {GetHierarchyPath(report.CandidateRoot)}\n" +
                $"Renderer数: {report.AffectedRendererCount}\n" +
                "Baked Space Root: Unityワールド原点 (null)\n\n" +
                "Undo可能な1操作として追加します。Sceneは自動保存しません。";
            if (!EditorUtility.DisplayDialog(
                    "Omni Light Probe Spaceを追加",
                    message,
                    "追加",
                    "キャンセル"))
            {
                // 永続的な無視状態を保存しないため、表示RootのInspectorから同じ診断を再実行できます。
                return;
            }

            if (!OmniLightProbeSpaceRepair.TryRepair(report, out string reason))
            {
                EditorUtility.DisplayDialog("修復を適用できませんでした", reason, "OK");
                afterRepair?.Invoke(string.Empty);
                return;
            }

            afterRepair?.Invoke("Light Probe空間を追加しました。Sceneは未保存です。");
        }

        private static void AddWrappedLabel(
            VisualElement container,
            string text,
            bool emphasized = false)
        {
            var label = new Label(text);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginBottom = 6.0f;
            if (emphasized)
            {
                label.style.unityFontStyleAndWeight = FontStyle.Bold;
            }
            container.Add(label);
        }

        private static string FormatBounds(Bounds bounds) =>
            $"center={bounds.center}, size={bounds.size}";

        internal static string GetHierarchyPath(Transform transform)
        {
            string path = transform != null ? transform.name : "<null>";
            for (Transform current = transform != null ? transform.parent : null;
                 current != null;
                 current = current.parent)
            {
                path = current.name + "/" + path;
            }
            return path;
        }
    }
}
