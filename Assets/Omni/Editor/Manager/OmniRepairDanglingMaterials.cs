using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// シーン内の壊れたマテリアル参照（PrefabInstanceのオーバーライドが実体の無いGUIDを
    /// 指しているケース）を、そのオーバーライドだけを取り消してプレハブ本来のデフォルト
    /// マテリアルへ安全に戻します。
    /// <para>
    /// 2026-08-01、<c>Assets/Omni/Generated/</c> を削除して再生成した際にGUIDが変わり、
    /// TerminalScene.unity の "Center Floor Trim" 等、約20オブジェクト・約120箇所の
    /// マテリアル参照が永久にダングリングした事故の復旧手段として用意した。
    /// GUIDの中身を推測する必要が無く、Unity標準の
    /// <see cref="PrefabUtility.RevertPropertyOverride"/> を使うため安全。
    /// </para>
    /// </summary>
    public static class OmniRepairDanglingMaterials
    {
        [MenuItem("Tools/Omni/Repair Dangling Materials")]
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
        /// 指定 Renderer の m_Materials 配列要素のうち、壊れている（fake-null）スロットの
        /// オーバーライドを取り消します。1件でも取り消せれば true を返します。
        /// </summary>
        private static bool RepairRenderer(Renderer renderer)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(renderer.gameObject))
                return false;

            var serialized = new SerializedObject(renderer);
            SerializedProperty materials = serialized.FindProperty("m_Materials");
            if (materials == null || !materials.isArray)
                return false;

            bool anyReverted = false;
            for (int i = 0; i < materials.arraySize; i++)
            {
                SerializedProperty element = materials.GetArrayElementAtIndex(i);
                if (element.objectReferenceValue != null)
                    continue; // 壊れていない（正常な値、または元々未設定）

                if (!element.prefabOverride)
                    continue; // オーバーライドが無い＝そもそもプレハブ側で未設定

                PrefabUtility.RevertPropertyOverride(element, InteractionMode.AutomatedAction);
                anyReverted = true;
            }

            return anyReverted;
        }
    }
}
