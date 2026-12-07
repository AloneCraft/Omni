using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using Omni.Editor.Manager.Issues;
using Omni.Verification;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>キャプチャの画素、提出境界、対照を含む再現判定を実入口から確認します。</summary>
    public sealed class OmniIssueReportTests
    {
        [TestCase("", false)]
        [TestCase("https://assetstore.unity.com/packages/tools/utilities/omni-12345", true)]
        [TestCase("https://assetstore.unity.com/publishers/12345", false)]
        [TestCase("https://assetstore.unity.com.example.com/packages/tools/12345", false)]
        [TestCase("http://assetstore.unity.com/packages/tools/12345", false)]
        public void AssetStoreContact_OpensOnlyAProductPage(string value, bool valid)
        {
            Assert.That(OmniIssueReportWindow.TryGetAssetStoreProductUrl(value, out string url), Is.EqualTo(valid));
            Assert.That(url, Is.EqualTo(valid ? value : null));
        }

        [Test]
        public void SetupDiagnostic_PreviewsAndExportsFailureWithoutCapture()
        {
            const string feature = "SSAO";
            const string stage = "Generate and connect";
            const string failure = "Renderer Feature binding rejected.\nC:\\Users\\sample\\diagnostic\nAPI_KEY=example";
            var report = OmniIssueReport.CaptureSetupDiagnostic(OmniIssueReport.Category.RendererFeature,
                feature, stage, failure);
            Assert.That(report.IsSetupDiagnostic, Is.True);
            Assert.That(report.IssueBody, Does.Contain(feature).And.Contain(stage)
                .And.Contain("Renderer Feature binding rejected.")
                .And.Contain(Application.unityVersion).And.Contain("URP ").And.Contain("Omni "));
            Assert.That(report.IssueBody, Does.Not.Contain("sample").And.Not.Contain("example"));
            Assert.That(report.Contents, Has.None.StartsWith("screenshots/"));
            var resumed = OmniIssueReport.Resume(Path.GetFileName(report.DirectoryPath));
            Assert.That(resumed.IsSetupDiagnostic, Is.True);
            Assert.That(File.ReadAllText(Path.Combine(resumed.ExportDiagnosticPackage(), "issue.md")),
                Is.EqualTo(report.IssueBody));
        }

        [Test]
        public void EmailSubmission_DerivesStableReceiptsFromReviewedContents()
        {
            var report = OmniIssueReport.CaptureSetupDiagnostic(OmniIssueReport.Category.Converter,
                "Test Shader", "Prepare", "日本語の診断");
            Assert.That(OmniIssueSubmission.AvailableFiles(report), Is.EqualTo(new[] { "environment.json" }));
            var text = new OmniIssueSubmission(report, Array.Empty<string>());
            Assert.That(text.Receipt, Does.Match("^[a-f0-9]{64}$"));
            var resumed = OmniIssueReport.Resume(Path.GetFileName(report.DirectoryPath));
            Assert.That(new OmniIssueSubmission(resumed, Array.Empty<string>()).Receipt, Is.EqualTo(text.Receipt));
            var withEnvironment = new OmniIssueSubmission(resumed, new[] { "environment.json" });
            Assert.That(withEnvironment.Receipt, Is.Not.EqualTo(text.Receipt));
            using var request = withEnvironment.CreateRequest();
            Assert.That(request.url, Is.EqualTo(OmniIssueSubmission.Endpoint));
            Assert.That(request.redirectLimit, Is.Zero);
            string payload = System.Text.Encoding.UTF8.GetString(request.uploadHandler.data);
            Assert.That(payload, Does.Contain("日本語の診断").And.Contain("environment.json")
                .And.Contain(withEnvironment.Receipt).And.Not.Contain("local/"));
        }

        [Test]
        public void EmailSubmission_RequiresAnAcceptedResponseWithTheSameReceipt()
        {
            const string response = "{\"status\":\"accepted\",\"receipt\":\"matching\"}";
            Assert.That(OmniIssueSubmission.IsAccepted(202, response, "matching"), Is.True);
            Assert.That(OmniIssueSubmission.IsAccepted(200, response, "matching"), Is.False);
            Assert.That(OmniIssueSubmission.IsAccepted(202, response, "different"), Is.False);
            Assert.That(OmniIssueSubmission.IsAccepted(202, "<html>", "matching"), Is.False);
        }

        [Test]
        public void WindowTitle_FollowsTheLocaleWhileOpen()
        {
            using var original = new OmniL10nLocaleScope("en");
            var window = ScriptableObject.CreateInstance<OmniIssueReportWindow>();
            try
            {
                Assert.That(window.titleContent.text, Is.EqualTo("Report Issue"));
                using var japanese = new OmniL10nLocaleScope("ja");
                Assert.That(window.titleContent.text, Is.EqualTo("不具合を報告する"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void DifferenceAndReproductionRequireControls()
        {
            var result = OmniIssuePixels.Difference(new[] { new Color32(255, 7, 0, 0) },
                new[] { new Color32(0, 8, 64, 0) });
            Assert.That(result[0], Is.EqualTo(new Color32(255, 4, 255, 255)));
            var data = new OmniIssueValidation.Observation { threshold = 4, first = 6, repeat = 5, targetContribution = 30 };
            Assert.That(OmniIssueValidation.Verdict(data), Is.EqualTo("Reproduced"));
            data.first = float.PositiveInfinity;
            Assert.That(OmniIssueValidation.Verdict(data), Is.EqualTo("Inconclusive"));
            data.first = 6;
            data.repeat = 1;
            Assert.That(OmniIssueValidation.Verdict(data), Is.EqualTo("Inconclusive"));
            data.first = 1;
            Assert.That(OmniIssueValidation.Verdict(data), Is.EqualTo("NotReproduced"));
            data.expectFixed = true;
            Assert.That(OmniIssueValidation.Verdict(data), Is.EqualTo("Fixed"));
            data.targetContribution = 0;
            Assert.That(OmniIssueValidation.Verdict(data), Is.EqualTo("Inconclusive"));
        }

        [TestCase("C:\\Users\\sample\\scene")]
        [TestCase("API_KEY=example")]
        [TestCase("Assets/Client/Secret")]
        public void RejectsPrivateDescription(string description)
        {
            Assert.Throws<ArgumentException>(() => OmniIssueReport.ReportText(description));
        }

        [UnityTest]
        public IEnumerator CaptureAndExportDisplayedComparison()
        {
            const string path = "Assets/Developer/Verification/Core/Examples/Axes_Motion.unity";
            var previous = SceneManager.GetActiveScene();
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                DistanceComparisonPresentation rig = null;
                for (int i = 0; i < 120; i++)
                {
                    rig = OmniComparisonSceneLoader.GetPresentation(scene);
                    if (rig != null && rig.ReferenceView?.LastImage?.HitPixels > 0 &&
                        rig.StandardCamera.targetTexture != null && rig.StandardCamera.targetTexture.IsCreated()) break;
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                }
                Assert.That(rig, Is.Not.Null);
                Assert.That(rig.ReferenceView.LastImage.HitPixels, Is.GreaterThan(0));
                bool dirty = scene.isDirty;
                var report = OmniIssueReport.CaptureComparison();
                Assert.That(report.Contents, Does.Contain("screenshots/CPU.png"));
                Assert.That(report.GetFile("screenshots/Standard.png").Length, Is.GreaterThan(500));
                var originalTarget = rig.LogarithmicCamera.targetTexture;
                var generic = OmniIssueReport.CaptureComparison(rig.LogarithmicCamera);
                Assert.That(generic.Contents, Does.Not.Contain("screenshots/CPU.png"));
                Assert.That(rig.LogarithmicCamera.targetTexture, Is.SameAs(originalTarget));
                File.WriteAllText(Path.Combine(report.PreviewPath, "secret.shader"), "not for export");
                var target = scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MeshRenderer>()).First();
                report.GetAffectedRenderers(new Renderer[] { target });
                Assert.That(File.ReadAllText(Path.Combine(report.PreviewPath, "shader-info/dependencies.json")), Does.Not.Contain("Assets/"));
                report.InspectSelection(new Renderer[] { target }, true);
                Assert.That(report.Level, Is.EqualTo(4));
                report.GetAffectedRenderers(new Renderer[] { target });
                Assert.That(report.Level, Is.EqualTo(2));
                var candidates = scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<MeshRenderer>()).Take(2).ToArray();
                Assert.That(candidates.Length, Is.EqualTo(2));
                report.CreateReproductionScene(candidates);
                report.SetDescription(OmniIssueReport.Category.CameraDepthMotion, OmniIssueReport.Urgency.Normal,
                    "描画比較", "対象が見える", "一部が欠落");
                var restored = OmniIssueReport.Resume(Path.GetFileName(report.DirectoryPath));
                Assert.That(restored.IssueBody, Does.Contain("一部が欠落"));
                Assert.That(restored.IssueBody, Does.Contain("![差分](screenshots/Difference.png)"));
                Assert.That(restored.Workspace, Is.EqualTo(report.Workspace));
                string exported = report.ExportDiagnosticPackage();
                Assert.That(File.Exists(Path.Combine(exported, "secret.shader")), Is.False);
                Assert.That(File.Exists(Path.Combine(exported, "local/object-index.txt")), Is.False);
                Assert.That(File.Exists(Path.Combine(exported, "reproduction/MinimalReproduction.unity.meta")), Is.True);
                Assert.That(File.ReadAllText(Path.Combine(exported, "reproduction/Packages/manifest.json")),
                    Is.EqualTo(File.ReadAllText(Path.Combine(report.Workspace, "Packages/manifest.json"))));
                Assert.That(File.ReadAllBytes(Path.Combine(exported, "screenshots/CPU.png")), Is.EqualTo(report.GetFile("screenshots/CPU.png")));
                Assert.That(scene.isDirty, Is.EqualTo(dirty));
                TestContext.WriteLine(exported);
                // 元画像が一致する対照シーンでは、独立試験の数値だけで Level 3 になりません。
                var seed = report.GetFile("reproduction/MinimalReproduction.unity");
                var receipt = new OmniIssueValidation.Observation {
                    originalSha256 = OmniIssueValidation.Digest(seed), sceneSha256 = OmniIssueValidation.Digest(seed),
                    width = report.Width, height = report.Height, roi = new RectInt(report.Width / 2, report.Height / 2, 1, 1),
                    status = "Reproduced", first = 255, repeat = 255, threshold = 255, targetContribution = 100 };
                string validation = Path.Combine(report.Workspace, "issue-validation.json");
                File.WriteAllText(validation, JsonUtility.ToJson(receipt));
                restored.ImportValidation();
                Assert.That(restored.Level, Is.EqualTo(2));
                Assert.That(restored.IssueBody, Does.Contain("OriginalMismatch"));
                receipt.first = receipt.repeat = 0;
                receipt.status = "NotReproduced";
                File.WriteAllText(validation, JsonUtility.ToJson(receipt));
                restored.ImportValidation();
                Assert.That(restored.Level, Is.EqualTo(2));
                Assert.That(restored.IssueBody, Does.Contain("NotReproduced"));
                File.AppendAllText(Path.Combine(report.PrivatePath, "receipt.json"), " ");
                Assert.Throws<InvalidDataException>(() => OmniIssueReport.Resume(Path.GetFileName(report.DirectoryPath)));
                File.Delete(validation);
                report.RecordCandidate(seed, report.GetFile("reproduction/MinimalReproduction.unity.meta"));
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
