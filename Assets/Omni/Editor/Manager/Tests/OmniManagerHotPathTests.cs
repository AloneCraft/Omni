using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Manager と Scene View の GUI ホットパスへ、Scene 全走査や同期診断ログを
    /// 再導入しないための静的回帰テストです。
    /// </summary>
    public sealed class OmniManagerHotPathTests
    {
        [Test]
        public void ManagerGui_DoesNotRescanTheActiveScene()
        {
            string manager = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "OmniManagerWindow.cs");
            string switchBar = Slice(
                manager,
                "private void DrawRadialSwitchBar()",
                "private void DrawPlayModeNotice()");
            StringAssert.DoesNotContain("RadialRenderingSwitch.Scan()", switchBar);

            string materials = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "MaterialsTab.cs");
            string onGui = Slice(
                materials,
                "public void OnGUI()",
                "private void DrawToolbar()");
            StringAssert.DoesNotContain("Refresh();", onGui);

            string displayMode = Slice(
                materials,
                "private void DrawDisplayModeBar()",
                "private void RevertToOriginal()");
            StringAssert.DoesNotContain("RadialSceneMaterialState.Scan()", displayMode);
        }

        [Test]
        public void ViewportDiagnostics_AreOptInAndDoNotCaptureStackTraces()
        {
            string controller = OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.ViewportControllerSource,
                "class SceneViewViewportController");
            string diagnostic = Slice(
                controller,
                "private static void LogViewportReconstructionJump(",
                "internal static bool TryResolveCameraMoveBoundMetres(");
            StringAssert.DoesNotContain("Debug.Log(message)", diagnostic);
            StringAssert.Contains("LogOption.NoStacktrace", diagnostic);
            StringAssert.Contains("ViewportReconstructionDiagnosticIntervalSeconds", controller);
        }

        private static string ReadProjectFile(params string[] segments)
        {
            string root = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(root, Is.Not.Null.And.Not.Empty);

            string path = root;
            for (int i = 0; i < segments.Length; i++)
            {
                path = Path.Combine(path, segments[i]);
            }

            return File.ReadAllText(path);
        }

        private static string Slice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), startMarker);
            int end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), endMarker);
            return source.Substring(start, end - start);
        }
    }
}
