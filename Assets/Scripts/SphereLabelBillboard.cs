using UnityEngine;

/// <summary>
/// 親球の表面上の、カメラに最も近い点へ自分を配置し、常にカメラの方を向く軽量なビルボードです。
/// </summary>
/// <remarks>
/// <para>
/// 親（球）は一様スケール(直径)のみを持つ想定です。<see cref="Transform.InverseTransformDirection"/>
/// は回転だけを打ち消すため、これで求めたローカル方向をそのまま半径0.5倍すれば、非一様スケール由来の
/// 歪みなしに球面上の点になります。
/// </para>
/// <para>
/// 対数(Radial)ワープは一切関知しません。ここで書くのは常に実座標です。ラベルのマテリアルが
/// Omni の対数変換済みマテリアルであれば、球と同じ GPU 頂点シェーダーが実座標を見た目の位置へ
/// 変換するため、C# 側で見た目の位置を計算する必要がありません。
/// </para>
/// <para>
/// 更新は <see cref="OnWillRenderObject"/> で行います。実際にこのオブジェクトを描画しようとしている
/// カメラの直前に呼ばれる標準のビルボード手法で、Editor のシーンビュー・Game ビュー・ビルドの
/// どれでも同じコードパスで動きます（Update 系メソッドでは「今どのカメラが描画中か」を
/// 一般的な方法では知れません）。
/// </para>
/// </remarks>
[ExecuteAlways]
public sealed class SphereLabelBillboard : MonoBehaviour
{
    private void OnWillRenderObject()
    {
        Camera camera = Camera.current;
        Transform parent = transform.parent;
        if (camera == null || parent == null)
        {
            return;
        }

        Vector3 toCamera = camera.transform.position - parent.position;
        if (toCamera.sqrMagnitude < 1e-12f)
        {
            return;
        }

        Vector3 localDirection = parent.InverseTransformDirection(toCamera.normalized);
        transform.localPosition = localDirection * 0.5f;

        // 表側がカメラを向くようにします。Root の傾き（ApplyRootTilt）の影響を受けないよう、
        // ローカル回転ではなく世界回転を直接書きます。
        transform.rotation = Quaternion.LookRotation(-toCamera, camera.transform.up);
    }
}
