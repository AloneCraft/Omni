using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Omni.Bake;
using Omni.Rendering.Radial;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 通知の有無・件数が変わっても、タブバーとMaterial一覧の位置が動かないことを、実際に描画して確かめます。
    /// 通知を縦の通常フローへ戻すと、ヘッダの高さが通知で変わり、ここで失敗します。
    /// 画面の撮影はしません（他のウィンドウが重なると利用者の画面が写り込むため）。位置は描画した矩形で比べます。
    /// </summary>
    public sealed class OmniManagerLayoutStabilityTests
    {
        private const float Tolerance = 0.01f;
        private OmniManagerWindow m_Window;

        private readonly List<UnityEngine.Object> m_Disposables = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            SceneBrgTab.BackendOverrideForTesting = null;
            SceneBrgTab.UnavailableReasonOverrideForTesting = null;
            foreach (UnityEngine.Object disposable in m_Disposables)
            {
                if (disposable != null)
                {
                    UnityEngine.Object.DestroyImmediate(disposable);
                }
            }

            m_Disposables.Clear();
            if (m_Window != null)
            {
                m_Window.Close();
                UnityEngine.Object.DestroyImmediate(m_Window);
                m_Window = null;
            }
        }

        private readonly struct Probe
        {
            internal readonly string Name;
            internal readonly Rect TabBar;
            internal readonly Rect Grid;

            internal Probe(string name, Rect tabBar, Rect grid)
            {
                Name = name;
                TabBar = tabBar;
                Grid = grid;
            }
        }

        [UnityTest]
        public IEnumerator TabBarAndGrid_DoNotMoveWhenNoticesAppear_WideAndNarrow()
        {
            m_Window = ScriptableObject.CreateInstance<OmniManagerWindow>();
            m_Window.minSize = new Vector2(600f, 400f);
            m_Window.ShowUtility();

            var probes = new Dictionary<float, List<Probe>>();
            foreach (float width in new[] { 1700f, 640f })
            {
                m_Window.position = new Rect(60f, 60f, width, 760f);
                yield return SettleWindow();

                var results = new List<Probe>();
                probes[width] = results;

                m_Window.InjectedNoticesForTesting.Clear();
                m_Window.MaterialsTabForTesting.SetSceneRefreshPending(false);
                yield return Capture(width, "none", results);

                m_Window.MaterialsTabForTesting.SetSceneRefreshPending(true);
                yield return Capture(width, "scene-refresh-pending", results);

                m_Window.InjectedNoticesForTesting.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Error,
                    "Rendering switch did not complete at generation: a long failure line that has to wrap inside the panel.",
                    details: "line 1\nline 2\nline 3\nline 4\nline 5\nline 6\nline 7\nline 8"));
                yield return Capture(width, "error-with-details", results);

                for (int index = 0; index < 12; index++)
                {
                    m_Window.InjectedNoticesForTesting.Add(new OmniManagerNotice(
                        index % 2 == 0 ? OmniNoticeSeverity.Warning : OmniNoticeSeverity.Info,
                        "Notice " + index + " with enough text to wrap onto a second line in the notice panel.",
                        actionLabel: index == 3 ? "Action" : null,
                        action: index == 3 ? new Action(() => { }) : null));
                }

                yield return Capture(width, "many-notices", results);

                m_Window.InjectedNoticesForTesting.Clear();
                m_Window.MaterialsTabForTesting.SetSceneRefreshPending(false);
                yield return Capture(width, "none-again", results);

                Probe baseline = results[0];
                foreach (Probe probe in results)
                {
                    AssertSameRect(baseline.TabBar, probe.TabBar, $"tab bar @{width} {probe.Name}");
                    AssertSameRect(baseline.Grid, probe.Grid, $"grid @{width} {probe.Name}");
                }
            }

            // 狭い幅は通知パネルをヘッダの下へ積むので、タブバーは広い幅より下になる（配置の切替を観測できている）。
            Assert.That(
                probes[640f][0].TabBar.y,
                Is.GreaterThan(probes[1700f][0].TabBar.y + 40f),
                "narrow window stacks the notice panel under the header");
        }

        private IEnumerator OpenWindow(float width)
        {
            m_Window = ScriptableObject.CreateInstance<OmniManagerWindow>();
            m_Window.minSize = new Vector2(600f, 400f);
            m_Window.ShowUtility();
            m_Window.position = new Rect(60f, 60f, width, 760f);
            yield return SettleWindow();
        }

        /// <summary>共通操作が狭い幅でタブの下へ収まることを、実際のレイアウトで確かめます。</summary>
        [UnityTest]
        public IEnumerator ObserverCameraButton_WrapsBelowTabsInNarrowWindow()
        {
            yield return OpenWindow(1100f);
            yield return Repaint();
            Assert.That(m_Window.LastTabRectForTesting.width, Is.GreaterThan(0f));
            Assert.That(m_Window.ObserverCameraButtonRectForTesting.width, Is.GreaterThan(0f));
            Assert.That(m_Window.ObserverCameraButtonRectForTesting.xMin,
                Is.GreaterThanOrEqualTo(m_Window.LastTabRectForTesting.xMax));

            m_Window.position = new Rect(60f, 60f, 640f, 760f);
            yield return Repaint();
            Assert.That(m_Window.ObserverCameraButtonRectForTesting.yMin,
                Is.GreaterThanOrEqualTo(m_Window.LastTabRectForTesting.yMax));
            Assert.That(m_Window.ObserverCameraButtonRectForTesting.xMax,
                Is.LessThan(m_Window.position.width));
        }

        private IEnumerator RepaintTwice()
        {
            yield return Repaint();
        }

        /// <summary>Shadersタブ: 操作結果のLogが出入りしても、一覧の上端は動かない。</summary>
        [UnityTest]
        public IEnumerator ShadersTab_ListTopDoesNotMoveWhenLogAppears()
        {
            yield return OpenWindow(1100f);
            m_Window.SelectTabForTesting<ShadersTab>();
            ShadersTab tab = m_Window.TabForTesting<ShadersTab>();
            tab.ClearLogForTesting();
            yield return Repaint();
            Rect baseline = tab.ListRectForTesting;
            Assert.That(baseline.height, Is.GreaterThan(0f), "list was drawn");

            tab.AppendLogForTesting("first log line");
            tab.AppendLogForTesting("second log line");
            yield return Repaint();
            AssertSameTop(baseline, tab.ListRectForTesting, "shaders list with log");

            tab.ClearLogForTesting();
            yield return Repaint();
            AssertSameTop(baseline, tab.ListRectForTesting, "shaders list after clearing the log");
        }

        /// <summary>Scene BRGタブ: backendの説明や「実行できない理由」の出入りで、操作ボタンは動かない。</summary>
        [UnityTest]
        public IEnumerator SceneBrgTab_ActionButtonDoesNotMoveWithNotes()
        {
            yield return OpenWindow(1100f);
            m_Window.SelectTabForTesting<SceneBrgTab>();

            SceneBrgTab.BackendOverrideForTesting = Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy;
            SceneBrgTab.UnavailableReasonOverrideForTesting = string.Empty;
            yield return Repaint();
            Rect baseline = SceneBrgTab.ActionButtonRectForTesting;
            Assert.That(baseline.height, Is.GreaterThan(0f), "button was drawn");

            var states = new (string Name, Omni.BatchRendering.RadialSceneBatchBackendMode Backend, string Reason)[]
            {
                ("legacy + play-mode reason", Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy,
                    "Cannot run during Play Mode or compilation."),
                ("legacy + pending reason", Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy,
                    "A request is waiting for the next safe editor update."),
            };
            foreach (var state in states)
            {
                SceneBrgTab.BackendOverrideForTesting = state.Backend;
                SceneBrgTab.UnavailableReasonOverrideForTesting = state.Reason;
                yield return Repaint();
                AssertSameRect(baseline, SceneBrgTab.ActionButtonRectForTesting, "scene BRG button: " + state.Name);
            }

            // Legacy以外のbackend（説明が空になる側）でも同じ位置にあること。
            foreach (Omni.BatchRendering.RadialSceneBatchBackendMode other in
                (Omni.BatchRendering.RadialSceneBatchBackendMode[])Enum.GetValues(
                    typeof(Omni.BatchRendering.RadialSceneBatchBackendMode)))
            {
                if (other == Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy)
                {
                    continue;
                }

                SceneBrgTab.BackendOverrideForTesting = other;
                SceneBrgTab.UnavailableReasonOverrideForTesting = string.Empty;
                yield return Repaint();
                AssertSameRect(baseline, SceneBrgTab.ActionButtonRectForTesting, "scene BRG button: backend " + other);
            }
        }

        /// <summary>Bakeタブ: 状態枠が未ベイク/ベイク済みのどちらでも、その下のLogの位置は動かない。</summary>
        [UnityTest]
        public IEnumerator BakeTab_LogDoesNotMoveBetweenUnbakedAndBaked()
        {
            yield return OpenWindow(1100f);
            m_Window.SelectTabForTesting<BakeTab>();
            BakeTab tab = m_Window.TabForTesting<BakeTab>();
            Scene scene = SceneManager.GetActiveScene();

            tab.SetStatusForTesting(scene, null);
            tab.AppendLogForTesting("log line");
            yield return Repaint();
            Rect unbaked = tab.LogRectForTesting;
            Assert.That(unbaked.height, Is.GreaterThan(0f), "log was drawn");

            BakeData data = ScriptableObject.CreateInstance<BakeData>();
            m_Disposables.Add(data);
            GameObject holder = EditorUtility.CreateGameObjectWithHideFlags(
                "OmniLayoutProbeBake", HideFlags.HideAndDontSave, typeof(RadialBakeBinding));
            m_Disposables.Add(holder);
            holder.GetComponent<RadialBakeBinding>().SetData(data, Array.Empty<Renderer>());
            tab.SetStatusForTesting(scene, holder.GetComponent<RadialBakeBinding>());
            yield return Repaint();
            AssertSameRect(unbaked, tab.LogRectForTesting, "bake log: baked state");

            tab.SetStatusForTesting(scene, null);
            yield return Repaint();
            AssertSameRect(unbaked, tab.LogRectForTesting, "bake log: unbaked state again");
        }

        private static void AssertSameTop(Rect expected, Rect actual, string label)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(Tolerance), label + " x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(Tolerance), label + " y");
        }

        private IEnumerator SettleWindow()
        {
            for (int update = 0; update < 120; update++)
            {
                MaterialsTab materials = m_Window.MaterialsTabForTesting;
                if (!materials.ScopeRefreshPending && !materials.SceneRefreshPendingForTesting)
                {
                    break;
                }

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
                if (m_Window.RepaintCountForTesting >= before + 2)
                {
                    yield break;
                }
            }

            Assert.Fail("Omni Manager did not repaint (is the Editor in the background?)");
        }

        private IEnumerator Capture(float width, string name, List<Probe> results)
        {
            yield return Repaint();
            results.Add(new Probe(
                name, m_Window.TabBarRectForTesting, m_Window.MaterialsTabForTesting.GridRectForTesting));
        }

        private static void AssertSameRect(Rect expected, Rect actual, string label)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(Tolerance), label + " x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(Tolerance), label + " y");
            Assert.That(actual.width, Is.EqualTo(expected.width).Within(Tolerance), label + " width");
            Assert.That(actual.height, Is.EqualTo(expected.height).Within(Tolerance), label + " height");
        }
    }
}
