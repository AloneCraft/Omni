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
        private static double s_AccumulatedValue;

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
                    s_AccumulatedValue = current.ToDouble();
                    Event.current.Use();
                    return false;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != controlId || s_ControlId != controlId)
                    {
                        return false;
                    }

                    double sensitivity = CalculateFloatDragSensitivity(s_AccumulatedValue);
                    float acceleration = Acceleration(Event.current.shift, Event.current.alt);
                    s_AccumulatedValue += HandleUtility.niceMouseDelta * sensitivity * acceleration;
                    Event.current.Use();

                    if (!LogicalScalar.TryFromDouble(s_AccumulatedValue, out LogicalScalar candidate))
                    {
                        // 変換失敗（表現範囲外）時は直前値を保持する。s_AccumulatedValue自体は
                        // 更新済みなので、範囲内へ戻る方向へドラッグすれば復帰できる。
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
        // ドラッグ自体がdouble精度の粗い調整用途のため、この程度の精度で十分です。
        private static double CalculateFloatDragSensitivity(double value)
        {
            if (double.IsInfinity(value) || double.IsNaN(value))
            {
                return 0.0;
            }

            return Math.Max(1.0, Math.Sqrt(Math.Abs(value))) * 0.03;
        }

        private static float Acceleration(bool shiftPressed, bool altPressed) =>
            (shiftPressed ? 4f : 1f) * (altPressed ? 0.25f : 1f);
    }
}
