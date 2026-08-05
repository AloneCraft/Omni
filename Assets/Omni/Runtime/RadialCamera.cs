using Omni;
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
        /// R&lt;=0 は線形域が消えます）。<see cref="ScaleSpaceRadialSettings"/> 側は
        /// 不正値を既定値へ丸めて自衛していますが、そうすると Inspector の表示と
        /// 実際に効いている値が食い違い、原因の分からない見た目になります。
        /// </para>
        /// <para>
        /// <b>これは使い勝手の上での下限ではありません。</b>「0 より大きい」ことだけを
        /// 保証する極小値です。<see cref="viewScale"/> は 100nm 級の描画で 1e-7 を使うのが
        /// 正当な用途であり（下の説明を参照）、そこを弾いてはいけません。
        /// </para>
        /// </summary>
        internal const float MinimumPositive = 1.0e-30f;

        public RadialMode mode = RadialMode.ThresholdLinearLog;

        [FormerlySerializedAs("radialScale")]
        [Min(MinimumPositive)] public float octaveStep = 1f;
        [Min(MinimumPositive)] public float linearRadius = 10f;   // ThresholdLinearLog の線形範囲
        [Min(MinimumPositive)] public float nearClip = 0.01f;     // PureLog の最小距離

        /// <summary>
        /// 描画 1 単位あたりの論理メートル（V）です。1 で従来どおり（等倍）。
        /// <para>
        /// 写像の先頭で <c>x = 距離 / V</c> と正規化するため、V を小さくすると近傍が 1/V 倍に
        /// 拡大されます。これにより <b>Camera の Near Clip を下げずに</b>ミクロな対象を描けます。
        /// </para>
        /// <para>
        /// 単なる利便ではなく深度精度に直結します。100nm を描くのに near を下げる方式では
        /// <c>far/near ≒ 3.0e9</c> となり深度が破綻しますが、V=1e-7 で拡大すれば
        /// near は 0.1 のままで <c>far/near ≒ 2.8e3</c> に収まります。
        /// </para>
        /// <para>
        /// <see cref="octaveStep"/> / <see cref="linearRadius"/> / <see cref="nearClip"/> は
        /// この正規化後の<b>描画単位</b>で解釈されます。
        /// </para>
        /// </summary>
        [Min(MinimumPositive)] public float viewScale = 1f;

        /// <summary>
        /// 見える最小の論理距離（<see cref="quantumSize"/>）から <see cref="viewScale"/> を
        /// 自動導出するかどうかです。既定はオフです。
        /// <para>
        /// 「Near Clip には触れず、この距離までは解像したい」という目標を先に決めて、
        /// <c>V = quantumSize / Camera.nearClipPlane</c> で逆算します
        /// （<see cref="viewScale"/> のドキュメントにある式の逆）。
        /// </para>
        /// </summary>
        public bool autoViewScale = false;

        /// <summary>
        /// <see cref="autoViewScale"/> が有効なときの、見える最小の論理距離（m）の目標値です。
        /// <para>
        /// 既定値 0.1 は Unity 既定の <c>Camera.nearClipPlane</c>（0.1）と組み合わせると
        /// <c>viewScale</c>=1（無変換）と同じ結果になるため、トグルを入れても見た目は変わりません。
        /// </para>
        /// </summary>
        [Min(MinimumPositive)] public float quantumSize = 0.1f;

        private Camera m_CachedCamera;

        private Camera SiblingCamera =>
            m_CachedCamera != null ? m_CachedCamera : (m_CachedCamera = GetComponent<Camera>());

        /// <summary>
        /// 実際に描画へ渡す V です。<see cref="autoViewScale"/> が有効なら
        /// <see cref="quantumSize"/> / Camera.nearClipPlane から導出します。
        /// </summary>
        public float EffectiveViewScale =>
            autoViewScale && SiblingCamera != null && SiblingCamera.nearClipPlane > 0f
                ? quantumSize / SiblingCamera.nearClipPlane
                : viewScale;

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
                ? (float)ScaleSpaceRadialSettings.SeamlessRadialScale(linearRadius)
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
