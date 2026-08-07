using System;
using Omni;
using Omni.Core;
using UnityEngine;
using UnityEngine.Serialization;

namespace ScaleSpace
{
    // 値は RadialWarp.hlsl の SCALESPACE_RADIAL_MODE_* と一致させること。
    // 既存シーンのシリアライズ値を保つため、新しいモードは必ず末尾へ追加する。
    public enum RadialMode
    {
        SmoothLinearLog,     // S * log2(1 + d/S) — 近距離も圧縮あり（倍率 1/ln2）
        PureLog,             // S * log2(d/S)     — 距離2倍で +S
        ThresholdLinearLog,  // d<=R: d, d>R: R + S*log2(d/R) — 近距離 1:1
    }

    /// <summary>
    /// View Scale（M）の決め方です。値はシーンにシリアライズされるため、
    /// 新しいモードは必ず末尾へ追加すること。
    /// </summary>
    public enum ViewScaleMode
    {
        /// <summary><see cref="RadialCamera.nearClipScale"/>の逆数（M = 1/nearClipScale）を使う。</summary>
        Manual,

        /// <summary>
        /// M = <see cref="RadialCamera.EffectiveTargetRenderMetersPerQuantum"/> ×
        /// 2^<see cref="LogicalPrecision.FractionalBits"/>。
        /// </summary>
        FromFractionalBits,
    }

    /// <summary>
    /// <see cref="ViewScaleMode.FromFractionalBits"/> のときの、
    /// targetRenderMetersPerQuantum の決め方です。
    /// </summary>
    public enum TargetRenderSizeMode
    {
        /// <summary><see cref="RadialCamera.targetRenderMetersPerQuantum"/>の値を直接使う。</summary>
        FixedMeters,

        /// <summary>
        /// targetRenderMetersPerQuantum = Camera.nearClipPlane ×
        /// <see cref="RadialCamera.nearClipMultiplier"/>。
        /// </summary>
        NearClipRelative,
    }

    /// <summary>
    /// カメラに付与し、RadialGlobal 対数ワープのパラメータを保持するデータホルダです。
    /// 実際の適用は <see cref="ScaleSpace.Render.RadialGlobalRenderSystem"/> が
    /// beginCameraRendering でカメラごとに、登録済み Renderer の MaterialPropertyBlock へ
    /// 書き込みます（旧: 本コンポーネントが Shader.SetGlobal* でグローバル設定）。
    /// グローバルは SRP Batcher（UnityPerMaterial CBUFFER）に無視され、かつ複数カメラで
    /// 競合するため MaterialPropertyBlock 方式へ移行しています。
    /// </summary>
    public sealed class RadialCamera : MonoBehaviour
    {
        /// <summary>
        /// 正の値しか意味を持たないパラメータの下限です。
        /// <para>
        /// 0 や負値は写像そのものを壊します（V=0 は 0 除算、S&lt;=0 は対数が成立せず、
        /// R&lt;=0 は線形域が消えます）。<see cref="RadialSettings"/> 側は
        /// 不正値を既定値へ丸めて自衛していますが、そうすると Inspector の表示と
        /// 実際に効いている値が食い違い、原因の分からない見た目になります。
        /// </para>
        /// <para>
        /// <b>これは使い勝手の上での下限ではありません。</b>「0 より大きい」ことだけを
        /// 保証する極小値です。<see cref="nearClipScale"/> はMが巨大な倍率（Fractional Bits由来で
        /// 2^173級）になる場合、その逆数として極小値（0に極めて近い正値）を取る正当な用途があり
        /// （下の説明を参照）、そこを弾いてはいけません。
        /// </para>
        /// </summary>
        internal const float MinimumPositive = 1.0e-30f;

        private const double InverseNaturalLogOfTwo = 1.4426950408889634074;

        public RadialMode mode = RadialMode.ThresholdLinearLog;

        [FormerlySerializedAs("radialScale")]
        [Min(MinimumPositive)] public float octaveStep = 1f;
        [Min(MinimumPositive)] public float linearRadius = 2f;   // ThresholdLinearLog の線形範囲
        [Min(MinimumPositive)] public float nearClip = 0.01f;     // PureLog の最小距離

