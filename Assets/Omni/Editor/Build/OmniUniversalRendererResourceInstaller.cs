using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>
    /// URP本体やUniversalRendererを複製せず、公開graphics resource設定から
    /// Camera MotionVectorsだけを通常Camera互換のOmni-aware Shaderへ接続します。
    /// </summary>
    internal static class OmniUniversalRendererResourceInstaller
    {
        internal const string RadialCameraMotionShaderPath =
            "Assets/Omni/Runtime/Sharders/RadialCameraMotionVectors.shader";
        internal const string DefaultCameraMotionShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/CameraMotionVectors.shader";

        /// <summary>Omni-aware Camera MotionVectors Shaderを共有URP resourceへ保存します。</summary>
        internal static bool TryInstall(out string error)
        {
            error = string.Empty;
            if (!GraphicsSettings.TryGetRenderPipelineSettings(
                    out UniversalRendererResources resources) || resources == null)
            {
                error = "URP UniversalRendererResources is unavailable.";
                return false;
            }

            Shader radial = AssetDatabase.LoadAssetAtPath<Shader>(
                RadialCameraMotionShaderPath);
            if (radial == null)
            {
                error = "Omni Radial Camera MotionVectors Shader is missing: " +
                    RadialCameraMotionShaderPath;
                return false;
            }

            if (resources.cameraMotionVector != radial)
            {
                resources.cameraMotionVector = radial;
                AssetDatabase.SaveAssets();
            }

            return TryValidateInstalled(out error);
        }

        /// <summary>現在の共有URP resourceがOmni-aware Shaderを参照するか検証します。</summary>
        internal static bool TryValidateInstalled(out string error)
        {
            error = string.Empty;
            if (!GraphicsSettings.TryGetRenderPipelineSettings(
                    out UniversalRendererResources resources) || resources == null)
            {
                error = "URP UniversalRendererResources is unavailable.";
                return false;
            }

            string actual = AssetDatabase.GetAssetPath(resources.cameraMotionVector)
                ?.Replace('\\', '/');
            if (actual != RadialCameraMotionShaderPath)
            {
                error = "URP cameraMotionVector is not connected to Omni. " +
                    $"Expected={RadialCameraMotionShaderPath}, Actual={actual ?? "(null)"}";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Omniを削除する前に、URP 17.x標準Camera MotionVectors Shaderへ参照を戻します。
        /// </summary>
        [MenuItem("Tools/Omni/Restore URP Camera MotionVectors Resource")]
        internal static void RestoreDefault()
        {
            if (!GraphicsSettings.TryGetRenderPipelineSettings(
                    out UniversalRendererResources resources) || resources == null)
            {
                Debug.LogWarning("[Omni] URP UniversalRendererResources is unavailable.");
                return;
            }

            Shader standard = AssetDatabase.LoadAssetAtPath<Shader>(
                DefaultCameraMotionShaderPath);
            if (standard == null)
            {
                Debug.LogWarning(
                    "[Omni] URP standard CameraMotionVectors.shader was not found. " +
                    "The package version may have changed.");
                return;
            }

            resources.cameraMotionVector = standard;
            AssetDatabase.SaveAssets();
            Debug.Log("[Omni] Restored the URP Camera MotionVectors resource.");
        }
    }
}
