using Omni;
using Omni.Core;
using UnityEngine;

/// <summary>
/// 論理 Near Clip（<see cref="RadialCamera.nearClip"/>）を対数軸で連続に掃引し、
/// ナノスケールからメガスケールまでを 1 台のカメラで途切れなく見せます。
/// </summary>
/// <remarks>
/// <para>
/// <b>カメラは動かしません。</b>この Scale シーンでは、球の列を生成する Root がカメラ自身の
/// <see cref="Omni.Logical.Transform"/> の子になっており、球の位置はカメラからの相対位置として
/// 定義されています。カメラの位置を動かしても、子である球はそのまま追従してしまい
/// 「近づく」効果になりません。かわりに <see cref="RadialCamera.nearClip"/>（View Scale の
/// 分母）を動かすと、全ての球が同時に描画空間で拡大・縮小され、あたかもカメラが
/// スケールを通り抜けていくように見えます（Powers of Ten と同じ手法）。
/// </para>
/// <para>
/// <c>nearClip</c> をある球の論理距離まで下げると、その球の手前側がちょうど描画空間の
/// Near 平面（<c>Camera.nearClipPlane</c>）に重なります（<see cref="RadialCamera.nearClip"/>
/// の doc 参照）。掃引がその距離を通過する瞬間が、視覚的に「その球のそばを通り過ぎる」
/// 瞬間になります。
/// </para>
/// <para>
/// 実際の対数補間は <see cref="Omni.Logical.Scalar.TryLerpLog2"/>（固定小数点、丸め誤差なし）に
/// 委譲します。<see cref="Omni.Logical.ScaleSweep"/> は経過時間を <c>[0,1]</c> の位相へ畳むだけで、
/// スケール値そのものの補間は担いません。
/// </para>
/// </remarks>
[RequireComponent(typeof(RadialCamera))]
public sealed class ScaleSweepFlyThrough : MonoBehaviour
{
    // Scale.unity の Sphere 列（成長率2、直径 2^-30m 〜 2^24m）の手前・奥それぞれに
    // 少し余裕を持たせた既定値です。2^-31 は最小球（距離 2^-30m）よりわずかに手前、
    // 2^26 は最大球（距離 約2^24.6m）よりわずかに奥になります。
    // LogicalScalarFieldでraw limbをそのまま保持します。2^-31と2^26はいずれも2進有限小数
    // なので、10進文字列の初期値も丸めなしで同じLogical値へ復元されます。
    [SerializeField] [global::UnityEngine.Serialization.FormerlySerializedAs("startLogicalNear")]
private Omni.Logical.ScalarField startNear =
        Omni.Logical.ScalarField.FromString("0.0000000004656612873077392578125");
    [SerializeField] [global::UnityEngine.Serialization.FormerlySerializedAs("endLogicalNear")]
private Omni.Logical.ScalarField endNear =
        Omni.Logical.ScalarField.FromString("67108864");

    [SerializeField] private double durationSeconds = 20.0;

    // trueなら往復し続けます（手動でリセットしなくても繰り返し確認できます）。
    // falseかつloopがfalseなら、終端で止まります。
    [SerializeField] private bool pingPong = true;
    [SerializeField] private bool loop;

    private RadialCamera m_Driver;
    private double m_Elapsed;
    private Omni.Logical.Scalar m_StartNear;
    private Omni.Logical.Scalar m_EndNear;
    private bool m_HasRange;

    private void OnEnable()
    {
        this.m_Driver = this.GetComponent<RadialCamera>();
        this.m_Elapsed = 0.0;
        this.m_StartNear = this.startNear;
        this.m_EndNear = this.endNear;
        this.m_HasRange =
            this.m_StartNear > Omni.Logical.Scalar.Zero &&
            this.m_EndNear > Omni.Logical.Scalar.Zero;
    }

    private void Update()
    {
        if (this.m_Driver == null || !this.m_HasRange)
        {
            return;
        }

        this.m_Elapsed += Time.deltaTime;
        double normalizedTime = Omni.Logical.ScaleSweep.NormalizeTime(
            this.m_Elapsed, this.durationSeconds, this.loop, this.pingPong);

        if (!Omni.Logical.Scalar.TryFromFloat((float)normalizedTime, out Omni.Logical.Scalar t))
        {
            return;
        }

        if (Omni.Logical.Scalar.TryLerpLog2(
                this.m_StartNear, this.m_EndNear, t, out Omni.Logical.Scalar nearClip))
        {
            this.m_Driver.nearClip = nearClip;
        }
    }
}
