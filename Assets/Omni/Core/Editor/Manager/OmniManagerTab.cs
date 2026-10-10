using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni Manager のタブが実装すべきインターフェースです。
    /// 新規タブを追加するときはこれを実装し、<see cref="OmniManagerWindow.s_Tabs"/> に追加してください。
    /// </summary>
    public interface IOmniManagerTab
    {
        /// <summary>タブの表示名です。</summary>
        string DisplayName { get; }

        /// <summary>タブが選択されたときに呼ばれます。</summary>
        void OnEnable();

        /// <summary>タブが非選択になったときに呼ばれます。</summary>
        void OnDisable();

        /// <summary>タブの内容を描画します。</summary>
        void OnGUI();

        /// <summary>表示データを再読み込みします。</summary>
        void Refresh();

        /// <summary>ホストウィンドウを設定します。即時再描画用です。</summary>
        void SetHostWindow(EditorWindow window);
    }
}
