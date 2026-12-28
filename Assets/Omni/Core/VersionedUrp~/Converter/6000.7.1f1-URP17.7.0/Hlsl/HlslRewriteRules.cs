using System;
using System.Collections.Generic;
using Omni.Editor.Manager.ShaderLab;
using Omni.Localization;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// HLSL 構文木に対する、実際にテキストを書き換えるルールです（Phase 4 以降）。
    /// <para>
    /// Phase 1（<see cref="HlslIslandParser"/>）でパースし、Phase 2
    /// （<see cref="HlslRewriteQueries"/>）で読み取り専用に見つけた箇所を、
    /// ここで初めて実際に書き換えます。マッチングは Phase 2 の構造的クエリを
    /// そのまま使う——「左辺のメンバ名ではなく右辺の呼び出し先の関数名で探す」
    /// ことで、<c>shadowCoord</c>/<c>ShadowCoords</c> のような綴りの違いを
    /// シェーダーfamilyを跨いで同じ規則で拾えます。
    /// </para>
    /// </summary>
    internal static class HlslRewriteRules
    {
        internal sealed class RuleResult
        {
            internal string Text;
            internal int MatchCount;
            internal bool Failed;
            internal string FailureReason;
        }

        // 生成 Shader の #include に書く。型の初期化で1回だけ評価すると、本体の根が未解決の間の暫定値がドメインの再読み込みまで残るので、
        // 使うたびに評価する。
        private static string ShadowSpaceIncludePath => OmniProductPaths.Combine("Runtime/Sharders/RadialShadowSpace.hlsl");
        private const string TrueShadowCoordFunction = "OmniGetShadowCoordTrue";

        // ── R-SHADOW-VERT ────────────────────────────────────────────

        /// <summary>
        /// <c>output.shadowCoord = GetShadowCoord(vertexInput);</c> のように、右辺が
        /// <c>GetShadowCoord</c> への呼び出しになっている代入文の、呼び出し先の識別子
        /// だけを <see cref="TrueShadowCoordFunction"/> へ差し替えます。左辺・引数には
        /// 一切触れません。
        /// <para>
        /// これだけではカスケードシャドウ有効時（フラグメント側でも shadowCoord を
        /// 再計算する構成）の修正としては不完全です（Phase 5 の対象）。カスケード無効
        /// （<c>_MAIN_LIGHT_SHADOWS</c> のみ、または <c>REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR</c>
        /// が立つ構成）では単独で効きます。
        /// </para>
        /// </summary>
        internal static RuleResult ApplyShadowVertRule(string src)
        {
            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            if (doc.Malformed)
                return Fail(OmniL10n.Tr(
                    "The island parser reported Malformed ({0}).", string.Join(" / ", doc.Notes)));

            List<AssignStmt> sites = HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "GetShadowCoord");
            if (sites.Count == 0)
                return new RuleResult { Text = src, MatchCount = 0 };

            var edits = new List<(int Start, int End, string Text)>();
            foreach (AssignStmt stmt in sites)
            {
                if (!HlslIslandParser.TryParseCallExpr(src, stmt.RhsSpan, out CallExpr call))
                {
                    // FindAssignmentsWithCallNamed が既に TryParseCallExpr で確認済みのため
                    // ここへは来ないはずだが、防御的に不一致を報告して安全側へ倒す。
                    return Fail(OmniL10n.Tr(
                        "Could not re-parse the right side of the assignment as a call expression " +
                        "(internal inconsistency)."));
                }

                TextSpan calleeSpan = call.Callee.Parts[call.Callee.Parts.Count - 1];
                edits.Add((calleeSpan.Start, calleeSpan.End, TrueShadowCoordFunction));
            }

            return new RuleResult { Text = ApplyEdits(src, edits), MatchCount = sites.Count };
        }

        // ── R-SHADOW-FRAG ────────────────────────────────────────────

        /// <summary>
        /// カスケードシャドウ有効時にフラグメント側で再計算される
        /// <c>inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);</c>
        /// の引数だけを、実座標を運ぶ新しい補間子（<c>Varyings</c> への新規メンバ）へ
        /// 差し替えます。関数名自体（<c>TransformWorldToShadowCoord</c>）は変えません。
        /// <para>
        /// 新メンバは <c>Varyings.shadowCoord</c> と<b>同じ TEXCOORD 番号を共有</b>します。
        /// 既存メンバのガードは <c>REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR</c>、新メンバの
        /// ガードはその否定 かつ <c>MAIN_LIGHT_CALCULATE_SHADOWS</c>（＝フラグメント側サイトが
        /// 属する分岐そのもの）——同一チェーンの異なる分岐なので証明可能に排他であり、
        /// 補間子の正味増加はどの shader variant でもゼロです。
        /// </para>
        /// <para>
        /// <b>前提</b>: <see cref="ApplyShadowVertRule"/> が先に適用済みであること
        /// （このルールは <see cref="TrueShadowCoordFunction"/> を呼ぶ頂点側サイトを手がかりに
        /// 挿入先を決めます）。
        /// </para>
        /// <para>
        /// <b>このfamilyに限定した前提</b>: Varyings型の頂点関数側ローカル変数名を
        /// <c>output</c>、フラグメント側関数の第1引数名を <c>input</c> と決め打ちにしています
        /// （Lit/LitGBuffer/SimpleLit/SimpleLitGBuffer/Particles*/Terrain*
        /// で共通の慣習であることを Phase 2 で確認済み）。汎用のシンボル解決は行いません。
        /// </para>
        /// </summary>
        internal static RuleResult ApplyShadowFragRule(string src)
        {
            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            if (doc.Malformed)
                return Fail(OmniL10n.Tr(
                    "The island parser reported Malformed ({0}).", string.Join(" / ", doc.Notes)));

            List<AssignStmt> fragSites =
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "TransformWorldToShadowCoord");
            if (fragSites.Count != 1)
                return Fail(OmniL10n.Tr(
                    "There is not exactly one TransformWorldToShadowCoord site ({0}).", fragSites.Count));
            AssignStmt fragSite = fragSites[0];

            List<AssignStmt> vertSites =
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, TrueShadowCoordFunction);
            if (vertSites.Count != 1)
            {
                return Fail(OmniL10n.Tr(
                    "There is not exactly one {0} site ({1}). Apply ApplyShadowVertRule first.",
                    TrueShadowCoordFunction, vertSites.Count));
            }
            AssignStmt vertSite = vertSites[0];
            FunctionDecl vertexFunction = FindEnclosingFunction(doc, vertSite);
            if (vertexFunction == null)
                return Fail(OmniL10n.Tr("Could not find the function containing the vertex-side site."));

            StructDecl varyings = FindStruct(doc, src, "Varyings");
            if (varyings == null)
                return Fail(OmniL10n.Tr("Could not find the Varyings struct."));

            int shadowCoordIndex = -1;
            StructMember shadowCoordMember = null;
            for (int i = 0; i < varyings.Members.Count; i++)
            {
                if (varyings.Members[i] is StructMember { IsMacroMember: false } sm &&
                    SpanIs(src, sm.NameSpan, "shadowCoord"))
                {
                    shadowCoordIndex = i;
                    shadowCoordMember = sm;
                    break;
                }
            }
            if (shadowCoordMember == null || !shadowCoordMember.HasSemantic)
                return Fail(OmniL10n.Tr("Could not find the Varyings.shadowCoord member (with a semantic)."));
            string semanticText = shadowCoordMember.SemanticSpan.Of(src);

            int structEndifOffset = FindNextEndifEnd(varyings.Members, shadowCoordIndex + 1);
            if (structEndifOffset < 0)
                return Fail(OmniL10n.Tr("Could not find the #endif that closes Varyings.shadowCoord."));

            int vertSiteIndex = vertexFunction.Statements.FindIndex(n => ReferenceEquals(n, vertSite));
            int vertEndifOffset = vertSiteIndex < 0
                ? -1
                : FindNextEndifEnd(vertexFunction.Statements, vertSiteIndex + 1);
            if (vertEndifOffset < 0)
                return Fail(OmniL10n.Tr("Could not find the #endif that closes the vertex-side site."));

            if (!HlslIslandParser.TryParseCallExpr(src, fragSite.RhsSpan, out CallExpr call) ||
                call.Args.Count != 1)
                return Fail(OmniL10n.Tr(
                    "Could not re-parse the fragment-side right side as a single-argument call expression."));

            string localGuard = HlslRewriteQueries.DeriveLocalGuardText(fragSite.Region, src);
            const string NewMember = "omniShadowPositionWSTrue";

            var edits = new List<(int Start, int End, string Text)>
            {
                // (a) struct へ新メンバを追加（既存 shadowCoord と同じ TEXCOORD を共有）。
                (structEndifOffset, structEndifOffset,
                    $"\n#if {localGuard}\n    float3 {NewMember} : {semanticText};\n#endif"),
                // (b) 頂点関数で新メンバへ実座標を書き込む。
                (vertEndifOffset, vertEndifOffset,
                    $"\n#if {localGuard}\n    output.{NewMember} = _OmniRadialTrueWS;\n#endif"),
                // (c) フラグメント側の呼び出し引数だけを差し替える（関数名は変えない）。
                (call.Args[0].Start, call.Args[0].End, $"input.{NewMember}"),
            };

            return new RuleResult { Text = ApplyEdits(src, edits), MatchCount = 1 };
        }

        private static int FindNextEndifEnd(List<HlslNode> nodes, int fromIndex)
        {
            for (int i = fromIndex; i < nodes.Count; i++)
                if (nodes[i] is DirectiveSyntaxNode { Kind: HlslDirectiveKind.Endif } endif)
                    return endif.FullSpan.End;
            return -1;
        }

        private static StructDecl FindStruct(HlslDocument doc, string src, string name)
        {
            foreach (HlslNode item in doc.Items)
                if (item is StructDecl sd && SpanIs(src, sd.NameSpan, name))
                    return sd;
            return null;
        }

        private static FunctionDecl FindEnclosingFunction(HlslDocument doc, HlslNode target)
        {
            foreach (HlslNode item in doc.Items)
            {
                if (item is not FunctionDecl fn) continue;
                foreach (HlslNode stmt in fn.Statements)
                    if (ReferenceEquals(stmt, target))
                        return fn;
            }
            return null;
        }

        private static bool SpanIs(string src, TextSpan span, string word) =>
            span.Length == word.Length && string.CompareOrdinal(src, span.Start, word, 0, word.Length) == 0;

        // ── 実座標シャドウ関数の include 挿入 ─────────────────────────

        /// <summary>
        /// <see cref="ShadowSpaceIncludePath"/> への <c>#include</c> を、ファイル先頭の
        /// 「無条件な #include 群」の末尾へ挿入します。
        /// <para>
        /// 挿入位置の決め方: まずファイル中で最初に現れる struct/関数定義がどの
        /// <c>#if</c> 分岐（無ければ null）に属するかを求め、それと<b>同じ</b>分岐に
        /// 属する最後の <c>#include</c> ディレクティブの直後に挿入します。
        /// これにより、<c>LitForwardPass.hlsl</c> のようにファイル全体がヘッダガード
        /// （<c>#ifndef X ... #endif</c>）で包まれている場合はその内側に、
        /// <c>#if LOD_FADE_CROSSFADE</c> のようなより深いネストの中の include には
        /// 影響されずに、実際のコードと同じ層へ挿入できます。
        /// </para>
        /// </summary>
        internal static RuleResult InsertShadowSpaceInclude(string src)
        {
            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            if (doc.Malformed)
                return Fail(OmniL10n.Tr(
                    "The island parser reported Malformed ({0}).", string.Join(" / ", doc.Notes)));

            PreprocBranch targetRegion = null;
            bool foundAnchor = false;
            foreach (HlslNode item in doc.Items)
            {
                if (item is StructDecl or FunctionDecl)
                {
                    targetRegion = item.Region;
                    foundAnchor = true;
                    break;
                }
            }

            if (!foundAnchor)
                return Fail(OmniL10n.Tr("Could not find any struct/function definitions."));

            int insertAt = -1;
            foreach (HlslNode item in doc.Items)
            {
                if (item is StructDecl or FunctionDecl) break;
                if (item is DirectiveSyntaxNode { Kind: HlslDirectiveKind.Include } d &&
                    ReferenceEquals(item.Region, targetRegion))
                {
                    insertAt = d.FullSpan.End;
                }
            }

            if (insertAt < 0)
                return Fail(OmniL10n.Tr(
                    "Could not find a safe insertion point (the end of the #include group at the " +
                    "same layer as the real code)."));

            string includeLine = "\n#include \"" + ShadowSpaceIncludePath + "\"";
            string text = src.Substring(0, insertAt) + includeLine + src.Substring(insertAt);
            return new RuleResult { Text = text, MatchCount = 1 };
        }

        // ── まとめて適用 ────────────────────────────────────────────

        /// <summary>
        /// <see cref="InsertShadowSpaceInclude"/> と <see cref="ApplyShadowVertRule"/> を
        /// この順で適用します（include が無い状態で呼び出し箇所だけ差し替えても、
        /// <c>OmniGetShadowCoordTrue</c> の定義が無くコンパイルできないため、順序が重要です）。
        /// </summary>
        internal static RuleResult ApplyShadowVertRuleWithInclude(string src)
        {
            RuleResult withInclude = InsertShadowSpaceInclude(src);
            if (withInclude.Failed) return withInclude;

            RuleResult withCallSite = ApplyShadowVertRule(withInclude.Text);
            if (withCallSite.Failed) return withCallSite;

            return new RuleResult { Text = withCallSite.Text, MatchCount = withCallSite.MatchCount };
        }

        /// <summary>
        /// <see cref="ApplyShadowVertRuleWithInclude"/> に続けて <see cref="ApplyShadowFragRule"/>
        /// を適用します。この順序が必須です——R-SHADOW-FRAG は
        /// <see cref="TrueShadowCoordFunction"/> を呼ぶ頂点側サイトを手がかりに挿入先を
        /// 決めるため、R-SHADOW-VERT が先に適用済みでなければ動作しません。
        /// これが「影は論理空間で作る」の完全形（カスケード有効時も含めて修正済み）です。
        /// </summary>
        internal static RuleResult ApplyAllShadowSpaceRules(string src)
        {
            RuleResult vert = ApplyShadowVertRuleWithInclude(src);
            if (vert.Failed) return vert;

            RuleResult frag = ApplyShadowFragRule(vert.Text);
            if (frag.Failed) return frag;

            return new RuleResult { Text = frag.Text, MatchCount = vert.MatchCount + frag.MatchCount };
        }

        // ── R-LIGHTING-SPACE ──────────────────────────────────────────

        /// <summary>
        /// URP LitForwardPass のラスタ空間と物理ライティング空間を分離します。
        /// Mapped は positionCS/画面座標だけに残し、PBR/SH/Probe/VertexLighting/Shadow は
        /// 元の物理 world と Logical 基底を参照します。アンカーがURP更新で変わった場合は
        /// 部分的なsidecarを出力せず、失敗として返します。
        /// </summary>
        internal static RuleResult ApplyAllRadialLightingSpaceRules(string src)
        {
            if (string.IsNullOrEmpty(src))
                return Fail(OmniL10n.Tr("The LitForwardPass source is empty."));

            if (src.Contains("#if USE_VERTEX_SHADOW_COORD_INTERPOLATOR", StringComparison.Ordinal) &&
                src.Contains("ShadowCoordInterpolatorAvailable()", StringComparison.Ordinal))
                return ApplyUrp177LitLightingSpaceRules(src);

            // 既に完全な契約へ変換済みなら、そのまま返して冪等性を保証します。
            // 部分的なsidecarを完了済みと誤認しないため、画素物理位置・Logical視線・法線・
            // SH・fragment shadow・fogの全マーカーを揃って確認します。途中生成物は再適用して
            // 欠落を検出し、どのアンカーがURP更新で変わったかをFail Closedで返します。
            if (src.IndexOf("omniPositionWSTrue", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("omniLogicalViewDirectionWS", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS)", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("OmniRadialReconstructLogicalViewDirection(\n        input.omniDepthPositionOS)", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("inputData.positionWS = omniFragmentPositionWSTrue;", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS);", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("inputData.fogCoord = InitializeInputDataFog(float4(omniFragmentPositionWSTrue, 1.0),", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("OmniGetLogicalVertexNormalInputs", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("OUTPUT_SH4(output.omniPositionWSTrue", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("output.omniLogicalViewDirectionWS =", StringComparison.Ordinal) >= 0 &&
                src.IndexOf("output.positionWS = output.omniPositionWSTrue;", StringComparison.Ordinal) >= 0)
            {
                return new RuleResult { Text = src, MatchCount = 0 };
            }

            RuleResult withInclude = InsertShadowSpaceInclude(src);
            if (withInclude.Failed) return withInclude;

            RuleResult withShadowCall = ApplyShadowVertRule(withInclude.Text);
            if (withShadowCall.Failed) return withShadowCall;
            if (withShadowCall.MatchCount != 1)
                return Fail(OmniL10n.Tr(
                    "LitForwardPass must contain exactly one vertex shadow coordinate call (found {0}).",
                    withShadowCall.MatchCount));

            string text = withShadowCall.Text;
            int matches = withShadowCall.MatchCount + withInclude.MatchCount;

            if (!ReplaceExactly(
                    ref text,
                    "float4 positionCS               : SV_POSITION;",
                    "float3 omniPositionWSTrue         : TEXCOORD11;\n" +
                    "    half3 omniLogicalViewDirectionWS : TEXCOORD12;\n\n" +
                    "    float4 positionCS               : SV_POSITION;",
                    "Varyings physical lighting fields",
                    out int count))
                return Fail(OmniL10n.Tr(
                    "Could not find the Varyings.positionCS insertion anchor in LitForwardPass ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "#if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR)\n" +
                    "    inputData.positionWS = input.positionWS;\n" +
                    "#endif",
                    "    float3 omniFragmentPositionWSTrue =\n" +
                    "        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n" +
                    "    inputData.positionWS = omniFragmentPositionWSTrue;",
                    "InitializeInputData per-fragment physical position",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace InitializeInputData.positionWS in LitForwardPass ({0}).", count));
            matches += count;

            if (!ReplaceAllExactly(
                    ref text,
                    "half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);",
                    "half3 viewDirWS = (half3)OmniRadialReconstructLogicalViewDirection(\n" +
                    "        input.omniDepthPositionOS);",
                    "fragment logical view",
                    expectedCount: 2,
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace all fragment logical view directions in LitForwardPass ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "inputData.shadowCoord = input.shadowCoord;",
                    "inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(" +
                    "omniFragmentPositionWSTrue, input.positionCS);",
                    "vertex-interpolated shadow coordinate",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace the vertex-interpolated shadow coordinate in LitForwardPass ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);",
                    "inputData.shadowCoord = OmniGetFragmentShadowCoordTrue(" +
                    "omniFragmentPositionWSTrue, input.positionCS);",
                    "fragment reconstructed physical shadow position",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace the fragment shadow position in LitForwardPass ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactorAndVertexLight.x);",
                    "inputData.fogCoord = InitializeInputDataFog(float4(omniFragmentPositionWSTrue, 1.0), input.fogFactorAndVertexLight.x);",
                    "fragment physical fog position",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace the vertex-light fog position in LitForwardPass ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);",
                    "inputData.fogCoord = InitializeInputDataFog(float4(omniFragmentPositionWSTrue, 1.0), input.fogFactor);",
                    "fragment physical fog position",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace the fragment fog position in LitForwardPass ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);",
                    "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n\n" +
                    "    // Mappedはラスタ専用。物理ライティング用の正本を明示的に保持します。\n" +
                    "    output.omniPositionWSTrue = _OmniRadialTrueWS;\n" +
                    "    output.omniLogicalViewDirectionWS =\n" +
                    "        OmniGetLogicalViewDirection(input.positionOS.xyz);",
                    "LitPassVertex physical fields",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not find the LitPassVertex position-input anchor ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);",
                    "VertexNormalInputs normalInput = OmniGetLogicalVertexNormalInputs(" +
                    "input.normalOS, input.tangentOS);",
                    "LitPassVertex logical normal",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace LitPassVertex normal inputs ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "half3 vertexLight = VertexLighting(vertexInput.positionWS, normalInput.normalWS);",
                    "half3 vertexLight = VertexLighting(" +
                    "output.omniPositionWSTrue, normalInput.normalWS);",
                    "vertex physical lighting position",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace VertexLighting position ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);",
                    "half3 viewDirWS = output.omniLogicalViewDirectionWS;",
                    "vertex logical view",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace LitPassVertex view direction ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "OUTPUT_SH4(vertexInput.positionWS, output.normalWS.xyz, " +
                    "GetWorldSpaceNormalizeViewDir(vertexInput.positionWS),",
                    "OUTPUT_SH4(output.omniPositionWSTrue, output.normalWS.xyz, " +
                    "output.omniLogicalViewDirectionWS,",
                    "SH physical lighting position",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace OUTPUT_SH4 physical inputs ({0}).", count));
            matches += count;

            if (!ReplaceExactly(
                    ref text,
                    "output.positionWS = vertexInput.positionWS;",
                    "output.positionWS = output.omniPositionWSTrue;",
                    "Varyings physical position interpolator",
                    out count))
                return Fail(OmniL10n.Tr(
                    "Could not replace the mapped position interpolator ({0}).", count));
            matches += count;

            return new RuleResult { Text = text, MatchCount = matches };
        }

        // URP 17.7 uses runtime shadow selection and SampleProbeSHVertex. Keep the old Lit
        // rewrite for the previous upstream layout and validate this layout's anchors independently.
        internal const string Urp177ScreenFog = "BlendDistanceFog(color.rgb, input.positionCS)";
        internal const string Urp177PhysicalFog =
            "BlendDistanceFogFromEyeDepth(color.rgb, -TransformWorldToView(inputData.positionWS).z)";

        /// <summary>URP 17.7 の Lit の置き換えの表です。書き換えと、変換済みかどうかの判定の両方に使います。</summary>
        internal static readonly (string Before, string After, int ExpectedCount)[] Urp177LitEdits =
        {
            ("#if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR)\n    inputData.positionWS = input.positionWS;\n#endif",
             "    float3 omniFragmentPositionWSTrue =\n        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);\n    inputData.positionWS = omniFragmentPositionWSTrue;", 1),
            ("GetWorldSpaceNormalizeViewDir(input.positionWS)",
             "(half3)OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS)", 1),
            ("ShadowCoordInterpolatorAvailable() ? input.shadowCoord : TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent())",
             "OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent())", 1),
            ("MainLightShadowsAvailable() ? TransformWorldToShadowCoord(inputData.positionWS, IsSurfaceTypeTransparent())",
             "MainLightShadowsAvailable() ? OmniGetFragmentShadowCoordTrue(omniFragmentPositionWSTrue, input.positionCS, IsSurfaceTypeTransparent())", 1),
            ("    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);",
             "    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);\n    float3 omniPositionWSTrue = _OmniRadialTrueWS;", 1),
            ("GetVertexNormalInputs(input.normalOS, input.tangentOS)",
             "OmniGetLogicalVertexNormalInputs(input.normalOS, input.tangentOS)", 1),
            ("VertexLighting(vertexInput.positionWS, normalInput.normalWS)",
             "VertexLighting(omniPositionWSTrue, normalInput.normalWS)", 1),
            ("GetWorldSpaceNormalizeViewDir(vertexInput.positionWS)",
             "(half3)OmniGetLogicalViewDirection(input.positionOS.xyz)", 1),
            ("SampleProbeSHVertex(vertexInput.positionWS, output.normalWS.xyz, viewDirWS",
             "SampleProbeSHVertex(omniPositionWSTrue, output.normalWS.xyz, viewDirWS", 2),
            ("output.positionWS = vertexInput.positionWS;",
             "output.positionWS = omniPositionWSTrue;", 1),
            ("GetShadowCoord(vertexInput, IsSurfaceTypeTransparent())",
             "OmniGetShadowCoordTrue(vertexInput, IsSurfaceTypeTransparent())", 1),
            // SV_Position belongs to the radial raster. URP fog needs physical eye depth.
            (Urp177ScreenFog, Urp177PhysicalFog, 1),
        };

        internal enum RewriteState { NotApplied, Partial, Complete }

        /// <summary>
        /// 置き換えの表の全項目を数え、変換済み・未変換・途中を見分けます。
        /// 変換の説明でコメントに残した元の行は、数えません。
        /// </summary>
        internal static RewriteState GetRewriteState(
            string src, (string Before, string After, int ExpectedCount)[] edits)
        {
            string code = CodeWithoutCommentsAndSpaces(src);
            bool any = false;
            bool all = code.Contains("#include\"" + ShadowSpaceIncludePath + "\"", StringComparison.Ordinal);
            foreach (var edit in edits)
            {
                string after = CodeWithoutCommentsAndSpaces(edit.After);
                int expected = 0;
                // ほかの項目の置き換え後にも同じ文字が含まれるので、表全体から期待する数を求めます。
                foreach (var other in edits)
                    expected += CountOf(CodeWithoutCommentsAndSpaces(other.After), after) * other.ExpectedCount;
                int found = CountOf(code, after);
                any |= found > 0;
                all &= found == expected;
            }
            return all ? RewriteState.Complete : any ? RewriteState.Partial : RewriteState.NotApplied;
        }

        private static string CodeWithoutCommentsAndSpaces(string text) =>
            System.Text.RegularExpressions.Regex.Replace(text, @"//[^\r\n]*|/\*[\s\S]*?\*/|\s+", string.Empty);

        private static int CountOf(string text, string value)
        {
            int count = 0;
            for (int at = 0; (at = text.IndexOf(value, at, StringComparison.Ordinal)) >= 0; at += value.Length)
                count++;
            return count;
        }

        private static RuleResult ApplyUrp177LitLightingSpaceRules(string src)
        {
            switch (GetRewriteState(src, Urp177LitEdits))
            {
                case RewriteState.Complete:
                    return new RuleResult { Text = src, MatchCount = 0 };
                case RewriteState.Partial:
                    return Fail(OmniL10n.Tr("The URP 17.7 Lit lighting conversion is incomplete."));
            }

            if (src.Contains("InitializeInputDataFog(", StringComparison.Ordinal) ||
                !src.Contains("DistanceFog.hlsl", StringComparison.Ordinal))
                return Fail(OmniL10n.Tr("The URP 17.7 Lit fog contract has changed."));

            RuleResult included = InsertShadowSpaceInclude(src);
            if (included.Failed) return included;
            string text = included.Text;
            int matches = included.MatchCount;
            foreach (var edit in Urp177LitEdits)
            {
                if (!ReplaceAllExactly(ref text, edit.Before, edit.After, "URP 17.7 Lit", edit.ExpectedCount, out int count))
                    return Fail(OmniL10n.Tr("URP 17.7 Lit anchor mismatch ({0}): {1}", count, edit.Before));
                matches += count;
            }
            return new RuleResult { Text = text, MatchCount = matches };
        }

        private static bool ReplaceAllExactly(
            ref string text, string oldValue, string newValue, string label,
            int expectedCount, out int count)
        {
            count = 0;
            int start = 0;
            while ((start = text.IndexOf(oldValue, start, StringComparison.Ordinal)) >= 0)
            {
                start += oldValue.Length;
                count++;
            }

            if (count != expectedCount)
            {
                return false;
            }

            text = text.Replace(oldValue, newValue);
            return true;
        }

        private static bool ReplaceExactly(
            ref string text, string oldValue, string newValue, string label, out int count,
            bool required = true)
        {
            count = 0;
            int start = text.IndexOf(oldValue, StringComparison.Ordinal);
            if (start < 0)
            {
                return !required;
            }

            int next = text.IndexOf(oldValue, start + oldValue.Length, StringComparison.Ordinal);
            if (next >= 0)
            {
                return false;
            }

            text = text.Substring(0, start) + newValue +
                   text.Substring(start + oldValue.Length);
            count = 1;
            return true;
        }
        // ── 小物 ────────────────────────────────────────────────────

        private static RuleResult Fail(string reason) => new() { Failed = true, FailureReason = reason };

        private static string ApplyEdits(string source, List<(int Start, int End, string Text)> edits)
        {
            if (edits.Count == 0) return source;
            edits.Sort((a, b) => b.Start.CompareTo(a.Start));

            var sb = new System.Text.StringBuilder(source.Length + 256);
            sb.Append(source);
            foreach ((int start, int end, string text) in edits)
            {
                sb.Remove(start, end - start);
                sb.Insert(start, text);
            }
            return sb.ToString();
        }
    }
}
