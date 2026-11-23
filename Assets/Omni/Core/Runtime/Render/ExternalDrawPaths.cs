using System;

namespace Omni
{
    /// <summary>
    /// Renderer収集外の外部描画経路が、Omniのcamera準備へ参加するときに宣言する要件です。
    /// </summary>
    [Flags]
    public enum ExternalDrawRequirements : byte
    {
        /// <summary>このCamera境界では何も描かない。</summary>
        None = 0,

        /// <summary>Camera別packet（<c>_OmniRadialCamera_*</c>）を有効にする。</summary>
        CameraPacket = 1 << 0,

        /// <summary>Scene Viewへ実ジオメトリを提出する。Camera別packetも有効にする。</summary>
        SceneViewContent = 1 << 1,
    }

    /// <summary>
    /// GPU駆動の独自drawなど、Omniが収集するRenderer・Terrain・BRGの外にある描画経路の公開入口です。
    /// 外部経路は独自のcamera packet writerを持たず、ここへ要件を登録します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// providerはCameraごとにメインスレッドで呼ばれます。軽く、例外を出さない実装にしてください。
    /// 例外を出したproviderはログを出して自己解除されます。
    /// </para>
    /// <para>
    /// 登録はBRG専用のcamera-relative instance dataを要求しません。外部経路のprecise物体は、
    /// <see cref="RadialGlobalRenderSystem.WriteRadialTransformParameters"/>と
    /// <see cref="RadialGlobalRenderSystem.WriteGpuFrameParameters"/>で物体ごとの値を受け取ります。
    /// </para>
    /// </remarks>
    public static class ExternalDrawPaths
    {
        /// <summary>
        /// このカメラ（Scene View）で、比較表示が Radial 側の実物を隠す指示を出しているかを返します
        /// （客観で、変形後が Shading 以外のとき）。外部描画経路はこれが true のカメラへ描いてはいけません。
        /// Renderer・Terrain・BRG は Omni が隠しますが、外部経路は Omni が描画を止められないためです
        /// （2026-11-23、Earth2 の地表が「変形後 None」でも Scene View に出続けた）。
        /// </summary>
        public static bool SuppressesComparisonTargets(UnityEngine.Camera camera)
        {
            if (camera == null || camera.cameraType != UnityEngine.CameraType.SceneView ||
                RadialGlobalRenderSystem.SceneViewContextProvider == null)
            {
                return false;
            }

            return RadialGlobalRenderSystem.SceneViewContextProvider(camera).SuppressRadialComparisonTargets;
        }

        /// <summary>
        /// 外部描画経路の要件providerを登録します。戻り値をDisposeすると登録を解除します（複数回のDisposeは無視）。
        /// </summary>
        /// <param name="provider">現在の要件を返す関数。</param>
        /// <exception cref="ArgumentNullException"><paramref name="provider"/>がnullのとき。</exception>
        public static IDisposable Register(Func<ExternalDrawRequirements> provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            return RadialGlobalRenderSystem.RegisterAdditionalSharedCameraPacketTargetProvider(
                () => ToSharedCameraPacketRequirements(provider.Invoke()));
        }

        /// <summary>
        /// 公開要件を内部の要件へ写します。Scene Viewの実ジオメトリはCamera別packetを前提にするため、
        /// SceneViewContentはCameraPacketも含めます。camera-relative instance dataは常に要求しません。
        /// </summary>
        internal static RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
            ToSharedCameraPacketRequirements(ExternalDrawRequirements requirements)
        {
            RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements result =
                RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None;
            if ((requirements & (ExternalDrawRequirements.CameraPacket |
                                 ExternalDrawRequirements.SceneViewContent)) != 0)
            {
                result |= RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket;
            }

            if ((requirements & ExternalDrawRequirements.SceneViewContent) != 0)
            {
                result |= RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.SceneViewViewportContent;
            }

            return result;
        }
    }
}
