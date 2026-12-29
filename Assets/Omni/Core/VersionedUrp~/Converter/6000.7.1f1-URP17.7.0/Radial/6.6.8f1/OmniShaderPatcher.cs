using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;
using Omni.Localization;

namespace Omni.Editor.Manager.Radial
{
    /// <summary>
    /// 元シェーダーのテキストへ Radial 対応の最小限のパッチを当てます。
    ///
    /// <para>── なぜ HLSL パーサーを使わないのか（設計前提。前提が崩れる条件も併記）──</para>
    /// <para>
    /// これは「HLSL の構文解析が原理的に不要」という一般論では<b>ありません</b>。
    /// <b>今回のマクロ乗っ取り方式と、URP に限定した対応範囲においては不要</b>、という
    /// 限定つきの設計判断です。
    /// </para>
    /// <para>
    /// 根拠: <c>RadialVertexInject.hlsl</c> は頂点関数の本体を書き換えず、
    /// <c>#define GetVertexPositionInputs(x) OmniGetVertexPositionInputs(x)</c> のように
    /// プリプロセッサで関数名ごと差し替えます。したがってこの変換が答えるべき問いは
    /// 次の 6 つだけで、そのうち HLSL の文法を要するものは 1 つもありません。
    /// </para>
    /// <list type="number">
    /// <item>Shader 名トークンはどこか ……… ShaderLab トークン</item>
    /// <item>Properties の閉じ括弧はどこか … ShaderLab トークン（コメント／文字列認識）</item>
    /// <item>各 SubShader の Tags はどこか … ShaderLab CST</item>
    /// <item>各プログラムの所属 Pass と LightMode … ShaderLab CST</item>
    /// <item>include をどこへ挿すか ………… <b>include グラフの到達可能性</b>（HLSL 構文ではない）</item>
    /// <item>どの include が相対パスか ……… プリプロセッサ行トークン</item>
    /// </list>
    /// <para>
    /// 問い 5 は「HLSL をどう書き換えるか」ではなく「どの include がガードを確定させ、
    /// どの include が乗っ取り対象を呼ぶか」という 2 つの真偽値の問題です。
    /// HLSL の式・型・関数本体を解釈する必要は一度も生じません。
    /// </para>
    ///
    /// <para>── この前提が崩れる条件（そのときは HLSL AST / DXC を再評価すること）──</para>
    /// <list type="number">
    /// <item>
    /// <b>頂点関数の本体を書き換える要件が出たとき。</b>マクロ置換は「名前の差し替え」しか
    /// できないため、式の並べ替えや変数の挿入には届きません。
    /// <para>
    /// <b>2026-08、対数レンダリングの「歩くと地面の影が動く」不具合の修正で実際に現実になった。</b>
    /// ShadowCaster パスは実座標、受け手（<c>InitializeInputData</c> のフラグメント側 shadowCoord
    /// 再計算）はワープ後座標という空間不一致が原因で、<c>GetShadowCoord</c>/
    /// <c>TransformWorldToShadowCoord</c> をマクロで乗っ取ろうとすると、これらが定義されている
    /// <c>Shadows.hlsl</c> 自身の関数定義を（注入位置より後に読み込まれるため）壊してしまい
    /// コンパイルエラーになる。ここで書いた通り HLSL AST を導入したが、フルの Clang/DXC ではなく
    /// 「struct 宣言・関数境界・代入文・メンバアクセス連鎖・呼び出し式の5種類だけを構造として
    /// 解析し、他は不透明スパンとして保持する」島パーサーを自前で書いた
    /// （<see cref="Hlsl.HlslIslandParser"/>）。書き換え本体は
    /// <see cref="Hlsl.HlslRewriteRules"/>、対象は読み取り専用パッケージファイルなので
    /// <see cref="Hlsl.HlslSidecarMaterializer"/> がプロジェクトへ複製してから書き換え、
    /// その複製への <c>#include</c> 差し替えが <see cref="RadialPipelineProfile.PassFileForks"/>
    /// とパッチ6（<see cref="AddPassFileForkEdits"/>）です。対象のファイルは
    /// <see cref="RadialPipelineProfile.PassFileForks"/> の一覧です。
    /// </para>
    /// </item>
    /// <item>
    /// <b>乗っ取り対象が既定引数またはオーバーロードを持つ関数へ変わったとき。</b>
    /// 関数形式マクロは呼び出し側の引数個数と一致しないと展開されず、静かに失敗します
    /// （<c>SpaceTransforms.hlsl</c> には <c>TransformObjectToWorldDir(float3, bool doNormalize = true)</c>
    /// という既定引数つき関数が実在します）。上流契約テストが arity を主張しているのは
    /// このためです。
    /// </item>
    /// <item>
    /// <b><c>#if</c> の評価結果に依存して注入可否を決めたくなったとき。</b>現在は
    /// 「無条件辺のみ／全分岐の和」という非対称な保守ポリシーで安全側へ倒しており、
    /// 条件付きでしかガードが立たない経路は注入を見送ります。
    /// </item>
    /// </list>
    ///
    /// <para>── 開発中に対応できないシェーダーが出たときの手順 ──</para>
    /// <list type="number">
    /// <item>
    /// まず <see cref="InjectionOutcome"/> のどれになったかを確認します。ShadersTab の
    /// シェーダー行、またはコンソールに Pass 単位で出ます。<b>結果コードごとに原因が違うので、
    /// 正規表現を足す前に必ずここを見ること。</b>
    /// </item>
    /// <item>
    /// <see cref="InjectionOutcome.NotUrpPass"/> …… 対応範囲外です。直す対象ではありません
    /// （ビルトインパイプライン、ポストプロセス等）。放置が正解です。
    /// </item>
    /// <item>
    /// <see cref="InjectionOutcome.FailedIncompleteIncludeGraph"/> …… include が解決できて
    /// いません。メッセージに未解決パスが出ます。<see cref="IShaderFileSystem"/> の解決規則
    /// （<see cref="HlslIncludeResolver"/>）に足りない経路を追加します。
    /// </item>
    /// <item>
    /// <see cref="InjectionOutcome.FailedNoGuardReached"/> …… ガードを確定させる include が
    /// 呼び出しより前に見つかりません。条件付き include の先でしかガードが立たない構造が
    /// 典型です。<b>そのシェーダーだけ手書きフォークを作る</b>のが安全な逃げ道で、
    /// 保守ポリシーを緩めるのは最後の手段です（緩めると全 variant での安全性が壊れます）。
    /// </item>
    /// <item>
    /// <see cref="InjectionOutcome.UnsupportedNoHookCallSite"/> …… そのシェーダーが
    /// クリップ変換を自前で書いており（<c>mul(UNITY_MATRIX_VP, …)</c> 等）、乗っ取る先が
    /// ありません。マクロ方式では原理的に届かないので、シェーダー側を
    /// <c>TransformObjectToHClip</c> 経由に書き換えてもらうか、手書きフォークにします。
    /// </item>
    /// <item>
    /// <see cref="InjectionOutcome.ConflictingHookRedefinition"/> …… 誰かが既に同じ
    /// シンボルを乗っ取っています（<c>RadialInject.hlsl</c> の
    /// <c>OMNI_RADIAL_REDIRECT_CLIP</c> が代表例）。二重ワープになるため、
    /// どちらの経路を使うか決めて片方を外します。
    /// </item>
    /// <item>
    /// <see cref="InjectionOutcome.FailedParse"/> …… ShaderLab として読めません。
    /// このときは<b>シェーダー名だけ差し替えた複製</b>を出します（マゼンタにはなりません）。
    /// 構文が本当に正しいなら <see cref="ShaderLabParser"/> の不足なので、
    /// 最小の再現ケースを <c>Tests/Fixtures</c> へ足してから直します。
    /// </item>
    /// <item>
    /// いずれの場合も<b>新しい正規表現を足して個別対応してはいけません</b>。それが
    /// 元の設計を壊した経路です。フィクスチャを 1 つ足し、規則
    /// （<c>DecidePass</c> の R1〜R9）を 1 つ直す、という形に落としてください。
    /// </item>
    /// </list>
    /// </summary>
    internal static class OmniShaderPatcher
    {
        private const string RadialProperties = @"
        [HideInInspector] _RadialGlobal_EyeRelative(""_RadialGlobal_EyeRelative"", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent(""_RadialGlobal_EyeRelativeExponent"", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0(""_RadialGlobal_ViewRow0"", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow1(""_RadialGlobal_ViewRow1"", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow2(""_RadialGlobal_ViewRow2"", Vector) = (0, 0, -1, 0)
        [HideInInspector] _RadialGlobal_Mode(""_RadialGlobal_Mode"", Float) = 0
        [HideInInspector] _RadialGlobal_Log2ViewScale(""_RadialGlobal_Log2ViewScale"", Float) = 0";

        private const string RadialTransformProperties = @"
        [HideInInspector] _RadialGlobal_UseRadialTransform(""_RadialGlobal_UseRadialTransform"", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative(""_RadialGlobal_RadialTransformRelative"", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents(""_RadialGlobal_RadialTransformExponents"", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0(""_RadialGlobal_RadialTransformBasisRow0"", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1(""_RadialGlobal_RadialTransformBasisRow1"", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2(""_RadialGlobal_RadialTransformBasisRow2"", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0(""_RadialGlobal_RadialTransformNormalRow0"", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1(""_RadialGlobal_RadialTransformNormalRow1"", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2(""_RadialGlobal_RadialTransformNormalRow2"", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor(""_RadialGlobal_UseRigidAnchor"", Float) = 0
        [HideInInspector] _RadialGlobal_LabelVisible(""_RadialGlobal_LabelVisible"", Float) = 1";

        internal const string RadialTagName = "OmniRadial";
        private const string RadialTag = "\"" + RadialTagName + "\" = \"True\"";
        private static readonly string RadialPickingPassInclude =
            OmniProductPaths.Combine("Runtime/Sharders/RadialPickingPass.hlsl");
        private static readonly string FullRadialRuntimeInclude =
            OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl");
        private const string RadialTransformContractProperty =
            "_RadialGlobal_UseRadialTransform";
        private const string UrpPackageRoot = "Packages/com.unity.render-pipelines.universal/";
        private const string ObjectMotionVectorsFileName = "/ObjectMotionVectors.hlsl";
        /// <summary>URP の物体の動きの本体の置き場所です。URP 17.7 で移り、古い場所は中継ぎとして残っています。</summary>
        private static readonly string[] UrpObjectMotionVectorsIncludes =
        {
            UrpPackageRoot + "Shaders/Utils/ObjectMotionVectors.hlsl",
            UrpPackageRoot + "ShaderLibrary/ObjectMotionVectors.hlsl"
        };
        private static readonly string RadialObjectMotionVectorsInclude =
            OmniProductPaths.Combine("Runtime/Sharders/RadialObjectMotionVectors.hlsl");
        private const string UrpShadowCasterPassInclude =
            "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl";
        private static readonly string RadialShadowCasterPassInclude =
            OmniProductPaths.Combine("Runtime/Sharders/RadialShadowCasterPass.hlsl");
        private static readonly string RadialShadowCasterHooksInclude =
            OmniProductPaths.Combine("Runtime/Sharders/RadialShadowCasterHooks.hlsl");
        private const string UrpCoreInclude =
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl";

        // ── 結果 ────────────────────────────────────────────────────

        internal enum InjectionOutcome
        {
            Injected,
            SkippedByLightMode,
            SkippedAlreadyInjected,
            SkippedNoProgram,
            /// <summary>URP のパスではありません。対応範囲外なので無言で通します。</summary>
            NotUrpPass,
            /// <summary>フルスクリーン描画（ポストプロセス・Blit）。ワープ対象ではありません。</summary>
            SkippedFullscreenPass,
            FailedNoGuardReached,
            FailedIncompleteIncludeGraph,
            UnsupportedNoHookCallSite,
            ConflictingHookRedefinition,
            FailedParse,
            UnsupportedInlineDepthUnverified,
        }

        internal sealed class PassDiagnostic
        {
            internal int SubShaderIndex;
            internal int PassIndex;
            internal string PassLabel;
            internal string LightMode;
            internal InjectionOutcome Outcome;
            internal string Detail;

            /// <summary>利用者へ知らせるべき（＝黙って劣化している）結果かどうか。</summary>
            internal bool IsNoteworthy =>
                Outcome == InjectionOutcome.FailedNoGuardReached ||
                Outcome == InjectionOutcome.FailedIncompleteIncludeGraph ||
                Outcome == InjectionOutcome.UnsupportedNoHookCallSite ||
                Outcome == InjectionOutcome.UnsupportedInlineDepthUnverified ||
                Outcome == InjectionOutcome.ConflictingHookRedefinition ||
                Outcome == InjectionOutcome.FailedParse;

            internal bool IsError =>
                Outcome == InjectionOutcome.FailedIncompleteIncludeGraph ||
                Outcome == InjectionOutcome.ConflictingHookRedefinition ||
                Outcome == InjectionOutcome.FailedParse;

            public override string ToString() =>
                $"SubShader#{SubShaderIndex} {PassLabel}: {Outcome}" +
                (string.IsNullOrEmpty(Detail) ? "" : " — " + Detail);
        }

        internal sealed class PatchResult
        {
            internal string Text;
            internal ShaderConversionAnnotations Annotations;
            /// <summary>ShaderLab として解釈できたか。false でも <see cref="Text"/> は安全な複製です。</summary>
            internal bool Parsed;
            internal int InjectedCount;
            internal bool LightingContractFailed;
            internal string LightingContractFailureReason;
            /// <summary>固定機能だけの Shader かどうかと、変換できるかの判定（<see cref="OmniFixedFunctionShaderConversion"/>）。</summary>
            internal OmniFixedFunctionShaderConversion.Classification FixedFunction =
                OmniFixedFunctionShaderConversion.Classification.NotFixedFunction;
            /// <summary>Radial のプログラムを足した、固定機能の Pass の数です。</summary>
            internal int FixedFunctionConvertedPasses;
            internal readonly List<PassDiagnostic> Diagnostics = new List<PassDiagnostic>();
            /// <summary>別シェーダーを名前で参照していて、変換が届かない箇所。</summary>
            internal readonly List<string> UnreachableReferences = new List<string>();
            /// <summary>
            /// 元シェーダー基準でしか解決できない入れ子includeを論理パスへ直した複製（生成先の論理パスと内容）。
            /// <see cref="OmniShaderGenerator"/> が生成物と一緒に書き出します。
            /// </summary>
            internal readonly List<KeyValuePair<string, string>> NestedIncludeSidecars = new List<KeyValuePair<string, string>>();
        }

        // ── 入口 ────────────────────────────────────────────────────

        /// <summary>
        /// 1 本ぶんのテキスト変換を行います。副作用はありません（ファイル入出力もログ出力もしません）。
        /// </summary>
        /// <param name="source">元シェーダーの全文。</param>
        /// <param name="sourcePath">元シェーダーの論理パス。相対 include の基準になります。</param>
        /// <param name="uniqueShaderName"><c>Omni/Radial/</c> に続く一意名。</param>
        internal static PatchResult Patch(string source, string sourcePath,
                                          string uniqueShaderName, IShaderFileSystem fs,
                                          RadialPipelineProfile profile, ShaderConversionAnnotations annotations = null)
        {
            var result = new PatchResult { Annotations = annotations };

            ShaderLabDocument doc;
            string error;
            int errorOffset;
            if (!ShaderLabParser.TryParse(source, out doc, out error, out errorOffset))
            {
                // fail-closed。名前だけ差し替えた複製を返します。壊れはしませんが
                // ワープもかかりません。黙って劣化しないよう診断を必ず残します。
                result.Text = PatchNameOnlyFallback(source, uniqueShaderName);
                annotations?.Track(result.Text, "0.1.0", "Give the converted copy a shader name distinct from the original.");
                result.Parsed = false;
                result.Diagnostics.Add(new PassDiagnostic
                {
                    SubShaderIndex = -1,
                    PassLabel = "(shader)",
                    Outcome = InjectionOutcome.FailedParse,
                    Detail = OmniL10n.Tr(
                        "{0} position {1}: {2}", error, errorOffset, Excerpt(source, errorOffset)),
                });
                return result;
            }

            var graph = new HlslIncludeGraph(fs, profile.GuardMacro, profile.HookSymbols,
                                             profile.PackagePrefixes, profile.FullscreenMarkerPaths);
            var edits = new List<Edit>();
            string sourceDir = HlslIncludeResolver.DirectoryOf(sourcePath);
            result.FixedFunction = OmniFixedFunctionShaderConversion.Classify(doc);

            int annotated = 0;
            void DescribeEdits(string version, string reason)
            {
                if (annotations == null) return;
                for (; annotated < edits.Count; annotated++)
                    edits[annotated] = edits[annotated].WithReason(version, reason);
            }

            AddShaderNameEdit(doc, uniqueShaderName, edits);
            DescribeEdits("0.1.0", "Give the converted copy a shader name distinct from the original.");
            AddSubShaderTagEdits(source, doc, edits);
            DescribeEdits("0.1.0", "Select the render pipeline and tags of the converted SubShader.");
            if (!AddForwardRenderingPathEdits(
                source, doc, edits, out string lightingContractError))
            {
                result.LightingContractFailed = true;
                result.LightingContractFailureReason = lightingContractError;
            }
            DescribeEdits("0.1.0", "Route the converted passes through the supported forward lighting path.");
            AddRelativeIncludeEdits(source, doc, sourceDir, fs, profile, edits);
            DescribeEdits("0.1.0", ShaderConversionAnnotations.RelativeIncludes);
            AddPassFileForkEdits(source, doc, sourceDir, fs, profile, edits);
            DescribeEdits("0.1.0", "Use the converted pass include for radial raster and physical lighting.");
            AddVertexHookEdits(source, doc, sourceDir, graph, profile, edits, result);
            DescribeEdits("0.1.0", "Apply radial projection at the vertex transform boundary.");
            AddInjectedMotionVectorIncludeEdits(source, doc, sourceDir, fs, edits, result);
            DescribeEdits("0.1.0", "Generate motion vectors in the same projected space as the color pass.");
            AddInjectedShadowCasterIncludeEdits(source, doc, edits, result);
            DescribeEdits("0.1.0", "Keep shadow-caster coordinates consistent with radial rendering.");
            AddPropertiesEdit(source, doc, edits, result.InjectedCount > 0);
            DescribeEdits("0.1.0", "Expose the converted shader's radial material properties.");
            AddScenePickingPassEdits(sourcePath, doc, profile, edits, result);
            DescribeEdits("0.1.0", "Pick the geometry at its rendered position in the Scene View.");

            CollectUnreachableReferences(doc, result);

            result.Text = ApplyEdits(source, edits, annotations);
            // This indirect draw builds world positions from GPU buffers. It has no renderer transform packet.
            if (result.InjectedCount > 0 && source.Contains("StructuredBuffer<float4> culledPositionsBuffer;") &&
                // The 17.7 source also includes Core.hlsl explicitly. Keep both full-source guards.
                (MatchesShaderSource(source, "3E69EDAB6A4D04768DC9E7698B1C956148F189FBEBA3BF42C88B4903483A82B9") ||
                 MatchesShaderSource(source, "D72F78F60386690F5D5627C6339B03429D43678C2F9D0A486BBF3D3BA1B60C96")))
            {
                result.Text = ProjectIndirectGrass(result.Text);
                annotations?.Track(result.Text, "0.1.0",
                    "Use physical interpolation and per-fragment radial depth for indirect grass.");
            }
            HlslRewriteRules.RuleResult spatialMapping =
                HlslSpatialMappingFamilyRewrite.Apply(sourcePath, result.Text);
            if (spatialMapping.Failed)
            {
                result.LightingContractFailed = true;
                result.LightingContractFailureReason = spatialMapping.FailureReason;
            }
            else
            {
                result.Text = spatialMapping.Text;
                annotations?.Track(result.Text, "0.1.0", "Keep spatial mapping operations in physical coordinates.");
            }
            // 交点方式(面と視線の交点)の SubShader を、奥行き対数補間の SubShader の前に足す(読めない環境は奥行き対数補間に戻る)。
            result.Text = HlslRadialFacePlaneRewrite.AddFacePlaneSubShaders(result.Text);
            annotations?.Track(result.Text, "0.1.0", "Supply the Face Plane depth path before the interpolation fallback.");
            string beforeInlineDepth = result.Text;
            result.Text = HlslInlineDepthRewrite.Apply(beforeInlineDepth, out string withInlineFacePlane);
            foreach (HlslInlineDepthRewrite.DepthDiagnostic d in
                     HlslInlineDepthRewrite.FindUnverified(beforeInlineDepth, result.Text))
            {
                result.Diagnostics.Add(new PassDiagnostic {
                    SubShaderIndex = d.SubShaderIndex, PassIndex = d.PassIndex,
                    PassLabel = d.PassLabel, LightMode = d.LightMode,
                    Outcome = InjectionOutcome.UnsupportedInlineDepthUnverified,
                    Detail = "Inline Radial depth consistency is not verified for this pass."
                });
            }
            result.Text = withInlineFacePlane;
            annotations?.Track(result.Text, "0.1.0", "Keep fragment depth consistent with the pass's radial projection.");
            result.Parsed = true;
            return result;
        }

        // ── パッチ 1: シェーダー名 ──────────────────────────────────

        private static void AddShaderNameEdit(ShaderLabDocument doc, string uniqueShaderName,
                                              List<Edit> edits)
        {
            TextSpan name = doc.Shader.NameToken;
            if (name.IsEmpty) return;
            edits.Add(Edit.Replace(name.Start, name.End, "\"Omni/Radial/" + uniqueShaderName + "\""));
        }

        /// <summary>
        /// 構文解析に失敗したときの最終手段です。先頭の <c>Shader "…"</c> だけを差し替えます。
        /// 名前を変えないと元シェーダーと衝突して、どちらが使われるか不定になります。
        /// </summary>
        private static string PatchNameOnlyFallback(string source, string uniqueShaderName)
        {
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(source);
            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                if (tokens[i].IsWord(source, "Shader") &&
                    tokens[i + 1].Kind == ShaderLabTokenKind.String)
                {
                    TextSpan s = tokens[i + 1].Span;
                    return source.Substring(0, s.Start) +
                           "\"Omni/Radial/" + uniqueShaderName + "\"" +
                           source.Substring(s.End);
                }
            }
            return source;
        }

        // ── パッチ 2: Properties ────────────────────────────────────

        private static void AddPropertiesEdit(
            string source,
            ShaderLabDocument doc,
            List<Edit> edits,
            bool supportsRadialTransform)
        {
            PropertiesNode props = doc.Shader.Properties;

            // MaterialPropertyBlock / Material.SetXxx が GPU の uniform へ届くには
            // Properties 宣言が要ります（未宣言だと HasProperty=false で書き込みが
            // 黙って無視される）。
            string properties = Lf(RadialProperties);
            if (supportsRadialTransform)
            {
                properties += Lf(RadialTransformProperties);
            }

            // Properties ブロックを持たない Shader（URP の SpatialMappingOcclusion 等）は、ブロックごと
            // 最初の SubShader の前へ足す。足さないと Radial の契約（_RadialGlobal_UseRadialTransform）を
            // 宣言しない生成物になり、Radial 版として扱われない。
            if (props == null)
            {
                if (doc.Shader.SubShaders.Count == 0) return;
                int brace = doc.Shader.SubShaders[0].OpenBrace;
                int keyword = source.LastIndexOf("SubShader", brace, StringComparison.Ordinal);
                if (keyword < 0) return;
                int lineStart = source.LastIndexOf('\n', keyword) + 1;
                string indent = source.Substring(lineStart, keyword - lineStart);
                if (indent.Trim().Length != 0)
                {
                    lineStart = keyword;
                    indent = string.Empty;
                }
                edits.Add(Edit.Insert(
                    lineStart,
                    indent + "Properties\n" + indent + "{" + properties.TrimEnd() + "\n" +
                    indent + "}\n\n"));
                return;
            }

            string existing = source.Substring(
                props.OpenBrace + 1,
                props.CloseBrace - props.OpenBrace - 1);

            // Radial property をまだ一つも持たない通常 shader は、従来と同じ文字列を
            // そのまま挿入する。ここで改行やインデントまで変えると全 Golden と生成物が
            // 無関係に変化するため、部分的な手書き契約だけを下の不足分補完へ通す。
            if (existing.IndexOf("_RadialGlobal_", StringComparison.Ordinal) < 0)
            {
                edits.Add(Edit.Insert(props.CloseBrace, properties.TrimEnd() + "\n    "));
                return;
            }

            var missing = new StringBuilder();
            string[] lines = properties.Replace("\r\n", "\n").Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                int propertyStart = line.IndexOf("_RadialGlobal_", StringComparison.Ordinal);
                int propertyEnd = propertyStart >= 0 ? line.IndexOf('(', propertyStart) : -1;
                if (propertyStart < 0 || propertyEnd <= propertyStart)
                {
                    continue;
                }

                string propertyName = line.Substring(propertyStart, propertyEnd - propertyStart);
                if (existing.IndexOf(propertyName, StringComparison.Ordinal) < 0)
                {
                    missing.AppendLine(line);
                }
            }

            if (missing.Length > 0)
            {
                edits.Add(Edit.Insert(
                    props.CloseBrace,
                    missing.ToString().TrimEnd() + "\n    "));
            }
        }

        /// <summary>
        /// Radial の頂点のプログラムを持つ Shader に足す Material property（<see cref="RadialProperties"/> と
        /// <see cref="RadialTransformProperties"/>）の名前と HLSL の型を、足す順に返します。固定機能の Pass に足すプログラムが
        /// UnityPerMaterial へ同じ property を宣言するのに使います（Properties と cbuffer の食い違いを作らないため、宣言は1か所から作ります）。
        /// </summary>
        internal static List<KeyValuePair<string, string>> RadialMaterialPropertyDeclarations()
        {
            var declarations = new List<KeyValuePair<string, string>>();
            string[] lines = Lf(RadialProperties + RadialTransformProperties).Split('\n');
            foreach (string line in lines)
            {
                int nameStart = line.IndexOf("_RadialGlobal_", StringComparison.Ordinal);
                if (nameStart < 0) continue;
                int nameEnd = line.IndexOf('(', nameStart);
                int typeStart = line.IndexOf(", ", nameEnd, StringComparison.Ordinal) + 2;
                int typeEnd = line.IndexOf(')', typeStart);
                string type = line.Substring(typeStart, typeEnd - typeStart);
                string hlslType = type == "Vector" ? "float4" : type == "Float" ? "float" : null;
                if (hlslType == null)
                    throw new InvalidOperationException("Unsupported Radial property type: " + line.Trim());
                declarations.Add(new KeyValuePair<string, string>(
                    line.Substring(nameStart, nameEnd - nameStart), hlslType));
            }

            return declarations;
        }

        // ── パッチ 3: SubShader タグ ────────────────────────────────

        /// <summary>
        /// <b>すべての</b> SubShader へ <c>"OmniRadial" = "True"</c> を足します。
        /// <para>
        /// RadialGlobalRenderSystem はこのタグでワープ対象の Renderer を集めます。
        /// 旧実装は最初の SubShader だけを見ていたため、LOD フォールバックの SubShader が
        /// 選ばれた環境では収集対象から外れていました。
        /// </para>
        /// <para>
        /// 原文の他のタグには一切触れません。特に <c>"RenderPipeline" = "UniversalPipeline"</c>
        /// を落とすと URP が SubShader を非互換と判定し FallbackError（マゼンタ）になります。
        /// </para>
        /// </summary>
        private static void AddSubShaderTagEdits(string source, ShaderLabDocument doc, List<Edit> edits)
        {
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                if (sub.Tags != null)
                {
                    if (sub.Tags.Find(RadialTagName) != null) continue; // 冪等
                    edits.Add(Edit.Insert(sub.Tags.CloseBrace, " " + RadialTag + " "));
                }
                else
                {
                    edits.Add(Edit.Insert(sub.OpenBrace + 1,
                        "\n        Tags { " + RadialTag + " }\n"));
                }
            }
        }

        // ── 描画経路契約: Forward / Forward+ のみを許可する ────────

        private static bool AddForwardRenderingPathEdits(
            string source, ShaderLabDocument doc, List<Edit> edits,
            out string failureReason)
        {
            failureReason = null;
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(source);
            int forwardPassCount = 0;
            int gBufferPassCount = 0;
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                foreach (PassNode pass in sub.Passes)
                {
                    string lightMode = pass.LightMode?.Trim();
                    if (string.IsNullOrEmpty(lightMode)) continue;

                    string replacement = null;
                    if (string.Equals(
                            lightMode, "UniversalForwardOnly", StringComparison.OrdinalIgnoreCase))
                    {
                        forwardPassCount++;
                        continue;
                    }
                    if (string.Equals(
                            lightMode, "UniversalForward", StringComparison.OrdinalIgnoreCase))
                    {
                        forwardPassCount++;
                        // Forward+ も UniversalForward を選択して _FORWARD_PLUS variant を
                        // 有効にする。ここを UniversalForwardOnly へ変えると Forward+ の
                        // 標準選択規則を壊すため、LightMode は元のまま保持する。
                        continue;
                    }
                    else if (string.Equals(
                                 lightMode, "UniversalGBuffer",
                                 StringComparison.OrdinalIgnoreCase))
                    {
                        // Deferred / Deferred+ は Omni の対応範囲外。Material 側の
                        // GBuffer pass が標準 Deferred に選ばれて「表示できた」ように
                        // 見える fail-open を防ぎ、Forward / Forward+ だけへ閉じる。
                        gBufferPassCount++;
                        replacement = "OmniRadialUnsupportedGBuffer";
                    }

                    if (replacement == null) continue;
                    if (!TryFindTagValueSpan(
                            source, tokens, pass.Tags, "LightMode", out TextSpan valueSpan))
                    {
                        failureReason = OmniL10n.Tr(
                            "Lit.shader LightMode tag could not be located for pass {0}.",
                            pass.Label);
                        return false;
                    }

                    string current = valueSpan.Of(source).Trim();
                    if (string.Equals(current, "\"" + replacement + "\"",
                                      StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    edits.Add(Edit.Replace(
                        valueSpan.Start, valueSpan.End, "\"" + replacement + "\""));
                }
            }

            // ShaderLab では LightMode 省略 pass は SRPDefaultUnlit として描画される。
            // URP 17.5 の標準 Unlit.shader はこの形式なので、専用 Forward include への
            // 到達を根拠に Forward pass として数える。
            if (forwardPassCount == 0 &&
                source.IndexOf("UnlitForwardPass.hlsl", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                forwardPassCount = 1;
            }

            if (gBufferPassCount > 0 && forwardPassCount == 0)
            {
                failureReason = OmniL10n.Tr(
                    "Shader contains UniversalGBuffer but no UniversalForward/UniversalForwardOnly pass. " +
                    "Omni supports only URP Forward and Forward+.");
                return false;
            }

            return true;
        }

        private static bool TryFindTagValueSpan(
            string source, List<ShaderLabToken> tokens, TagsNode tags, string key,
            out TextSpan valueSpan)
        {
            valueSpan = TextSpan.Empty;
            if (tags == null) return false;

            for (int i = 0; i + 3 < tokens.Count; i++)
            {
                ShaderLabToken keyToken = tokens[i];
                if (keyToken.Kind != ShaderLabTokenKind.String ||
                    keyToken.StringValue.Of(source).Trim() != key ||
                    keyToken.Span.Start <= tags.OpenBrace ||
                    keyToken.Span.End >= tags.CloseBrace)
                {
                    continue;
                }

                if (tokens[i + 1].Kind != ShaderLabTokenKind.Equals ||
                    tokens[i + 2].Kind != ShaderLabTokenKind.String)
                {
                    continue;
                }

                valueSpan = tokens[i + 2].Span;
                return true;
            }

            return false;
        }
        // ── パッチ 4: 相対 include ──────────────────────────────────

        /// <summary>
        /// シェーダー自身のフォルダを基準にした相対 include を絶対パスへ書き換えます。
        /// 生成物は別フォルダに置かれるため、<c>#include "SpeedTree8Passes.hlsl"</c> のような
        /// 指定はそのままでは解決できません。
        /// <para>
        /// 元シェーダーの隣に実体がある場合<b>だけ</b>書き換えます。Unity 組み込みの
        /// <c>UnityCG.cginc</c> などはエンジンの include パスで解決されるため、
        /// 書き換えると逆に壊れます。
        /// </para>
        /// </summary>
        private static void AddRelativeIncludeEdits(string source, ShaderLabDocument doc,
                                                    string sourceDir, IShaderFileSystem fs,
                                                    RadialPipelineProfile profile,
                                                    List<Edit> edits)
        {
            foreach (ProgramNode program in EnumerateAllPrograms(doc))
            {
                HlslScanResult scan = HlslDirectiveScanner.Scan(
                    source, program.Body.Start, program.Body.End, null, EmptySymbols);

                foreach (HlslInclude inc in scan.Includes)
                {
                    string raw = inc.RawPath;
                    if (raw.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                        raw.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string combined = HlslIncludeResolver.Normalize(sourceDir + "/" + raw);
                    if (!fs.Exists(combined)) continue;

                    // 引用符の中身だけを置き換えます（オフセットは行内で再探索）。
                    int q = source.IndexOf('"', inc.LineStart);
                    if (q < 0 || q >= inc.LineEnd) continue;
                    int q2 = source.IndexOf('"', q + 1);
                    if (q2 < 0 || q2 >= inc.LineEnd) continue;

                    string replacement = profile.PassFileForks != null &&
                        profile.PassFileForks.TryGetValue(combined, out string sidecar)
                            ? sidecar
                            : combined;
                    edits.Add(Edit.Replace(q + 1, q2, replacement));
                }
            }
        }

        private static readonly string[] EmptySymbols = new string[0];

        // ── パッチ 6: パスファイルフォーク ──────────────────────────────

        /// <summary>
        /// マクロ乗っ取り（パッチ5）では届かない書き換え——<c>struct Varyings</c> への
        /// フィールド追加や、同名呼び出しの1箇所だけを狙った差し替え——が必要なパスファイルへの
        /// <c>#include</c> を、<see cref="RadialPipelineProfile.PassFileForks"/> に従って
        /// サイドカー（<see cref="HlslSidecarMaterializer"/> が生成する複製）へ差し替えます。
        /// <para>
        /// 対象は「影座標がワープ後座標のまま計算されてしまい、歩くと地面の影が動く」
        /// 不具合を、URPのHLSL関数本体を直接書き換えることで根本修正するためのものです
        /// （マクロ方式では <c>Shadows.hlsl</c> 自身の関数定義を壊してしまい届きません）。
        /// </para>
        /// <para>
        /// パッチ4（<see cref="AddRelativeIncludeEdits"/>）は「元のフォルダ基準の相対パス」
        /// だけを扱い、既に <c>Assets/</c>/<c>Packages/</c> で始まる絶対な論理パスはそのまま
        /// 素通しします。このパッチはちょうどその素通しされた範囲（＝既に絶対、または
        /// 相対から解決できた論理パス）だけを対象にするため、両パッチが同じ <c>#include</c>
        /// 行の同じ引用符範囲を編集して衝突することはありません。
        /// </para>
        /// </summary>
        private static void AddPassFileForkEdits(string source, ShaderLabDocument doc, string sourceDir,
                                                  IShaderFileSystem fs, RadialPipelineProfile profile,
                                                  List<Edit> edits)
        {
            if (profile.PassFileForks == null || profile.PassFileForks.Count == 0) return;

            foreach (ProgramNode program in EnumerateAllPrograms(doc))
            {
                HlslScanResult scan = HlslDirectiveScanner.Scan(
                    source, program.Body.Start, program.Body.End, null, EmptySymbols);

                bool targetRaised = false;

                foreach (HlslInclude inc in scan.Includes)
                {
                    string logical;
                    if (inc.RawPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                        inc.RawPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                    {
                        logical = HlslIncludeResolver.Normalize(inc.RawPath);
                    }
                    else
                    {
                        // 相対includeはAddRelativeIncludeEditsが絶対化とsidecar選択を
                        // 同一Editで完了済みです。同じ引用符範囲へ2つのReplaceを積むと
                        // 適用順に文字列が連結されるため、ここでは再編集しません。
                        continue;
                    }

                    if (!profile.PassFileForks.TryGetValue(logical, out string sidecar)) continue;

                    int q = source.IndexOf('"', inc.LineStart);
                    if (q < 0 || q >= inc.LineEnd) continue;
                    int q2 = source.IndexOf('"', q + 1);
                    if (q2 < 0 || q2 >= inc.LineEnd) continue;

                    edits.Add(Edit.Replace(q + 1, q2, sidecar));
                    if (!targetRaised)
                    {
                        // RenderingLayers.hlslは_WRITE_RENDERING_LAYERSのfragmentだけを4.5へ
                        // 引き上げる。低いtargetが残ると、SV_Depthを再計算するForwardと
                        // DepthNormalsで補間・演算結果がずれ、Depth PrimingのEqualで欠ける。
                        // 末尾への追記だけでなく元の低い指定も上げる。上位targetは維持する。
                        foreach (var target in scan.Targets)
                            if (target.Version < 4.5f)
                                edits.Add(Edit.Replace(target.Start, target.End, "4.5"));
                        edits.Add(Edit.Insert(inc.LineEnd, "\n#pragma target 4.5\n"));
                        targetRaised = true;
                    }
                }
            }
        }

        /// <summary>
        /// Radial頂点フックを注入したSubShaderのShadowCaster Passだけ、URP標準の
        /// ShadowCasterPass.hlslを、影受けと同じ物理world位置でcasterを焼くhelperへ差し替えます。
        /// ShadowCasterにRadial写像は掛けません。安全域外でUnity Transformがproxyになったとき、
        /// 標準helperのTransformObjectToWorldだけがproxy空間に残り、影が消えたり別の場所へ
        /// 落ちたりするためです。相対includeはAddRelativeIncludeEditsが同じ引用符範囲を
        /// 編集するため対象外とし、元の標準helperを維持します。
        /// </summary>
        private static void AddInjectedShadowCasterIncludeEdits(
            string source, ShaderLabDocument doc, List<Edit> edits, PatchResult result)
        {
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                if (!HasInjectedSubShader(result, sub.Index)) continue;
                foreach (PassNode pass in sub.Passes)
                {
                    if (!string.Equals(pass.LightMode?.Trim(), "ShadowCaster",
                            StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (ProgramNode program in pass.Programs)
                    {
                        HlslScanResult scan = HlslDirectiveScanner.Scan(
                            source, program.Body.Start, program.Body.End, null, EmptySymbols);
                        bool replaced = false;
                        foreach (HlslInclude inc in scan.Includes)
                        {
                            if (!inc.RawPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) ||
                                !string.Equals(HlslIncludeResolver.Normalize(inc.RawPath),
                                    UrpShadowCasterPassInclude, StringComparison.OrdinalIgnoreCase))
                                continue;

                            int q = source.IndexOf('"', inc.LineStart);
                            if (q < 0 || q >= inc.LineEnd) continue;
                            int q2 = source.IndexOf('"', q + 1);
                            if (q2 < 0 || q2 >= inc.LineEnd) continue;
                            edits.Add(Edit.Replace(q + 1, q2, RadialShadowCasterPassInclude));
                            replaced = true;
                        }

                        if (replaced) continue;
                        AddShadowCasterHooksEdit(source, program, scan, edits);
                    }
                }
            }
        }

        /// <summary>
        /// 独自ShaderのShadowCaster passが本文で直接 <c>TransformObjectToWorld</c> / <c>GetVertexPositionInputs</c> を呼ぶ場合、
        /// Core.hlslの直後へ <c>RadialShadowCasterHooks.hlsl</c> を挿入し、casterを影受けと同じ物理位置へ揃えます。
        /// 別のHLSLファイルの中の呼出しは差し替えられないので、その場合は何も挿入しません（診断対象）。
        /// </summary>
        private static void AddShadowCasterHooksEdit(
            string source, ProgramNode program, HlslScanResult scan, List<Edit> edits)
        {
            string body = source.Substring(program.Body.Start, program.Body.Length);
            if (body.IndexOf(RadialShadowCasterHooksInclude, StringComparison.Ordinal) >= 0) return;

            // SpeedTreeのShadowCasterは、共有のPassファイル（SHADOW_CASTER分岐）の中で位置を作ります。
            // そのファイルのincludeの直前（Input経由でCore.hlslが読まれた後）へフックを入れ、分岐内の
            // GetVertexPositionInputsを物理位置版へ差し替えます。
            foreach (HlslInclude inc in scan.Includes)
            {
                string file = inc.RawPath.Replace('\\', '/');
                int slash = file.LastIndexOf('/');
                if (slash >= 0) file = file.Substring(slash + 1);
                if (!file.StartsWith("SpeedTree", StringComparison.OrdinalIgnoreCase) ||
                    !file.EndsWith("Passes.hlsl", StringComparison.OrdinalIgnoreCase))
                    continue;
                edits.Add(Edit.Insert(inc.LineStart, "#include \"" + RadialShadowCasterHooksInclude + "\"\n"));
                return;
            }

            if (body.IndexOf("TransformObjectToWorld(", StringComparison.Ordinal) < 0 &&
                body.IndexOf("GetVertexPositionInputs(", StringComparison.Ordinal) < 0)
                return;

            foreach (HlslInclude inc in scan.Includes)
            {
                if (!inc.RawPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(HlslIncludeResolver.Normalize(inc.RawPath), UrpCoreInclude,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                // 呼出しがCore.hlslより前にあると、マクロが効かない。後ろにあるものだけを対象にする。
                int firstCall = IndexOfFirstCall(source, inc.LineEnd, program.Body.End);
                if (firstCall < 0) return;
                edits.Add(Edit.Insert(inc.LineEnd, "\n#include \"" + RadialShadowCasterHooksInclude + "\""));
                return;
            }
        }

        private static int IndexOfFirstCall(string source, int from, int to)
        {
            int a = source.IndexOf("TransformObjectToWorld(", from, Math.Max(0, to - from), StringComparison.Ordinal);
            int b = source.IndexOf("GetVertexPositionInputs(", from, Math.Max(0, to - from), StringComparison.Ordinal);
            if (a < 0) return b;
            if (b < 0) return a;
            return Math.Min(a, b);
        }

        private static bool HasInjectedSubShader(PatchResult result, int subShaderIndex)
        {
            foreach (PassDiagnostic diagnostic in result.Diagnostics)
                if (diagnostic.Outcome == InjectionOutcome.Injected &&
                    diagnostic.SubShaderIndex == subShaderIndex)
                    return true;
            return false;
        }

        /// <summary>
        /// 実際にRadial頂点フックを注入したMotionVectors/XRMotionVectors Passだけ、URP標準の
        /// ObjectMotionVectors.hlslをcamera-relative対応helperへ差し替えます。Shadow/Metaや
        /// 非URP、未注入passには触れません。知らない置き場所の URP の ObjectMotionVectors.hlsl は、黙って残すと
        /// 色と違う位置から動きを書くので、エラーの診断にします。
        /// </summary>
        private static void AddInjectedMotionVectorIncludeEdits(
            string source, ShaderLabDocument doc, string sourceDir, IShaderFileSystem fs,
            List<Edit> edits, PatchResult result)
        {
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                foreach (PassNode pass in sub.Passes)
                {
                    string lightMode = pass.LightMode?.Trim();
                    if (!string.Equals(lightMode, "MotionVectors", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(lightMode, "XRMotionVectors", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!HasInjectedPass(result, sub.Index, pass.Index)) continue;

                    foreach (ProgramNode program in pass.Programs)
                    {
                        HlslScanResult scan = HlslDirectiveScanner.Scan(
                            source, program.Body.Start, program.Body.End, null, EmptySymbols);
                        foreach (HlslInclude inc in scan.Includes)
                        {
                            string logical;
                            if (inc.RawPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                                inc.RawPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                            {
                                logical = HlslIncludeResolver.Normalize(inc.RawPath);
                            }
                            else
                            {
                                IncludeKind kind = HlslIncludeResolver.Resolve(inc.RawPath, sourceDir, fs, out logical);
                                if (kind != IncludeKind.Relative) continue;
                            }

                            if (!logical.StartsWith(UrpPackageRoot, StringComparison.OrdinalIgnoreCase) ||
                                !logical.EndsWith(ObjectMotionVectorsFileName, StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (!Array.Exists(UrpObjectMotionVectorsIncludes, known =>
                                    string.Equals(logical, known, StringComparison.OrdinalIgnoreCase)))
                            {
                                result.Diagnostics.Add(new PassDiagnostic
                                {
                                    SubShaderIndex = sub.Index,
                                    PassIndex = pass.Index,
                                    PassLabel = pass.Label,
                                    LightMode = lightMode,
                                    Outcome = InjectionOutcome.FailedIncompleteIncludeGraph,
                                    Detail = "Unknown URP object motion vector include: " + logical
                                });
                                continue;
                            }

                            int q = source.IndexOf('"', inc.LineStart);
                            if (q < 0 || q >= inc.LineEnd) continue;
                            int q2 = source.IndexOf('"', q + 1);
                            if (q2 < 0 || q2 >= inc.LineEnd) continue;
                            edits.Add(Edit.Replace(q + 1, q2, RadialObjectMotionVectorsInclude));
                        }
                    }
                }
            }
        }

        private static bool HasInjectedPass(PatchResult result, int subShaderIndex, int passIndex)
        {
            foreach (PassDiagnostic diagnostic in result.Diagnostics)
                if (diagnostic.Outcome == InjectionOutcome.Injected &&
                    diagnostic.SubShaderIndex == subShaderIndex && diagnostic.PassIndex == passIndex)
                    return true;
            return false;
        }
        // ── パッチ 5: 頂点フック ────────────────────────────────────

        private sealed class Elem
        {
            internal bool IsHookRef;
            internal bool InPrelude;
            internal HlslInclude Include;
            internal string IncluderDir;
        }

        private static void AddVertexHookEdits(string source, ShaderLabDocument doc, string sourceDir,
                                               HlslIncludeGraph graph, RadialPipelineProfile profile,
                                               List<Edit> edits, PatchResult result)
        {
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                foreach (PassNode pass in sub.Passes)
                {
                    if (pass.Programs.Count == 0)
                    {
                        // R9: プログラムを持たない Pass{}。固定機能だけの Shader で、変換できる（色を書かず、描画の状態だけの）
                        //     Pass なら、Radial の頂点の写像と深度を持つプログラムを末尾に足します。描画の状態には触れません。
                        //     ほかは何もしません（変換できない固定機能の Shader は OmniShaderPipelineValidator が拒否します）。
                        if (result.FixedFunction.IsConvertible)
                        {
                            OmniFixedFunctionShaderConversion.BuildProgramEdit(
                                source, pass, profile.CoreIncludePath, FullRadialRuntimeInclude,
                                RadialMaterialPropertyDeclarations(), out int start, out int end, out string program);
                            edits.Add(Edit.Replace(start, end, program));
                            result.InjectedCount++;
                            result.FixedFunctionConvertedPasses++;
                            result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.Injected));
                            continue;
                        }

                        result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.SkippedNoProgram));
                        continue;
                    }

                    foreach (ProgramNode program in pass.Programs)
                        DecidePass(source, doc, sub, pass, program, sourceDir, graph, profile,
                                   edits, result);
                }
            }
        }

        /// <summary>
        /// 1 プログラムぶんの注入判断です。規則は順序つきで、上から順に評価します。
        /// </summary>
        private static void DecidePass(string source, ShaderLabDocument doc, SubShaderNode sub,
                                       PassNode pass, ProgramNode program, string sourceDir,
                                       HlslIncludeGraph graph, RadialPipelineProfile profile,
                                       List<Edit> edits, PatchResult result)
        {
            // R1: SubShader が URP 以外のパイプライン（HDRP 等）を明示しています。URP では Unity がこの
            //     SubShader を選ばないため、対応範囲外として無言で通します。include を辿ると URP の
            //     プロジェクトに無いパッケージ（例: UnityToon.shader の HDRP 用 SubShader）で未解決の
            //     エラーになります。Tag の無い SubShader は従来どおり include の到達先で判定します。
            string pipelineTag = sub.Tags?.Find("RenderPipeline");
            if (!string.IsNullOrWhiteSpace(pipelineTag) &&
                !string.Equals(pipelineTag.Trim(), "UniversalPipeline", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(pipelineTag.Trim(), "UniversalRenderPipeline", StringComparison.OrdinalIgnoreCase))
            {
                result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.NotUrpPass));
                return;
            }

            // R2: LightMode による除外。CST から厳密に読むので、コメントの "// Pass" や
            //     Stencil{Pass Replace} に釣られることはありません。
            string lightMode = pass.LightMode;
            if (lightMode != null)
            {
                foreach (string skip in profile.SkipLightModes)
                {
                    if (string.Equals(lightMode.Trim(), skip, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.SkippedByLightMode));
                        return;
                    }
                }
            }

            // R3: 冪等性。
            string body = source.Substring(program.Body.Start, program.Body.Length);
            if (body.IndexOf(profile.InjectIncludePath, StringComparison.Ordinal) >= 0)
            {
                result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.SkippedAlreadyInjected));
                return;
            }

            // 手書きShaderは自動生成用のRadialVertexInjectではなく、完全なRadialInjectを
            // 直接使うことがある。SubShaderタグ・Material property・pass内includeの3点が
            // 揃う場合だけ、所有者が明示された完全Radial実装として二重注入を避ける。
            // タグだけ、includeだけの部分実装は成功扱いにせず、後続の競合診断へ倒す。
            if (sub.Tags?.Find(RadialTagName) != null &&
                source.IndexOf(RadialTransformContractProperty, StringComparison.Ordinal) >= 0 &&
                body.IndexOf(FullRadialRuntimeInclude, StringComparison.Ordinal) >= 0)
            {
                result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.SkippedAlreadyInjected));
                return;
            }

            // R4: 実効要素列 = prelude（スコープ順）+ 本体（オフセット順）。
            List<Elem> elems = BuildElements(source, doc, sub, pass, program, sourceDir, profile);

            // 事実を引きます。
            bool anyIncomplete = false;
            bool redefinesHook = false;
            bool reachesPipeline = false;
            bool reachesFullscreen = false;
            bool usesCoreBlitInclude = false;
            string unresolvedSample = null;

            var facts = new FileFacts[elems.Count];
            for (int i = 0; i < elems.Count; i++)
            {
                Elem e = elems[i];
                if (e.IsHookRef) continue;

                int before = graph.Unresolved.Count;
                FileFacts f = graph.FactsForInclude(e.Include.RawPath, e.IncluderDir);
                facts[i] = f;

                // 解決できない条件付き include（プラットフォーム別 API ヘッダ等）は正常なので、
                // 無条件辺の不完全さだけを問題にします。
                if (!f.Complete && e.Include.Unconditional)
                {
                    anyIncomplete = true;
                    if (unresolvedSample == null && graph.Unresolved.Count > before)
                        unresolvedSample = graph.Unresolved[graph.Unresolved.Count - 1];
                }
                if (f.RedefinesHook) redefinesHook = true;
                if (f.ReachesPipelinePackage) reachesPipeline = true;
                if (f.ReachesFullscreenMarker) reachesFullscreen = true;
                if (f.Complete && e.Include.Unconditional && string.Equals(e.Include.RawPath,
                    "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl",
                    StringComparison.OrdinalIgnoreCase)) usesCoreBlitInclude = true;
            }

            // ── R5: 「乗っ取るべき呼び出し」の最初の位置 ──────────────
            //
            // 素朴に「乗っ取り対象の識別子が現れる最初の要素」を採ってはいけません。
            // ガードを確定させる include は、その閉包に Core.hlsl を含む＝乗っ取り対象の
            // *定義* を含みます。さらに GetVertexPositionInputs の本体は
            // TransformWorldToHClip を呼んでいるので、識別子の出現だけを見ると
            // 「ガードを立てる include が同時に最初の呼び出し元」になり、
            // 挿入可能な位置が原理的に存在しなくなります。
            //
            // 正しい区別は「パイプラインのコアライブラリ内部の呼び出し」と
            // 「パスコードの呼び出し」です。前者は乗っ取っては *いけません*
            // （GetVertexPositionInputs の中を乗っ取ると二重ワープになります）。
            // 後者だけが乗っ取り対象です。
            //
            // この 2 つは位置で分けられます。ガードが最初に立った時点までが
            // コアライブラリで、それ以降がパスコードです。したがって
            //   1. ガードが最初に確定する要素 g を求める
            //   2. 呼び出しの探索は g より後ろだけで行う
            // という順序にします。
            int guardFirst = -1;
            for (int i = 0; i < elems.Count; i++)
            {
                Elem e = elems[i];
                if (e.IsHookRef) continue;
                if (!e.Include.Unconditional) continue;
                if (!facts[i].DefinesGuard) continue;
                guardFirst = i;
                break;
            }

            int firstRef = -1;
            if (guardFirst >= 0)
            {
                for (int i = guardFirst + 1; i < elems.Count; i++)
                {
                    if (elems[i].IsHookRef || facts[i].ReferencesHook) { firstRef = i; break; }
                }
            }

            // 本体自身の #define / #undef も競合対象です。
            HlslScanResult bodyScan = HlslDirectiveScanner.Scan(
                source, program.Body.Start, program.Body.End, profile.GuardMacro, profile.HookSymbols);
            if (bodyScan.HookMacroEvents.Count > 0) redefinesHook = true;

            // R5a: 競合検出。二重ワープになるため fail-closed。
            if (redefinesHook)
            {
                result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.ConflictingHookRedefinition,
                    OmniL10n.Tr(
                        "A #define / #undef of the hijack target already exists (e.g. " +
                        "OMNI_RADIAL_REDIRECT_CLIP in RadialInject.hlsl). Not injecting to avoid " +
                        "double-warping.")));
                return;
            }

            // R8a: そもそも URP ではありません。対応範囲外なので無言で通します。
            if (!reachesPipeline)
            {
                result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.NotUrpPass));
                return;
            }

            // R8a′: フルスクリーン描画（ポストプロセス・Blit）。ワープすると画面が壊れます。
            //       URP の OnTileUberPost.shader は Hidden/ が付いておらず、しかも
            //       XR 可視性メッシュのパスは実ジオメトリを描いて TransformObjectToHClip を
            //       本当に呼ぶため、名前でも呼び出しの有無でも判別できません。
            // Blit.hlslの参照だけでは判定しません。公式の全画面頂点Vertを
            // 無条件で選ぶPassだけが対象で、独自の物体頂点エントリは通常どおり解析します。
            bool usesCoreBlitVertex = !anyIncomplete && usesCoreBlitInclude && bodyScan.VertexEntries.Count == 1 &&
                bodyScan.VertexEntries[0].Unconditional && bodyScan.VertexEntries[0].Name == "Vert";
            bool usesKnownGBufferFullscreen = !anyIncomplete && guardFirst >= 0 && firstRef < 0 &&
                bodyScan.VertexEntries.Count == 1 && bodyScan.VertexEntries[0].Unconditional &&
                bodyScan.VertexEntries[0].Name == "GBufferVisPassVertex" && IsKnownGBufferVisualization(source);
            if (reachesFullscreen || usesCoreBlitVertex || usesKnownGBufferFullscreen)
            {
                result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.SkippedFullscreenPass));
                return;
            }

            // R6: ガードを確定させる最後の無条件 include。firstRef より前に限ります。
            //     このクランプが無いと GBufferOutputFormat.hlsl のような
            //     「パスファイルより後ろにあるガード定義元」へ着地し、ワープが黙って死にます
            //     （Lit.shader:326 / SpeedTree8.shader:173 / ParticlesLit.shader:242 が該当）。
            int lastGuard = -1;
            if (guardFirst >= 0)
            {
                int limit = firstRef < 0 ? elems.Count : firstRef;
                for (int i = guardFirst; i < limit; i++)
                {
                    Elem e = elems[i];
                    if (e.IsHookRef) continue;
                    if (!e.Include.Unconditional) continue;
                    if (facts[i].DefinesGuard) lastGuard = i;
                }
            }

            // R5b: URP なのにコア読み込み後の呼び出しが 1 つも無い
            //      ＝乗っ取る先が無く、マクロ方式では原理的に届きません。
            if (guardFirst >= 0 && firstRef < 0)
            {
                result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.UnsupportedNoHookCallSite,
                    DescribeManualTransform(body)));
                return;
            }

            if (lastGuard < 0)
            {
                // R8b / R8c
                if (anyIncomplete)
                {
                    result.Diagnostics.Add(Diag(sub, pass,
                        InjectionOutcome.FailedIncompleteIncludeGraph,
                        OmniL10n.Tr("Unresolvable #include: {0}", unresolvedSample ?? OmniL10n.Tr("(unknown)"))));
                }
                else
                {
                    result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.FailedNoGuardReached,
                        OmniL10n.Tr(
                            "No #include unconditionally establishing {0} was found before the hijack " +
                            "target's call site.", profile.GuardMacro)));
                }
                return;
            }

