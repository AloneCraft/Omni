using System;
using System.Collections.Generic;
using System.IO;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 元の Material から対数用の Material の写しを作る、開発用の処理です。配布物には入りません（このフォルダーの asmref で、
    /// 開発リポジトリだけに入ります）。製品の切り替えは写しを作らず、元の Material のシェーダーを直接替えます。
    /// </summary>
    public static partial class RadialMaterialConverter
    {
        /// <summary>
        /// 指定フォルダ配下の全マテリアルを列挙します（<c>Assets/Omni/</c> 配下は除外）。
        /// </summary>
        public static List<Material> ScanMaterials(string folder)
        {
            var materials = new List<Material>();
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (ShouldSkip(path)) continue;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat != null)
                {
                    materials.Add(mat);
                }
            }

            return materials;
        }

        /// <summary>
        /// 指定フォルダ配下の全 ShaderGraph アセットを列挙します（<c>Assets/Omni/</c> 配下は除外）。
        /// </summary>
        public static List<string> ScanShaderGraphs(string folder)
        {
            var paths = new List<string>();
            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (ShouldSkip(path)) continue;
                if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(path);
                }
            }

            return paths;
        }

        /// <summary>
        /// 元の Material と、元のファイルの中の番号から、写しの GUID を計算します。写しを消して作り直しても、
        /// 元を移動・改名しても、同じ GUID になります。
        /// </summary>
        private static bool TryComputeMaterialCopyGuid(Material material, out string guid)
        {
            guid = null;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out string sourceGuid, out long sourceId) ||
                string.IsNullOrEmpty(sourceGuid))
                return false;
            guid = OmniVfxCopyLedger.Hash("omni-development-material-copy|" + sourceGuid.ToLowerInvariant() + "|" + sourceId);
            return true;
        }

        /// <summary>
        /// 解決ずみの Radial Shader を使って、Material の写しを <see cref="GetOmniMaterialOutputPath"/> に作ります。
        /// 写しが既にあれば、GUID を変えずに中身だけを替えます。
        /// </summary>
        /// <returns>写し。失敗したとき、または変換の対象外のときは null。</returns>
        internal static Material ConvertMaterial(Material material, Shader targetShader)
        {
            string srcPath = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(srcPath) || ShouldSkip(srcPath) || !TryComputeMaterialCopyGuid(material, out string guid)) return null;

            string dstPath = GetOmniMaterialOutputPath(material);
            OmniGeneratedAssets.EnsureFolder(dstPath);
            if (!TryMoveExistingCopy(guid, dstPath)) return null;

            Material radialMat;
            if (File.Exists(Path.GetFullPath(dstPath)))
            {
                radialMat = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
                if (radialMat == null) return null;
                radialMat.CopyPropertiesFromMaterial(material);
            }
            else if (srcPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) ||
                !srcPath.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
            {
                OmniGeneratedAssets.CreateMaterial(dstPath, guid);
                radialMat = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
                if (radialMat == null) return null;
                string name = radialMat.name;
                EditorUtility.CopySerialized(material, radialMat);
                radialMat.name = name;
                EditorUtility.SetDirty(radialMat);
                AssetDatabase.SaveAssetIfDirty(radialMat);
            }
            else
            {
                try
                {
                    OmniGeneratedAssets.WriteMeta(dstPath, guid, OmniGeneratedAssets.MaterialFileId);
                    File.Copy(Path.GetFullPath(srcPath), Path.GetFullPath(dstPath), overwrite: true);
                }
                catch (Exception ex)
                {
                    Debug.LogError(OmniL10n.Tr("[RadialConverter] Failed to duplicate the material: {0} -> {1}\n{2}", srcPath, dstPath, ex));
                    return null;
                }

                AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                radialMat = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
                if (radialMat == null) return null;
            }

            // Material Variant のままではシェーダーを替えられないので、親から切り離します。
            if (radialMat.isVariant)
            {
                DetachMaterialVariant(dstPath);
                radialMat = AssetDatabase.LoadAssetAtPath<Material>(dstPath) ?? radialMat;
            }

            if (!radialMat.isVariant)
            {
                radialMat.shader = targetShader;
                RemoveRetiredProjectionProperties(radialMat);
            }

            // LitShader 等の ShaderGUI は、どのテクスチャスロットが埋まっているかに応じて
            // _NORMALMAP / _METALLICSPECGLOSSMAP / _EMISSION 等のキーワードを自動管理するが、
            // スクリプトからの生成ではその処理が一切走らない。ラッパー側は元シェーダーと
            // 同じキーワード名を使うよう設計されているため、元マテリアルのキーワード状態を
            // そのまま転写すれば、インスペクターを一度も開かなくても正しい見た目
            // （マテリアルプレビュー含む）になる。
            radialMat.shaderKeywords = material.shaderKeywords;

            EditorUtility.SetDirty(radialMat);
            AssetDatabase.SaveAssetIfDirty(radialMat);

            Material persisted = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
            if (persisted == null || persisted.shader != targetShader)
            {
                Debug.LogError(OmniL10n.Tr(
                    "[RadialConverter] Generated Material did not persist the expected Shader: {0} -> {1}",
                    dstPath, AssetDatabase.GetAssetPath(targetShader)));
                return null;
            }

            return persisted;
        }

        /// <summary>元が移動・改名されていれば、前の場所にある写しを、同じ GUID のまま新しい場所へ動かします。</summary>
        private static bool TryMoveExistingCopy(string guid, string dstPath)
        {
            string live = AssetDatabase.GUIDToAssetPath(guid);
            // 消えた資産のパスを、GUIDToAssetPath がしばらく返すことがあるので、ファイルも確かめます。
            if (File.Exists(Path.GetFullPath(dstPath)) || string.IsNullOrEmpty(live) || !File.Exists(Path.GetFullPath(live))) return true;
            string error = AssetDatabase.MoveAsset(live, dstPath);
            if (string.IsNullOrEmpty(error)) return true;
            Debug.LogError("[RadialConverter] Could not move the Material copy: " + live + " -> " + dstPath + ": " + error);
            return false;
        }

        /// <summary>
        /// 現行 Shader が使用しない旧 Radial の保存値を、材質の適用処理中に除きます。
        /// </summary>
        internal static void RemoveRetiredProjectionProperties(Material material)
        {
            if (material.shader == null) return;

            var serialized = new SerializedObject(material);
            SerializedProperty floats = serialized.FindProperty("m_SavedProperties.m_Floats");
            if (floats == null || !floats.isArray) return;

            bool changed = false;
            for (int index = floats.arraySize - 1; index >= 0; index--)
            {
                SerializedProperty item = floats.GetArrayElementAtIndex(index);
                string name = item.FindPropertyRelative("first")?.stringValue;
                if (name == "_RadialGlobal_Mode" &&
                    material.shader.FindPropertyIndex("_RadialGlobal_LinearRadius") < 0)
                {
                    SerializedProperty value = item.FindPropertyRelative("second");
                    if (value != null && (value.floatValue == 1f || value.floatValue == 2f))
                    {
                        value.floatValue = 0f;
                        changed = true;
                    }
                }
                else if ((name == "_RadialGlobal_LinearRadius" || name == "_RadialGlobal_RadialScale") &&
                    material.shader.FindPropertyIndex(name) < 0)
                {
                    floats.DeleteArrayElementAtIndex(index);
                    changed = true;
                }
            }
            if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void DetachMaterialVariant(string copyPath)
        {
            string fullPath = Path.GetFullPath(copyPath);
            string yaml = File.ReadAllText(fullPath);
            string eol = yaml.Contains("\r\n") ? "\r\n" : "\n";
            string updated = System.Text.RegularExpressions.Regex.Replace(yaml, @"(?m)^  m_Parent: \{[^\r\n]*\}\r?\n?", "  m_Parent: {fileID: 0}" + eol);
            if (string.Equals(yaml, updated, StringComparison.Ordinal)) return;
            File.WriteAllText(fullPath, updated);
            AssetDatabase.ImportAsset(copyPath, ImportAssetOptions.ForceUpdate);
        }
    }
}
