using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 「どのカメラを描画するか」と「どこを中心にワープするか」を分離するための
    /// カメラ単位のレジストリです。
    /// <para>
    /// <see cref="RadialGlobalRenderSystem"/> は通常、描画中カメラ自身の
    /// <see cref="RadialCamera"/> をワープ元にします。Debug MiniMap のように
    /// 「カメラAの投影を適用した世界を、カメラBから外部観察する」場合は、観察カメラ自身に
    /// ドライバを持たせず、本レジストリで観察カメラと投影中心ドライバを対応付けます。
    /// </para>
    /// <para>
    /// 観察カメラにドライバを持たせない点が重要です。共有 Unity Transform を書き換える
    /// システムはどれも <c>camera.GetComponent&lt;RadialCamera&gt;()</c> を要求し、
    /// 本レジストリを参照しません。したがって観察カメラはそれらの対象外となり、
    /// 「観察用の Unity 座標を共有 Transform へ書き込まない」ことが構造的に保証されます。
    /// </para>
    /// <para>
    /// 既存の <see cref="RadialGlobalRenderSystem.SceneViewDriverProvider"/>（単一スロット）は
    /// 変更しません。本レジストリは解決順序の中間に入り、登録の無いカメラでは
    /// 従来どおり Provider が呼ばれます。
    /// </para>
    /// <para>
    /// <b>現状の注記</b>: 本レジストリへ登録する<c>Register</c>系のAPIは、想定利用者
    /// （Debug MiniMap機能）が未実装のため呼び出し元がなく削除済みです。そのため
    /// <see cref="TryResolve"/>は構造的に常に登録なし（false）を返します——削除はしていません。
    /// 描画のホットパス（毎フレーム呼び出し）に組み込まれているためで、将来この機能を
    /// 実装する場合の受け口として残しています。
    /// </para>
    /// </summary>
    public static class RadialGlobalWarpSourceRegistry
    {
        private static readonly Dictionary<Camera, RadialWarpSource> s_Entries = new();

        /// <summary>
        /// 指定カメラのワープ元を解決します。
        /// </summary>
        /// <param name="camera">描画中のカメラ。</param>
        /// <param name="source">解決したワープ元。失敗時は <see cref="RadialWarpSource.None"/>。</param>
        /// <returns>有効な登録が見つかった場合は true。</returns>
        public static bool TryResolve(Camera camera, out RadialWarpSource source)
        {
            source = RadialWarpSource.None;

            if (camera == null || s_Entries.Count == 0)
            {
                return false;
            }

            if (!s_Entries.TryGetValue(camera, out RadialWarpSource entry))
            {
                return false;
            }

            // 破棄済みドライバや無効化されたドライバは「登録なし」として扱い、
            // 従来の解決経路（SceneViewDriverProvider）へフォールバックさせます。
            if (!entry.HasDriver)
            {
                return false;
            }

            source = entry;
            return true;
        }
    }
}
