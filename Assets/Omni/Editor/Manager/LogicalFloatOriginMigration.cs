using System.Collections.Generic;
using System.Text;
using Omni;
using ScaleSpace;
using Unity.Cinemachine;
using Unity.Mathematics;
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
    /// RadialCamera + LogicalFloatOriginFocusだけを直接付ける設計）へ、既存シーンを移行する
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
                Debug.Log("[Omni] Logical Float Origin: 移行が必要な構成は見つかりませんでした。");
                EditorUtility.DisplayDialog(
                    "Logical Float Origin Migration",
                    "移行が必要な構成は見つかりませんでした。",
                    "OK");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"[Omni] Logical Float Origin: {relevant.Count}件の関連する問題が見つかりました。");
            foreach (OmniIssue issue in relevant)
            {
                sb.AppendLine($"  [{issue.SeverityLabel}] {issue.Description} → {issue.RecommendedFix}");
            }

            Debug.LogWarning(sb.ToString());
            EditorUtility.DisplayDialog(
                "Logical Float Origin Migration",
                $"{relevant.Count}件の問題が見つかりました。詳細はコンソールを確認してください。\n" +
                "Tools > Omni > Migrate Logical Float Origin で移行できます。",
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
                    "Camera と CinemachineBrain を一意に持つ GameObject が見つかりませんでした" +
                    "（0個または複数）。実カメラを一意に決められないため、移行を中止しました。" +
                    "手動でカメラ構成を整理してから再実行してください。",
                    "OK");
                return;
            }

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Omni: Logical Float Origin 移行");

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

            Debug.Log(
                "[Omni] Logical Float Origin 移行が完了しました。" +
                $"LogicalCamera除去: {removedLogicalCameras}件、" +
                $"カメラからのLogicalTransform除去: {strippedLogicalTransforms}件、" +
                $"Focus所有者('{owner.name}')からIgnore除去: {removedIgnoreFromOwner}、" +
                $"Focus統合: {movedFocus}、RadialCamera統合: {movedRadialCamera}、" +
                $"空になった参照オブジェクトの削除: {deletedEmptyObjects}件。" +
                "変更内容をHierarchyで確認し、問題なければシーンを保存してください" +
                "（このツールはシーンを自動保存しません）。");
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

                if (math.any(lt.LogicalLocalPosition != double3.zero))
                {
                    Debug.LogWarning(
                        $"[Omni] '{go.name}' の LogicalTransform は論理値が(0,0,0)ではありませんでした" +
                        $"（{lt.LogicalLocalPosition}）。移行後はカメラの実Unity位置がそのまま使われるため、" +
                        "この論理値は失われます。",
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
        /// <paramref name="owner"/>が<see cref="LogicalFloatOriginFocus"/>を持つようにします。
        /// 既に持っていれば他所の重複を削除するだけ、無ければ他所から設定ごと移すか
        /// （移す先が無ければ）既定値で新規追加します。移動元は<paramref name="moveSources"/>へ
        /// 記録し、空になったかどうかの後段チェックに使います。
        /// </summary>
        private static bool ConsolidateFocus(GameObject owner, List<GameObject> moveSources)
        {
            bool added = false;
            if (!owner.TryGetComponent<LogicalFloatOriginFocus>(out _))
            {
                LogicalFloatOriginFocus[] existing = Object.FindObjectsByType<LogicalFloatOriginFocus>();
                LogicalFloatOriginFocus source = existing.Length > 0 ? existing[0] : null;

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
                    Undo.AddComponent<LogicalFloatOriginFocus>(owner);
                }

                added = true;
            }

            // 移動の有無に関わらず、owner以外に残る重複は不整合の元なので必ず削除します。
            LogicalFloatOriginFocus[] all = Object.FindObjectsByType<LogicalFloatOriginFocus>();
            for (int i = 0; i < all.Length; i++)
            {
                LogicalFloatOriginFocus focus = all[i];
                if (focus == null || focus.gameObject == owner) continue;

                Debug.LogWarning(
                    $"[Omni] 重複した LogicalFloatOriginFocus を '{focus.gameObject.name}' から削除しました。",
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

                Debug.Log($"[Omni] 空になった参照用オブジェクト '{go.name}' を削除しました。", go);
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
