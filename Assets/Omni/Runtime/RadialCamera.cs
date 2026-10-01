using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEngine;

namespace Omni
{
    // 値は RadialWarp.hlsl の OMNI_RADIAL_MODE_* と一致させること。
    // 既存シーンのシリアライズ値を保つため、新しいモードは必ず末尾へ追加する。
    // PureLog（旧值1）は d<S で符号反転する未解決の不具合のため削除済み。既存シーンの
    // ThresholdLinearLog（値2）のシリアライズ値を保つため、値1は空けたまま詰め直さない。
    public enum RadialMode
    {
        SmoothLinearLog = 0,     // S * log2(1 + d/S) — 近距離も圧縮あり（倍率 1/ln2）
        ThresholdLinearLog = 2,  // d<=R: d, d>R: R + S*log2(d/R) — 近距離 1:1
    }

    /// <summary>
    /// カメラに付与し、RadialGlobal 対数ワープのパラメータを保持するデータホルダです。
    /// 実際の適用は <see cref="Omni.RadialGlobalRenderSystem"/> が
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
        /// 保証する極小値です。<see cref="nearClip"/> はナノメートル以下という極小値を取る
        /// 正当な用途があり（下の説明を参照）、そこを弾いてはいけません。
        /// </para>
        /// </summary>
        internal const float MinimumPositive = 1.0e-30f;

        public RadialMode mode = RadialSettings.DefaultMode;

        [Min(MinimumPositive)] public float octaveStep = 1f;
        [Min(MinimumPositive)] public float linearRadius = 2f;   // ThresholdLinearLog の線形範囲

        /// <summary>論理 Near Clip の既定値です。Unity Camera の既定 Near Clip と揃えています。</summary>
        public static readonly Omni.Logical.Scalar DefaultNearClip =
            Omni.Logical.ScalarField.FromString("0.3");

        /// <summary>
        /// 論理 Far Clip の既定値です。現行デモの最大サイズ（約6.3e29 m）を余裕をもって覆います。
        /// </summary>
        public static readonly Omni.Logical.Scalar DefaultFarClip =
            (Omni.Logical.ScalarField)Omni.Logical.Scalar.MaxValue;

        /// <summary>
        /// 論理座標上の Near Clip 距離です（単位は論理メートル）。
        /// <para>
        /// Unity の <see cref="Camera.nearClipPlane"/> は<b>描画空間</b>の距離で、ユーザーが
        /// Inspector で決めた値をそのまま使います（このコンポーネントは書き換えません）。一方この
        /// <c>nearClip</c> は「その近クリップ面が論理空間で何メートルを表すか」です。両者の比が
        /// そのまま View Scale (M) になります:
        /// <c>M = Camera.nearClipPlane / nearClip</c>。
        /// </para>
        /// <para>
        /// 例えば Camera の Near Clip = 0.1 に対して <c>nearClip = 1e-9</c> なら、近クリップ面は
        /// 論理的に 1nm を表し M = 1e8 になります。値を小さくするほど近傍が拡大されるので、
        /// <b>Camera の Near Clip を下げずに</b>ミクロな対象を描けます。単なる利便ではなく
        /// 深度精度に直結します。100nm を描くのに near を下げる方式では <c>far/near ≒ 3.0e9</c>
        /// となり深度が破綻しますが、M=1e7 で拡大すれば near は 0.1 のままで
        /// <c>far/near ≒ 2.8e3</c> に収まります。
        /// </para>
        /// <para>
        /// Mはカーブへ渡す<b>前</b>の距離に掛かります（M-inside）。したがって
        /// <c>octaveStep</c> と <see cref="linearRadius"/> は<b>描画単位</b>として解釈され、
        /// 線形→対数の切り替わる論理距離は R/M・S/M となってMに追従します。外側
        /// （カーブの結果へ後掛けし、S・Rを論理メートル固定にする）にはしません。外側だと
        /// Mを上げても線形域の論理距離が動かないため、極小スケールを見るためにMを大きくすると
        /// 見える範囲が全部線形域へ入り、対数圧縮が一切効かなくなります。詳細は
        /// <c>RadialWarp.hlsl</c> の <c>RadialWarp</c> 本体コメントを参照してください。
        /// </para>
        /// <para>
        /// <b>この値は論理 Near 平面そのものです。</b>判定は放射距離ではなく、論理カメラ前方に
        /// 垂直な平面で行います:
        /// <code>
        /// logicalViewDepth = dot(P - C, F)
        /// 可視条件         = logicalViewDepth &gt;= nearClip
        /// </code>
        /// 実際のクリップを行うのは Unity の投影行列ですが、それは「別物が切っている」という
        /// 意味ではありません。放射写像は方向を厳密に保存するため、<b>可視 Near 近傍で写像が
        /// 線形（恒等領域）である限り</b>、ハードウェア Near 平面はこの論理平面と厳密に一致します
        /// （<see cref="Omni.Logical.NearClipMath"/> の恒等領域定理）。
        /// <see cref="RadialMode.ThresholdLinearLog"/> で
        /// <c>Camera.nearClipPlane / cosθ_min &lt;= linearRadius</c> を満たす構成がそれに当たります。
        /// </para>
        /// <para>
        /// 満たさない構成（<see cref="RadialMode.SmoothLinearLog"/>、または恒等半径が Near 近傍を
        /// 覆えていない設定）では、単一の平面では表現できないため
        /// <see cref="Omni.Logical.NearClipMath.TryGetSafeRenderNear"/> が返す「四隅で過剰クリップしない」
        /// 値へ倒します。この場合、画面中央のクリップ位置がこの値よりわずかに手前へずれます
        /// （量は Inspector の Center Under-clip に出ます）。
        /// </para>
        /// </summary>
        public Omni.Logical.ScalarField nearClip = DefaultNearClip;

