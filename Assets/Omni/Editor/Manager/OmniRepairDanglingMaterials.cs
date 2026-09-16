using System.Collections.Generic;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// シーン内の壊れたマテリアル参照（PrefabInstanceのオーバーライドが実体の無いGUIDを
    /// 指しているケース）を、プレハブ本来のデフォルトマテリアルへ安全に戻します。
    /// <para>
    /// 2026-08-01、<c>Assets/OmniUserData/Generated/</c> を削除して再生成した際にGUIDが変わり、
    /// TerminalScene.unity の "Center Floor Trim" 等、約20オブジェクト・約120箇所の
    /// マテリアル参照が永久にダングリングした事故の復旧手段として用意した。
    /// </para>
    /// <para>
    /// <see cref="PrefabUtility.RevertPropertyOverride"/> は使いません。多段ネストした
    /// プレハブ（内側のプレハブ自身の既定値と外側のプレハブインスタンス側のオーバーライドが
    /// 別々の階層に記録されている場合）では、処理対象ではない兄弟インスタンスのスロットを
    /// 巻き添えで空にすることが実際に確認されています（詳細は
    /// <see cref="RadialSceneMaterialState.Revert"/> 直下のコメント参照）。同じ理由で
    /// 本クラスも <see cref="PrefabUtility.GetCorrespondingObjectFromSource"/> でプレハブ側の
    /// 実効デフォルト値を読み、<see cref="Renderer.sharedMaterials"/> への通常の配列代入で
    /// 書き戻します。
    /// </para>
    /// </summary>
    public static class OmniRepairDanglingMaterials
    {
        public static void Run()
        {
            (int repaired, int skipped) = RepairAll();
            Debug.Log($"[OmniRepairDanglingMaterials] 修復: {repaired}件, 失敗/対象外: {skipped}件");
            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }

        /// <summary>
        /// 現在開いているシーンに対して修復を実行します。バッチドライバー等、
        /// 複数シーンを連続処理する呼び出し元向けに <see cref="EditorApplication.Exit"/> を
        /// 呼ばない形で公開しています。
        /// </summary>
        public static (int repaired, int skipped) RepairAll()
        {
            List<OmniIssue> issues = OmniValidator.ValidateAll();
            int repaired = 0;
            int skipped = 0;

            foreach (OmniIssue issue in issues)
            {
                if (issue.Category != IssueCategory.Material || !issue.IsFixable)
                    continue;

                Object target = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(issue.TargetObjectId);
                if (target is not Renderer renderer || renderer == null)
                {
                    skipped++;
                    continue;
                }

                if (RepairRenderer(renderer))
                    repaired++;
                else
                    skipped++;
            }

            if (repaired > 0)
            {
                EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            }

            return (repaired, skipped);
        }

        /// <summary>
        /// 指定 Renderer の sharedMaterials のうち、壊れている（fake-null）スロットだけを
        /// プレハブ側の実効デフォルト値へ直接書き戻します。1件でも直せれば true を返します。
        /// <para>
        /// <see cref="RadialSceneMaterialState.FindBrokenPrefabMaterialSlots"/> と同じ判定
        /// （インスタンス側が null かつプレハブ側が non-null）を使い、<see cref="Renderer.sharedMaterials"/>
        /// への通常の配列代入で書き戻します。クラス doc に書いた理由により
        /// <see cref="PrefabUtility.RevertPropertyOverride"/> は使いません。
        /// </para>
        /// </summary>
        private static bool RepairRenderer(Renderer renderer)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(renderer.gameObject))
                return false;

            var source = PrefabUtility.GetCorrespondingObjectFromSource(renderer) as Renderer;
            if (source == null)
                return false;

            Material[] mine = renderer.sharedMaterials;
            Material[] theirs = source.sharedMaterials;
            if (mine == null || theirs == null)
                return false;

            Material[] restored = null;
            int count = Mathf.Min(mine.Length, theirs.Length);
            for (int i = 0; i < count; i++)
            {
                if (mine[i] != null)
                    continue; // 壊れていない（正常な値、または元々未設定）

                if (theirs[i] == null)
                    continue; // プレハブ側も元々未設定＝壊れていない

                restored ??= (Material[])mine.Clone();
                restored[i] = theirs[i];
            }

            if (restored == null)
                return false;

            Undo.RecordObject(renderer, OmniL10n.Tr("Omni: Repair Dangling Material References"));
            renderer.sharedMaterials = restored;
            EditorUtility.SetDirty(renderer);
            return true;
        }
    }
}
