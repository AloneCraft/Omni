using System;
using Unity.Mathematics;

namespace Omni
{
    /// <summary>
    /// 論理 Near Clip（圧縮前の論理カメラ空間で定義した前面クリップ平面）の唯一の数学正本です。
    /// <para>
    /// 定義は通常の透視カメラの near clip plane と同じ意味を、圧縮後の描画座標ではなく
    /// <b>圧縮前の論理カメラ空間</b>で与えたものです。論理カメラ位置 C、論理前方単位ベクトル F、
    /// 対象の論理位置 P、論理 Near 距離 N に対して
    /// <code>
    /// logicalViewDepth = dot(P - C, F)
    /// 可視条件         = logicalViewDepth &gt;= N
    /// </code>
    /// です。放射距離 <c>length(P - C)</c> による球状クリップでは<b>ありません</b>
    /// （<c>Docs/ナノサイズレンダリングでの制限を解消する仕様.md</c> 第9節が明示的に禁止しています）。
    /// </para>
    /// <para>
    /// ── なぜハードウェア Near 平面で実現できるのか（恒等領域定理）──────────
    /// 放射写像を ρ(d)（方向を厳密に保存し、距離だけを再写像する）とすると、描画空間での
    /// view depth は <c>ρ(d)·cosθ</c> になります（θ は論理前方 F と対象方向のなす角。ワープが
    /// 方向を保存し、かつ描画カメラの目とワープ中心が常に一致するため、論理側と描画側で θ は
    /// 同一です）。したがって
    /// <code>
    /// ハードウェア Near 平面が論理 Near 平面と厳密に一致する
    ///   ⇔ 可視近傍 [0, N/cosθ_min] で ρ が線形（一様倍率 M）である
    /// </code>
    /// が成り立ちます。ρ が線形なら <c>ρ(d)cosθ = M·d·cosθ &gt;= M·N ⇔ d·cosθ &gt;= N</c> が
    /// <b>θ に依らず</b>成立するため、画面中央でも四隅でも同一の論理平面になります。逆に ρ が
    /// 非線形だと <c>ρ(N/cosθ)·cosθ</c> は θ に依存するので、単一の平面では表現できません
    /// （近似の巧拙ではなく原理的な帰結です）。
    /// </para>
    /// <para>
    /// <see cref="RadialMode.ThresholdLinearLog"/> は <c>d &lt;= R</c> で恒等なので、描画単位の条件
    /// <c>renderNear / cosθ_min &lt;= LinearRadius</c> を満たす限り厳密になります
    /// （<see cref="IsExactPlaneRegime"/>）。満たさない構成と
    /// <see cref="RadialMode.SmoothLinearLog"/> では厳密化できないため、
    /// <see cref="TryGetSafeRenderNear"/> が返す「過剰クリップしない」値へ倒します。
    /// </para>
    /// <para>
    /// このクラスは純関数だけを持ちます。状態・Unity 描画 API・Editor API に依存しません。
    /// 写像そのものは複製せず、常に <see cref="RadialSettings.TryMapDistance"/> /
    /// <see cref="RadialSettings.TryUnmapDistance"/> へ委譲します（CPU・カリング・シェーダーで
    /// カーブが分岐しないようにするため）。
    /// </para>
    /// </summary>
    public static class LogicalNearClipMath
    {
        /// <summary>
        /// カリング錐台の near に使う論理距離の上限です。
        /// <para>
        /// これは論理 Near を<b>切り上げる</b>ための値ではありません。カリング near は
        /// 小さくする分にはいくらでも安全（落とす対象が減るだけ）ですが、大きくすると
        /// 本来見えるものを刈ります。したがって <see cref="ConservativeCullingNear"/> は
        /// この上限で<b>下方向にのみ</b>丸めます。
        /// </para>
        /// </summary>
        public const double MaximumCullingNear = 1.0e9;

