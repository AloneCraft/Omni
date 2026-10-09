using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// プロジェクトの全ての VFX（<c>t:VisualEffectAsset</c>、Packages を含む）のうち、Radial のパッチの無いものを数えます
    /// （Omni Manager の Shaders タブの「パッチの無い VFX N 件」）。
    /// <para>
    /// 判定は <see cref="RadialVfxBackend.CountPatchedShaders"/>（描画シェーダーがパッチの目印を公開しているか）と同じです。
    /// 自動で当てるのは使う VFX（<see cref="RadialVfxUsage"/>）だけなので、ここに残る件数は、Resources・Addressables・コードからだけ
    /// 読み込むとパッチ無しで描かれる（Fail Open）VFX の候補です。
    /// </para>
    /// <para>
    /// 資産ごとの結果は <see cref="SessionState"/> に残し、取り込み・削除・移動のあった <c>.vfx</c>（<see cref="RadialVfxAssetPostprocessor"/>
    /// が知らせる）と、新しく見つかった <c>.vfx</c> だけを読み直します。ドメインの読み直しのたびに全ての VFX を読み込まないためです。
    /// 数え直しは描画（OnGUI）の中では行わず、<see cref="RequestUpdate"/> が次の Editor の更新に回します。
    /// </para>
    /// </summary>
    internal static class RadialVfxPatchCensus
    {
        private const string SessionKey = "Omni.RadialVfxPatchCensus/1";

        /// <summary>数えた結果です。</summary>
        internal sealed class Result
        {
            public int Total;
            /// <summary>パッチの無い VFX のパス（Ordinal の順）。</summary>
            public readonly List<string> Unpatched = new List<string>();
            public bool HookInstalled;
            public string HookFault;
        }

        /// <summary>資産1つの描画シェーダーの数と、そのうちパッチの目印を公開している数です。</summary>
        internal readonly struct AssetCount
        {
            public readonly string Path;
            public readonly int RenderShaders;
            public readonly int PatchedShaders;

            public AssetCount(string path, int renderShaders, int patchedShaders)
            {
                Path = path;
                RenderShaders = renderShaders;
                PatchedShaders = patchedShaders;
            }

            /// <summary>描画シェーダーのどれかにパッチが無ければ true です（描画シェーダーの無い資産は 0/0 で、パッチの無い資産に数えません）。</summary>
            public bool IsUnpatched => PatchedShaders < RenderShaders;
        }

        private static Result s_Current;
        private static bool s_UpdateScheduled;
        private static Store s_Store;

        /// <summary>数え終わった結果です。まだ数えていない、または取り込みで古くなったら null です。</summary>
        internal static Result Current => s_Current;

        /// <summary>結果が変わったときに呼ばれます（Manager の再描画）。</summary>
        internal static event Action Changed;

        /// <summary>資産ごとの結果から件数をまとめます（純関数）。パスは Ordinal の順にそろえます。</summary>
        internal static Result Summarize(IEnumerable<AssetCount> counts, bool hookInstalled, string hookFault)
        {
            var result = new Result { HookInstalled = hookInstalled, HookFault = hookFault };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (counts != null)
            {
                foreach (AssetCount count in counts)
                {
                    if (string.IsNullOrEmpty(count.Path) || !seen.Add(count.Path)) continue;
                    result.Total++;
                    if (count.IsUnpatched) result.Unpatched.Add(count.Path);
                }
            }

            result.Unpatched.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>結果が無ければ、次の Editor の更新で数え直すよう頼みます（描画の中から呼んでよい）。</summary>
        internal static void RequestUpdate()
        {
            if (s_Current != null || s_UpdateScheduled) return;
            s_UpdateScheduled = true;
            EditorApplication.delayCall += UpdateWhenIdle;
        }

        /// <summary>
        /// 取り込み・削除・移動のあった VFX の結果を捨て、次に数え直すまで <see cref="Current"/> を null にします
        /// （<see cref="RadialVfxAssetPostprocessor"/> から呼びます。新しく作られた VFX も、次の数え直しで見つかります）。
        /// </summary>
        internal static void Forget(IEnumerable<string> paths)
        {
            if (paths == null) return;
            var vfx = new List<string>();
            foreach (string path in paths)
            {
                if (RadialVfxUsage.IsVfxPath(path)) vfx.Add(path.Replace('\\', '/'));
            }

            if (vfx.Count == 0) return;
            Store store = LoadStore();
            foreach (string path in vfx) store.Remove(path);
            SaveStore(store);
            s_Current = null;
            Changed?.Invoke();
        }

        /// <summary>
        /// 今の結果を数えます（結果の無い資産だけを読み込みます）。Play 中、コンパイル中、取り込み中は数えずに今の結果を返します。
        /// </summary>
        internal static Result Recount()
        {
            if (Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating) return s_Current;
            Store store = LoadStore();
            string hash = RadialVfxImportHook.DependencyHash.ToString();
            bool installed = RadialVfxImportHook.IsInstalled;
            if (!string.Equals(store.Hash, hash, StringComparison.Ordinal) || store.Installed != installed)
            {
                // 依存の hash かフックの状態が変わったら、全てを数え直します（安全側）。
                store = new Store { Hash = hash, Installed = installed };
            }

            string[] guids = AssetDatabase.FindAssets("t:VisualEffectAsset");
            var present = new HashSet<string>(StringComparer.Ordinal);
            var counts = new List<AssetCount>(guids.Length);
            for (int index = 0; index < guids.Length; index++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[index]);
                if (!RadialVfxUsage.IsVfxPath(path) || !present.Add(path)) continue;
                if (!store.TryGet(path, out bool unpatched))
                {
                    VisualEffectAsset asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                    if (asset == null) continue;
                    RadialVfxBackend.CountPatchedShaders(asset, out int renderShaders, out int patchedShaders);
                    unpatched = patchedShaders < renderShaders;
                    store.Set(path, unpatched);
                }

                counts.Add(new AssetCount(path, 1, unpatched ? 0 : 1));
            }

            store.RemoveMissing(present);
            SaveStore(store);
            s_Current = Summarize(counts, installed, RadialVfxImportHook.Fault);
            Changed?.Invoke();
            return s_Current;
        }

        /// <summary>
        /// パッチの無い VFX を全て、1回の Asset Pipeline の Refresh で取り込み直します（<see cref="RadialVfxBackend.ForceReimport"/>）。
        /// 取り込み直してもパッチが付かない資産（patcher が対応しない出力を含む）は <paramref name="stillUnpatched"/> に返します。
        /// 使う VFX の状態（<see cref="RadialVfxBackend"/> の LastError）は変えません（使わない VFX の失敗で切替を止めないため）。
        /// </summary>
        internal static bool ReimportUnpatched(out int reimported, out List<string> stillUnpatched, out string error)
        {
            reimported = 0;
            stillUnpatched = new List<string>();
            error = null;
            if (!RadialVfxImportHook.IsInstalled)
            {
                error = RadialVfxImportHook.Fault ?? OmniL10n.Tr("The VFX import hook is not installed.");
                return false;
            }

            s_Current = null;
            Result before = Recount();
            if (before == null)
            {
                error = OmniL10n.Tr("Cannot run during Play Mode or compilation.");
                return false;
            }

            if (before.Unpatched.Count == 0)
            {
                return true;
            }

            RadialVfxImportHook.RefreshDependency();
            var targets = new List<string>(before.Unpatched);
            RadialVfxBackend.ForceReimport(targets);
            reimported = targets.Count;

            // 取り込みの結果は ForceReimport から戻った後で読み直します（まとめている間は読めないため）。
            foreach (string path in targets)
            {
                VisualEffectAsset asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                if (asset == null) continue;
                RadialVfxBackend.CountPatchedShaders(asset, out int renderShaders, out int patchedShaders);
                if (patchedShaders < renderShaders) stillUnpatched.Add(path);
            }

            Forget(targets);
            Recount();
            return true;
        }

        private static void UpdateWhenIdle()
        {
            s_UpdateScheduled = false;
            if (Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                s_UpdateScheduled = true;
                EditorApplication.delayCall += UpdateWhenIdle;
                return;
            }

            Recount();
        }

        private static Store LoadStore()
        {
            if (s_Store != null) return s_Store;
            s_Store = new Store();
            string json = SessionState.GetString(SessionKey, string.Empty);
            if (string.IsNullOrEmpty(json)) return s_Store;
            try
            {
                StoreSnapshot snapshot = JsonUtility.FromJson<StoreSnapshot>(json);
                if (snapshot != null) s_Store = Store.From(snapshot);
            }
            catch (ArgumentException)
            {
                // 壊れた写しは捨てて数え直します。
                SessionState.EraseString(SessionKey);
            }

            return s_Store;
        }

        private static void SaveStore(Store store)
        {
            s_Store = store;
            SessionState.SetString(SessionKey, JsonUtility.ToJson(store.ToSnapshot()));
        }

        private sealed class Store
        {
            public string Hash = string.Empty;
            public bool Installed;
            private readonly Dictionary<string, bool> m_Unpatched = new Dictionary<string, bool>(StringComparer.Ordinal);

            public bool TryGet(string path, out bool unpatched) => m_Unpatched.TryGetValue(path, out unpatched);

            public void Set(string path, bool unpatched) => m_Unpatched[path] = unpatched;

            public bool Remove(string path) => m_Unpatched.Remove(path);

            public void RemoveMissing(HashSet<string> present)
            {
                var missing = new List<string>();
                foreach (string path in m_Unpatched.Keys)
                {
                    if (!present.Contains(path)) missing.Add(path);
                }

                foreach (string path in missing) m_Unpatched.Remove(path);
            }

            public StoreSnapshot ToSnapshot()
            {
                var snapshot = new StoreSnapshot { hash = Hash, installed = Installed };
                var paths = new List<string>(m_Unpatched.Keys);
                paths.Sort(StringComparer.Ordinal);
                foreach (string path in paths)
                {
                    snapshot.paths.Add(path);
                    snapshot.unpatched.Add(m_Unpatched[path]);
                }

                return snapshot;
            }

            public static Store From(StoreSnapshot snapshot)
            {
                var store = new Store { Hash = snapshot.hash ?? string.Empty, Installed = snapshot.installed };
                int count = Math.Min(snapshot.paths?.Count ?? 0, snapshot.unpatched?.Count ?? 0);
                for (int index = 0; index < count; index++)
                {
                    string path = snapshot.paths[index];
                    if (!string.IsNullOrEmpty(path)) store.m_Unpatched[path] = snapshot.unpatched[index];
                }

                return store;
            }
        }

        [Serializable]
        private sealed class StoreSnapshot
        {
            public string hash;
            public bool installed;
            public List<string> paths = new List<string>();
            public List<bool> unpatched = new List<bool>();
        }
    }
}
