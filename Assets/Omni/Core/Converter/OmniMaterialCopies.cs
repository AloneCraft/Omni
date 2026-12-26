using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// その場でシェーダーを替えられない Material（Unity の組み込み、パッケージ、モデルやフォントの中、Variant など）の代わりに、
    /// 参照させる写しです。写しの名前と GUID は、元の GUID と、元のファイルの中の番号だけから計算します。元との対応を記録しないので、
    /// 写しが消えても同じ GUID で作り直せて、Scene や Prefab に残った参照が戻ります。
    /// </summary>
    internal static class OmniMaterialCopies
    {
        internal enum Kind
        {
            /// <summary>対数用シェーダーの写しです。</summary>
            Radial = 1,
            /// <summary>変換できない Material の代わりに出す、診断表示の写しです。</summary>
            Diagnostic = 2,
        }

        internal readonly struct Copy
        {
            internal Copy(Kind kind, Material material, Material original)
            {
                Kind = kind;
                Material = material;
                Original = original;
            }

            internal Kind Kind { get; }
            internal Material Material { get; }
            /// <summary>元の Material です。Project から消えていれば null です。</summary>
            internal Material Original { get; }
        }

        // 写しの GUID の先頭です。写しのファイルが無くても、参照の文字だけで写しだと分かるように決めてあります。
        private const string Mark = "0a1dc0b";
        private const int GuidLength = 32;
        private const long MaterialFileId = 2100000;
        private static readonly byte[] s_MarkBytes = Encoding.ASCII.GetBytes("guid: " + Mark);
        private static readonly Kind[] s_Kinds = { Kind.Radial, Kind.Diagnostic };
        // 元の番号から Material を引く表です。番号の意味は変わらないので、Material が生きている間は使い回せます。
        private static readonly Dictionary<string, Material> s_Originals = new Dictionary<string, Material>(StringComparer.Ordinal);
        private static string s_RootForTests;

        /// <summary>試験の間だけ、写しを別のフォルダーへ作ります。GUID も変わるので、Project の写しとぶつかりません。</summary>
        internal static void SetRootForTests(string root) => s_RootForTests = root;

        internal static bool HasRootForTests => s_RootForTests != null;

        internal static string Folder(Kind kind)
        {
            string folder = kind == Kind.Radial
                ? OmniGeneratedAssetPaths.ManagedBuiltInMaterialRoot : OmniGeneratedAssetPaths.ManagedDiagnosticMaterialRoot;
            return s_RootForTests == null ? folder : s_RootForTests + folder.Substring(OmniGeneratedAssetPaths.UserDataRoot.Length);
        }

        /// <summary>元の GUID と中の番号から、写しの GUID を計算します（純関数）。</summary>
        internal static string ComputeGuid(Kind kind, string sourceGuid, long sourceId) =>
            Mark + ((int)kind).ToString(CultureInfo.InvariantCulture) + OmniVfxCopyLedger.Hash(
                "omni-material-copy|" + s_RootForTests + "|" + Key(sourceGuid, sourceId)).Substring(Mark.Length + 1);

        /// <summary>写しなら、種類と元を返します。元が Project から消えていれば、元は null です。</summary>
        internal static bool TryGetCopy(Material material, out Copy copy)
        {
            copy = default;
            if (material == null || !TryParse(AssetDatabase.GetAssetPath(material), out Kind kind, out string guid, out long id)) return false;
            copy = new Copy(kind, material, Load(guid, id));
            return true;
        }

        /// <summary>写しのパスから、種類と、元の GUID と中の番号を返します（純関数）。</summary>
        internal static bool TryParse(string path, out Kind kind, out string sourceGuid, out long sourceId)
        {
            sourceGuid = null;
            sourceId = 0;
            kind = default;
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (Kind candidate in s_Kinds)
            {
                if (!path.StartsWith(Folder(candidate) + "/", StringComparison.OrdinalIgnoreCase)) continue;
                kind = candidate;
                string name = Path.GetFileNameWithoutExtension(path);
                if (name.Length <= GuidLength + 1 || name[GuidLength] != '_' ||
                    !long.TryParse(name.Substring(GuidLength + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out sourceId))
                    return false;
                sourceGuid = name.Substring(0, GuidLength);
                return true;
            }
            return false;
        }

        /// <summary>元の Material の写しを返します。無ければ null です。</summary>
        internal static Material Find(Kind kind, Material original)
        {
            if (!TryGetId(original, out string guid, out long id)) return null;
            string path = AssetDatabase.GUIDToAssetPath(ComputeGuid(kind, guid, id));
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        /// <summary>
        /// 対象の Material に関わる写しを返します。写しそのものと、写しの元のどちらを渡しても見つかります。null なら、全部の写しです。
        /// </summary>
        internal static List<Copy> Collect(IEnumerable<Material> materials)
        {
            var copies = new List<Copy>();
            var seen = new HashSet<Material>();
            if (materials == null)
            {
                foreach (Kind kind in s_Kinds) copies.AddRange(Enumerate(kind));
                return copies;
            }
            foreach (Material material in materials)
            {
                if (material == null) continue;
                if (TryGetCopy(material, out Copy self))
                {
                    if (seen.Add(material)) copies.Add(self);
                    continue;
                }
                foreach (Kind kind in s_Kinds)
                {
                    Material copy = Find(kind, material);
                    if (copy != null && seen.Add(copy)) copies.Add(new Copy(kind, copy, material));
                }
            }
            return copies;
        }

        internal static IEnumerable<Copy> Enumerate(Kind kind)
        {
            string folder = Folder(kind);
            if (!AssetDatabase.IsValidFolder(folder)) yield break;
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
                if (TryGetCopy(AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)), out Copy copy))
                    yield return copy;
        }

        /// <summary>
        /// 写しの中身を保存します。写しがあれば中身だけを替え、無ければ計算した GUID で作ります。渡した中身は使い切ります。
        /// </summary>
        /// <param name="contents">写しの種類、中身、元です。</param>
        /// <param name="created">新しく作った写しを足します（null 可）。</param>
        /// <returns>渡した順の写しです。</returns>
        internal static List<Material> Write(IReadOnlyList<Copy> contents, ICollection<Material> created)
        {
            var results = new List<Material>(contents.Count);
            if (contents.Count == 0) return results;
            var additions = new HashSet<int>();
            foreach (Copy content in contents)
            {
                if (!TryGetId(content.Original, out _, out _))
                    throw new InvalidOperationException("Material has no stable GUID/local ID: " + content.Original.name);
                if (Find(content.Kind, content.Original) == null) additions.Add(results.Count);
                OmniGuidManifest.EnsureAssetFolder(Folder(content.Kind) + "/copy.mat");
                results.Add(null);
            }

            // CreateAsset は計算した GUID を使わず、1 件ごとに Project 全体を調べ直します。空の Material を計算した GUID で置き、
            // まとめて 1 回で取り込んでから、中身を入れます。
            if (additions.Count > 0)
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (int index in additions) WriteEmpty(contents[index]);
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                }
            }

            // 保存も 1 件ごとに Project 全体を調べ直すので、まとめます。
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int index = 0; index < contents.Count; index++)
                {
                    Material copy = Find(contents[index].Kind, contents[index].Original);
                    if (copy == null) throw new IOException("Could not create the Omni copy of a Material: " + contents[index].Original.name);
                    bool isNew = additions.Contains(index);
                    if (isNew) created?.Add(copy);
                    Overwrite(copy, contents[index].Material, recordUndo: !isNew);
                    results[index] = copy;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            return results;
        }

        private static void WriteEmpty(Copy content)
        {
            TryGetId(content.Original, out string guid, out long id);
            string name = Key(guid, id), path = Folder(content.Kind) + "/" + name + ".mat", file = Path.GetFullPath(path);
            File.WriteAllText(file + ".meta", "fileFormatVersion: 2\nguid: " + ComputeGuid(content.Kind, guid, id) +
                "\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: " + MaterialFileId + "\n  userData: \n" +
                "  assetBundleName: \n  assetBundleVariant: \n");
            File.WriteAllText(file, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!21 &" + MaterialFileId +
                "\nMaterial:\n  serializedVersion: 8\n  m_Name: " + name + "\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }

        private static void Overwrite(Material existing, Material content, bool recordUndo)
        {
            content.name = existing.name;
            // 元の Material に無い値を、読むことで Shader の初期値に補わせます。補わないと、写しを一度も読まずに変えた値を、
            // Unity が保存のときに初期値で上書きします。写しへ入れた後に読むと、URP が描画順とキーワードを変えます。
            content.HasProperty("_BaseColor");
            if (!string.Equals(EditorJsonUtility.ToJson(existing), EditorJsonUtility.ToJson(content), StringComparison.Ordinal))
            {
                if (recordUndo) Undo.RecordObject(existing, "Omni: Update Material Copy");
                EditorUtility.CopySerialized(content, existing);
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssetIfDirty(existing);
            }
            UnityEngine.Object.DestroyImmediate(content);
        }

        /// <summary>
        /// ファイルの文字に参照が残っているのに、写しのファイルが無い GUID と、それを指す資産を返します
        /// （Assets/Radial を消した、別の PC で開いたなど）。
        /// </summary>
        internal static List<KeyValuePair<string, string>> FindMissing(IEnumerable<string> assetPaths)
        {
            var referenced = new ConcurrentDictionary<KeyValuePair<string, string>, bool>();
            int degree = Math.Max(1, Math.Min(8, Environment.ProcessorCount / 2));
            Parallel.ForEach(new List<string>(assetPaths), new ParallelOptions { MaxDegreeOfParallelism = degree }, path =>
            {
                string file = UnityAssetPathResolver.GetIoPath(Path.GetFullPath(path));
                if (!File.Exists(file)) return;
                ReadOnlySpan<byte> rest = File.ReadAllBytes(file);
                int prefix = s_MarkBytes.Length - Mark.Length;
                for (int at = rest.IndexOf(s_MarkBytes); at >= 0; at = rest.IndexOf(s_MarkBytes))
                {
                    rest = rest.Slice(at + prefix);
                    if (rest.Length < GuidLength) return;
                    referenced.TryAdd(new KeyValuePair<string, string>(Encoding.ASCII.GetString(rest.Slice(0, GuidLength)), path), true);
                    rest = rest.Slice(GuidLength);
                }
            });

            var missing = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, string> reference in referenced.Keys)
                if (!OmniMissingShaderCopies.Exists(reference.Key)) missing.Add(reference);
            return missing;
        }

        /// <summary>
        /// 写しの GUID から、元の Material を探します。全部の Material の番号から写しの GUID を計算して比べます。
        /// 返す写しの <see cref="Copy.Material"/> は null です。
        /// </summary>
        internal static List<Copy> FindOriginals(HashSet<string> copyGuids)
        {
            var found = new List<Copy>();
            if (copyGuids.Count == 0) return found;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in EnumerateMaterialPaths())
            {
                if (found.Count == copyGuids.Count) break;
                if (!seen.Add(path) || RadialSourceResolver.IsGeneratedPath(path) || !MayContain(path, copyGuids)) continue;
                foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (!(asset is Material material) || !TryGetId(material, out string guid, out long id)) continue;
                    foreach (Kind kind in s_Kinds)
                        if (copyGuids.Contains(ComputeGuid(kind, guid, id))) found.Add(new Copy(kind, null, material));
                }
            }
            return found;
        }

        // .mat の中の番号は決まっているので、読み込まずに計算だけで外せます。
        private static bool MayContain(string path, HashSet<string> copyGuids)
        {
            if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return true;
            string guid = AssetDatabase.AssetPathToGUID(path);
            foreach (Kind kind in s_Kinds)
                if (copyGuids.Contains(ComputeGuid(kind, guid, MaterialFileId))) return true;
            return false;
        }

        private static IEnumerable<string> EnumerateMaterialPaths()
        {
            yield return "Resources/unity_builtin_extra";
            yield return "Library/unity default resources";
            foreach (string guid in AssetDatabase.FindAssets("t:Material")) yield return AssetDatabase.GUIDToAssetPath(guid);
        }

        private static Material Load(string guid, long id)
        {
            string key = Key(guid, id);
            if (s_Originals.TryGetValue(key, out Material known) && known != null) return known;
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) return null;
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (!(asset is Material material) || !TryGetId(material, out _, out long candidate) || candidate != id) continue;
                s_Originals[key] = material;
                return material;
            }
            return null;
        }

        private static bool TryGetId(Material material, out string guid, out long id)
        {
            guid = null;
            id = 0;
            return material != null && EditorUtility.IsPersistent(material) &&
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out guid, out id) && !string.IsNullOrEmpty(guid);
        }

        private static string Key(string guid, long id) => guid.ToLowerInvariant() + "_" + id.ToString(CultureInfo.InvariantCulture);
    }
}
