using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Converter
{
    /// <summary>
    /// Material を標準と対数で行き来させるために、シェーダーの欄だけを替えます。描画順・キーワード・Pass・保存値には触らないので、
    /// 元の状態の控えは要りません。元のシェーダーは、対数用シェーダーの GUID から逆算します（<see cref="OmniGeneratedShaderGuid"/>）。
    /// </summary>
    internal static class OmniMaterialShaderField
    {
        // 対数用シェーダーだけが宣言する値です。標準の Material に残っていてはいけません。
        private const string RadialValuePrefix = "_RadialGlobal_";
        private static readonly string[] s_SavedArrays = { "m_TexEnvs", "m_Ints", "m_Floats", "m_Colors" };
        private static readonly Regex s_Field = new Regex(
            // 長い行は、古い Unity が type の前で折り返しています。折り返しも元のまま残します。
            @"^(  m_Shader: )\{fileID: -?[0-9]+, guid: ([0-9a-f]{32})(,\s+)type: 3\}", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        // 1 バイトを 1 文字として読み書きし、欄のほかを 1 バイトも変えません（改行の種類も保ちます）。
        private static readonly Encoding s_Bytes = Encoding.GetEncoding(28591);

        /// <summary>
        /// Assets の Material が対数用シェーダーに切り替わっていれば、元のシェーダーを返します。Omni が作った写しと Variant は、
        /// 欄を替えずに参照を差し替えるので false です。
        /// </summary>
        internal static bool TryGetOriginal(Material material, out Shader original)
        {
            original = null;
            if (material == null || material.isVariant) return false;
            string path = AssetDatabase.GetAssetPath(material);
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || RadialSourceResolver.IsGeneratedPath(path)) return false;
            if (OmniExternalShaderTargets.TryResolveSource(material, out original)) return true;

            Shader shader = material.shader;
            if (IsMissing(shader))
                // 対数用シェーダーが消えている（Assets/Radial を入れずに受け取ったなど）ときは、ファイルに残る GUID から逆算します。
                return TryRead(path, out _, out Match field) && OmniGeneratedShaderGuid.TryFindSource(field.Groups[2].Value, out original);
            return OmniShaderCatalogResolver.TryResolveSource(shader, out original, out _) ||
                OmniGeneratedShaderGuid.TryFindSource(shader, out original);
        }

        /// <summary>
        /// Assets の中で、対数用シェーダーか、見つからないシェーダーを使っている Material です。先に依存先のパスだけを見るので、
        /// ほかの Material は読み込みません。
        /// </summary>
        internal static HashSet<Material> FindCandidates()
        {
            var found = new HashSet<Material>();
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (RadialSourceResolver.IsGeneratedPath(path)) continue;
                bool candidate = false, hasShader = false;
                foreach (string dependency in AssetDatabase.GetDependencies(path, false))
                {
                    candidate |= RadialSourceResolver.IsGeneratedPath(dependency);
                    hasShader |= AssetDatabase.GetMainAssetTypeAtPath(dependency) == typeof(Shader);
                }
                if (!candidate && hasShader) continue;
                foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (asset is Material material) found.Add(material);
            }
            return found;
        }

        /// <summary>対数用シェーダーを使っているのに、元のシェーダーが Project に残っていない Material なら true です。</summary>
        internal static bool HasUnknownOriginal(Material material)
        {
            if (material == null || material.isVariant) return false;
            string path = AssetDatabase.GetAssetPath(material);
            return path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) && !RadialSourceResolver.IsGeneratedPath(path) &&
                RadialSourceResolver.IsGeneratedPath(AssetDatabase.GetAssetPath(material.shader)) && !TryGetOriginal(material, out _);
        }

        internal static bool IsMissing(Shader shader) =>
            shader == null || string.Equals(shader.name, "Hidden/InternalErrorShader", StringComparison.Ordinal);

        /// <summary>対数用シェーダーへ替えます。昔の Omni が残した対数用の値は、対数用シェーダーが読んでしまうので先に消します。</summary>
        internal static void ToRadial(IReadOnlyList<KeyValuePair<Material, Shader>> targets, string undoName)
        {
            foreach (KeyValuePair<Material, Shader> target in targets)
            {
                Undo.RecordObject(target.Key, undoName);
                RemoveRadialValues(target.Key);
            }
            Switch(targets, undoName);
        }

        /// <summary>
        /// 元のシェーダーへ戻します。対数の間に編集して保存した Material には対数用の値が残るので、それを消し、
        /// 元のシェーダーの規則で状態を決め直します。編集していない Material は、切り替える前と 1 バイトも変わりません。
        /// </summary>
        internal static void ToOriginal(IReadOnlyList<KeyValuePair<Material, Shader>> targets, string undoName)
        {
            Switch(targets, undoName);
            foreach (KeyValuePair<Material, Shader> target in targets)
            {
                Undo.RecordObject(target.Key, undoName);
                if (!RemoveRadialValues(target.Key)) continue;
                Revalidate(target.Key);
                AssetDatabase.SaveAssetIfDirty(target.Key);
            }
        }

        /// <summary>
        /// シェーダーの欄だけを替えて保存します。文字で保存された .mat は、ファイルのその 1 行だけを書き換えて取り込み直します。
        /// Unity に保存させると、古い形式や改行が書き直され、触っていない Material にも差分が出るためです。
        /// </summary>
        private static void Switch(IReadOnlyList<KeyValuePair<Material, Shader>> targets, string undoName)
        {
            foreach (KeyValuePair<Material, Shader> target in targets)
            {
                AssetDatabase.SaveAssetIfDirty(target.Key);
                Undo.RecordObject(target.Key, undoName);
            }

            bool saveObjects = false;
            var written = new List<string>();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (KeyValuePair<Material, Shader> target in targets)
                {
                    string path = AssetDatabase.GetAssetPath(target.Key);
                    if (AssetDatabase.IsMainAsset(target.Key) && TryRead(path, out string text, out Match field) &&
                        TryFormat(target.Value, field.Groups[3].Value, out string reference))
                    {
                        string next = text.Substring(0, field.Index) + field.Groups[1].Value + reference + text.Substring(field.Index + field.Length);
                        if (string.Equals(next, text, StringComparison.Ordinal)) continue;
                        if (!AssetDatabase.MakeEditable(path)) throw new IOException("Material is not open for edit: " + path);
                        Write(path, next);
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                        written.Add(path);
                        continue;
                    }

                    // 文字で保存しない設定の .mat と、ほかの資産の中の Material です。
                    SetObject(target.Key, target.Value);
                    saveObjects = true;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            ImportAgain(written);
            if (saveObjects) AssetDatabase.SaveAssets();
            foreach (KeyValuePair<Material, Shader> target in targets)
                if (target.Key.shader != target.Value)
                    throw new InvalidOperationException("Material did not take the Shader " + target.Value.name + ": " + AssetDatabase.GetAssetPath(target.Key));
        }

        /// <summary>
        /// 書き換えた .mat だけを、もう一度取り込みます。1 回目の取り込みでは、その Material に依存する資産も同じまとまりで取り込み直されます。
        /// SpeedTree の .st9 が一緒に取り込み直されると、その Material は、欄は新しいシェーダーなのに描けない状態で残り、木がすべて消えます。
        /// Scene を開き直しても戻りません（Unity 6000.7.1f1 で確認）。中身が同じ 2 回目では .st9 が動かず、Material が正しく読み直されます。
        /// シェーダーの入れ直し（material.shader への代入）でも戻りますが、Material に値が増えて未保存になるので使いません。
        /// </summary>
        private static void ImportAgain(List<string> paths)
        {
            if (paths.Count == 0) return;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in paths)
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        /// <summary>メモリの上の Material の欄だけを替えます。保存は呼び出し側が行います。</summary>
        internal static void SetObject(Material material, Shader shader)
        {
            var serialized = new SerializedObject(material);
            serialized.FindProperty("m_Shader").objectReferenceValue = shader;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(material);
        }

        /// <summary>今のシェーダーが宣言しない対数用の値を消します。消したら true です。</summary>
        private static bool RemoveRadialValues(Material material)
        {
            var serialized = new SerializedObject(material);
            bool changed = false;
            foreach (string kind in s_SavedArrays)
            {
                SerializedProperty array = serialized.FindProperty("m_SavedProperties." + kind);
                if (array == null) continue;
                for (int index = array.arraySize - 1; index >= 0; index--)
                {
                    string name = array.GetArrayElementAtIndex(index).FindPropertyRelative("first").stringValue;
                    if (!name.StartsWith(RadialValuePrefix, StringComparison.Ordinal) || material.shader.FindPropertyIndex(name) >= 0) continue;
                    array.DeleteArrayElementAtIndex(index);
                    changed = true;
                }
            }

            if (!changed) return false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(material);
            return true;
        }

        /// <summary>
        /// 値を 1 つ、同じ値で入れ直します。Unity が、今のシェーダーの規則で Pass とキーワードを決め直します。
        /// 対数の間に保存された Material は、対数用シェーダーの規則で決まった状態（MotionVectors が有効など）が残っているためです。
        /// </summary>
        internal static void Revalidate(Material material)
        {
            Shader shader = material.shader;
            for (int index = 0; index < shader.GetPropertyCount(); index++)
            {
                ShaderPropertyType type = shader.GetPropertyType(index);
                if (type != ShaderPropertyType.Float && type != ShaderPropertyType.Range) continue;
                string name = shader.GetPropertyName(index);
                material.SetFloat(name, material.GetFloat(name));
                return;
            }
        }

        private static bool TryRead(string path, out string text, out Match field)
        {
            text = null;
            field = Match.Empty;
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                return false;
            string file = UnityAssetPathResolver.GetIoPath(Path.GetFullPath(path));
            if (!File.Exists(file)) return false;
            text = s_Bytes.GetString(File.ReadAllBytes(file));
            field = s_Field.Match(text);
            return field.Success;
        }

        private static bool TryFormat(Shader shader, string separator, out string reference)
        {
            reference = null;
            string path = AssetDatabase.GetAssetPath(shader);
            // 取り込んだシェーダー（.shader と .shadergraph）だけです。組み込みのシェーダーと .asset の中のシェーダーは、参照の書き方が違います。
            if (string.IsNullOrEmpty(path) || path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ||
                AssetImporter.GetAtPath(path) == null ||
                !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long id)) return false;
            reference = "{fileID: " + id.ToString(CultureInfo.InvariantCulture) + ", guid: " + guid + separator + "type: 3}";
            return true;
        }

        private static void Write(string path, string text)
        {
            string file = UnityAssetPathResolver.GetIoPath(Path.GetFullPath(path));
            string temporary = file + ".omni.tmp";
            try
            {
                File.WriteAllBytes(temporary, s_Bytes.GetBytes(text));
                File.Replace(temporary, file, null);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
