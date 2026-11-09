using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Converter
{
    /// <summary>
    /// Omniが変換できないShader（固定機能やBuilt-in専用など）の代わりに、利用者が用意したURPの
    /// Shaderを変換元として登録する表です。元のShaderとファイルは変えず、元のShaderを使うMaterialを
    /// Radialへ切り替えるときだけ、代わりのShaderから生成したRadial版を使います。標準へ戻すと元のShaderへ戻ります。
    /// 代わりのShaderは元のShaderの全Propertyを同じ名前・同じ型で宣言し、URPのShaderとして通常の
    /// 検証（OmniShaderPipelineValidator）を通らなければなりません。どちらかを満たさなければ変換しません。
    /// </summary>
    [CreateAssetMenu(menuName = "Omni/Radial Shader Substitutes", fileName = "OmniRadialShaderSubstitutes")]
    public sealed class OmniRadialShaderSubstitutes : ScriptableObject
    {
        /// <summary>元のShaderと代わりのShaderの組です。</summary>
        [Serializable]
        public sealed class Entry
        {
            [Tooltip("Omniが変換できない元のShader。このShaderの元ファイルは変えません。")]
            public Shader source;

            [Tooltip("元のShaderと同じPropertyを宣言する、URPのShader。これからRadial版を生成します。")]
            public Shader substitute;
        }

        [SerializeField]
        private List<Entry> entries = new List<Entry>();

        internal IReadOnlyList<Entry> Entries => entries;

        private static string[] s_RegistryGuids;
        private static bool s_Subscribed;

        /// <summary>
        /// プロジェクトの全登録表から、元のShaderの代わりのShaderを探します。登録が無ければfalseで、reasonは空です。
        /// 登録があっても使えない（表どうしの食い違い、Propertyの不一致など）ときはfalseで、reasonに理由を返します。
        /// </summary>
        public static bool TryGetSubstitute(Shader source, out Shader substitute, out string reason)
        {
            substitute = null;
            reason = string.Empty;
            if (source == null)
            {
                return false;
            }

            var found = new List<(Shader Shader, string Registry)>();
            foreach (string guid in RegistryGuids())
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var registry = AssetDatabase.LoadAssetAtPath<OmniRadialShaderSubstitutes>(path);
                if (registry == null)
                {
                    continue;
                }

                foreach (Entry entry in registry.entries)
                {
                    if (entry != null && entry.source == source)
                    {
                        found.Add((entry.substitute, path));
                    }
                }
            }

            return Select(source, found, out substitute, out reason);
        }

        /// <summary>見つかった登録から代わりのShaderを1つに決めます（テストからも使います）。</summary>
        internal static bool Select(
            Shader source, IReadOnlyList<(Shader Shader, string Registry)> found,
            out Shader substitute, out string reason)
        {
            substitute = null;
            reason = string.Empty;
            if (found == null || found.Count == 0)
            {
                return false;
            }

            Shader first = found[0].Shader;
            for (int index = 1; index < found.Count; index++)
            {
                if (found[index].Shader != first)
                {
                    reason = "Radial Shader substitutes disagree for " + source.name + ": " +
                        found[0].Registry + " and " + found[index].Registry + ".";
                    return false;
                }
            }

            if (first == null || first == source)
            {
                reason = "Radial Shader substitute for " + source.name + " is missing or the Shader itself: " +
                    found[0].Registry + ".";
                return false;
            }

            // 明示的な代替Shaderの登録は、通常の利用者object Shaderより厳しく非Hiddenの名前を要求します。
            if (first.name.StartsWith("Hidden/", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Radial Shader substitute " + first.name + " is Hidden/; explicit substitute registries require a non-internal name: " +
                    found[0].Registry + ".";
                return false;
            }

            if (!TryMatchProperties(source, first, out string mismatch))
            {
                reason = "Radial Shader substitute " + first.name + " does not declare the Properties of " +
                    source.name + ": " + mismatch;
                return false;
            }

            substitute = first;
            return true;
        }

        /// <summary>元のShaderの全Propertyを、代わりのShaderが同じ型で宣言していればtrueです。</summary>
        internal static bool TryMatchProperties(Shader source, Shader substitute, out string mismatch)
        {
            mismatch = string.Empty;
            var missing = new List<string>();
            int count = source.GetPropertyCount();
            for (int index = 0; index < count; index++)
            {
                string name = source.GetPropertyName(index);
                ShaderPropertyType type = source.GetPropertyType(index);
                int other = substitute.FindPropertyIndex(name);
                if (other < 0)
                {
                    missing.Add(name + " (missing)");
                }
                else if (!SameKind(type, substitute.GetPropertyType(other)))
                {
                    missing.Add(name + " (" + type + " vs " + substitute.GetPropertyType(other) + ")");
                }
            }

            mismatch = string.Join(", ", missing);
            return missing.Count == 0;
        }

        /// <summary>Materialが同じ値の置き場を使う型どうしならtrueです（FloatとRangeは同じ）。</summary>
        private static bool SameKind(ShaderPropertyType left, ShaderPropertyType right)
        {
            bool leftFloat = left == ShaderPropertyType.Float || left == ShaderPropertyType.Range;
            bool rightFloat = right == ShaderPropertyType.Float || right == ShaderPropertyType.Range;
            return leftFloat ? rightFloat : left == right;
        }

        private static string[] RegistryGuids()
        {
            if (!s_Subscribed)
            {
                s_Subscribed = true;
                EditorApplication.projectChanged += () => s_RegistryGuids = null;
            }

            if (s_RegistryGuids == null)
            {
                s_RegistryGuids = AssetDatabase.FindAssets("t:" + nameof(OmniRadialShaderSubstitutes));
            }

            return s_RegistryGuids;
        }
    }
}
