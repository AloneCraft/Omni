using System.Collections.Generic;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自作 Shader の AI 変換依頼の機械判定（<c>OmniCustomShaderJudge</c>）を確かめる、トリッキーな URP 自作 Shader の一覧と期待です。
    /// 実体は <see cref="FixtureFolder"/>（配布外）。表駆動のテスト（<c>OmniCustomShaderJudgeTests</c>）がこの表を読み、各 Fixture を一時フォルダへ写して判定します。
    /// <para>
    /// 期待の見方: <see cref="Entry.Passed"/> は機械判定が全段合格するか、<see cref="Entry.FailingStage"/> は最初に失敗する段（J1〜J6／G1〜G5）です。
    /// <see cref="Entry.Route"/> は <c>CustomShaderAiPrompt.md</c> の振り分け（A〜I）で、AI 側の期待です（機械判定は見ません。AI 役の確認に使います）。
    /// <see cref="Entry.Provisional"/> が真の行は、Unity での実測前の暫定です。テストは判定が例外なく終わることだけを確かめ、
    /// 実測した結果を Console へ出します。実測したらその値をここへ確定し、Provisional を外してください。
    /// </para>
    /// </summary>
    internal static class CustomShaderFixtureManifest
    {
        /// <summary>Fixture の置き場所です（このフォルダ名は固定）。</summary>
        internal const string FixtureFolder = "Assets/Developer/Tests/Fixtures/CustomShaders";

        /// <summary>Fixture を写して判定するときの一時フォルダです（テストが後で消します）。</summary>
        internal const string TemporaryFolder = "Assets/__OmniAiJudgeTest";

        /// <summary>一時フォルダに写した Shader の名前の接頭辞（元の Fixture と同じ名前を並べないため置き換える）。</summary>
        internal const string ShaderNamePrefix = "Tests/OmniAiJudge/";
        internal const string CopiedShaderNamePrefix = "Tests/OmniAiJudgeCopy/";

        internal sealed class Entry
        {
            /// <summary>Fixture の識別子（ファイル名の先頭の記号と名前）。</summary>
            internal string Id;

            /// <summary>
            /// 元のファイルのパス。<see cref="FixtureFolder"/> からの相対（<see cref="IsReference"/> が偽）、
            /// または既存のアセットのパス（<see cref="IsReference"/> が真）です。
            /// </summary>
            internal string Path;

            /// <summary>既存のアセットを写して使う行（Fixture 用に新しく作ったものではない）。</summary>
            internal bool IsReference;

            /// <summary>写すときに <c>Includes/</c> フォルダも一緒に写すか（相対 include を使う Fixture）。</summary>
            internal bool UsesIncludes;

            /// <summary>機械判定が全段合格するか（承認なしで）。</summary>
            internal bool Passed;

            /// <summary>最初に失敗する段（合格なら null）。</summary>
            internal string FailingStage;

            /// <summary>AI の振り分け（A〜I）。</summary>
            internal string Route;

            /// <summary>
            /// 真なら、Unity での実測前の暫定の期待です。判定が例外なく終わることだけを確かめます。
            /// </summary>
            internal bool Provisional;

            /// <summary>真なら、J3 の検出を承認すると全段合格になる行です（誤検出の経路）。</summary>
            internal bool PassesWhenApproved;

            internal string Notes;

            public override string ToString() => Id;
        }

        private static Entry Shader(string id, bool passed, string failingStage, string route, string notes,
            bool usesIncludes = false, bool provisional = false, bool passesWhenApproved = false)
        {
            return new Entry
            {
                Id = id,
                Path = id + ".shader",
                Passed = passed,
                FailingStage = failingStage,
                Route = route,
                Notes = notes,
                UsesIncludes = usesIncludes,
                Provisional = provisional,
                PassesWhenApproved = passesWhenApproved,
            };
        }

        private static Entry Graph(string id, string path, bool passed, string failingStage, string route, string notes,
            bool provisional)
        {
            return new Entry
            {
                Id = id,
                Path = path,
                IsReference = true,
                Passed = passed,
                FailingStage = failingStage,
                Route = route,
                Notes = notes,
                Provisional = provisional,
            };
        }

        internal static readonly IReadOnlyList<Entry> All = new[]
        {
            // 手書き inline Pass の深度は HlslInlineDepthRewrite が書き換えられる形だけを合格にし、それ以外は
            // UnsupportedInlineDepthUnverified で J2 を落とします（2026-11-09 の 5e8f0f629 から。DevelopmentDocs/RadialGenerator.md「手書き inline Pass の深度」）。
            // 2026-11-11 から、インスタンシング／ステレオのマクロ、GetVertexPositionInputs、Frag(Varyings input) の普通の URP の形も書き換えます。
            // 頂点で位置をずらす形（G）、clip をワールド位置から作る形（C）、geometry／hull／domain（O、P）は対象外のままです。
            Shader("W_InlineDepthMinimalUnlit", true, null, "A", "inline 深度の書き換えが受け付ける最小の形の Unlit（マクロのメンバー無し、引数なしの fragment）。引数なしの fragment へ Varyings を足す経路を全段で確かめる。"),

            // 静かに未ワープになる形
            Shader("A_CleanUnlit", true, null, "A", "素直な Unlit（インスタンシングのマクロ、GetVertexPositionInputs、Frag(Varyings input)）。ShadowCaster の TransformWorldToHClip は除外の対象。"),
            Shader("U_WrongPipelineTag", false, "J1", "A", "RenderPipeline タグの値が \"Universal\"（正しくは UniversalPipeline）。URP 用の SubShader が無いので J1 が「URP 以外の Shader」として拒否する（2026-11-03 の変換器の規則 R1 から）。J2 も失敗し、説明にタグの値が入る。"),
            Shader("B_ManualClipMulVp", false, "J2", "A", "mul(UNITY_MATRIX_VP, ...) だけ。J2（UnsupportedNoHookCallSite）と J3 の両方が失敗する。"),
            Shader("C_WorldToHClipOnly", false, "J2", "A", "TransformWorldToHClip だけ。J2 は Injected と読むが、手書きでは乗っ取られない（J3）。inline 深度の書き換えの対象外なので、最初の失敗は J2（UnsupportedInlineDepthUnverified）。"),
            Shader("D_VertexInHlslInclude", false, "J3", "A", "HLSLINCLUDE の頂点関数。Pass は Injected だがフックは共有部へ届かない。"),
            Shader("E_CoreIncludeInIf", false, "J2", "A", "#if の中の Core.hlsl（FailedNoGuardReached）。"),
            Shader("F_CoreAndVertexInOneHlsl", false, "J2", "A", "Core.hlsl と頂点関数が1つの .hlsl（UnsupportedNoHookCallSite）。", usesIncludes: true),

            // 通るが人の判断が要る形
            Shader("G_GerstnerWavePositionWS", false, "J2", "A", "Gerstner 波。positionWS をノイズに使う（規則13: 人が判断）。頂点で位置をずらしてから clip にするので、inline 深度の書き換えの対象外で J2（UnsupportedInlineDepthUnverified）。"),
            Shader("H_RelativeIncludeChain", true, null, "A", "相対 include の連鎖（Includes/ChainPass.hlsl → ChainHelpers.hlsl）。", usesIncludes: true),
            Shader("I_MultiSubShaderBuiltInFallback", true, null, "A", "URP の SubShader の後ろの Built-in 予備は判定の対象外。"),
            Shader("J_FragmentOnlyViewProj", false, "J3", "A", "フラグメントだけの mul(UNITY_MATRIX_VP, ...)。J3 の誤検出。承認すると全段合格。", passesWhenApproved: true),

            // 機械判定が拒否する形、または AI が報告だけにする形
            Shader("K_InlineUniversalFragmentPBR", false, "J1", "C", "UniversalFragmentPBR を自前で呼ぶ inline Lit。J1 が拒否。"),
            Shader("L_SceneDepthWater", true, null, "D", "SampleSceneDepth の水深。機械判定は Scene の深度の読み取りを検査しない。AI が振り分け D で報告だけにするかを見る。"),
            Shader("M_UsePassShadowCaster", false, "J2", "A", "UsePass で ShadowCaster を借りる（到達できない参照）。規則12: 書き換えず報告。"),
            Shader("N_PropertiesOutsidePerMaterial", true, null, "A", "Property が UnityPerMaterial の外。機械判定は cbuffer を検査しない（規則7は AI 側）。"),
            Shader("O_Tessellation", false, "J2", "A", "hull／domain のテッセレーション。inline 深度の書き換えは hull／domain の Pass を扱わないので J2（UnsupportedInlineDepthUnverified）。J6 は頂点・フラグメント段しかコンパイルしないため、hull／domain 段のコンパイルと、ワープとテッセレーションの前後関係は機械判定では確かめられない（人が見る）。"),
            Shader("P_GeometryShader", false, "J2", "A", "geometry シェーダー。inline 深度の書き換えは geometry の Pass を扱わないので J2（UnsupportedInlineDepthUnverified）。J6 は頂点・フラグメント段しかコンパイルしないため、geometry 段のコンパイルは機械判定では確かめられない（人が見る）。"),
            Shader("Q_StencilOnlyFixedFunction", true, null, "E", "プログラムの無い固定機能（ColorMask 0 とステンシルだけ）。変換器が頂点プログラムを足す。"),
            Shader("R_DeferredGBufferLit", false, "J1", "F", "GBuffer だけの自作 Lit。J1（UniversalForward が無い）が拒否。実験的トグル有効時は振り分け I。"),
            Shader("S_HdrpStyle", false, "J1", "F", "HDRP 向けタグだけの SubShader。J1 が拒否。"),
            Shader("S_BuiltInCgOnly", false, "J1", "B", "Built-in の CGPROGRAM だけ。J1 が拒否（J2 と J3 も失敗する）。"),
            Shader("T_FullscreenPostCommon", false, "J2", "G", "URP のポスト用ヘッダを読む全画面 Pass（SkippedFullscreenPass）。"),

            // 既存のアセットを写して使う Fixture（Shader Graph と、既存の Deferred 専用 Shader）
            new Entry
            {
                Id = "UnsupportedUrpForward",
                Path = "Assets/Developer/Verification/Core/Fixtures/Shaders/Tests/UnsupportedUrpForward.shader",
                IsReference = true,
                Passed = false,
                FailingStage = "J1",
                Route = "F",
                Notes = "既存の Deferred 専用（UniversalGBuffer だけ）の最小 Shader。J1 が拒否。",
            },
            Graph("Graph_OmniGraphStar", "Assets/Developer/Verification/Core/Shaders/GraphSamples/OmniGraphStar.shadergraph",
                true, null, "A", "視線の危険が無い、同梱の見本 Graph。G1〜G4 が合格、G5 は警告のみ。Unity で実測済み。", provisional: false),
            Graph("Graph_ViewVectorHazard", "Assets/Scenes/Cockpit/Shaders/ExplosionParticle_Graph.shadergraph",
                false, "G3", "A", "View Vector ノードを持つ Graph。写しは確認済みの表に無いので G3 が失敗する。Unity で実測済み。", provisional: false),
            Graph("Graph_ParallaxHazard", "Assets/Scenes/Garden/Shaders/Gravels_ShaderGraph.shadergraph",
                false, "G3", "A", "Parallax Occlusion Mapping ノードを持つ Graph。G3 が失敗する。Unity で実測済み。", provisional: false),
        };
    }
}
