using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 自作 Shader（利用者が編集できる .shader／.shadergraph）の AI 変換依頼で、機械判定に合格した結果を利用者が
    /// 「確認済み」にした記録と、機械判定の誤検出を「この検出は誤り」と承認した記録を持つ表です。
    /// プロジェクトのアセットなので Git で共有できます（<see cref="OmniRadialGraphWarningAcknowledgements"/> と同じ作りです）。
    /// <para>
    /// 項目は元 Shader と、確認したときの（元の指紋, 出力の指紋）です。元か出力が変わると指紋が合わなくなり、
    /// 「確認済み」から「変換済み・未確認」へ戻ります。指紋は <c>OmniSourceFingerprints</c> が取った値を文字列で受け取ります
    /// （この表は指紋の式を知りません）。
    /// </para>
    /// <para>
    /// 承認した検出は、検出箇所の指紋の一覧として元 Shader ごとに持ちます。確認済みにする前にも承認できるので、
    /// 項目は「確認なしで承認だけ」の状態を取れます。
    /// </para>
    /// </summary>
    [CreateAssetMenu(menuName = "Omni/Custom Shader Conversion Confirmations", fileName = "OmniCustomShaderConversionConfirmations")]
    public sealed class OmniCustomShaderConversionConfirmations : ScriptableObject
    {
        /// <summary>表が 1 つも無いときに、「確認済みにする」が作る場所です。</summary>
        public const string DefaultAssetPath = "Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset";

        /// <summary>
        /// 機械判定の仕様の版です。判定の規則（J1〜J6／G1〜G5）を変えて、過去の合格を信用できなくなったときに上げます。
        /// 記録の版と違う項目は <see cref="State.Changed"/> になり、利用者が確かめ直します。
        /// </summary>
        public const int CurrentJudgeSchema = 1;

        public const string KindShaderLab = "shaderlab";
        public const string KindGraph = "graph";

        /// <summary>確認済みの記録と、承認した検出です。</summary>
        [Serializable]
        public sealed class Entry
        {
            [Tooltip("確認済みにした、または検出を承認した、元の Shader。")]
            public Shader source;

            [Tooltip("shaderlab か graph。")]
            public string kind;

            [Tooltip("確認したときの元の指紋。空なら確認済みではありません（承認だけの項目）。")]
            public string sourceFingerprint;

            [Tooltip("確認したときの出力（生成物）の指紋。空なら生成物が無いまま確認したことを表します。")]
            public string outputFingerprint;

            [Tooltip("確認したときの機械判定の版。")]
            public int judgeSchema;

            [Tooltip("利用者が「この検出は誤り」と承認した、検出箇所の指紋（SHA-256）。")]
            public List<string> approvedSilentHits = new List<string>();

            [Tooltip("確認した日時（UTC、ISO 8601）。")]
            public string confirmedUtc;

            internal bool IsConfirmed => !string.IsNullOrEmpty(sourceFingerprint);
        }

        /// <summary>確認済みの状態です。</summary>
        public enum State
        {
            /// <summary>確認の記録が無い。</summary>
            None,

            /// <summary>記録があり、今の元と出力の指紋が合う（緑）。</summary>
            Confirmed,

            /// <summary>記録はあるが、記録の後に元・出力・判定の版が変わった（青へ戻る）。</summary>
            Changed,
        }

        [SerializeField]
        private List<Entry> entries = new List<Entry>();

        internal IReadOnlyList<Entry> Entries => entries;

        private static string[] s_RegistryGuids;
        private static bool s_Subscribed;

        /// <summary>
        /// どれかの表の中身が変わったときに呼ばれます（確認・解除・承認・Inspector での編集・Undo／Redo）。
        /// Omni Manager の Shaders タブは、どの経路で変えても状態の表示をこれで表に合わせます。
        /// </summary>
        public static event Action Changed;

        internal static void NotifyChanged() => Changed?.Invoke();

        // ── 状態 ─────────────────────────────────────────────

        /// <summary>
        /// 元の Shader の確認済みの状態を、プロジェクトの全ての表から求めます。
        /// <paramref name="currentOutputFingerprint"/> が空（生成物が無い clone 直後）のときは、元の指紋と判定の版だけで比べます。
        /// </summary>
        public static State Evaluate(Shader source, string currentSourceFingerprint, string currentOutputFingerprint)
        {
            if (source == null) return State.None;
            return EvaluateEntries(FindEntries(source), currentSourceFingerprint, currentOutputFingerprint);
        }

        /// <summary><see cref="Evaluate(Shader, string, string)"/> の、アセットのパスで指定する版です。</summary>
        public static State Evaluate(string sourcePath, string currentSourceFingerprint, string currentOutputFingerprint)
        {
            return Evaluate(LoadSource(sourcePath), currentSourceFingerprint, currentOutputFingerprint);
        }

        /// <summary>見つかった記録と今の指紋から状態を決めます（テストからも使います）。</summary>
        internal static State EvaluateEntries(
            IReadOnlyList<Entry> recorded, string currentSourceFingerprint, string currentOutputFingerprint)
        {
            if (recorded == null) return State.None;
            bool anyConfirmed = false;
            for (int i = 0; i < recorded.Count; i++)
            {
                Entry entry = recorded[i];
                if (entry == null || !entry.IsConfirmed) continue;
                anyConfirmed = true;
                if (!string.Equals(entry.sourceFingerprint, currentSourceFingerprint, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (entry.judgeSchema != CurrentJudgeSchema) continue;
                // 生成物がまだ無い（clone 直後）ときは、元の指紋が合えば確認済みのままにします。生成後に出力が食い違えば Changed です。
                if (string.IsNullOrEmpty(currentOutputFingerprint) ||
                    string.IsNullOrEmpty(entry.outputFingerprint) ||
                    string.Equals(entry.outputFingerprint, currentOutputFingerprint, StringComparison.OrdinalIgnoreCase))
                    return State.Confirmed;
            }

            return anyConfirmed ? State.Changed : State.None;
        }

        // ── 確認 ─────────────────────────────────────────────

        /// <summary>
        /// 元の Shader を今の指紋で確認済みにします。既に項目があれば書き換え（承認した検出は残します）、無ければ最初の表へ足します。
        /// 表が無ければ <see cref="DefaultAssetPath"/> に作ります。Undo できます。書き込んだ表を返します。
        /// </summary>
        public static OmniCustomShaderConversionConfirmations Confirm(
            Shader source, string kind, string sourceFingerprint, string outputFingerprint)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (string.IsNullOrEmpty(sourceFingerprint)) throw new ArgumentException("sourceFingerprint is empty.", nameof(sourceFingerprint));
            OmniCustomShaderConversionConfirmations registry = FindRegistryWithEntry(source, out Entry existing);
            if (registry == null)
            {
                registry = FirstOrCreateRegistry();
                Undo.RecordObject(registry, "Confirm Custom Shader Conversion");
                existing = new Entry { source = source };
                registry.entries.Add(existing);
            }
            else
            {
                Undo.RecordObject(registry, "Confirm Custom Shader Conversion");
            }

            existing.kind = kind;
            existing.sourceFingerprint = sourceFingerprint;
            existing.outputFingerprint = outputFingerprint ?? string.Empty;
            existing.judgeSchema = CurrentJudgeSchema;
            existing.confirmedUtc = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            Save(registry);
            return registry;
        }

        /// <summary>
        /// 元の Shader の確認済みを全ての表から外します（青へ戻ります）。承認した検出は残します。Undo できます。
        /// 確認を外した件数を返します。
        /// </summary>
        public static int Unconfirm(Shader source)
        {
            if (source == null) return 0;
            int removed = 0;
            foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
            {
                if (!registry.entries.Exists(entry => entry != null && entry.source == source && entry.IsConfirmed)) continue;
                Undo.RecordObject(registry, "Remove Custom Shader Conversion Confirmation");
                foreach (Entry entry in registry.entries)
                {
                    if (entry == null || entry.source != source || !entry.IsConfirmed) continue;
                    ClearConfirmation(entry);
                    removed++;
                }

                registry.entries.RemoveAll(IsEmpty);
                Save(registry);
            }

            return removed;
        }

        /// <summary>全ての表の確認済みを外します。承認した検出は残します。Undo できます。外した件数を返します。</summary>
        public static int UnconfirmAll()
        {
            int removed = 0;
            foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
                removed += registry.ClearConfirmations();
            return removed;
        }

        /// <summary>この表の確認済みを全て外します（承認した検出は残します）。Undo できます。外した件数を返します。</summary>
        public int ClearConfirmations()
        {
            int count = entries.FindAll(entry => entry != null && entry.IsConfirmed).Count;
            if (count == 0) return 0;
            Undo.RecordObject(this, "Clear Custom Shader Conversion Confirmations");
            foreach (Entry entry in entries)
            {
                if (entry != null && entry.IsConfirmed) ClearConfirmation(entry);
            }

            entries.RemoveAll(IsEmpty);
            Save(this);
            return count;
        }

        /// <summary>この表の全ての項目（確認と承認）を消します。Undo できます。消した項目の数を返します。</summary>
        public int Clear()
        {
            int count = entries.Count;
            if (count == 0) return 0;
            Undo.RecordObject(this, "Clear Custom Shader Conversion Confirmations");
            entries.Clear();
            Save(this);
            return count;
        }

        // ── 検出の承認 ───────────────────────────────────────

        /// <summary>
        /// 機械判定の検出（<c>OmniJudgeSilentHit.fingerprint</c>）を「誤り」と承認します。確認済みでなくても記録できます。
        /// 既に承認済みなら何もせず false を返します。Undo できます。
        /// </summary>
        public static bool ApproveSilentHit(Shader source, string kind, string hitFingerprint)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (string.IsNullOrEmpty(hitFingerprint)) return false;
            OmniCustomShaderConversionConfirmations registry = FindRegistryWithEntry(source, out Entry entry);
            if (entry != null && entry.approvedSilentHits.Contains(hitFingerprint)) return false;
            if (registry == null)
            {
                registry = FirstOrCreateRegistry();
                Undo.RecordObject(registry, "Approve Custom Shader Detection");
                entry = new Entry { source = source, kind = kind };
                registry.entries.Add(entry);
            }
            else
            {
                Undo.RecordObject(registry, "Approve Custom Shader Detection");
            }

            entry.approvedSilentHits.Add(hitFingerprint);
            Save(registry);
            return true;
        }

        /// <summary>承認した検出を取り消します（検出が戻ります）。取り消せたら true。Undo できます。</summary>
        public static bool RevokeSilentHit(Shader source, string hitFingerprint)
        {
            if (source == null || string.IsNullOrEmpty(hitFingerprint)) return false;
            bool revoked = false;
            foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
            {
                if (!registry.entries.Exists(entry => entry != null && entry.source == source &&
                        entry.approvedSilentHits.Contains(hitFingerprint)))
                    continue;
                Undo.RecordObject(registry, "Revoke Custom Shader Detection Approval");
                foreach (Entry entry in registry.entries)
                {
                    if (entry == null || entry.source != source) continue;
                    if (entry.approvedSilentHits.RemoveAll(value => value == hitFingerprint) > 0) revoked = true;
                }

                registry.entries.RemoveAll(IsEmpty);
                Save(registry);
            }

            return revoked;
        }

        /// <summary>
        /// 元の Shader で承認済みの検出の指紋を集めます（機械判定の <c>JudgeOptions.approvedSilentHits</c> に渡します）。
        /// 承認が1件も無ければ false で、<paramref name="fingerprints"/> は空の集合です。
        /// </summary>
        public static bool TryGetApprovedFingerprints(string sourcePath, out HashSet<string> fingerprints)
        {
            fingerprints = new HashSet<string>(StringComparer.Ordinal);
            Shader source = LoadSource(sourcePath);
            if (source == null) return false;
            foreach (Entry entry in FindEntries(source))
            {
                foreach (string value in entry.approvedSilentHits)
                {
                    if (!string.IsNullOrEmpty(value)) fingerprints.Add(value);
                }
            }

            return fingerprints.Count > 0;
        }

        /// <summary>プロジェクトの全ての表で、項目（確認と承認）の数です。</summary>
        public static int CountAll()
        {
            int count = 0;
            foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
                count += registry.entries.Count;
            return count;
        }

        // ── 表の探索 ─────────────────────────────────────────

        private static Shader LoadSource(string sourcePath)
        {
            return string.IsNullOrEmpty(sourcePath) ? null : AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
        }

        private static bool IsEmpty(Entry entry)
        {
            return entry == null || (!entry.IsConfirmed && entry.approvedSilentHits.Count == 0);
        }

        private static void ClearConfirmation(Entry entry)
        {
            entry.sourceFingerprint = string.Empty;
            entry.outputFingerprint = string.Empty;
            entry.judgeSchema = 0;
            entry.confirmedUtc = string.Empty;
        }

        private static List<Entry> FindEntries(Shader source)
        {
            var found = new List<Entry>();
            foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
            {
                foreach (Entry entry in registry.entries)
                {
                    if (entry != null && entry.source == source) found.Add(entry);
                }
            }

            return found;
        }

        private static OmniCustomShaderConversionConfirmations FindRegistryWithEntry(Shader source, out Entry entry)
        {
            foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
            {
                entry = registry.entries.Find(candidate => candidate != null && candidate.source == source);
                if (entry != null) return registry;
            }

            entry = null;
            return null;
        }

        private static IEnumerable<OmniCustomShaderConversionConfirmations> LoadRegistries()
        {
            foreach (string guid in RegistryGuids())
            {
                var registry = AssetDatabase.LoadAssetAtPath<OmniCustomShaderConversionConfirmations>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (registry != null) yield return registry;
            }
        }

        private static OmniCustomShaderConversionConfirmations FirstOrCreateRegistry()
        {
            foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
                return registry;

            string folder = Path.GetDirectoryName(DefaultAssetPath).Replace('\\', '/');
            EnsureFolder(folder);
            var created = CreateInstance<OmniCustomShaderConversionConfirmations>();
            AssetDatabase.CreateAsset(created, DefaultAssetPath);
            Undo.RegisterCreatedObjectUndo(created, "Create Custom Shader Conversion Confirmations");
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

        private static void Save(OmniCustomShaderConversionConfirmations registry)
        {
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssetIfDirty(registry);
            NotifyChanged();
        }

        // 確認・承認・解除は、その場でファイルへ保存する（Git で共有するため）。Undo／Redo はメモリ上の表だけを戻すので、
        // ファイルも同じ内容にそろえる。そろえないと、画面は確認済みなのにファイルは空、という食い違いが残る。
        [InitializeOnLoadMethod]
        private static void SaveAfterUndoRedo()
        {
            Undo.undoRedoPerformed += () =>
            {
                // 表に関係のない Undo では何もしない（保存も通知もしない）。
                bool changed = false;
                foreach (OmniCustomShaderConversionConfirmations registry in LoadRegistries())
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
                s_RegistryGuids = AssetDatabase.FindAssets("t:" + nameof(OmniCustomShaderConversionConfirmations));
            return s_RegistryGuids;
        }
    }
}
