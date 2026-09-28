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

        /// <summary>
        /// シーンを切り替えたら、シーン依存タブをGUI描画の外で再走査することを固定します。
        /// </summary>
        /// <remarks>
        /// UB-011: EarthToMoon→Saturnへ切り替えても、マテリアルタブの概要・一覧が前のシーンのまま
        /// 残り、上部スイッチだけが新シーンへ更新されていた。
        /// </remarks>
        [Test]
        public void SceneChange_RefreshesSceneDependentTabsOutsideGui()
        {
            string manager = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "OmniManagerWindow.cs");
            {
                // シーンを開く・閉じる・アクティブ変更のすべてで再走査を予約する
                foreach (string handler in new[]
                {
                    "private void OnSceneOpened(",
                    "private void OnSceneClosed(",
                    "private void OnActiveSceneChanged(",
                })
                {
                    string body = Slice(manager, handler, "}");
                    StringAssert.Contains("ScheduleSceneDependentTabRefresh();", body);
                }
            }
            {
                // Scene構成が最低2 Editor更新にわたって安定してから1回だけ再走査する。
                // delayCallは同一更新内で消化される場合があり、Single Scene切替の途中状態を
                // 読み取って前の一覧を残すため、Scene更新の待機には使用しない。
                string schedule = Slice(
                    manager,
                    "private void ScheduleSceneDependentTabRefresh()",
                    "private void RefreshSceneDependentTabs()");
                StringAssert.Contains("EditorApplication.update += PollSceneDependentTabRefresh;", schedule);
                StringAssert.DoesNotContain("ScheduleDelayCall(RefreshSceneDependentTabs);", schedule);
                StringAssert.Contains("EditorApplication.isPlayingOrWillChangePlaymode", schedule);
                string refresh = Slice(
                    manager,
                    "private void RefreshSceneDependentTabs()",
                    "private void OnUndoRedoPerformed()");
                StringAssert.Contains("is MaterialsTab", refresh);
                StringAssert.Contains("is ShadersTab", refresh);
            }
        }

        [Test]
        public void ManagerChanges_AutoRefreshAllSceneDependentTabsOutsideGui()
        {
            string manager = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "OmniManagerWindow.cs");

            foreach (string handler in new[]
            {
                "private void OnHierarchyChange()",
                "private void OnProjectChange()",
                "private void OnUndoRedoPerformed()",
            })
            {
                string body = Slice(manager, handler, "}");
                StringAssert.Contains("InvalidateRadialSwitchState();", body);
                StringAssert.Contains("ScheduleSceneDependentTabRefresh();", body);
            }

            string playMode = Slice(
                manager,
                "private void OnPlayModeStateChanged(",
                "private void InvalidateRadialSwitchState()");
            StringAssert.Contains("PlayModeStateChange.EnteredEditMode", playMode);
            StringAssert.Contains("ScheduleSceneDependentTabRefresh();", playMode);

            string refresh = Slice(
                manager,
                "private void RefreshSceneDependentTabs()",
                "private void OnUndoRedoPerformed()");
            StringAssert.Contains("is MaterialsTab", refresh);
            StringAssert.Contains("is ShadersTab", refresh);
            StringAssert.Contains("is BakeTab", refresh);
        }

        [Test]
        public void NormalManagerUi_HasNoManualPreparationOrMaterialOnlySwitchButtons()
        {
            string materials = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "MaterialsTab.cs");
            string materialToolbar = Slice(
                materials,
                "private void DrawToolbar()",
                "private static float ToolbarButtonWidth(");
            StringAssert.DoesNotContain("GUILayout.Button", materialToolbar);

            string shaders = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "ShadersTab.cs");
            string shaderToolbar = Slice(
                shaders,
                "private void DrawToolbar()",
                "private static float ToolbarButtonWidth(");
            StringAssert.DoesNotContain("Generate Missing", shaderToolbar);
            StringAssert.DoesNotContain("Generate", shaderToolbar);
            StringAssert.DoesNotContain("Validate", shaderToolbar);
            StringAssert.DoesNotContain("Settings", shaderToolbar);
        }

        /// <summary>
        /// Scene BRGタブと状態通知は、sidecar生成をGUI描画中に実行せず、要求だけを出すことを固定します。
        /// </summary>
        [Test]
        public void SceneBrgTab_RequestsSidecarWorkOutsideGui()
        {
            string tab = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "SceneBrgTab.cs");
            StringAssert.DoesNotContain("GenerateSidecars(", tab);
            StringAssert.DoesNotContain("PrepareLoadedSceneSidecarsForAutomation(", tab);
            StringAssert.Contains("RequestLoadedSceneRegeneration()", tab);
            StringAssert.Contains("RequestBuildScenesGeneration()", tab);

            string manager = ReadProjectFile(
                "Assets", "Omni", "Editor", "Manager", "OmniManagerWindow.cs");
            string handler = Slice(
                manager,
                "private void OnSceneBrgPreparationStatusChanged()",
                "}");
            StringAssert.Contains("Repaint();", handler);
            StringAssert.DoesNotContain("Request", handler);
            StringAssert.DoesNotContain("Refresh", handler);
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