        /// <summary>
        /// 安全 render near に掛ける丸め誤差の逃げ幅です。
        /// <para>
        /// <see cref="TryGetSafeRenderNear"/> は解析解ですが、double 演算の丸めで真の最小値を
        /// 1ulp 上回ることがあり得ます。上回ると四隅で過剰クリップになる（＝本仕様が最も
        /// 避けたい破れ）ため、常に相対 1e-6 だけ内側へ倒します。過小クリップ側の誤差は
        /// 見た目に出ない大きさで、かつ「過剰クリップしない」という保証を壊しません。
        /// </para>
        /// </summary>
        public const double SafeRenderNearGuard = 1.0 - 1.0e-6;

        /// <summary>
        /// <see cref="TryGetLogicalViewDepth"/> が内積の前にスケーリングへ切り替える大きさです。
        /// double の二乗がオーバーフローしない範囲に十分な余裕を持たせています。
        /// </summary>
        private const double OverflowGuardMagnitude = 1.0e150;

        /// <summary>
        /// カメラ相対の論理位置から、論理 view depth（前方方向の符号付き成分）を求めます。
        /// </summary>
        /// <remarks>
        /// <paramref name="cameraRelativeLogical"/> は<b>圧縮前</b>のカメラ相対論理ベクトルです。
        /// 巨大な論理絶対座標を float へ落としてからカメラ位置を引いた値を渡してはいけません
        /// （その時点でナノ差分が消えます）。呼び出し側は
        /// <c>LogicalRenderPose.TryGetRelative</c> のように固定小数点で相対化してから渡してください。
        /// </remarks>
        /// <param name="cameraRelativeLogical">圧縮前のカメラ相対論理位置。</param>
        /// <param name="forward">論理前方ベクトル。正規化されていなくても構いません。</param>
        /// <param name="viewDepth">論理 view depth。失敗時は 0。</param>
        /// <returns>入出力がすべて有限で、前方ベクトルが零でなければ true。</returns>
        public static bool TryGetLogicalViewDepth(
            double3 cameraRelativeLogical, double3 forward, out double viewDepth)
        {
            viewDepth = 0.0;
            if (!IsFinite(cameraRelativeLogical) || !IsFinite(forward))
            {
                return false;
            }

            double forwardLength = math.length(forward);
            if (!IsPositiveFinite(forwardLength))
            {
                return false;
            }

            double3 unitForward = forward / forwardLength;
            double maxAbs = math.cmax(math.abs(cameraRelativeLogical));
            if (maxAbs <= 0.0)
            {
                return true;
            }

            double candidate;
            if (maxAbs > OverflowGuardMagnitude)
            {
                // この規模では相対誤差が問題にならないので、素直に正規化してから内積します。
                candidate = math.dot(cameraRelativeLogical / maxAbs, unitForward) * maxAbs;
            }
            else
            {
                // ナノ差分を保つのはこちらの経路です。除算を挟まないので、
                // カメラ相対化の時点で保たれていた精度をそのまま内積へ通します。
                candidate = math.dot(cameraRelativeLogical, unitForward);
            }

            if (!IsFiniteScalar(candidate))
            {
                return false;
            }

            viewDepth = candidate;
            return true;
        }

        /// <summary>
        /// 論理 Near 平面までの符号付き距離を求めます。負なら手前（クリップ対象）です。
        /// </summary>
        /// <param name="cameraRelativeLogical">圧縮前のカメラ相対論理位置。</param>
        /// <param name="forward">論理前方ベクトル。</param>
        /// <param name="logicalNear">正で有限な論理 Near 距離。</param>
        /// <param name="signedDistance"><c>logicalViewDepth - logicalNear</c>。失敗時は 0。</param>
        /// <returns>算出に成功した場合は true。</returns>
        public static bool TryGetSignedNearDistance(
            double3 cameraRelativeLogical, double3 forward, double logicalNear,
            out double signedDistance)
        {
            signedDistance = 0.0;
            if (!IsPositiveFinite(logicalNear))
            {
                return false;
            }

            if (!TryGetLogicalViewDepth(cameraRelativeLogical, forward, out double viewDepth))
            {
                return false;
            }

            double candidate = viewDepth - logicalNear;
            if (!IsFiniteScalar(candidate))
            {
                return false;
            }

            signedDistance = candidate;
            return true;
        }

