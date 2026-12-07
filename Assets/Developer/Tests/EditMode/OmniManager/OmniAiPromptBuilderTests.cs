using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager.AiConversion;
using Omni.Editor.Manager.Radial;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI 依頼のプロンプト（<see cref="OmniAiPromptBuilder"/>）を確かめます。AI に見せてよいファイルの絞り込み、
    /// チャット用（本文あり）とエージェント用（パスだけ）の差、個人情報が入らないこと、実験的な振り分けと Graph の形の出し分け、
    /// ヒントがコードの定義（フックと Pass ファイルの複製）とずれないことを見ます。
    /// </summary>
    public sealed class OmniAiPromptBuilderTests
    {
        private const string Source = "Assets/Example/Foo.shader";
        private const string Include = "Assets/Example/Common.hlsl";
        private const string ResultPath = "UserSettings/Omni/AiConversion/0123456789abcdef0123456789abcdef/result.json";
        private const string SourceBodyMarker = "SOURCE_BODY_MARKER_7f3a";
        private const string IncludeBodyMarker = "INCLUDE_BODY_MARKER_91c2";

        private OmniAiPromptSource m_Source;

        [SetUp]
        public void SetUp()
        {
            Assert.IsTrue(OmniAiPromptSource.TryLoad(out m_Source, out string error), error);
            // Packages は、埋め込み／ローカルとして名指ししたものだけを「編集できる」とみなす。
            OmniAiPromptBuilder.EditablePackageOverride = path => path.StartsWith("Packages/com.example.local/", StringComparison.Ordinal);
        }

        [TearDown]
        public void TearDown()
        {
            OmniAiPromptBuilder.EditablePackageOverride = null;
        }

        [Test]
        public void Prompts_IncludeTheActualSwitchFailureInBothModes()
        {
            OmniAiPromptRequest request = Request();
            const string observedFailure = "fixture: generated include is unavailable";
            request.SwitchFailure = observedFailure;
            Assert.That(Chat(request).Text, Does.Contain(observedFailure));
            Assert.That(Agent(request).Text, Does.Contain(observedFailure));
        }

        private static OmniAiPromptRequest Request(bool graph = false)
        {
            var request = new OmniAiPromptRequest
            {
                SourcePath = graph ? "Assets/Example/Foo.shadergraph" : Source,
                ShaderName = "Custom/Foo",
                IsGraph = graph,
                UnityVersion = "6000.6.4f1",
                UrpVersion = "17.6.0",
                Attempt = 1,
                ResultJsonPath = ResultPath,
                GraphSummary = "ノード: Fresnel Effect x1, Custom Function (WaterCfn) x1",
            };
            request.OwnedFiles.Add(new OmniAiOwnedFile(request.SourcePath, "// " + SourceBodyMarker + "\nShader \"Custom/Foo\" { }"));
            request.OwnedFiles.Add(new OmniAiOwnedFile(Include, "// " + IncludeBodyMarker + "\nfloat4 Foo() { return 0; }"));
            return request;
        }

        private OmniAiPrompt Chat(OmniAiPromptRequest request)
        {
            OmniAiPrompt prompt = OmniAiPromptBuilder.BuildChat(request, m_Source);
            Assert.IsTrue(prompt.Success, prompt.Error);
            return prompt;
        }

        private OmniAiPrompt Agent(OmniAiPromptRequest request)
        {
            OmniAiPrompt prompt = OmniAiPromptBuilder.BuildAgent(request, m_Source);
            Assert.IsTrue(prompt.Success, prompt.Error);
            return prompt;
        }

        // ── AI に見せてよいパス ──────────────────────────────────────

        [TestCase("Assets/Example/Foo.shader", true)]
        [TestCase("Assets/Example/Sub dir/Foo.hlsl", true)]
        [TestCase("Packages/com.example.local/Shaders/Water.shader", true)]
        [TestCase("Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl", false)]
        [TestCase("Packages/com.example.registry/Shaders/Water.shader", false)]
        [TestCase("Assets/Radial/Generated.shader", false)]
        [TestCase("assets/radial/Generated.shader", false)]
        [TestCase("Assets/Example/Foo.shader.meta", false)]
        [TestCase("Library/PackageCache/x/y.hlsl", false)]
        [TestCase("ProjectSettings/ProjectSettings.asset", false)]
        [TestCase("UserSettings/Omni/x.json", false)]
        [TestCase("C:/Work/Foo.shader", false)]
        [TestCase("../Foo.shader", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void IsAiVisible_ExcludesWhatAnAiMustNotSee(string path, bool expected)
        {
            Assert.AreEqual(expected, OmniAiPromptBuilder.IsAiVisible(path), path);
        }

        [Test]
        public void IsAiVisible_ExcludesTheOmniProductFolder()
        {
            Assert.IsFalse(OmniAiPromptBuilder.IsAiVisible(OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl")));
            Assert.IsFalse(OmniAiPromptBuilder.IsAiVisible(OmniProductPaths.Combine("Documentation/CustomShaderAiPrompt.md")));
        }

        // ── 閉包の絞り込み ───────────────────────────────────────────

        [Test]
        public void ExcludedFilesAreListedAndNeverEmbedded()
        {
            OmniAiPromptRequest request = Request();
            request.OwnedFiles.Add(new OmniAiOwnedFile("Assets/Radial/Generated.hlsl", "RADIAL_SECRET"));
            request.OwnedFiles.Add(new OmniAiOwnedFile(OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl"), "PRODUCT_SECRET"));
            request.OwnedFiles.Add(new OmniAiOwnedFile("Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl", "URP_SECRET"));
            request.OwnedFiles.Add(new OmniAiOwnedFile("Packages/com.example.local/Shaders/Extra.hlsl", "// LOCAL_PACKAGE_BODY"));

            OmniAiPrompt chat = Chat(request);
            StringAssert.DoesNotContain("RADIAL_SECRET", chat.Text);
            StringAssert.DoesNotContain("PRODUCT_SECRET", chat.Text);
            StringAssert.DoesNotContain("URP_SECRET", chat.Text);
            StringAssert.Contains("LOCAL_PACKAGE_BODY", chat.Text);
            Assert.AreEqual(3, chat.ExcludedFiles.Count);
            CollectionAssert.AreEqual(new[] { Source, Include, "Packages/com.example.local/Shaders/Extra.hlsl" }, chat.IncludedFiles);

            OmniAiPrompt agent = Agent(request);
            StringAssert.DoesNotContain("Assets/Radial/Generated.hlsl", agent.Text);
            StringAssert.Contains("Packages/com.example.local/Shaders/Extra.hlsl", agent.Text);
            CollectionAssert.AreEqual(chat.IncludedFiles, agent.EditableFiles);
        }

        [Test]
        public void SourceIsAlwaysFirstAndAddedWhenTheClosureLacksIt()
        {
            OmniAiPromptRequest request = Request();
            request.OwnedFiles.Reverse();
            Assert.AreEqual(Source, Chat(request).IncludedFiles[0]);

            request.OwnedFiles.RemoveAll(f => f.Path == Source);
            OmniAiPrompt agent = Agent(request);
            Assert.AreEqual(Source, agent.IncludedFiles[0]);
        }

        [Test]
        public void SourceThatAnAiMustNotSeeIsRefused()
        {
            OmniAiPromptRequest request = Request();
            request.SourcePath = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            OmniAiPrompt prompt = OmniAiPromptBuilder.BuildChat(request, m_Source);
            Assert.IsFalse(prompt.Success);
            Assert.IsNotEmpty(prompt.Error);
        }

        // ── チャット用とエージェント用の差 ─────────────────────────────

        [Test]
        public void Chat_EmbedsFileBodies_Agent_HasPathsOnly()
        {
            OmniAiPromptRequest request = Request();
            OmniAiPrompt chat = Chat(request);
            OmniAiPrompt agent = Agent(request);

            StringAssert.Contains(SourceBodyMarker, chat.Text);
            StringAssert.Contains(IncludeBodyMarker, chat.Text);
            StringAssert.Contains("# 対象のファイル", chat.Text);

            StringAssert.DoesNotContain(SourceBodyMarker, agent.Text);
            StringAssert.DoesNotContain(IncludeBodyMarker, agent.Text);
            StringAssert.DoesNotContain("# 対象のファイル", agent.Text);
            StringAssert.Contains(Source, agent.Text);
            StringAssert.Contains(Include, agent.Text);
        }

        [Test]
        public void Agent_NamesTheResultFileAndTheWorkflow_ChatAsksForAJsonBlock()
        {
            OmniAiPromptRequest request = Request();
            OmniAiPrompt agent = Agent(request);
            StringAssert.Contains(ResultPath, agent.Text);
            StringAssert.Contains("# エージェントとして作業するとき", agent.Text);
            StringAssert.DoesNotContain("# チャットで答えるとき", agent.Text);
            StringAssert.Contains("# 結果JSONの形式", agent.Text);

            OmniAiPrompt chat = Chat(request);
            StringAssert.DoesNotContain(ResultPath, chat.Text);
            StringAssert.Contains("# チャットで答えるとき", chat.Text);
            StringAssert.Contains("# 出力の形式", chat.Text);
            StringAssert.DoesNotContain("# エージェントとして作業するとき", chat.Text);
        }

        [Test]
        public void Agent_RequiresASafeResultPath()
        {
            OmniAiPromptRequest request = Request();
            request.ResultJsonPath = null;
            Assert.IsFalse(OmniAiPromptBuilder.BuildAgent(request, m_Source).Success);
            request.ResultJsonPath = "C:/Users/someone/result.json";
            Assert.IsFalse(OmniAiPromptBuilder.BuildAgent(request, m_Source).Success);
            request.ResultJsonPath = "../result.json";
            Assert.IsFalse(OmniAiPromptBuilder.BuildAgent(request, m_Source).Success);
        }

        [Test]
        public void BothPromptsContainTheSharedSectionsFromTheDocument()
        {
            foreach (OmniAiPrompt prompt in new[] { Chat(Request()), Agent(Request()) })
            {
                StringAssert.Contains("# 対象", prompt.Text);
                StringAssert.Contains("# 今回の状況", prompt.Text);
                StringAssert.Contains("# 守る規則", prompt.Text);
                StringAssert.Contains("# 状況別の振り分け", prompt.Text);
                StringAssert.Contains("# してはいけないこと", prompt.Text);
                StringAssert.Contains("# Omniが機械判定する条件", prompt.Text);
                StringAssert.Contains("# ヒント", prompt.Text);
                for (int n = 1; n <= 14; n++) StringAssert.Contains("\n" + n + ". ", prompt.Text);
                StringAssert.Contains("6000.6.4f1", prompt.Text);
                StringAssert.Contains("17.6.0", prompt.Text);
                StringAssert.DoesNotContain("<ファイル名・Shader名を書く>", prompt.Text);
                StringAssert.DoesNotContain("<例:", prompt.Text);
                StringAssert.DoesNotContain("````", prompt.Text.Replace("`````", string.Empty), "柵が本文に残っていない");
            }
        }

        [Test]
        public void TargetKeepsTheInvariantsBulletFromTheDocument()
        {
            string invariants = m_Source.InvariantsBullet();
            StringAssert.Contains(invariants, Chat(Request()).Text);
            StringAssert.Contains(invariants, Agent(Request()).Text);
        }

        // ── 個人情報 ────────────────────────────────────────────────

        [Test]
        public void Prompts_ContainNoAbsolutePathOrPersonalName()
        {
            OmniAiPromptRequest request = Request();
            foreach (OmniAiPrompt prompt in new[] { Chat(request), Agent(request) })
            {
                foreach (string forbidden in new[]
                         {
                             "C:\\", "D:\\", "G:\\", "F:\\", "C:/", "D:/", "G:/", "F:/", "/Users/", "\\Users\\",
                             Application.dataPath, Directory.GetCurrentDirectory().Replace('\\', '/'),
                         })
                {
                    StringAssert.DoesNotContain(forbidden, prompt.Text);
                }

                Assert.AreEqual(0, OmniAiPromptBuilder.FindPersonalMarkers(prompt.Text).Count);
            }
        }

        [Test]
        public void PersonalPathInTheInstructionsStopsTheBuild()
        {
            OmniAiPromptRequest request = Request();
            request.Purpose = "目的: D:/Work/secret/Foo.shader を直す";
            OmniAiPrompt agent = OmniAiPromptBuilder.BuildAgent(request, m_Source);
            Assert.IsFalse(agent.Success);
            Assert.IsNotEmpty(agent.Error);
            Assert.IsEmpty(agent.Text);
        }

        [Test]
        public void PersonalPathInAFileBodyOnlyWarns()
        {
            OmniAiPromptRequest request = Request();
            request.OwnedFiles[1] = new OmniAiOwnedFile(Include, "// from C:\\Users\\someone\\Desktop\\x.hlsl\nfloat4 Foo() { return 0; }");
            OmniAiPrompt chat = Chat(request);
            Assert.IsTrue(chat.Warnings.Count >= 1);
        }

        [Test]
        public void FindPersonalMarkers_CoversEveryMarkerTheDistributionBuilderChecks()
        {
            foreach (string marker in OmniDistributionPackageBuilder.PersonalMarkers)
            {
                // 人名そのもの（パスではない文字列）は、実行中の利用者名としてだけ検出する。
                if (marker.IndexOf(':') < 0 && marker.IndexOf('/') < 0 && marker.IndexOf('\\') < 0) continue;
                Assert.IsTrue(OmniAiPromptBuilder.FindPersonalMarkers("see " + marker + "foo").Count > 0, marker);
            }
        }

        [TestCase("https://example.com/a", false)]
        [TestCase("float4 a = b ? c : d;", false)]
        [TestCase("Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl", false)]
        [TestCase("x C:\\Games\\a.shader", true)]
        [TestCase("x /Users/bob/a.shader", true)]
        [TestCase("x /home/bob/a.shader", true)]
        public void FindPersonalMarkers_AvoidsFalsePositivesOnCode(string text, bool expected)
        {
            Assert.AreEqual(expected, OmniAiPromptBuilder.FindPersonalMarkers(text).Count > 0, text);
        }

        [Test]
        public void ProductSources_ContainNoPersonalMarkers()
        {
            // 配布物の検査（OmniDistributionPackageBuilder）が自分の本文で落ちないこと。
            string folder = OmniProductPaths.CombineAbsolute("Editor/Manager/AiConversion");
            string[] files = Directory.GetFiles(folder, "*.cs");
            Assert.IsNotEmpty(files);
            foreach (string file in files)
            {
                string text = File.ReadAllText(file);
                foreach (string marker in OmniDistributionPackageBuilder.PersonalMarkers)
                    StringAssert.DoesNotContain(marker, text, Path.GetFileName(file));
            }

            string prompt = File.ReadAllText(OmniProductPaths.CombineAbsolute(OmniAiPromptSource.RelativePath));
            foreach (string marker in OmniDistributionPackageBuilder.PersonalMarkers)
                StringAssert.DoesNotContain(marker, prompt, "CustomShaderAiPrompt.md");
        }

        // ── 日本語のみ ──────────────────────────────────────────────

        [Test]
        public void GeneratedSectionsAreWrittenInJapanese()
        {
            foreach (string text in new[] { OmniAiPromptBuilder.BuildMachineConditions(false), OmniAiPromptBuilder.BuildMachineConditions(true) })
                Assert.IsTrue(text.Any(c => c >= '\u3040' && c <= '\u30FF'), text);

            OmniAiPrompt agent = Agent(Request());
            StringAssert.Contains("今回の状況", agent.Text);
            StringAssert.DoesNotContain("Attempt:", agent.Text);
            StringAssert.DoesNotContain("Current situation", agent.Text);
        }

        // ── 実験的な振り分け I ───────────────────────────────────────

        [Test]
        public void RouteI_AppearsOnlyWhenTheExperimentalOptionIsOn()
        {
            OmniAiPromptRequest request = Request();
            foreach (OmniAiPrompt off in new[] { Chat(request), Agent(request) })
            {
                StringAssert.DoesNotContain("# 実験的な振り分けI", off.Text);
                StringAssert.DoesNotContain("\n- I. ", off.Text);
                StringAssert.Contains("実験的な振り分けI: 無効", off.Text);
            }

            request.ExperimentalDeferred = true;
            foreach (OmniAiPrompt on in new[] { Chat(request), Agent(request) })
            {
                StringAssert.Contains("# 実験的な振り分けI", on.Text);
                StringAssert.Contains("\n- I. ", on.Text);
                StringAssert.Contains("実験的な振り分けI: 有効", on.Text);
                // 振り分けの節（A〜H）の後ろに差し込まれる。
                Assert.Greater(on.Text.IndexOf("# 実験的な振り分けI", StringComparison.Ordinal),
                    on.Text.IndexOf("- A. 上のどれにも", StringComparison.Ordinal));
            }
        }

        // ── Shader Graph ───────────────────────────────────────────

        [Test]
        public void Graph_AgentDirect_IncludesEditingAndTheManualFallback()
        {
            OmniAiPromptRequest request = Request(true);
            request.GraphMode = OmniAiRequest.GraphDirect;
            OmniAiPrompt agent = Agent(request);
            StringAssert.Contains("# Shader Graphを直接編集するとき", agent.Text);
            StringAssert.Contains("# Shader Graphの手順書", agent.Text);
            StringAssert.Contains("Codex", agent.Text);
            StringAssert.Contains("作業の形が手順書のとき、または直接編集から手順書に切り替えるとき", agent.Text);
            StringAssert.Contains("エージェントは、切り替えた場合も指定先のresult.jsonに結果を書く", agent.Text);
            StringAssert.Contains("直接編集", agent.Text);
            StringAssert.Contains(request.GraphSummary, agent.Text);
            StringAssert.Contains("# Graphのノード要約", agent.Text);
            StringAssert.Contains("# Shader Graphの視線の直し方", agent.Text);
        }

        [Test]
        public void Graph_AgentManual_UsesTheStepByStepSection()
        {
            OmniAiPromptRequest request = Request(true);
            request.GraphMode = OmniAiRequest.GraphManual;
            OmniAiPrompt agent = Agent(request);
            StringAssert.Contains("# Shader Graphの手順書", agent.Text);
            StringAssert.DoesNotContain("# Shader Graphを直接編集するとき", agent.Text);
            // 手順書の形でも、視線の直し方（World の View Direction ノードを Custom Function に接続する案）が入る。
            StringAssert.Contains("# Shader Graphの視線の直し方", agent.Text);
            StringAssert.Contains("View Directionノード", agent.Text);
            StringAssert.Contains("OMNI_RADIAL_WARP_NODE_INCLUDED", agent.Text);
            StringAssert.Contains("MultiplyのA", agent.Text);
            StringAssert.Contains("古いView Directionノードを削除", agent.Text);
            StringAssert.Contains("未接続の古いView Directionも検出", agent.Text);
            StringAssert.Contains("新しい.shadersubgraphの作成を許可していなければ、共有資産を編集せず", agent.Text);
        }

        [Test]
        public void Graph_ChatIsAlwaysManual_AndNeverEmbedsTheGraphJson()
        {
            OmniAiPromptRequest request = Request(true);
            request.GraphMode = OmniAiRequest.GraphDirect;
            OmniAiPrompt chat = Chat(request);
            StringAssert.Contains("# Shader Graphの手順書", chat.Text);
            StringAssert.DoesNotContain("# Shader Graphを直接編集するとき", chat.Text);
            StringAssert.DoesNotContain(SourceBodyMarker, chat.Text);
            StringAssert.Contains(IncludeBodyMarker, chat.Text, "Custom Function の .hlsl の本文は入る");
            StringAssert.Contains(request.GraphSummary, chat.Text);
        }

        [Test]
        public void ShaderLab_HasNoGraphSections()
        {
            foreach (OmniAiPrompt prompt in new[] { Chat(Request()), Agent(Request()) })
            {
                StringAssert.DoesNotContain("# Shader Graphを直接編集するとき", prompt.Text);
                StringAssert.DoesNotContain("# Shader Graphの手順書", prompt.Text);
                StringAssert.DoesNotContain("# Shader Graphの視線の直し方", prompt.Text);
                StringAssert.DoesNotContain("# Graphのノード要約", prompt.Text);
                StringAssert.Contains("J3", prompt.Text);
                StringAssert.DoesNotContain("G3", prompt.Text);
            }
        }

        [Test]
        public void Graph_MachineConditionsAndHazardsAreForGraphs()
        {
            OmniAiPrompt agent = Agent(Request(true));
            StringAssert.Contains("G3", agent.Text);
            StringAssert.DoesNotContain("J3:", agent.Text);
            foreach (GraphViewHazardKind kind in Enum.GetValues(typeof(GraphViewHazardKind)))
                StringAssert.Contains(OmniAiPromptBuilder.HazardDescriptions[kind], agent.Text);
        }

        // ── 判定の失敗・前回の結果 ───────────────────────────────────

        [Test]
        public void JudgeFailuresAreRendered_ButHealthyPassesAreNot()
        {
            OmniAiPromptRequest request = Request();
            var judge = new OmniJudgeReport { source = Source, kind = OmniJudgeReport.KindShaderLab, passed = false, firstFailure = "J3: 静かな未ワープ" };
            judge.stages.Add(new OmniJudgeStage { id = "J1", ok = true, detail = "STAGE_OK_DETAIL" });
            judge.stages.Add(new OmniJudgeStage { id = "J3", ok = false, detail = "mul(UNITY_MATRIX_VP の検出" });
            judge.passes.Add(new OmniJudgePass { subShader = 0, pass = "ForwardLit", lightMode = "UniversalForward", outcome = "UnsupportedNoHookCallSite", detail = "no hook call site" });
            judge.passes.Add(new OmniJudgePass { subShader = 0, pass = "HealthyPass", lightMode = "UniversalForward", outcome = "Injected" });
            judge.passes.Add(new OmniJudgePass { subShader = 0, pass = "ShadowCaster", lightMode = "ShadowCaster", outcome = "SkippedByLightMode" });
            judge.silent.Add(new OmniJudgeSilentHit { file = Include, line = 42, pattern = "TransformWorldToHClip", pass = "ForwardLit" });
            judge.silent.Add(new OmniJudgeSilentHit { file = Include, line = 99, pattern = "APPROVED_PATTERN", approved = true });
            judge.compile.Add(new OmniJudgeCompileMessage { pass = "ForwardLit", stage = "Fragment", message = "undeclared identifier 'foo'", line = 17 });
            request.Judge = judge;

            foreach (OmniAiPrompt prompt in new[] { Chat(request), Agent(request) })
            {
                StringAssert.Contains("J3: 静かな未ワープ", prompt.Text);
                StringAssert.Contains("段 J3", prompt.Text);
                StringAssert.Contains("ForwardLit", prompt.Text);
                StringAssert.Contains("UniversalForward", prompt.Text);
                StringAssert.Contains("UnsupportedNoHookCallSite", prompt.Text);
                StringAssert.Contains(Include + ":42", prompt.Text);
                StringAssert.Contains("undeclared identifier 'foo'", prompt.Text);
                StringAssert.DoesNotContain("STAGE_OK_DETAIL", prompt.Text);
                StringAssert.DoesNotContain("HealthyPass", prompt.Text);
                StringAssert.DoesNotContain("APPROVED_PATTERN", prompt.Text);
            }
        }

        [Test]
        public void SecondAttempt_IncludesThePreviousResult()
        {
            OmniAiPromptRequest request = Request();
            request.Attempt = 2;
            request.PreviousResult = new OmniAiConversionResult
            {
                schema = OmniAiConversionResult.SchemaId,
                source = Source,
                attempt = 1,
                route = "A",
                routeReason = "PREVIOUS_ROUTE_REASON",
                action = "modified",
            };

            foreach (OmniAiPrompt prompt in new[] { Chat(request), Agent(request) })
            {
                StringAssert.Contains("前回（1回目）", prompt.Text);
                StringAssert.Contains("PREVIOUS_ROUTE_REASON", prompt.Text);
                StringAssert.Contains("2回目", prompt.Text);
            }

            request.PreviousResult = null;
            StringAssert.Contains("取り込めていない", Agent(request).Text);

            request.Attempt = 1;
            StringAssert.DoesNotContain("前回", Agent(request).Text);
        }

        // ── 大きさ ──────────────────────────────────────────────────

        [Test]
        public void LargeChatPromptWarns()
        {
            OmniAiPromptRequest request = Request();
            request.OwnedFiles[1] = new OmniAiOwnedFile(Include, new string('x', OmniAiPromptBuilder.ChatSizeWarningBytes + 10));
            OmniAiPrompt chat = Chat(request);
            Assert.Greater(chat.ContentBytes, OmniAiPromptBuilder.ChatSizeWarningBytes);
            Assert.IsTrue(chat.Warnings.Count >= 1);

            Assert.AreEqual(0, Agent(request).Warnings.Count, "エージェント用は本文を入れないので大きさの警告は出ない");
        }

        [Test]
        public void SmallChatPromptDoesNotWarn()
        {
            Assert.AreEqual(0, Chat(Request()).Warnings.Count);
        }

        [Test]
        public void Fence_IsLongerThanAnyBacktickRunInTheContent()
        {
            string fenced = OmniAiPromptBuilder.Fence("a\n`````\nb", "text");
            StringAssert.StartsWith("``````text\n", fenced);
            StringAssert.EndsWith("\n``````", fenced);
            StringAssert.StartsWith("```text\n", OmniAiPromptBuilder.Fence("plain", "text"));
        }

        // ── ヒントがコードの定義とずれない ─────────────────────────────

        [Test]
        public void Hints_ListEveryHookSymbolAndEveryPassFileFork()
        {
            string hints = OmniAiPromptBuilder.BuildHints(false);
            RadialPipelineProfile profile = RadialPipelineProfile.Universal;

            foreach (string symbol in profile.HookSymbols)
                StringAssert.Contains("`" + symbol + "`", hints, symbol);

            const string root = "Packages/com.unity.render-pipelines.universal/Shaders/";
            Assert.IsNotEmpty(profile.PassFileForks);
            foreach (string path in profile.PassFileForks.Keys)
            {
                string shortPath = path.StartsWith(root, StringComparison.Ordinal) ? path.Substring(root.Length) : path;
                StringAssert.Contains("- " + shortPath + "\n", hints + "\n", path);
            }
        }

        [Test]
        public void HookNoteTable_MatchesTheProfile()
        {
            // 変換器の定義（HookSymbols）が変わったら、ここで気付く（ヒントの注釈の表を更新する）。
            CollectionAssert.AreEquivalent(RadialPipelineProfile.Universal.HookSymbols, OmniAiPromptBuilder.HookWarpsShaderLab.Keys);
        }

        [Test]
        public void HookNoteTable_MatchesTheHlslDefinitions()
        {
            string path = OmniProductPaths.CombineAbsolute("Runtime/Sharders/RadialVertexHooks.hlsl");
            string[] lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');
            foreach (KeyValuePair<string, bool> note in OmniAiPromptBuilder.HookWarpsShaderLab)
            {
                int index = Array.FindIndex(lines, line => line.TrimStart().StartsWith("#define " + note.Key + "(", StringComparison.Ordinal));
                Assert.GreaterOrEqual(index, 0, note.Key + " の #define が RadialVertexHooks.hlsl に無い");

                // 直前の行が Shader Graph 経路の条件なら、手書きの ShaderLab ではワープされない。
                string previous = index > 0 ? lines[index - 1].Trim() : string.Empty;
                bool graphOnly = previous.StartsWith("#if defined(OMNI_RADIAL_SHADERGRAPH_PATH)", StringComparison.Ordinal);
                Assert.AreEqual(!graphOnly, note.Value, note.Key + ": ヒントの注釈と RadialVertexHooks.hlsl の条件が食い違っている");
            }
        }

        [Test]
        public void HazardTable_CoversEveryGraphViewHazardKind()
        {
            foreach (GraphViewHazardKind kind in Enum.GetValues(typeof(GraphViewHazardKind)))
            {
                Assert.IsTrue(OmniAiPromptBuilder.HazardDescriptions.TryGetValue(kind, out string text), kind.ToString());
                Assert.IsNotEmpty(text, kind.ToString());
            }

            string graphHints = OmniAiPromptBuilder.BuildHints(true);
            string shaderLabHints = OmniAiPromptBuilder.BuildHints(false);
            Assert.AreNotEqual(shaderLabHints, graphHints);
            foreach (string text in OmniAiPromptBuilder.HazardDescriptions.Values)
            {
                StringAssert.Contains(text, graphHints);
                StringAssert.DoesNotContain(text, shaderLabHints);
            }
        }
    }
}
