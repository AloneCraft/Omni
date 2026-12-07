using System;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>OmniGridView の並び替え（安定）、選択の維持、行のコピー文字列を確かめます（描画は見ません）。</summary>
    [TestFixture]
    public sealed class OmniGridViewTests
    {
        private sealed class Row
        {
            public string Name;
            public int Count;
        }

        private static OmniGridView<Row> Create()
        {
            var columns = new[]
            {
                OmniGridView<Row>.Column("Name", 100f),
                OmniGridView<Row>.Column("Count", 50f),
            };
            var drawers = new OmniGridView<Row>.CellDrawer[] { (_, _, _) => { }, (_, _, _) => { } };
            var comparisons = new Comparison<Row>[]
            {
                (a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal),
                (a, b) => a.Count.CompareTo(b.Count),
            };
            var copy = new Func<Row, string>[] { r => r.Name, r => r.Count.ToString() };
            return new OmniGridView<Row>(columns, drawers, 18f, comparisons, copy);
        }

        private static readonly Row[] Rows =
        {
            new Row { Name = "b", Count = 2 }, new Row { Name = "a", Count = 2 }, new Row { Name = "c", Count = 1 },
        };

        [Test]
        public void Sort_IsStable_AndSupportsDescending()
        {
            OmniGridView<Row> grid = Create();
            grid.SetEntries(Rows);

            grid.SetSortForTests(1, false);
            Assert.That(grid.DisplayedEntriesForTests[0].Name, Is.EqualTo("c"));
            // 同じ Count の b と a は、元の並び（b、a）のまま。
            Assert.That(grid.DisplayedEntriesForTests[1].Name, Is.EqualTo("b"));
            Assert.That(grid.DisplayedEntriesForTests[2].Name, Is.EqualTo("a"));

            grid.SetSortForTests(0, true);
            Assert.That(grid.DisplayedEntriesForTests[0].Name, Is.EqualTo("c"));
            Assert.That(grid.DisplayedEntriesForTests[2].Name, Is.EqualTo("a"));

            grid.SetSortForTests(-1, false);
            Assert.That(grid.DisplayedEntriesForTests[0].Name, Is.EqualTo("b"), "並び替えを外すと元の並びへ戻る");
        }

        [Test]
        public void ColumnFilter_KeepsRowsThatMatchEveryFilledColumn_CaseInsensitively()
        {
            OmniGridView<Row> grid = Create();
            grid.SetEntries(Rows);
            grid.SetColumnFilterForTests(0, "A");
            Assert.That(grid.DisplayedCount, Is.EqualTo(1));
            grid.SetColumnFilterForTests(0, "");
            grid.SetColumnFilterForTests(1, "2");
            Assert.That(grid.DisplayedCount, Is.EqualTo(2));
            grid.SetColumnFilterForTests(0, "b");
            Assert.That(grid.DisplayedCount, Is.EqualTo(1));
            Assert.That(grid.ColumnFilterSummary(), Is.EqualTo("Name = b · Count = 2"));
            grid.ClearColumnFilters();
            Assert.That(grid.ColumnFilterSummary(), Is.Empty);
            Assert.That(grid.DisplayedCount, Is.EqualTo(3));
        }

        [Test]
        public void Selection_FollowsTheSameEntryAcrossSorting_AndCopyTextIsTabSeparated()
        {
            OmniGridView<Row> grid = Create();
            grid.SetEntries(Rows);
            grid.SetSelection(new[] { 1 });
            Assert.That(grid.SelectedRowText(), Is.EqualTo("a\t2"));

            grid.SetSortForTests(1, false);
            Assert.That(grid.SelectedRowText(), Is.EqualTo("a\t2"), "並びが変わっても、選んだ項目は同じ");

            grid.SetEntries(new[] { Rows[2] });
            Assert.That(grid.SelectedRowText(), Is.Null, "一覧から消えた項目は選択を外す");
        }
    }
}
