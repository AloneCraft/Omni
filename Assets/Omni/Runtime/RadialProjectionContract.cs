using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Radial(対数)カメラのnear/farクリップ平面契約の正本です。
    /// <para>
    /// <see cref="Camera.nearClipPlane"/>/<see cref="Camera.farClipPlane"/>は、放射写像
    /// （<see cref="RadialSettings.TryMapLog2Distance"/>）の出力レンジそのものを正本とします。
    /// 論理Far Clipがどれだけ巨大でも、写像後のFarは有限の描画距離（既定R=S=10なら数百〜数千m）に
    /// 収まるため、未ワープの実SceneバウンドからCamera.farClipPlaneを実距離スケール（1e6m級）まで
    /// 押し上げる必要はRadial描画には存在しません。Radial非対応コンテンツは既に
    /// <c>RadialGlobalRenderSystem.WarnCompatibilityOnce(NonRadialRendererHidden)</c>でRadialカメラ
    /// では非表示にされているため、実Sceneバウンドを混ぜても救えるものがありません。
    /// </para>
    /// <para>
    /// それでも近似・ユーザー指定・補助描画由来でfar/near比が壊れ得るため、
    /// <see cref="TryCondition"/> は<b>near側を正本として守り、farだけを縮める</b>最終防波堤です。
    /// float32の<see cref="Matrix4x4.Perspective(float,float,float,float)"/>はnear/far比が
    /// <see cref="RadialGlobalRenderSystem.MaxSafeCullingFarNearRatio"/>を超えるとm22
    /// （<c>-(far+near)/(far-near)</c>）が厳密に-1.0fへ丸まり、Far平面の法線がゼロベクトルになって
    /// 正規化がNaN/Infinityを生みます（near=0.01/far=1,000,000の実測で確認済み。
    /// Console/Editor.logの「Culling plane 5 is non-finite」がこれです）。
    /// near/farへ同じ係数を掛けても比そのものは変わらないため、「両方を後スケールする」対処は
    /// 退化を一切避けられません。比を縮める必要があり、それは必ずnearを奥へ動かすかfarを手前へ
    /// 動かすかの二択です。本契約はfarを縮める側を選びます（near側の物体は写像で正しく描け続け、
    /// 失われるのはどのみち非表示の非対応コンテンツを救うための余剰distanceだけのため）。
    /// </para>
    /// </summary>
    internal static class RadialProjectionContract
    {
        /// <summary>
        /// near/farが<see cref="Matrix4x4.Perspective(float,float,float,float)"/>へfloat32のまま
        /// 渡しても退化しない比に収まっているかを返します。
        /// </summary>
        internal static bool IsWellConditioned(float near, float far)
        {
            return RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(near, far);
        }

        /// <summary>
        /// near/far比が退化する場合、nearを正本として維持しfarだけを縮めます。
        /// nearそのものが不正、またはfarがnear以下の場合はfalseを返します（呼び出し側は
        /// 上書きを諦めて既存の投影を保持してください）。
        /// </summary>
        internal static bool TryCondition(float near, ref float far)
        {
            if (!IsPositiveFinite(near) || !IsPositiveFinite(far) || far <= near)
            {
                return false;
            }

            if (IsWellConditioned(near, far))
            {
                return true;
            }

            float clampedFar = near * RadialGlobalRenderSystem.MaxSafeCullingFarNearRatio;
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
