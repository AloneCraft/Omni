using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager.AiConversion;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI 変換依頼の欄（<see cref="OmniAiConversionPanel"/>）の文言と判断の純粋な関数のテストです（GUI は描きません）。
    /// </summary>
    public sealed class OmniAiConversionPanelTests
    {
        private const string Path = AiTestProject.ShaderPath;

        private static OmniAiShaderView ViewWith(OmniAiConversionStatus status, OmniJudgeReport report = null,
            OmniAiConversionResult result = null)
        {
            return new OmniAiShaderView
            {
                Path = Path,
                Status = status,
                Report = report,
                Result = result,
                Request = result != null ? new OmniAiRequest { attempt = result.attempt } : null,
            };
        }

        // ── 見出し・失敗 ─────────────────────────────────────

        [Test]
        public void Headline_DoesNotCallAPreJudgePassConverted()
        {
            OmniAiShaderView view = ViewWith(OmniAiConversionStatus.None, FakeAiEnvironment.PrePass(Path));
            string headline = OmniAiPanelText.Headline(view);
            Assert.That(headline, Is.Not.EqualTo(OmniAiConversionStatusText.Label(OmniAiConversionStatus.None)));
            Assert.That(headline, Does.Not.Contain(OmniAiConversionStatusText.Label(OmniAiConversionStatus.ConvertedUnconfirmed)));
        }

        [Test]
        public void Headline_MarksTheExperimentalRoute()
        {
            OmniAiShaderView view = ViewWith(OmniAiConversionStatus.AiPending);
            view.ShowsBeta = true;
            Assert.That(OmniAiPanelText.Headline(view), Does.Contain("β"));
            Assert.That(OmniAiPanelText.Headline(null), Is.Not.Empty);
        }

        [Test]
        public void FailureText_AppearsOnlyForFailingStates()
        {
            OmniAiShaderView failing = ViewWith(OmniAiConversionStatus.Unconvertible);
            failing.FirstFailure = "J2: bad pass";
            Assert.That(OmniAiPanelText.FailureText(failing), Does.Contain("J2: bad pass"));

            foreach (OmniAiConversionStatus status in new[]
            {
                OmniAiConversionStatus.None, OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionStatus.Confirmed,
            })
            {
                OmniAiShaderView view = ViewWith(status);
                view.FirstFailure = "leftover";
                Assert.That(OmniAiPanelText.FailureText(view), Is.Null, status.ToString());
            }

            Assert.That(OmniAiPanelText.FailureText(ViewWith(OmniAiConversionStatus.Unconvertible)), Is.Null, "no reason, no box");
        }

        [Test]
        public void NotApplicableText_ShowsTheRouteTheReasonsAndTheHumanDecisions()
        {
            OmniAiConversionResult result = AiTestProject.MakeResult(Path, 1, "none", "B");
            result.routeReason = "HDRP の Shader のため書き換えない";
            result.rules[4] = new OmniAiRuleResult { id = 5, result = "FAIL", reason = "TransformWorldToHClip を使っている" };
            result.humanDecisions.Add(new OmniAiHumanDecision { kind = "view", location = "Pass 1", detail = "視線の使い方" });
            string text = OmniAiPanelText.NotApplicableText(ViewWith(OmniAiConversionStatus.AiNotApplicable, null, result));
            Assert.That(text, Does.Contain("B"));
            Assert.That(text, Does.Contain("HDRP"));
            Assert.That(text, Does.Contain("TransformWorldToHClip"));
            Assert.That(text, Does.Contain("視線の使い方"));
            Assert.That(OmniAiPanelText.NotApplicableText(ViewWith(OmniAiConversionStatus.AiNotApplicable)), Is.Not.Empty);
        }

        // ── ボタンの出し分け ─────────────────────────────────

        [Test]
        public void ConfirmButton_IsShownOnlyAfterAMachinePass()
        {
            Assert.That(OmniAiPanelText.ConfirmButton(ViewWith(OmniAiConversionStatus.ConvertedUnconfirmed)), Is.EqualTo(OmniAiConfirmButton.Confirm));
            Assert.That(OmniAiPanelText.ConfirmButton(ViewWith(OmniAiConversionStatus.Confirmed)), Is.EqualTo(OmniAiConfirmButton.Unconfirm));
            foreach (OmniAiConversionStatus status in new[]
            {
                OmniAiConversionStatus.None, OmniAiConversionStatus.Unconvertible, OmniAiConversionStatus.AiPending,
                OmniAiConversionStatus.AiNotApplicable, OmniAiConversionStatus.AiFailedAgain,
            })
            {
                Assert.That(OmniAiPanelText.ConfirmButton(ViewWith(status)), Is.EqualTo(OmniAiConfirmButton.Hidden), status.ToString());
            }

            Assert.That(OmniAiPanelText.ConfirmButton(null), Is.EqualTo(OmniAiConfirmButton.Hidden));
        }

        [Test]
        public void RequestDisabledReason_ExplainsWhyTheCopyButtonsAreOff()
        {
            Assert.That(OmniAiPanelText.RequestDisabledReason(null, false), Is.Not.Null);
            Assert.That(OmniAiPanelText.RequestDisabledReason(ViewWith(OmniAiConversionStatus.Unconvertible), true), Is.Not.Null, "blocked");
            OmniAiShaderView queued = ViewWith(OmniAiConversionStatus.Unconvertible);
            queued.JudgeQueued = true;
            Assert.That(OmniAiPanelText.RequestDisabledReason(queued, false), Is.Not.Null);
            Assert.That(OmniAiPanelText.RequestDisabledReason(ViewWith(OmniAiConversionStatus.ConvertedUnconfirmed), false), Is.Not.Null);
            Assert.That(OmniAiPanelText.RequestDisabledReason(ViewWith(OmniAiConversionStatus.Confirmed), false), Is.Not.Null);
            Assert.That(OmniAiPanelText.RequestDisabledReason(ViewWith(OmniAiConversionStatus.Unconvertible), false), Is.Null);
            Assert.That(OmniAiPanelText.RequestDisabledReason(ViewWith(OmniAiConversionStatus.AiNotApplicable), false), Is.Null,
                "a second request after the AI said it cannot is allowed");
            Assert.That(OmniAiPanelText.RequestDisabledReason(ViewWith(OmniAiConversionStatus.None), false), Is.Null);
        }

        // ── 詳細の行 ─────────────────────────────────────────

        [Test]
        public void DetailLines_AreOneLinePerItem()
        {
            var stage = new OmniJudgeStage { id = "J2", ok = false, detail = "first line\nsecond line\nthird" };
            Assert.That(OmniAiPanelText.StageLine(stage), Is.EqualTo("[NG] J2  first line"));
            Assert.That(OmniAiPanelText.StageRest(stage), Is.EqualTo("second line\nthird"));
            Assert.That(OmniAiPanelText.StageLine(new OmniJudgeStage { id = "J1", ok = true, detail = "ok" }), Is.EqualTo("[OK] J1  ok"));
            Assert.That(OmniAiPanelText.StageRest(new OmniJudgeStage { id = "J1", ok = true, detail = "a\nb" }), Is.Empty, "passing stages show one line");

            Assert.That(
                OmniAiPanelText.PassLine(new OmniJudgePass { subShader = 0, pass = "Forward", lightMode = "UniversalForward", outcome = "Injected" }),
                Is.EqualTo("SubShader 0 / \"Forward\" / LightMode=UniversalForward / Injected"));
            Assert.That(
                OmniAiPanelText.SilentHitLine(new OmniJudgeSilentHit { file = "Assets/A.hlsl", line = 12, pattern = "TransformWorldToHClip", pass = "Forward" }),
                Is.EqualTo("Assets/A.hlsl:12  TransformWorldToHClip  [Forward]"));
            Assert.That(
                OmniAiPanelText.CompileLine(new OmniJudgeCompileMessage { pass = "Forward", stage = "Fragment", line = 7, message = "undeclared identifier" }),
                Is.EqualTo("Forward Fragment:7: undeclared identifier"));
        }

        [Test]
        public void RowTooltip_ExplainsADoneRowThatDidNotPassTheJudgement()
        {
            OmniAiShaderView view = ViewWith(OmniAiConversionStatus.Unconvertible);
            view.StatusTooltip = "Cannot convert\nFirst failure: J3";
            string withFile = OmniAiPanelText.RowTooltip(view, true);
            string withoutFile = OmniAiPanelText.RowTooltip(view, false);
            Assert.That(withFile, Does.StartWith(withoutFile));
            Assert.That(withFile.Length, Is.GreaterThan(withoutFile.Length));
            Assert.That(OmniAiPanelText.RowTooltip(ViewWith(OmniAiConversionStatus.Confirmed), true), Is.Empty);
        }

        // ── 確認ダイアログ ───────────────────────────────────

        [Test]
        public void PromptConfirmMessage_ListsFilesExclusionsAndWarnings_AndCapsLongLists()
        {
            var prompt = new OmniAiPrompt { Success = true, Text = "x" };
            for (int i = 0; i < OmniAiPanelText.MaxListedFiles + 5; i++) prompt.IncludedFiles.Add("Assets/Custom/File" + i + ".hlsl");
            prompt.ExcludedFiles.Add("Packages/com.example/Excluded.hlsl");
            prompt.Warnings.Add("The files total 300 KB.");
            var prepared = new OmniAiPreparedRequest { Success = true, Mode = OmniAiRequest.ModeChat, Attempt = 3, Prompt = prompt };

            string message = OmniAiPanelText.PromptConfirmMessage(prepared);
            Assert.That(message, Does.Contain("Assets/Custom/File0.hlsl"));
            Assert.That(message, Does.Not.Contain("File" + (OmniAiPanelText.MaxListedFiles + 1) + ".hlsl"));
            Assert.That(message, Does.Contain("Excluded.hlsl"));
            Assert.That(message, Does.Contain("300 KB"));
            Assert.That(message, Does.Contain("3"));

            prepared.Mode = OmniAiRequest.ModeAgent;
            Assert.That(OmniAiPanelText.PromptConfirmMessage(prepared), Is.Not.EqualTo(message), "chat and agent explain different things");
        }

        [Test]
        public void RestoreConfirmMessage_ListsOnlyChangedFiles_AndWarnsAboutHandEdits()
        {
            var items = new List<OmniAiRestoreItem>
            {
                new OmniAiRestoreItem { Path = "Assets/A.shader", Change = OmniAiRestoreChange.Modified, AfterAiKnown = true, HumanEditedAfterAi = true },
                new OmniAiRestoreItem { Path = "Assets/B.hlsl", Change = OmniAiRestoreChange.Created },
                new OmniAiRestoreItem { Path = "Assets/Same.hlsl", Change = OmniAiRestoreChange.Unchanged },
            };
            string message = OmniAiPanelText.RestoreConfirmMessage(items);
            Assert.That(message, Does.Contain("Assets/A.shader"));
            Assert.That(message, Does.Contain("Assets/B.hlsl"));
            Assert.That(message, Does.Not.Contain("Same.hlsl"));
            Assert.That(OmniAiPanelText.CountRestorable(items), Is.EqualTo(2));
            Assert.That(OmniAiPanelText.CountRestorable(null), Is.EqualTo(0));
            Assert.That(OmniAiPanelText.CountRestorable(new List<OmniAiRestoreItem>
            {
                new OmniAiRestoreItem { Path = "x", Change = OmniAiRestoreChange.Unchanged },
            }), Is.EqualTo(0));
        }

        // ── アイコン ─────────────────────────────────────────

        [Test]
        public void IconTint_ColorsOnlyTheBlueState()
        {
            Assert.That(OmniAiConversionIcons.TintOf(OmniAiConversionIconColor.Blue), Is.Not.EqualTo(Color.white));
            foreach (OmniAiConversionIconColor color in new[]
            {
                OmniAiConversionIconColor.None, OmniAiConversionIconColor.Red, OmniAiConversionIconColor.Yellow,
                OmniAiConversionIconColor.Gray, OmniAiConversionIconColor.Green,
            })
            {
                Assert.That(OmniAiConversionIcons.TintOf(color), Is.EqualTo(Color.white), color.ToString());
            }
        }

        // ── Shader Graph の要約 ──────────────────────────────

        private const string SampleGraph = @"{
    ""m_SGVersion"": 3,
    ""m_Type"": ""UnityEditor.ShaderGraph.GraphData"",
    ""m_ObjectId"": ""g1""
}

