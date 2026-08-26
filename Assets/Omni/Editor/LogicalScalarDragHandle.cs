using System;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// <see cref="LogicalScalar"/>の1フィールド分のラベルドラッグ操作（標準UnityのFloatFieldが
    /// 持つ「ラベルを左右にドラッグして値をスクラブする」操作）を再現する共有ヘルパーです。
    /// <para>
    /// Unity標準のドラッグ感度計算(<c>UnityEngine.NumericFieldDraggerUtility</c>)はinternalで
    /// 直接呼べないため、IL逆アセンブルで復元した式を自前で再実装しています
    /// （Unity 6000.5.6f1実測。将来のUnityバージョンで挙動が変わる可能性があります）。
    /// </para>
    /// <para>
    /// <see cref="LogicalTransformEditor"/>と<see cref="LogicalScalarFieldDrawer"/>の両方から
    /// 使われます。当たり判定・状態管理は本プロジェクトの他のドラッグハンドル実装
    /// （例:<c>MaterialsTab.DrawResizableHeader</c>）と同じ<c>GUIUtility.hotControl</c>パターンです。
    /// </para>
    /// </summary>
    internal static class LogicalScalarDragHandle
    {
        private static int s_ControlId;
        private static LogicalScalar s_DragStart;
        private static float s_AccumulatedDelta;

        /// <summary>
        /// <paramref name="fieldRect"/>左端から<paramref name="labelWidth"/>分をドラッグ判定領域として
        /// 扱い、ドラッグによる値変化があればtrueを返して<paramref name="dragged"/>へ書き出します
        /// （<c>GUI.changed</c>もセットします）。呼び出し側は、このメソッドを既存のテキストフィールド
        /// 描画より必ず先に呼んでください（ラベル部分の<c>MouseDown</c>をここで消費し、
        /// テキスト編集モードへ入るのを防ぐためです）。
        /// </summary>
        internal static bool TryHandleDrag(
            Rect fieldRect, float labelWidth, in LogicalScalar current, out LogicalScalar dragged)
        {
            dragged = current;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            var labelRect = new Rect(fieldRect.x, fieldRect.y, labelWidth, fieldRect.height);

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUIUtility.AddCursorRect(labelRect, MouseCursor.SlideArrow);
            }

            switch (Event.current.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                    if (Event.current.button != 0 || !labelRect.Contains(Event.current.mousePosition) ||
                        GUIUtility.hotControl != 0)
                    {
                        return false;
                    }

                    // 標準Transformと同じく、他のテキストフィールドの編集中状態を打ち切る。
                    EditorGUIUtility.editingTextField = false;
                    GUIUtility.keyboardControl = 0;

                    GUIUtility.hotControl = controlId;
                    s_ControlId = controlId;
                    s_DragStart = current;
                    s_AccumulatedDelta = 0f;
                    Event.current.Use();
                    return false;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != controlId || s_ControlId != controlId)
                    {
                        return false;
                    }

                    float sensitivity = CalculateFloatDragSensitivity(s_DragStart);
                    float acceleration = Acceleration(Event.current.shift, Event.current.alt);
                    s_AccumulatedDelta += HandleUtility.niceMouseDelta * sensitivity * acceleration;
                    Event.current.Use();

                    if (!float.IsFinite(s_AccumulatedDelta) ||
                        !LogicalScalar.TryFromFloat(s_AccumulatedDelta, out LogicalScalar logicalDelta) ||
                        !LogicalScalar.TryAdd(s_DragStart, logicalDelta, out LogicalScalar candidate))
                    {
                        // 入力用floatが範囲外になったときは、直前のLogical値を保持する。
                        return false;
                    }

                    dragged = candidate;
                    GUI.changed = true;
                    return true;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl != controlId)
                    {
                        return false;
                    }

                    GUIUtility.hotControl = 0;
                    s_ControlId = 0;
                    Event.current.Use();
                    return false;

                case EventType.Ignore:
                    // Alt+Tab等でOSにフォーカスを奪われた場合の保険。拾わないとhotControlが
                    // 解放されないまま残り、このcontrolIdが再利用されるまでドラッグ不能になる。
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        s_ControlId = 0;
                    }

                    return false;

                default:
                    return false;
            }
        }

        // UnityEngine.NumericFieldDraggerUtility(internal)をIL逆アセンブルで復元した式です
        // （Unity 6000.5.6f1実測）。標準Transformのドラッグ感度と体感を揃えるための近似式であり、
        // ドラッグ入力はfloat境界で蓄積し、実際の位置更新はLogical加算で行います。
        private static float CalculateFloatDragSensitivity(in LogicalScalar value)
        {
            float displayMagnitude = 1f;
            if (value.TryToFloat(out float display))
            {
                displayMagnitude = Mathf.Abs(display);
            }

            return Mathf.Max(1f, Mathf.Sqrt(displayMagnitude)) * 0.03f;
        }

        private static float Acceleration(bool shiftPressed, bool altPressed) =>
            (shiftPressed ? 4f : 1f) * (altPressed ? 0.25f : 1f);
    }
}
