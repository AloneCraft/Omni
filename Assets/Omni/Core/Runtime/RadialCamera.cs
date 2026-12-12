using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// カメラに付与し、RadialGlobal 対数ワープのパラメータを保持するデータホルダです。
    /// 写像は Smooth Log（S = 1）だけで、曲線・S・線形半径の設定はありません（<see cref="RadialSettings"/>）。
    /// 設定は論理 Near／Far Clip だけで、View Scale M は <c>Camera の Near ÷ nearClip</c> で決まります。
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
        /// 0 や負値は写像そのものを壊します（Near・Far が 0 以下では View Scale や Far の写像が成立しません）。<see cref="RadialSettings"/> 側は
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

        /// <summary>有効な Camera の Near を取得できない場合の論理 Near Clip です。</summary>
        public static readonly Omni.Logical.Scalar DefaultNearClip =
            Omni.Logical.ScalarField.FromString("0.3");

        /// <summary>
        /// 論理 Far Clip の既定値です。表現できる最大値（Scalar.MaxValue、約3.96e28 m）で、実質的に無制限です。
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
        /// Mはカーブへ渡す<b>前</b>の距離に掛かります（M-inside）。したがって S（= 1）は<b>描画単位</b>として
        /// 解釈され、曲がり始める論理距離は約 S/M となってMに追従します。外側
        /// （カーブの結果へ後掛けし、Sを論理メートル固定にする）にはしません。外側だと
        /// Mを上げても曲がり始めの論理距離が動かないため、極小スケールを見るためにMを大きくすると
        /// 見える範囲が全部ほぼ一様な拡大の範囲へ入り、対数圧縮が効かなくなります。
        /// </para>
        /// <para>
        /// <b>この値は論理 Near 平面そのものです。</b>判定は放射距離ではなく、論理カメラ前方に
        /// 垂直な平面で行います:
        /// <code>
        /// logicalViewDepth = dot(P - C, F)
        /// 可視条件         = logicalViewDepth &gt;= nearClip
        /// </code>
        /// 実際のクリップを行うのは Unity の投影行列です。Smooth Log の写像は Near 近傍でも恒等ではないため、
        /// 論理の Near 平面は単一のハードウェア平面では表現できません。
        /// <see cref="Omni.Logical.NearClipMath.TryGetSafeRenderNear"/> が返す「四隅で過剰クリップしない」
        /// 値へ倒します。この場合、画面中央のクリップ位置がこの値よりわずかに手前へずれます
        /// （量は Inspector の Center Under-clip に出ます）。
        /// </para>
        /// </summary>
        public Omni.Logical.ScalarField nearClip;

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
                if (value.IsZero && Omni.Logical.Scalar.TryFromFloat(
                        RadialCameraProjectionOverrides.GetAuthoredNearClip(SiblingCamera), out var authoredNear) &&
                    authoredNear > Omni.Logical.Scalar.Zero)
                {
                    return authoredNear;
                }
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
        /// 散らさずに済むよう入口を1つにしています。写像はM=1でも
        /// 恒等変換にはならず、原点近傍の傾きは<c>1/ln(2)</c>のままです。
        /// </remarks>
        public void SetIdentityViewScale()
        {
            SetViewScale(1f);
        }

        /// <summary>
        /// View Scale（M）を指定します。論理 Near Clip を <c>Camera の Near ÷ M</c> にします。
        /// </summary>
        /// <remarks>
        /// 写像の曲線は1つだけ（S = 1）なので、圧縮の強さ（曲がり始める論理距離 約 1/M）は M で変えます。
        /// 旧来の「S を小さくして強く圧縮する」構成は、S' = 1・M' = M ÷ S で同じ形の曲線になります
        /// （描画空間の長さが 1/S 倍になるだけ）。検証や診断の入口です。
        /// </remarks>
        /// <param name="viewScale">正で有限な M。そうでなければ等倍（M=1）にします。</param>
        public void SetViewScale(float viewScale)
        {
            if (!(viewScale > 0f) || float.IsInfinity(viewScale))
            {
                viewScale = 1f;
            }

            float authoredNear = RadialCameraProjectionOverrides.GetAuthoredNearClip(SiblingCamera);
            if (!(authoredNear > 0f) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    authoredNear / viewScale, out Omni.Logical.Scalar logicalNear) ||
                logicalNear.IsZero || logicalNear.IsNegative)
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

            nearClip = logicalNear;
            farClip = settings.FarClip;
            return true;
        }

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

            if (camera.TryGetComponent(out RadialCamera existing))
            {
                return existing;
            }

            RadialCamera added = camera.gameObject.AddComponent<RadialCamera>();
            added.InitializeNearClip();
            return added;
        }

        /// <summary>
        /// 読み込み済みSceneの<see cref="RadialCamera"/>を、Cameraを経由して<paramref name="results"/>へ追加します。
        /// </summary>
        /// <remarks>
        /// <c>FindObjectsByType&lt;RadialCamera&gt;</c>は使いません。Omni ManagerがEditモードで自動付与した
        /// RadialCameraは<see cref="HideFlags.DontSaveInEditor"/>を持ち、FindObjectsByTypeはそのような
        /// コンポーネントを返さないためです（Resources.FindObjectsOfTypeAllでは見つかります）。
        /// Camera自体は通常のオブジェクトなので、Cameraを列挙して付いているRadialCameraを取れば見落としません。
        /// 呼び出し側の絞り込み（有効・Scene・Preview Sceneの除外）は変わりません。
        /// </remarks>
        /// <param name="results">追加先。呼び出し時にはクリアしません。</param>
        /// <param name="inactive">非アクティブなGameObjectを含めるか。</param>
        public static void FindAll(
            System.Collections.Generic.List<RadialCamera> results,
            FindObjectsInactive inactive = FindObjectsInactive.Exclude)
        {
            if (results == null)
            {
                return;
            }

            Camera[] cameras = FindObjectsByType<Camera>(inactive);
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera camera = cameras[i];
                if (camera != null && camera.TryGetComponent(out RadialCamera driver) && driver != null)
                {
                    results.Add(driver);
                }
            }
        }

        /// <summary>
        /// <see cref="FindAll"/>と同じ範囲で、最初に見つかったRadialCameraを返します。無ければnullです。
        /// </summary>
        public static RadialCamera FindAny(FindObjectsInactive inactive = FindObjectsInactive.Exclude)
        {
            Camera[] cameras = FindObjectsByType<Camera>(inactive);
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera camera = cameras[i];
                if (camera != null && camera.TryGetComponent(out RadialCamera driver) && driver != null)
                {
                    return driver;
                }
            }

            return null;
        }

        /// <summary>
        /// RadialCameraが有効になったときに呼ばれます。Editorの Scene BRG は、RadialCameraが無いSceneでは
        /// Render Objects の上書きに Radial 投影を要求せずに有効になるため、Play中に RadialCamera が
        /// 有効になったらその場で止めて検査し直します（Editor だけが購読します）。
        /// </summary>
        internal static event System.Action Enabled;

        private void Reset()
        {
            SetIdentityViewScale();
        }

        private void InitializeNearClip()
        {
            // 未設定の論理 Near だけを、Camera の設定値から初期化します。
            if (((Omni.Logical.Scalar)nearClip).IsZero)
            {
                SetIdentityViewScale();
            }
        }

        private void OnEnable()
        {
            InitializeNearClip();
            Enabled?.Invoke();
            // 交点方式(面と視線の交点)を使えない環境なら、理由を 1 回だけ出す。
            OmniFacePlaneCapability.LogOnceIfUnsupported();
            OmniFacePlaneCapability.LogActiveSubShaderOnce();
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
