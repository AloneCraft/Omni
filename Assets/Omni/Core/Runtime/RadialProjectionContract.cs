using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Radial(対数)カメラのnear/farクリップ平面契約の正本です。
    /// <para>
    /// <see cref="Camera.nearClipPlane"/>/<see cref="Camera.farClipPlane"/>は、放射写像
    /// （<see cref="RadialSettings.TryMapLog2Distance"/>）の出力レンジそのものを正本とします。
    /// 論理Far Clipがどれだけ巨大でも、写像後のFarは有限の描画距離（S=1・M=1でfar=Scalar.MaxValueなら約95）に
    /// 収まるため、未ワープの実SceneバウンドからCamera.farClipPlaneを実距離スケール（1e6m級）まで
    /// 押し上げる必要はRadial描画には存在しません。Radial非対応コンテンツは既に
    /// <c>RadialGlobalRenderSystem.WarnCompatibilityOnce(NonRadialRendererHidden)</c>でRadialカメラ
    /// では非表示にされているため、実Sceneバウンドを混ぜても救えるものがありません。
    /// </para>
    /// <para>
    /// それでも近似・ユーザー指定・補助描画由来でfar/near比が壊れ得るため、
    /// <see cref="TryCondition"/> は<b>near側を正本として守り、farだけを縮める</b>最終防波堤です。
    /// float32の<see cref="Matrix4x4.Perspective(float,float,float,float)"/>はfar/near比が
    /// 極端に大きいとm22（<c>-(far+near)/(far-near)</c>）が厳密に-1.0fへ丸まり、
    /// Far平面の法線がゼロベクトルになって正規化がNaN/Infinityを生みます
    /// （near=0.01/far=1,000,000の実測で確認済み）。
    /// <see cref="MaxSafeCullingFarNearRatio"/>はこの退化を避ける保守的な上限であり、
    /// 上限を超えた直後に必ず退化するという境界ではありません。
    /// near/farへ同じ係数を掛けても比そのものは変わらないため、「両方を後スケールする」対処は
    /// 退化を一切避けられません。比を縮める必要があり、それは必ずnearを奥へ動かすかfarを手前へ
    /// 動かすかの二択です。本契約はfarを縮める側を選びます（near側の物体は写像で正しく描け続け、
    /// 失われるのはどのみち非表示の非対応コンテンツを救うための余剰distanceだけのため）。
    /// </para>
    /// </summary>
    internal static class RadialProjectionContract
    {
        /// <summary>
        /// float32の透視投影でfar/near比の退化を避けるための保守的な上限です（2^20）。
        /// </summary>
        internal const float MaxSafeCullingFarNearRatio = 1_048_576f;

        /// <summary>
        /// 正の有限なnear/farが順序を満たし、far/near比が保守的な上限内かを返します。
        /// </summary>
        internal static bool IsWellConditioned(float near, float far)
        {
            if (!IsPositiveFinite(near) || !IsPositiveFinite(far) || far <= near)
            {
                return false;
            }

            float ratio = far / near;
            return IsPositiveFinite(ratio) && ratio <= MaxSafeCullingFarNearRatio;
        }

        /// <summary>
        /// far/near比が保守的な上限を超える場合、nearを正本として維持しfarだけを縮めます。
        /// near/farが正の有限値でない、farがnear以下、または縮小後のfarが不正な場合は、
        /// farを変更せずfalseを返します（呼び出し側は既存の投影を保持してください）。
        /// </summary>
        internal static bool TryCondition(float near, ref float far) =>
            TryCondition(near, ref far, MaxSafeCullingFarNearRatio);

        /// <summary>
        /// 遠い Point／Spot を照らすためにだけ使う far/near 比の上限です（2^22）。
        /// m22 が -1 へ丸まる退化は比がおよそ 2^24〜2^25 を越えた所で起きる見込みなので、2^22 は m22 の丸めに
        /// 4 単位ほどの余裕を残します。通常の上限 <see cref="MaxSafeCullingFarNearRatio"/> は変えず、写像して描く
        /// Camera の far が光の照らす範囲のためだけに足りない時だけ、光の要る far までに限って使います
        /// （D05 で 50 km 先の点光源が比 約 3.5×10^6 で照らし、ほかの画素は崩れないことを実測。
        /// DevelopmentDocs/refactoring-designs/20261113-1642-logical-far-lights.md の未決事項 4）。
        /// </summary>
        internal const float MaxSafeLightFarNearRatio = 4_194_304f;

        /// <summary><paramref name="maxRatio"/> を上限として、far/near 比が上限を越える時は far を縮めます。</summary>
        internal static bool TryCondition(float near, ref float far, float maxRatio)
        {
            if (!IsPositiveFinite(near) || !IsPositiveFinite(far) || far <= near ||
                !IsPositiveFinite(maxRatio) || maxRatio > MaxSafeLightFarNearRatio)
            {
                return false;
            }

            float ratio = far / near;
            if (IsPositiveFinite(ratio) && ratio <= maxRatio)
            {
                return true;
            }

            float clampedFar = near * maxRatio;
            if (!IsPositiveFinite(clampedFar) || clampedFar <= near)
            {
                return false;
            }

            far = clampedFar;
            return true;
        }

        private static bool IsPositiveFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
        }
    }
}
