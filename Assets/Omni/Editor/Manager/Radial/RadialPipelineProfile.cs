namespace Omni.Editor.Manager.Radial
{
    /// <summary>
    /// 「どのレンダーパイプラインを、どのシンボルで乗っ取るか」の記述子です。
    /// <para>
    /// 対応 RP を増やすときに触るのはここと <c>RadialVertexInject.hlsl</c> の
    /// <c>#elif</c> ブロックだけになるよう、パイプライン固有の知識を 1 箇所へ集めています。
    /// </para>
    /// <para>
    /// 現在は URP のみです。HDRP は本プロジェクトに未インストールで検証できないため、
    /// 推測で記述子を足すことはしていません（既定でカメラ相対レンダリングを行うため、
    /// そもそも RadialWarp の前提から組み替えが必要です）。ビルトインパイプライン
    /// （<c>CGPROGRAM</c> / <c>UnityCG.cginc</c>）も対象外で、乗っ取り対象が
    /// <c>UnityObjectToClipPos</c> 系に変わります。
    /// </para>
    /// </summary>
    internal sealed class RadialPipelineProfile
    {
        /// <summary>診断メッセージ用の識別子。</summary>
        internal string Id;

        /// <summary>
        /// このパイプラインの Core が定義するガードマクロ。
        /// 「型と本来の関数が読み込み済みである」ことの目印として使います。
        /// </summary>
        internal string GuardMacro;

        /// <summary>
        /// マクロで差し替える関数名。<b>すべて引数 1 個</b>である必要があります
        /// （関数形式マクロは呼び出し側の引数個数と一致しないと展開されないため）。
        /// 上流がこれらへ既定引数やオーバーロードを入れると静かに失敗するので、
        /// 上流契約テストで arity を主張しています。
        /// </summary>
        internal string[] HookSymbols;

        /// <summary>注入する include の論理パス。</summary>
        internal string InjectIncludePath;

        /// <summary>
        /// パイプラインの Core.hlsl の論理パス。<see cref="GuardMacro"/> を定義する include で、
        /// シーンビュー選択パス(<c>ScenePickingPass</c>/<c>SceneSelectionPass</c>)を新規合成する際に
        /// 単独で include するために使う。
        /// </summary>
        internal string CoreIncludePath;

        /// <summary>
        /// 注入と同時に定義するマクロ。<c>RadialVertexInject.hlsl</c> 側の
        /// <c>#error</c> アサーションと対になっており、「注入したのにガードが立っていない」
        /// ＝挿入位置を外した、を即コンパイルエラーにします。
        /// </summary>
        internal string ExpectActiveMacro;

        /// <summary>このパイプラインのパッケージ論理パス接頭辞。</summary>
        internal string[] PackagePrefixes;

        /// <summary>ワープを注入してはいけない LightMode。</summary>
        internal string[] SkipLightModes;

        /// <summary>
        /// フルスクリーン描画（ポストプロセス・Blit）であることの目印になるヘッダ。
        /// <para>
        /// これらのパスは画面全体を覆う三角形をクリップ空間へ直接置くもので、
        /// 「カメラからの距離」でワープする対象ではありません。ワープすると画面が壊れます。
        /// </para>
        /// <para>
        /// LightMode やシェーダー名では判別できません。URP の <c>OnTileUberPost.shader</c> は
        /// <c>Hidden/</c> を付けずに <c>Shader "OnTileUberPost"</c> と宣言されており、
        /// しかも XR 可視性メッシュのパスは実ジオメトリを描くため
        /// <c>TransformObjectToHClip</c> を本当に呼びます。したがって
        /// 「乗っ取り対象を呼ぶか」だけでは足りず、閉包の中身で判定する必要があります。
        /// </para>
        /// </summary>
        internal string[] FullscreenMarkerPaths;

        internal static readonly RadialPipelineProfile Universal = new RadialPipelineProfile
        {
            Id = "URP",
            GuardMacro = "UNIVERSAL_PIPELINE_CORE_INCLUDED",
            HookSymbols = new[]
            {
                "GetVertexPositionInputs",
                "TransformObjectToHClip",
                "TransformWorldToHClip",
            },
            InjectIncludePath = "Assets/Omni/Runtime/Sharders/RadialVertexInject.hlsl",
            CoreIncludePath = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl",
            ExpectActiveMacro = "OMNI_RADIAL_EXPECT_ACTIVE",
            PackagePrefixes = new[]
            {
                "Packages/com.unity.render-pipelines.universal/",
                "Packages/com.unity.render-pipelines.core/",
            },
            // ShadowCaster はライト視点、Meta はライトマップベイク用で、
            // どちらも「描画カメラからの距離」という概念が成立しません。
            SkipLightModes = new[] { "ShadowCaster", "Meta" },
            FullscreenMarkerPaths = new[]
            {
                "Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/Common.hlsl",
                "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Debug/DebuggingFullscreen.hlsl",
                "Packages/com.unity.render-pipelines.core/ShaderLibrary/ScreenCoordOverride.hlsl",
            },
        };

        internal static readonly RadialPipelineProfile[] All = { Universal };
    }
}
