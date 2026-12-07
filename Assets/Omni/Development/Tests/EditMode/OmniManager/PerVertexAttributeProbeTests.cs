using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 画素シェーダーが三角形の 3 頂点それぞれの値を読めるか(GetAttributeAtVertex)と、重心座標(SV_Barycentrics)を
    /// 受け取れるかを、実際に描いて確かめます。Radial の奥行きを「面の平面と視線の交点」から作る設計の前提です
    /// (DevelopmentDocs/CurrentWork.md の RADIAL-LONG-TRIANGLE-DEPTH-001)。
    /// </summary>
    public sealed class PerVertexAttributeProbeTests
    {
        private const string ShaderPath = "Assets/Omni/Development/Tests/Fixtures/PerVertexAttribute/PerVertexAttributeProbe.shader";

        private static Color Draw(int pass, out string messages)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            Assert.That(shader, Is.Not.Null, ShaderPath);
            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var material = new Material(shader);
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-1, -1, 0), new Vector3(-1, 3, 0), new Vector3(3, -1, 0) },
                colors = new[] { Color.red, Color.green, Color.blue },
                triangles = new[] { 0, 1, 2 },
            };
            var target = new RenderTexture(16, 16, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(16, 16, TextureFormat.RGBAFloat, false, true);
            var command = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            try
            {
                command.SetRenderTarget(target);
                command.ClearRenderTarget(false, true, new Color(0.25f, 0.25f, 0.25f, 0f));
                command.DrawMesh(mesh, Matrix4x4.identity, material, 0, pass);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
                readback.Apply();
                var text = new System.Text.StringBuilder();
                foreach (ShaderMessage message in ShaderUtil.GetShaderMessages(shader))
                {
                    text.Append(message.severity).Append(": ").Append(message.message).Append(" (").Append(message.platform).Append(")\n");
                }
                messages = "api=" + SystemInfo.graphicsDeviceType + " supported=" + shader.isSupported + "\n" + text;
                return readback.GetPixel(4, 4);
            }
            finally
            {
                RenderTexture.active = previous;
                ShaderUtil.allowAsyncCompilation = previousAsync;
                command.Dispose();
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void FragmentReadsAllThreeVertexValues()
        {
            Color pixel = Draw(0, out string messages);
            // 各頂点の色は 赤・緑・青。頂点 0 の赤、頂点 1 の緑、頂点 2 の青を読めれば白になる(頂点の並びが違っても、3 つとも読めていれば和は 1 以上)。
            Assert.That(pixel.r + pixel.g + pixel.b, Is.EqualTo(3f).Within(1e-3f), "pixel=" + pixel + "\n" + messages);
        }

        [Test]
        public void FragmentReceivesBarycentrics()
        {
            Color pixel = Draw(1, out string messages);
            Assert.That(pixel.r + pixel.g + pixel.b, Is.EqualTo(1f).Within(1e-3f), "pixel=" + pixel + "\n" + messages);
            Assert.That(Mathf.Min(pixel.r, Mathf.Min(pixel.g, pixel.b)), Is.GreaterThan(0.01f), "pixel=" + pixel + "\n" + messages);
        }
    }
}