        /// <summary>
        /// 論理座標上の Far Clip 距離です（単位は論理メートル）。ここより遠い対象は描きません。
        /// <para>
        /// 対数ワープは論理 R〜∞ を有限の描画距離へ畳むため、放っておくと「どこまで見えるか」が
        /// Unity 側の <see cref="Camera.farClipPlane"/> と、カリング側のハードコード上限という
        /// 誰も指定していない値で決まってしまいます。この値はその上限を明示的に置くためのものです。
        /// </para>
        /// <para>
        /// 2つの経路に効きます:
        /// <list type="number">
        /// <item>CPU側のシェル判定と、GPU変形後を包む保守Bounds。ここより遠い対象は
        /// Radial固有の判定で非表示になります。</item>
        /// <item>GPUの実クリップ far。<c>curve(farClip × M)</c> が収まるよう
        /// カメラ単位の描画スコープ中だけ<see cref="Camera.nearClipPlane"/>／
        /// <see cref="Camera.farClipPlane"/>と投影行列を同期し、描画後に完全復元します。</item>
        /// </list>
        /// </para>
        /// </summary>
        public Omni.Logical.ScalarField farClip = DefaultFarClip;



        private Camera m_CachedCamera;

        private Camera SiblingCamera =>
            m_CachedCamera != null ? m_CachedCamera : (m_CachedCamera = GetComponent<Camera>());

        /// <summary>常に正で有限な論理 Near Clip です。不正値は既定値へ丸めます。</summary>
        public Omni.Logical.Scalar EffectiveNearClip
        {
            get
            {
                Omni.Logical.Scalar value = nearClip;
                return value > Omni.Logical.Scalar.Zero ? value : DefaultNearClip;
            }
        }

        /// <summary>常に正で有限な論理 Far Clip です。不正値は既定値へ丸めます。</summary>
        public Omni.Logical.Scalar EffectiveFarClip
        {
            get
            {
                Omni.Logical.Scalar value = farClip;
                return value > Omni.Logical.Scalar.Zero ? value : DefaultFarClip;
            }
        }

        /// <summary>
        /// log2(View Scale) です。<c>RadialWarp.hlsl</c> の <c>log2ViewScale</c> 引数と
        /// 同じfloat値になります。Mそのものを一度も実体化せず、
        /// <c>log2(Cameraの設定Near) - log2(nearClip)</c> という差で直接求めます。
        /// 描画スコープで同期したhardware nearは写像の出力なので、入力Mへ再利用しません。
        /// </summary>
        public float EffectiveLog2ViewScale
        {
            get
            {
                Camera camera = SiblingCamera;
                float inputNear = RadialCameraProjectionOverrides.GetAuthoredNearClip(camera);
                if (camera == null || !(inputNear > 0f) ||
                    !RadialSettings.TryGetLog2(
                        EffectiveNearClip, out float logicalNearLog2))
                {
                    return 0f;
                }

                float renderNearLog2 = Mathf.Log(inputNear, 2f);
                float candidate = renderNearLog2 - logicalNearLog2;
                return float.IsNaN(candidate) || float.IsInfinity(candidate)
                    ? 0f
                    : candidate;
            }
        }

