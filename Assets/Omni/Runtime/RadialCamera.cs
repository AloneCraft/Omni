using System;
using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEngine;
using UnityEngine.Serialization;

namespace Omni
{
    // 値は RadialWarp.hlsl の SCALESPACE_RADIAL_MODE_* と一致させること。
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

        private const double InverseNaturalLogOfTwo = 1.4426950408889634074;

        public RadialMode mode = RadialMode.ThresholdLinearLog;

        [FormerlySerializedAs("radialScale")]
        [Min(MinimumPositive)] public float octaveStep = 1f;
        [Min(MinimumPositive)] public float linearRadius = 2f;   // ThresholdLinearLog の線形範囲

        /// <summary>論理 Near Clip の既定値です。Unity Camera の既定 Near Clip と揃えています。</summary>
        public const double DefaultNearClip = 0.3;

        /// <summary>
        /// 論理 Far Clip の既定値です。現行デモの最大サイズ（約6.3e29 m）を余裕をもって覆います。
        /// </summary>
        public const double DefaultFarClip = 1.0e30;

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
        /// （<see cref="LogicalNearClipMath"/> の恒等領域定理）。
        /// <see cref="RadialMode.ThresholdLinearLog"/> で
        /// <c>Camera.nearClipPlane / cosθ_min &lt;= linearRadius</c> を満たす構成がそれに当たります。
        /// </para>
        /// <para>
        /// 満たさない構成（<see cref="RadialMode.SmoothLinearLog"/>、または恒等半径が Near 近傍を
        /// 覆えていない設定）では、単一の平面では表現できないため
        /// <see cref="LogicalNearClipMath.TryGetSafeRenderNear"/> が返す「四隅で過剰クリップしない」
        /// 値へ倒します。この場合、画面中央のクリップ位置がこの値よりわずかに手前へずれます
        /// （量は Inspector の Center Under-clip に出ます）。
        /// </para>
        /// </summary>
        public double nearClip = DefaultNearClip;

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
        /// <item>CPUカリング錐台の far（<c>RadialGlobalRenderSystem.UpdateCullingMatrix</c> /
        /// <c>RadialObserverCulling</c>）。ここより遠い Renderer は丸ごとカリングされます。</item>
        /// <item>GPUの実クリップ far。<c>curve(farClip × M)</c> が収まるよう
        /// <c>Camera.projectionMatrix</c> を<b>拡張のみ</b>で広げます
        /// （<see cref="Camera.farClipPlane"/> 自体は書き換えません）。</item>
        /// </list>
        /// </para>
        /// </summary>
        public double farClip = DefaultFarClip;

        // ── 旧 View Scale 系フィールドからの移行 ───────────────────────────
        // 旧構成は「Camera.nearClipPlane に対する比」(nearClipScale) でMを保持し、さらに
        // Fractional Bits から自動算出する ViewScaleMode/TargetRenderSizeMode 系を持っていました。
        // 比ではなく論理距離そのものを持つ nearClip へ移行します。両者は
        //   nearClip = Camera.nearClipPlane × nearClipScale
        // で数学的に同値なので、変換後もMは1ビットも変わりません。
        //
        // 意味が「比→距離」へ変わるため [FormerlySerializedAs] だけでは移せません
        // （過去の viewScale→nearClipScale のリネームでも同じ理由で使われていません）。
        // LogicalTransform と同じスキーマ版方式で、シーンを開いた時点で自動変換します。

        /// <summary>現在の Clipping Planes スキーマ版です。</summary>
        private const int CurrentClippingSchemaVersion = 1;

        [SerializeField]
        [HideInInspector]
        private int m_ClippingSchemaVersion;

        /// <summary>旧 <c>nearClipScale</c> の値です。移行の入力専用で、Inspectorには出しません。</summary>
        [SerializeField]
        [HideInInspector]
        [FormerlySerializedAs("nearClipScale")]
        private float m_LegacyNearClipScale = 1f;

        private Camera m_CachedCamera;

        private Camera SiblingCamera =>
            m_CachedCamera != null ? m_CachedCamera : (m_CachedCamera = GetComponent<Camera>());

        /// <summary>常に正で有限な論理 Near Clip です。不正値は既定値へ丸めます。</summary>
        public double EffectiveNearClip => IsPositiveFinite(nearClip) ? nearClip : DefaultNearClip;