{
    ""m_Type"": ""UnityEditor.ShaderGraph.ViewDirectionNode, Unity.ShaderGraph.Editor"",
    ""m_ObjectId"": ""n1"",
    ""m_Name"": ""View Direction""
}

{
    ""m_Type"": ""UnityEditor.ShaderGraph.ViewDirectionNode, Unity.ShaderGraph.Editor"",
    ""m_ObjectId"": ""n2""
}

{
    ""m_Type"": ""UnityEditor.ShaderGraph.CustomFunctionNode, Unity.ShaderGraph.Editor"",
    ""m_ObjectId"": ""n3"",
    ""m_FunctionName"": ""WaterWave"",
    ""m_SourceType"": 0,
    ""m_FunctionSource"": ""0123456789abcdef0123456789abcdef"",
    ""m_FunctionBody"": ""Out = In; // { not a brace }""
}

{
    ""m_Type"": ""UnityEditor.ShaderGraph.SubGraphNode, Unity.ShaderGraph.Editor"",
    ""m_ObjectId"": ""n4"",
    ""m_SerializedSubGraph"": ""{\""subGraph\"":{\""fileID\"":-5475051401550479605,\""guid\"":\""fedcba9876543210fedcba9876543210\"",\""type\"":3}}""
}

{
    ""m_Type"": ""UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty, Unity.ShaderGraph.Editor"",
    ""m_ObjectId"": ""p1"",
    ""m_Name"": ""Wave Height""
}";

        [Test]
        public void GraphSummary_ListsNodeTypes_CustomFunctions_SubGraphsAndProperties_WithoutTheFullJson()
        {
            string summary = OmniAiGraphSummary.Build(SampleGraph, guid =>
                guid == "0123456789abcdef0123456789abcdef" ? "Assets/Custom/Wave.hlsl"
                : guid == "fedcba9876543210fedcba9876543210" ? "Assets/Custom/Sub.shadersubgraph"
                : null);
            Assert.That(summary, Does.Contain("ViewDirectionNode ×2"));
            Assert.That(summary, Does.Contain("CustomFunctionNode ×1"));
            Assert.That(summary, Does.Contain("WaterWave"));
            Assert.That(summary, Does.Contain("Assets/Custom/Wave.hlsl"));
            Assert.That(summary, Does.Contain("Assets/Custom/Sub.shadersubgraph"));
            Assert.That(summary, Does.Contain("Wave Height"));
            Assert.That(summary, Does.Not.Contain("m_ObjectId"));
            Assert.That(summary, Does.Not.Contain("not a brace"));
        }

        [Test]
        public void GraphSummary_HandlesUnreadableInput()
        {
            Assert.That(OmniAiGraphSummary.Build(string.Empty, null), Is.Empty);
            Assert.That(OmniAiGraphSummary.Build("not json at all", null), Is.Not.Empty);
            Assert.That(OmniAiGraphSummary.SplitTopLevelObjects("{\"a\":\"}\"} {\"b\":{}}").Count, Is.EqualTo(2), "braces inside strings are ignored");
        }

        // ── 設定 ─────────────────────────────────────────────

        [Test]
        public void ExperimentalDeferredSetting_RoundTrips_AndIsRestored()
        {
            bool original = OmniManagerUserSettings.ExperimentalDeferredConversion;
            try
            {
                OmniManagerUserSettings.ExperimentalDeferredConversion = true;
                Assert.That(OmniManagerUserSettings.ExperimentalDeferredConversion, Is.True);
                OmniManagerUserSettings.ExperimentalDeferredConversion = false;
                Assert.That(OmniManagerUserSettings.ExperimentalDeferredConversion, Is.False);
            }
            finally
            {
                OmniManagerUserSettings.ExperimentalDeferredConversion = original;
            }
        }
    }
}