        /// <summary>
        /// Near Clip Scaleです。1 で従来どおり（等倍・無変換）。
        /// <see cref="ViewScaleMode.Manual"/> のとき、View Scale（M）は
        /// <c>M = 1 / nearClipScale</c> で決まります。
        /// <para>
        /// Camera の Near Clip 距離（描画空間の単位）にこの値を掛けると、その面が表す
        /// 実際の（論理）距離になります。例えば Near Clip = 0.01、nearClipScale = 1e-7 なら、
        /// 近クリップ面は論理的に 1nm を表します。値を小さくするほど M が大きくなり、
        /// 近傍がより拡大されます。
        /// </para>
        /// <para>
        /// M自体の役割（各モードの写像結果へ最後に掛かる一様倍率）は変わりません。
        /// <c>octaveStep</c> / <see cref="linearRadius"/> / <see cref="nearClip"/> は常に
        /// <b>論理メートルそのもの</b>として解釈され、Mを変えても変わりません
        /// （Mの内側で正規化すると、Mを変えるたびに線形→対数の切り替わる論理距離自体が
        /// ズレてしまうため、そうはしません）。
        /// </para>
        /// <para>
        /// M を大きくする（nearClipScaleを小さくする）と近傍が M 倍に拡大されます。これにより
        /// <b>Camera の Near Clip を下げずに</b>ミクロな対象を描けます。単なる利便ではなく
        /// 深度精度に直結します。100nm を描くのに near を下げる方式では
        /// <c>far/near ≒ 3.0e9</c> となり深度が破綻しますが、nearClipScale=1e-7（M=1e7）で
        /// 拡大すれば near は 0.1 のままで <c>far/near ≒ 2.8e3</c> に収まります。
        /// </para>
        /// <para>
        /// <see cref="ViewScaleMode.FromFractionalBits"/> 由来だとMは2^173級になり得るため
        /// （<see cref="LogicalPrecision.FractionalBits"/> 参照）、<see cref="EffectiveViewScale"/>を
        /// GPUへそのままfloatとして渡してはいけません。必ず<see cref="EffectiveLog2ViewScale"/>
        /// 経由にしてください。
        /// </para>
        /// </summary>
        [Min(MinimumPositive)] public float nearClipScale = 1f;

        /// <summary>
        /// <see cref="nearClipScale"/>（Manual）を手動指定するか、Fractional Bitsから
        /// 自動算出するかです。既定は手動（<see cref="ViewScaleMode.Manual"/>）です。
        /// <para>
        /// <see cref="ViewScaleMode.FromFractionalBits"/> では、
        /// <c>M = EffectiveTargetRenderMetersPerQuantum × 2^LogicalPrecision.FractionalBits</c>
        /// で算出します（nearClipScaleは使いません）。「固定小数点の最小単位が、カメラ近傍で
        /// 何描画メートルに見えるか」を先に決めて、そこから逆算する形です。
        /// </para>
        /// </summary>
        [FormerlySerializedAs("autoViewScale")]
        public ViewScaleMode viewScaleMode = ViewScaleMode.Manual;

        /// <summary>
        /// <see cref="ViewScaleMode.FromFractionalBits"/> が使う
        /// targetRenderMetersPerQuantum（固定小数点の最小単位を何描画メートルとして
        /// 表示するか）を、固定値で指定するか Near Clip から自動算出するかです。
        /// 既定は固定値（<see cref="TargetRenderSizeMode.FixedMeters"/>）です。
        /// </summary>
        public TargetRenderSizeMode targetRenderSizeMode = TargetRenderSizeMode.FixedMeters;

        /// <summary>
        /// <see cref="TargetRenderSizeMode.FixedMeters"/> のときの、固定小数点の最小単位
        /// （量子）を描画空間で何メートルとして表示するかの目標値です。
        /// <para>
        /// 既定値 1.0 は、Fractional Bits を F とすると <c>M = 2^F</c> になります
        /// （量子サイズ <c>2^-F</c> m が描画空間でちょうど 1m として見える）。
        /// </para>
        /// </summary>
        [FormerlySerializedAs("quantumSize")]
        [Min(MinimumPositive)] public float targetRenderMetersPerQuantum = 1f;

        /// <summary>
        /// <see cref="TargetRenderSizeMode.NearClipRelative"/> のときの、
        /// targetRenderMetersPerQuantum を Camera.nearClipPlane の何倍にするかです。既定は10。
        /// <para>
        /// Near Clip が0.1mなら targetRenderMetersPerQuantum = 0.1 × 10 = 1m になり、
        /// Fractional Bits=0（quantum=1m）のときM=1（無変換）になります。
        /// </para>
        /// </summary>
        [Min(MinimumPositive)] public float nearClipMultiplier = 10f;

        private Camera m_CachedCamera;

        private Camera SiblingCamera =>
            m_CachedCamera != null ? m_CachedCamera : (m_CachedCamera = GetComponent<Camera>());

        /// <summary>
        /// <see cref="ViewScaleMode.FromFractionalBits"/> のときに実際に使う
        /// targetRenderMetersPerQuantumです。<see cref="TargetRenderSizeMode.NearClipRelative"/>
        /// なら Camera.nearClipPlane × <see cref="nearClipMultiplier"/> から導出します。
        /// </summary>
        public float EffectiveTargetRenderMetersPerQuantum =>
            targetRenderSizeMode == TargetRenderSizeMode.NearClipRelative &&
            SiblingCamera != null && SiblingCamera.nearClipPlane > 0f
                ? SiblingCamera.nearClipPlane * nearClipMultiplier
                : targetRenderMetersPerQuantum;

