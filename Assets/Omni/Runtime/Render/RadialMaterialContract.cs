using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// MaterialのShaderが、OmniのRadial変換の契約（<c>_RadialGlobal_UseRadialTransform</c>）を宣言しているかを判定します。
    /// </summary>
    /// <remarks>
    /// <see cref="Material.HasProperty(string)"/> はShaderが宣言していない保存済みPropertyにもtrueを返します。
    /// 過去の切替の値を残したURPのMaterialをRadial対応と誤認し、Radialの描画対象・Scene BRG・「変換済み」として
    /// 扱っていたため、Shaderの宣言で判定します。
    /// </remarks>
    public static class RadialMaterialContract
    {
        /// <summary>Radial変換の契約を表すPropertyの名前です。</summary>
        public const string UseRadialTransformProperty = "_RadialGlobal_UseRadialTransform";

        // 値はShaderのProperty数と判定の組です。Property数が変わっていたら（再Import）判定し直します。
        private static readonly Dictionary<Shader, (int PropertyCount, bool Declared)> s_Declarations =
            new Dictionary<Shader, (int PropertyCount, bool Declared)>();

        /// <summary>MaterialのShaderが契約を宣言しているかを返します。nullは対象外です。</summary>
        public static bool DeclaresRadialTransform(Material material)
        {
            return material != null && DeclaresRadialTransform(material.shader);
        }

        /// <summary>Shaderが契約を宣言しているかを返します。nullは対象外です。</summary>
        public static bool DeclaresRadialTransform(Shader shader)
        {
            if (shader == null)
            {
                return false;
            }

            int propertyCount = shader.GetPropertyCount();
            if (s_Declarations.TryGetValue(shader, out (int PropertyCount, bool Declared) cached) &&
                cached.PropertyCount == propertyCount)
            {
                return cached.Declared;
            }

            bool declared = shader.FindPropertyIndex(UseRadialTransformProperty) >= 0;
            s_Declarations[shader] = (propertyCount, declared);
            return declared;
        }

        /// <summary>覚えた判定を捨てます。破棄されたShaderを残さないよう、描画対象を集め直すたびに呼びます。</summary>
        public static void ClearCache()
        {
            s_Declarations.Clear();
        }
    }
}
