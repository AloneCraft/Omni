using System.Collections.Generic;
using UnityEngine;

namespace ScaleSpace.Render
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
    /// <see cref="RadialTransformSyncSystem"/> と <see cref="RadialLodSystem"/> は
    /// どちらも <c>camera.GetComponent&lt;RadialCamera&gt;()</c> を要求し、本レジストリを
    /// 参照しません。したがって観察カメラは両システムの対象外となり、
    /// 「観察用の Unity 座標を共有 Transform へ書き込まない」ことが構造的に保証されます。
    /// </para>
    /// <para>
    /// 既存の <see cref="RadialGlobalRenderSystem.SceneViewDriverProvider"/>（単一スロット）は
    /// 変更しません。本レジストリは解決順序の中間に入り、登録の無いカメラでは
    /// 従来どおり Provider が呼ばれます。
    /// </para>
    /// </summary>
    public static class RadialGlobalWarpSourceRegistry
    {
        private readonly struct Entry
        {
            public readonly RadialCamera Driver;

            /// <summary>
            /// カリング行列の上書きを行うかどうか。外部観察カメラでは false にします
            /// （観察カメラの near/far をドライバのカーブで逆写像しても幾何的な意味が無く、
            /// 過剰カリングの原因になるため）。
            /// </summary>
            public readonly bool ApplyCullingMatrixOverride;

            public Entry(RadialCamera driver, bool applyCullingMatrixOverride)
            {
                Driver = driver;
                ApplyCullingMatrixOverride = applyCullingMatrixOverride;
            }
        }

        private static readonly Dictionary<Camera, Entry> s_Entries = new();

        /// <summary>現在の登録数です。テストと診断のために公開しています。</summary>
        public static int Count => s_Entries.Count;

        /// <summary>
        /// 観察カメラに対するワープ元ドライバを登録します。同じカメラを再登録すると上書きします。
        /// </summary>
        /// <param name="camera">ワープ元を差し替えたいカメラ。null は無視します。</param>
        /// <param name="driver">ワープ中心とカーブを供給するドライバ。null は無視します。</param>
        /// <param name="applyCullingMatrixOverride">
        /// カリング行列の上書きを許可するかどうか。外部観察カメラでは false を指定します。
        /// </param>
        public static void Register(
            Camera camera,
            RadialCamera driver,
            bool applyCullingMatrixOverride = true)
        {
            if (camera == null || driver == null)
            {
                return;
            }

            s_Entries[camera] = new Entry(driver, applyCullingMatrixOverride);
        }

        /// <summary>
        /// 登録を解除します。未登録のカメラを渡しても安全です。
        /// </summary>
        /// <param name="camera">解除するカメラ。</param>
        public static void Unregister(Camera camera)
        {
            if (camera == null)
            {
                return;
            }

            s_Entries.Remove(camera);
        }

        /// <summary>
        /// 指定カメラのワープ元を解決します。
        /// </summary>
        /// <param name="camera">描画中のカメラ。</param>
        /// <param name="driver">解決したドライバ。失敗時は null。</param>
        /// <param name="applyCullingMatrixOverride">カリング行列を上書きしてよいか。失敗時は true。</param>
        /// <returns>有効な登録が見つかった場合は true。</returns>
        public static bool TryResolve(
            Camera camera,
            out RadialCamera driver,
            out bool applyCullingMatrixOverride)
        {
            driver = null;
            applyCullingMatrixOverride = true;

            if (camera == null || s_Entries.Count == 0)
            {
                return false;
            }

            if (!s_Entries.TryGetValue(camera, out Entry entry))
            {
                return false;
            }

            // 破棄済みドライバや無効化されたドライバは「登録なし」として扱い、
            // 従来の解決経路（SceneViewDriverProvider）へフォールバックさせます。
            if (entry.Driver == null || !entry.Driver.enabled)
            {
                return false;
            }

            driver = entry.Driver;
            applyCullingMatrixOverride = entry.ApplyCullingMatrixOverride;
            return true;
        }

        /// <summary>
        /// カメラまたはドライバが破棄された項目を取り除きます。
        /// Domain Reload やシーン遷移の後に呼びます。
        /// </summary>
        public static void Prune()
        {
            if (s_Entries.Count == 0)
            {
                return;
            }

            List<Camera> stale = null;
            foreach (KeyValuePair<Camera, Entry> pair in s_Entries)
            {
                if (pair.Key != null && pair.Value.Driver != null)
                {
                    continue;
                }

                stale ??= new List<Camera>();
                stale.Add(pair.Key);
            }

            if (stale == null)
            {
                return;
            }

            for (int i = 0; i < stale.Count; i++)
            {
                s_Entries.Remove(stale[i]);
            }
        }

        /// <summary>
        /// 全ての登録を破棄します。主にテストの後始末で使います。
        /// </summary>
        public static void Clear()
        {
            s_Entries.Clear();
        }
    }
}
