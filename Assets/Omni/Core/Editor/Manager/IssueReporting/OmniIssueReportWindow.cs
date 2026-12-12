using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>ファイル内容を確認してから、提供先ごとにコピー・提出用出力を選びます。</summary>
    internal sealed class OmniIssueReportWindow : EditorWindow
    {
        // 販売版を公開するとき、Publisher Portal で確認した製品ページの URL に設定します。
        internal const string AssetStoreProductUrl = "";
        private OmniIssueReport report;
        [SerializeField] private string reportId;
        private string status = "", selected = "screenshots/Difference.png";
        private Texture2D image;
        private Vector2 scroll;
        private bool editDescription;
        [SerializeField] private bool setupEntry;
        private readonly HashSet<string> attachments = new(StringComparer.Ordinal);
        private UnityWebRequest submissionRequest;
        private string submissionReceipt;
        private string submissionStatus;
        private string summary = "標準・対数描画の差異", expected = "", actual = "";
        private OmniIssueReport.Category category;
        private OmniIssueReport.Urgency urgency;

        internal static void CaptureAndOpen()
        {
            var window = GetWindow<OmniIssueReportWindow>(OmniL10n.Tr("Report Issue"));
            if (window.submissionRequest != null) return;
            if (window.setupEntry)
            {
                window.setupEntry = false;
                window.SetReport(null);
            }
            window.Run(() =>
            {
                window.SetReport(OmniIssueReport.CaptureComparison());
                return OmniL10n.Tr("Saved locally. Review the report before sharing.");
            });
        }

        internal static void OpenShaderReport(string shader, string failure) =>
            OpenSetupReport(OmniIssueReport.Category.Converter, shader, OmniL10n.Tr("Logarithmic Shader preparation failed"), failure);

        internal static void OpenRendererSettingsReport(string feature, string stage, string diagnosis) =>
            OpenSetupReport(OmniIssueReport.Category.RendererFeature, feature, stage, diagnosis);

        private static void OpenSetupReport(OmniIssueReport.Category category, string feature, string stage, string diagnosis)
        {
            var window = GetWindow<OmniIssueReportWindow>(OmniL10n.Tr("Report Issue"));
            if (window.submissionRequest != null) return;
            window.setupEntry = true;
            window.SetReport(null);
            window.Run(() =>
            {
                window.SetReport(OmniIssueReport.CaptureSetupDiagnostic(category, feature, stage, diagnosis));
                return OmniL10n.Tr("Saved locally. Review the report before sharing.");
            });
        }

        private void SetReport(OmniIssueReport next)
        {
            report = next;
            reportId = next == null ? null : Path.GetFileName(next.DirectoryPath);
            attachments.Clear();
            submissionStatus = null;
            submissionReceipt = null;
            ReleasePreview();
            if (next == null) return;
            scroll = Vector2.zero;
            summary = "標準・対数描画の差異";
            expected = actual = "";
            category = OmniIssueReport.Category.Undetermined;
            urgency = OmniIssueReport.Urgency.Unassessed;
            Preview("issue.md");
        }

        internal static bool TryGetAssetStoreProductUrl(string value, out string url)
        {
            url = null;
            if (!Uri.TryCreate(value, UriKind.Absolute, out Uri parsed) ||
                parsed.Scheme != Uri.UriSchemeHttps || !parsed.IsDefaultPort ||
                parsed.Host != "assetstore.unity.com" || parsed.UserInfo.Length != 0 ||
                !parsed.AbsolutePath.StartsWith("/packages/", StringComparison.Ordinal) ||
                parsed.AbsolutePath.Length == "/packages/".Length)
                return false;
            url = parsed.GetLeftPart(UriPartial.Path);
            return true;
        }

        private void OnEnable()
        {
            UpdateTitle();
            OmniL10n.Changed += UpdateTitle;
            if (string.IsNullOrEmpty(reportId)) return;
            Run(() => { report = OmniIssueReport.Resume(reportId);
                if (report == null) return OmniL10n.Tr("The previous report is in Library/OmniIssueReports/{0}.", reportId);
                setupEntry = report.IsSetupDiagnostic;
                Preview("issue.md");
                return OmniL10n.Tr("Restored the local report."); });
        }

        private void UpdateTitle()
        {
            titleContent = new GUIContent(OmniL10n.Tr("Report Issue"), titleContent.image, titleContent.tooltip);
            Repaint();
        }

        private void Run(Func<string> action)
        {
            try { status = action(); }
            catch (Exception e) { status = e.Message; }
            Repaint();
        }

        private void Preview(string name)
        {
            selected = name;
            ReleasePreview();
            if (name.EndsWith(".png", StringComparison.Ordinal))
            {
                image = new Texture2D(2, 2);
                image.hideFlags = HideFlags.HideAndDontSave;
                image.LoadImage(report.GetFile(name));
            }
        }

        private void ReleasePreview()
        {
            if (image != null) DestroyImmediate(image);
            image = null;
        }

        private void OnDisable()
        {
            OmniL10n.Changed -= UpdateTitle;
            ReleasePreview();
            if (submissionRequest == null) return;
            EditorApplication.update -= CheckSubmission;
            submissionRequest.Abort();
            submissionRequest.Dispose();
            submissionRequest = null;
        }

        private static Renderer[] SelectedRenderers() => Selection.gameObjects
            .Where(go => go.scene.IsValid() && go.scene.isLoaded)
            .SelectMany(go => go.GetComponentsInChildren<Renderer>(true)).Distinct().ToArray();

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);
            EditorGUILayout.HelpBox(OmniL10n.Tr(setupEntry
                ? "This report contains the affected feature, the failed step and diagnostic details."
                : "This report compares Unity standard and Omni logarithmic rendering from the same viewpoint. The three-camera comparison also provides a CPU reference."), MessageType.Info);
            if (!setupEntry)
            {
                using (new EditorGUI.DisabledScope(submissionRequest != null))
                {
                    if (GUILayout.Button(OmniL10n.Tr(report == null ? "Capture comparison images" : "Recapture comparison images")))
                        CaptureAndOpen();
                }
            }
            if (report == null)
            {
                DrawDestination();
                EditorGUILayout.EndScrollView();
                return;
            }
            using (new EditorGUI.DisabledScope(submissionRequest != null))
            {
                DrawReportPreview();
                DrawDeveloperContact();
                if (!report.IsSetupDiagnostic) DrawComparisonActions();
                if (GUILayout.Button(OmniL10n.Tr("Show local investigation folder")))
                    EditorUtility.RevealInFinder(report.DirectoryPath);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawReportPreview()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Local preview (Level {0})", report.Level));
            foreach (string name in report.Contents)
                if (GUILayout.Toggle(selected == name, name, EditorStyles.miniButton) && selected != name) Preview(name);
            if (image != null)
                GUI.DrawTexture(GUILayoutUtility.GetRect(64, 320, GUILayout.ExpandWidth(true)), image, ScaleMode.ScaleToFit);
            else
            {
                string contents = Encoding.UTF8.GetString(report.GetFile(selected));
                float height = EditorStyles.textArea.CalcHeight(new GUIContent(contents), Mathf.Max(100, position.width - 36));
                EditorGUILayout.SelectableLabel(contents, EditorStyles.textArea, GUILayout.Height(Mathf.Max(150, height)));
            }
        }

        private void DrawComparisonActions()
        {
            editDescription = EditorGUILayout.Foldout(editDescription, OmniL10n.Tr("Symptoms, possible cause and urgency"));
            if (editDescription)
            {
                summary = EditorGUILayout.TextField(OmniL10n.Tr("Issue summary"), summary);
                expected = EditorGUILayout.TextField(OmniL10n.Tr("Expected result"), expected);
                actual = EditorGUILayout.TextField(OmniL10n.Tr("Actual result"), actual);
                category = (OmniIssueReport.Category)EditorGUILayout.EnumPopup(OmniL10n.Tr("Suspected category"), category);
                urgency = (OmniIssueReport.Urgency)EditorGUILayout.EnumPopup(OmniL10n.Tr("Urgency"), urgency);
                if (GUILayout.Button(OmniL10n.Tr("Apply to report")))
                    Run(() => { report.SetDescription(category, urgency, summary, expected, actual);
                        Preview("issue.md"); return OmniL10n.Tr("Updated the report."); });
            }
            if (GUILayout.Button(OmniL10n.Tr("Diagnose selected Renderers (Level 2)")))
                Run(() => { report.GetAffectedRenderers(SelectedRenderers()); Preview("shader-info/dependencies.json"); return OmniL10n.Tr("Recorded the selection."); });
            if (GUILayout.Button(OmniL10n.Tr("Add detailed Material settings (Level 4)")) && EditorUtility.DisplayDialog(
                OmniL10n.Tr("Add details"), OmniL10n.Tr("Include culling, depth write, transparency and surface values for the selected Materials?"),
                OmniL10n.Tr("Include"), OmniL10n.Tr("Cancel")))
                Run(() => { report.InspectSelection(SelectedRenderers(), true); Preview("shader-info/dependencies.json"); return OmniL10n.Tr("Added detailed settings."); });
            if (GUILayout.Button(OmniL10n.Tr("Create an isolated reproduction candidate from the selection")))
                Run(() => { report.CreateReproductionScene(SelectedRenderers()); Preview("changes.md");
                    return OmniL10n.Tr("Created a reproduction candidate. See local/workspace.txt for the isolated location."); });
            if (report.Workspace != null && GUILayout.Button(OmniL10n.Tr("Import validation results from the isolated project")))
                Run(() => { report.ImportValidation(); Preview("diagnosis.md"); return OmniL10n.Tr("Recorded the validation results."); });
            if (GUILayout.Button(OmniL10n.Tr("Copy investigation prompt")) && EditorUtility.DisplayDialog(OmniL10n.Tr("For an AI service"),
                OmniL10n.Tr("Copy the local investigation instructions and relative paths for sharing with an AI service?"),
                OmniL10n.Tr("Copy"), OmniL10n.Tr("Cancel")))
                EditorGUIUtility.systemCopyBuffer = report.Prompt;
        }

        private void DrawDeveloperContact()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(OmniL10n.Tr("Contact the developer"), EditorStyles.boldLabel);
                DrawDestination();
                DrawEmailSubmission();
                if (GUILayout.Button(OmniL10n.Tr("Copy report text")) && EditorUtility.DisplayDialog(
                        OmniL10n.Tr("Contact the developer"),
                        OmniL10n.Tr("Copy the reviewed report text to the clipboard?"),
                        OmniL10n.Tr("Copy"), OmniL10n.Tr("Cancel")))
                    EditorGUIUtility.systemCopyBuffer = report?.IssueBody ??
                        summary + "\n" + expected + "\n" + actual + "\nUnity " + Application.unityVersion;
                if (report != null && GUILayout.Button(OmniL10n.Tr("Export and show report files")) && EditorUtility.DisplayDialog(
                        OmniL10n.Tr("Contact the developer"),
                        OmniL10n.Tr("Export the reviewed files to a local folder?"),
                        OmniL10n.Tr("Export"), OmniL10n.Tr("Cancel")))
                    Run(() => { string path = report.ExportDiagnosticPackage(); EditorUtility.RevealInFinder(path); return path; });
                if (TryGetAssetStoreProductUrl(AssetStoreProductUrl, out string productUrl))
                {
                    if (GUILayout.Button(OmniL10n.Tr("Contact the developer on Asset Store")))
                        Application.OpenURL(productUrl);
                    EditorGUILayout.LabelField(OmniL10n.Tr("Use the publisher contact on the product page to send the reviewed text and files."),
                        EditorStyles.wordWrappedMiniLabel);
                }
                else
                {
                    EditorGUILayout.LabelField(OmniL10n.Tr("The Asset Store contact becomes available when the product page is configured."),
                        EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        private static void DrawDestination()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Reports are saved in Library/OmniIssueReports. Sending forwards your selected contents through Cloudflare to Omni support."),
                EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField(OmniL10n.Tr("Support email: {0}", OmniIssueSubmission.SupportAddress),
                EditorStyles.wordWrappedLabel);
        }

        private void DrawEmailSubmission()
        {
            if (selected != "issue.md" && GUILayout.Button(OmniL10n.Tr("Preview report text"))) Preview("issue.md");
            EditorGUILayout.LabelField(OmniL10n.Tr("Select attachments for the email"), EditorStyles.wordWrappedLabel);
            long bytes = 0;
            bool oversizedEnvironment = false;
            foreach (string file in OmniIssueSubmission.AvailableFiles(report))
            {
                int size = report.GetFile(file).Length;
                string label = Path.GetFileName(file) + " (" + EditorUtility.FormatBytes(size) + ")";
                if (EditorGUILayout.ToggleLeft(label, attachments.Contains(file)))
                {
                    attachments.Add(file);
                    bytes += size;
                    oversizedEnvironment |= file == "environment.json" && size > OmniIssueSubmission.EnvironmentLimit;
                }
                else attachments.Remove(file);
            }
            EditorGUILayout.LabelField(OmniL10n.Tr("Attachments: {0} / 8 MiB", EditorUtility.FormatBytes(bytes)));
            bool overLimit = bytes > OmniIssueSubmission.AttachmentLimit || oversizedEnvironment ||
                Encoding.UTF8.GetByteCount(report.IssueBody) > OmniIssueSubmission.BodyLimit;
            if (overLimit)
                EditorGUILayout.HelpBox(OmniL10n.Tr("The email is too large. Deselect attachments or export the report locally."), MessageType.Warning);
            if (submissionStatus != null)
            {
                EditorGUILayout.HelpBox(OmniL10n.Tr(submissionStatus), MessageType.Info);
                if (submissionReceipt != null)
                    EditorGUILayout.SelectableLabel(submissionReceipt, EditorStyles.textField,
                        GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
            using (new EditorGUI.DisabledScope(overLimit))
            {
                if (GUILayout.Button(OmniL10n.Tr("Send report"))) BeginSubmission();
            }
        }

        private void BeginSubmission()
        {
            string files = attachments.Count == 0 ? OmniL10n.Tr("No attachments") :
                string.Join(", ", OmniIssueSubmission.AvailableFiles(report).Where(attachments.Contains).Select(Path.GetFileName));
            if (!EditorUtility.DisplayDialog(OmniL10n.Tr("Send report"),
                    OmniL10n.Tr("Send the reviewed report to Omni support through Cloudflare?\n\nAttachments: {0}", files),
                    OmniL10n.Tr("Send"), OmniL10n.Tr("Cancel"))) return;
            try
            {
                var submission = new OmniIssueSubmission(report, attachments);
                submissionReceipt = submission.Receipt;
                submissionRequest = submission.CreateRequest();
                submissionRequest.SendWebRequest();
                submissionStatus = "Sending the report…";
                EditorApplication.update += CheckSubmission;
            }
            catch (InvalidOperationException)
            {
                submissionRequest?.Dispose();
                submissionRequest = null;
                submissionStatus = "The report could not be sent. Your local report is available.";
            }
        }

        private void CheckSubmission()
        {
            if (!submissionRequest.isDone) return;
            EditorApplication.update -= CheckSubmission;
            using UnityWebRequest completed = submissionRequest;
            submissionRequest = null;
            submissionStatus = completed.responseCode switch
            {
                202 when OmniIssueSubmission.IsAccepted(completed.responseCode, completed.downloadHandler.text, submissionReceipt)
                    => "Accepted for email delivery. Receipt number:",
                429 => "The report intake is busy. Try again later with the same contents.",
                400 or 413 => "The report was rejected. Review the attachments or export the report locally.",
                _ => "Email acceptance could not be confirmed. Try again with the same contents or contact Omni support with the receipt number.",
            };
            Repaint();
        }
    }
}
