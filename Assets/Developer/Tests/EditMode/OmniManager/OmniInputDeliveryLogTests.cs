using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 入力到達ログ（pointer-log）を、偽のイベントで固定します。実 OS 入力・Scene View・Selection・Play は使いません。
    /// テスト専用の EditorWindow を一瞬開き、そのパネルへ合成イベントを送って、記録が入力を消費せず、filter と寿命と
    /// 購読の解除が仕様どおりであることを確かめます。実セッションが有効なときは、それを止めずにテストを失敗させます。
    /// </summary>
    [TestFixture]
    public sealed class OmniInputDeliveryLogTests
    {
        private const string SessionKey = OmniInputDeliveryRecorder.SessionStateKey;
        private const string EndKey = OmniInputDeliveryRecorder.EndStateKey;

        private bool m_SetUpCompleted;
        private string m_SavedSession;
        private string m_SavedEnd;
        private string m_StartedSession = string.Empty;
        private readonly List<DeliveryTestWindow> m_Windows = new List<DeliveryTestWindow>();

        [SetUp]
        public void SetUp()
        {
            // 他の実行の -VerifyDelivery が start と read の間にあるかもしれないので、有効なセッションは止めません。
            if (OmniInputDeliveryRecorder.IsActive)
            {
                Assert.Fail(
                    "An input delivery session is already active (for example another run's -VerifyDelivery). " +
                    "These tests never stop it; wait for it to finish (at most " +
                    OmniInputDeliveryRecorder.MaximumLifetimeSeconds + " s) and run them again.");
            }

            m_SavedSession = SessionState.GetString(SessionKey, string.Empty);
            m_SavedEnd = SessionState.GetString(EndKey, string.Empty);
            m_StartedSession = string.Empty;
            m_SetUpCompleted = true;
        }

        [TearDown]
        public void TearDown()
        {
            if (!m_SetUpCompleted)
            {
                return;
            }

            m_SetUpCompleted = false;
            if (m_StartedSession.Length > 0 &&
                string.Equals(OmniInputDeliveryRecorder.ActiveSession, m_StartedSession, StringComparison.Ordinal))
            {
                OmniInputDeliveryRecorder.Stop(m_StartedSession, out _);
            }

            try
            {
                foreach (DeliveryTestWindow window in m_Windows)
                {
                    if (window == null)
                    {
                        continue;
                    }

                    // 一度も表示していないウィンドウには親の HostView が無く、Close() は NullReferenceException に
                    // なるので、表示したものだけを閉じ、残りは直接破棄する。
                    if (window.Shown)
                    {
                        window.Close();
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(window);
                    }
                }
            }
            finally
            {
                // 片付けが失敗しても、壊れた参照と保存した状態を次のテストへ持ち越さない。
                m_Windows.Clear();
                SessionState.SetString(SessionKey, m_SavedSession);
                SessionState.SetString(EndKey, m_SavedEnd);
            }
        }

        private sealed class DeliveryTestWindow : EditorWindow
        {
            internal VisualElement Child;
            internal bool ChildReceivedDown;
            internal bool Shown;

            private void OnGUI()
            {
            }
        }

        private DeliveryTestWindow OpenWindow(string title, bool show = true)
        {
            var window = ScriptableObject.CreateInstance<DeliveryTestWindow>();
            m_Windows.Add(window);
            window.titleContent = new GUIContent(title);
            window.Child = new VisualElement { name = "delivery-child" };
            window.Child.style.flexGrow = 1;
            window.Child.RegisterCallback<PointerDownEvent>(_ => window.ChildReceivedDown = true);
            window.rootVisualElement.Add(window.Child);
            if (show)
            {
                window.ShowUtility();
                window.Shown = true;
            }

            return window;
        }

        private static string UniqueTitle()
        {
            return "OmniDeliveryTest-" + Guid.NewGuid().ToString("N");
        }

        private OmniInputDeliveryStartResult StartTracked(string filter)
        {
            OmniInputDeliveryStartResult start = OmniInputDeliveryRecorder.Start(filter);
            m_StartedSession = start.session;
            return start;
        }

        private static void SendPointer<T>(
            VisualElement target, Func<Event, T> create, EventType type, int button = 0)
            where T : EventBase
        {
            var systemEvent = new Event { type = type, button = button, mousePosition = new Vector2(10f, 10f) };
            using (T evt = create(systemEvent))
            {
                evt.target = target;
                target.SendEvent(evt);
            }
        }

        private static void SendDown(VisualElement target, int button = 0)
        {
            SendPointer<PointerDownEvent>(target, PointerDownEvent.GetPooled, EventType.MouseDown, button);
        }

        private static void SendUp(VisualElement target, int button = 0)
        {
            SendPointer<PointerUpEvent>(target, PointerUpEvent.GetPooled, EventType.MouseUp, button);
        }

        private static int CountKind(OmniInputDeliveryReadResult read, string kind)
        {
            return read.events.Count(record => record.kind == kind);
        }

        // ---------------- 純粋なデータとバッファ ----------------

        [Test]
        public void Log_OverflowKeepsNewestAndCountsDropped()
        {
            var log = new OmniInputDeliveryLog(3);
            for (int index = 1; index <= 5; index++)
            {
                log.Add(new OmniInputDeliveryRecord { utcTicks = index * 10, kind = "Down" });
            }

            OmniInputDeliveryRecord[] items = log.ToArray();
            Assert.That(items.Select(record => record.utcTicks), Is.EqualTo(new long[] { 30, 40, 50 }));
            Assert.That(items.Select(record => record.sequence), Is.EqualTo(new long[] { 3, 4, 5 }));
            Assert.That(log.Count, Is.EqualTo(3));
            Assert.That(log.Dropped, Is.EqualTo(2));
            Assert.That(log.TotalRecorded, Is.EqualTo(5));
        }

        [Test]
        public void Log_CountSinceUsesUtcTicksInclusively()
        {
            var log = new OmniInputDeliveryLog(8);
            foreach (long ticks in new long[] { 100, 200, 300 })
            {
                log.Add(new OmniInputDeliveryRecord { utcTicks = ticks });
            }

            Assert.That(log.CountSince(0), Is.EqualTo(3));
            Assert.That(log.CountSince(200), Is.EqualTo(2));
            Assert.That(log.CountSince(201), Is.EqualTo(1));
            Assert.That(log.CountSince(301), Is.EqualTo(0));
        }

        [Test]
        public void Log_RejectsNonPositiveCapacity()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new OmniInputDeliveryLog(0));
        }

        [TestCase("", "", "", "", OmniInputDeliverySessionState.Inactive)]
        [TestCase("", "aa", "aa", "", OmniInputDeliverySessionState.Active)]
        [TestCase("aa", "aa", "aa", "", OmniInputDeliverySessionState.Active)]
        [TestCase("bb", "aa", "aa", "", OmniInputDeliverySessionState.Mismatch)]
        [TestCase("aa", "", "aa", "AssemblyReload", OmniInputDeliverySessionState.Interrupted)]
        [TestCase("", "", "aa", "AssemblyReload", OmniInputDeliverySessionState.Interrupted)]
        [TestCase("aa", "", "aa", "Expired", OmniInputDeliverySessionState.Expired)]
        [TestCase("bb", "", "aa", "Expired", OmniInputDeliverySessionState.Inactive)]
        [TestCase("aa", "", "aa", "", OmniInputDeliverySessionState.Inactive)]
        [TestCase("aa", "", "", "", OmniInputDeliverySessionState.Inactive)]
        public void ClassifySession_CoversAllStates(
            string requested,
            string active,
            string persisted,
            string end,
            OmniInputDeliverySessionState expected)
        {
            Assert.That(
                OmniInputDeliveryRecorder.ClassifySession(requested, active, persisted, end),
                Is.EqualTo(expected));
        }

        [TestCase("SceneView", "SceneView", "Scene", true)]
        [TestCase("SceneView", "GameView", "Game", false)]
        [TestCase("scene", "SceneView", "Scene", true)]
        [TestCase("SCENE", "GameView", "Scene", true)]
        [TestCase("sceneview", "SceneView", "Scene", false)]
        [TestCase("", "GameView", "Game", true)]
        [TestCase(null, "GameView", "Game", true)]
        public void MatchesFilter_TypeNameExactOrTitleContainsIgnoringCase(
            string filter, string typeName, string title, bool expected)
        {
            Assert.That(OmniInputDeliveryRecorder.MatchesFilter(filter, typeName, title), Is.EqualTo(expected));
        }

        [Test]
        public void TryValidateFilter_RejectsLongControlAndPipe()
        {
            Assert.That(OmniInputDeliveryRecorder.TryValidateFilter("SceneView", out _), Is.True);
            Assert.That(OmniInputDeliveryRecorder.TryValidateFilter(string.Empty, out _), Is.True);
            Assert.That(OmniInputDeliveryRecorder.TryValidateFilter(new string('a', 64), out _), Is.True);
            Assert.That(OmniInputDeliveryRecorder.TryValidateFilter(new string('a', 65), out _), Is.False);
            Assert.That(OmniInputDeliveryRecorder.TryValidateFilter("a|b", out _), Is.False);
            Assert.That(OmniInputDeliveryRecorder.TryValidateFilter("a\nb", out _), Is.False);
            Assert.That(OmniInputDeliveryRecorder.TryValidateFilter("a\u007Fb", out _), Is.False);
            Assert.Throws<ArgumentException>(() => OmniInputDeliveryRecorder.Start("a|b"));
        }

        [Test]
        public void Expectations_ParseAndMatchOnlyTheRequestedOperation()
        {
            Assert.That(
                OmniInputDeliveryExpectation.TryParse(
                    "Down:0,KeyDown:W", out OmniInputDeliveryExpectation[] parsed, out _),
                Is.True);
            Assert.That(parsed.Length, Is.EqualTo(2));
            var leftDown = new OmniInputDeliveryRecord { kind = "Down", button = 0, keyCode = "None" };
            var rightDown = new OmniInputDeliveryRecord { kind = "Down", button = 1, keyCode = "None" };
            var wDown = new OmniInputDeliveryRecord { kind = "KeyDown", button = -1, keyCode = "W" };
            var ctrlDown = new OmniInputDeliveryRecord { kind = "KeyDown", button = -1, keyCode = "LeftControl" };
            Assert.That(OmniInputDeliveryExpectation.MatchesAny(leftDown, parsed), Is.True);
            Assert.That(OmniInputDeliveryExpectation.MatchesAny(wDown, parsed), Is.True);
            Assert.That(OmniInputDeliveryExpectation.MatchesAny(rightDown, parsed), Is.False);
            // 修飾キーだけが届いた場合は、クリックの期待を満たさない。
            Assert.That(OmniInputDeliveryExpectation.MatchesAny(ctrlDown, parsed), Is.False);
            Assert.That(OmniInputDeliveryExpectation.MatchesAny(ctrlDown, Array.Empty<OmniInputDeliveryExpectation>()), Is.True);

            OmniInputDeliveryExpectation.TryParse("Wheel:-", out parsed, out _);
            Assert.That(
                OmniInputDeliveryExpectation.MatchesAny(new OmniInputDeliveryRecord { kind = "Wheel" }, parsed),
                Is.True);
            OmniInputDeliveryExpectation.TryParse("KeyDown:w", out parsed, out _);
            Assert.That(OmniInputDeliveryExpectation.MatchesAny(wDown, parsed), Is.True);
        }

        [TestCase("Down")]
        [TestCase("Down:")]
        [TestCase(":0")]
        [TestCase("Hover:0")]
        [TestCase("Down:0:1")]
        [TestCase("Down:01234567890123456")]
        [TestCase("Down:a b")]
        [TestCase("Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0")]
        public void Expectations_RejectInvalidText(string text)
        {
            Assert.That(OmniInputDeliveryExpectation.TryParse(text, out _, out string error), Is.False);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void TryCreateImguiRecord_UsesRawTypeAndDoesNotModifyTheEvent()
        {
            var fresh = new Event { type = EventType.MouseDown, button = 1, mousePosition = new Vector2(5f, 6f) };
            Assert.That(
                OmniInputDeliveryRecorder.TryCreateImguiRecord(
                    fresh, "SceneView", "Scene", new Vector2(50f, 60f), out OmniInputDeliveryRecord record),
                Is.True);
            Assert.That(fresh.type, Is.EqualTo(EventType.MouseDown));
            Assert.That(record.kind, Is.EqualTo("Down"));
            Assert.That(record.button, Is.EqualTo(1));
            Assert.That(record.alreadyUsed, Is.False);
            Assert.That(record.source, Is.EqualTo("SceneViewImgui"));
            Assert.That(record.screenX, Is.EqualTo(50f));

            // Unity 6000.6.4f1 では Event.Use() が type と rawType の両方を Used に変える（合成 Event、
            // EditorWindow.SendEvent、Scene View の beforeSceneGui で先の購読者が Use した場合で観測）。
            // Use 済みのイベントは IMGUI の経路では記録せず、イベントも書き換えない。rawType の前提が
            // Unity の更新で変わったら、ここで気づけるように先に確かめる。
            var used = new Event { type = EventType.MouseDown, button = 0 };
            used.Use();
            Assert.That(used.type, Is.EqualTo(EventType.Used));
            Assert.That(used.rawType, Is.EqualTo(EventType.Used));
            Assert.That(
                OmniInputDeliveryRecorder.TryCreateImguiRecord(
                    used, "SceneView", "Scene", Vector2.zero, out record),
                Is.False);
            Assert.That(used.type, Is.EqualTo(EventType.Used));

            var key = new Event { type = EventType.KeyDown, keyCode = KeyCode.W };
            Assert.That(
                OmniInputDeliveryRecorder.TryCreateImguiRecord(
                    key, "SceneView", "Scene", Vector2.zero, out record),
                Is.True);
            Assert.That(record.kind, Is.EqualTo("KeyDown"));
            Assert.That(record.keyCode, Is.EqualTo("W"));
            Assert.That(record.button, Is.EqualTo(-1));

            foreach (EventType ignored in new[] { EventType.MouseMove, EventType.Layout, EventType.Repaint })
            {
                var other = new Event { type = ignored };
                Assert.That(
                    OmniInputDeliveryRecorder.TryCreateImguiRecord(
                        other, "SceneView", "Scene", Vector2.zero, out _),
                    Is.False,
                    ignored.ToString());
            }
        }

        // ---------------- Editor のパネルと寿命 ----------------

        [Test]
        public void Start_RecordsPointerDownOnOwnWindowWithoutConsuming()
        {
            string title = UniqueTitle();
            DeliveryTestWindow window = OpenWindow(title);
            OmniInputDeliveryStartResult start = StartTracked(title);
            Assert.That(start.observation.IsPassed, Is.True, start.observation.detail);
            Assert.That(start.session, Does.Match("^[0-9a-f]{32}$"));
            Assert.That(start.subscribedRects.Length, Is.GreaterThan(0));

            try
            {
                SendDown(window.Child);
            }
            finally
            {
                SendUp(window.Child);
            }

            Assert.That(window.ChildReceivedDown, Is.True, "recording must not consume the event");
            OmniInputDeliveryReadResult read = OmniInputDeliveryRecorder.Read(start.session, 0, string.Empty, false, 0);
            Assert.That(CountKind(read, "Down"), Is.EqualTo(1));
            OmniInputDeliveryRecord down = read.events.First(record => record.kind == "Down");
            Assert.That(down.windowTitle, Is.EqualTo(title));
            Assert.That(down.windowType, Is.EqualTo(nameof(DeliveryTestWindow)));
            Assert.That(down.matchedFilter, Is.True);
            Assert.That(down.source, Is.EqualTo("UIToolkit"));
            Assert.That(read.observation.IsPassed, Is.True, read.observation.detail);

            Assert.That(OmniInputDeliveryRecorder.Stop(start.session, out _), Is.True);
            window.ChildReceivedDown = false;
            try
            {
                SendDown(window.Child);
            }
            finally
            {
                SendUp(window.Child);
            }

            Assert.That(window.ChildReceivedDown, Is.True);
            OmniInputDeliveryStartResult second = StartTracked(title);
            OmniInputDeliveryReadResult after = OmniInputDeliveryRecorder.Read(second.session, 0, string.Empty, false, 0);
            Assert.That(after.eventsSince, Is.EqualTo(0), "events after Stop must not be recorded");
        }

        [Test]
        public void Start_FilterExcludesOtherWindow()
        {
            string targetTitle = UniqueTitle();
            string otherTitle = UniqueTitle();
            OpenWindow(targetTitle);
            DeliveryTestWindow other = OpenWindow(otherTitle);
            OmniInputDeliveryStartResult start = StartTracked(targetTitle);
            Assert.That(start.observation.IsPassed, Is.True, start.observation.detail);
            try
            {
                SendDown(other.Child);
            }
            finally
            {
                SendUp(other.Child);
            }

            OmniInputDeliveryReadResult read = OmniInputDeliveryRecorder.Read(start.session, 0, "Down:0", false, 0);
            Assert.That(read.matchingSince, Is.EqualTo(0));
            Assert.That(read.observation.GetReasons(), Contains.Item(OmniObservationReason.InputNotDelivered));
        }

        [Test]
        public void Start_FailsWhenNoMatchingWindowHasAPanel()
        {
            string title = UniqueTitle();
            OpenWindow(title, show: false);
            OmniInputDeliveryStartResult start = OmniInputDeliveryRecorder.Start(title);
            m_StartedSession = start.session;
            Assert.That(start.session, Is.Empty);
            Assert.That(start.observation.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(start.observation.GetReasons(), Is.Empty);
            Assert.That(OmniInputDeliveryRecorder.IsActive, Is.False);
            Assert.That(OmniInputDeliveryRecorder.AreHooksRegistered, Is.False);
            Assert.That(OmniInputDeliveryRecorder.SubscribedPanelCount, Is.EqualTo(0));
        }

        [Test]
        public void Lifecycle_NoHooksWhenInactive()
        {
            Assert.That(OmniInputDeliveryRecorder.SubscribedPanelCount, Is.EqualTo(0));
            Assert.That(OmniInputDeliveryRecorder.AreHooksRegistered, Is.False);

            string title = UniqueTitle();
            OpenWindow(title);
            OmniInputDeliveryStartResult start = StartTracked(title);
            Assert.That(OmniInputDeliveryRecorder.IsActive, Is.True);
            Assert.That(OmniInputDeliveryRecorder.AreHooksRegistered, Is.True);
            Assert.That(OmniInputDeliveryRecorder.SubscribedPanelCount, Is.GreaterThan(0));

            Assert.That(OmniInputDeliveryRecorder.Stop(start.session, out _), Is.True);
            Assert.That(OmniInputDeliveryRecorder.Stop(start.session, out _), Is.True);
            Assert.That(OmniInputDeliveryRecorder.IsActive, Is.False);
            Assert.That(OmniInputDeliveryRecorder.AreHooksRegistered, Is.False);
            Assert.That(OmniInputDeliveryRecorder.SubscribedPanelCount, Is.EqualTo(0));
            Assert.That(SessionState.GetString(SessionKey, string.Empty), Is.Empty);
        }

        [Test]
        public void Start_WhileActive_IsUnavailableObservationAlreadyRunning()
        {
            string title = UniqueTitle();
            OpenWindow(title);
            OmniInputDeliveryStartResult first = StartTracked(title);
            OmniInputDeliveryStartResult second = OmniInputDeliveryRecorder.Start(title);
            Assert.That(second.session, Is.Empty);
            Assert.That(second.observation.Outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(
                second.observation.GetReasons(),
                Is.EqualTo(new[] { OmniObservationReason.ObservationAlreadyRunning }));
            Assert.That(OmniInputDeliveryRecorder.ActiveSession, Is.EqualTo(first.session));
        }

        [Test]
        public void Stop_NeverStopsAnotherSession()
        {
            string title = UniqueTitle();
            OpenWindow(title);
            OmniInputDeliveryStartResult start = StartTracked(title);
            Assert.That(OmniInputDeliveryRecorder.Stop(string.Empty, out string detail), Is.False);
            Assert.That(detail, Does.Contain("session id required"));
            Assert.That(OmniInputDeliveryRecorder.Stop(new string('0', 32), out detail), Is.False);
            Assert.That(OmniInputDeliveryRecorder.ActiveSession, Is.EqualTo(start.session));
            Assert.That(OmniInputDeliveryRecorder.Stop(start.session, out _), Is.True);
        }

        [Test]
        public void Read_WithoutEvents_IsUnavailableInputNotDelivered()
        {
            string title = UniqueTitle();
            OpenWindow(title);
            OmniInputDeliveryStartResult start = StartTracked(title);
            OmniInputDeliveryReadResult read = OmniInputDeliveryRecorder.Read(
                start.session, DateTime.UtcNow.Ticks, string.Empty, false, 0);
            Assert.That(read.state, Is.EqualTo(nameof(OmniInputDeliverySessionState.Active)));
            Assert.That(read.observation.Outcome, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(
                read.observation.GetReasons(),
                Is.EqualTo(new[] { OmniObservationReason.InputNotDelivered }));
        }

        [Test]
        public void Read_ExpectationSelectsTheOperationAndOtherRequestsMakeItUnavailable()
        {
            string title = UniqueTitle();
            DeliveryTestWindow window = OpenWindow(title);
            OmniInputDeliveryStartResult start = StartTracked(title);
            try
            {
                SendDown(window.Child, 0);
            }
            finally
            {
                SendUp(window.Child, 0);
            }

            Assert.That(
                OmniInputDeliveryRecorder.Read(start.session, 0, "Down:0", false, 0).observation.IsPassed,
                Is.True);
            OmniInputDeliveryReadResult rightButton = OmniInputDeliveryRecorder.Read(
                start.session, 0, "Down:1", false, 0);
            Assert.That(
                rightButton.observation.GetReasons(),
                Is.EqualTo(new[] { OmniObservationReason.InputNotDelivered }));
            OmniInputDeliveryReadResult concurrent = OmniInputDeliveryRecorder.Read(
                start.session, 0, "Down:0", false, 2);
            Assert.That(
                concurrent.observation.GetReasons(),
                Is.EqualTo(new[] { OmniObservationReason.ConcurrentAutomationRequest }));
            OmniInputDeliveryReadResult testRun = OmniInputDeliveryRecorder.Read(
                start.session, 0, "Down:0", true, 0);
            Assert.That(
                testRun.observation.GetReasons(),
                Is.EqualTo(new[] { OmniObservationReason.TestRunActive }));
            OmniInputDeliveryReadResult invalid = OmniInputDeliveryRecorder.Read(
                start.session, 0, "Hover:0", false, 0);
            Assert.That(invalid.observation.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(invalid.observation.GetReasons(), Is.Empty);
        }

        [Test]
        public void Read_UnknownOrStoppedSession_IsFailedWithoutReasons()
        {
            string title = UniqueTitle();
            OpenWindow(title);
            OmniInputDeliveryStartResult start = StartTracked(title);
            Assert.That(OmniInputDeliveryRecorder.Stop(start.session, out _), Is.True);
            OmniInputDeliveryReadResult stopped = OmniInputDeliveryRecorder.Read(
                start.session, 0, string.Empty, false, 0);
            Assert.That(stopped.state, Is.EqualTo(nameof(OmniInputDeliverySessionState.Inactive)));
            Assert.That(stopped.observation.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(stopped.observation.GetReasons(), Is.Empty);

            OmniInputDeliveryStartResult second = StartTracked(title);
            OmniInputDeliveryReadResult mismatch = OmniInputDeliveryRecorder.Read(
                new string('f', 32), 0, string.Empty, false, 0);
            Assert.That(mismatch.state, Is.EqualTo(nameof(OmniInputDeliverySessionState.Mismatch)));
            Assert.That(mismatch.observation.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
            Assert.That(OmniInputDeliveryRecorder.ActiveSession, Is.EqualTo(second.session));
        }

        [Test]
        public void Read_ReportsInterruptedAndExpiredFromTheRecordedEnd()
        {
            SessionState.SetString(SessionKey, new string('a', 32));
            SessionState.SetString(EndKey, "AssemblyReload");
            OmniInputDeliveryReadResult interrupted = OmniInputDeliveryRecorder.Read(
                new string('a', 32), 0, string.Empty, false, 0);
            Assert.That(interrupted.state, Is.EqualTo(nameof(OmniInputDeliverySessionState.Interrupted)));
            Assert.That(
                interrupted.observation.GetReasons(),
                Is.EqualTo(new[] { OmniObservationReason.AssemblyReloadInterrupted }));

            SessionState.SetString(EndKey, "Expired");
            OmniInputDeliveryReadResult expired = OmniInputDeliveryRecorder.Read(
                new string('a', 32), 0, string.Empty, false, 0);
            Assert.That(expired.state, Is.EqualTo(nameof(OmniInputDeliverySessionState.Expired)));
            Assert.That(expired.observation.Outcome, Is.EqualTo(OmniObservationOutcome.Failed));
        }

        // ---------------- 自動化コマンド ----------------

        private static Type AutomationType()
        {
            Type type = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
                .Select(assembly => assembly.GetType("OmniOpenEditorAutomation", false))
                .FirstOrDefault(candidate => candidate != null);
            Assert.That(type, Is.Not.Null);
            return type;
        }

        private static MethodInfo AutomationMethod(string name)
        {
            MethodInfo method = AutomationType().GetMethod(
                name, BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, name);
            return method;
        }

        private static bool TryParseCommand(
            string command, out string verb, out string filter, out string session, out long since,
            out string expectations)
        {
            object[] args = { command, null, null, null, 0L, null, null };
            bool ok = (bool)AutomationMethod("TryParsePointerLogCommand").Invoke(null, args);
            verb = (string)args[1];
            filter = (string)args[2];
            session = (string)args[3];
            since = (long)args[4];
            expectations = (string)args[5];
            return ok;
        }

        private const string Hex = "0123456789abcdef0123456789abcdef";

        [TestCase("pointer-log-start", "start", "", "", 0L, "")]
        [TestCase("pointer-log-start:SceneView", "start", "SceneView", "", 0L, "")]
        [TestCase("pointer-log-read", "read", "", "", 0L, "")]
        [TestCase("pointer-log-read:" + Hex, "read", "", Hex, 0L, "")]
        [TestCase("pointer-log-read:" + Hex + "|638000000000000000", "read", "", Hex, 638000000000000000L, "")]
        [TestCase("pointer-log-read:" + Hex + "|1|Down:0,KeyDown:W", "read", "", Hex, 1L, "Down:0,KeyDown:W")]
        [TestCase("pointer-log-stop", "stop", "", "", 0L, "")]
        [TestCase("pointer-log-stop:" + Hex, "stop", "", Hex, 0L, "")]
        public void AutomationParser_AcceptsTheGrammar(
            string command, string verb, string filter, string session, long since, string expectations)
        {
            Assert.That(
                TryParseCommand(command, out string v, out string f, out string s, out long t, out string e),
                Is.True);
            Assert.That(v, Is.EqualTo(verb));
            Assert.That(f, Is.EqualTo(filter));
            Assert.That(s, Is.EqualTo(session));
            Assert.That(t, Is.EqualTo(since));
            Assert.That(e, Is.EqualTo(expectations));
        }

        [TestCase("pointer-log-start:")]
        [TestCase("pointer-log-start:a|b")]
        [TestCase("pointer-log-start:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
        [TestCase("pointer-log-read:XYZ")]
        [TestCase("pointer-log-read:0123456789ABCDEF0123456789ABCDEF")]
        [TestCase("pointer-log-read:" + Hex + "|12345678901234567890")]
        [TestCase("pointer-log-read:" + Hex + "|9999999999999999999")]
        [TestCase("pointer-log-read:" + Hex + "|-1")]
        [TestCase("pointer-log-read:" + Hex + "|1|Down")]
        [TestCase("pointer-log-read:" + Hex + "|1|Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0")]
        [TestCase("pointer-log-stop:")]
        [TestCase("pointer-log-stop:" + Hex + "x")]
        [TestCase("pointer-log-startx")]
        [TestCase("refresh")]
        public void AutomationParser_RejectsInvalidCommands(string command)
        {
            Assert.That(
                TryParseCommand(command, out _, out _, out _, out _, out _),
                Is.False,
                command);
        }

        [TestCase("pointer-log-read", true)]
        [TestCase("pointer-log-read:" + Hex, true)]
        [TestCase("pointer-log-stop:" + Hex, true)]
        [TestCase("pointer-log-start", false)]
        [TestCase("pointer-log-start:SceneView", false)]
        public void PendingRefresh_AnswersOnlyReadAndStopWithTheirOwnResponse(string command, bool expected)
        {
            Assert.That(
                (bool)AutomationMethod("IsPendingRefreshDiagnosticCommand").Invoke(null, new object[] { command }),
                Is.EqualTo(expected));
        }

        [Test]
        public void AutomationResponse_StartReadStopCarryAMarkerThatAgreesWithTheJson()
        {
            string title = UniqueTitle();
            OpenWindow(title);
            MethodInfo build = AutomationMethod("BuildPointerLogResponse");

            object[] startArgs = { "pointer-log-start:" + title, null };
            string startBody = (string)build.Invoke(null, startArgs);
            Assert.That((bool)startArgs[1], Is.True, startBody);
            string[] startLines = startBody.Split(new[] { '\n' }, 2);
            Assert.That(
                OmniObservationReport.TryParseMarkerLine(startLines[0], out OmniObservationOutcome startOutcome, out _),
                Is.True,
                startBody);
            Assert.That(startOutcome, Is.EqualTo(OmniObservationOutcome.Passed));
            OmniInputDeliveryStartResult start = JsonUtility.FromJson<OmniInputDeliveryStartResult>(startLines[1]);
            m_StartedSession = start.session;
            Assert.That(start.session, Does.Match("^[0-9a-f]{32}$"));

            object[] readArgs = { "pointer-log-read:" + start.session + "|" + DateTime.UtcNow.Ticks, null };
            string readBody = (string)build.Invoke(null, readArgs);
            string[] readLines = readBody.Split(new[] { '\n' }, 2);
            Assert.That(
                OmniObservationReport.TryParseMarkerLine(
                    readLines[0], out OmniObservationOutcome markerOutcome, out string[] markerReasons),
                Is.True,
                "a read response must start with the observation marker: " + readBody);
            OmniInputDeliveryReadResult read = JsonUtility.FromJson<OmniInputDeliveryReadResult>(readLines[1]);
            Assert.That(markerOutcome, Is.EqualTo(read.observation.Outcome));
            Assert.That(markerReasons, Is.EqualTo(read.observation.reasons));
            Assert.That(markerOutcome, Is.Not.EqualTo(OmniObservationOutcome.Passed), "no input was sent");
            Assert.That((bool)readArgs[1], Is.False);

            object[] stopArgs = { "pointer-log-stop:" + start.session, null };
            string stopBody = (string)build.Invoke(null, stopArgs);
            Assert.That((bool)stopArgs[1], Is.True, stopBody);
            Assert.That(OmniInputDeliveryRecorder.IsActive, Is.False);

            object[] badArgs = { "pointer-log-read:XYZ", null };
            string badBody = (string)build.Invoke(null, badArgs);
            Assert.That((bool)badArgs[1], Is.False);
            Assert.That(badBody, Does.Not.StartWith(OmniObservationReport.MarkerPrefix));
        }
    }
}
