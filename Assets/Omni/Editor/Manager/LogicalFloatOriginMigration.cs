using System.Collections.Generic;
using System.Text;
using Omni;
using Omni.Core;
using Omni.Localization;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 旧「Logical Reference Camera」分離パターン（Cinemachineに駆動されない別GameObjectへ
    /// LogicalTransform/LogicalCamera/Focusを逃がす設計）から、新しい設計（実カメラへ
    /// RadialCamera + FloatOriginFocusだけを直接付ける設計）へ、既存シーンを移行する
    /// 一回限りのツールです。
    /// <para>
    /// <b><see cref="LogicalCamera"/>がまだ存在するうちに実行してください。</b>
    /// 削除後に実行すると、このツールが検出すべき対象そのものが失われます。
    /// </para>
    /// <para>
    /// 手順: 全<see cref="LogicalCamera"/>を除去 → Camera/CinemachineBrainを持つGameObjectから
    /// LogicalTransformを除去（論理値が非ゼロならログ） → 正しいFocus所有者
    /// （Camera+CinemachineBrainを一意に持つGameObject）を決定 → そこから
    /// LogicalFloatOriginIgnoreを除去 → 他所にあるFocus/RadialCameraを正しい所有者へ
    /// 移し重複を削除 → 空になった旧参照カメラGameObjectを削除。
    /// </para>
    /// <para>
    /// 対象を一意に決められない場合（CinemachineBrainを持つGameObjectが0個または複数）は
    /// 何も変更せず中止します。実行後は変更内容をHierarchyで確認してから保存してください
    /// （このツールはシーンを自動保存しません）。
    /// </para>
    /// </summary>
    internal static class LogicalFloatOriginMigration
    {
        [MenuItem("Tools/Omni/Validate Logical Float Origin Migration")]
        public static void Validate()
        {
            List<OmniIssue> issues = OmniValidator.ValidateAll();
            List<OmniIssue> relevant = issues.FindAll(issue =>
                issue.Category == IssueCategory.Scene || issue.Category == IssueCategory.Camera);

            if (relevant.Count == 0)
            {
                Debug.Log(OmniL10n.Tr(
                    "[Omni] Logical Float Origin: No configuration requiring migration was found."));
                EditorUtility.DisplayDialog(
                    "Logical Float Origin Migration",
                    OmniL10n.Tr("No configuration requiring migration was found."),
                    "OK");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "[Omni] Logical Float Origin: Found {0} related issue(s).", relevant.Count));
            foreach (OmniIssue issue in relevant)
            {
                sb.AppendLine($"  [{issue.SeverityLabel}] {issue.Description} → {issue.RecommendedFix}");
            }

            Debug.LogWarning(sb.ToString());
            EditorUtility.DisplayDialog(
                "Logical Float Origin Migration",
                OmniL10n.Tr(
                    "Found {0} issue(s). See the Console for details.\n" +
                    "You can migrate with Tools > Omni > Migrate Logical Float Origin.",
                    relevant.Count),
                "OK");
        }

        [MenuItem("Tools/Omni/Migrate Logical Float Origin")]
        public static void Migrate()
        {
            GameObject owner = FindCorrectFocusOwner();
            if (owner == null)
            {
                EditorUtility.DisplayDialog(
                    "Logical Float Origin Migration",
                    OmniL10n.Tr(
                        "Could not find a GameObject with exactly one Camera and CinemachineBrain " +
                        "(found zero or multiple). Migration was aborted because the real camera " +
                        "cannot be determined uniquely. Please clean up the camera configuration " +
                        "manually and run again."),
                    "OK");
                return;
            }

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(OmniL10n.Tr("Omni: Logical Float Origin Migration"));

            int removedLogicalCameras = RemoveAllLogicalCameras();
            int strippedLogicalTransforms = StripLogicalTransformFromCameras();
            bool removedIgnoreFromOwner = RemoveIgnoreIfPresent(owner);

            var moveSources = new List<GameObject>();
            bool movedFocus = ConsolidateFocus(owner, moveSources);
            bool movedRadialCamera = ConsolidateRadialCamera(owner, moveSources);
            int deletedEmptyObjects = DeleteNowEmptyReferenceObjects(moveSources, owner);

            Undo.CollapseUndoOperations(undoGroup);

            int sceneCount = SceneManager.sceneCount;
            for (int i = 0; i < sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                }
            }

            Debug.Log(OmniL10n.Tr(
                "[Omni] Logical Float Origin migration complete. " +
                "LogicalCamera removed: {0}, LogicalTransform removed from cameras: {1}, " +
                "Ignore removed from Focus owner ('{2}'): {3}, " +
                "Focus consolidated: {4}, RadialCamera consolidated: {5}, " +
                "empty reference objects deleted: {6}. " +
                "Review the changes in the Hierarchy and save the scene if everything looks correct " +
                "(this tool does not save the scene automatically).",
                removedLogicalCameras, strippedLogicalTransforms, owner.name, removedIgnoreFromOwner,
                movedFocus, movedRadialCamera, deletedEmptyObjects));
        }

        /// <summary>
        /// 正しいFocus所有者（実カメラ）を決定します。Camera と CinemachineBrain を
        /// 両方持つGameObjectが一意に定まる場合のみ返し、0個または複数なら<c>null</c>です。
        /// </summary>
        private static GameObject FindCorrectFocusOwner()
        {
            Camera[] cameras = Object.FindObjectsByType<Camera>();
            GameObject found = null;
            int matchCount = 0;

            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] == null) continue;
                GameObject go = cameras[i].gameObject;
                if (go.GetComponent<CinemachineBrain>() != null)
                {
                    found = go;
                    matchCount++;
                }
            }

            return matchCount == 1 ? found : null;
        }

        private static int RemoveAllLogicalCameras()
        {
            LogicalCamera[] all = Object.FindObjectsByType<LogicalCamera>();
            int removed = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                Undo.DestroyObjectImmediate(all[i]);
                removed++;
            }

            return removed;
        }

        /// <summary>
        /// Camera または CinemachineBrain を持つGameObjectから LogicalTransform を除去します。
        /// カメラの実Unity位置がそのまま正しい値として使われるため、論理値が非ゼロだった
        /// 場合はその値が失われる旨をログします。
        /// </summary>
        private static int StripLogicalTransformFromCameras()
        {
            LogicalTransform[] all = Object.FindObjectsByType<LogicalTransform>();
            int removed = 0;

            for (int i = 0; i < all.Length; i++)
            {
                LogicalTransform lt = all[i];
                if (lt == null) continue;

                GameObject go = lt.gameObject;
                bool isCameraLike = go.GetComponent<Camera>() != null || go.GetComponent<CinemachineBrain>() != null;
                if (!isCameraLike) continue;

                if (lt.ExactLocalPosition != LogicalVector3.Zero)
                {
                    Debug.LogWarning(
                        OmniL10n.Tr(
                            "[Omni] '{0}'s LogicalTransform had a non-(0,0,0) logical value ({1}). " +
                            "After migration the camera's real Unity position is used as-is, so this " +
                            "logical value will be lost.",
                            go.name, lt.ExactLocalPosition.ToExactString()),
                        go);
                }

                Undo.DestroyObjectImmediate(lt);
                removed++;
            }

            return removed;
        }

        private static bool RemoveIgnoreIfPresent(GameObject owner)
        {
            if (!owner.TryGetComponent<LogicalFloatOriginIgnore>(out LogicalFloatOriginIgnore ignore))
            {
                return false;
            }

            Undo.DestroyObjectImmediate(ignore);
            return true;
        }

        /// <summary>
        /// <paramref name="owner"/>が<see cref="FloatOriginFocus"/>を持つようにします。
        /// 既に持っていれば他所の重複を削除するだけ、無ければ他所から設定ごと移すか
        /// （移す先が無ければ）既定値で新規追加します。移動元は<paramref name="moveSources"/>へ
        /// 記録し、空になったかどうかの後段チェックに使います。
        /// </summary>
        private static bool ConsolidateFocus(GameObject owner, List<GameObject> moveSources)
        {
            bool added = false;
            if (!owner.TryGetComponent<FloatOriginFocus>(out _))
            {
                FloatOriginFocus[] existing = Object.FindObjectsByType<FloatOriginFocus>();
                FloatOriginFocus source = existing.Length > 0 ? existing[0] : null;

                if (source != null)
                {
                    GameObject sourceObject = source.gameObject;
                    ComponentUtility.CopyComponent(source);
                    ComponentUtility.PasteComponentAsNew(owner);
                    Undo.DestroyObjectImmediate(source);
                    moveSources.Add(sourceObject);
                }
                else
                {
                    Undo.AddComponent<FloatOriginFocus>(owner);
                }

                added = true;
            }

            // 移動の有無に関わらず、owner以外に残る重複は不整合の元なので必ず削除します。
            FloatOriginFocus[] all = Object.FindObjectsByType<FloatOriginFocus>();
            for (int i = 0; i < all.Length; i++)
            {
                FloatOriginFocus focus = all[i];
                if (focus == null || focus.gameObject == owner) continue;

                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[Omni] Removed a duplicate FloatOriginFocus from '{0}'.", focus.gameObject.name),
                    focus.gameObject);
                moveSources.Add(focus.gameObject);
                Undo.DestroyObjectImmediate(focus);
            }

            return added;
        }

        /// <summary>
        /// <paramref name="owner"/>が<see cref="RadialCamera"/>を持つようにします。
        /// 既に持っていれば何もせず、無ければ他所から設定ごと移すか
        /// （移す先が無ければ）既定値で新規追加します。
        /// </summary>
        private static bool ConsolidateRadialCamera(GameObject owner, List<GameObject> moveSources)
        {
            if (owner.TryGetComponent<RadialCamera>(out _))
            {
                return false;
            }

            RadialCamera[] all = Object.FindObjectsByType<RadialCamera>();
            RadialCamera source = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].gameObject != owner)
                {
                    source = all[i];
                    break;
                }
            }

            if (source != null)
            {
                GameObject sourceObject = source.gameObject;
                ComponentUtility.CopyComponent(source);
                ComponentUtility.PasteComponentAsNew(owner);
                Undo.DestroyObjectImmediate(source);
                moveSources.Add(sourceObject);
            }
            else
            {
                Undo.AddComponent<RadialCamera>(owner);
            }

            return true;
        }

        /// <summary>
        /// 設定の移動元だったGameObjectのうち、結果的に実質空（無効化されたCamera以外に
        /// 意味のあるコンポーネントが残っていない・子も無い）になったものを削除します。
        /// 判定を保守的にしているのは、無関係なGameObjectを誤って消さないためです。
        /// </summary>
        private static int DeleteNowEmptyReferenceObjects(List<GameObject> moveSources, GameObject owner)
        {
            var seen = new HashSet<GameObject>();
            int deleted = 0;

            foreach (GameObject go in moveSources)
            {
                if (go == null || go == owner || !seen.Add(go))
                {
                    continue;
                }

                if (!IsNowEmptyReferenceObject(go))
                {
                    continue;
                }

                Debug.Log(OmniL10n.Tr("[Omni] Deleted the now-empty reference object '{0}'.", go.name), go);
                Undo.DestroyObjectImmediate(go);
                deleted++;
            }

            return deleted;
        }

        private static bool IsNowEmptyReferenceObject(GameObject go)
        {
            if (go.transform.childCount > 0)
            {
                return false;
            }

            Component[] components = go.GetComponents<Component>();
            for (int i = 0; i < components.Length; i++)
            {
                Component c = components[i];
                if (c == null || c is Transform)
                {
                    continue;
                }

                if (c is Camera camera && !camera.enabled)
                {
                    continue;
                }

                return false;
            }

            return true;
        }
    }
}
