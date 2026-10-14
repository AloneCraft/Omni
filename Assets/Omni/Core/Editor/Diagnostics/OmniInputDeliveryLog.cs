using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 入力到達ログの 1 件です。JsonUtility で書けるよう、種類は名前の文字列で持ちます。
    /// </summary>
    [Serializable]
    public struct OmniInputDeliveryRecord
    {
        /// <summary>セッション内の通し番号です（1 から）。</summary>
        public long sequence;

        /// <summary><see cref="DateTime.UtcNow"/> の Ticks です。外部ランナーが入力の直前に取った時刻と比べます。</summary>
        public long utcTicks;

        /// <summary>EditorApplication.timeSinceStartup です。</summary>
        public double editorTime;

        /// <summary>"UIToolkit" か "SceneViewImgui" です。</summary>
        public string source;

        /// <summary>"Down"、"Up"、"Drag"、"Click"、"Wheel"、"KeyDown"、"KeyUp" のどれかです。</summary>
        public string kind;

        /// <summary>マウスのボタンです（キーでは -1、ホイールでは -1）。</summary>
        public int button;

        /// <summary>KeyCode の名前です（マウスでは "None"）。</summary>
        public string keyCode;

        /// <summary>修飾キーの名前です。</summary>
        public string modifiers;

        /// <summary>入力を受けた EditorWindow の型名です。帰属できなければ "&lt;unknown&gt;" です。</summary>
        public string windowType;

        /// <summary>入力を受けた EditorWindow の題です。</summary>
        public string windowTitle;

        /// <summary>UI Toolkit では "型名#name"、IMGUI では "SceneView(IMGUI)" です。</summary>
        public string element;

        /// <summary>UI Toolkit ではパネル座標、IMGUI では GUI 座標です（point）。</summary>
        public float localX, localY;

        /// <summary>画面座標の近似です（point）。診断用で、判定には使いません。</summary>
        public float screenX, screenY;

        public float pixelsPerPoint;

        /// <summary>
        /// IMGUI で type が Used で、rawType は元の種類のままでした。Unity 6000.6.4f1 の Event.Use() は rawType も
        /// Used に変え、その場合は記録しないので、通常は false です。
        /// </summary>
        public bool alreadyUsed;

        /// <summary>記録した時点の filter に、帰属したウィンドウが一致しました（filter 省略時は常に true）。</summary>
        public bool matchedFilter;
    }

    /// <summary>上限付きのリングバッファです。溢れたら最も古い記録を捨てます。</summary>
    internal sealed class OmniInputDeliveryLog
    {
        private readonly OmniInputDeliveryRecord[] m_Items;
        private int m_Start;

        internal OmniInputDeliveryLog(int capacity)
        {
            if (capacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity));
            }

            m_Items = new OmniInputDeliveryRecord[capacity];
        }

        internal int Capacity => m_Items.Length;

        internal int Count { get; private set; }

        /// <summary>溢れて捨てた記録の数です。</summary>
        internal long Dropped { get; private set; }

        /// <summary>これまでに記録した数です（捨てた分を含みます）。</summary>
        internal long TotalRecorded { get; private set; }

        /// <summary>記録を足します。通し番号はここで振ります。</summary>
        internal void Add(OmniInputDeliveryRecord record)
        {
            TotalRecorded++;
            record.sequence = TotalRecorded;
            if (Count == m_Items.Length)
            {
                m_Items[m_Start] = record;
                m_Start = (m_Start + 1) % m_Items.Length;
                Dropped++;
                return;
            }

            m_Items[(m_Start + Count) % m_Items.Length] = record;
            Count++;
        }

        /// <summary>保持している記録のうち、<paramref name="utcTicks"/> 以降のものの数です。</summary>
        internal int CountSince(long utcTicks)
        {
            int count = 0;
            for (int index = 0; index < Count; index++)
            {
                if (m_Items[(m_Start + index) % m_Items.Length].utcTicks >= utcTicks)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>保持している記録を古い順に返します。</summary>
        internal OmniInputDeliveryRecord[] ToArray()
        {
            var result = new OmniInputDeliveryRecord[Count];
            for (int index = 0; index < Count; index++)
            {
                result[index] = m_Items[(m_Start + index) % m_Items.Length];
            }

            return result;
        }
    }

    /// <summary>入力到達ログのセッションの状態です。</summary>
    public enum OmniInputDeliverySessionState
    {
        /// <summary>セッションがありません（または要求したセッションを知りません）。</summary>
        Inactive,

        /// <summary>要求したセッションが有効です。</summary>
        Active,

        /// <summary>assembly の再読み込みで終わりました。</summary>
        Interrupted,

        /// <summary>寿命の上限で終わりました。</summary>
        Expired,

        /// <summary>別のセッションが有効で、要求したセッションと一致しません。</summary>
        Mismatch,
    }

    /// <summary>期待する操作の 1 件です。<c>Kind:arg</c> と書きます（例 <c>Down:0</c>、<c>Wheel:-</c>、<c>KeyDown:W</c>）。</summary>
    internal readonly struct OmniInputDeliveryExpectation
    {
        internal const int MaximumCount = 8;
        internal const string AnyArgument = "-";

        private static readonly string[] s_Kinds =
            { "Down", "Up", "Drag", "Click", "Wheel", "KeyDown", "KeyUp" };

        internal OmniInputDeliveryExpectation(string kind, string argument)
        {
            Kind = kind;
            Argument = argument;
        }

        internal string Kind { get; }

        internal string Argument { get; }

        /// <summary>
        /// 期待の一覧（カンマ区切りの <c>Kind:arg</c>）を読みます。空文字は「期待なし」で成功です。
        /// 種類が未知、引数が空、引数に使えない文字がある、8 件を超える場合は false です。
        /// </summary>
        internal static bool TryParse(
            string text, out OmniInputDeliveryExpectation[] expectations, out string error)
        {
            expectations = Array.Empty<OmniInputDeliveryExpectation>();
            error = string.Empty;
            if (string.IsNullOrEmpty(text))
            {
                return true;
            }

            string[] items = text.Split(',');
            if (items.Length > MaximumCount)
            {
                error = "at most " + MaximumCount + " expectations are allowed.";
                return false;
            }

            var parsed = new List<OmniInputDeliveryExpectation>();
            foreach (string item in items)
            {
                int separator = item.IndexOf(':');
                if (separator <= 0 || separator == item.Length - 1)
                {
                    error = "expectation must be Kind:arg: '" + item + "'.";
                    return false;
                }

                string kind = item.Substring(0, separator);
                string argument = item.Substring(separator + 1);
                if (Array.IndexOf(s_Kinds, kind) < 0)
                {
                    error = "unknown expectation kind: '" + kind + "'.";
                    return false;
                }
                if (argument.Length > 16 || !IsArgumentText(argument))
                {
                    error = "invalid expectation argument: '" + argument + "'.";
                    return false;
                }

                parsed.Add(new OmniInputDeliveryExpectation(kind, argument));
            }

            expectations = parsed.ToArray();
            return true;
        }

        /// <summary>記録が、期待の一覧のどれかに一致するかを返します。一覧が空なら常に true です。</summary>
        internal static bool MatchesAny(
            in OmniInputDeliveryRecord record, OmniInputDeliveryExpectation[] expectations)
        {
            if (expectations == null || expectations.Length == 0)
            {
                return true;
            }

            foreach (OmniInputDeliveryExpectation expectation in expectations)
            {
                if (expectation.Matches(record))
                {
                    return true;
                }
            }

            return false;
        }

        private bool Matches(in OmniInputDeliveryRecord record)
        {
            if (!string.Equals(record.kind, Kind, StringComparison.Ordinal))
            {
                return false;
            }
            if (string.Equals(Argument, AnyArgument, StringComparison.Ordinal))
            {
                return true;
            }

            switch (Kind)
            {
                case "Wheel":
                    return true;
                case "KeyDown":
                case "KeyUp":
                    return string.Equals(record.keyCode, Argument, StringComparison.OrdinalIgnoreCase);
                default:
                    return string.Equals(
                        record.button.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Argument,
                        StringComparison.Ordinal);
            }
        }

        private static bool IsArgumentText(string argument)
        {
            foreach (char c in argument)
            {
                bool allowed = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                               (c >= '0' && c <= '9') || c == '-';
                if (!allowed)
                {
                    return false;
                }
            }

            return argument.Length > 0;
        }
    }

    /// <summary>画面上の矩形です（物理ピクセル）。</summary>
    [Serializable]
    public struct OmniInputDeliveryRect
    {
        public int x;
        public int y;
        public int width;
        public int height;
    }

    /// <summary>購読したウィンドウと、その画面上の矩形です（物理ピクセル）。</summary>
    [Serializable]
    public struct OmniInputDeliveryWindowRect
    {
        public string window;
        public OmniInputDeliveryRect rect;
    }

    /// <summary><c>pointer-log-start</c> の応答本文（2 行目以降）の JSON です。</summary>
    [Serializable]
    public sealed class OmniInputDeliveryStartResult
    {
        public const int CurrentSchemaVersion = 1;
        public int schemaVersion = CurrentSchemaVersion;

        /// <summary>開始できたときだけ 32 桁の小文字 16 進です。</summary>
        public string session = string.Empty;

        /// <summary>省略時は "*" です。</summary>
        public string filter = "*";

        public string[] subscribedWindows = Array.Empty<string>();
        public OmniInputDeliveryWindowRect[] subscribedRects = Array.Empty<OmniInputDeliveryWindowRect>();

        /// <summary>Unity のメインウィンドウの矩形（物理ピクセル）です。</summary>
        public OmniInputDeliveryRect mainWindowRect;

        public float pixelsPerPoint;
        public long startedUtcTicks;
        public OmniObservationReport observation;
    }

    /// <summary><c>pointer-log-read</c> の応答本文（2 行目以降）の JSON です。</summary>
    [Serializable]
    public sealed class OmniInputDeliveryReadResult
    {
        public const int CurrentSchemaVersion = 1;
        public int schemaVersion = CurrentSchemaVersion;
        public string session = string.Empty;

        /// <summary><see cref="OmniInputDeliverySessionState"/> の名前です。</summary>
        public string state = string.Empty;

        public string filter = "*";
        public string expectations = string.Empty;
        public long sinceUtcTicks;
        public int capacity;
        public long dropped;
        public long totalRecorded;

        /// <summary><see cref="sinceUtcTicks"/> 以降に記録されたイベントの数です（filter に一致しないものを含みます）。</summary>
        public int eventsSince;

        /// <summary>判定に使った数です。filter に一致し、期待した操作に一致する、<see cref="sinceUtcTicks"/> 以降のイベントです。</summary>
        public int matchingSince;

        public bool testRunDuringSession;
        public int otherAutomationRequestsDuringSession;
        public string focusedWindow = string.Empty;
        public string[] subscribedWindows = Array.Empty<string>();

        /// <summary>Down の記録の element を重複なく並べたものです（Overlay などに吸われたかの手掛かりです）。</summary>
        public string[] downElements = Array.Empty<string>();

        /// <summary>source が SceneViewImgui のイベントの数です。</summary>
        public int sceneViewImguiEvents;

        /// <summary><see cref="sinceUtcTicks"/> 以降の記録です（古い順）。</summary>
        public OmniInputDeliveryRecord[] events = Array.Empty<OmniInputDeliveryRecord>();

        public OmniObservationReport observation;
    }
}
