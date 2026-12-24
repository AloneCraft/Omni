using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 観測の間に、対象の Camera の描画が始まった回数を数えます（観測窓の
    /// <see cref="OmniObservationWindowSample.observedFrames"/> に使います）。<see cref="Begin"/> から
    /// <see cref="Close"/> までだけ <see cref="RenderPipelineManager.beginCameraRendering"/> を購読し、
    /// 観測の後に購読を残しません。
    /// </summary>
    internal sealed class OmniObservationRenderCounter
    {
        private readonly Camera m_Camera;
        private long m_Count;
        private bool m_Subscribed;

        /// <summary>購読せず、<see cref="Observe"/> で描画を渡す計数器を作ります。</summary>
        internal OmniObservationRenderCounter(Camera camera)
        {
            m_Camera = camera;
        }

        /// <summary>これまでに数えた、対象の Camera の描画の開始の回数です。</summary>
        internal long Count => m_Count;

        /// <summary>描画の開始を購読していれば true です。</summary>
        internal bool IsSubscribed => m_Subscribed;

        /// <summary><paramref name="camera"/> の描画の開始を購読する計数器を作ります。</summary>
        internal static OmniObservationRenderCounter Begin(Camera camera)
        {
            var counter = new OmniObservationRenderCounter(camera);
            RenderPipelineManager.beginCameraRendering += counter.OnBeginCameraRendering;
            counter.m_Subscribed = true;
            return counter;
        }

        /// <summary>描画の開始を 1 回取り込みます。対象の Camera 以外は数えません。</summary>
        internal void Observe(Camera camera)
        {
            if (m_Camera != null && ReferenceEquals(camera, m_Camera))
            {
                m_Count++;
            }
        }

        /// <summary>購読を解きます。何度呼んでもかまいません。</summary>
        internal void Close()
        {
            if (!m_Subscribed)
            {
                return;
            }

            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            m_Subscribed = false;
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            Observe(camera);
        }
    }
}
