using Omni;
using UnityEngine;

/// <summary>
/// 論理 Near Clip（<see cref="RadialCamera.nearClip"/>）を対数軸で連続に掃引し、
/// ナノスケールからメガスケールまでを 1 台のカメラで途切れなく見せます。
/// </summary>
/// <remarks>
/// <para>
/// <b>カメラは動かしません。</b>この Scale シーンでは、球の列を生成する Root がカメラ自身の
/// <see cref="LogicalTransform"/> の子になっており、球の位置はカメラからの相対位置として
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
/// </remarks>
[RequireComponent(typeof(RadialCamera))]
public sealed class ScaleSweepFlyThrough : MonoBehaviour
{
    // Scale.unity の Sphere 列（成長率2、直径 2^-30m 〜 2^24m）の手前・奥それぞれに
    // 少し余裕を持たせた既定値です。2^-31 は最小球（距離 2^-30m）よりわずかに手前、
    // 2^26 は最大球（距離 約2^24.6m）よりわずかに奥になります。
    [SerializeField] private double startLogicalNear = 1.0 / (1L << 31);
    [SerializeField] private double endLogicalNear = 1L << 26;

    [SerializeField] private float durationSeconds = 20f;

    // trueなら往復し続けます（手動でリセットしなくても繰り返し確認できます）。
    // falseかつloopがfalseなら、終端で止まります。
    [SerializeField] private bool pingPong = true;
    [SerializeField] private bool loop;

    private RadialCamera m_Driver;
    private float m_Elapsed;

    private void OnEnable()
    {
        this.m_Driver = this.GetComponent<RadialCamera>();
        this.m_Elapsed = 0f;
    }

    private void Update()
    {
        if (this.m_Driver == null)
        {
            return;
        }

        this.m_Elapsed += Time.deltaTime;
        double normalizedTime = LogicalScaleSweep.NormalizeTime(
            this.m_Elapsed, this.durationSeconds, this.loop, this.pingPong);

        if (LogicalScaleSweep.TryEvaluateLogarithmic(
                this.startLogicalNear, this.endLogicalNear, normalizedTime, out double nearClip))
        {
            this.m_Driver.nearClip = nearClip;
        }
    }
}
