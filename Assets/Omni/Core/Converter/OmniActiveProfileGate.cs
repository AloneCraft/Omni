using System;

namespace Omni.Converter
{
    /// <summary>
    /// 有効にした同梱の写しが、今の Unity・URP・Omni に合うかを確かめる入口です。
    /// 判定の中身は <c>Omni.Manager</c> が登録します。合わない時は、切り替えとビルドを始めません。
    /// </summary>
    internal static class OmniActiveProfileGate
    {
        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
        internal static Func<string> Check;

        /// <summary>合わない理由を返します。問題が無ければ null です。</summary>
        internal static string Problem() => Check?.Invoke();
    }
}
