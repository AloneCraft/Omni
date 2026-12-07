using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI 変換依頼の欄が、Manager の GUI の契約（描画中に判定・走査をしない、一覧の位置を動かさない）を守ることを固定します。
    /// 静的な検査（ソースの範囲に判定の呼び出しが無い）と、実際に描画して数える検査（判定器・指紋・入出力の呼び出し回数が増えない）の両方です。
    /// </summary>
    public sealed class OmniAiConversionGuiContractTests
    {
        private const float Tolerance = 0.01f;
        private OmniManagerWindow m_Window;
        private AiTestProject m_Project;

        [TearDown]
        public void TearDown()
        {
            if (m_Window != null)
            {
                m_Window.Close();
                Object.DestroyImmediate(m_Window);
                m_Window = null;
            }

            m_Project?.Dispose();
            m_Project = null;
        }

        // ── 静的な検査 ───────────────────────────────────────

        private static string ReadProductFile(params string[] segments)
        {
            string path = Path.Combine(Application.dataPath, "Omni", "Core");
            foreach (string segment in segments) path = Path.Combine(path, segment);
            return File.ReadAllText(path);
        }

        private static readonly string[] s_ForbiddenInGui =
        {
            "PreJudge(", "RunJudgeNow(", "OmniCustomShaderJudge", "TryComputeSourceFingerprint", "TryComputeOutputFingerprint",
            "OmniShaderGenerator.Generate", "OmniGeneratedShaderCompileCheck", "AssetDatabase.Refresh", "ImportAsset(",
            "File.ReadAll", "File.Exists", "Directory.",
        };

        [Test]
        public void ShadersTabGui_NeverJudgesOrScans()
        {
            string shaders = ReadProductFile("Editor", "Manager", "ShadersTab.cs");
            string drawing = TestSourceText.Slice(shaders, "public void OnGUI()", "private void DrawVfxPatchSettings()");
            foreach (string token in s_ForbiddenInGui) StringAssert.DoesNotContain(token, drawing, token);
            StringAssert.DoesNotContain("RefreshAiConversion", drawing);

            // AI 欄を出す範囲（選択した行の詳細）と、状態セルも同じ。
            string problem = TestSourceText.Slice(shaders, "private void DrawSelectedProblem()", "private void DrawSelectedViewWarning()");
            foreach (string token in s_ForbiddenInGui) StringAssert.DoesNotContain(token, problem, token);
            StringAssert.DoesNotContain("RefreshAiConversion", problem);
            StringAssert.Contains("m_AiPanel.Draw(", problem);

            string statusCell = TestSourceText.Slice(shaders, "private void DrawStatusCell(", "private void ScheduleRefresh()");
            foreach (string token in s_ForbiddenInGui) StringAssert.DoesNotContain(token, statusCell, token);
            StringAssert.Contains("AiViewOf(", statusCell);

            string actions = TestSourceText.Slice(shaders, "private void DrawSelectedShaderActions(", "private Vector2 m_ProblemScroll");
            StringAssert.Contains("HasRepairInstructions", actions);
            StringAssert.Contains("PopupWindow.Show(", actions);
            StringAssert.DoesNotContain("DrawLog(", shaders);
            StringAssert.DoesNotContain("ReimportUnpatched(", shaders);

            string assetAction = TestSourceText.Slice(shaders, "private void DrawShaderAssetAction(", "private static bool ShaderAssetActionBlocked");
            StringAssert.Contains("EditorApplication.delayCall += RunShaderAssetAction", assetAction);
            foreach (string token in s_ForbiddenInGui) StringAssert.DoesNotContain(token, assetAction, token);

            // 状態の更新は Refresh（描画の外）だけから行う。
            string refresh = TestSourceText.Slice(shaders, "public void Refresh()", "private void RefreshAiConversion()");
            StringAssert.Contains("RefreshAiConversion();", refresh);
        }

        [Test]
        public void AiPanel_DoesNotJudgeScanOrTouchFilesWhileDrawing()
        {
            string panel = ReadProductFile("Editor", "Manager", "AiConversion", "OmniAiConversionPanel.cs");
            string drawing = TestSourceText.Slice(panel, "internal void Draw(string sourcePath)", "// ── ボタンの動作（描画の外で実行する）");
            foreach (string token in s_ForbiddenInGui) StringAssert.DoesNotContain(token, drawing, token);
            // 状態を変える操作は、すべて Defer（delayCall）を通す。
            foreach (string call in new[] { "RequestJudge(", "ApproveSilentHit(", "RevokeSilentHit(", "Confirm(", "Unconfirm(", "CopyPrompt(", "ImportPasted(", "RestoreFromBackup(" })
            {
                foreach (string line in drawing.Split('\n'))
                {
                    if (!line.Contains(call)) continue;
                    StringAssert.Contains("Defer(", line, "the call must be deferred out of the GUI event: " + line.Trim());
                }
            }
        }

        [Test]
        public void ManagerWindow_NoticeAndOpenRow_DoNotScan()
        {
            string manager = ReadProductFile("Editor", "Manager", "OmniManagerWindow.cs");
            string notice = TestSourceText.Slice(manager, "private void CollectAiConversionNotice(", "private void OnAiConversionChanged()");
            foreach (string token in s_ForbiddenInGui) StringAssert.DoesNotContain(token, notice, token);
            StringAssert.Contains("PendingRequestCount", notice);
            StringAssert.Contains("UnconfirmedCount", notice);
            StringAssert.Contains("OmniNoticeSeverity.Info", notice);
            StringAssert.DoesNotContain("OmniNoticeSeverity.Error", notice);

            string notices = TestSourceText.Slice(manager, "private void RebuildNotices(", "private void CollectSwitchMaintenanceNotices(");
            StringAssert.Contains("CollectAiConversionNotice(m_Notices);", notices);

            StringAssert.Contains("SelectTab<ShadersTab>();", TestSourceText.Slice(manager, "internal void OpenShaderRow(", "/// <summary>直前の切替で自動的に行った整備"));
        }

        [Test]
        public void MaterialsTab_AiShortcut_ReadsTheCachedOwnershipOnly()
        {
            string materials = ReadProductFile("Editor", "Manager", "MaterialsTab.cs");
            string shortcut = TestSourceText.Slice(materials, "private void DrawAiRequestShortcut(", "private sealed class UsagePopup");
            StringAssert.Contains("IsUserOwnedCached(", shortcut);
            StringAssert.Contains("EditorApplication.delayCall", shortcut);
            StringAssert.Contains("OpenShaderRow(", shortcut);
            foreach (string token in s_ForbiddenInGui) StringAssert.DoesNotContain(token, shortcut, token);
        }

        // ── 実際に描画して数える検査 ─────────────────────────

        private IEnumerator OpenWindow()
        {
            m_Window = ScriptableObject.CreateInstance<OmniManagerWindow>();
            m_Window.minSize = new Vector2(600f, 400f);
            m_Window.ShowUtility();
            m_Window.position = new Rect(60f, 60f, 1100f, 760f);
            for (int update = 0; update < 120; update++)
            {
                MaterialsTab materials = m_Window.MaterialsTabForTesting;
                if (!materials.ScopeRefreshPending && !materials.SceneRefreshPendingForTesting) break;
                m_Window.Repaint();
                yield return null;
            }
        }

        private IEnumerator Repaint()
        {
            int before = m_Window.RepaintCountForTesting;
            for (int update = 0; update < 120; update++)
            {
                m_Window.Repaint();
                InternalEditorUtility.RepaintAllViews();
                yield return null;
                if (m_Window.RepaintCountForTesting >= before + 2) yield break;
            }

            Assert.Fail("Omni Manager did not repaint (is the Editor in the background?)");
        }

        private static ShaderEntry EntryFor(string path) => new ShaderEntry
        {
            SourcePath = path,
            OmniPath = "Assets/Radial/" + path,
            Kind = ShaderKind.HandWritten,
            Status = ShaderStatus.Generated,
            SceneUsageCount = 1,
        };

        [UnityTest]
        public IEnumerator DrawingTheAiPanel_NeverCallsTheJudgeOrComputesFingerprints()
        {
            m_Project = new AiTestProject();
            m_Project.Env.PreJudgeFunc = FakeAiEnvironment.PreFail;
            m_Project.RefreshAndSettle();

            yield return OpenWindow();
            m_Window.SelectTabForTesting<ShadersTab>();
            ShadersTab tab = m_Window.TabForTesting<ShadersTab>();
            tab.AiCoordinatorForTesting = m_Project.Coordinator;
            tab.SetEntriesForTesting(new List<ShaderEntry> { EntryFor(AiTestProject.ShaderPath) }, new[] { AiTestProject.ShaderPath });
            tab.SelectSourceForTesting(AiTestProject.ShaderPath);

            int preJudge = m_Project.Env.PreJudgeCalls;
            int judge = m_Project.Env.JudgeCalls;
            int fingerprints = m_Project.Env.SourceFingerprintCalls;
            yield return Repaint();
            yield return Repaint();
            Assert.That(tab.ListRectForTesting.height, Is.GreaterThan(0f), "the list was drawn");
            Assert.That(m_Project.Env.PreJudgeCalls, Is.EqualTo(preJudge), "no pre-judge while drawing");
            Assert.That(m_Project.Env.JudgeCalls, Is.EqualTo(judge), "no judge while drawing");
            Assert.That(m_Project.Env.SourceFingerprintCalls, Is.EqualTo(fingerprints), "no fingerprint while drawing");
        }

        [UnityTest]
        public IEnumerator TheListDoesNotMove_WhenTheAiPanelChangesItsContent()
        {
            m_Project = new AiTestProject();
            m_Project.Env.PreJudgeFunc = _ => FakeAiEnvironment.Fail("G3", "view direction in Sub Graph");
            m_Project.Env.JudgeFunc = p => FakeAiEnvironment.Fail("J2", "still failing\nsecond line\nthird line");
            m_Project.RefreshAndSettle();

            yield return OpenWindow();
            m_Window.SelectTabForTesting<ShadersTab>();
            ShadersTab tab = m_Window.TabForTesting<ShadersTab>();
            tab.AiCoordinatorForTesting = m_Project.Coordinator;
            ShaderEntry entry = EntryFor(AiTestProject.ShaderPath);
            tab.SetEntriesForTesting(new List<ShaderEntry> { entry }, new[] { AiTestProject.ShaderPath });
            tab.SelectSourceForTesting(AiTestProject.ShaderPath);
            yield return Repaint();
            Rect baseline = tab.ListRectForTesting;
            Assert.That(baseline.height, Is.GreaterThan(0f));

            // 依頼中 → 対応不可 → 修正後も失敗、と欄の中身を変えても、一覧の上端は動かない。
            Assert.That(m_Project.Request(OmniAiRequest.ModeAgent).Ok);
            yield return Repaint();
            AssertSameTop(baseline, tab.ListRectForTesting, "pending");

            var reply = AiTestProject.MakeResult(AiTestProject.ShaderPath, 1, "none", "B");
            reply.graph.mode = "manual";
            reply.graph.steps.Add("Remove the obsolete node.");
            Assert.That(m_Project.Coordinator.IngestResult(AiTestProject.ShaderPath, reply.ToJson()).Ok, Is.True);
            yield return Repaint();
            AssertSameTop(baseline, tab.ListRectForTesting, "instructions received");
            Assert.That(tab.RepairInstructionsButtonRectForTesting.width, Is.GreaterThan(0f));
            Assert.That(tab.ProblemLabel(entry), Is.EqualTo(Omni.Localization.OmniL10n.Tr("View-direction warning")));

            reply.graph.steps.Clear();
            m_Project.Coordinator.IngestResult(AiTestProject.ShaderPath, reply.ToJson());
            yield return Repaint();
            AssertSameTop(baseline, tab.ListRectForTesting, "not applicable");

            m_Project.Env.WriteFile(AiTestProject.ShaderPath, "Shader \"Custom/Water\" { /* AI edit */ }");
            m_Project.Coordinator.RunJudgeNow(AiTestProject.ShaderPath);
            yield return Repaint();
            AssertSameTop(baseline, tab.ListRectForTesting, "failed again");

        }

        private static void AssertSameTop(Rect expected, Rect actual, string label)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(Tolerance), label + " x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(Tolerance), label + " y");
        }
    }
}
