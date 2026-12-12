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
        private const float FilterRowHeight = 20f;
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

        private readonly Comparison<TEntry>[] m_Comparisons;
        private readonly Func<TEntry, string>[] m_CopyTexts;

        // m_Source は呼び出し側から渡された一覧、m_Entries はヘッダーの並び替えを掛けた後の一覧（表示する並び）。
        private IReadOnlyList<TEntry> m_Source = Array.Empty<TEntry>();
        private IReadOnlyList<TEntry> m_Entries = Array.Empty<TEntry>();
        private Vector2 m_ScrollPos;
        private int m_SelectedIndex = -1;
        private int m_SortColumn = -1;
        private bool m_SortDescending;
        private readonly string[] m_ColumnFilters;

        /// <summary>
        /// 行がないときに一覧の枠の中へ描く説明です。一覧の上に別の行を足すと一覧の位置が動くため、
        /// 説明は枠の中に出します。
        /// </summary>
        public string EmptyMessage { get; set; }

        /// <param name="comparisons">
        /// 列ごとの比較（null の要素、または配列自体が null なら、その列は並び替えできません）。ヘッダーのクリックで昇順、降順、元の順に切り替えます。
        /// </param>
        /// <param name="copyTexts">
        /// 列ごとの、行をコピーするときの文字列（null の要素は空）。選んだ行で Ctrl+C を押すと、列をタブで区切った 1 行をクリップボードへ入れます。
        /// </param>
        public OmniGridView(OmniGridColumn[] columns, CellDrawer[] cellDrawers, float rowHeight = 18f,
            Comparison<TEntry>[] comparisons = null, Func<TEntry, string>[] copyTexts = null)
        {
            if (columns.Length != cellDrawers.Length)
                throw new ArgumentException("columns と cellDrawers の要素数が一致していません。");

            m_Columns = columns;
            m_CellDrawers = cellDrawers;
            m_RowHeight = rowHeight;
            m_Comparisons = comparisons ?? new Comparison<TEntry>[columns.Length];
            m_CopyTexts = copyTexts ?? new Func<TEntry, string>[columns.Length];
            m_ColumnFilters = new string[columns.Length];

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
            bool hadSelection = m_SelectedIndex >= 0 && m_SelectedIndex < m_Entries.Count;
            TEntry selected = hadSelection ? m_Entries[m_SelectedIndex] : default;
            m_Source = entries ?? Array.Empty<TEntry>();
            m_Entries = Sorted(Filtered(m_Source));

            // 並びが変わっても、選んでいた行が同じ項目を指し続けるようにする。
            m_SelectedIndex = -1;
            if (hadSelection)
            {
                for (int i = 0; i < m_Entries.Count; i++)
                {
                    if (EqualityComparer<TEntry>.Default.Equals(m_Entries[i], selected))
                    {
                        m_SelectedIndex = i;
                        break;
                    }
                }
            }
        }

        /// <summary>引数は、<see cref="SetEntries"/> に渡した一覧の中の位置です（並び替えの前）。</summary>
        public void SetSelection(IList<int> ids)
        {
            m_SelectedIndex = -1;
            if (ids == null || ids.Count == 0 || ids[0] < 0 || ids[0] >= m_Source.Count) return;
            TEntry target = m_Source[ids[0]];
            for (int i = 0; i < m_Entries.Count; i++)
            {
                if (EqualityComparer<TEntry>.Default.Equals(m_Entries[i], target))
                {
                    m_SelectedIndex = i;
                    return;
                }
            }
        }

        /// <summary>
        /// ヘッダー下の欄に入れた文字で、列ごとに絞り込みます（その列のコピー文字列に、大文字小文字を区別せず含まれる行だけ残す。
        /// 複数の列に入れたときは全てに合う行）。コピー文字列を持たない列は絞り込めません。
        /// </summary>
        private IReadOnlyList<TEntry> Filtered(IReadOnlyList<TEntry> source)
        {
            bool any = false;
            for (int c = 0; c < m_ColumnFilters.Length; c++)
            {
                if (!string.IsNullOrEmpty(m_ColumnFilters[c]) && m_CopyTexts[c] != null) any = true;
            }

            if (!any) return source;

            var result = new List<TEntry>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                bool match = true;
                for (int c = 0; c < m_ColumnFilters.Length && match; c++)
                {
                    string filter = m_ColumnFilters[c];
                    if (string.IsNullOrEmpty(filter) || m_CopyTexts[c] == null) continue;
                    string text = m_CopyTexts[c](source[i]) ?? string.Empty;
                    match = text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
                }

                if (match) result.Add(source[i]);
            }

            return result;
        }

        internal void SetColumnFilterForTests(int column, string text)
        {
            m_ColumnFilters[column] = text;
            SetEntries(m_Source);
        }

        internal string ColumnFilterSummary()
        {
            var terms = new List<string>();
            for (int column = 0; column < m_ColumnFilters.Length; column++)
            {
                if (!string.IsNullOrEmpty(m_ColumnFilters[column]))
                    terms.Add(m_Columns[column].Label + " = " + m_ColumnFilters[column]);
            }
            return string.Join(" · ", terms);
        }

        internal void ClearColumnFilters()
        {
            Array.Clear(m_ColumnFilters, 0, m_ColumnFilters.Length);
            SetEntries(m_Source);
        }

        /// <summary>表の件数（列の絞り込み後）。</summary>
        public int DisplayedCount => m_Entries.Count;

        private IReadOnlyList<TEntry> Sorted(IReadOnlyList<TEntry> source)
        {
            if (m_SortColumn < 0 || m_SortColumn >= m_Comparisons.Length || m_Comparisons[m_SortColumn] == null)
                return source;

            // 安定ソート（同じ値の行は元の並びを保つ）。List.Sort は不安定なので位置を添えて比べる。
            var indexed = new List<KeyValuePair<int, TEntry>>(source.Count);
            for (int i = 0; i < source.Count; i++) indexed.Add(new KeyValuePair<int, TEntry>(i, source[i]));
            Comparison<TEntry> compare = m_Comparisons[m_SortColumn];
            int direction = m_SortDescending ? -1 : 1;
            indexed.Sort((a, b) =>
            {
                int c = direction * compare(a.Value, b.Value);
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            var result = new List<TEntry>(indexed.Count);
            foreach (KeyValuePair<int, TEntry> pair in indexed) result.Add(pair.Value);
            return result;
        }

        /// <summary>ヘッダーのクリック: 昇順、降順、元の並び、の順。並び替えできない列は何もしません。</summary>
        private void ToggleSort(int column)
        {
            if (m_Comparisons[column] == null) return;
            if (m_SortColumn != column)
            {
                m_SortColumn = column;
                m_SortDescending = false;
            }
            else if (!m_SortDescending)
            {
                m_SortDescending = true;
            }
            else
            {
                m_SortColumn = -1;
                m_SortDescending = false;
            }

            SetEntries(m_Source);
        }

        internal void SetSortForTests(int column, bool descending)
        {
            m_SortColumn = column;
            m_SortDescending = descending;
            SetEntries(m_Source);
        }

        internal IReadOnlyList<TEntry> DisplayedEntriesForTests => m_Entries;

        /// <summary>選んだ行をタブ区切りの 1 行にします。選んでいなければ null です。</summary>
        public string SelectedRowText()
        {
            if (m_SelectedIndex < 0 || m_SelectedIndex >= m_Entries.Count) return null;
            TEntry entry = m_Entries[m_SelectedIndex];
            var parts = new string[m_Columns.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                Func<TEntry, string> text = m_CopyTexts[i];
                parts[i] = text != null ? text(entry) ?? string.Empty : string.Empty;
            }

            return string.Join("\t", parts);
        }

        private void HandleCopy(Rect outerRect)
        {
            Event e = Event.current;
            string focused = GUI.GetNameOfFocusedControl();
            bool filterFocused = !string.IsNullOrEmpty(focused) && focused.StartsWith("OmniGridFilter", StringComparison.Ordinal);
            if (e.type == EventType.KeyDown && (e.control || e.command) && e.keyCode == KeyCode.C &&
                !filterFocused && outerRect.Contains(e.mousePosition))
            {
                string text = SelectedRowText();
                if (text != null)
                {
                    EditorGUIUtility.systemCopyBuffer = text;
                    e.Use();
                }
            }
        }

        /// <summary>
        /// EditorGUILayout フロー内で1行呼ぶだけで、ヘッダー付きスクロール可能な一覧を描画します。
        /// </summary>
        public void DrawLayout(float minHeight = 120f, bool fitWidth = false)
        {
            Rect outerRect = EditorGUILayout.GetControlRect(
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true),
                GUILayout.MinHeight(minHeight + HeaderHeight + FilterRowHeight));

            Rect headerRect = new(outerRect.x, outerRect.y, outerRect.width, HeaderHeight);
            Rect filterRect = new(outerRect.x, outerRect.y + HeaderHeight, outerRect.width, FilterRowHeight);
            Rect bodyRect = new(
                outerRect.x, outerRect.y + HeaderHeight + FilterRowHeight,
                outerRect.width, outerRect.height - HeaderHeight - FilterRowHeight);

            ResolveColumnWidths(outerRect.width, fitWidth);
            float contentWidth = SumWidths();
            float contentHeight = m_Entries.Count * m_RowHeight;
            Rect contentRect = new(0f, 0f, Mathf.Max(contentWidth, bodyRect.width), Mathf.Max(contentHeight, bodyRect.height));

            DrawHeader(headerRect);
            DrawFilterRow(filterRect);
            HandleCopy(outerRect);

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
        private void ResolveColumnWidths(float totalWidth, bool fitWidth)
        {
            if (fitWidth)
            {
                totalWidth = Mathf.Max(0f, totalWidth - GUI.skin.verticalScrollbar.fixedWidth);
                FitUnresizedColumns(totalWidth);
            }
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

        private void FitUnresizedColumns(float available)
        {
            float desired = 0f;
            float flexible = 0f;
            for (int index = 0; index < m_Columns.Length; index++)
            {
                OmniGridColumn column = m_Columns[index];
                if (m_ColumnManuallyResized[index] || !column.CanResize)
                {
                    desired += m_ColumnWidths[index];
                    continue;
                }
                desired += column.AutoResize ? column.MinWidth : column.Width;
                if (!column.AutoResize) flexible += column.Width - column.MinWidth;
            }
            float fraction = flexible > 0f ? Mathf.Clamp01(1f - (desired - available) / flexible) : 1f;
            for (int index = 0; index < m_Columns.Length; index++)
            {
                OmniGridColumn column = m_Columns[index];
                if (!m_ColumnManuallyResized[index] && column.CanResize)
                    m_ColumnWidths[index] = Mathf.Lerp(column.MinWidth, column.Width, fraction);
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
                string arrow = m_SortColumn == i ? (m_SortDescending ? " \u25BC" : " \u25B2") : string.Empty;
                GUI.Label(cellRect, m_Columns[i].Label + arrow, EditorStyles.boldLabel);
                if (m_Comparisons[i] != null)
                {
                    // 並び替えできる列は、ヘッダーのクリックで切り替える（リサイズの取っ手の上は除く）。
                    Rect clickRect = new(cellRect.x, cellRect.y, Mathf.Max(0f, cellRect.width - ResizeHandleWidth), cellRect.height);
                    EditorGUIUtility.AddCursorRect(clickRect, MouseCursor.Link);
                    if (Event.current.type == EventType.MouseDown && Event.current.button == 0 &&
                        clickRect.Contains(Event.current.mousePosition))
                    {
                        ToggleSort(i);
                        Event.current.Use();
                    }
                }

                if (m_Columns[i].CanResize)
                {
                    Rect handleRect = new(cellRect.xMax - ResizeHandleWidth * 0.5f, 0f, ResizeHandleWidth, headerRect.height);
                    DrawColumnResizeHandle(i, handleRect);
                }

                x += width;
            }

            GUI.EndGroup();
        }

        /// <summary>ヘッダーの下の、列ごとの絞り込み欄です。Ctrl+C のコピーを邪魔しないよう、欄にフォーカスがあるときはコピーしません。</summary>
        private void DrawFilterRow(Rect filterRect)
        {
            GUI.BeginGroup(filterRect);
            float x = -m_ScrollPos.x;
            bool changed = false;
            for (int i = 0; i < m_Columns.Length; i++)
            {
                float width = m_ColumnWidths[i];
                if (m_CopyTexts[i] != null && width > 24f)
                {
                    Rect fieldRect = new(x + 2f, 2f, width - 6f, filterRect.height - 4f);
                    GUI.SetNextControlName("OmniGridFilter" + i);
                    string before = m_ColumnFilters[i] ?? string.Empty;
                    string after = GUI.TextField(fieldRect, before, EditorStyles.toolbarSearchField);
                    if (!string.Equals(before, after, StringComparison.Ordinal))
                    {
                        m_ColumnFilters[i] = after;
                        changed = true;
                    }
                }

                x += width;
            }

            GUI.EndGroup();
            if (changed) SetEntries(m_Source);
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
