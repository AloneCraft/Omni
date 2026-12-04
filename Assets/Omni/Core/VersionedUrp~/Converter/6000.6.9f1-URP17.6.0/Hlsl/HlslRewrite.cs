using System.Collections.Generic;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// 解析済み HLSL 構文木（<see cref="HlslDocument"/>）に対する、狭い用途の構造的クエリです。
    /// <para>
    /// これは対数レンダリングの影バグ修正における Phase 2（読み取り専用の構造クエリ）の実体です。
    /// まだ何も書き換えません——「同一のマッチング規則が複数のシェーダーfamily
    /// （Lit/SimpleLit/Particles/SpeedTree/Terrain）へ本当に一般化するか」を、
    /// 書き換えのリスクを一切取らずに検証するための土台です。
    /// </para>
    /// </summary>
    internal static class HlslRewriteQueries
    {
        /// <summary>
        /// ドキュメント中の全関数本体を横断し、右辺が <paramref name="calleeName"/> への
        /// 単一の呼び出しになっている代入文を探します。
        /// <para>
        /// <b>左辺のメンバ名では一切絞り込みません。</b>これは実装上の手抜きではなく、
        /// 実際の URP ソースを調べて判明した必然です——たとえば
        /// <c>TerrainDetailLitPasses.hlsl</c> は同じファイル内で頂点側が
        /// <c>output.ShadowCoords</c>（複数形・大文字）、フラグメント側が
        /// <c>inputData.shadowCoord</c>（単数形・小文字）と綴りが割れています。
        /// URPのAPI名（<c>GetShadowCoord</c> / <c>TransformWorldToShadowCoord</c>）は
        /// シェーダーfamilyを跨いで変わらない一方、代入先の変数名は揺れる——
        /// 「複数シェーダーfamilyへ一般化する」とはこの1点に尽きます。
        /// </para>
        /// </summary>
        internal static List<AssignStmt> FindAssignmentsWithCallNamed(
            HlslDocument doc, string src, string calleeName)
        {
            var result = new List<AssignStmt>();
            foreach (HlslNode item in doc.Items)
            {
                if (item is not FunctionDecl fn) continue;
                foreach (HlslNode stmt in fn.Statements)
                {
                    if (stmt is AssignStmt a &&
                        HlslIslandParser.TryParseCallExpr(src, a.RhsSpan, out CallExpr call) &&
                        AccessPathLastPartIs(src, call.Callee, calleeName))
                    {
                        result.Add(a);
                    }
                }
            }
            return result;
        }

        private static bool AccessPathLastPartIs(string src, AccessPath path, string name)
        {
            if (path.Parts.Count == 0) return false;
            TextSpan last = path.Parts[path.Parts.Count - 1];
            return last.Length == name.Length &&
                   string.CompareOrdinal(src, last.Start, name, 0, name.Length) == 0;
        }

        // ── #if 分岐のガード合成 ──────────────────────────────────────

        /// <summary>
        /// 指定した分岐が実際にコンパイルされる条件を、条件式の生テキストを複製して
        /// 合成します。<b>条件は一切評価しません。</b>否定・連言を機械的に組み立てるだけです。
        /// <paramref name="branch"/> が null（無条件）なら <c>"1"</c> を返します。
        /// </summary>
        internal static string DeriveGuardText(PreprocBranch branch, string src)
        {
            if (branch == null) return "1";

            var parts = new List<string>();
            PreprocBranch current = branch;
            while (current != null)
            {
                AppendChainParts(current, src, parts);
                current = current.Owner.ParentBranch;
            }

            // 内側→外側の順で積んだので、読みやすさのためだけに反転する
            // （論理積なので順序は結果の真偽に影響しない）。
            parts.Reverse();
            return parts.Count == 0 ? "1" : string.Join(" && ", parts);
        }

        /// <summary>
        /// <see cref="DeriveGuardText"/> と同じですが、<paramref name="branch"/> が属する
        /// <b>直近1つの #if チェーンだけ</b>を見て、外側（親分岐）へは遡りません。
        /// <para>
        /// 挿入先が既に <paramref name="branch"/> と同じ入れ子の内側（同じ外側条件の下）である
        /// 場合に使います。外側の条件は挿入先でも既に成立しているので合成すると冗長になるだけ
        /// ですが、間違いではありません——単に読みやすさのための省略です。
        /// </para>
        /// </summary>
        internal static string DeriveLocalGuardText(PreprocBranch branch, string src)
        {
            if (branch == null) return "1";

            var parts = new List<string>();
            AppendChainParts(branch, src, parts);
            parts.Reverse();
            return parts.Count == 0 ? "1" : string.Join(" && ", parts);
        }

        private static void AppendChainParts(PreprocBranch current, string src, List<string> parts)
        {
            PreprocRegion region = current.Owner;
            foreach (PreprocBranch sibling in region.Branches)
            {
                if (sibling.Index > current.Index) break;

                string text = ConditionTextOf(sibling, src);
                if (text == null) continue; // #else 自身は条件を持たない

                parts.Add(sibling == current ? "(" + text + ")" : "!(" + text + ")");
            }
        }

        private static string ConditionTextOf(PreprocBranch branch, string src)
        {
            switch (branch.Kind)
            {
                case HlslDirectiveKind.If:
                case HlslDirectiveKind.Elif:
                    return branch.ConditionSpan.Of(src).Trim();
                case HlslDirectiveKind.Ifdef:
                    return "defined(" + branch.ConditionSpan.Of(src).Trim() + ")";
                case HlslDirectiveKind.Ifndef:
                    return "!defined(" + branch.ConditionSpan.Of(src).Trim() + ")";
                default:
                    return null; // Else
            }
        }
    }
}