        /// <summary>
        /// 透視投影の視錐台で、前方から最も外れる方向（四隅＝対角）のコサインです。
        /// </summary>
        /// <remarks>
        /// <c>cos(atan(sqrt(tanV^2 + tanH^2)))</c> を <c>1/sqrt(1 + tanV^2 + tanH^2)</c> として
        /// 直接評価します（atan と cos を往復させないため、丸めが 1 段で済みます）。
        /// 画面端ではなく<b>四隅</b>で評価するのが要点です。端だけで評価すると四隅が過剰クリップされます。
        /// </remarks>
        /// <param name="verticalFovDegrees">0 より大きく 180 未満の垂直画角。</param>
        /// <param name="aspect">正で有限なアスペクト比（横/縦）。</param>
        /// <param name="cosMinAngle">(0,1] のコサイン。失敗時は 0。</param>
        /// <returns>算出に成功した場合は true。</returns>
        public static bool TryGetPerspectiveCosMinAngle(
            double verticalFovDegrees, double aspect, out double cosMinAngle)
        {
            cosMinAngle = 0.0;
            if (!IsPositiveFinite(aspect) ||
                !IsFiniteScalar(verticalFovDegrees) ||
                verticalFovDegrees <= 0.0 ||
                verticalFovDegrees >= 180.0)
            {
                return false;
            }

            double tangentVertical = Math.Tan(verticalFovDegrees * 0.5 * Math.PI / 180.0);
            if (!IsPositiveFinite(tangentVertical))
            {
                return false;
            }

            double tangentHorizontal = tangentVertical * aspect;
            if (!IsPositiveFinite(tangentHorizontal))
            {
                return false;
            }

            double candidate = 1.0 / Math.Sqrt(
                1.0 + (tangentVertical * tangentVertical) + (tangentHorizontal * tangentHorizontal));
            if (!IsPositiveFinite(candidate) || candidate > 1.0)
            {
                return false;
            }

            cosMinAngle = candidate;
            return true;
        }

        /// <summary>
        /// 平行投影で、論理 Near 平面上のビューボリューム四隅方向のコサインです。
        /// </summary>
        /// <remarks>
        /// 平行投影ではレイが平行なので画角という概念がありません。代わりに「Near 平面上の
        /// 可視矩形の四隅」がワープ中心から見て最も外れた方向になるため、そこで評価します。
        /// </remarks>
        /// <param name="logicalNear">正で有限な論理 Near 距離。</param>
        /// <param name="orthographicSize">正で有限な、ビューボリュームの半高。</param>
        /// <param name="aspect">正で有限なアスペクト比（横/縦）。</param>
        /// <param name="cosMinAngle">(0,1] のコサイン。失敗時は 0。</param>
        /// <returns>算出に成功した場合は true。</returns>
        public static bool TryGetOrthographicCosMinAngle(
            double logicalNear, double orthographicSize, double aspect, out double cosMinAngle)
        {
            cosMinAngle = 0.0;
            if (!IsPositiveFinite(logicalNear) ||
                !IsPositiveFinite(orthographicSize) ||
                !IsPositiveFinite(aspect))
            {
                return false;
            }

            double halfHeight = orthographicSize;
            double halfWidth = orthographicSize * aspect;
            if (!IsPositiveFinite(halfWidth))
            {
                return false;
            }

            // 三成分の最大で割ってから合成し、極端な比でも二乗がオーバーフローしないようにします。
            double scale = Math.Max(logicalNear, Math.Max(halfWidth, halfHeight));
            double near = logicalNear / scale;
            double width = halfWidth / scale;
            double height = halfHeight / scale;
            double candidate = near / Math.Sqrt((near * near) + (width * width) + (height * height));
            if (!IsPositiveFinite(candidate) || candidate > 1.0)
            {
                return false;
            }

            cosMinAngle = candidate;
            return true;
        }

