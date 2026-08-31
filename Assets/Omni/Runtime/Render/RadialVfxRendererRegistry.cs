using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// VFXRendererの所属だけをtarget refresh時に記録し、Camera/Repaint hot pathで
    /// Scene走査を行わず最新native BoundsをRadial world Boundsへ変換します。
    /// Boundsの所有・復元自体は共通RadialRendererBoundsRegistryへ委譲します。
    /// </summary>
    public static class RadialVfxRendererRegistry
    {
        private static readonly HashSet<Renderer> s_Renderers = new();
        private static int s_BoundsBuildCount;
        private static int s_FailOpenCount;

        public readonly struct Diagnostics
        {
            internal Diagnostics(int renderers, int builds, int failOpen)
            {
                Renderers = renderers;
                BoundsBuilds = builds;
                FailOpen = failOpen;
            }

            public int Renderers { get; }
            public int BoundsBuilds { get; }
            public int FailOpen { get; }
        }

        internal static bool TryRegister(Renderer renderer)
        {
            if (!IsVfxRenderer(renderer)) return false;
            s_Renderers.Add(renderer);
            return true;
        }

        internal static bool Contains(Renderer renderer)
        {
            return renderer != null && s_Renderers.Contains(renderer);
        }

        internal static bool TryBuildForCamera(
            Renderer renderer,
            Camera camera,
            in RadialGlobalRenderSystem.SharedCameraPacket packet,
            out Bounds worldBounds)
        {
            bool ready = RadialGlobalRenderSystem.TryBuildSharedTransientWorldBounds(
                renderer, camera, in packet, out worldBounds);
            s_BoundsBuildCount++;
            if (!ready) s_FailOpenCount++;
            return ready;
        }

        internal static void Clear()
        {
            s_Renderers.Clear();
        }

        public static Diagnostics GetDiagnostics()
        {
            return new Diagnostics(s_Renderers.Count, s_BoundsBuildCount, s_FailOpenCount);
        }

        internal static void ResetDiagnostics()
        {
            s_BoundsBuildCount = 0;
            s_FailOpenCount = 0;
        }

        private static bool IsVfxRenderer(Renderer renderer)
        {
            return renderer != null && string.Equals(
                renderer.GetType().FullName,
                "UnityEngine.VFX.VFXRenderer",
                StringComparison.Ordinal);
        }
    }
}
