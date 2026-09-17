using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>WebGPU PlayerのJSON／PNG証跡をブラウザ側へ同じ名前で公開します。</summary>
    public static class RenderingRegressionBrowserEvidence
    {
        public const string CompletionArtifactName =
            "rendering-regression.complete.json";

        [Serializable]
        private sealed class CompletionEvidence
        {
            public bool completed = true;
            public string runId;
            public int resultCount;
        }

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

        public static void PublishCompletion(string runId, int resultCount)
        {
            var evidence = new CompletionEvidence
            {
                runId = runId ?? string.Empty,
                resultCount = resultCount,
            };
            Publish(CompletionArtifactName,
                Encoding.UTF8.GetBytes(JsonUtility.ToJson(evidence, false)));
        }
    }
}
