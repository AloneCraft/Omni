using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Editor
{
    // 画面中央の重心座標が (1/2, 1/4, 1/4) になるように、奇数幅で描く。
    public static class PerspectiveWeightProbe
    {
        [Serializable]
        private sealed class Observation
        {
            public string device;
            public Vector3 physicalW, mappedW;
            public float physical, mapped, corrected, inverse;
            public int physicalBits, correctedBits;
            public long ulps;
            public float physicalDdx, correctedDdx, physicalDdy, correctedDdy;
            public double reference;
        }

        public static void Run(string destination)
        {
            const int size = 65;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Editor/PerspectiveWeightProbe.shader");
            if (shader == null || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("PerspectiveWeightProbe shader unavailable");
            var previous = RenderTexture.active;
            var target = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var data = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            var material = new Material(shader);
            try
            {
                if (!target.Create() || target.format != RenderTextureFormat.ARGBFloat)
                    throw new InvalidOperationException("RGBA32F target unavailable");
                using var output = new StreamWriter(new FileStream(destination, FileMode.CreateNew, FileAccess.Write));
                Check(new Vector3(1, 2, 4), new Vector3(2, 4, 8), false);
                Check(new Vector3(1, 2, 4), new Vector3(1, 1, 1), true);
                Check(new Vector3(1, 2, 4), new Vector3(1, 1.5f, 2), true);
                Check(new Vector3(1, 2, 4) * 1e-3f, new Vector3(1, 1.5f, 2), true);
                Check(new Vector3(1, 2, 4) * 1e15f, new Vector3(1, 1.5f, 2), true);

                void Check(Vector3 p, Vector3 m, bool changes)
                {
                    material.SetVector("_Physical", p);
                    material.SetVector("_Mapped", m);
                    Color Read(int mode)
                    {
                        material.SetInt("_Mode", mode);
                        using var cmd = new CommandBuffer();
                        cmd.SetRenderTarget(target);
                        cmd.ClearRenderTarget(false, true, Color.clear);
                        cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
                        Graphics.ExecuteCommandBuffer(cmd);
                        RenderTexture.active = target;
                        data.ReadPixels(new Rect(size / 2, size / 2, 1, 1), 0, 0, false);
                        return data.GetPixel(0, 0);
                    }
                    Color a = Read(0), b = Read(1), c = Read(2), inverse = Read(3);
                    int first = BitConverter.SingleToInt32Bits(a.r), last = BitConverter.SingleToInt32Bits(c.r);
                    double reference = (1.0 / p.y) / (2.0 / p.x + 1.0 / p.y + 1.0 / p.z);
                    var row = new Observation
                    {
                        device = SystemInfo.graphicsDeviceType.ToString(), physicalW = p, mappedW = m,
                        reference = reference, physical = a.r, mapped = b.r, corrected = c.r, inverse = inverse.r,
                        physicalBits = first, correctedBits = last, ulps = Math.Abs((long)first - last),
                        physicalDdx = a.g, correctedDdx = c.g, physicalDdy = a.b, correctedDdy = c.b
                    };
                    output.WriteLine(JsonUtility.ToJson(row));
                    // 値は正で [0,1] 内。被覆なし、NaN、定数色、補正方向の取り違えも落とす。
                    if (!(a.a == 1 && b.a == 1 && c.a == 1 && inverse.a == 1 &&
                          Math.Abs(a.r - reference) < 1e-5 && Math.Abs(c.r - reference) < 1e-5 &&
                          Math.Abs(a.g) > 0 && Math.Abs(a.g - c.g) < 1e-5 && Math.Abs(a.b - c.b) < 1e-5 &&
                          (changes ? Math.Abs(b.r - reference) > 1e-3 && Math.Abs(inverse.r - reference) > 1e-3
                                   : Math.Abs(b.r - reference) < 1e-5)))
                        throw new InvalidDataException("Perspective weight mismatch: " + JsonUtility.ToJson(row));
                }
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(data);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
