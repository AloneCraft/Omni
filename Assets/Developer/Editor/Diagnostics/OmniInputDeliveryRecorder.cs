using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 実入力が Unity に届いたかを、読み取り専用で記録します。開いている EditorWindow のパネルの visualTree に
    /// TrickleDown で、Scene View には <see cref="SceneView.beforeSceneGui"/> で登録します。イベントを消費も変更もせず
    /// （Use、StopPropagation、PreventDefault、フォーカスや hotControl の変更をしません）、購読は
    /// <see cref="Start"/> から <see cref="Stop"/> までだけです。非アクティブな間にコストはありません。
    /// </summary>
    /// <remarks>
    /// ホバー移動は記録しません（カーソルが乗っただけで「届いた」と数えないため）。記録は Unity のどこかへ届いたことを示し、
    /// 目的の要素へ届いたことや、Overlay に覆われていないことは示しません。
    /// </remarks>
    public static class OmniInputDeliveryRecorder
    {
        /// <summary>リングバッファの容量です。</summary>
        public const int Capacity = 512;

        /// <summary>
        /// 開始からの寿命の上限（秒）です。外部ランナーが止まって <see cref="Stop"/> を送れなかったときに、
        /// 購読が残り続けるのを防ぎます。
        /// </summary>
        public const double MaximumLifetimeSeconds = 300.0;

        public const int MaximumFilterLength = 64;
        public const string StartObserverName = "pointer-log-start";
        public const string ReadObserverName = "pointer-log-read";

        internal const string SessionStateKey = "Omni.InputDelivery.Session";
        internal const string EndStateKey = "Omni.InputDelivery.End";

        private const string EndAssemblyReload = "AssemblyReload";
        private const string EndExpired = "Expired";
        private const double RescanIntervalSeconds = 0.5;
        private const string UnknownWindow = "<unknown>";

        private sealed class PanelSubscription
        {
            internal PanelSubscription(VisualElement tree)
            {
                Tree = tree;
            }

            internal VisualElement Tree { get; }

            internal List<EditorWindow> Windows { get; } = new List<EditorWindow>();
        }

        private static readonly EventCallback<PointerDownEvent> s_OnPointerDown = evt =>
            RecordPointer(evt, "Down", evt.button, evt.position, evt.modifiers);

        private static readonly EventCallback<PointerUpEvent> s_OnPointerUp = evt =>
            RecordPointer(evt, "Up", evt.button, evt.position, evt.modifiers);

        private static readonly EventCallback<PointerMoveEvent> s_OnPointerMove = evt =>
        {
            if (evt.pressedButtons != 0)
            {
                RecordPointer(evt, "Drag", LowestSetBit(evt.pressedButtons), evt.position, evt.modifiers);
            }
        };

        private static readonly EventCallback<ClickEvent> s_OnClick = evt =>
            RecordPointer(evt, "Click", evt.button, evt.position, evt.modifiers);

        private static readonly EventCallback<WheelEvent> s_OnWheel = evt =>
            RecordPointer(evt, "Wheel", -1, evt.mousePosition, evt.modifiers);

        private static readonly EventCallback<KeyDownEvent> s_OnKeyDown = evt =>
            RecordKey(evt, "KeyDown", evt.keyCode, evt.modifiers);

        private static readonly EventCallback<KeyUpEvent> s_OnKeyUp = evt =>
            RecordKey(evt, "KeyUp", evt.keyCode, evt.modifiers);

        private static readonly Dictionary<IPanel, PanelSubscription> s_Panels =
            new Dictionary<IPanel, PanelSubscription>();

        private static string s_Session = string.Empty;
        private static string s_Filter = string.Empty;
        private static long s_StartedUtcTicks;
        private static double s_StartedEditorTime;
        private static double s_NextRescan;
        private static bool s_HooksRegistered;
        private static OmniInputDeliveryLog s_Log;

        /// <summary>セッションが有効（購読中）なら true です。</summary>
        public static bool IsActive => s_Log != null;

        /// <summary>有効なセッションの ID（32 桁の小文字 16 進）です。非アクティブなら空文字です。</summary>
        public static string ActiveSession => s_Session;

        internal static int SubscribedPanelCount => s_Panels.Count;

        internal static bool AreHooksRegistered => s_HooksRegistered;

        /// <summary>
        /// 記録を始めます。既に有効なセッションがあれば他人のセッションを奪わず、Unavailable
        /// （<see cref="OmniObservationReason.ObservationAlreadyRunning"/>）です。購読したパネルが 0 のときは、
        /// 後の読み取りが必ず 0 件になるので、理由なしの Failed です。
        /// </summary>
        /// <param name="windowFilter">
        /// EditorWindow の型名との完全一致、または題に含まれる文字列（大文字小文字を区別しない）です。空なら全ウィンドウです。
        /// </param>
        /// <exception cref="ArgumentException">filter が長すぎる、または制御文字や '|' を含む場合。</exception>
        public static OmniInputDeliveryStartResult Start(string windowFilter)
        {
            string filter = windowFilter ?? string.Empty;
            if (!TryValidateFilter(filter, out string filterError))
            {
                throw new ArgumentException(filterError, nameof(windowFilter));
            }

            var result = new OmniInputDeliveryStartResult
            {
                filter = filter.Length == 0 ? "*" : filter,
            };
            if (s_Log != null)
            {
                result.observation = OmniObservationReport.Create(
                    StartObserverName,
                    OmniObservationOutcome.Unavailable,
                    new[] { OmniObservationReason.ObservationAlreadyRunning },
                    "an input delivery session is already active; it is never taken over");
                return result;
            }

            s_Session = Guid.NewGuid().ToString("N");
            s_Filter = filter;
            s_StartedUtcTicks = DateTime.UtcNow.Ticks;
            s_StartedEditorTime = EditorApplication.timeSinceStartup;
            s_NextRescan = s_StartedEditorTime + RescanIntervalSeconds;
            s_Log = new OmniInputDeliveryLog(Capacity);
            SessionState.SetString(SessionStateKey, s_Session);
            SessionState.SetString(EndStateKey, string.Empty);
            RegisterHooks();
            Rescan();
            if (s_Panels.Count == 0)
            {
                Teardown();
                SessionState.SetString(SessionStateKey, string.Empty);
                result.observation = OmniObservationReport.Create(
                    StartObserverName,
                    OmniObservationOutcome.Failed,
                    null,
                    "no open EditorWindow with a panel matches the filter '" + result.filter + "'");
                return result;
            }

            result.session = s_Session;
            result.startedUtcTicks = s_StartedUtcTicks;
            result.subscribedWindows = DescribeSubscribedWindows();
            result.subscribedRects = DescribeSubscribedRects();
            result.pixelsPerPoint = EditorGUIUtility.pixelsPerPoint;
            result.mainWindowRect = ToPixelRect(EditorGUIUtility.GetMainWindowPosition());
            result.observation = OmniObservationReport.Create(
                StartObserverName,
                OmniObservationOutcome.Passed,
                null,
                "subscribedPanels=" + s_Panels.Count.ToString(CultureInfo.InvariantCulture));
            return result;
        }

        /// <summary>
        /// 記録を読みます（同期。記録は消しません）。<paramref name="sinceUtcTicks"/> 以降で、filter と
        /// <paramref name="expectations"/> に一致するイベントの数を、<see cref="OmniObservationPreconditions.EvaluateInputDelivery"/>
        /// で判定して <see cref="OmniInputDeliveryReadResult.observation"/> に入れます。
        /// </summary>
        /// <param name="requestedSession">読むセッションの ID です。空なら現在のセッションです。</param>
        /// <param name="sinceUtcTicks">入力の直前の時刻（<see cref="DateTime.UtcNow"/> の Ticks）です。0 なら全件です。</param>
        /// <param name="expectations">カンマ区切りの <c>Kind:arg</c> です。空なら種類を問いません。</param>
        /// <param name="testRunDuringSession">セッションの間にテスト実行が進行していました。</param>
        /// <param name="otherAutomationRequestsDuringSession">セッションの間に受理された、他の自動化の要求の数です。</param>
        public static OmniInputDeliveryReadResult Read(
            string requestedSession,
            long sinceUtcTicks,
            string expectations,
            bool testRunDuringSession,
            int otherAutomationRequestsDuringSession)
        {
            string requested = requestedSession ?? string.Empty;
            OmniInputDeliverySessionState state = ClassifySession(
                requested,
                s_Session,
                SessionState.GetString(SessionStateKey, string.Empty),
                SessionState.GetString(EndStateKey, string.Empty));
            var result = new OmniInputDeliveryReadResult
            {
                session = state == OmniInputDeliverySessionState.Active ? s_Session : requested,
                state = state.ToString(),
                filter = state == OmniInputDeliverySessionState.Active && s_Filter.Length > 0 ? s_Filter : "*",
                expectations = expectations ?? string.Empty,
                sinceUtcTicks = sinceUtcTicks,
                capacity = Capacity,
                testRunDuringSession = testRunDuringSession,
                otherAutomationRequestsDuringSession = otherAutomationRequestsDuringSession,
                focusedWindow = Describe(EditorWindow.focusedWindow),
            };
            if (!OmniInputDeliveryExpectation.TryParse(
                    expectations, out OmniInputDeliveryExpectation[] parsed, out string parseError))
            {
                result.observation = OmniObservationReport.Create(
                    ReadObserverName, OmniObservationOutcome.Failed, null, "invalid expectations: " + parseError);
                return result;
            }

            var evidence = new OmniInputDeliveryEvidence
            {
                testRunDuringSession = testRunDuringSession,
                otherAutomationRequestsDuringSession = Math.Max(0, otherAutomationRequestsDuringSession),
            };
            if (state == OmniInputDeliverySessionState.Active)
            {
                FillFromLog(result, parsed, sinceUtcTicks);
                evidence.sessionMatched = true;
                evidence.deliveredEventCount = result.matchingSince;
                evidence.droppedEventCount = result.dropped;
            }
            else if (state == OmniInputDeliverySessionState.Interrupted)
            {
                evidence.assemblyReloaded = true;
            }

            result.observation = OmniObservationPreconditions.EvaluateInputDelivery(ReadObserverName, evidence);
            return result;
        }

        /// <summary>
        /// 記録を止めます。何度呼んでもかまいません。有効なセッションがあるのに ID が空、または別のセッションを
        /// 指すときは、他人のセッションを止めず false を返します。
        /// </summary>
        public static bool Stop(string requestedSession, out string detail)
        {
            string requested = requestedSession ?? string.Empty;
            if (s_Log != null)
            {
                if (requested.Length == 0)
                {
                    detail = "session id required while a session is active";
                    return false;
                }
                if (!string.Equals(requested, s_Session, StringComparison.Ordinal))
                {
                    detail = "another session is active; it was not stopped";
                    return false;
                }

                Teardown();
                ClearPersistedSession();
                detail = "stopped";
                return true;
            }

            string persisted = SessionState.GetString(SessionStateKey, string.Empty);
            if (requested.Length == 0 || string.Equals(requested, persisted, StringComparison.Ordinal))
            {
                ClearPersistedSession();
            }

            detail = "not active";
            return true;
        }

        /// <summary>filter が 0〜64 文字で、制御文字と '|' を含まないかを返します。空は「全ウィンドウ」で有効です。</summary>
        public static bool TryValidateFilter(string filter, out string error)
        {
            error = string.Empty;
            if (filter == null)
            {
                return true;
            }
            if (filter.Length > MaximumFilterLength)
            {
                error = "the window filter must be at most " + MaximumFilterLength + " characters.";
                return false;
            }

            foreach (char c in filter)
            {
                if (c < 0x20 || c == 0x7F || c == '|')
                {
                    error = "the window filter must not contain '|' or control characters.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>filter が、ウィンドウの型名（完全一致）か題（大文字小文字を区別しない部分一致）に一致するかを返します。</summary>
        internal static bool MatchesFilter(string filter, string windowTypeName, string windowTitle)
        {
            if (string.IsNullOrEmpty(filter))
            {
                return true;
            }

            return string.Equals(filter, windowTypeName, StringComparison.Ordinal) ||
                   (windowTitle != null &&
                    windowTitle.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>要求したセッションが、有効・中断・期限切れ・別のセッション・不明のどれかを返します。</summary>
        internal static OmniInputDeliverySessionState ClassifySession(
            string requestedSession,
            string activeSession,
            string persistedSession,
            string persistedEnd)
        {
            string requested = requestedSession ?? string.Empty;
            string active = activeSession ?? string.Empty;
            string persisted = persistedSession ?? string.Empty;
            if (active.Length > 0)
            {
                return requested.Length == 0 || string.Equals(requested, active, StringComparison.Ordinal)
                    ? OmniInputDeliverySessionState.Active
                    : OmniInputDeliverySessionState.Mismatch;
            }

            if (persisted.Length > 0 &&
                (requested.Length == 0 || string.Equals(requested, persisted, StringComparison.Ordinal)))
            {
                if (string.Equals(persistedEnd, EndAssemblyReload, StringComparison.Ordinal))
                {
                    return OmniInputDeliverySessionState.Interrupted;
                }
                if (string.Equals(persistedEnd, EndExpired, StringComparison.Ordinal))
                {
                    return OmniInputDeliverySessionState.Expired;
                }
            }

            return OmniInputDeliverySessionState.Inactive;
        }

        /// <summary>
        /// IMGUI のイベントから記録を作ります。種類は <see cref="Event.rawType"/> で決めます。Unity 6000.6.4f1 では
        /// <see cref="Event.Use"/> が rawType も Used に変えるので、先に Use されたイベントはこの経路では記録しません
        /// （false）。Scene View の down、keyDown、wheel は、パネルの TrickleDown の購読が IMGUI の処理より先に
        /// 記録します（EditorWindow.SendEvent で観測）。イベントは読むだけで、書き換えません。
        /// 記録の対象外の種類（Layout、Repaint、ホバー移動、Used など）は false です。
        /// </summary>
        internal static bool TryCreateImguiRecord(
            Event source,
            string windowType,
            string windowTitle,
            Vector2 screenPoint,
            out OmniInputDeliveryRecord record)
        {
            record = default;
            if (source == null)
            {
                return false;
            }

            string kind;
            bool isKey = false;
            switch (source.rawType)
            {
                case EventType.MouseDown:
                    kind = "Down";
                    break;
                case EventType.MouseUp:
                    kind = "Up";
                    break;
                case EventType.MouseDrag:
                    kind = "Drag";
                    break;
                case EventType.ScrollWheel:
                    kind = "Wheel";
                    break;
                case EventType.KeyDown:
                    kind = "KeyDown";
                    isKey = true;
                    break;
                case EventType.KeyUp:
                    kind = "KeyUp";
                    isKey = true;
                    break;
                default:
                    return false;
            }

            bool isButton = kind == "Down" || kind == "Up" || kind == "Drag";
            record = new OmniInputDeliveryRecord
            {
                utcTicks = DateTime.UtcNow.Ticks,
                editorTime = EditorApplication.timeSinceStartup,
                source = "SceneViewImgui",
                kind = kind,
                button = isButton ? source.button : -1,
                keyCode = isKey ? source.keyCode.ToString() : KeyCode.None.ToString(),
                modifiers = source.modifiers.ToString(),
                windowType = windowType ?? UnknownWindow,
                windowTitle = windowTitle ?? string.Empty,
                element = (windowType ?? UnknownWindow) + "(IMGUI)",
                localX = source.mousePosition.x,
                localY = source.mousePosition.y,
                screenX = screenPoint.x,
                screenY = screenPoint.y,
                pixelsPerPoint = EditorGUIUtility.pixelsPerPoint,
                alreadyUsed = source.type == EventType.Used,
                matchedFilter = true,
            };
            return true;
        }

        /// <summary>開いているウィンドウを走査し、新しいパネルに購読を付け、消えたパネルの購読を外します。</summary>
        internal static void Rescan()
        {
            if (s_Log == null)
            {
                return;
            }

            foreach (PanelSubscription subscription in s_Panels.Values)
            {
                subscription.Windows.Clear();
            }

            var live = new HashSet<IPanel>();
            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window == null ||
                    !MatchesFilter(s_Filter, window.GetType().Name, window.titleContent.text))
                {
                    continue;
                }

                IPanel panel = window.rootVisualElement?.panel;
                if (panel == null)
                {
                    continue;
                }

                live.Add(panel);
                if (!s_Panels.TryGetValue(panel, out PanelSubscription subscription))
                {
                    subscription = new PanelSubscription(panel.visualTree);
                    RegisterPanelCallbacks(subscription.Tree);
                    s_Panels.Add(panel, subscription);
                }

                subscription.Windows.Add(window);
            }

            List<IPanel> gone = null;
            foreach (KeyValuePair<IPanel, PanelSubscription> pair in s_Panels)
            {
                if (!live.Contains(pair.Key))
                {
                    (gone ??= new List<IPanel>()).Add(pair.Key);
                }
            }

            if (gone == null)
            {
                return;
            }

            foreach (IPanel panel in gone)
            {
                UnregisterPanelCallbacks(s_Panels[panel].Tree);
                s_Panels.Remove(panel);
            }
        }

        private static void RegisterHooks()
        {
            SceneView.beforeSceneGui += OnBeforeSceneGui;
            EditorApplication.update += OnEditorUpdate;
            EditorWindow.windowFocusChanged += OnWindowFocusChanged;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            s_HooksRegistered = true;
        }

        // 購読と記録を全て外します。セッションの記録（SessionState）は呼び出し側が決めます。
        private static void Teardown()
        {
            foreach (PanelSubscription subscription in s_Panels.Values)
            {
                UnregisterPanelCallbacks(subscription.Tree);
            }

            s_Panels.Clear();
            SceneView.beforeSceneGui -= OnBeforeSceneGui;
            EditorApplication.update -= OnEditorUpdate;
            EditorWindow.windowFocusChanged -= OnWindowFocusChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            s_HooksRegistered = false;
            s_Log = null;
            s_Session = string.Empty;
            s_Filter = string.Empty;
        }

        private static void ClearPersistedSession()
        {
            SessionState.SetString(SessionStateKey, string.Empty);
            SessionState.SetString(EndStateKey, string.Empty);
        }

        private static void OnEditorUpdate()
        {
            double now = EditorApplication.timeSinceStartup;
            if (s_Log == null || now < s_NextRescan)
            {
                return;
            }

            s_NextRescan = now + RescanIntervalSeconds;
            if (now - s_StartedEditorTime >= MaximumLifetimeSeconds)
            {
                SessionState.SetString(EndStateKey, EndExpired);
                Teardown();
                return;
            }

            Rescan();
        }

        private static void OnWindowFocusChanged()
        {
            Rescan();
        }

        // Domain Reload ではパネル上のコールバックも static の状態も失われます。読み手が理由を区別できるよう、
        // 再読み込みで終わったことだけを SessionState に残します。
        private static void OnBeforeAssemblyReload()
        {
            if (s_Log == null)
            {
                return;
            }

            SessionState.SetString(EndStateKey, EndAssemblyReload);
            Teardown();
        }

        private static void OnBeforeSceneGui(SceneView sceneView)
        {
            Event current = Event.current;
            if (s_Log == null || current == null)
            {
                return;
            }

            string title = sceneView != null ? sceneView.titleContent.text : string.Empty;
            if (!MatchesFilter(s_Filter, nameof(SceneView), title))
            {
                return;
            }

            if (TryCreateImguiRecord(
                    current,
                    nameof(SceneView),
                    title,
                    GUIUtility.GUIToScreenPoint(current.mousePosition),
                    out OmniInputDeliveryRecord record))
            {
                s_Log.Add(record);
            }
        }

        private static void RegisterPanelCallbacks(VisualElement tree)
        {
            tree.RegisterCallback(s_OnPointerDown, TrickleDown.TrickleDown);
            tree.RegisterCallback(s_OnPointerUp, TrickleDown.TrickleDown);
            tree.RegisterCallback(s_OnPointerMove, TrickleDown.TrickleDown);
            tree.RegisterCallback(s_OnClick, TrickleDown.TrickleDown);
            tree.RegisterCallback(s_OnWheel, TrickleDown.TrickleDown);
            tree.RegisterCallback(s_OnKeyDown, TrickleDown.TrickleDown);
            tree.RegisterCallback(s_OnKeyUp, TrickleDown.TrickleDown);
        }

        private static void UnregisterPanelCallbacks(VisualElement tree)
        {
            tree.UnregisterCallback(s_OnPointerDown, TrickleDown.TrickleDown);
            tree.UnregisterCallback(s_OnPointerUp, TrickleDown.TrickleDown);
            tree.UnregisterCallback(s_OnPointerMove, TrickleDown.TrickleDown);
            tree.UnregisterCallback(s_OnClick, TrickleDown.TrickleDown);
            tree.UnregisterCallback(s_OnWheel, TrickleDown.TrickleDown);
            tree.UnregisterCallback(s_OnKeyDown, TrickleDown.TrickleDown);
            tree.UnregisterCallback(s_OnKeyUp, TrickleDown.TrickleDown);
        }

        private static void RecordPointer(
            EventBase evt, string kind, int button, Vector2 position, EventModifiers modifiers)
        {
            AddUitkRecord(evt, kind, button, KeyCode.None, position, modifiers, isKey: false);
        }

        private static void RecordKey(
            EventBase evt, string kind, KeyCode keyCode, EventModifiers modifiers)
        {
            AddUitkRecord(evt, kind, -1, keyCode, Vector2.zero, modifiers, isKey: true);
        }

        private static void AddUitkRecord(
            EventBase evt,
            string kind,
            int button,
            KeyCode keyCode,
            Vector2 position,
            EventModifiers modifiers,
            bool isKey)
        {
            if (s_Log == null)
            {
                return;
            }

            IPanel panel = (evt.currentTarget as VisualElement)?.panel;
            var target = evt.target as VisualElement;
            EditorWindow window = AttributeWindow(panel, target, isKey);
            bool matched = s_Filter.Length == 0 ||
                           (window != null &&
                            MatchesFilter(s_Filter, window.GetType().Name, window.titleContent.text));
            Vector2 screen = position;
            if (window != null && !isKey && window.rootVisualElement != null)
            {
                screen = window.position.position + (position - window.rootVisualElement.worldBound.position);
            }

            s_Log.Add(new OmniInputDeliveryRecord
            {
                utcTicks = DateTime.UtcNow.Ticks,
                editorTime = EditorApplication.timeSinceStartup,
                source = "UIToolkit",
                kind = kind,
                button = button,
                keyCode = keyCode.ToString(),
                modifiers = modifiers.ToString(),
                windowType = window != null ? window.GetType().Name : UnknownWindow,
                windowTitle = window != null ? window.titleContent.text : string.Empty,
                element = target != null
                    ? target.GetType().Name + "#" + (target.name ?? string.Empty)
                    : string.Empty,
                localX = position.x,
                localY = position.y,
                screenX = screen.x,
                screenY = screen.y,
                pixelsPerPoint = EditorGUIUtility.pixelsPerPoint,
                alreadyUsed = false,
                matchedFilter = matched,
            });
        }

        // パネルは DockArea の同じタブ群で共有されることがあるので、購読したウィンドウの rootVisualElement の
        // 子孫かを先に調べ、だめなら前面（キー）またはカーソル下（マウス）のウィンドウが同じパネルかで決めます。
        private static EditorWindow AttributeWindow(IPanel panel, VisualElement target, bool isKey)
        {
            if (panel == null)
            {
                return null;
            }

            if (s_Panels.TryGetValue(panel, out PanelSubscription subscription))
            {
                foreach (EditorWindow window in subscription.Windows)
                {
                    VisualElement root = window != null ? window.rootVisualElement : null;
                    for (VisualElement element = target; root != null && element != null;
                         element = element.hierarchy.parent)
                    {
                        if (element == root)
                        {
                            return window;
                        }
                    }
                }
            }

            EditorWindow first = isKey ? EditorWindow.focusedWindow : EditorWindow.mouseOverWindow;
            EditorWindow second = isKey ? EditorWindow.mouseOverWindow : EditorWindow.focusedWindow;
            foreach (EditorWindow candidate in new[] { first, second })
            {
                if (candidate != null && candidate.rootVisualElement?.panel == panel)
                {
                    return candidate;
                }
            }

            return null;
        }

        private static void FillFromLog(
            OmniInputDeliveryReadResult result,
            OmniInputDeliveryExpectation[] expectations,
            long sinceUtcTicks)
        {
            OmniInputDeliveryRecord[] all = s_Log.ToArray();
            var since = new List<OmniInputDeliveryRecord>();
            var downElements = new List<string>();
            int matching = 0;
            int imgui = 0;
            foreach (OmniInputDeliveryRecord record in all)
            {
                if (record.utcTicks < sinceUtcTicks)
                {
                    continue;
                }

                since.Add(record);
                if (string.Equals(record.source, "SceneViewImgui", StringComparison.Ordinal))
                {
                    imgui++;
                }
                if (string.Equals(record.kind, "Down", StringComparison.Ordinal) &&
                    !downElements.Contains(record.element))
                {
                    downElements.Add(record.element);
                }
                if (record.matchedFilter && OmniInputDeliveryExpectation.MatchesAny(record, expectations))
                {
                    matching++;
                }
            }

            result.dropped = s_Log.Dropped;
            result.totalRecorded = s_Log.TotalRecorded;
            result.eventsSince = since.Count;
            result.matchingSince = matching;
            result.sceneViewImguiEvents = imgui;
            result.downElements = downElements.ToArray();
            result.events = since.ToArray();
            result.subscribedWindows = DescribeSubscribedWindows();
        }

        private static string[] DescribeSubscribedWindows()
        {
            var names = new List<string>();
            foreach (PanelSubscription subscription in s_Panels.Values)
            {
                foreach (EditorWindow window in subscription.Windows)
                {
                    if (window != null)
                    {
                        names.Add(Describe(window));
                    }
                }
            }

            return names.ToArray();
        }

        private static OmniInputDeliveryWindowRect[] DescribeSubscribedRects()
        {
            var rects = new List<OmniInputDeliveryWindowRect>();
            foreach (PanelSubscription subscription in s_Panels.Values)
            {
                foreach (EditorWindow window in subscription.Windows)
                {
                    if (window != null)
                    {
                        rects.Add(new OmniInputDeliveryWindowRect
                        {
                            window = Describe(window),
                            rect = ToPixelRect(window.position),
                        });
                    }
                }
            }

            return rects.ToArray();
        }

        private static OmniInputDeliveryRect ToPixelRect(Rect points)
        {
            float scale = EditorGUIUtility.pixelsPerPoint;
            return new OmniInputDeliveryRect
            {
                x = Mathf.RoundToInt(points.x * scale),
                y = Mathf.RoundToInt(points.y * scale),
                width = Mathf.RoundToInt(points.width * scale),
                height = Mathf.RoundToInt(points.height * scale),
            };
        }

        private static string Describe(EditorWindow window)
        {
            return window == null
                ? string.Empty
                : window.GetType().Name + " '" + window.titleContent.text + "'";
        }

        private static int LowestSetBit(int mask)
        {
            for (int bit = 0; bit < 31; bit++)
            {
                if ((mask & (1 << bit)) != 0)
                {
                    return bit;
                }
            }

            return -1;
        }
    }
}