            // R7: 挿入。
            Elem guard = elems[lastGuard];
            int insertAt = guard.InPrelude
                // R7-prelude: 共有 prelude は書き換えず、本体の先頭へ入れます。
                //   prelude へ書くと LightMode の異なる全 Pass へ一律に効いてしまい、
                //   ShadowCaster / Meta のスキップ判定を飛び越えます。
                ? program.Body.Start
                : guard.Include.LineEnd;

            edits.Add(Edit.Insert(insertAt,
                "\n#define " + profile.ExpectActiveMacro + " 1" +
                "\n#include \"" + profile.InjectIncludePath + "\""));

            result.InjectedCount++;
            result.Diagnostics.Add(Diag(sub, pass, InjectionOutcome.Injected));
        }

        // ── パッチ 6: シーンビュー選択(Picking / SceneSelectionPass) ──────────────
        //
        // URP RenderGraph Samples 17.0.3 の GBuffer 可視化は、SV_VertexID から画面座標を作り、
        // フラグメントは GBuffer の色を読む。ソース全体の一致を要求して、同名の独自パスと区別する。
        private static bool IsKnownGBufferVisualization(string source)
            => MatchesShaderSource(source, "BBC666AF03AB7B4BAE9091E9410846891BC3377DFF882D5CF077282A408D2769");

