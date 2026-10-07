using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// Radial へ変換するときに視線の警告（変換器が直せない View Direction などの使い方）が出る Shader Graph のうち、
    /// 利用者が手で直した・問題ないと確かめたものを「確認済み」として記録する表です。プロジェクトのアセットなので Git で共有できます。
    /// 項目は元の Graph と、記録したときの Graph の内容の指紋です。Graph を変えると指紋が合わなくなり、警告が戻ります。
    /// 解除は Omni Manager の Shaders タブ（1 件・すべて）か、このアセットの Inspector（すべて・項目の削除）で行います。
    /// </summary>
    [CreateAssetMenu(menuName = "Omni/Radial Graph Warning Acknowledgements", fileName = "OmniRadialGraphWarningAcknowledgements")]
    public sealed class OmniRadialGraphWarningAcknowledgements : ScriptableObject
    {
        /// <summary>表が 1 つも無いときに、「確認済みにする」が作る場所です。</summary>
        public const string DefaultAssetPath = "Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset";

        /// <summary>確認済みの Graph と、記録したときの内容の指紋です。</summary>
        [Serializable]
        public sealed class Entry
        {
            [Tooltip("視線の警告を確認済みにした、元の Shader Graph。")]
            public Shader graph;

            [Tooltip("記録したときの Graph の内容の指紋（SHA-256）。Graph を変えると合わなくなり、警告が戻ります。")]
            public string contentHash;
        }

        /// <summary>Graph の確認済みの状態です。</summary>
        public enum State
        {
            /// <summary>記録が無い。</summary>
            None,

            /// <summary>記録があり、今の内容と指紋が合う（警告を止める）。</summary>
            Acknowledged,

            /// <summary>記録はあるが、記録の後に Graph が変わった（警告が戻る）。</summary>
            Changed,
        }

        [SerializeField]
        private List<Entry> entries = new List<Entry>();

        internal IReadOnlyList<Entry> Entries => entries;

        private static string[] s_RegistryGuids;
        private static bool s_Subscribed;

        /// <summary>
        /// どれかの表の中身が変わったときに呼ばれます（確認済みにする・解除・Inspector での編集・Undo／Redo）。
        /// Omni Manager の Shaders タブは、どの経路で変えても警告の件数と詳細をこれで表に合わせます。
        /// </summary>
        public static event Action Changed;

        internal static void NotifyChanged() => Changed?.Invoke();

        /// <summary>
        /// Graph の内容の指紋です。改行は LF にそろえてから求めます（Git の改行の変換で、同じ Graph の指紋が変わらないように）。
        /// </summary>
        public static string ComputeContentHash(string graphText)
        {
            string normalized = (graphText ?? string.Empty).Replace("\r\n", "\n");
            using (SHA256 hash = SHA256.Create())
            {
                byte[] bytes = hash.ComputeHash(new UTF8Encoding(false).GetBytes(normalized));
                return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>プロジェクトの全ての表から、Graph の確認済みの状態を求めます。</summary>
        public static State GetState(Shader graph, string graphText)
        {
            if (graph == null) return State.None;
            return Evaluate(FindEntries(graph), ComputeContentHash(graphText));
        }

        /// <summary>見つかった記録の指紋と今の指紋から状態を決めます（テストからも使います）。</summary>
        internal static State Evaluate(IReadOnlyList<string> recordedHashes, string currentHash)
        {
            if (recordedHashes == null || recordedHashes.Count == 0) return State.None;
            for (int i = 0; i < recordedHashes.Count; i++)
                if (string.Equals(recordedHashes[i], currentHash, StringComparison.OrdinalIgnoreCase))
                    return State.Acknowledged;
            return State.Changed;
        }

        /// <summary>
        /// Graph を今の内容で確認済みにします。既に記録があれば指紋を書き換え、無ければ最初の表へ足します。
        /// 表が無ければ <see cref="DefaultAssetPath"/> に作ります。Undo できます。書き込んだ表を返します。
        /// </summary>
        public static OmniRadialGraphWarningAcknowledgements Acknowledge(Shader graph, string graphText)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            string hash = ComputeContentHash(graphText);
            foreach (OmniRadialGraphWarningAcknowledgements registry in LoadRegistries())
            {
                Entry existing = registry.entries.Find(entry => entry != null && entry.graph == graph);
                if (existing == null) continue;
                Undo.RecordObject(registry, "Acknowledge Radial Graph Warning");
                existing.contentHash = hash;
                Save(registry);
                return registry;
            }

            OmniRadialGraphWarningAcknowledgements target = FirstOrCreateRegistry();
            Undo.RecordObject(target, "Acknowledge Radial Graph Warning");
            target.entries.Add(new Entry { graph = graph, contentHash = hash });
            Save(target);
            return target;
        }

        /// <summary>Graph の確認済みを、全ての表から外します（警告が戻ります）。Undo できます。外した件数を返します。</summary>
        public static int Unacknowledge(Shader graph)
        {
            if (graph == null) return 0;
            int removed = 0;
            foreach (OmniRadialGraphWarningAcknowledgements registry in LoadRegistries())
            {
                if (!registry.entries.Exists(entry => entry != null && entry.graph == graph)) continue;
                Undo.RecordObject(registry, "Remove Radial Graph Warning Acknowledgement");
                removed += registry.entries.RemoveAll(entry => entry != null && entry.graph == graph);
                Save(registry);
            }

            return removed;
        }

        /// <summary>全ての表の確認済みを外します（全ての警告が戻ります）。Undo できます。外した件数を返します。</summary>
        public static int UnacknowledgeAll()
        {
            int removed = 0;
            foreach (OmniRadialGraphWarningAcknowledgements registry in LoadRegistries())
                removed += registry.Clear();
            return removed;
        }

        /// <summary>この表の確認済みを全て外します。Undo できます。外した件数を返します。</summary>
        public int Clear()
        {
            int count = entries.Count;
            if (count == 0) return 0;
            Undo.RecordObject(this, "Clear Radial Graph Warning Acknowledgements");
            entries.Clear();
            Save(this);
            return count;
        }

        /// <summary>プロジェクトの全ての表で、確認済みの記録の数です。</summary>
        public static int CountAll()
        {
            int count = 0;
            foreach (OmniRadialGraphWarningAcknowledgements registry in LoadRegistries())
                count += registry.entries.Count;
            return count;
        }

        private static List<string> FindEntries(Shader graph)
        {
            var hashes = new List<string>();
            foreach (OmniRadialGraphWarningAcknowledgements registry in LoadRegistries())
                foreach (Entry entry in registry.entries)
                    if (entry != null && entry.graph == graph && !string.IsNullOrEmpty(entry.contentHash))
                        hashes.Add(entry.contentHash);
            return hashes;
        }

        private static IEnumerable<OmniRadialGraphWarningAcknowledgements> LoadRegistries()
        {
            foreach (string guid in RegistryGuids())
            {
                var registry = AssetDatabase.LoadAssetAtPath<OmniRadialGraphWarningAcknowledgements>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (registry != null) yield return registry;
            }
        }

        private static OmniRadialGraphWarningAcknowledgements FirstOrCreateRegistry()
        {
            foreach (OmniRadialGraphWarningAcknowledgements registry in LoadRegistries())
                return registry;

            string folder = Path.GetDirectoryName(DefaultAssetPath).Replace('\\', '/');
            EnsureFolder(folder);
            var created = CreateInstance<OmniRadialGraphWarningAcknowledgements>();
            AssetDatabase.CreateAsset(created, DefaultAssetPath);
            Undo.RegisterCreatedObjectUndo(created, "Create Radial Graph Warning Acknowledgements");
            s_RegistryGuids = null;
            return created;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static void Save(OmniRadialGraphWarningAcknowledgements registry)
        {
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssetIfDirty(registry);
            NotifyChanged();
        }

        // 確認済みにする・解除は、その場でファイルへ保存する（Git で共有するため）。Undo／Redo はメモリ上の表だけを戻すので、
        // ファイルも同じ内容にそろえる。そろえないと、画面は確認済みなのにファイルは空、という食い違いが残る。
        [InitializeOnLoadMethod]
        private static void SaveAfterUndoRedo()
        {
            Undo.undoRedoPerformed += () =>
            {
                // 表に関係のない Undo では何もしない（保存も通知もしない）。
                bool changed = false;
                foreach (OmniRadialGraphWarningAcknowledgements registry in LoadRegistries())
                {
                    if (!EditorUtility.IsDirty(registry)) continue;
                    AssetDatabase.SaveAssetIfDirty(registry);
                    changed = true;
                }

                if (changed) NotifyChanged();
            };
        }

        /// <summary>表の一覧を探し直させます（アセットを作った直後など、projectChanged より先に読むとき）。</summary>
        internal static void InvalidateRegistryCache() => s_RegistryGuids = null;

        private static string[] RegistryGuids()
        {
            if (!s_Subscribed)
            {
                s_Subscribed = true;
                EditorApplication.projectChanged += () => s_RegistryGuids = null;
            }

            if (s_RegistryGuids == null)
                s_RegistryGuids = AssetDatabase.FindAssets("t:" + nameof(OmniRadialGraphWarningAcknowledgements));
            return s_RegistryGuids;
        }
    }
}
