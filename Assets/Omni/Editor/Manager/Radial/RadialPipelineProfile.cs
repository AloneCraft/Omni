using System.Collections.Generic;
using Omni.Editor.Manager.Hlsl;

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

        /// <summary>
        /// マクロ乗っ取りでは届かない「関数本体の書き換え」が必要なパスファイルの対応表です
        /// （元ファイルの論理パス → サイドカー生成先の論理パス）。<c>OmniShaderPatcher</c> の
        /// パッチ6が、生成シェーダー中でこのキーに一致する <c>#include</c> を見つけたら
        /// 値側へ差し替えます。サイドカーの実体は
        /// <see cref="Hlsl.HlslSidecarMaterializer"/> が生成します。
        /// <para>
        /// TerminalScene 等で「歩くと地面の影が動く」不具合の根本原因（ShadowCaster パスは
        /// 実座標、受け手はワープ後座標という空間不一致）を、影座標計算だけ実座標へ
        /// 差し替えることで直すための土台として始まりました。現在の対象は下の
        /// <see cref="Universal"/> の一覧（Lit／SimpleLit／BakedLit／Unlit の Forward・DepthOnly・
        /// DepthNormals 系、Particles、SpeedTree、Terrain）で、family ごとの検証
        /// （<c>HlslRewriteRuleTests</c>、<c>HlslSidecarMaterializerTests</c>）を経て加えたものです。
        /// </para>
        /// </summary>
        internal Dictionary<string, string> PassFileForks;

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
            PassFileForks = BuildPassFileForks(
                "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/BakedLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl",
                // Depth Priming（Forced）はDepthNormals prepassの深度に色PassをZTest Equalで合わせるため、
                // 色PassがSV_Depthを書くShaderはDepthNormals系Passも同じ深度契約へ写します。
                "Packages/com.unity.render-pipelines.universal/Shaders/BakedLitDepthNormalsPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitDepthNormalsPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/UnlitDepthNormalsPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesInput.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLitInput.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesSimpleLitInput.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesUnlitInput.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesSimpleLitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesUnlitForwardPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesDepthOnlyPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesDepthNormalsPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesEditorPass.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7CommonPasses.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7BillboardPasses.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8Passes.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl",
                "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl"),
        };

        /// <summary>
        /// 購入者Shader変換専用のURPプロファイルです。変換規則は製品製造と同一ですが、
        /// HLSLの参照先は購入者領域に限定し、Assets/Omniを一切書き換えません。
        /// </summary>
        internal static readonly RadialPipelineProfile UniversalUser =
            CloneWithPassFileRoot(
                Universal,
                Omni.Converter.OmniGeneratedAssetPaths.UserHlslRoot);

        private static RadialPipelineProfile CloneWithPassFileRoot(
            RadialPipelineProfile source,
            string hlslRoot)
        {
            var forks = new Dictionary<string, string>();
            foreach (string logicalPath in source.PassFileForks.Keys)
            {
                forks[logicalPath] =
                    HlslSidecarMaterializer.DestinationPathFor(logicalPath, hlslRoot);
            }

            return new RadialPipelineProfile
            {
                Id = source.Id,
                GuardMacro = source.GuardMacro,
                HookSymbols = source.HookSymbols,
                InjectIncludePath = source.InjectIncludePath,
                CoreIncludePath = source.CoreIncludePath,
                ExpectActiveMacro = source.ExpectActiveMacro,
                PackagePrefixes = source.PackagePrefixes,
                SkipLightModes = source.SkipLightModes,
                FullscreenMarkerPaths = source.FullscreenMarkerPaths,
                PassFileForks = forks,
            };
        }

        private static Dictionary<string, string> BuildPassFileForks(params string[] logicalPaths)
        {
            var map = new Dictionary<string, string>();
            foreach (string path in logicalPaths)
                map[path] = HlslSidecarMaterializer.DestinationPathFor(path);
            return map;
        }

        internal static readonly RadialPipelineProfile[] All = { Universal };
    }
}
