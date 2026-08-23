using Omni.Localization;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// このシーンルートを Float Origin のリベース対象から外します。
    /// <para>
    /// リベースは「除外規則に該当しないシーンルートをすべて動かす」という
    /// opt-out 方式です。opt-in にしないのは、Float Origin が
    /// <b>世界全体が一緒に動くことでのみ正しい</b>仕組みだからです。
    /// 一部だけ動くと相対位置が破綻し、しかも遠くまで移動した後で初めて
    /// 発覚します。opt-in は「プロップを1つ足してマーカーを付け忘れた」だけで
    /// それを引き起こしますが、opt-out の失敗（除外し忘れ）は
    /// 「余計な物が動いた」で済み、目に見えて診断できます。
    /// </para>
    /// <para>
    /// 付ける先の例: リベースで動かしたくない固定の演出装置、
    /// ワールド絶対座標を前提に組まれた外部アセットなど。
    /// </para>
    /// </summary>
    [AddComponentMenu("Omni/Logical Float Origin Ignore")]
    [DisallowMultipleComponent]
    public sealed class LogicalFloatOriginIgnore : MonoBehaviour
    {
        private void OnValidate()
        {
            // ルート以外に付けても効果がありません。シフトはルート単位で行うため、
            // 子に付けても親ごと動いてしまいます。
            if (transform.parent != null)
            {
                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s {1} has no effect. Since the Float Origin shift is done per scene " +
                        "root, attach this component to the root GameObject as well.",
                        name, nameof(LogicalFloatOriginIgnore)),
                    this);
            }
        }
    }
}
