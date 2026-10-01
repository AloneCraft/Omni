using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Converter
{
    /// <summary>
    /// URPで使われるSubShader（RenderPipelineタグがUniversalPipelineか無し）のPassとタグを読みます。
    /// <para>
    /// Material.passCount／GetPassName／FindPass／GetTag と Shader.passCount は、Shader.globalRenderPipeline に合う
    /// SubShaderを見ます。この値はURPが一度描画するまで空なので、起動直後の自動処理、batchmode、CIでは
    /// 代替SubShaderやFallback Shaderの情報になり、URP用のPassやタグが見えません。
    /// </para>
    /// </summary>
    public static class OmniUrpSubshader
    {
        private static readonly ShaderTagId s_RenderPipelineTag = new ShaderTagId("RenderPipeline");

        /// <summary>URPが選ぶSubShader（最初の、URP向けかパイプライン指定の無いもの）を返します。</summary>
        public static bool TryGet(Shader shader, out ShaderData.Subshader subshader)
        {
            subshader = null;
            if (!TryGetIndex(shader, out int index))
            {
                return false;
            }
            subshader = ShaderUtil.GetShaderData(shader).GetSubshader(index);
            return true;
        }

        /// <summary>
        /// URPが選ぶSubShaderの番号を返します。<see cref="UnityEngine.Rendering.PassIdentifier"/>
        /// （<see cref="ShaderUtil.GetPassKeywords(Shader, in PassIdentifier, ShaderType)"/> など）に使います。
        /// </summary>
        public static bool TryGetIndex(Shader shader, out int index)
        {
            index = -1;
            if (shader == null)
            {
                return false;
            }
            ShaderData data = ShaderUtil.GetShaderData(shader);
            if (data == null)
            {
                return false;
            }
            for (int candidateIndex = 0; candidateIndex < data.SubshaderCount; candidateIndex++)
            {
                ShaderData.Subshader candidate = data.GetSubshader(candidateIndex);
                string pipeline = candidate.FindTagValue(s_RenderPipelineTag).name;
                if (string.IsNullOrEmpty(pipeline) ||
                    string.Equals(pipeline, "UniversalPipeline", StringComparison.Ordinal))
                {
                    index = candidateIndex;
                    return true;
                }
            }
            return false;
        }

        /// <summary>URP用SubShaderのPass名です。無ければ空の配列です。</summary>
        public static string[] PassNames(Shader shader)
        {
            if (!TryGet(shader, out ShaderData.Subshader subshader))
            {
                return Array.Empty<string>();
            }
            var names = new string[subshader.PassCount];
            for (int index = 0; index < names.Length; index++)
            {
                names[index] = subshader.GetPass(index).Name;
            }
            return names;
        }

        /// <summary>URP用SubShader内のPassの番号です。無ければ -1 です。</summary>
        public static int FindPass(Shader shader, string passName)
        {
            string[] names = PassNames(shader);
            for (int index = 0; index < names.Length; index++)
            {
                if (string.Equals(names[index], passName, StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }
            return -1;
        }

        /// <summary>URP用SubShaderのタグの値です（Material.GetTag の searchFallbacks:false に相当）。</summary>
        public static string Tag(Shader shader, string tagName, string defaultValue)
        {
            if (!TryGet(shader, out ShaderData.Subshader subshader))
            {
                return defaultValue;
            }
            string value = subshader.FindTagValue(new ShaderTagId(tagName)).name;
            if (string.IsNullOrEmpty(value))
            {
                return defaultValue;
            }
            return value;
        }
    }
}
