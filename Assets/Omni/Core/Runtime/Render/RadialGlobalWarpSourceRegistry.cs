using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 「どのカメラを描画するか」と「どこを中心にワープするか」を分離するための
    /// カメラ単位のレジストリです。
    /// <para>
    /// <see cref="RadialGlobalRenderSystem"/> は通常、描画中カメラ自身の
    /// <see cref="RadialCamera"/> をワープ元にします。観察カメラのように
    /// 「カメラAの投影を適用した世界を、カメラBから外部観察する」場合は、観察カメラ自身に
    /// ドライバを持たせず、本レジストリで観察カメラと投影中心ドライバを対応付けます
    /// （<c>Omni.Observer.RadialObserverRig</c> が利用します）。
    /// </para>
    /// <para>
    /// 観察カメラにドライバを持たせない点が重要です。共有 Unity Transform を書き換える
    /// システムはどれも <c>camera.GetComponent&lt;RadialCamera&gt;()</c> を要求し、
    /// 本レジストリを参照しません。したがって観察カメラはそれらの対象外となり、
    /// 「観察用の Unity 座標を共有 Transform へ書き込まない」ことが構造的に保証されます。
    /// </para>
    /// <para>
    /// 登録時にはワープ元のほかに、カメラ単位の <see cref="Omni.Logical.SceneViewRenderContext"/>
    /// の供給元を渡せます。Editor の Scene View は <see cref="RadialGlobalRenderSystem.SceneViewContextProvider"/>
    /// でこれを供給しますが、Game／Player の観察カメラにはそれが無いため、同じ契約
    /// （仮想論理視点と比較モード）をここから渡します。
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
            public readonly RadialWarpSource Source;
            public readonly Func<Camera, Omni.Logical.SceneViewRenderContext> ContextProvider;

            public Entry(
                RadialWarpSource source,
                Func<Camera, Omni.Logical.SceneViewRenderContext> contextProvider)
            {
                Source = source;
                ContextProvider = contextProvider;
            }
        }

        private static readonly Dictionary<Camera, Entry> s_Entries = new();

        /// <summary>
        /// 登録済みのカメラ数です。0 のときは描画のホットパスが即座に抜けます。
        /// </summary>
        public static int Count => s_Entries.Count;

        /// <summary>
        /// 指定カメラのワープ元と、描画時に使う仮想論理視点の供給元を登録します。
        /// 同じカメラへの再登録は上書きです。
        /// </summary>
        /// <param name="camera">観察カメラ。nullは無視します。</param>
        /// <param name="source">ワープ元。ドライバを持たない値（<see cref="RadialWarpSource.None"/>）は登録せず、既存の登録を外します。</param>
        /// <param name="contextProvider">
        /// 描画のたびに呼ぶ仮想論理視点の供給元です。nullなら視点は供給せず、
        /// カメラのTransformから論理位置を解決する従来の経路になります。
        /// </param>
        public static void Register(
            Camera camera,
            in RadialWarpSource source,
            Func<Camera, Omni.Logical.SceneViewRenderContext> contextProvider)
        {
            if (camera == null)
            {
                return;
            }

            if (source.Driver == null)
            {
                s_Entries.Remove(camera);
                return;
            }

            s_Entries[camera] = new Entry(source, contextProvider);
        }

        /// <summary>登録を外します。登録が無かった場合は false です。</summary>
        public static bool Unregister(Camera camera)
        {
            return camera != null && s_Entries.Remove(camera);
        }

        /// <summary>
        /// 指定カメラのワープ元を解決します。
        /// </summary>
        /// <param name="camera">描画中のカメラ。</param>
        /// <param name="source">解決したワープ元。失敗時は <see cref="RadialWarpSource.None"/>。</param>
        /// <returns>有効な登録が見つかった場合は true。</returns>
        public static bool TryResolve(Camera camera, out RadialWarpSource source)
        {
            return TryResolve(camera, out source, out _);
        }

        /// <summary>
        /// 指定カメラのワープ元と仮想論理視点を解決します。
        /// </summary>
        /// <param name="camera">描画中のカメラ。</param>
        /// <param name="source">解決したワープ元。失敗時は <see cref="RadialWarpSource.None"/>。</param>
        /// <param name="context">
        /// 供給元が登録されていればその値、無ければ <see cref="Omni.Logical.SceneViewRenderContext.None"/>。
        /// </param>
        /// <returns>有効な登録が見つかった場合は true。</returns>
        public static bool TryResolve(
            Camera camera,
            out RadialWarpSource source,
            out Omni.Logical.SceneViewRenderContext context)
        {
            source = RadialWarpSource.None;
            context = Omni.Logical.SceneViewRenderContext.None;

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
            if (!entry.Source.HasDriver)
            {
                return false;
            }

            source = entry.Source;
            if (entry.ContextProvider != null)
            {
                context = entry.ContextProvider(camera);
            }

            return true;
        }

        /// <summary>全登録を外します。テストの後始末用です。</summary>
        internal static void Clear()
        {
            s_Entries.Clear();
        }
    }
}
