using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Omni.Verification
{
    [DisallowMultipleComponent]
    public sealed class DepthResolutionProbe : MonoBehaviour
    {
        const int Last = 120 << 23;
        static Vector4 Pair(double value) => new Vector4((float)value, (float)(value - (float)value), 0, 0);

        public enum Measurement { StorageAndEncoding, StorageOnly, EncodingOnly }

        [SerializeField] Shader depthShader = null;
        [SerializeField] Measurement measurement = Measurement.StorageAndEncoding;
        string report;

        void Start()
        {
            string root = Application.isEditor ? "TestResults" : Application.persistentDataPath;
            report = "D08   " + measurement + "\n";
            var folder = Path.Combine(root, "DepthResolution", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(folder);
            using var log = new StreamWriter(Path.Combine(folder, "indices.csv"));
            Run(depthShader, log, measurement, line => report += line + "\n");
            report += folder;
        }

        void OnGUI()
        {
            GUI.Box(new Rect(12, Mathf.Max(12, (Screen.height - 215) * 0.5f), Mathf.Min(Screen.width - 24, 820), 215), report);
        }

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("D08 " + message);
        }

        public static void Run(Shader shader, TextWriter log, Measurement mode, Action<string> observe)
        {
            Require(SystemInfo.usesReversedZBuffer, "requires reversed Z.");
            Require(shader && shader.isSupported, "shader missing or unsupported.");
            log.WriteLine("stage,near,far,drawingDepth,expected,storedBits,decoded,cpuHigh,cpuLow,gpuLow");
            var material = new Material(shader);
            try
            {
                foreach (var range in new[] { (0.0, 128.0), (0.375, 99.625) })
                    CheckRange(material, range.Item1, range.Item2, log, mode, observe);
            }
            finally { Release(material); }
        }

        static void Release(UnityEngine.Object item)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(item);
            else UnityEngine.Object.DestroyImmediate(item);
        }

        static void CheckRange(Material material, double near, double far, TextWriter log, Measurement mode, Action<string> observe)
        {
            var depths = new List<double>();
            var indices = new List<int>();
            for (int exponent = 0; exponent <= 120; ++exponent)
            foreach (int adjacent in new[] { -1, 0, 1 })
            foreach (double offset in new[] { -0.625, -0.375, 0.0, 0.375, 0.625 })
            {
                double sample = (exponent << 23) + adjacent + offset;
                if (sample < 0 || sample > Last) continue;
                double z = near + (far - near) * (sample / Last);
                depths.Add(z);
                indices.Add((int)Math.Round((z - near) / (far - near) * Last, MidpointRounding.ToEven));
            }
            int width = depths.Count;
            using var index = new ComputeBuffer(width, sizeof(int));
            using var depth = new ComputeBuffer(width, 2 * sizeof(float));
            index.SetData(indices.ToArray());
            var pairs = depths.ConvertAll(z => (Vector2)Pair(z)).ToArray();
            depth.SetData(pairs);
            material.SetBuffer("_Indices", index);
            material.SetBuffer("_DrawingDepth", depth);
            material.SetVector("_NearPair", Pair(near));
            material.SetVector("_IndexPerUnit", Pair(Last / (far - near)));
            var target = new RenderTexture(new RenderTextureDescriptor(width, 1)
            {
                graphicsFormat = GraphicsFormat.None, depthStencilFormat = GraphicsFormat.D32_SFloat, msaaSamples = 1
            });
            var copy = new RenderTexture(width, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            try
            {
                Require(target.Create() && copy.Create(), "render texture creation failed.");
                Require(target.depthStencilFormat == GraphicsFormat.D32_SFloat, "actual depth format: " + target.depthStencilFormat);
                for (int stage = -1; stage <= 1; ++stage)
                {
                    if ((mode == Measurement.StorageOnly && stage == 1) ||
                        (mode == Measurement.EncodingOnly && stage == 0)) continue;
                    Graphics.SetRenderTarget(target);
                    GL.Clear(true, false, Color.clear, 1);
                    if (stage >= 0)
                    {
                        material.SetInteger("_Stage", stage);
                        Require(material.SetPass(0), "pass 0 unavailable.");
                        Graphics.DrawProceduralNow(MeshTopology.Triangles, 3);
                    }
                    Graphics.SetRenderTarget(copy);
                    material.SetTexture("_StoredDepth", target, RenderTextureSubElement.Depth);
                    Require(material.SetPass(1), "pass 1 unavailable.");
                    Graphics.DrawProceduralNow(MeshTopology.Triangles, 3);
                    var request = AsyncGPUReadback.Request(copy);
                    request.WaitForCompletion();
                    Require(!request.hasError, "GPU readback failed.");
                    var values = request.GetData<Vector4>();
                    int errors = 0;
                    for (int i = 0; i < width; ++i)
                    {
                        var v = values[i];
                        int bits = BitConverter.SingleToInt32Bits(v.x);
                        int actual = v.y < 0 ? -1 : ((int)v.y << 16) | (int)v.z;
                        int expected = stage < 0 ? -1 : indices[i];
                        int expectedBits = stage < 0 ? 0 : 0x3f800000 - expected;
                        if (actual != expected || bits != expectedBits || (stage >= 0 && v.w != pairs[i].y))
                            ++errors;
                        log.WriteLine(FormattableString.Invariant($"{stage},{near:R},{far:R},{depths[i]:R},{expected},{bits:X8},{actual},{pairs[i].x:R},{pairs[i].y:R},{v.w:R}"));
                    }
                    string label = stage < 0 ? "Clear" : stage == 0 ? "A  Storage" : "B  Encoding";
                    string result = FormattableString.Invariant($"{label}   [{near:R}, {far:R}]   {width} samples   {errors} errors");
                    observe?.Invoke(result);
                    Require(errors == 0, result);
                }
            }
            finally
            {
                RenderTexture.active = previous;
                Release(copy);
                Release(target);
            }
        }
    }
}
