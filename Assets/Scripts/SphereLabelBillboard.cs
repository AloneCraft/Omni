using ScaleSpace.Render;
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
/// <b>ここで書くのは常に実座標です。</b>対数(Radial)ワープは
/// <see cref="RadialGlobalRenderSystem.SetRigidAnchorWarp"/> でGPU側の剛体アンカーモードへ
/// 委譲します。球は直径が極端に大きい場合があり、ラベルのローカル矩形が親スケールで実空間では
/// 巨大な範囲へ広がるため、GPUのper-vertexワープにそのまま任せると頂点ごとに圧縮率がバラバラに
/// なって文字が崩れます(実測で確認済み)。剛体アンカーモードはアンカー1点だけを写像し、局所形状を
/// 剛体＋等方スケールで運ぶので、この不整合が起きません。
/// </para>
/// <para>
/// 写像をCPUでやってはいけません。<see cref="Camera.current"/>はシーンビューでは
/// シーンビューカメラであり、そこに<c>RadialCamera</c>は付いていません(実ワープ元は
/// 隠しアンカーか基準カメラ)。CPU側で<c>camera.GetComponent&lt;RadialCamera&gt;()</c>から
/// ドライバを引こうとすると、シーンビューでは必ずnullになってワープが一度も走らず、
/// ラベルだけ実座標に取り残されて球の裏に隠れます(実際に踏んだ不具合)。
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
    private MeshRenderer m_LabelRenderer;

    private void OnWillRenderObject()
    {
        Camera camera = Camera.current;
        Transform parent = transform.parent;
        if (camera == null || parent == null)
        {
            return;
        }

        this.MarkRigidAnchor();
        this.PositionOnSphereSurface(camera, parent);
    }

    /// <summary>
    /// このラベルをGPU側の剛体アンカーワープ対象として登録します。
    /// Play中はマテリアルがランタイムクローンへ差し替えられ続けるため、毎フレーム書き直します。
    /// </summary>
    /// <remarks>
    /// <see cref="RadialGlobalRenderSystem.SetWarpExcluded"/>と併用してはいけません。除外すると
    /// 収集対象から外れ、剛体パラメータを書く経路(WriteCameraScopedRadialTransform)自体が
    /// 走らなくなります。
    /// </remarks>
    private void MarkRigidAnchor()
    {
        if (this.m_LabelRenderer == null)
        {
            this.m_LabelRenderer = GetComponent<MeshRenderer>();
        }

        if (this.m_LabelRenderer == null)
        {
            return;
        }

        RadialGlobalRenderSystem.SetRigidAnchorWarp(this.m_LabelRenderer, true);
    }

    /// <summary>
    /// 球面上のカメラ最寄り点へ実座標で配置し、カメラの方を向けます。
    /// </summary>
    private void PositionOnSphereSurface(Camera camera, Transform parent)
    {
        Vector3 toCamera = camera.transform.position - parent.position;
        if (toCamera.sqrMagnitude < 1e-12f)
        {
            return;
        }

        Vector3 localDirection = parent.InverseTransformDirection(toCamera.normalized);
        transform.localPosition = localDirection * 0.5f;
        transform.localScale = Vector3.one;

        // 表側がカメラを向くようにします。Root の傾き（ApplyRootTilt）の影響を受けないよう、
        // ローカル回転ではなく世界回転を直接書きます。
        transform.rotation = Quaternion.LookRotation(-toCamera, camera.transform.up);
    }
}
