using System;
using System.Runtime.InteropServices;

namespace Omni.Verification
{
    /// <summary>WebGPU PlayerのJSON／PNG証跡をブラウザ側へ同じ名前で公開します。</summary>
    public static class RenderingRegressionBrowserEvidence
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void OmniRenderingRegressionPublishArtifact(
            string name, string base64Content);
#endif

        public static void Publish(string name, byte[] content)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (!string.IsNullOrWhiteSpace(name) && content != null)
            {
                OmniRenderingRegressionPublishArtifact(
                    name, Convert.ToBase64String(content));
            }
#endif
        }
    }
}
