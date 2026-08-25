using System.Collections.Generic;
using Omni.Core;

namespace Omni
{
    /// <summary>
    /// CameraCombinationVerification のような並列比較で、各Origin Focusの位置を
    /// グローバルFloat Originから分離して記録します。
    /// <para>
    /// このレジストリはEditorの比較モードだけが登録します。シーン・Prefabへ値を保存せず、
    /// 通常のゲームプレイで使う<see cref="OriginFocus"/>の挙動を変更しません。
    /// </para>
    /// </summary>
    public static class ComparisonLocalOriginRegistry
    {
        private static readonly Dictionary<OriginFocus, LogicalPosition3> LocalOrigins = new();

        /// <summary>比較用の局所Originを開始します。</summary>
        public static void Activate(OriginFocus focus)
        {
            if (focus == null)
            {
                return;
            }

            LocalOrigins.TryAdd(focus, LogicalFloatOrigin.Origin);
            OriginFocus.ReleaseGlobalFocusForComparison(focus);
        }

        /// <summary>比較用の局所Originを解除します。</summary>
        public static void Deactivate(OriginFocus focus)
        {
            if (focus == null)
            {
                return;
            }

            LocalOrigins.Remove(focus);
        }

        /// <summary>全比較用局所Originを解除します。</summary>
        public static void DeactivateAll()
        {
            LocalOrigins.Clear();
        }

        /// <summary>
        /// Focusを局所Originへ反映します。登録されていないFocusはfalseを返します。
        /// </summary>
        public static bool TryUpdate(OriginFocus focus, in LogicalPosition3 logicalFocus)
        {
            if (focus == null || !LocalOrigins.ContainsKey(focus))
            {
                return false;
            }

            LocalOrigins[focus] = logicalFocus;
            return true;
        }

        /// <summary>登録済みFocusの局所Originを取得します。</summary>
        public static bool TryGet(OriginFocus focus, out LogicalPosition3 origin) =>
            LocalOrigins.TryGetValue(focus, out origin);
    }
}
