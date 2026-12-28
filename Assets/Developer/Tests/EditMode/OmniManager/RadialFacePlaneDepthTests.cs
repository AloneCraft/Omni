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
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            Color sample = Render(FacePlane(), 20f, "LogicalFar", occluder: false,
                stripDistance: 24f, logicalFar: far);
            Assert.That(IsColor(sample, visible ? Strip : Color.black), Is.True, $"far={far} pixel={sample}");
        }

        /// <summary>
        /// 三角形の境目でも、模様の縮小画像(ミップ)が標準と同じ細かさで選ばれる。
        /// 三角形のすぐ外の画素は描かれないが、隣の画素の微分に使われるため、模様の座標を持つ必要がある。
        /// 細かい画像を緑、粗い画像を赤にして、赤い画素を数える。視点を物体座標で渡す経路は OmniNearPatch で通す。
        /// </summary>
        [Test]
        public void TriangleEdgesSelectTheSameMipAsStandard()
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            const int size = 512, grid = 40;
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var texture = new Texture2D(256, 256, TextureFormat.RGBA32, true) { filterMode = FilterMode.Trilinear };
            for (int mip = 0; mip < texture.mipmapCount; mip++)
            {
                int width = Mathf.Max(1, 256 >> mip);
                var colors = new Color[width * width];
                System.Array.Fill(colors, mip <= 3 ? Color.green : Color.red);
                texture.SetPixels(colors, mip);
            }
            texture.Apply(false);
            var vertices = new System.Collections.Generic.List<Vector3>();
            var uvs = new System.Collections.Generic.List<Vector2>();
            var indices = new System.Collections.Generic.List<int>();
            for (int y = 0; y <= grid; y++)
            {
                for (int x = 0; x <= grid; x++)
                {
                    vertices.Add(new Vector3(x / (float)grid - 0.5f, y / (float)grid - 0.5f, 0.02f * Mathf.Sin(x * 1.7f) * Mathf.Cos(y * 1.3f)));
                    uvs.Add(new Vector2(x, y) * (4f / grid));
                    if (x == grid || y == grid)
                        continue;
                    int corner = y * (grid + 1) + x;
                    indices.AddRange(new[] { corner, corner + grid + 1, corner + 1, corner + 1, corner + grid + 1, corner + grid + 2 });
                }
            }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            var target = new RenderTexture(size, size, 32, RenderTextureFormat.ARGBFloat);
            var readback = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            var standard = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            var logarithmic = new Material(RadialTestShaders.Load("Shaders/Unlit.shader"));
            standard.SetTexture("_BaseMap", texture);
            logarithmic.SetTexture("_BaseMap", texture);
            // 描画の途中でUnityが使われていない資産を片付けると、ローカル変数だけが持つ物は消えます。
            foreach (Object item in new Object[] { target, readback, standard, logarithmic, mesh, texture })
                item.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var plate = new GameObject("Plate");
                plate.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = plate.AddComponent<MeshRenderer>();
                plate.transform.position = new Vector3(0, 0, 10);
                plate.transform.localScale = Vector3.one * 9;
                Omni.Logical.Transform.AddTo(plate);
                plate.AddComponent<OmniNearPatch>();

                (int coarse, int covered) Capture(Material material, bool radial)
                {
                    renderer.sharedMaterial = material;
                    var camera = new GameObject("Camera").AddComponent<Camera>();
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                    camera.allowMSAA = false;
                    camera.targetTexture = target;
                    if (radial)
                        camera.gameObject.AddComponent<RadialCamera>();
                    for (int frame = 0; frame < 3; frame++)
                        camera.Render();
                    RenderTexture previous = RenderTexture.active;
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                    RenderTexture.active = previous;
                    Object.DestroyImmediate(camera.gameObject);
                    int coarse = 0, covered = 0;
                    foreach (Color pixel in readback.GetPixels())
                    {
                        coarse += pixel.r > 0.15f ? 1 : 0;
                        covered += pixel.r + pixel.g > 0.15f ? 1 : 0;
                    }
                    return (coarse, covered);
                }

                var actual = Capture(logarithmic, true);
                var expected = Capture(standard, false);
                Assert.That(expected.covered, Is.GreaterThan(size * size / 4), "標準の板が描かれていない");
                Assert.That(actual.covered, Is.EqualTo(expected.covered).Within(size), "板の画素の数");
                Assert.That(actual.coarse, Is.LessThanOrEqualTo(expected.coarse + size / 16), $"粗い画像の画素 標準={expected.coarse} 対数={actual.coarse}");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = previousAsync;
                target.Release();
                foreach (Object item in new Object[] { target, readback, standard, logarithmic, mesh, texture })
                    Object.DestroyImmediate(item);
                UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            }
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
        [TestCase(24, false)]
        [TestCase(32, false)]
        [TestCase(24, true)]
        [TestCase(32, true)]
        public void H2WritesPhysicalDepthForOccludedLongStrip(int bits, bool converted)
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            var sample = Render(converted ? RadialTestShaders.Load("Shaders/Lit.shader") : FacePlane(), 500000, "H2-" + bits + "-" + converted, logicalFar: 1e12f, h2: bits);
            Assert.That(IsColor(sample, Occluder), Is.True);
        }

        // Use the front faces of the LargeWorld 50 km plates in camera space.
        [TestCase(32, 0.05f, false)]
        [TestCase(32, 0.05f, true)]
        [TestCase(24, 1f, false)]
        [TestCase(24, 1f, true)]
        public void H2ConvertedLitResolvesDistantPlates(int bits, float gap, bool farFirst)
        {
            Assume.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            var shader = RadialTestShaders.Load("Shaders/Lit.shader");
            float far = Mathf.Pow(2, 95);
            var name = $"H2-50km-{bits}-{farFirst}";
            Color back = Render(shader, 1, name + "-back", occluder: false, stripDistance: 50000f + gap,
                logicalNear: 0.3f, logicalFar: far, h2: bits, pair: true);
            Assert.That(IsColor(back, Strip), Is.True, "Back plate missing: " + back);
            Color visible = Render(shader, 1, name, stripDistance: 50000f + gap,
                logicalNear: 0.3f, logicalFar: far, h2: bits, pair: true, farFirst: farFirst);
            Assert.That(IsColor(visible, Occluder), Is.True, "Near plate missing: " + visible);
        }

        private static Color Render(Shader shader, float stripLength, string name, bool occluder = true, float radialScale = 1f, float stripDistance = 24f, float logicalNear = 0.03f, float near = 0.03f, int exponent = 0, float logicalFar = 0f, int h2 = 0, bool pair = false, bool farFirst = false)
        {
            Assert.That(shader, Is.Not.Null);
            bool previousAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.EnableKeyword("_EMISSION");
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            // 帯は 1 m の単位の板を、Logical の基底で長さ方向に伸ばす(EarthToMoon のケーブルと同じ作り)。
            const float halfPlate = 5240.778f / 2f;
            Mesh strip = pair ? Quad(halfPlate, halfPlate) : Quad(0.6f, 0.5f);
            Mesh plate = pair ? Quad(halfPlate, halfPlate) : Quad(1f, 1f);
            float front = pair ? 50000f : stripDistance * 0.5f;
            var command = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            Vector4 previousOrtho = Shader.GetGlobalVector("unity_OrthoParams");
            Vector4 previousScreen = Shader.GetGlobalVector("_ScaledScreenParams");
            float previousLogicalFar = Shader.GetGlobalFloat("_RadialGlobal_LogicalFarClip");
            Vector4 previousRange = Shader.GetGlobalVector("_RadialGlobal_LinearDepthRange");
            float previousLogicalNear = Shader.GetGlobalFloat("_RadialGlobal_LogicalNearClip");
            var clusterKeywords = new System.Collections.Generic.List<string>();
            try
            {
                // 前の試験が URP で描くと、クラスターの光の設定だけが残ることがある。Play Mode の終了などで URP が
                // 片付いた後は、その設定が読むデータが無く、直接の描画が飛ばされる。この試験は光を使わないので切る。
                foreach (string cluster in new[] { "_CLUSTER_LIGHT_LOOP", "_FORWARD_PLUS" })
                    if (Shader.IsKeywordEnabled(cluster))
                    {
                        clusterKeywords.Add(cluster);
                        Shader.DisableKeyword(cluster);
                    }
                command.SetGlobalVector("_RadialGlobal_LinearDepthRange",Vector4.zero);
                if (h2 != 0)
                {
                    target.depthStencilFormat = h2 == 24 ?
                        UnityEngine.Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt :
                        UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat_S8_UInt;
                    Assert.That(OmniCameraDepthSampling.TryH2Range(logicalNear,logicalFar,0,h2==24,out var range),Is.True);
                    OmniCameraDepthSampling.BindH2(command,logicalNear,logicalFar,range);
                    command.SetGlobalVector("_RadialGlobal_LinearDepthRange",range);
                }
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
                if (occluder && !farFirst)
                    Draw(command, plate, material, Occluder, front, 1f, radialScale, exponent);
                Draw(command, strip, material, Strip, stripDistance, stripLength, radialScale, exponent);
                if (occluder && farFirst)
                    Draw(command, plate, material, Occluder, front, 1f, radialScale, exponent);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                readback.Apply();
                System.IO.Directory.CreateDirectory("Temp/OmniFacePlaneDepth");
                System.IO.File.WriteAllBytes("Temp/OmniFacePlaneDepth/" + name + ".png", readback.EncodeToPNG());
                if (h2 != 0)
                {
                    var copy = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGBFloat);
                    var reader = new Material(Shader.Find("Hidden/Omni/Verification/DepthDistribution"));
                    try
                    {
                        reader.SetTexture("_Depth",target,RenderTextureSubElement.Depth);
                        int pass = reader.FindPass("ReadAttachment");
                        Assert.That(pass,Is.GreaterThanOrEqualTo(0));
                        Graphics.Blit(null,copy,reader,pass);
                        var request = AsyncGPUReadback.Request(copy);
                        request.WaitForCompletion();
                        Assert.That(request.hasError,Is.False);
                        float raw = request.GetData<Vector4>()[Size/2*(Size+1)].x;
                        double fraction = System.Math.Log((double)(occluder ? front : stripDistance)/logicalNear)/System.Math.Log((double)logicalFar/logicalNear);
                        double index = h2==24 ? 16777215-System.Math.Round(raw*16777215d) :
                            0x3f800000-System.BitConverter.SingleToInt32Bits(raw);
                        Assert.That(index,Is.EqualTo(fraction*(h2==24?16777214:1056964608)).Within(8));
                    }
                    finally { RenderTexture.ReleaseTemporary(copy); Object.DestroyImmediate(reader); }
                }
                return readback.GetPixel(Size / 2, Size / 2);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = previousAsync;
                Shader.SetGlobalVector("_RadialGlobal_LinearDepthRange",previousRange);
                Shader.SetGlobalVector("unity_OrthoParams", previousOrtho);
                Shader.SetGlobalVector("_ScaledScreenParams", previousScreen);
                Shader.SetGlobalFloat("_RadialGlobal_LogicalFarClip", previousLogicalFar);
                Shader.SetGlobalFloat("_RadialGlobal_LogicalNearClip", previousLogicalNear);
                clusterKeywords.ForEach(Shader.EnableKeyword);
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
