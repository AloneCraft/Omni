using Omni;
using UnityEditor;

namespace Omni.Editor
{
    /// <summary>
    /// Edit ModeではFloat Originリベースを行わないことをRuntime側へ通知します。
    /// Transformは通常Unity表示用の永続スナップショットであり、Scene View移動に応じて
    /// 書き換える対象ではありません。
    /// </summary>
    [InitializeOnLoad]
    internal static class EditModeOriginGuard
    {
        /// <summary>Editorの能動的なOriginリベースは常に無効です。</summary>
        internal static bool IsEnabled => false;

        static EditModeOriginGuard()
        {
            // RuntimeアセンブリはEditorアセンブリを参照できないため、フック越しに固定値を渡します。
            LogicalFloatOriginRebaseSystem.EditModeRebaseArmed = () => false;
        }
    }
}
