using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Omni.SolarSystem.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Development.MenuInventory
{
    /// <summary>Omni の Window メニューと、移動した開発ツールを探すための一覧です。</summary>
    internal sealed class OmniMenuInventoryWindow : EditorWindow
    {
        private const string DevelopmentPrefix = "Window/Omni Development/";
        private const string ProductPrefix = "Window/Omni/";
        private const string MenuPath = DevelopmentPrefix + "Menu Inventory";
        private static readonly Entry[] Moved =
        {
            new Entry(ProductPrefix + "Solar Catalog/Show", "編集中の太陽系で天体を探す",
                "SolarSystem の Scene View チュートリアル"),
            new Entry(ProductPrefix + "Solar Catalog/Status", "カタログの状態を Console に出力する",
                "Menu Inventory > Status", () => Debug.Log(SolarCatalogSceneViewCommands.Status())),
            new Entry(ProductPrefix + "SolarSystem/Author Mars Dust", "火星の粉塵素材と Scene 参照を更新する",
                "Menu Inventory > Author Mars Dust", SolarMarsDustAuthoring.AuthorMenu,
                "Graph・テクスチャを生成し、SolarSystem の Scene 参照を更新します。"),
            new Entry(ProductPrefix + "SolarSystem/Capture Dust Scale Comparison", "粉塵のスケール差を撮影する",
                "Menu Inventory > Capture Dust Scale Comparison", SolarDustScaleCapture.CaptureMenu,
                "一時的に Play に入り、撮影結果を TestResults に保存します。"),
        };

        private Entry[] m_Entries;
        private ToolbarSearchField m_Search;
        private DropdownField m_Filter;
        private ScrollView m_Rows;

#if OMNI_DEVELOPMENT
        [MenuItem(MenuPath)]
#endif
        private static void Open() => GetWindow<OmniMenuInventoryWindow>("Omni Menu Inventory");

        public void CreateGUI()
        {
            this.m_Entries = ReadCurrentMenus().Concat(Moved).ToArray();
            this.rootVisualElement.Clear();
            this.m_Search = new ToolbarSearchField();
            this.m_Filter = new DropdownField("表示", new List<string> { "すべて", "現行メニュー", "統合済み" }, 0);
            this.m_Rows = new ScrollView();
            this.rootVisualElement.Add(this.m_Search);
            this.rootVisualElement.Add(this.m_Filter);
            this.rootVisualElement.Add(this.m_Rows);
            this.m_Search.RegisterValueChangedCallback(_ => this.Rebuild());
            this.m_Filter.RegisterValueChangedCallback(_ => this.Rebuild());
            this.Rebuild();
        }

        private static IEnumerable<Entry> ReadCurrentMenus()
        {
            return TypeCache.GetMethodsWithAttribute<MenuItem>()
                .SelectMany(method => method.GetCustomAttributes<MenuItem>(false))
                .Where(attribute => !attribute.validate &&
                    (attribute.menuItem.StartsWith(DevelopmentPrefix, StringComparison.Ordinal) ||
                    attribute.menuItem.StartsWith(ProductPrefix, StringComparison.Ordinal)))
                .Select(attribute => attribute.menuItem)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => new Entry(path, DescribeCurrentMenu(path)));
        }

        private static string DescribeCurrentMenu(string path)
        {
            int start = path.StartsWith(DevelopmentPrefix, StringComparison.Ordinal)
                ? DevelopmentPrefix.Length : ProductPrefix.Length;
            string section = path.Substring(start).Split('/')[0];
            if (section.StartsWith("Export ", StringComparison.Ordinal) || section == "Packaging")
                return "配布・パッケージ";
            if (section == "Verification" || section == "Render Comparison")
                return "検証・比較";
            return section == "Debug" ? "メンテナンス" : section;
        }

        private void Rebuild()
        {
            this.m_Rows.Clear();
            foreach (Entry entry in this.m_Entries)
            {
                bool moved = entry.Destination != null;
                if ((this.m_Filter.index == 1 && moved) || (this.m_Filter.index == 2 && !moved) ||
                    !entry.Matches(this.m_Search.value.Trim()))
                    continue;

                var row = new VisualElement();
                row.style.marginBottom = 8;
                row.Add(new Label(entry.Path));
                row.Add(new Label(entry.Purpose));
                if (moved)
                    row.Add(new Label("移動先　" + entry.Destination));
                if (entry.Run != null)
                    row.Add(new Button(() => Execute(entry)) { text = entry.Path.Substring(entry.Path.LastIndexOf('/') + 1) });
                this.m_Rows.Add(row);
            }

            if (this.m_Rows.childCount == 0)
                this.m_Rows.Add(new Label("一致する項目がありません。"));
        }

        private static void Execute(Entry entry)
        {
            string blocked = BlockReason(entry.Confirmation != null);
            if (blocked != null)
            {
                EditorUtility.DisplayDialog("実行できません", blocked, "閉じる");
                return;
            }
            if (entry.Confirmation != null &&
                !EditorUtility.DisplayDialog("Omni 開発ツール", entry.Confirmation, "実行", "キャンセル"))
                return;

            try
            {
                entry.Run();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("実行に失敗しました", exception.Message, "閉じる");
            }
        }

        private static string BlockReason(bool writes)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "Play、コンパイル、インポートが終わってから実行してください。";
            if (writes)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene = SceneManager.GetSceneAt(i);
                    if (scene.isLoaded && (scene.isDirty || string.IsNullOrEmpty(scene.path)))
                        return "開いている Scene を保存してから実行してください。";
                }
            }
            return null;
        }

        /// <summary>棚卸しに表示する項目と、明示的に許可した実行経路です。</summary>
        private sealed class Entry
        {
            internal Entry(string path, string purpose, string destination = null, Action run = null,
                string confirmation = null)
            {
                this.Path = path;
                this.Purpose = purpose;
                this.Destination = destination;
                this.Run = run;
                this.Confirmation = confirmation;
            }

            internal string Path { get; }
            internal string Purpose { get; }
            internal string Destination { get; }
            internal Action Run { get; }
            internal string Confirmation { get; }

            internal bool Matches(string query) =>
                this.Path.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                this.Purpose.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                this.Destination?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
