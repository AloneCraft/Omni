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

        private const string ShadowSpaceIncludePath = "Assets/Omni/Runtime/Sharders/RadialShadowSpace.hlsl";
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
