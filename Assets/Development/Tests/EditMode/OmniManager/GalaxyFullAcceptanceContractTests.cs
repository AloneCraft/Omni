using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Galaxy全面受入が「実入力・実Player・実測」を迂回しないことを固定する契約テストです。
    /// 実GPUの成否は専有セッションで実行する受入ランナーが判定し、このテストは経路の人工化を拒否します。
    /// </summary>
    [TestFixture]
    public sealed class GalaxyFullAcceptanceContractTests
    {
        private static string ProjectRoot
        {
            get
            {
                return Directory.GetParent(Application.dataPath).FullName;
            }
        }

        private static string ReadProjectFile(string relativePath)
        {
            string path = Path.Combine(ProjectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(path), Is.True, "契約対象ファイルがありません: " + path);
            return File.ReadAllText(path);
        }

        [Test]
        public void PlayerRunner_UsesRuntimeInputAdapter_AndDoesNotSeekOrDrawFakeUi()
        {
            string source = ReadProjectFile(
                "Assets/Development/Tests/LegacyScenarios/Galaxy/Scripts/GalaxyPlayerInputAcceptanceRunner.cs");

            StringAssert.DoesNotContain("SeekAndEvaluateForCapture", source);
            StringAssert.DoesNotContain("OnGUI", source);
            StringAssert.DoesNotContain("GUI.Box", source);
            StringAssert.DoesNotContain("ApplyTimelineTime", source);
            StringAssert.Contains("OmniGalaxyRuntimeInputAdapter", source);
            StringAssert.Contains("Mouse.current", source);
            StringAssert.Contains("Keyboard.current", source);
            StringAssert.Contains("inputEvidence", source);
            StringAssert.Contains("selectionId", source);
            StringAssert.Contains("cameraDistance", source);
        }

        [Test]
        public void ExternalInputRunner_CoversHitMissWheelBothDirectionsAndRmbNavigation()
        {
            string source = ReadProjectFile("Tools/Invoke-OmniGalaxyPlayerInput.ps1");

            StringAssert.Contains("miss", source);
            StringAssert.Contains("right-drag", source);
            StringAssert.Contains("-120", source);
            StringAssert.Contains("120", source);
            StringAssert.Contains("selectionId", source);
            StringAssert.Contains("cameraDistance", source);
        }

        [Test]
        public void FullRunner_SavesAndRestoresArbitraryEditorState_AndUsesExclusiveSessionClass()
        {
            string source = ReadProjectFile("Tools/Invoke-OmniGalaxyFull.ps1");

            StringAssert.Contains("initial-editor-state.json", source);
            StringAssert.Contains("restore-acceptance-state:", source);
            StringAssert.Contains("GetForegroundWindow", source);
            StringAssert.Contains("SetCursorPos", source);
            StringAssert.Contains("graphicsApis", source);
            StringAssert.Contains("requires-exclusive-session", source);
            StringAssert.Contains("multiple-unity-editors", source);
            StringAssert.Contains("scene-dirty", source);
            StringAssert.Contains("no-auto-retry", source);
        }

        [Test]
        public void FullRunner_OrdersFullRegressionAfterAcceptanceGates_AndComparesBaselineCandidate()
        {
            string source = ReadProjectFile("Tools/Invoke-OmniGalaxyFull.ps1");

            int limitedRegression = source.IndexOf(
                "run-galaxy-interaction-regression-tests", StringComparison.Ordinal);
            int playerPerformance = source.IndexOf(
                "Invoke-PlayerPerformanceAcceptance", StringComparison.Ordinal);
            int fullRegression = source.LastIndexOf(
                "run-editmode-tests", StringComparison.Ordinal);
            Assert.That(limitedRegression, Is.GreaterThanOrEqualTo(0));
            Assert.That(playerPerformance, Is.GreaterThan(limitedRegression));
            Assert.That(fullRegression, Is.GreaterThan(playerPerformance));

            StringAssert.Contains("202eacc", source);
            StringAssert.Contains("baseline-worktree", source);
            StringAssert.Contains("candidate", source);
            StringAssert.Contains("OmniGalaxyPerformanceComparison", source);
            StringAssert.Contains("SampleFrames 1000", source);
            StringAssert.Contains("exact-1000", source);
        }

        [Test]
        public void AcceptanceSnapshot_PreservesGraphicsApiSet()
        {
            var snapshot = new GalaxyAcceptanceEditorSnapshot
            {
                graphicsApis = new[] { "Direct3D12", "Direct3D11" },
                useDefaultGraphicsApis = false,
            };

            GalaxyAcceptanceEditorSnapshot restored =
                GalaxyAcceptanceStateContract.Deserialize(
                    GalaxyAcceptanceStateContract.Serialize(snapshot));

            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.graphicsApis, Is.EqualTo(snapshot.graphicsApis));
            Assert.That(restored.useDefaultGraphicsApis, Is.False);
        }
    }
}
