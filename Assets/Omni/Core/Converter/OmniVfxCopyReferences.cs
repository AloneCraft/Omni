using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// 表示のために使っている対数用の写しが、Scene や Prefab のファイルに残らないようにします。
    /// <para>
    /// Prefab へ写しが入る道筋は多くあります（適用、新しい Prefab、貼り付け、Play 中の保存、スクリプト）。道筋ごとに防ぐ代わりに、
    /// 保存の直前のファイルにあった写しを控え、保存で新しく増えた写しの GUID を、元の VFX の GUID へ書き直します。前からあった写しは、
    /// 利用者が指定したものとして残します。git などで外から入ったファイルは、保存の知らせが来ないので触りません。
    /// </para>
    /// <para>Prefab に写しを自分で指定したいときは、その Prefab に <see cref="KeepLabel"/> のラベルを付けます。</para>
    /// </summary>
    internal static class OmniVfxCopyReferences
    {
        /// <summary>このラベルの付いた Prefab では、写しを元の VFX へ書き直しません（Addressables などのため）。</summary>
        internal const string KeepLabel = "OmniVfxCopy";

        private const string ClosedScenesKey = "Omni.VfxCopyReferences.Scenes";
        private static readonly Regex s_Guid = new Regex("(?<=\\bguid: )[0-9a-f]{32}\\b", RegexOptions.CultureInvariant);

        // 保存する Prefab のパス → 保存の前のファイルにあった写しの GUID。
        private static readonly Dictionary<string, HashSet<string>> s_Before =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        // 編集中に変わった部品と GameObject です。値の貼り付けで、欄に写しが入ることがあります。
        private static readonly HashSet<EntityId> s_Changed = new HashSet<EntityId>();
        private static bool s_ForgetScheduled;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            PrefabStage.prefabSaving += OnPrefabStageSaving;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
            AssemblyReloadEvents.beforeAssemblyReload += () => RestoreChangedFields(null);
            EditorSceneManager.sceneOpening += (path, mode) => RepairClosedScenes();
            EditorApplication.quitting += () => RepairScenes(true);
        }

        // ---- Prefab のファイル ----

        /// <summary>Unity が資産を書く直前の知らせです。</summary>
        internal static void OnWillSave(string[] paths)
        {
            foreach (string path in paths)
            {
                if (!IsPrefab(path) || s_Before.ContainsKey(path) || !OmniVfxCopySwitch.HasCopies) continue;
                s_Before.Add(path, ReadCopyGuids(path));
                if (s_ForgetScheduled) continue;
                // 保存に失敗したときの控えを残すと、後で外から入った変更と取り違えます。
                s_ForgetScheduled = true;
                EditorApplication.delayCall += ForgetSaves;
            }
        }

        private static void ForgetSaves()
        {
            s_ForgetScheduled = EditorApplication.isUpdating;
            if (s_ForgetScheduled) EditorApplication.delayCall += ForgetSaves;
            else s_Before.Clear();
        }

        internal static bool IsPrefab(string path) => path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);

        /// <summary>この Editor が保存した Prefab で、保存の前の中身を控えてあるか。</summary>
        internal static bool IsSavedHere(string path) => s_Before.ContainsKey(path);

        /// <summary>
        /// 取り込んだ Prefab に新しく増えた写しを、元の VFX へ書き直します。<paramref name="linked"/> は、Omni が表示のために替えた部品と
        /// つながる写しの GUID です。保存の前の控えがないときは、これだけを直します。直したら true です。
        /// </summary>
        internal static bool RepairPrefab(string path, HashSet<string> linked)
        {
            bool saved = s_Before.TryGetValue(path, out HashSet<string> before);
            s_Before.Remove(path);
            if (!saved && linked.Count == 0) return false;
            string fullPath = OmniVfxCopyLedger.IoPath(path);
            if (!File.Exists(fullPath) || KeepsCopies(path)) return false;
            string text = File.ReadAllText(fullPath);
            bool specified = false;
            string repaired = ReplaceCopies(text, guid =>
            {
                if (saved ? before.Contains(guid) : !linked.Contains(guid)) return false;
                specified |= !linked.Contains(guid);
                return true;
            });
            if (string.Equals(text, repaired, StringComparison.Ordinal)) return false;
            File.WriteAllText(fullPath, repaired, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            if (specified) ReportRestored(path);
            return true;
        }

        private static void ReportRestored(string path) => Debug.Log("[Omni VFX] " + OmniL10n.Tr(
            "Omni restored the original VFX in {0}, because logarithmic copies are not saved in Prefabs. To keep a copy there, add the label {1} to the Prefab.",
            path, KeepLabel), AssetDatabase.LoadMainAssetAtPath(path));

        private static bool KeepsCopies(string path)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            return !string.IsNullOrEmpty(guid) && Array.IndexOf(AssetDatabase.GetLabels(new GUID(guid)), KeepLabel) >= 0;
        }

        private static HashSet<string> ReadCopyGuids(string path)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            string fullPath = string.IsNullOrEmpty(path) ? null : OmniVfxCopyLedger.IoPath(path);
            if (fullPath == null || !File.Exists(fullPath)) return result;
            foreach (Match match in s_Guid.Matches(File.ReadAllText(fullPath)))
                if (!result.Contains(match.Value) && TryGetSourceGuid(match.Value, false, out _)) result.Add(match.Value);
            return result;
        }

        /// <summary>文字の中の写しの GUID を、元の VFX の GUID へ書き直します。</summary>
        internal static string ReplaceCopies(string text, Predicate<string> includes, bool findDeleted = false)
        {
            var known = new Dictionary<string, string>(StringComparer.Ordinal);
            return s_Guid.Replace(text, match =>
            {
                if (!known.TryGetValue(match.Value, out string source))
                {
                    if (!TryGetSourceGuid(match.Value, findDeleted, out source) || !includes(match.Value)) source = match.Value;
                    known.Add(match.Value, source);
                }

                return source;
            });
        }

        /// <summary>
        /// 写しの GUID から元の GUID を返します。元の VFX のファイルが消えていても分かります。<paramref name="findDeleted"/> なら、消えた写しも
        /// 調べます（写しの GUID は元の GUID から計算で決まるので、プロジェクトの VFX から逆に探せます）。
        /// </summary>
        private static bool TryGetSourceGuid(string copyGuid, bool findDeleted, out string sourceGuid)
        {
            sourceGuid = null;
            string path = AssetDatabase.GUIDToAssetPath(copyGuid);
            if (RadialVfxUsage.IsVfxPath(path) && OmniVfxCopyLedger.IsCopyPath(path) &&
                OmniVfxCopyLedger.TryReadStamp(path, out OmniVfxCopyLedger.Stamp stamp))
            {
                sourceGuid = stamp.SourceGuid;
                return true;
            }

            if (!findDeleted || !string.IsNullOrEmpty(path)) return false;
            sourceGuid = Array.Find(AssetDatabase.FindAssets("t:" + nameof(VisualEffectAsset)),
                guid => OmniVfxCopyLedger.GetCopyGuid(guid) == copyGuid);
            return sourceGuid != null;
        }

        // ---- 開いている Prefab と Scene の部品 ----

        /// <summary>Prefab の編集画面の保存の直前です。貼り付けなどで新しく入った写しを、元の VFX へ戻します。</summary>
        private static void OnPrefabStageSaving(GameObject root)
        {
            if (!OmniVfxCopySwitch.HasCopies) return;
            PrefabStage stage = PrefabStageUtility.GetPrefabStage(root);
            if (stage != null) RestoreForSave(root, stage.assetPath);
        }

        /// <summary><paramref name="root"/> の下の写しのうち、保存先のファイルにまだ無いものを元の VFX へ戻します。戻した数を返します。</summary>
        internal static int RestoreForSave(GameObject root, string path)
        {
            if (KeepsCopies(path)) return 0;
            HashSet<string> before = ReadCopyGuids(path);
            int restored = 0;
            foreach (Component component in root.GetComponentsInChildren<Component>(true))
            {
                if (!(component is VisualEffect effect))
                {
                    restored += RestoreFields(component, before.Contains);
                    continue;
                }

                VisualEffectAsset asset = effect.visualEffectAsset;
                if (asset == null || OmniVfxCopySwitch.InheritsAsset(effect)) continue;
                VisualEffectAsset source = FindSource(AssetDatabase.GetAssetPath(asset), before.Contains);
                if (source == null) continue;
                OmniVfxCopyTable.Assign(effect, source);
                restored++;
            }

            return restored;
        }

        private static VisualEffectAsset FindSource(string path, Predicate<string> keep) =>
            OmniVfxCopySwitch.TryGetSourcePath(path, out string sourcePath) && !keep(AssetDatabase.AssetPathToGUID(path))
                ? AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(sourcePath)
                : null;

        private static int RestoreFields(Component component, Predicate<string> keep) =>
            OmniVfxSceneProcessor.CanReferenceEffects(component)
                ? OmniVfxSceneProcessor.ReplaceReferences(component, path => FindSource(path, keep), null, true)
                : 0;

        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (Application.isPlaying || !OmniVfxCopySwitch.HasCopies) return;
            for (int index = 0; index < stream.length; index++)
            {
                switch (stream.GetEventType(index))
                {
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(index, out ChangeGameObjectOrComponentPropertiesEventArgs changed);
                        s_Changed.Add(changed.entityId);
                        break;
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                        stream.GetCreateGameObjectHierarchyEvent(index, out CreateGameObjectHierarchyEventArgs created);
                        s_Changed.Add(created.entityId);
                        break;
                    case ObjectChangeKind.ChangeGameObjectStructure:
                        stream.GetChangeGameObjectStructureEvent(index, out ChangeGameObjectStructureEventArgs structure);
                        s_Changed.Add(structure.entityId);
                        break;
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                        stream.GetChangeGameObjectStructureHierarchyEvent(index, out ChangeGameObjectStructureHierarchyEventArgs hierarchy);
                        s_Changed.Add(hierarchy.entityId);
                        break;
                }
            }
        }

        /// <summary>
        /// 編集中に変わった部品の欄に入った写しを、元の VFX へ戻します（Play 中にコピーした値の貼り付けなど）。Scene のファイルに前から
        /// ある写しは、利用者の指定として残します。<paramref name="only"/> が null なら全部の Scene です。戻した数を返します。
        /// </summary>
        internal static int RestoreChangedFields(Scene? only)
        {
            if (s_Changed.Count == 0 || Application.isPlaying) return 0;
            var before = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            int restored = 0;
            foreach (EntityId id in new List<EntityId>(s_Changed))
            {
                UnityEngine.Object target = EditorUtility.EntityIdToObject(id);
                GameObject owner = target is Component changed ? changed.gameObject : target as GameObject;
                if (owner == null || EditorUtility.IsPersistent(owner))
                {
                    s_Changed.Remove(id);
                    continue;
                }

                Scene scene = owner.scene;
                if (only.HasValue && scene != only.Value) continue;
                s_Changed.Remove(id);
                if (!scene.IsValid() || EditorSceneManager.IsPreviewScene(scene)) continue;
                // ファイルを読むのは、写しが見つかったときだけです。
                bool Keep(string guid)
                {
                    string path = scene.path ?? string.Empty;
                    if (!before.TryGetValue(path, out HashSet<string> guids)) before.Add(path, guids = ReadCopyGuids(path));
                    return guids.Contains(guid);
                }

                foreach (Component component in target is Component single ? new[] { single } : owner.GetComponentsInChildren<Component>(true))
                    restored += RestoreFields(component, Keep);
            }

            return restored;
        }

        // ---- 元の VFX が無い間に保存した Scene ----

        /// <summary>
        /// 元の VFX が読めないため、写しのまま保存した Scene です。開いている Scene のファイルを書き換えると、Unity が読み直すかを尋ねるので、
        /// 閉じた後に元の VFX の GUID へ書き直します。元のファイルが戻れば、参照も戻ります。
        /// </summary>
        internal static void RepairWhenClosed(string scenePath)
        {
            HashSet<string> scenes = LoadScenes();
            if (!string.IsNullOrEmpty(scenePath) && scenes.Add(scenePath)) SaveScenes(scenes);
        }

        internal static void RepairClosedScenes() => RepairScenes(false);

        private static void RepairScenes(bool quitting)
        {
            HashSet<string> scenes = LoadScenes();
            if (scenes.Count == 0) return;
            foreach (string path in new List<string>(scenes))
            {
                if (!quitting && SceneManager.GetSceneByPath(path).isLoaded) continue;
                scenes.Remove(path);
                string fullPath = OmniVfxCopyLedger.IoPath(path);
                if (!File.Exists(fullPath)) continue;
                string text = File.ReadAllText(fullPath), repaired = ReplaceCopies(text, guid => true, true);
                if (string.Equals(text, repaired, StringComparison.Ordinal)) continue;
                File.WriteAllText(fullPath, repaired, new UTF8Encoding(false));
                if (!quitting) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }

            SaveScenes(scenes);
        }

        private static HashSet<string> LoadScenes() => new HashSet<string>(
            SessionState.GetString(ClosedScenesKey, string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);

        private static void SaveScenes(HashSet<string> scenes) => SessionState.SetString(ClosedScenesKey, string.Join("|", scenes));
    }

    /// <summary><see cref="OmniVfxCopyReferences"/> へ、資産を書く直前を知らせます。</summary>
    internal sealed class OmniVfxCopySaveProcessor : AssetModificationProcessor
    {
        private static string[] OnWillSaveAssets(string[] paths)
        {
            OmniVfxCopyReferences.OnWillSave(paths);
            return paths;
        }
    }
}
