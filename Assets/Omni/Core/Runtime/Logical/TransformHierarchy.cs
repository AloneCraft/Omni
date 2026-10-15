using Omni;
using Omni.Localization;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni", sourceAssembly: null, sourceClassName: "LogicalTransformHierarchy")]
    /// <summary>
    /// <see cref="Omni.Logical.Transform"/> の階層規則を判定します。Runtime と Editor の両方から
    /// 同じ判定を使うため、規則の定義をここ 1 か所に集約しています。
    ///
    /// <para><b>規則</b>: LogicalTransform に LogicalTransform の祖先がある場合、
    /// それは<b>直接の親</b>でなければなりません。</para>
    ///
    /// <code>
    /// LogicalTransform                                 ○
    /// LogicalTransform → transform                     ○
    /// LogicalTransform → transform → transform         ○
    /// LogicalTransform → LogicalTransform               ○（直接の親子）
    /// LogicalTransform → transform → LogicalTransform  ×（中間に素の Transform）
    /// </code>
    ///
    /// <para><b>なぜ禁止するのか</b>:
    /// <see cref="Omni.Logical.Transform"/> は祖先を遡って最初に見つかった LogicalTransform を
    /// 論理親として合成します。そのため間に素の Transform が挟まると、
    /// <b>その Transform のローカル変換が論理合成から抜け落ちます</b>。
    /// 一方 Unity の階層はそれを実際に適用するため、<b>論理値と描画位置がズレます</b>。
    /// 正常な操作では発生しませんが、外部生成データや旧シーンの取り込みで混入し得るため、
    /// 黙って壊れた絵を出さないよう明示的に検出します。</para>
    /// </summary>
    public static class TransformHierarchy
    {
        /// <summary>
        /// この <see cref="Omni.Logical.Transform"/> の階層が規則を満たすかを判定します。
        /// </summary>
        /// <param name="logicalTransform">判定対象。null の場合は true（対象なし）。</param>
        /// <param name="offendingAncestor">
        /// 違反時、直接の親ではない位置にある祖先の <see cref="Omni.Logical.Transform"/>。
        /// </param>
        /// <returns>規則を満たす場合は true。</returns>
        public static bool IsValid(Omni.Logical.Transform logicalTransform, out Omni.Logical.Transform offendingAncestor)
        {
            offendingAncestor = null;
            if (logicalTransform == null)
            {
                return true;
            }

            global::UnityEngine.Transform parent = logicalTransform.transform.parent;
            if (parent == null)
            {
                return true; // ルート。祖先が無いので常に正しい。
            }

            // 直接の親が LogicalTransform なら、そこで合成が閉じるので正しい。
            if (parent.TryGetComponent(out Omni.Logical.Transform _))
            {
                return true;
            }

            // 直接の親が素の Transform の場合、さらに上に LogicalTransform があってはいけない。
            // （間の素の Transform のローカル変換が論理合成から抜け落ちるため）
            for (global::UnityEngine.Transform t = parent.parent; t != null; t = t.parent)
            {
                if (t.TryGetComponent(out Omni.Logical.Transform ancestor))
                {
                    offendingAncestor = ancestor;
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// この <see cref="Omni.Logical.Transform"/> が論理合成の起点（論理ルート）かを判定します。
        ///
        /// <para>
        /// 上の規則により、祖先に <see cref="Omni.Logical.Transform"/> があるならそれは必ず直接の親です。
        /// よって「直接の親が LogicalTransform でない」ことがそのまま論理ルートの定義になり、
        /// 祖先を遡らずに O(1) で判定できます。
        /// </para>
        ///
        /// <para>
        /// 禁止配置（間に素の Transform が挟まる）の場合も true を返します。そのとき
        /// <c>LogicalTransform.GetLogicalParent()</c> は合成を打ち切って null を返すため、
        /// 当人が自分で絶対姿勢を書くしかなく、起点として扱うのが正しいためです。
        /// この一致は意図的です。
        /// </para>
        /// <para>
        /// <b>現在このメソッドの呼び出し元はありません。</b>階層規則はLogical座標合成の基礎概念であり、
        /// 将来の階層検証・ツールから使用できるため、公開 API として残しています。
        /// </para>
        /// </summary>
        /// <param name="logicalTransform">判定対象。null の場合は false（対象なし）。</param>
        /// <returns>論理ルートであれば true。</returns>
        public static bool IsRoot(Omni.Logical.Transform logicalTransform)
        {
            if (logicalTransform == null)
            {
                return false;
            }

            global::UnityEngine.Transform parent = logicalTransform.transform.parent;
            return parent == null || !parent.TryGetComponent(out Omni.Logical.Transform _);
        }

        /// <summary>
        /// 違反内容を人間向けの文章で返します。ログ・Inspector・ダイアログで共用します。
        /// </summary>
        /// <param name="logicalTransform">違反している対象。</param>
        /// <param name="offendingAncestor">直接の親ではない祖先。</param>
        /// <returns>説明文。</returns>
        public static string DescribeViolation(
            Omni.Logical.Transform logicalTransform,
            Omni.Logical.Transform offendingAncestor)
        {
            string self = logicalTransform != null ? logicalTransform.name : OmniL10n.Tr("(unknown)");
            string ancestor = offendingAncestor != null ? offendingAncestor.name : OmniL10n.Tr("(unknown)");

            return OmniL10n.Tr(
                "LogicalTransform's hierarchy is invalid: a plain Transform sits between \"{0}\" and its " +
                "ancestor LogicalTransform \"{1}\".\n" +
                "The local transform of the Transform(s) in between drops out of the logical composition, " +
                "so the logical value and the render position drift apart.\n" +
                "Fix: make \"{0}\" a direct child of \"{1}\", or attach LogicalTransform to the " +
                "Transform(s) in between as well.",
                self, ancestor);
        }
    }
}
