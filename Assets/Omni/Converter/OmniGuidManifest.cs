using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// <c>Assets/Omni/Generated/</c> 配下の生成物パス→GUID の対応を記録する、
    /// gitignore 対象<b>外</b>のマニフェストです。
    /// <para>
    /// <c>Assets/Omni/Generated/</c> はディスク上のキャッシュとして丸ごと削除・
    /// 再生成できますが、削除後に再生成すると <see cref="AssetDatabase.CreateAsset"/>
    /// は新しい GUID を発行します。シーンファイルは committed であり、生成物への
    /// 参照が GUID で焼き込まれているため、削除→再生成のたびにシーン参照が
    /// 永久に壊れる事故が起きていました（2026-08-01 のTerminalScene破損の根本原因）。
    /// </para>
    /// <para>
    /// Unity は、アセットをインポートする前に <c>.meta</c> ファイルが既に存在していれば
    /// そこに書かれた GUID を採用します。このマニフェストは「このパスには過去このGUIDを
    /// 割り当てた」という記録を git 管理下に置き、次回生成時に同じ GUID の <c>.meta</c> を
    /// 先に書き込むことで、フォルダを丸ごと消して作り直しても GUID が再現されるようにします。
    /// </para>
    /// </summary>
    internal static class OmniGuidManifest
    {
        private const string ManifestPath = "Assets/Omni/Generated.manifest.json";

        [Serializable]
        private class Entry
        {
            public string path;
            public string guid;
        }

        [Serializable]
        private class ManifestData
        {
            public List<Entry> entries = new();
        }

        private static Dictionary<string, string> s_Lookup;
        private static bool s_Dirty;

        private static void EnsureLoaded()
        {
            if (s_Lookup != null) return;

            s_Lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string fullPath = Path.GetFullPath(ManifestPath);
            if (!File.Exists(fullPath)) return;

            try
            {
                var data = JsonUtility.FromJson<ManifestData>(File.ReadAllText(fullPath));
                if (data?.entries == null) return;

                foreach (Entry e in data.entries)
                {
                    if (!string.IsNullOrEmpty(e.path) && !string.IsNullOrEmpty(e.guid))
                        s_Lookup[e.path] = e.guid;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OmniGuidManifest] マニフェスト読込に失敗しました。空として扱います: {ex.Message}");
            }
        }

        /// <summary>
        /// 出力先パスに記録済みの GUID があれば、生成前に <c>.meta</c> を書き込んで固定します。
        /// 既に <c>.meta</c> が存在する場合（既存アセットの上書き更新時）は何もしません。
        /// 生成本体（.mat / .shader ファイル自体）を書き込む<b>前</b>に呼ぶこと。
        /// </summary>
        public static void PinGuidIfKnown(string dstPath)
        {
            EnsureLoaded();
            if (!s_Lookup.TryGetValue(dstPath, out string guid))
                return;

            string metaPath = Path.GetFullPath(dstPath) + ".meta";
            if (File.Exists(metaPath))
                return;

            string ext = Path.GetExtension(dstPath);
            bool isShader = ext.Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".shadergraph", StringComparison.OrdinalIgnoreCase);
            string content = isShader ? BuildShaderMeta(guid) : BuildMaterialMeta(guid);

            File.WriteAllText(metaPath, content);
        }

        private static string BuildMaterialMeta(string guid) =>
            "fileFormatVersion: 2\n" +
            $"guid: {guid}\n" +
            "NativeFormatImporter:\n" +
            "  externalObjects: {}\n" +
            "  mainObjectFileID: 2100000\n" +
            "  userData: \n" +
            "  assetBundleName: \n" +
            "  assetBundleVariant: \n";

        private static string BuildShaderMeta(string guid) =>
            "fileFormatVersion: 2\n" +
            $"guid: {guid}\n" +
            "ShaderImporter:\n" +
            "  externalObjects: {}\n" +
            "  defaultTextures: []\n" +
            "  nonModifiableTextures: []\n" +
            "  userData: \n" +
            "  assetBundleName: \n" +
            "  assetBundleVariant: \n";

        /// <summary>
        /// 生成完了後、実際に割り当てられた GUID を記録します（新規・既存どちらでも呼んでよい。
        /// 既存アセットの上書き更新時に呼べば、まだマニフェストに無い過去の生成物を
        /// 自然に取り込んでいけます）。<see cref="SaveIfDirty"/> を呼ぶまでは
        /// メモリ上に保持されるだけです。
        /// </summary>
        public static void RecordGuid(string dstPath, UnityEngine.Object asset)
        {
            EnsureLoaded();
            if (asset == null || string.IsNullOrEmpty(dstPath)) return;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long _))
                return;
            if (string.IsNullOrEmpty(guid)) return;

            if (s_Lookup.TryGetValue(dstPath, out string existing) && existing == guid)
                return;

            s_Lookup[dstPath] = guid;
            s_Dirty = true;
        }

        /// <summary>
        /// 変更があればマニフェストをディスクへ保存します。大量生成のバッチ処理の
        /// 最後に1回呼ぶ想定です（1件ごとに保存すると遅いため）。
        /// </summary>
        public static void SaveIfDirty()
        {
            if (!s_Dirty || s_Lookup == null) return;

            var data = new ManifestData();
            var paths = new List<string>(s_Lookup.Keys);
            paths.Sort(StringComparer.Ordinal);
            foreach (string path in paths)
                data.entries.Add(new Entry { path = path, guid = s_Lookup[path] });

            string json = JsonUtility.ToJson(data, true);
            string fullPath = Path.GetFullPath(ManifestPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath) ?? ".");
            File.WriteAllText(fullPath, json);
            s_Dirty = false;

            AssetDatabase.ImportAsset(ManifestPath, ImportAssetOptions.ForceUpdate);
        }
    }
}