        /// <summary>
        /// ハードウェア Near 平面が論理 Near 平面と<b>厳密に</b>一致する構成かどうかを返します。
        /// </summary>
        /// <remarks>
        /// クラスの説明にある恒等領域定理そのものです。
        /// <see cref="RadialMode.ThresholdLinearLog"/> の恒等領域（描画単位の <c>d &lt;= R</c>）が
        /// 可視 Near 近傍を丸ごと覆っているときだけ true になります。
        /// <see cref="RadialMode.SmoothLinearLog"/> は原点でも傾きが 1/ln2 で恒等ではないため、
        /// 常に false です。
        /// </remarks>
        /// <param name="settings">対象カメラのワープ設定。</param>
        /// <param name="logicalNear">正で有限な論理 Near 距離。</param>
        /// <param name="cosMinAngle">(0,1] のコサイン。</param>
        /// <returns>厳密に一致する場合は true。</returns>
        public static bool IsExactPlaneRegime(
            in RadialSettings settings, double logicalNear, double cosMinAngle)
        {
            if (settings.Mode != RadialMode.ThresholdLinearLog)
            {
                return false;
            }

            if (!IsPositiveFinite(logicalNear) || !IsPositiveFinite(cosMinAngle) || cosMinAngle > 1.0)
            {
                return false;
            }

            // 恒等領域の判定は「カーブへ渡す直前の値」で行う必要があります（M-inside）。
            double scaledCornerDistance = settings.ViewScale * (logicalNear / cosMinAngle);
            if (!IsPositiveFinite(scaledCornerDistance))
            {
                return false;
            }

            return scaledCornerDistance <= settings.LinearRadius;
        }

        /// <summary>
        /// 表示領域内の論理 Near 平面より奥の点を、ハードウェア Near が先に切らない
        /// 安全な描画空間 near を返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 求めるのは <c>min over θ of ρ(N/cosθ)·cosθ</c> です。<c>ρ(x)/x</c> は本プロジェクトの
        /// 2 つのカーブ（ThresholdLinearLog / SmoothLinearLog）いずれでも単調非増加なので、
        /// 最小は cosθ が最小になる点、すなわち<b>視錐台の四隅</b>で取ります。したがって解析解は
        /// <c>map(N / cosθ_min) · cosθ_min</c> です。中央方向の <c>map(N)</c> だけを使うと、
        /// 画面端・四隅で本来残るべきジオメトリが先に切られます。
        /// </para>
        /// <para>
        /// 恒等領域内では結果が <c>ViewScale · N</c>（＝ Camera の Near Clip）と解析的に一致します。
        /// 呼び出し側は <see cref="IsExactPlaneRegime"/> が true のとき、丸め差を持ち込まないよう
        /// この関数の結果ではなく Camera の値をそのまま使ってください。
        /// </para>
        /// </remarks>
        /// <param name="settings">対象カメラのワープ設定。</param>
        /// <param name="logicalNear">正で有限な論理 Near 距離。</param>
        /// <param name="cosMinAngle">(0,1] のコサイン。</param>
        /// <param name="safeRenderNear">正で有限な描画空間 near。失敗時は 0。</param>
        /// <returns>算出に成功した場合は true。</returns>
        public static bool TryGetSafeRenderNear(
            in RadialSettings settings, double logicalNear, double cosMinAngle,
            out double safeRenderNear)
        {
            safeRenderNear = 0.0;
            if (!IsPositiveFinite(logicalNear) || !IsPositiveFinite(cosMinAngle) || cosMinAngle > 1.0)
            {
                return false;
            }

            double cornerDistance = logicalNear / cosMinAngle;
            if (!IsPositiveFinite(cornerDistance))
            {
                return false;
            }

            if (!settings.TryMapDistance(cornerDistance, out double mappedCorner) ||
                !IsPositiveFinite(mappedCorner))
            {
                return false;
            }

            double candidate = mappedCorner * cosMinAngle * SafeRenderNearGuard;
            if (!IsPositiveFinite(candidate))
            {
                return false;
            }

            safeRenderNear = candidate;
            return true;
        }

