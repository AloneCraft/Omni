using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 検証用の交点方式(Hidden/OmniVerification/RadialFacePlaneLit、奥行きを面と視線の交点から作る)と
    /// 奥行き対数補間(Omni/RadialGlobalLit、頂点の位置を補間して戻す)を、同じ場面で描いて比べます。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-1500-radial-face-plane-depth.md
    /// <para>
    /// 場面: カメラの正面 24 m に、縦に長い帯(幅 1.2 m、長さ L)を立て、その手前 12 m に小さい板を置く。
    /// 帯は板の後ろにあるので、画面の中央には板が見えるのが正しい。
    /// </para>
    /// <para>
    /// 奥行き対数補間の崩れ(EarthToMoon の 250〜257 秒)は、この単独の場面では再現しない(2026-11-13。Logical の近接面、写像の強さ、
    /// 位置の指数を変えても、生成済みの Lit は正しく、Omni/RadialGlobalLit は長い帯を近い面で切って描かない)。
    /// 修正前の証拠は EarthToMoon の撮影(DevelopmentDocs/CurrentWork.md の RADIAL-LONG-TRIANGLE-DEPTH-001)。
    /// </para>
    /// </summary>
    public sealed class RadialFacePlaneDepthTests
    {
        private const int Size = 96;
        private static readonly Color Occluder = Color.red;
        private static readonly Color Strip = Color.blue;

        private static Shader FacePlane() => Shader.Find("Hidden/OmniVerification/RadialFacePlaneLit");

        [TestCase("Hidden/OmniVerification/RadialFacePlaneLit")]
        [TestCase("Hidden/OmniVerification/FacePlaneLit")]
        public void FacePlaneShaderCompilesForDx12(string shaderName)
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12), "交点方式は DX12 前提");
            Shader shader = Shader.Find(shaderName);
            Assert.That(shader, Is.Not.Null);
            var messages = new System.Text.StringBuilder();
            foreach (ShaderMessage message in ShaderUtil.GetShaderMessages(shader))
            {
                messages.Append(message.severity).Append(": ").Append(message.message).Append('\n');
            }
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, messages.ToString());
        }

        /// <summary>交点方式では、帯の長さによらず手前の板が見える。</summary>
        [TestCase(1000f, 0)]
        [TestCase(500000f, 0)]
        [TestCase(50000000f, 0)]
        [TestCase(500000f, 27)]
        public void FacePlaneKeepsOccluderInFrontOfLongStrip(float length, int exponent)
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            Color center = Render(FacePlane(), length, "faceplane-" + length + "-e" + exponent, exponent: exponent);
            Assert.That(IsColor(center, Occluder), Is.True, "length=" + length + " center=" + center);
        }

        /// <summary>短い帯では、奥行き対数補間と交点方式のどちらも同じ結果(板が手前)。奥行き対数補間は、製品と同じ生成済みの Lit で描く。</summary>
        [Test]
        public void ShortStripMatchesCurrentMethod()
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            Color current = Render(RadialTestShaders.Load("Shaders/Lit.shader"), 10f, "current-10m");
            Color face = Render(FacePlane(), 10f, "faceplane-10m");
            Assert.That(IsColor(current, Occluder), Is.True, "current=" + current);
            Assert.That(IsColor(face, Occluder), Is.True, "face=" + face);
        }

        /// <summary>板が無いとき、帯は交点方式でも中央に描かれる(交点が作れずに消えていない)。</summary>
        [Test]
        public void FacePlaneDrawsLongStripWithoutOccluder()
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            Color center = Render(FacePlane(), 500000f, "faceplane-500km-alone", occluder: false);
            Assert.That(IsColor(center, Strip), Is.True, "center=" + center);
        }

        [TestCase(23.9f, false)]
        [TestCase(24.1f, true)]
        [TestCase(0f, true)]
        public void LogicalFarClipsPhysicalHitBeforeDepthCompression(float far, bool visible)
        {
            Color sample = Render(FacePlane(), 20f, "LogicalFar", occluder: false,
                stripDistance: 24f, logicalFar: far);
            Assert.That(IsColor(sample, visible ? Strip : Color.black), Is.True, $"far={far} pixel={sample}");
        }

        private static bool IsColor(Color pixel, Color expected)
        {
            return Mathf.Abs(pixel.r - expected.r) < 0.2f && Mathf.Abs(pixel.g - expected.g) < 0.2f && Mathf.Abs(pixel.b - expected.b) < 0.2f;
        }

        private static Mesh Quad(float halfWidth, float halfHeight)
        {
            return new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-halfWidth, -halfHeight, 0), new Vector3(halfWidth, -halfHeight, 0),
                    new Vector3(-halfWidth, halfHeight, 0), new Vector3(halfWidth, halfHeight, 0),
                },
                normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
                tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one },
                triangles = new[] { 0, 2, 1, 1, 2, 3 },
            };
        }

        /// <summary>板(赤)を先に、帯(青)を後に描き、画面の中央の色を返します。</summary>
        private static Color Render(Shader shader, float stripLength, string name, bool occluder = true, float radialScale = 1f, float stripDistance = 24f, float logicalNear = 0.03f, float near = 0.03f, int exponent = 0, float logicalFar = 0f)
        {
            Assert.That(shader, Is.Not.Null);
            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.EnableKeyword("_EMISSION");
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            // 帯は 1 m の単位の板を、Logical の基底で長さ方向に伸ばす(EarthToMoon のケーブルと同じ作り)。
            Mesh strip = Quad(0.6f, 0.5f);
            Mesh plate = Quad(1f, 1f);
            var command = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            Vector4 previousOrtho = Shader.GetGlobalVector("unity_OrthoParams");
            Vector4 previousScreen = Shader.GetGlobalVector("_ScaledScreenParams");
            float previousLogicalFar = Shader.GetGlobalFloat("_RadialGlobal_LogicalFarClip");
            float previousLogicalNear = Shader.GetGlobalFloat("_RadialGlobal_LogicalNearClip");
            try
            {
                target.Create();
                Matrix4x4 projection = Matrix4x4.Perspective(60, 1, near, 1000);
                Matrix4x4 view = Matrix4x4.Scale(new Vector3(1, 1, -1));
                command.SetRenderTarget(target);
                command.SetViewport(new Rect(0, 0, Size, Size));
                command.SetViewProjectionMatrices(view, projection);
                command.ClearRenderTarget(true, true, Color.black, 1.0f);
                command.SetGlobalVector("unity_OrthoParams", new Vector4(30, 30, 0, 0));
                command.SetGlobalVector("_ScaledScreenParams", new Vector4(Size, Size, 1f + 1f / Size, 1f + 1f / Size));
                command.SetGlobalFloat("_RadialGlobal_LogicalFarClip", logicalFar);
                command.SetGlobalFloat("_RadialGlobal_LogicalNearClip", logicalNear);
                if (occluder)
                {
                    Draw(command, plate, material, Occluder, stripDistance * 0.5f, 1f, radialScale, exponent);
                }
                Draw(command, strip, material, Strip, stripDistance, stripLength, radialScale, exponent);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                readback.Apply();
                System.IO.Directory.CreateDirectory("Temp/OmniFacePlaneDepth");
                System.IO.File.WriteAllBytes("Temp/OmniFacePlaneDepth/" + name + ".png", readback.EncodeToPNG());
                return readback.GetPixel(Size / 2, Size / 2);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = previousAsync;
                Shader.SetGlobalVector("unity_OrthoParams", previousOrtho);
                Shader.SetGlobalVector("_ScaledScreenParams", previousScreen);
                Shader.SetGlobalFloat("_RadialGlobal_LogicalFarClip", previousLogicalFar);
                Shader.SetGlobalFloat("_RadialGlobal_LogicalNearClip", previousLogicalNear);
                RenderTexture.active = previous;
                command.Dispose();
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(strip);
                Object.DestroyImmediate(plate);
            }
        }

        private static void Draw(CommandBuffer command, Mesh mesh, Material material, Color color, float depth, float lengthScale, float radialScale, int exponent)
        {
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", Color.black);
            block.SetColor("_EmissionColor", color);
            block.SetFloat("_RadialGlobal_UseRadialTransform", 1);
            block.SetFloat("_RadialGlobal_Mode", 0);
            block.SetFloat("_RadialGlobal_LinearRadius", 10f);
            block.SetFloat("_RadialGlobal_RadialScale", radialScale);
            block.SetFloat("_RadialGlobal_Log2ViewScale", 0f);
            // 位置と基底は「仮数 × 2^指数」で渡す(EarthToMoon などの Logical の物体と同じ形)。
            float packetScale = Mathf.Pow(2f, exponent);
            block.SetVector("_RadialGlobal_RadialTransformRelative", new Vector4(0, 0, depth / packetScale, 0));
            block.SetVector("_RadialGlobal_RadialTransformExponents", new Vector4(exponent, exponent, 0, 0));
            block.SetVector("_RadialGlobal_RadialTransformBasisRow0", new Vector4(1f / packetScale, 0, 0, 0));
            block.SetVector("_RadialGlobal_RadialTransformBasisRow1", new Vector4(0, lengthScale / packetScale, 0, 0));
            block.SetVector("_RadialGlobal_RadialTransformBasisRow2", new Vector4(0, 0, 1f / packetScale, 0));
            block.SetVector("_RadialGlobal_RadialTransformNormalRow0", new Vector4(1, 0, 0, 0));
            block.SetVector("_RadialGlobal_RadialTransformNormalRow1", new Vector4(0, 1f / lengthScale, 0, 0));
            block.SetVector("_RadialGlobal_RadialTransformNormalRow2", new Vector4(0, 0, 1, 0));
            block.SetFloat("_RadialGlobal_UseRigidAnchor", 0f);
            block.SetVector("_RadialGlobal_EyeRelative", Vector4.zero);
            block.SetFloat("_RadialGlobal_EyeRelativeExponent", 0);
            block.SetVector("_RadialGlobal_ViewRow0", new Vector4(1, 0, 0, 0));
            block.SetVector("_RadialGlobal_ViewRow1", new Vector4(0, 1, 0, 0));
            block.SetVector("_RadialGlobal_ViewRow2", new Vector4(0, 0, -1, 0));
            command.DrawMesh(mesh, Matrix4x4.TRS(new Vector3(0, 0, depth), Quaternion.identity, Vector3.one), material, 0, 0, block);
        }
    }
}
