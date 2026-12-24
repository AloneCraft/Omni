using System;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 観測者が、観測の前提に使う Editor の環境と観測窓の端点を読む口です。実行では
    /// <see cref="Live"/>（<see cref="OmniObservationEnvironmentReader"/>）を使い、テストは偽の値を返す読み取りを
    /// 渡して、Editor の前面や Play などの実際の状態によらずに終了の判定を確かめます。
    /// </summary>
    internal sealed class OmniObservationSampler
    {
        private readonly Func<SceneView, bool, OmniObservationEnvironment> m_CaptureEnvironment;
        private readonly Func<Camera, long, OmniObservationWindowSample> m_SampleWindow;

        /// <summary>実 Editor を読む既定の読み取りです。</summary>
        internal static OmniObservationSampler Live { get; } = new OmniObservationSampler(
            OmniObservationEnvironmentReader.Capture,
            OmniObservationEnvironmentReader.SampleWindow);

        /// <param name="captureEnvironment">
        /// <see cref="OmniObservationEnvironmentReader.Capture"/> と同じ意味の読み取りです。
        /// </param>
        /// <param name="sampleWindow">
        /// <see cref="OmniObservationEnvironmentReader.SampleWindow"/> と同じ意味の読み取りです。
        /// </param>
        internal OmniObservationSampler(
            Func<SceneView, bool, OmniObservationEnvironment> captureEnvironment,
            Func<Camera, long, OmniObservationWindowSample> sampleWindow)
        {
            m_CaptureEnvironment = captureEnvironment ??
                throw new ArgumentNullException(nameof(captureEnvironment));
            m_SampleWindow = sampleWindow ?? throw new ArgumentNullException(nameof(sampleWindow));
        }

        /// <summary>Editor の環境を読みます。</summary>
        internal OmniObservationEnvironment CaptureEnvironment(SceneView sceneView, bool includeOcclusion)
        {
            return m_CaptureEnvironment(sceneView, includeOcclusion);
        }

        /// <summary>観測窓の端点を読みます。<paramref name="brgCamera"/> が null なら BRG は読みません。</summary>
        internal OmniObservationWindowSample SampleWindow(Camera brgCamera, long observedFrames)
        {
            return m_SampleWindow(brgCamera, observedFrames);
        }
    }
}