        /// <summary>
        /// カーブ入力前の追加倍率を等倍（M=1）にします。
        /// 論理 Near Clip を Camera の Near Clip 面へ一致させます。
        /// </summary>
        /// <remarks>
        /// 診断ツールのように「Mによる追加の入力倍率を掛けず、ワープカーブ自体を見たい」場面用です。
        /// M は <c>Camera.nearClipPlane / nearClip</c> なので、等倍にする式を呼び出し側へ
        /// 散らさずに済むよう入口を1つにしています。SmoothLinearLogのカーブはM=1でも
        /// 恒等変換にはならず、原点近傍の傾きは<c>1/ln(2)</c>のままです。
        /// </remarks>
        public void SetIdentityViewScale()
        {
            Camera camera = SiblingCamera;
            if (camera == null || !(camera.nearClipPlane > 0f) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    camera.nearClipPlane, out Omni.Logical.Scalar logicalNear))
            {
                nearClip = DefaultNearClip;
                return;
            }

            nearClip = logicalNear;
        }

        /// <summary>
        /// 設定をこのComponentへ転写します。Logical Nearを導出できない場合は全フィールドを保持します。
        /// </summary>
        internal bool TryApplySettings(in RadialSettings settings)
        {
            float renderNear = TryGetComponent(out Camera camera) && camera.nearClipPlane > 0f
                ? camera.nearClipPlane
                : 0.3f;
            if (!Omni.Logical.Scalar.TryFromFloat(renderNear, out Omni.Logical.Scalar nearValue) ||
                !RadialSettings.TryScaleByLog2(
                    nearValue, -settings.Log2ViewScale, out Omni.Logical.Scalar logicalNear))
            {
                return false;
            }

            // Logical比較経路のIL2CPP GCを避け、符号bitとzero判定で正値条件を維持します。
            if (logicalNear.IsNegative || logicalNear.IsZero)
            {
                return false;
            }

            mode = settings.Mode;
            autoRadialScale = false;
            octaveStep = settings.RadialScale;
            linearRadius = settings.LinearRadius;
            nearClip = logicalNear;
            farClip = settings.FarClip;
            return true;
        }

        /// <summary>
        /// <see cref="RadialMode.ThresholdLinearLog"/> のとき、放射スケールSを線形半径Rから
        /// 自動導出（<c>S = R*ln2</c>）するかどうかです。既定でオンです。
        /// <para>
        /// この関係を満たすと境界 <c>d=R</c> で線形域と対数域の傾きが一致し、継ぎ目が出ません。
        /// 外すと <see cref="octaveStep"/> を直接指定できます（遠景にどれだけ描画空間を
        /// 割り当てるかを R と独立に決めたい場合に使います）。
        /// </para>
        /// <para>
        /// R を使わない <see cref="RadialMode.SmoothLinearLog"/> では導出できないため、
        /// この設定は無視され <see cref="octaveStep"/> がそのまま使われます。
        /// </para>
        /// </summary>
        public bool autoRadialScale = true;

        /// <summary>
        /// 実際に描画へ渡す放射スケールSです。<see cref="autoRadialScale"/> が有効で
        /// モードが <see cref="RadialMode.ThresholdLinearLog"/> の場合のみ R から導出します。
        /// </summary>
        public float EffectiveRadialScale =>
            autoRadialScale && mode == RadialMode.ThresholdLinearLog
                ? RadialSettings.SeamlessRadialScale(linearRadius)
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
        /// RadialCameraが有効になったときに呼ばれます。Editorの Scene BRG は、RadialCameraが無いSceneでは
        /// Render Objects の上書きに Radial 投影を要求せずに有効になるため、Play中に RadialCamera が
        /// 有効になったらその場で止めて検査し直します（Editor だけが購読します）。
        /// </summary>
        internal static event System.Action Enabled;

        private void OnEnable()
        {
            Enabled?.Invoke();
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

            Debug.Log(OmniL10n.Tr("[Omni] Camera was removed from '{0}', so RadialCamera was also removed.", name), gameObject);
            DestroyImmediate(this);
        }
#endif
    }
}
