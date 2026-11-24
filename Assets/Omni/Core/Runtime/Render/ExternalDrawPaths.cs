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
    public static partial class ExternalDrawPaths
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
        /// Editor が設定します: このカメラ（Scene View）の比較表示で、変形前を Shading で描くか。
        /// Runtime の外部描画経路は Editor の表示状態を直接読めないため、この入口を通します。
        /// </summary>
        internal static Func<UnityEngine.Camera, bool> StandardComparisonProvider;

        /// <summary>
        /// このカメラ（Scene View）で、比較表示が変形前を Shading で描く指示を出しているかを返します
        /// （客観で、変形前が Shading のとき）。外部描画経路はこれが true のとき、
        /// <see cref="CreateStandardComparisonFrame"/> の値で、写像しない変形前の姿をもう 1 回描きます。
        /// Omni の Renderer・Terrain は Omni が代わりの物を描きますが、外部経路の形は Omni が知らないためです
        /// （2026-11-23、Earth2 の地表に変形前が無かった）。Wireframe は外部経路では描きません。
        /// </summary>
        public static bool DrawsStandardComparison(UnityEngine.Camera camera)
        {
            Func<UnityEngine.Camera, bool> provider = StandardComparisonProvider;
            return camera != null && camera.cameraType == UnityEngine.CameraType.SceneView &&
                provider != null && provider(camera);
        }

        /// <summary>
        /// 変形前を描く GPU の値を、そのカメラの Radial の値（<paramref name="radialFrame"/>）から作ります。
        /// 写像しない（Mode = −1）・目の差分 0・同じ向きです。物体の姿勢（DrawTransform）は、
        /// 写像の中心を「目の位置」にして作ってください（変形前は目からの物理の差 P − E で描くため）。
        /// </summary>
        public static Omni.Rendering.Radial.GpuFrame CreateStandardComparisonFrame(
            in Omni.Rendering.Radial.GpuFrame radialFrame)
        {
            return new Omni.Rendering.Radial.GpuFrame(
                radialFrame.RadialScale, -1f, 0f, 0f,
                UnityEngine.Vector4.zero, 0f,
                radialFrame.ViewRow0, radialFrame.ViewRow1, radialFrame.ViewRow2);
        }

        private static string s_LastStandardComparisonReport = string.Empty;

        /// <summary>
        /// 外部描画経路が、変形前を描いた結果を報告します（診断用。<c>comparison-status</c> に出ます）。
        /// 撮影の命令は Scene View の見た目と同じにならないことがあるため、描いた部品の数で確かめます。
        /// </summary>
        /// <param name="owner">描いた部品（名前を出します）。</param>
        /// <param name="drawnParts">描いた部分の数（Earth2 なら区画の数）。0 なら描けていません。</param>
        /// <param name="failure">描けなかった理由（描けたら null）。</param>
        public static void ReportStandardComparison(UnityEngine.Object owner, int drawnParts, string failure)
        {
            s_LastStandardComparisonReport = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0}(parts={1}{2})",
                owner != null ? owner.name : "?",
                drawnParts,
                string.IsNullOrEmpty(failure) ? string.Empty : ",failure=" + failure.Replace(' ', '_'));
        }

        /// <summary>直近の <see cref="ReportStandardComparison"/> の内容（無ければ空）。</summary>
        internal static string LastStandardComparisonReport => s_LastStandardComparisonReport;

        /// <summary>報告を消します（診断が読んだ後に呼ぶ）。</summary>
        internal static void ClearStandardComparisonReport() => s_LastStandardComparisonReport = string.Empty;

        /// <summary>
        /// 対応点の線を引く点を、外部描画経路が渡す関数です。<paramref name="points"/> は空で渡されます。
        /// 点は <paramref name="anchor"/> の局所（基底の軸、長さは Logical の単位）の位置で足し、false を返すと線を引きません。
        /// 点の精度は float なので、線を細かく見たい所（写像の中心の近く）の近くに anchor を置いてください。
        /// </summary>
        public delegate bool ComparisonPointSource(
            UnityEngine.Camera camera,
            System.Collections.Generic.List<UnityEngine.Vector3> points,
            out Omni.Logical.RenderPose anchor);

        private static readonly System.Collections.Generic.List<ComparisonPointSource> s_ComparisonPointSources = new();

        /// <summary>
        /// 対応点の線の点を渡す関数を登録します（比較表示で「対応点を結ぶ」が ON のとき、Scene View の再描画ごとに呼ばれます）。
        /// 外部描画経路は Omni の Renderer 収集の外にあり、Omni は線を引く点を知らないためです
        /// （2026-11-23、Earth2 の地表に線が 1 本も無かった）。戻り値を Dispose すると解除します。
        /// </summary>
        public static IDisposable RegisterComparisonPoints(ComparisonPointSource source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            s_ComparisonPointSources.Add(source);
            return new ComparisonPointRegistration(source);
        }

        /// <summary>登録中の点の関数を写します（Editor の比較表示が使う）。</summary>
        internal static void CopyComparisonPointSources(
            System.Collections.Generic.List<ComparisonPointSource> into)
        {
            into.Clear();
            into.AddRange(s_ComparisonPointSources);
        }

        private sealed class ComparisonPointRegistration : IDisposable
        {
            private ComparisonPointSource m_Source;

            public ComparisonPointRegistration(ComparisonPointSource source)
            {
                m_Source = source;
            }

            public void Dispose()
            {
                if (m_Source == null)
                {
                    return;
                }

                s_ComparisonPointSources.Remove(m_Source);
                m_Source = null;
            }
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