        // The caller checks the complete source hash. This draw has no object transform packet.
        internal static string ProjectIndirectGrass(string text)
        {
            return text.Replace("v2f vert(vertdata v)", IndirectGrassProjection + "\nv2f vert(vertdata v)")
                .Replace("o.vertex = TransformWorldToHClip(worldPos);",
                    "float omniWeight;\n" +
                    "                float unusedLogicalEye;\n" +
                    "                float unusedMappedEye;\n" +
                    "                o.vertex = OmniIndirectGrassWorldToHClip(worldPos, omniWeight, unusedLogicalEye, unusedMappedEye);\n" +
                    "                o.vertex /= omniWeight;\n" +
                    "                float4 physicalClip = TransformWorldToHClip(worldPos);\n" +
                    "                // Use the original rounding of XYW only for numerically equivalent projections.\n" +
                    "                float clipTolerance = 32.0f * 1.192092896e-7f * abs(o.vertex.w);\n" +
                    "                if (unity_OrthoParams.w < 0.5f && o.vertex.w > 0.0f && physicalClip.w > 0.0f &&\n" +
                    "                    all(isfinite(physicalClip)) && all(isfinite(o.vertex)) &&\n" +
                    "                    all(abs(physicalClip.xyw - o.vertex.xyw) <= clipTolerance))\n" +
                    "                    o.vertex = float4(physicalClip.xy, o.vertex.z * (physicalClip.w / o.vertex.w), physicalClip.w);")
                .Replace("ComputeFogFactor(o.vertex.z)", "ComputeFogFactor(TransformWorldToHClip(worldPos).z)")
                .Replace("float4 col : SV_Target;", "float4 col : SV_Target;\n                float depth : SV_Depth;")
                .Replace("return fragout;",
                    "float unusedWeight;\n" +
                    "                float logicalEye;\n" +
                    "                float mappedEye;\n" +
                    "                float4 omniClip = OmniIndirectGrassWorldToHClip(i.worldPos, unusedWeight, logicalEye, mappedEye);\n" +
                    "                fragout.depth = OmniRadialCameraStateValue().x > 0.5f &&\n" +
                    "                    OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_GEOMETRY) &&\n" +
                    "                    omniClip.w > 0.0f && all(isfinite(omniClip))\n" +
                    "                    ? (OmniH2Active(_RadialGlobal_LinearDepthRange)\n" +
                    "                        ? OmniH2EncodeEye(logicalEye, 0.0f, _RadialGlobal_LinearDepthRange)\n" +
                    "                        : OmniRadialEncodeCameraDepth(mappedEye, OmniRadialProjectedRawDepth(omniClip), _RadialGlobal_LinearDepthRange))\n" +
                    "                    : i.vertex.z;\n" +
                    "                return fragout;");
        }

