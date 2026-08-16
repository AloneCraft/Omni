namespace ScaleSpace.Render
{
    /// <summary>
    /// あるカメラのワープ元（<see cref="RadialCamera"/>）と、それを適用してよい範囲を
    /// まとめて表します。
    /// <para>
    /// 適用範囲を <c>ApplyCullingMatrixOverride</c> と <c>ApplyShellCulling</c> の
    /// 2 段に分けているのは、両者の安全性がまったく違うためです。
    /// <c>camera.cullingMatrix</c> は Unity がカメラごとに保持するプロパティなので、
    /// ワープ中心が描画中カメラ自身の位置と一致してさえいれば、誰が上書きしても
    /// 他のカメラには影響しません。一方 <see cref="Renderer.forceRenderingOff"/> は
    /// カメラに紐付かないグローバルなフラグで、「1 フレーム内でカメラは順次描画され、
    /// 同時にアクティブなのは 1 台」という前提の上でしか安全に使えません
    /// （<see cref="RadialCullingSystem"/> 参照）。Play モード中は Game カメラと
    /// Scene View が同一フレーム内で両方描画されるためこの前提が崩れるので、
    /// シェルカリングだけは「権限を持つカメラ」に限定します。
    /// </para>
    /// <para>
    /// <c>ApplyShellCulling</c> は <c>ApplyCullingMatrixOverride</c> の部分集合です
    /// （シェルカリングを適用してよいなら cullingMatrix の上書きも必ず妥当）。
    /// 呼び出し側が矛盾した組み合わせを作れないよう、生成はファクトリメソッド経由に限定しています。
    /// </para>
    /// </summary>
    public readonly struct RadialWarpSource
    {
        public readonly RadialCamera Driver;
        public readonly bool ApplyCullingMatrixOverride;
        public readonly bool ApplyConservativeObserverCulling;
        /// <summary>
        /// Observerカリングを使う場合に通常視錘台も含めるかどうかです。
        /// 外部Observerではfalseにして余分なRenderer候補を抑えます。Scene Viewの基準カメラ
        /// 比較ではObserverカリング自体を無効化するため、この値は描画に影響しません。
        /// </summary>
        public readonly bool IncludeUnwarpedCullingVolume;
        public readonly bool ApplyShellCulling;
        public readonly bool IsSelfCentered;

        private RadialWarpSource(
            RadialCamera driver,
            bool applyCullingMatrixOverride,
            bool applyConservativeObserverCulling,
            bool includeUnwarpedCullingVolume,
            bool applyShellCulling,
            bool isSelfCentered)
        {
            Driver = driver;
            ApplyCullingMatrixOverride = applyCullingMatrixOverride;
            ApplyConservativeObserverCulling = applyConservativeObserverCulling;
            IncludeUnwarpedCullingVolume = includeUnwarpedCullingVolume;
            ApplyShellCulling = applyShellCulling;
            IsSelfCentered = isSelfCentered;
        }

        /// <summary>ワープ元が無い状態です。呼び出し側は恒等（ワープ無効）として扱います。</summary>
        public static readonly RadialWarpSource None = default;

        /// <summary>ドライバが有効かどうかです。無効なドライバは恒等として扱われます。</summary>
        public bool HasDriver => Driver != null && Driver.enabled;

        /// <summary>
        /// 描画中カメラ自身がワープ中心の実カメラです（Game カメラ本来の経路）。
        /// ワープ中心＝自分の位置なので、cullingMatrix・シェルカリングの両方を適用してよい。
        /// </summary>
        public static RadialWarpSource Owner(RadialCamera driver)
        {
            return new RadialWarpSource(driver,true,false,false,true,false);
        }

        /// <summary>
        /// Scene View カメラ自身が中心のときの経路です。ワープ中心＝描画中カメラ自身の位置なので
        /// cullingMatrix の上書きは妥当ですが、シェルカリングは Play モード中は Game カメラへ譲る
        /// 必要があるため、呼び出し側から権限の有無を渡してもらいます。
        /// </summary>
        public static RadialWarpSource SelfCentered(RadialCamera driver, bool applyShellCulling)
        {
            return new RadialWarpSource(driver,true,false,false,applyShellCulling,true);
        }

        /// <summary>
        /// 基準カメラを切り替えて別カメラの <see cref="RadialCamera"/> を借りる経路です。
        /// 外部観察カメラでは位置が一致する場合にOwnerと同じnear/far補正を使い、異なる場合は
        /// 保守的な逆写像ボリュームを使います。Scene Viewの基準カメラ比較では、描画欠落を
        /// 避けるためRenderSystem側がObserverカリングをfail-openへ切り替えます。
        /// シェルカリングは複数カメラへの影響を避けるためObserverでは適用しません。
        /// </summary>
        /// <param name="includeUnwarpedCullingVolume">
        /// 通常の非ワープ視錘台も保守的なカリング範囲へ含めるかどうかです。
        /// Scene View比較用の通常視錘台を含める値としてtrue、外部Observerではfalseにします。
        /// </param>
        public static RadialWarpSource Observer(
            RadialCamera driver,
            bool includeUnwarpedCullingVolume = false)
        {
            return new RadialWarpSource(
                driver,
                false,
                true,
                includeUnwarpedCullingVolume,
                false,
                false);
        }
    }
}