        /// <summary>
        /// 実際に描画へ渡す View Scale（M）です。doubleで保持し、2^FractionalBits級の値
        /// （F=173なら約1.2e52）でもfloat32へ暗黙変換で潰れないようにしています。
        /// GPUへ渡す際は必ず<see cref="EffectiveLog2ViewScale"/>を経由してください
        /// （このプロパティの戻り値をfloatへキャストしてGPUへ渡すことは禁止です。
        /// float32の表現域（最大約3.4e38）を超えてInfinityになり得ます）。
        /// </summary>
        public double EffectiveViewScale =>
            viewScaleMode == ViewScaleMode.FromFractionalBits
                ? Math.Max((double)EffectiveTargetRenderMetersPerQuantum, MinimumPositive) *
                  Math.Pow(2.0, LogicalPrecision.FractionalBits)
                : 1.0 / Math.Max((double)nearClipScale, MinimumPositive);

        /// <summary>
        /// log2(View Scale) です。<c>RadialWarp.hlsl</c> の <c>log2ViewScale</c> 引数と
        /// 同じ値になります。<see cref="ViewScaleMode.FromFractionalBits"/> のときは、Mそのもの
        /// （2^173級になり得る）を経由せず、<c>log2(target) + FractionalBits</c> という式で
        /// 直接求めます。
        /// </summary>
        public double EffectiveLog2ViewScale =>
            viewScaleMode == ViewScaleMode.FromFractionalBits
                ? Log2(Math.Max((double)EffectiveTargetRenderMetersPerQuantum, MinimumPositive)) +
                  LogicalPrecision.FractionalBits
                : -Log2(Math.Max((double)nearClipScale, MinimumPositive));

        private static double Log2(double value) => Math.Log(value) * InverseNaturalLogOfTwo;

        /// <summary>
        /// <see cref="RadialMode.ThresholdLinearLog"/> のとき、放射スケールSを線形半径Rから
        /// 自動導出（<c>S = R*ln2</c>）するかどうかです。既定でオンです。
        /// <para>
        /// この関係を満たすと境界 <c>d=R</c> で線形域と対数域の傾きが一致し、継ぎ目が出ません。
        /// 外すと <see cref="octaveStep"/> を直接指定できます（遠景にどれだけ描画空間を
        /// 割り当てるかを R と独立に決めたい場合に使います）。
        /// </para>
        /// <para>
        /// R を使わない <see cref="RadialMode.SmoothLinearLog"/> / <see cref="RadialMode.PureLog"/> では
        /// 導出できないため、この設定は無視され <see cref="octaveStep"/> がそのまま使われます。
        /// </para>
        /// </summary>
        public bool autoRadialScale = true;

        /// <summary>
        /// 実際に描画へ渡す放射スケールSです。<see cref="autoRadialScale"/> が有効で
        /// モードが <see cref="RadialMode.ThresholdLinearLog"/> の場合のみ R から導出します。
        /// </summary>
        public float EffectiveRadialScale =>
            autoRadialScale && mode == RadialMode.ThresholdLinearLog
                ? (float)RadialSettings.SeamlessRadialScale(linearRadius)
                : octaveStep;

        /// <summary>
        /// 指定カメラのドライバを返します。無ければ追加します。
        /// カーブはカメラ1台につき1つという前提を保つための入口です。
        /// </summary>
        /// <param name="camera">対象のカメラ。nullなら何もしません。</param>
        /// <returns>取得または追加したドライバ。カメラがnullならnull。</returns>
        public static RadialCamera GetOrAdd(Camera camera)
        {
            if (camera == null)
            {
                return null;
            }

            return camera.TryGetComponent(out RadialCamera existing)
                ? existing
                : camera.gameObject.AddComponent<RadialCamera>();
        }

        /// <summary>
        /// Cameraが（Inspectorの「Remove Component」等で）取り除かれたら、道連れに自身も
        /// 削除します。RadialCameraはCamera無しでは意味を持たないデータホルダなので、
        /// 昔の<c>[RequireComponent(typeof(Camera))]</c>（Camera削除をブロックする方向）ではなく、
        /// こちらの方向（Camera削除を許し、代わりにRadialCameraを道連れにする）を選んでいます。
        /// </summary>
        private void OnValidate()
        {
#if UNITY_EDITOR
            if (GetComponent<Camera>() != null)
            {
                return;
            }

            UnityEditor.EditorApplication.delayCall -= DestroyIfCameraStillMissing;
            UnityEditor.EditorApplication.delayCall += DestroyIfCameraStillMissing;
#endif
        }

#if UNITY_EDITOR
        private void DestroyIfCameraStillMissing()
        {
            UnityEditor.EditorApplication.delayCall -= DestroyIfCameraStillMissing;
            if (this == null || GetComponent<Camera>() != null)
            {
                return;
            }

            Debug.Log($"[Omni] '{name}' からCameraが削除されたため、RadialCameraも削除しました。", gameObject);
            DestroyImmediate(this);
        }
#endif
    }
}
