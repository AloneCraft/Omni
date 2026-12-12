using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Build
{
    /// <summary>
    /// 交点方式(面と視線の交点)の SubShader(タグ "OmniRadialDepth" = "FacePlane")を、Direct3D・Vulkan 以外(WebGPU・Metal・OpenGL)向けの
    /// ビルドから取り除きます。交点方式は三角形の 3 頂点の値を画素で読む機能(barycentrics)を使い、その環境では描けません。
    /// <para>
    /// SubShader に <c>require barycentrics</c>・<c>require geometry</c>・<c>only_renderers</c>・<c>exclude_renderers</c> を付けても、
    /// WebGPU の Player では交点方式の SubShader が選ばれ、画面が真っ黒になった(2026-11-14、D07 の WebGPU 版で確認)。
    /// 交点方式の SubShader の variant がすべて無いビルドでは、Unity は次の SubShader(奥行き対数補間)を選んだ(同日、D06 の WebGPU 版)。
    /// そこで、その環境向けには交点方式の variant を残さない。
    /// 設計: DevelopmentDocs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md
    /// </para>
    /// </summary>
    internal sealed class OmniFacePlaneShaderStripper : IPreprocessShaders
    {
        private static readonly ShaderTagId s_Tag = new ShaderTagId(OmniFacePlaneCapability.FacePlaneTagName);
        private static readonly Dictionary<(Shader, int), bool> s_FacePlaneSubShaders = new();

        public int callbackOrder => 0;

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            if (shader == null || data.Count == 0 || !IsFacePlaneSubShader(shader, (int)snippet.pass.SubshaderIndex)) return;
            for (int i = data.Count - 1; i >= 0; i--)
            {
                if (!SupportsFacePlane(data[i].shaderCompilerPlatform)) data.RemoveAt(i);
            }
        }

        /// <summary>交点方式の SubShader を残してよいシェーダーの対象(Direct3D 11/12・Vulkan)。</summary>
        internal static bool SupportsFacePlane(ShaderCompilerPlatform platform) =>
            platform == ShaderCompilerPlatform.D3D11 ||
            platform == ShaderCompilerPlatform.D3D12 ||
            platform == ShaderCompilerPlatform.Vulkan;

        /// <summary><paramref name="subShaderIndex"/> 番目の SubShader が交点方式(タグ "OmniRadialDepth" = "FacePlane")か。</summary>
        internal static bool IsFacePlaneSubShader(Shader shader, int subShaderIndex)
        {
            if (s_FacePlaneSubShaders.TryGetValue((shader, subShaderIndex), out bool cached)) return cached;
            bool facePlane = false;
            ShaderData data = ShaderUtil.GetShaderData(shader);
            if (data != null && subShaderIndex >= 0 && subShaderIndex < data.SubshaderCount)
            {
                ShaderTagId value = data.GetSubshader(subShaderIndex).FindTagValue(s_Tag);
                facePlane = value.name == OmniFacePlaneCapability.FacePlaneTagValue;
            }
            s_FacePlaneSubShaders[(shader, subShaderIndex)] = facePlane;
            return facePlane;
        }
    }
}