        /// <summary>常に正で有限な論理 Far Clip です。不正値は既定値へ丸めます。</summary>
        public double EffectiveFarClip => IsPositiveFinite(farClip) ? farClip : DefaultFarClip;

        /// <summary>
        /// 実際に描画へ渡す View Scale（M）です。<c>M = Camera.nearClipPlane / nearClip</c>。
        /// doubleで保持し、極端な倍率でもfloat32へ暗黙変換で潰れないようにしています。
        /// GPUへ渡す際は必ず<see cref="EffectiveLog2ViewScale"/>を経由してください
        /// （このプロパティの戻り値をfloatへキャストしてGPUへ渡すことは禁止です。
        /// float32の表現域（最大約3.4e38）を超えてInfinityになり得ます）。
        /// </summary>
        public double EffectiveViewScale
        {
            get
            {
                double renderNear = ResolveRenderNearClip();
                double scale = renderNear / EffectiveNearClip;
                return IsPositiveFinite(scale) ? scale : 1.0;
            }
        }

        /// <summary>
        /// log2(View Scale) です。<c>RadialWarp.hlsl</c> の <c>log2ViewScale</c> 引数と
        /// 同じ値になります。Mそのもの（極端な設定では2^173級になり得る）を一度も実体化せず、
        /// <c>log2(Camera.nearClipPlane) - log2(nearClip)</c> という差で直接求めます。
        /// </summary>
        public double EffectiveLog2ViewScale
        {
            get
            {
                double log2Scale = Log2(ResolveRenderNearClip()) - Log2(EffectiveNearClip);
                return double.IsNaN(log2Scale) ? 0.0 : log2Scale;
            }
        }

        /// <summary>
        /// View Scale を等倍（M=1）にします。論理 Near Clip を Camera の Near Clip 面へ一致させます。
        /// </summary>
        /// <remarks>
        /// 診断ツールのように「ワープカーブだけを見たいので拡大縮小は掛けたくない」場面用です。
        /// M は <c>Camera.nearClipPlane / nearClip</c> なので、等倍にする式を呼び出し側へ
        /// 散らさずに済むよう入口を1つにしています。
        /// </remarks>
        public void SetIdentityViewScale()
        {
            Camera camera = SiblingCamera;
            nearClip = camera != null && camera.nearClipPlane > 0f
                ? camera.nearClipPlane
                : DefaultNearClip;
        }

        /// <summary>
        /// M の分子になる描画空間の Near Clip です。Cameraが無い場合は等倍（M=1）へ倒します。
        /// </summary>
        private double ResolveRenderNearClip()
        {
            Camera camera = SiblingCamera;
            if (camera == null || !(camera.nearClipPlane > 0f))
            {
                return EffectiveNearClip;
            }

            return camera.nearClipPlane;
        }

        private static bool IsPositiveFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }

        private static double Log2(double value)
        {
            if (LogicalPrecisionValidation.TryGetExactLog2(value, out double exact))
            {
                return exact;
            }

            return Math.Log(value) * InverseNaturalLogOfTwo;
        }

        /// <summary>
        /// 旧 <c>nearClipScale</c> ベースのシリアライズ値を、論理 Near/Far へ一度だけ変換します。
        /// </summary>
        /// <remarks>
        /// Cameraがまだ付いていない場合は<b>刻印せずに据え置きます</b>。中途半端な値で刻印すると
        /// 二度と正しい値へ移行できなくなるため、次の機会へ持ち越す方が安全です。
        /// </remarks>
        private void MigrateClippingPlanesIfNeeded()
        {
            if (m_ClippingSchemaVersion >= CurrentClippingSchemaVersion)
            {
                return;
            }

            Camera camera = SiblingCamera;
            if (camera == null || !(camera.nearClipPlane > 0f))
            {
                return;
            }

            double converted = (double)camera.nearClipPlane * m_LegacyNearClipScale;
            nearClip = IsPositiveFinite(converted) ? converted : DefaultNearClip;
            farClip = DefaultFarClip;
            m_ClippingSchemaVersion = CurrentClippingSchemaVersion;
        }

        private void Awake()
        {
            MigrateClippingPlanesIfNeeded();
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
            // Edit Modeではシーンを開いた時点でここが呼ばれるため、旧スキーマの変換入口として使います。
            MigrateClippingPlanesIfNeeded();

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
