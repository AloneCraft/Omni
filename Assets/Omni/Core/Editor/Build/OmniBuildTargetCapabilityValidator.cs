using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEditor;
using UnityEngine.Rendering;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Radial Camera を含む Player build のビルド対象と Graphics API が、Omni 0.1 の能力の下限を満たすか検証します。
    /// Radial の fork Shader は ForwardLit／DepthOnly／DepthNormals が Shader Model 4.5（OpenGL ES 3.1 相当）を要求し、
    /// SubShader が 1 つで Fallback はエラー表示の Shader なので、満たさない API では Radial の物体がエラー色で描かれます。
    /// Player には Material を URP 原本へ戻す仕組みが無く、実行時に Radial Camera を止めても表示は直らないため、ビルド時に止めます。
    /// モバイル（Android／iOS／tvOS／visionOS）は 0.1 では検証していないので対応外として止めます。
    /// </summary>
    internal static class OmniBuildTargetCapabilityValidator
    {
        /// <summary>
        /// ビルド対象と Graphics API の一覧を検証します。通らないときは直し方を含む理由を返します。
        /// <paramref name="usesDefaultGraphicsApis"/> は Player Settings の Auto Graphics API です。
        /// </summary>
        internal static bool TryValidate(
            BuildTarget target,
            IReadOnlyList<GraphicsDeviceType> graphicsApis,
            bool usesDefaultGraphicsApis,
            out string reason)
        {
            reason = string.Empty;
            IReadOnlyList<GraphicsDeviceType> apis = graphicsApis ?? Array.Empty<GraphicsDeviceType>();
            if (IsMobileTarget(target))
            {
                reason = OmniL10n.Tr(
                    "Omni 0.1 does not support logarithmic rendering on {0}. Build this scene for Windows, macOS, Linux, or the web with WebGPU.",
                    target);
                return false;
            }

            if (target == BuildTarget.WebGL)
            {
                if (usesDefaultGraphicsApis || !ContainsOnly(apis, GraphicsDeviceType.WebGPU))
                {
                    reason = OmniL10n.Tr(
                        "Omni Radial shaders require Shader Model 4.5, which WebGL 2 cannot run. In Player Settings > Web > Other Settings, turn off Auto Graphics API and keep WebGPU as the only graphics API. Current graphics APIs: {0}.",
                        Describe(apis, usesDefaultGraphicsApis));
                    return false;
                }

                return true;
            }

            if (Contains(apis, GraphicsDeviceType.OpenGLES3))
            {
                reason = OmniL10n.Tr(
                    "Omni Radial shaders require Shader Model 4.5, which OpenGL ES 3.0 devices cannot run. Remove OpenGLES3 from the graphics APIs for {0}. Current graphics APIs: {1}.",
                    target,
                    Describe(apis, usesDefaultGraphicsApis));
                return false;
            }

            if (target == BuildTarget.StandaloneOSX && Contains(apis, GraphicsDeviceType.OpenGLCore))
            {
                reason = OmniL10n.Tr(
                    "Omni Radial shaders require Shader Model 4.5, which OpenGL on macOS (up to 4.1) cannot run. Use Metal for macOS. Current graphics APIs: {0}.",
                    Describe(apis, usesDefaultGraphicsApis));
                return false;
            }

            return true;
        }

        private static bool IsMobileTarget(BuildTarget target)
        {
            return target == BuildTarget.Android ||
                target == BuildTarget.iOS ||
                target == BuildTarget.tvOS ||
                target == BuildTarget.VisionOS;
        }

        private static bool Contains(IReadOnlyList<GraphicsDeviceType> apis, GraphicsDeviceType api)
        {
            for (int index = 0; index < apis.Count; index++)
            {
                if (apis[index] == api)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsOnly(IReadOnlyList<GraphicsDeviceType> apis, GraphicsDeviceType api)
        {
            if (apis.Count == 0)
            {
                return false;
            }

            for (int index = 0; index < apis.Count; index++)
            {
                if (apis[index] != api)
                {
                    return false;
                }
            }

            return true;
        }

        private static string Describe(IReadOnlyList<GraphicsDeviceType> apis, bool usesDefaultGraphicsApis)
        {
            if (usesDefaultGraphicsApis)
            {
                return "Auto Graphics API";
            }

            if (apis.Count == 0)
            {
                return "-";
            }

            var names = new string[apis.Count];
            for (int index = 0; index < apis.Count; index++)
            {
                names[index] = apis[index].ToString();
            }

            return string.Join(", ", names);
        }
    }
}