        /// <summary>
        /// <see cref="TryGetSafeRenderNear"/> を使ったときに、画面中央で発生する過小クリップの
        /// 割合を返します。厳密な構成では 0 です。
        /// </summary>
        /// <remarks>
        /// 安全 render near は四隅を基準に決まるため、非線形カーブでは画面中央のクリップ位置が
        /// 論理 Near より手前へずれます（＝わずかに余分に描かれます）。<b>過剰</b>クリップは
        /// 起きませんが、量が分からないと「仕様どおりか」を判断できないため、Inspector と
        /// テストが読める形で返します。
        /// </remarks>
        /// <param name="settings">対象カメラのワープ設定。</param>
        /// <param name="logicalNear">正で有限な論理 Near 距離。</param>
        /// <param name="cosMinAngle">(0,1] のコサイン。</param>
        /// <param name="ratio">0 以上 1 未満の過小クリップ率。失敗時は 0。</param>
        /// <returns>算出に成功した場合は true。</returns>
        public static bool TryGetCenterUnderClipRatio(
            in RadialSettings settings, double logicalNear, double cosMinAngle, out double ratio)
        {
            ratio = 0.0;
            if (IsExactPlaneRegime(in settings, logicalNear, cosMinAngle))
            {
                return true;
            }

            if (!TryGetSafeRenderNear(in settings, logicalNear, cosMinAngle, out double safeRenderNear))
            {
                return false;
            }

            if (!settings.TryUnmapDistance(safeRenderNear, out double centerLogicalNear) ||
                !IsPositiveFinite(centerLogicalNear))
            {
                return false;
            }

            double candidate = 1.0 - (centerLogicalNear / logicalNear);
            if (!IsFiniteScalar(candidate))
            {
                return false;
            }

            ratio = Math.Clamp(candidate, 0.0, 1.0);
            return true;
        }

        /// <summary>
        /// CPU カリング錐台へ渡す、保守的な論理 near を返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// カリング行列は<b>実（論理）座標空間</b>で組まれるため、その near 平面はそのまま
        /// 論理 Near 平面になります。可視点は必ず <c>d &gt;= d·cosθ &gt;= N</c> を満たすので、
        /// near に N をそのまま入れて保守性が保たれます（逆写像を挟む必要はありません）。
        /// </para>
        /// <para>
        /// 丸めは<b>下方向にのみ</b>行います。小さくすると落とす対象が減るだけで安全ですが、
        /// 大きくすると本来見えるものを刈ります。以前ここには <c>Clamp(near, 1.0e-9, 1.0e9)</c>
        /// という下限があり、1nm 未満の論理 Near を 1e-9 へ<b>切り上げて</b>いました。
        /// ナノ用途ではこれが直接「手前が消える」不具合になります。
        /// </para>
        /// </remarks>
        /// <param name="logicalNear">論理 Near 距離。不正値は 0（カリングしない側）へ倒します。</param>
        /// <returns>0 以上 <see cref="MaximumCullingNear"/> 以下の値。</returns>
        public static double ConservativeCullingNear(double logicalNear)
        {
            if (double.IsNaN(logicalNear) || logicalNear <= 0.0)
            {
                return 0.0;
            }

            if (double.IsPositiveInfinity(logicalNear))
            {
                return MaximumCullingNear;
            }

            return Math.Min(logicalNear, MaximumCullingNear);
        }

        private static bool IsFiniteScalar(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsPositiveFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }

        private static bool IsFinite(double3 value)
        {
            return IsFiniteScalar(value.x) && IsFiniteScalar(value.y) && IsFiniteScalar(value.z);
        }
    }
}
