using UnityEngine;

namespace Omni.Verification
{
    /// <summary>Shader Graph の見本（Graph・HLSL・Scene・文書）の置き場所。</summary>
    public static class GraphSamplePaths
    {
        /// <summary>見本の Graph と Custom Function の HLSL。</summary>
        public static readonly string ShaderFolder = OmniProductPaths.Combine("Verification/Shaders/GraphSamples");
        /// <summary>見本の Scene（1つの見本に1つ）。</summary>
        public const string SceneFolderRelative = "Verification/Functions/Shaders/GraphSamples";
        public static readonly string SceneFolder = OmniProductPaths.Combine(SceneFolderRelative);
        /// <summary>見本の Material（Scene は変換前の Material だけを保存します）。</summary>
        public static readonly string MaterialFolder = OmniProductPaths.Combine("Verification/Generated/Materials/GraphSamples");
        /// <summary>文書の正本（Markdown）。</summary>
        public static readonly string DocumentMarkdown = OmniProductPaths.Combine("Documentation/ShaderGraphSamples.md");
        /// <summary>文書の Markdown から生成した HTML（Scene の「文書を開く」が開きます）。</summary>
        public static readonly string DocumentHtml = OmniProductPaths.Combine("Documentation/ShaderGraphSamples.html");

        /// <summary>見本の Scene が使う体積プロファイル（露出とトーンマッピング）。本体だけで動くよう、本体の中に置く複製です。</summary>
        public static readonly string PostProcessPath = OmniProductPaths.Combine("Verification/Generated/GraphSamples/PostProcess.asset");
        /// <summary>Planet の見本が使う月の反射率の画像（縮小版）。</summary>
        public static readonly string MoonTexturePath = OmniProductPaths.Combine("Verification/Generated/GraphSamples/MoonAlbedo.png");

        public static string GraphPath(string sample) => ShaderFolder + "/OmniGraph" + sample + ".shadergraph";
        public static string HlslPath(string sample) => ShaderFolder + "/OmniGraph" + sample + ".hlsl";
        public static string ScenePath(string sample) => SceneFolder + "/" + sample + ".unity";
    }

    /// <summary>
    /// Shader Graph の見本の Scene の部品（Scene に1つ）。
    /// <para>
    /// 列は既存のシェーダーの Module の Scene と同じく「URP（変換前の Graph）／ Radial 恒等／ Radial 対数」の3列です。
    /// Scene は変換前の Material だけを保存し、
    /// Radial 恒等・Radial 対数の列（全画面の見本では床と柱も）は、Editor が開いたときに利用者の環境で生成した Radial 版（Assets/Radial/User の下。追跡しない）へ差し替えます
    /// （<see cref="Converted"/>。保存の直前に元へ戻し、保存の後に戻し直します）。Radial 版を用意できなければ、その列は描かず理由を表示します。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GraphSampleFixture : MonoBehaviour
    {
        [SerializeField] private string m_Sample;
        [Tooltip("変換前の Shader Graph の Material（URP の列）。Radial の列もこの Material を保存し、開いたときに Radial 版へ差し替えます。")]
        [SerializeField] private Material m_Source;
        [Tooltip("Radial 恒等・Radial 対数の列の Renderer（開いたときに、それぞれの変換前の Material の Radial 版へ差し替える）。")]
        [SerializeField] private Renderer[] m_Converted = new Renderer[0];
        [Tooltip("Converted の Renderer ごとの変換前の Material（保存の前にこれへ戻します）。")]
        [SerializeField] private Material[] m_ConvertedSources = new Material[0];
        [Tooltip("全画面の見本の描画（Radial を有効にしたとき、Radial 版の Material へ差し替える）。")]
        [SerializeField] private GraphSampleFullscreenPass m_FullscreenPass;
        [Tooltip("比べる手書きのシェーダーの Renderer（4列目）。")]
        [SerializeField] private Renderer m_HandWritten;
        [Tooltip("Graph 版の深度の制限（画面の説明に出す要約）。")]
        [SerializeField, TextArea(2, 6)] private string m_DepthLimit;

        /// <summary>見本の名前（例: BlackHole）。</summary>
        public string Sample => m_Sample;
        public Material Source => m_Source;
        public Renderer[] Converted => m_Converted;
        /// <summary><see cref="Converted"/> と同じ並びの、変換前の Material。</summary>
        public Material[] ConvertedSources => m_ConvertedSources;
        public GraphSampleFullscreenPass FullscreenPass => m_FullscreenPass;
        public Renderer HandWritten => m_HandWritten;
        public string DepthLimit => m_DepthLimit;

        /// <summary>Radial 版へ差し替えられなかった理由（差し替え済み・未実行なら空）。Editor が設定し、画面の説明に出します。</summary>
        public string ConversionFailure { get; set; } = string.Empty;

        public void Configure(string sample, Material source, Renderer[] converted, GraphSampleFullscreenPass fullscreenPass,
            Renderer handWritten, string depthLimit)
        {
            m_Sample = sample;
            m_Source = source;
            m_Converted = converted ?? new Renderer[0];
            m_ConvertedSources = System.Array.ConvertAll(m_Converted, renderer => renderer != null ? renderer.sharedMaterial : null);
            m_FullscreenPass = fullscreenPass;
            m_HandWritten = handWritten;
            m_DepthLimit = depthLimit;
        }
    }
}
