using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 対数用シェーダーの Material と、Omni の写しのうち、Unity の見直しだけで変わった物を保存しません。
    /// URP は、名前の違う対数用シェーダーを知らないので、描画や読み込みのたびに MotionVectors の Pass を有効にして
    /// 「変更あり」にします。そのまま保存すると、触っていない .mat まで今の形式で書き直され、標準へ戻しても差分が残ります。
    /// 写し（<see cref="OmniMaterialCopies"/>）の中身も、元だけで決まらなくなります。
    /// </summary>
    internal sealed class OmniMaterialSaveFilter : AssetModificationProcessor
    {
        private static string[] OnWillSaveAssets(string[] paths)
        {
            List<string> kept = null;
            for (int index = 0; index < paths.Length; index++)
            {
                if (IsOnlyRevalidated(paths[index]))
                {
                    if (kept == null)
                    {
                        kept = new List<string>(paths.Length);
                        for (int previous = 0; previous < index; previous++) kept.Add(paths[previous]);
                    }
                }
                else kept?.Add(paths[index]);
            }

            return kept == null ? paths : kept.ToArray();
        }

        /// <summary>ファイルの中身に Unity の見直しだけを当てると、今の Material と同じになるなら true です。</summary>
        internal static bool IsOnlyRevalidated(string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return false;
            bool isCopy = OmniMaterialCopies.TryParse(path, out _, out _, out _);
            if (!isCopy && RadialSourceResolver.IsGeneratedPath(path)) return false;
            var material = AssetDatabase.LoadMainAssetAtPath(path) as Material;
            if (material == null || !isCopy && !RadialSourceResolver.IsGeneratedPath(AssetDatabase.GetAssetPath(material.shader))) return false;
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset != material && EditorUtility.IsDirty(asset)) return false;

            UnityEngine.Object[] saved = InternalEditorUtility.LoadSerializedFileAndForget(path);
            try
            {
                Material original = Array.Find(saved, value => value is Material) as Material;
                if (original == null || original.shader != material.shader) return false;
                OmniMaterialShaderField.Revalidate(original);
                original.hideFlags = material.hideFlags;
                original.name = material.name;
                return string.Equals(EditorJsonUtility.ToJson(original), EditorJsonUtility.ToJson(material), StringComparison.Ordinal);
            }
            finally
            {
                foreach (UnityEngine.Object value in saved) UnityEngine.Object.DestroyImmediate(value);
            }
        }
    }
}