        private const string IndirectGrassProjection = @"float4 OmniIndirectGrassWorldToHClip(float3 worldPosition, out float omniWeight, out float logicalEye, out float mappedEye)
            {
                omniWeight = 1.0f;
                logicalEye = 0.0f;
                mappedEye = 0.0f;
                float4 state = OmniRadialCameraStateValue();
                if (state.x <= 0.5f || !OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_GEOMETRY))
                    return TransformWorldToHClip(worldPosition);
                float4 origin = OmniRadialCameraOriginRelativeValue();
                float3 relative;
                float exponent;
                RadialAddExponentVectors(origin.xyz, origin.w, worldPosition, 0.0f, relative, exponent);
                if (state.z > 0.5f)
                {
                    float4 eye = OmniRadialCameraEyeRelativeValue();
                    float3 shifted;
                    float shiftedExponent;
                    RadialAddExponentVectors(relative, exponent, -eye.xyz, eye.w, shifted, shiftedExponent);
                    relative = shifted;
                    exponent = shiftedExponent;
                }
                logicalEye = -dot(OmniRadialCameraViewRow2Value().xyz, relative) * RadialExp2Finite(exponent);
                float4 curve = OmniRadialCameraCurveValue();
                RadialMapSample omniSample = RadialSampleRelativeExponent(relative, exponent, curve.y, curve.w);
                float3 mapped = omniSample.mappedRelative;
                // Scaling the entire clip vector preserves NDC and restores physical perspective weights.
                if (unity_OrthoParams.w < 0.5f)
                    omniWeight = exp2(clamp(omniSample.log2TangentialScale, -60.0f, 60.0f));
                float3 cameraRelative = mapped - OmniRadialCameraEyeSample().mappedRelative;
                float3 view = float3(dot(OmniRadialCameraViewRow0Value().xyz, cameraRelative),
                    dot(OmniRadialCameraViewRow1Value().xyz, cameraRelative), dot(OmniRadialCameraViewRow2Value().xyz, cameraRelative));
                mappedEye = -view.z;
                return mul(OmniRadialRasterProjection(UNITY_MATRIX_P), float4(view, 1.0f));
            }";

        private static bool MatchesShaderSource(string source, string expectedHash)
        {
            string normalized = source.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(normalized));
                return BitConverter.ToString(digest).Replace("-", "") == expectedHash;
            }
        }

        // 対数(Radial)ワープは頂点シェーダーだけが知っている情報で、GameObject の実座標
        // (Transform.position / メッシュ頂点)は変えない。Unity エディタのシーンビュー・
        // クリック選択は、シェーダーに LightMode=Picking / LightMode=SceneSelectionPass の
        // パスがあればそれを使い、無ければ「実座標ベース」のフォールバック描画に頼る。
        // ワープされたオブジェクトはフォールバックの当たり判定が「見えている位置」と
        // ズレるため、見えているのにクリックしても選択できなくなる。
        //
        // 元シェーダーがこれらのパスを既に持つ場合（ParticlesLit 等）、その本文が
        // GetVertexPositionInputs / TransformObjectToHClip を呼んでいれば
        // AddVertexHookEdits が通常どおりワープを注入する。ここで追加するのは
        // 「パスそのものが存在しないため AddVertexHookEdits の対象にすらならない」
        // SubShader への新規パスだけ。既存パスのテキスト書き換えではなく、独立した
        // 新規 Pass ブロックの追加なので DecidePass の R1〜R9 とは無関係。
        private static void AddScenePickingPassEdits(
            string sourcePath,
            ShaderLabDocument doc,
            RadialPipelineProfile profile,
            List<Edit> edits,
            PatchResult result)
        {
            // URP Terrain closureは穴マスクとAdd/Base/Basemap参照をまとめて扱う専用generatorが
            // Scene View passを所有します。ここで汎用passを先に足すと、専用generatorが
            // 「既にPickingあり」と誤認してClipHolesを失うため、閉包4本へは合成しません。
            if (IsDedicatedTerrainClosureSource(sourcePath)) return;

            // 少なくとも1パスへワープが実際に注入された SubShader だけを対象にする
            // （URP パイプラインとして確認済み、かつワープの効果が実在する SubShader）。
            var injectedSubShaders = new HashSet<int>();
            foreach (PassDiagnostic d in result.Diagnostics)
                if (d.Outcome == InjectionOutcome.Injected) injectedSubShaders.Add(d.SubShaderIndex);

            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                if (!injectedSubShaders.Contains(sub.Index)) continue;
                bool addPicking = !HasLightMode(sub, "Picking");
                bool addSceneSelection = !HasLightMode(sub, "SceneSelectionPass");
                if (!addPicking && !addSceneSelection) continue;

                // CloseBraceは'}'自身を指します。行頭のindentを残した位置へ改行始まりの
                // blockを挿すと、そのindentだけが空行として残ります。閉じ括弧行の先頭へ
                // 戻してから挿入し、生成Shaderへtrailing whitespaceを作りません。
                int insertAt = sub.CloseBrace;
                while (insertAt > 0 &&
                       (doc.Source[insertAt - 1] == ' ' || doc.Source[insertAt - 1] == '\t'))
                {
                    insertAt--;
                }

                edits.Add(Edit.Insert(
                    insertAt,
                    BuildScenePickingPasses(
                        profile, addPicking, addSceneSelection, result.FixedFunction.IsConvertible)));
            }
        }

        private static bool IsDedicatedTerrainClosureSource(string sourcePath)
        {
            string normalized=(sourcePath??string.Empty).Replace('\\','/');
            return string.Equals(
                       normalized,
                       "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit.shader",
                       StringComparison.Ordinal)||
                   string.Equals(
                       normalized,
                       "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitAdd.shader",
                       StringComparison.Ordinal)||
                   string.Equals(
                       normalized,
                       "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBase.shader",
                       StringComparison.Ordinal)||
                   string.Equals(
                       normalized,
                       "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBasemapGen.shader",
                       StringComparison.Ordinal);
        }

        private static bool HasLightMode(SubShaderNode sub, string lightMode)
        {
            foreach (PassNode pass in sub.Passes)
                if (string.Equals(pass.LightMode?.Trim(), lightMode, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// 「見えている位置」と数式的に同一のクリップ座標を計算する最小パスを合成します
        /// （<c>RadialPickingPass.hlsl</c> 参照）。既存パスの Attributes/Varyings には依存せず
        /// POSITION セマンティクスだけを使うため、どの SubShader に挿しても動きます。
        /// PickingとSceneSelectionPassは独立に判定し、既存パスを重複させず欠けた側だけを追加します。
        /// Shader target の分岐は URP の <c>DOTS.hlsl</c> と一致させ、Android、WebGL、UWP の
        /// 対応 variant を無条件の Shader Model 4.5 で除外しないようにします。
        /// <para>
        /// 固定機能だけの Shader（<paramref name="resetInheritedState"/>）は、Stencil や ColorMask 0 を SubShader に置くことが多く、
        /// 足すパスがそれを受け継ぐと ID の色を書けず（ColorMask 0）、ステンシルも書いてしまいます。そのときだけ、色の書き込み・
        /// 合成・ステンシルを既定へ戻します（変換を許すのは Offset 0 と AlphaToMask Off だけなので、それらは戻しません）。
        /// </para>
        /// </summary>
        private static string BuildScenePickingPasses(
            RadialPipelineProfile profile,
            bool addPicking,
            bool addSceneSelection,
            bool resetInheritedState)
        {
            string stateReset = resetInheritedState ? PickingInheritedStateReset : string.Empty;
            var builder = new StringBuilder();
            if (addPicking)
            {
                builder.Append(BuildScenePickingPass(
                    profile, "ScenePickingPass", "Picking", "OmniPickingPickFrag", stateReset));
            }

            if (addSceneSelection)
            {
                builder.Append(BuildScenePickingPass(
                    profile,
                    "SceneSelectionPass",
                    "SceneSelectionPass",
                    "OmniPickingSelectionFrag",
                    stateReset));
            }

            return Lf(builder.ToString());
        }

        // 固定機能だけの Shader の SubShader から受け継ぐ描画の状態を、選択・Picking のパスでは既定へ戻します。
        private const string PickingInheritedStateReset =
            "            ColorMask RGBA\n" +
            "            Blend Off\n" +
            "            Stencil\n" +
            "            {\n" +
            "                Comp Always\n" +
            "                Pass Keep\n" +
            "            }\n";

        /// <summary>
        /// 逐語的文字列のテンプレートは、このファイルのチェックアウト時の改行（autocrlfでCRLF）を
        /// そのまま持ちます。生成テキストが環境ごとに変わらないよう、改行をLFへ揃えます。
        /// </summary>
        private static string Lf(string text) => text.Replace("\r\n", "\n");

        private static string BuildScenePickingPass(
            RadialPipelineProfile profile,
            string passName,
            string lightMode,
            string fragmentName,
            string stateReset) => $@"
        Pass
        {{
            Name ""{passName}""
            Tags {{ ""LightMode"" = ""{lightMode}"" }}
            ZWrite On
            ZTest LEqual
            Cull Off
{stateReset}
            HLSLPROGRAM
            #if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP
                #pragma target 3.5
            #else
                #pragma target 4.5
            #endif
            #include_with_pragmas ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl""
            #pragma vertex OmniPickingVert
            #pragma fragment {fragmentName}
            #include ""{profile.CoreIncludePath}""
            #include ""{FullRadialRuntimeInclude}""
            #include ""{RadialPickingPassInclude}""
            ENDHLSL
        }}
";

        /// <summary>
        /// prelude（HLSLINCLUDE / CGINCLUDE）と本体を、実際にプリプロセッサが読む順に並べます。
        /// <para>
        /// prelude はスコープ内の全プログラムの<b>先頭に前置</b>されます。
        /// Sprite-Mask.shader のようにシェーダースコープの HLSLINCLUDE へ Core.hlsl を置き、
        /// 各 Pass 本体には共有ヘッダしか書かないシェーダーは、これを模さないと
        /// 有効な挿入位置が 1 つも見つかりません。
        /// </para>
        /// </summary>
        private static List<Elem> BuildElements(string source, ShaderLabDocument doc,
                                                SubShaderNode sub, PassNode pass, ProgramNode program,
                                                string sourceDir, RadialPipelineProfile profile)
        {
            var elems = new List<Elem>();

            // CGPROGRAM には CGINCLUDE、HLSLPROGRAM には HLSLINCLUDE が前置されます。
            bool cg = program.IsCgFamily;
            AddPreludeBlocks(source, doc.Shader.IncludeBlocks, cg, sourceDir, profile, elems);
            AddPreludeBlocks(source, sub.IncludeBlocks, cg, sourceDir, profile, elems);
            AddPreludeBlocks(source, pass.IncludeBlocks, cg, sourceDir, profile, elems);

            // 本体: include と乗っ取り対象の呼び出しを、出現順に混ぜます。
            HlslScanResult scan = HlslDirectiveScanner.Scan(
                source, program.Body.Start, program.Body.End, profile.GuardMacro, profile.HookSymbols);

            var body = new List<KeyValuePair<int, Elem>>();
            foreach (HlslInclude inc in scan.Includes)
                body.Add(new KeyValuePair<int, Elem>(inc.LineStart,
                    new Elem { Include = inc, IncluderDir = sourceDir }));
            foreach (int off in scan.HookRefOffsets)
                body.Add(new KeyValuePair<int, Elem>(off, new Elem { IsHookRef = true }));

            body.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (KeyValuePair<int, Elem> kv in body) elems.Add(kv.Value);

            return elems;
        }

        private static void AddPreludeBlocks(string source, List<ProgramNode> blocks, bool cgFamily,
                                             string sourceDir, RadialPipelineProfile profile,
                                             List<Elem> elems)
        {
            foreach (ProgramNode block in blocks)
            {
                if (block.IsCgFamily != cgFamily) continue;

                HlslScanResult scan = HlslDirectiveScanner.Scan(
                    source, block.Body.Start, block.Body.End, profile.GuardMacro, profile.HookSymbols);

                var ordered = new List<KeyValuePair<int, Elem>>();
                foreach (HlslInclude inc in scan.Includes)
                    ordered.Add(new KeyValuePair<int, Elem>(inc.LineStart,
                        new Elem { Include = inc, IncluderDir = sourceDir, InPrelude = true }));
                foreach (int off in scan.HookRefOffsets)
                    ordered.Add(new KeyValuePair<int, Elem>(off,
                        new Elem { IsHookRef = true, InPrelude = true }));

                ordered.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (KeyValuePair<int, Elem> kv in ordered) elems.Add(kv.Value);
            }
        }

        /// <summary>
        /// 乗っ取り対象を呼んでいない理由を、可能なら具体的に述べます。
        /// 自前でクリップ変換を書いているのが典型です。
        /// </summary>
        private static string DescribeManualTransform(string body)
        {
            string[] markers = { "UNITY_MATRIX_VP", "UNITY_MATRIX_MVP", "unity_ObjectToWorld",
                                 "UnityObjectToClipPos" };
            foreach (string m in markers)
            {
                if (body.IndexOf(m, StringComparison.Ordinal) >= 0)
                {
                    return OmniL10n.Tr(
                        "Writes its own clip transform (using {0}). The macro-hijack approach can't " +
                        "reach it, so it needs to be rewritten via TransformObjectToHClip or hand-forked.",
                        m);
                }
            }
            return OmniL10n.Tr(
                "There is no call to any hijack target (GetVertexPositionInputs / " +
                "TransformObjectToHClip / TransformWorldToHClip).");
        }

        // ── 到達できない参照の報告 ──────────────────────────────────

        /// <summary>
        /// <c>UsePass</c> / <c>Fallback</c> / <c>Dependency</c> は別シェーダーを名前で参照します。
        /// 複製＋パッチ方式では参照先に手が届かず、そこは<b>未ワープのまま描画されます</b>。
        /// 直せないので報告だけします（例: TerrainLit の Dependency は Hidden シェーダーを指し、
        /// 5 レイヤー以上の地形が該当します）。
        /// </summary>
        private static void CollectUnreachableReferences(ShaderLabDocument doc, PatchResult result)
        {
            foreach (LeafCommand leaf in doc.Shader.Leaves) AddLeaf(leaf, result);
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
                foreach (LeafCommand leaf in sub.Leaves) AddLeaf(leaf, result);
        }

        private static void AddLeaf(LeafCommand leaf, PatchResult result)
        {
            if (leaf.Keyword == null) return;
            if (!leaf.Keyword.Equals("UsePass", StringComparison.OrdinalIgnoreCase) &&
                !leaf.Keyword.Equals("Dependency", StringComparison.OrdinalIgnoreCase))
                return;
            if (string.IsNullOrEmpty(leaf.Argument)) return;
            result.UnreachableReferences.Add(leaf.Keyword + " " + leaf.Argument);
        }

        // ── 編集の適用 ──────────────────────────────────────────────

        private readonly struct Edit
        {
            internal readonly int Start;
            internal readonly int End;
            internal readonly string Text;
            internal readonly string Version;
            internal readonly string Reason;

            private Edit(int start, int end, string text, string version = null, string reason = null)
            {
                Start = start;
                End = end;
                Text = text;
                Version = version;
                Reason = reason;
            }

            internal Edit WithReason(string version, string reason) => new Edit(Start, End, Text, version, reason);

            internal static Edit Insert(int at, string text) => new Edit(at, at, text);
            internal static Edit Replace(int start, int end, string text) => new Edit(start, end, text);
        }

        /// <summary>
        /// すべての編集を<b>元テキストのオフセット</b>で組み立ててから、末尾側から適用します。
        /// 逐次置換だと後段のパッチが前段のズレを引き継ぐため、この形にしています。
        /// </summary>
        private static string ApplyEdits(string source, List<Edit> edits, ShaderConversionAnnotations annotations)
        {
            if (edits.Count == 0) return source;

            edits.Sort((a, b) => b.Start.CompareTo(a.Start));

            var sb = new StringBuilder(source.Length + 4096);
            sb.Append(source);
            foreach (Edit e in edits)
            {
                if (e.End > e.Start) sb.Remove(e.Start, e.End - e.Start);
                sb.Insert(e.Start, e.Text);
                annotations?.Track(sb.ToString(), e.Version, e.Reason);
            }
            return sb.ToString();
        }

        // ── 小物 ────────────────────────────────────────────────────

        private static IEnumerable<ProgramNode> EnumerateAllPrograms(ShaderLabDocument doc)
        {
            foreach (ProgramNode p in doc.Shader.IncludeBlocks) yield return p;
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                foreach (ProgramNode p in sub.IncludeBlocks) yield return p;
                foreach (ProgramNode p in sub.Programs) yield return p;
                foreach (PassNode pass in sub.Passes)
                {
                    foreach (ProgramNode p in pass.IncludeBlocks) yield return p;
                    foreach (ProgramNode p in pass.Programs) yield return p;
                }
            }
        }

        private static PassDiagnostic Diag(SubShaderNode sub, PassNode pass, InjectionOutcome outcome,
                                           string detail = null) => new PassDiagnostic
        {
            SubShaderIndex = sub.Index,
            PassIndex = pass.Index,
            PassLabel = pass.Label,
            LightMode = pass.LightMode,
            Outcome = outcome,
            Detail = detail,
        };

        private static string Excerpt(string source, int offset)
        {
            int start = Math.Max(0, offset - 40);
            int end = Math.Min(source.Length, offset + 40);
            return source.Substring(start, end - start).Replace("\r", " ").Replace("\n", " ");
        }
    }
}
