using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// Rendererを持たない中身の詰まった対象（頂点を実行時に生成する惑星の地表など）が、
    /// 「この球の内側なら確実に物の中」という範囲を宣言するための契約です。
    /// <para>
    /// カメラが物の内側にあると、面が全部裏向きになり、Game ViewにもScene Viewにも何も写りません。
    /// 利用者がそれに気づけるよう、Editorはカメラがこの球の内側にあるかを確かめて知らせます
    /// （2026-11-24、Moonの保存されたカメラが月の中心にあり、何も写らなかった）。
    /// 地形の谷の底に立つ目を内側と誤らないよう、半径は表面の一番低い所より内側にします。
    /// </para>
    /// </summary>
    public interface ISolidVolumeSource
    {
        /// <summary>
        /// この対象のTransformを基準にしたローカル空間の、確実に内側の球を返します。
        /// </summary>
        /// <param name="center">ローカル座標の中心（メートル）。</param>
        /// <param name="innerRadius">ローカル座標の半径（メートル）。表面の一番低い所より小さい値です。</param>
        /// <returns>有効な球を返せた場合はtrueです。</returns>
        bool TryGetSolidLocalSphere(out global::UnityEngine.Vector3 center, out float innerRadius);
    }
}
