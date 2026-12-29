using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// 編集中の Scene の VFX を、対数用の写しへ替えて表示します。Scene と Prefab のファイルには、必ず元の VFX を書きます。
    /// <para>
    /// ファイルに写しを書かないのは、写しの置き場所（<c>Assets/Radial</c>）が git の対象外で、別の PC では参照が切れるためです。
    /// そのために、次の決まりを守ります。
    /// ・Scene の保存の直前に元へ戻し、保存の後にまた替えます。
    /// ・替えたことで Prefab の実体に増えた上書きは、元へ戻すときに取り消します。替える前からあった上書きと、利用者が変えた値は残します。
    /// ・Prefab の保存や、部品の値の貼り付けで入った写しは、<see cref="OmniVfxCopyReferences"/> が元の VFX へ戻します。
    /// </para>
    /// <para>
    /// 替えるのは、写しがあり、<see cref="OmniVfxCopyState.Current"/> のものだけです。Undo には記録せず、Scene を未保存にもしません。
    /// Prefab や部品の欄に、利用者が自分で写しを指定したもの（Addressables など）には触りません。
    /// </para>
    /// </summary>
    internal static class OmniVfxCopySwitch
    {
        private const string OverriddenKey = "Omni.VfxCopySwitch.Overridden";
        private const string PendingKey = "Omni.VfxCopySwitch.Pending";
        private const string CopyIdsKey = "Omni.VfxCopySwitch.CopyIds";
        private static readonly string[] s_RendererProperties =
        {
            "m_CastShadows", "m_ReceiveShadows", "m_MotionVectors", "m_LightProbeUsage", "m_ReflectionProbeUsage",
        };
        // 元の VFX のパス → 写し（使えないものは null）。VFX などの取り込みで捨てます。
        private static readonly Dictionary<string, VisualEffectAsset> s_Copies = new Dictionary<string, VisualEffectAsset>(StringComparer.Ordinal);
        // 写しのパス → 元の VFX のパス（分からなければ空）。
        private static readonly Dictionary<string, string> s_Sources = new Dictionary<string, string>(StringComparer.Ordinal);
        // Omni が写しへ替えた部品と、元の VFX のパスです。写しを自分で指定した Prefab の実体と区別します。
        private static readonly Dictionary<VisualEffect, string> s_Switched = new Dictionary<VisualEffect, string>();
        // 保存のために元へ戻した Scene です。
        private static readonly HashSet<Scene> s_Saving = new HashSet<Scene>();
        // 元の VFX を読めず、写しのまま保存する Scene です。
        private static readonly HashSet<Scene> s_KeptCopies = new HashSet<Scene>();
        private static readonly HashSet<string> s_PendingPrefabs = new HashSet<string>(StringComparer.Ordinal);
        // 写しを作るよう頼んだ VFX です。同じ VFX を何度も頼まないよう、VFX が変わるまで覚えます。
        private static readonly HashSet<string> s_Requested = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_WarnedCopies = new HashSet<string>(StringComparer.Ordinal);
        // 「まだ検査していない」写しの、元の VFX のパスです。同じ VFX を使う部品の数だけ調べ直さないよう、1 回の処理の間だけ覚えます。
        private static readonly HashSet<string> s_Unverified = new HashSet<string>(StringComparer.Ordinal);
        private static bool s_RemembersUnverified;
        private static bool? s_HasCopies;
        private static bool s_Scheduled;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            EditorSceneManager.sceneOpened += (scene, mode) =>
            {
                // 開いただけでは元の VFX のままです。カメラへ RadialCamera を付ける処理が後のこともあるので、落ち着いた後にも行います。
                if (ShowsLogarithmic()) ApplyLoadedScenes();
                Schedule();
            };
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorSceneManager.sceneClosed += scene => Schedule();
            EditorApplication.hierarchyChanged += Schedule;
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode) Schedule();
            };
            Undo.undoRedoPerformed += Schedule;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
            UnityEditor.Editor.finishedDefaultHeaderGUI += DrawHeader;
            Schedule();
        }

        /// <summary>
        /// 読み込み済みの Scene の VFX を、写しへ替えます。替えた数を返します。使えなくなった写しは、元の VFX へ戻します（数に入れます）。
        /// </summary>
        internal static int ApplyLoadedScenes() => Application.isPlaying ? 0 : Switch(null, true);

        /// <summary>読み込み済みの Scene の VFX を、元へ戻します。戻した数を返します。</summary>
        internal static int RestoreLoadedScenes()
        {
            if (Application.isPlaying) return 0;
            s_Saving.Clear();
            return Switch(null, false);
        }

        /// <summary>プロジェクトに VFX の写しが 1 つでもあるか。無ければ、どの処理も何もしません。</summary>
        internal static bool HasCopies => s_HasCopies ??= OmniVfxCopyLedger.EnumerateVfxCopies().Count > 0;

        /// <summary>元の VFX に対応する、今の版の検査ずみの写しを返します。</summary>
        internal static bool TryGetCurrentCopy(string sourcePath, out VisualEffectAsset copy)
        {
            if (s_Copies.TryGetValue(sourcePath, out copy)) return copy != null;
            if (s_Unverified.Contains(sourcePath)) return false;
            if (!RadialVfxUsage.IsVfxPath(sourcePath) || OmniVfxCopyLedger.IsCopyPath(sourcePath)) return false;
            string copyPath = OmniVfxCopyLedger.GetCopyPath(sourcePath);
            if (!File.Exists(OmniVfxCopyLedger.IoPath(copyPath))) return false;
            OmniVfxCopyState state = OmniVfxCopyBuilder.Evaluate(sourcePath, out _);
            // 検査は取り込みを伴わずに終わることがあるので、「まだ検査していない」は、処理が終わったら忘れます。
            if (state == OmniVfxCopyState.Unverified)
            {
                if (s_RemembersUnverified) s_Unverified.Add(sourcePath);
                return false;
            }

            copy = state == OmniVfxCopyState.Current ? AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(copyPath) : null;
            s_Copies[sourcePath] = copy;
            return copy != null;
        }

        /// <summary>写しのパスから、元の VFX のパスを返します。写しでなければ false です。</summary>
        internal static bool TryGetSourcePath(string copyPath, out string sourcePath)
        {
            sourcePath = null;
            if (!RadialVfxUsage.IsVfxPath(copyPath) || !OmniVfxCopyLedger.IsCopyPath(copyPath)) return false;
            if (!s_Sources.TryGetValue(copyPath, out sourcePath))
            {
                sourcePath = OmniVfxCopyLedger.TryReadStamp(copyPath, out OmniVfxCopyLedger.Stamp stamp)
                    ? OmniVfxCopyLedger.FindSource(stamp)
                    : null;
                s_Sources.Add(copyPath, sourcePath);
            }

            return !string.IsNullOrEmpty(sourcePath);
        }

        /// <summary>今の表示が対数か。有効な RadialCamera が 1 つでもあれば対数とみなします。</summary>
        private static bool ShowsLogarithmic()
        {
            foreach (RadialCamera camera in UnityEngine.Object.FindObjectsByType<RadialCamera>(FindObjectsInactive.Include))
            {
                if (camera.enabled && IsEditedScene(camera.gameObject.scene)) return true;
            }

            return false;
        }

        private static bool IsEditedScene(Scene scene) =>
            scene.IsValid() && scene.isLoaded && !EditorSceneManager.IsPreviewScene(scene);

        /// <summary><paramref name="only"/> が null なら、読み込み済みの全部の Scene を替えます。</summary>
        private static int Switch(Scene? only, bool toCopy)
        {
            Dictionary<string, string> copyIds = LoadCopyIds();
            if (!HasCopies && s_Switched.Count == 0 && copyIds.Count == 0) return 0;
            HashSet<string> overridden = LoadSet(OverriddenKey), pending = LoadSet(PendingKey);
            int copyIdCount = copyIds.Count, changed = 0;
            var restored = new List<VisualEffect>();
            foreach (VisualEffect effect in UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include))
            {
                Scene scene = effect.gameObject.scene;
                if (!IsEditedScene(scene) || (only.HasValue && scene != only.Value)) continue;
                VisualEffectAsset asset = effect.visualEffectAsset;
                string path = asset == null ? string.Empty : AssetDatabase.GetAssetPath(asset), sourcePath;
                if (asset == null)
                {
                    // 表示中に写しが消されると、参照が切れます。そのまま保存しないよう、替えたときの元へ戻します。
                    if (!TryGetMissing(effect, copyIds, out sourcePath)) continue;
                }
                else if (!TryGetSourcePath(path, out sourcePath))
                {
                    if (OmniVfxCopyLedger.IsCopyPath(path))
                    {
                        if (!toCopy && !InheritsAsset(effect)) KeepCopy(effect, scene, path);
                        continue;
                    }

                    if (!toCopy || !TryGetCurrentCopy(path, out VisualEffectAsset copy)) continue;
                    RememberOverrides(effect, overridden, pending);
                    OmniVfxCopyTable.Assign(effect, copy);
                    s_Switched[effect] = path;
                    copyIds[GetId(copy.GetEntityId())] = path;
                    changed++;
                    continue;
                }

                // Prefab に写しが指定されていて、それを受け継いだだけのものです。替えると、余計な上書きになります。
                if (asset != null && InheritsAsset(effect)) continue;
                if (toCopy && TryGetCurrentCopy(sourcePath, out VisualEffectAsset current))
                {
                    // スクリプトの再読み込みや Play の後です。もう写しなので、覚え直すだけです。
                    s_Switched[effect] = sourcePath;
                    copyIds[GetId(current.GetEntityId())] = sourcePath;
                    if (current == asset) continue;
                    OmniVfxCopyTable.Assign(effect, current);
                    changed++;
                    continue;
                }

                VisualEffectAsset source = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(sourcePath);
                if (source == null)
                {
                    KeepCopy(effect, scene, path);
                    continue;
                }

                OmniVfxCopyTable.Assign(effect, source);
                restored.Add(effect);
                s_Switched.Remove(effect);
                changed++;
            }

            // 上書きの取り消しは、全部の VFX を元へ戻し終えてから行います。途中で失敗しても、写しがファイルに残らないようにするためです。
            RevertAddedOverrides(restored, overridden, pending);
            SaveSet(OverriddenKey, overridden);
            SaveSet(PendingKey, pending);
            if (copyIds.Count != copyIdCount) SaveCopyIds(copyIds);
            return changed;
        }

        // 元の VFX を読めないので、写しのまま残します。保存したファイルは、Scene を閉じた後に直します。
        private static void KeepCopy(VisualEffect effect, Scene scene, string path)
        {
            s_KeptCopies.Add(scene);
            if (s_WarnedCopies.Add(path))
                Debug.LogWarning("[Omni VFX] " + OmniL10n.Tr(
                    "The original VFX of the logarithmic copy {0} cannot be loaded, so the scene keeps the copy.", path), effect);
        }

        /// <summary>
        /// 部品の写しが消えて参照が切れているとき、元の VFX のパスを返します。スクリプトを再読み込みした後も、消えた写しの番号から分かります。
        /// </summary>
        private static bool TryGetMissing(VisualEffect effect, Dictionary<string, string> copyIds, out string sourcePath)
        {
            sourcePath = null;
            EntityId missing;
            using (var serialized = new SerializedObject(effect)) missing = serialized.FindProperty("m_Asset").objectReferenceEntityIdValue;
            // 利用者が空にしたものは、番号がありません。
            return missing != EntityId.None &&
                (s_Switched.TryGetValue(effect, out sourcePath) || copyIds.TryGetValue(GetId(missing), out sourcePath));
        }

        private static string GetId(EntityId id) => EntityId.ToULong(id).ToString(CultureInfo.InvariantCulture);

        // 写しの番号 → 元の VFX のパス。番号は Editor を閉じるまで変わりません。
        private static Dictionary<string, string> LoadCopyIds()
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string item in LoadSet(CopyIdsKey))
            {
                int separator = item.IndexOf(':');
                result[item.Substring(0, separator)] = item.Substring(separator + 1);
            }

            return result;
        }

        private static void SaveCopyIds(Dictionary<string, string> copyIds)
        {
            var items = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> item in copyIds) items.Add(item.Key + ":" + item.Value);
            SaveSet(CopyIdsKey, items);
        }

        /// <summary>Prefab の実体で、VFX の欄が Prefab と同じか。</summary>
        internal static bool InheritsAsset(VisualEffect effect)
        {
            VisualEffect parent = PrefabUtility.GetCorrespondingObjectFromSource(effect);
            return parent != null && parent.visualEffectAsset == effect.visualEffectAsset;
        }

        private static HashSet<string> LoadSet(string key) => new HashSet<string>(
            SessionState.GetString(key, string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

        private static void SaveSet(string key, HashSet<string> values)
        {
            string text = string.Join("|", values);
            if (text != SessionState.GetString(key, string.Empty)) SessionState.SetString(key, text);
        }

        /// <summary>
        /// 資産を替えると値や上書きが変わるおそれのある欄です。Prefab の実体でなければ空です。
        /// </summary>
        private static IEnumerable<KeyValuePair<string, SerializedProperty>> EnumerateSlots(VisualEffect effect)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(effect)) yield break;
            using (var serialized = new SerializedObject(effect))
                yield return Slot(effect, serialized.FindProperty("m_Asset"));
            if (!effect.TryGetComponent(out Renderer renderer)) yield break;
            using (var serialized = new SerializedObject(renderer))
            {
                foreach (string name in s_RendererProperties)
                {
                    // 1 つ前の欄の上書きを取り消した後の値を読みます。
                    serialized.Update();
                    SerializedProperty property = serialized.FindProperty(name);
                    if (property != null) yield return Slot(renderer, property);
                }
            }
        }

        // まだ保存していない部品は GlobalObjectId を持たないので、Editor を閉じるまで変わらない番号を使います。
        private static KeyValuePair<string, SerializedProperty> Slot(UnityEngine.Object target, SerializedProperty property)
        {
            GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(target);
            string key = id.identifierType == 0 || (id.targetObjectId == 0 && id.targetPrefabId == 0)
                ? "entity:" + EntityId.ToULong(target.GetEntityId())
                : id.ToString();
            return new KeyValuePair<string, SerializedProperty>(key + "/" + property.propertyPath, property);
        }

        /// <summary>替える前からあった上書きを覚えます。</summary>
        private static void RememberOverrides(VisualEffect effect, HashSet<string> overridden, HashSet<string> pending)
        {
            foreach (KeyValuePair<string, SerializedProperty> slot in EnumerateSlots(effect))
            {
                // 前に増えた上書きを、まだ取り消していません。今あるものを「前からの上書き」と取り違えないよう、前の記録を使います。
                if (pending.Contains(slot.Key)) return;
                if (slot.Value.prefabOverride) overridden.Add(slot.Key);
                else overridden.Remove(slot.Key);
            }
        }

        /// <summary>
        /// 替えたことで増えた上書きを取り消します。替える前に上書きがなく、値が Prefab と同じものだけを取り消すので、表示中に利用者が
        /// 変えた値は残ります。アニメーションや Timeline のプレビュー中は Unity が取り消しを断るので、後で取り消すよう覚えます。
        /// </summary>
        private static void RevertAddedOverrides(List<VisualEffect> effects, HashSet<string> overridden, HashSet<string> pending)
        {
            bool canRevert = !AnimationMode.InAnimationMode();
            // 1 つ取り消すと、Unity は Prefab の実体の全体を、記録ずみの上書きから組み直します。戻した値を先に全部記録しておかないと、
            // 同じ実体のほかの VFX が、前に記録された写しへ戻ります。
            if (canRevert)
                foreach (VisualEffect effect in effects)
                {
                    if (!PrefabUtility.IsPartOfPrefabInstance(effect)) continue;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(effect);
                    if (effect.TryGetComponent(out Renderer renderer)) PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                }

            foreach (VisualEffect effect in effects)
            foreach (KeyValuePair<string, SerializedProperty> slot in EnumerateSlots(effect))
            {
                if (!canRevert)
                {
                    // VFX の欄だけで、部品ごとの印になります。
                    pending.Add(slot.Key);
                    break;
                }

                pending.Remove(slot.Key);
                if (overridden.Remove(slot.Key)) continue;
                if (slot.Value.prefabOverride && EqualsPrefab(slot.Value))
                    PrefabUtility.RevertPropertyOverride(slot.Value, InteractionMode.AutomatedAction);
            }
        }

        private static bool EqualsPrefab(SerializedProperty property)
        {
            UnityEngine.Object parent = PrefabUtility.GetCorrespondingObjectFromSource(property.serializedObject.targetObject);
            if (parent == null) return false;
            using (var serialized = new SerializedObject(parent))
            {
                SerializedProperty original = serialized.FindProperty(property.propertyPath);
                return original != null && SerializedProperty.DataEquals(property, original);
            }
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            if (Application.isPlaying) return;
            s_KeptCopies.Remove(scene);
            OmniVfxCopyReferences.RestoreChangedFields(scene);
            int changed = 0;
            try
            {
                changed = Switch(scene, false);
            }
            finally
            {
                if (changed > 0) s_Saving.Add(scene);
                // 保存が途中で失敗すると sceneSaved は来ません。そのときも、後で写しへ替えます。
                Schedule();
            }
        }

        private static void OnSceneSaved(Scene scene)
        {
            if (Application.isPlaying) return;
            if (s_KeptCopies.Remove(scene)) OmniVfxCopyReferences.RepairWhenClosed(scene.path);
            if (s_Saving.Remove(scene)) Switch(scene, true);
        }

        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            for (int index = 0; index < stream.length; index++)
            {
                if (stream.GetEventType(index) != ObjectChangeKind.ChangeGameObjectOrComponentProperties) continue;
                stream.GetChangeGameObjectOrComponentPropertiesEvent(index, out ChangeGameObjectOrComponentPropertiesEventArgs change);
                if (!(EditorUtility.EntityIdToObject(change.entityId) is VisualEffect)) continue;
                Schedule();
                return;
            }
        }

        private static void Schedule()
        {
            if (s_Scheduled) return;
            s_Scheduled = true;
            EditorApplication.delayCall += RunWhenIdle;
        }

        private static void RunWhenIdle()
        {
            s_Scheduled = false;
            // Play の後は、もう一度呼ばれます。
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                Schedule();
                return;
            }

            s_RemembersUnverified = true;
            try
            {
                Refresh();
            }
            finally
            {
                s_RemembersUnverified = false;
                s_Unverified.Clear();
            }
        }

        private static void Refresh()
        {
            OmniVfxCopyReferences.RepairClosedScenes();
            bool logarithmic = ShowsLogarithmic();
            Survey(logarithmic);
            if (!HasCopies && s_Switched.Count == 0) return;
            foreach (VisualEffect effect in new List<VisualEffect>(s_Switched.Keys))
                if (effect == null) s_Switched.Remove(effect);
            // 直すと取り込みの知らせがまた来て、この一覧に入ります。先に空にします。
            var prefabs = new List<string>(s_PendingPrefabs);
            s_PendingPrefabs.Clear();
            foreach (string path in prefabs) OmniVfxCopyReferences.RepairPrefab(path, CollectLinkedCopies(path));
            var saving = new List<Scene>(s_Saving);
            s_Saving.Clear();
            if (logarithmic) ApplyLoadedScenes();
            else
                foreach (Scene scene in saving)
                    if (IsEditedScene(scene)) Switch(scene, true);
        }

        /// <summary>
        /// 読み込み済みの Scene を調べます。写しを表示している部品を覚え直し（対数でなくなった後も、Prefab への適用を見つけるため）、
        /// プレビューの間に取り消せなかった上書きを取り消し、対数の表示中に写しの無い VFX があれば、写しを作るよう頼みます。
        /// </summary>
        private static void Survey(bool logarithmic)
        {
            HashSet<string> pending = LoadSet(PendingKey);
            var restored = new List<VisualEffect>();
            bool request = false;
            foreach (VisualEffect effect in UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include))
            {
                VisualEffectAsset asset = effect.visualEffectAsset;
                if (asset == null || !IsEditedScene(effect.gameObject.scene)) continue;
                string path = AssetDatabase.GetAssetPath(asset);
                if (TryGetSourcePath(path, out string sourcePath))
                {
                    if (!InheritsAsset(effect)) s_Switched[effect] = sourcePath;
                    continue;
                }

                if (OmniVfxCopyLedger.IsCopyPath(path)) continue;
                if (pending.Count > 0) restored.Add(effect);
                if (logarithmic && RadialVfxUsage.IsVfxPath(path) && !TryGetCurrentCopy(path, out _)) request |= s_Requested.Add(path);
            }

            if (restored.Count > 0 && !AnimationMode.InAnimationMode())
            {
                HashSet<string> overridden = LoadSet(OverriddenKey);
                restored.RemoveAll(effect => !IsPending(effect, pending));
                RevertAddedOverrides(restored, overridden, pending);
                SaveSet(OverriddenKey, overridden);
                SaveSet(PendingKey, pending);
            }

            if (request) RadialVfxAssetPostprocessor.ScheduleCopies();
        }

        private static bool IsPending(VisualEffect effect, HashSet<string> pending)
        {
            foreach (KeyValuePair<string, SerializedProperty> slot in EnumerateSlots(effect)) return pending.Contains(slot.Key);
            return false;
        }

        /// <summary>取り込みの知らせです（<see cref="OmniVfxCopySwitchPostprocessor"/>）。</summary>
        internal static void OnAssetsChanged(string[] imported, bool touchesVfx)
        {
            if (touchesVfx)
            {
                s_Copies.Clear();
                s_Unverified.Clear();
                s_Sources.Clear();
                s_HasCopies = null;
                s_Requested.Clear();
                Schedule();
            }

            foreach (string path in imported)
            {
                if (!OmniVfxCopyReferences.IsPrefab(path)) continue;
                bool saved = OmniVfxCopyReferences.IsSavedHere(path);
                if (!saved && s_Switched.Count == 0) continue;
                // 新しく作った Prefab は、取り込みの後で Scene の部品とつながることがあります。控えが無ければ、落ち着いた後にも確かめます。
                if (!OmniVfxCopyReferences.RepairPrefab(path, CollectLinkedCopies(path)) && !saved) s_PendingPrefabs.Add(path);
                Schedule();
            }
        }

        /// <summary>Omni が写しへ替えた部品のうち、その Prefab とつながるものの、写しの GUID です。</summary>
        private static HashSet<string> CollectLinkedCopies(string prefabPath)
        {
            var linked = new HashSet<string>(StringComparer.Ordinal);
            foreach (VisualEffect effect in s_Switched.Keys)
            {
                if (effect == null || effect.visualEffectAsset == null) continue;
                string copyPath = AssetDatabase.GetAssetPath(effect.visualEffectAsset);
                if (!OmniVfxCopyLedger.IsCopyPath(copyPath)) continue;
                for (VisualEffect parent = PrefabUtility.GetCorrespondingObjectFromSource(effect);
                     parent != null;
                     parent = PrefabUtility.GetCorrespondingObjectFromSource(parent))
                {
                    if (!string.Equals(AssetDatabase.GetAssetPath(parent), prefabPath, StringComparison.Ordinal)) continue;
                    linked.Add(AssetDatabase.AssetPathToGUID(copyPath));
                    break;
                }
            }

            return linked;
        }

        /// <summary>
        /// 写しを開こうとしたら、元の VFX を開きます（VFX Graph の処理は順番 1）。Inspector の「Edit」はここを通らず、写しを直接開きます。
        /// そのために <see cref="DrawHeader"/> の案内があります。
        /// </summary>
        [OnOpenAsset(0)]
        private static bool OpenOriginal(EntityId entityId, int line)
        {
            if (!(EditorUtility.EntityIdToObject(entityId) is VisualEffectAsset asset)) return false;
            return TryGetSourcePath(AssetDatabase.GetAssetPath(asset), out string sourcePath) && OpenSource(sourcePath);
        }

        private static bool OpenSource(string sourcePath)
        {
            VisualEffectAsset source = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(sourcePath);
            return source != null && AssetDatabase.OpenAsset(source);
        }

        private static void DrawHeader(UnityEditor.Editor editor)
        {
            VisualEffectAsset asset = editor.target as VisualEffectAsset;
            if (asset == null && editor.target is GameObject gameObject && !Application.isPlaying &&
                gameObject.TryGetComponent(out VisualEffect effect)) asset = effect.visualEffectAsset;
            if (asset == null || !TryGetSourcePath(AssetDatabase.GetAssetPath(asset), out string sourcePath)) return;
            EditorGUILayout.HelpBox(OmniL10n.Tr(
                "Omni is showing the logarithmic copy of this VFX. Edit the original: {0}", sourcePath), MessageType.Info);
            if (GUILayout.Button(OmniL10n.Tr("Open the Original VFX"))) OpenSource(sourcePath);
        }
    }

    /// <summary><see cref="OmniVfxCopySwitch"/> へ、資産の変更を知らせます。</summary>
    internal sealed class OmniVfxCopySwitchPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            OmniVfxSceneProcessor.InvalidateResources();
            OmniVfxCopySwitch.OnAssetsChanged(importedAssets, TouchesVfx(importedAssets) || TouchesVfx(deletedAssets) ||
                TouchesVfx(movedAssets) || TouchesVfx(movedFromAssetPaths));
        }

        private static bool TouchesVfx(string[] paths)
        {
            foreach (string path in paths)
            {
                if (RadialVfxUsage.IsVfxPath(path) || path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase) ||
                    (path.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) && OmniProductPaths.IsUnder(path, "Runtime/Sharders")) ||
                    // 写しが使う対数版のシェーダーです。これだけを作り直したときは、写しは取り込み直されません。
                    (path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                     path.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            return false;
        }
    }
}
