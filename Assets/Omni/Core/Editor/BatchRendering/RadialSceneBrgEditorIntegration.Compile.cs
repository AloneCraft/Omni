using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
namespace Omni.Editor.BatchRendering
{
    public static partial class RadialSceneBrgEditorIntegration
    {
        // SpeedTree の DOTS 版は UserPropertyMetadata を風の履歴に使う。
        // Scene BRG は同じ枠をカメラと物体の変換に使うため、両者を同時には供給できない。
        private static bool RequiresNativeWindData(Shader shader, out string reason)
        {
            reason = string.Empty;
            string path = AssetDatabase.GetAssetPath(shader);
            if (!path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase)) return false;
            const string nature = "Packages/com.unity.shadergraph/ShaderGraphLibrary/Nature/";
            foreach (string dependency in AssetDatabase.GetDependencies(path, true))
            {
                if (dependency != nature + "SpeedTree8Wind.hlsl" &&
                    dependency != nature + "SpeedTree9Wind.hlsl") continue;
                reason = "SpeedTree wind requires the DOTS UserPropertyMetadata block used by Scene BRG.";
                return true;
            }
            return false;
        }

        /// <summary>URPの全Passを同期検査します。キャッシュ済みの失敗診断を消してはいけません。</summary>
        internal static bool HasBrgCompileError(Material sidecar, out string reason)
        {
            if (sidecar == null || sidecar.shader == null || !sidecar.IsKeywordEnabled(DotsInstancingKeyword))
                throw new InvalidOperationException("BRG compile check requires a DOTS sidecar.");
            string previous = Shader.globalRenderPipeline;
            reason = string.Empty;
            try
            {
                Shader.globalRenderPipeline = "UniversalPipeline";
                int count = sidecar.passCount;
                if (count == 0) throw new InvalidOperationException("BRG shader has no URP passes.");
                bool failed = false;
                for (int pass = 0; pass < count; pass++)
                {
                    ShaderUtil.CompilePass(sidecar, pass, true);
                    foreach (var message in ShaderUtil.GetShaderMessages(sidecar.shader))
                    {
                        if (message.severity != ShaderCompilerMessageSeverity.Error) continue;
                        if (!failed) reason = message.message.Split('\n')[0].TrimEnd('\r');
                        failed = true;
                    }
                }
                return failed;
            }
            finally { Shader.globalRenderPipeline = previous; }
        }

        /// <summary>候補数とProbe検証用の判定です。再検査用の収集からは除きません。</summary>
        internal static bool IsDirectDrawRendererForEditor(MeshRenderer renderer)
        {
            if (renderer == null) return false;
            var manifest = LoadEditorManifest();
            if (manifest == null) return false;
            var materials = new List<Material>();
            renderer.GetSharedMaterials(materials);
            return manifest.TryGetDirectDrawReason(renderer, materials, out _);
        }
    }
}
