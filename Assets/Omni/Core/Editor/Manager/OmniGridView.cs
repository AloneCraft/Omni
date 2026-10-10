using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 1つの列の定義です。<see cref="AutoResize"/> を true にした列（通常は1列だけ）が、
    /// ウィンドウ幅の余りを自動で吸収して広がります。
    /// </summary>
    internal readonly struct OmniGridColumn
    {
        public readonly string Label;
        public readonly float Width;
        public readonly float MinWidth;
        public readonly bool AutoResize;
        public readonly bool CanResize;

        public OmniGridColumn(string label, float width, float minWidth, bool autoResize, bool canResize)
        {
            Label = label;
            Width = width;
            MinWidth = minWidth;
            AutoResize = autoResize;
            CanResize = canResize;
        }
    }

    /// <summary>
    /// IMGUI 用の、フラットな一覧表示専用の軽量グリッドです。
    /// <para>
    /// Unity 標準の TreeView/MultiColumnHeader には依存しません。階層構造を持たない
    /// 単純な表に階層コントロールを使うのは元々筋が悪く、Unity 6.5 で TreeView/TreeViewItem
    /// （非ジェネリック版）が廃止されたことでもそれが裏付けられたため、独自の Rect ベース実装に
    /// しています。
    /// </para>
    /// <para>
    /// ヘッダーと行が同じ <c>widths</c> 配列を同一フレーム内で共有するため、
    /// 「ヘッダーだけ幅が違う」という同期ズレが構造的に起きません。
    /// </para>
    /// </summary>
    internal sealed class OmniGridView<TEntry>
    {
        public delegate void CellDrawer(Rect cellRect, TEntry entry, int rowIndex);

        public event Action<TEntry> ItemDoubleClicked;
        public event Action<TEntry> ItemSelected;

        private const float HeaderHeight = 20f;
        private const float ResizeHandleWidth = 6f;

        private static readonly Color SelectedRowColor = new(0.25f, 0.45f, 0.70f);
        private static readonly Color OddRowColor = new(0.21f, 0.21f, 0.21f);
        private static readonly Color EvenRowColor = new(0.18f, 0.18f, 0.18f);
        private static readonly Color ResizeHandleColor = new(0.4f, 0.4f, 0.4f);

        private readonly OmniGridColumn[] m_Columns;
        private readonly CellDrawer[] m_CellDrawers;
        private readonly float[] m_ColumnWidths;
        private readonly bool[] m_ColumnManuallyResized;
        private readonly float m_RowHeight;

        private IReadOnlyList<TEntry> m_Entries = Array.Empty<TEntry>();
        private Vector2 m_ScrollPos;
        private int m_SelectedIndex = -1;

        /// <summary>
        /// 行がないときに一覧の枠の中へ描く説明です。一覧の上に別の行を足すと一覧の位置が動くため、
        /// 説明は枠の中に出します。
        /// </summary>
        public string EmptyMessage { get; set; }

        public OmniGridView(OmniGridColumn[] columns, CellDrawer[] cellDrawers, float rowHeight = 18f)
        {
            if (columns.Length != cellDrawers.Length)
                throw new ArgumentException("columns と cellDrawers の要素数が一致していません。");

            m_Columns = columns;
            m_CellDrawers = cellDrawers;
            m_RowHeight = rowHeight;

            m_ColumnWidths = new float[columns.Length];
            m_ColumnManuallyResized = new bool[columns.Length];
            for (int i = 0; i < columns.Length; i++)
            {
                m_ColumnWidths[i] = columns[i].Width;
            }
        }

        /// <summary>
        /// 列定義を作る小さなファクトリです。
        /// </summary>
        public static OmniGridColumn Column(
            string label, float width, float minWidth = 40f, bool autoResize = false, bool canResize = true)
        {
            return new OmniGridColumn(label, width, minWidth, autoResize, canResize);
        }

        public void SetEntries(IReadOnlyList<TEntry> entries)
        {
            m_Entries = entries ?? Array.Empty<TEntry>();
            if (m_SelectedIndex >= m_Entries.Count)
                m_SelectedIndex = -1;
        }

        public void SetSelection(IList<int> ids)
        {
            m_SelectedIndex = ids != null && ids.Count > 0 ? ids[0] : -1;
        }

        /// <summary>
        /// EditorGUILayout フロー内で1行呼ぶだけで、ヘッダー付きスクロール可能な一覧を描画します。
        /// </summary>
        public void DrawLayout(float minHeight = 120f)
        {
            Rect outerRect = EditorGUILayout.GetControlRect(
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true),
                GUILayout.MinHeight(minHeight + HeaderHeight));

            Rect headerRect = new(outerRect.x, outerRect.y, outerRect.width, HeaderHeight);
            Rect bodyRect = new(outerRect.x, outerRect.y + HeaderHeight, outerRect.width, outerRect.height - HeaderHeight);

            ResolveColumnWidths(outerRect.width);
            float contentWidth = SumWidths();
            float contentHeight = m_Entries.Count * m_RowHeight;
            Rect contentRect = new(0f, 0f, Mathf.Max(contentWidth, bodyRect.width), Mathf.Max(contentHeight, bodyRect.height));

            DrawHeader(headerRect);

            m_ScrollPos = GUI.BeginScrollView(bodyRect, m_ScrollPos, contentRect);
            DrawRows(bodyRect.height);
            GUI.EndScrollView();

            if (m_Entries.Count == 0 && !string.IsNullOrEmpty(EmptyMessage))
            {
                var style = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true };
                GUI.Label(bodyRect, EmptyMessage, style);
            }
        }

        /// <summary>
        /// autoResize 列（通常1列）の幅を、他の固定/ドラッグ済み列を差し引いた残り幅に合わせます。
        /// ユーザーが一度でも手動リサイズした列はその幅を優先し、自動追従の対象から外れます。
        /// </summary>
        private void ResolveColumnWidths(float totalWidth)
        {
            float fixedSum = 0f;
            int autoIndex = -1;
            for (int i = 0; i < m_Columns.Length; i++)
            {
                if (m_Columns[i].AutoResize)
                {
                    autoIndex = i;
                }
                else
                {
                    fixedSum += m_ColumnWidths[i];
                }
            }

            if (autoIndex >= 0 && !m_ColumnManuallyResized[autoIndex])
            {
                m_ColumnWidths[autoIndex] = Mathf.Max(m_Columns[autoIndex].MinWidth, totalWidth - fixedSum);
            }
        }

        private float SumWidths()
        {
            float total = 0f;
            for (int i = 0; i < m_ColumnWidths.Length; i++)
                total += m_ColumnWidths[i];
            return total;
        }

        private void DrawHeader(Rect headerRect)
        {
            GUI.Box(headerRect, GUIContent.none);
            GUI.BeginGroup(headerRect);

            float x = -m_ScrollPos.x;
            for (int i = 0; i < m_Columns.Length; i++)
            {
                float width = m_ColumnWidths[i];
                Rect cellRect = new(x, 0f, width, headerRect.height);
                GUI.Label(cellRect, m_Columns[i].Label, EditorStyles.boldLabel);

                if (m_Columns[i].CanResize)
                {
                    Rect handleRect = new(cellRect.xMax - ResizeHandleWidth * 0.5f, 0f, ResizeHandleWidth, headerRect.height);
                    DrawColumnResizeHandle(i, handleRect);
                }

                x += width;
            }

            GUI.EndGroup();
        }

        private void DrawColumnResizeHandle(int columnIndex, Rect handleRect)
        {
            EditorGUI.DrawRect(new Rect(handleRect.x + 2f, handleRect.y, 1f, handleRect.height), ResizeHandleColor);
            EditorGUIUtility.AddCursorRect(handleRect, MouseCursor.ResizeHorizontal);

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            switch (Event.current.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                    if (handleRect.Contains(Event.current.mousePosition))
                    {
                        GUIUtility.hotControl = controlId;
                        Event.current.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlId)
                    {
                        m_ColumnWidths[columnIndex] = Mathf.Max(
                            m_Columns[columnIndex].MinWidth, m_ColumnWidths[columnIndex] + Event.current.delta.x);
                        m_ColumnManuallyResized[columnIndex] = true;
                        Event.current.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        Event.current.Use();
                    }
                    break;
            }
        }

        private void DrawRows(float viewportHeight)
        {
            if (m_Entries.Count == 0) return;

            int firstRow = Mathf.Max(0, Mathf.FloorToInt(m_ScrollPos.y / m_RowHeight));
            int lastRow = Mathf.Min(m_Entries.Count - 1, Mathf.CeilToInt((m_ScrollPos.y + viewportHeight) / m_RowHeight));

            for (int row = firstRow; row <= lastRow; row++)
            {
                DrawRow(row);
            }
        }

        private void DrawRow(int rowIndex)
        {
            TEntry entry = m_Entries[rowIndex];
            float y = rowIndex * m_RowHeight;
            Rect rowRect = new(0f, y, SumWidths(), m_RowHeight);

            Color bgColor = rowIndex == m_SelectedIndex ? SelectedRowColor
                : (rowIndex % 2 == 1 ? OddRowColor : EvenRowColor);
            EditorGUI.DrawRect(rowRect, bgColor);

            // Use() はしない: 行内のボタン/リンクが後続で同じクリックを正しく受け取れるようにするため。
            if (Event.current.type == EventType.MouseDown && rowRect.Contains(Event.current.mousePosition))
            {
                m_SelectedIndex = rowIndex;
                ItemSelected?.Invoke(entry);
                if (Event.current.clickCount >= 2)
                {
                    ItemDoubleClicked?.Invoke(entry);
                }
            }

            float x = 0f;
            for (int col = 0; col < m_ColumnWidths.Length; col++)
            {
                Rect cellRect = new(x, y, m_ColumnWidths[col], m_RowHeight);
                m_CellDrawers[col](cellRect, entry, rowIndex);
                x += m_ColumnWidths[col];
            }
        }
    }
}
