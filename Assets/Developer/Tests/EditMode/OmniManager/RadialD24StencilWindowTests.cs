using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    public sealed class RadialD24StencilWindowTests
    {
        private const int Size = 128;
        private const string ShaderPath = "Assets/Developer/Tests/Fixtures/CustomShaders/D24StencilWindow.shader";
        private const GraphicsFormat RequiredFormat = GraphicsFormat.D24_UNorm_S8_UInt;
        private const float FrontFraction = 0.25f;
        private const float WindowFraction = 0.5f;
        private const float BackFraction = 0.75f;
        private static readonly int WindowRect = Shader.PropertyToID("_WindowRect");
        private static readonly int WindowCurve = Shader.PropertyToID("_WindowCurve");
        private static readonly int Log2LogicalDistance = Shader.PropertyToID("_Log2LogicalDistance");
        private static readonly int WindowColor = Shader.PropertyToID("_WindowColor");
        private static readonly int CameraDepthTexture = Shader.PropertyToID("_CameraDepthTexture");
        private static readonly Vector4 CopyMarker = new(-0.5f, 0.68f, 0.5f, 0.88f);

        [Test]
        public void D24StencilWindowSurvivesPerspectiveDepthCopyAndClearsForNextFrame()
        {
            CaptureWindow();
            if (OmniCameraDepthSampling.UseH2)
                CaptureFormat(GraphicsFormat.D32_SFloat_S8_UInt);
        }

        [MenuItem("Omni/Verification/Capture D24S8 Stencil Window")]
        private static void CaptureWindow() => CaptureFormat(RequiredFormat);

        private static void CaptureFormat(GraphicsFormat format)
        {
            bool d24 = format == RequiredFormat;
            Assert.That(OmniCameraDepthSampling.SupportsH2Device, Is.True, SystemInfo.graphicsDeviceType.ToString());
            Assert.That(SystemInfo.usesReversedZBuffer, Is.True);
            Assert.That(SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render), Is.True);
            var source = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Assert.That(source, Is.Not.Null, "The demo needs an active URP asset.");
            var sourceRenderer = source.rendererDataList.ToArray().OfType<UniversalRendererData>().FirstOrDefault();
            Assert.That(sourceRenderer, Is.Not.Null, "The demo needs a Universal Renderer.");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            Assert.That(shader, Is.Not.Null, ShaderPath);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);

            var oldDefault = GraphicsSettings.defaultRenderPipeline;
            var oldQuality = QualitySettings.renderPipeline;
            var qualityPath = AssetDatabase.GetAssetPath(oldQuality);
            var sourcePath = AssetDatabase.GetAssetPath(source);
            var oldActive = RenderTexture.active;
            var renderer = Object.Instantiate(sourceRenderer);
            var pipeline = Object.Instantiate(source);
            pipeline.hideFlags = renderer.hideFlags = HideFlags.HideAndDontSave;
            var material = new Material(shader);
            var seedMaterial = new Material(shader);
            var seedMesh = new Mesh { name = "D24S8 Camera Depth Seed" };
            var seedObject = new GameObject("D24S8 Camera Depth Seed", typeof(MeshFilter), typeof(MeshRenderer))
                { hideFlags = HideFlags.HideAndDontSave };
            var cameraObject = new GameObject("Omni D24S8 Stencil Window") { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            {
                antiAliasing = 1, depthStencilFormat = format, name = "Omni D24S8 Window Target"
            };
            var pixels = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true);
            var preview = new Texture2D(Size, Size, TextureFormat.RGB24, false, true);
            var camera = cameraObject.AddComponent<Camera>();
            var observations = new FrameObservation();
            var beforeCopy = new WindowPass(material, observations, true);
            var afterCopy = new WindowPass(material, observations, false);
            try
            {
                renderer.rendererFeatures.Clear();
                renderer.renderingMode = RenderingMode.Forward;
                renderer.depthPrimingMode = DepthPrimingMode.Disabled;
                renderer.copyDepthMode = CopyDepthMode.ForcePrepass;
                renderer.depthAttachmentFormat = (DepthFormat)format;
                renderer.depthTextureFormat = DepthFormat.Depth_32;
                renderer.tileOnlyMode = false;
                pipeline.msaaSampleCount = 1;
                pipeline.renderScale = 1f;
                pipeline.supportsCameraDepthTexture = true;
                pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras = false;
                using (var settings = new SerializedObject(pipeline))
                {
                    var renderers = settings.FindProperty("m_RendererDataList");
                    renderers.arraySize = 1;
                    renderers.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                    settings.FindProperty("m_DefaultRendererIndex").intValue = 0;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }

                QualitySettings.renderPipeline = pipeline;
                camera.enabled = false;
                camera.cameraType = CameraType.Game;
                int occupied = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include)
                    .Where(item => item.gameObject != seedObject)
                    .Aggregate(0, (mask, item) => mask | (1 << item.gameObject.layer));
                int layer = Enumerable.Range(8, 24).Reverse().Where(index => (occupied & (1 << index)) == 0).DefaultIfEmpty(-1).First();
                Assert.That(layer, Is.GreaterThanOrEqualTo(0), "A private layer is required for the prepass seed.");
                seedObject.layer = layer;
                seedObject.transform.position = new Vector3(0f, 0f, 2f);
                seedMesh.vertices = new[] { Vector3.left, Vector3.up, Vector3.right };
                seedMesh.triangles = new[] { 0, 1, 2 };
                seedObject.GetComponent<MeshFilter>().sharedMesh = seedMesh;
                seedMaterial.SetVector(WindowRect, CopyMarker);
                seedObject.GetComponent<MeshRenderer>().sharedMaterial = seedMaterial;
                camera.cullingMask = 1 << layer;
                camera.aspect = 1;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 100f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.allowMSAA = false;
                camera.allowHDR = true;
                camera.targetTexture = target;
                cameraObject.AddComponent<RadialCamera>();
                camera.GetUniversalAdditionalCameraData().requiresDepthTexture = true;
                Assert.That(target.Create(), Is.True, $"Unable to allocate the {format} demo target.");
                Assert.That(target.depthStencilFormat, Is.EqualTo(format));

                var request = new RenderPipeline.StandardRequest { destination = target };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                string directory = Path.Combine("TestResults", d24 ? "D24StencilWindow" : "D32StencilWindow", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(directory);
                // The window's procedural passes consume the same camera packet as registered external draw paths.
                using var packetTarget = RadialGlobalRenderSystem.RegisterAdditionalSharedCameraPacketTargetProvider(
                    () => RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket);
                RenderPipelineManager.beginCameraRendering += Enqueue;
                try
                {
                    DrawFrame(false, "window-left");
                    DrawFrame(true, "window-right");
                }
                finally
                {
                    RenderPipelineManager.beginCameraRendering -= Enqueue;
                }
                Debug.Log($"{target.depthStencilFormat} ステンシルと Radial 直線深度: {Path.GetFullPath(directory)}");

                void Enqueue(ScriptableRenderContext context, Camera renderingCamera)
                {
                    if (renderingCamera != camera)
                        return;
                    var activeRenderer = camera.GetUniversalAdditionalCameraData().scriptableRenderer;
                    activeRenderer.EnqueuePass(beforeCopy);
                    activeRenderer.EnqueuePass(afterCopy);
                }

                void DrawFrame(bool right, string name)
                {
                    observations.Reset(right);
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                    pixels.Apply(false, false);
                    var captured = pixels.GetPixels();
                    preview.SetPixels(captured);
                    preview.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(directory, name + ".png"), preview.EncodeToPNG());
                    Color AtClipPixel(int x, int y) => captured[ReadbackIndex(x, y)];
                    int inside = right ? 99 : 29;
                    int outside = right ? 29 : 99;
                    var receipt = new CaptureReceipt
                    {
                        stencilWriteAttachment = observations.BeforeFormat.ToString(),
                        stencilReadAttachment = observations.AfterFormat.ToString(),
                        perspectiveCopy = observations.CopyFormat.ToString(),
                        depthCopySource = observations.CopySourceFormat.ToString(),
                        sameDrawingAttachment = observations.SameAttachment,
                        linearRange = observations.LinearRange,
                        radialMode = observations.Mode,
                        windowX = inside,
                        outsideX = outside,
                        visibleInWindow = AtClipPixel(inside, 48),
                        visibleOutsideWindow = AtClipPixel(outside, 48),
                        foregroundInWindow = AtClipPixel(inside, 80),
                        copiedPerspectiveDepth = AtClipPixel(64, 114).g,
                        expectedPerspectiveDepth = observations.ExpectedCopyDepth
                    };
                    File.WriteAllText(Path.Combine(directory, name + ".json"), JsonUtility.ToJson(receipt, true));

                    Assert.That(observations.BeforeFormat, Is.EqualTo(format), "Stencil writer attachment");
                    Assert.That(observations.AfterFormat, Is.EqualTo(format), "Stencil reader attachment");
                    Assert.That(observations.SameAttachment, Is.True, "The copy must keep the same drawing attachment.");
                    Assert.That(observations.CopyFormat, Is.EqualTo(GraphicsFormat.R32_SFloat), "The real URP sampling copy must exist.");
                    Assert.That(observations.CopySourceFormat, Is.EqualTo(GraphicsFormat.D32_SFloat), "A separate depth prepass must feed the copy.");
                    Assert.That(observations.LinearRange.w, Is.GreaterThan(0f), "Depth packet did not select linear encoding.");
                    Assert.That(observations.Mode, Is.EqualTo(0f), "Expected the Smooth Log camera curve.");

                    if (OmniCameraDepthSampling.UseH2)
                        Assert.That(observations.LinearRange.z, Is.EqualTo(d24 ? -1f : -2f), "Wrong H2 attachment mode");
                    CheckColor(receipt.visibleInWindow, 0f, 1f - WindowFraction, 1f, "visible through the window");
                    CheckColor(receipt.visibleOutsideWindow, 0f, 1f - BackFraction, 0f, "outside, including the previous window");
                    CheckColor(receipt.foregroundInWindow, 1f, 1f - FrontFraction, 0f, "the foreground occluder wins");
                    CheckColor(AtClipPixel(outside, 80), 1f, 1f - FrontFraction, 0f, "foreground outside the window");
                    Assert.That(receipt.expectedPerspectiveDepth, Is.GreaterThan(0f));
                    Assert.That(receipt.copiedPerspectiveDepth, Is.GreaterThan(0f), "The captured value must come from the depth seed.");
                    Assert.That(receipt.copiedPerspectiveDepth, Is.EqualTo(receipt.expectedPerspectiveDepth)
                        .Within(Math.Max(1e-7f, receipt.expectedPerspectiveDepth * 0.01f)), "GPU readback of the perspective depth copy");
                    CheckColor(AtClipPixel(64, 124), 0f, 0f, 0f, "clear background");
                    CheckFullFrame(captured, right, receipt.expectedPerspectiveDepth);
                }
            }
            finally
            {
                RenderTexture.active = oldActive;
                // Unity can unload the original asset while the temporary pipeline is active.
                if (!oldQuality && !string.IsNullOrEmpty(qualityPath))
                    oldQuality = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(qualityPath);
                QualitySettings.renderPipeline = oldQuality;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(seedObject);
                Object.DestroyImmediate(seedMesh);
                Object.DestroyImmediate(seedMaterial);
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(preview);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(pipeline);
                Object.DestroyImmediate(renderer);
                Assert.That(GraphicsSettings.defaultRenderPipeline, Is.EqualTo(oldDefault));
                Assert.That(QualitySettings.renderPipeline, Is.EqualTo(oldQuality));
                Assert.That(AssetDatabase.GetAssetPath(GraphicsSettings.currentRenderPipeline), Is.EqualTo(sourcePath));
            }
        }

        [Serializable]
        private sealed class CaptureReceipt
        {
            public string stencilWriteAttachment, stencilReadAttachment, depthCopySource, perspectiveCopy;
            public bool sameDrawingAttachment;
            public Vector4 linearRange;
            public float radialMode;
            public int windowX, outsideX;
            public Color visibleInWindow, visibleOutsideWindow, foregroundInWindow;
            public float copiedPerspectiveDepth, expectedPerspectiveDepth;
        }

        private static void CheckColor(Color value, float red, float linearDepth, float blue, string region)
        {
            Assert.That(value.r, Is.EqualTo(red).Within(0.002f), region + " color R");
            Assert.That(value.b, Is.EqualTo(blue).Within(0.002f), region + " color B");
            Assert.That(value.g, Is.EqualTo(linearDepth).Within(0.002f), region + " observed SV_Depth encoding");
        }

        // The procedural vertex writes clip coordinates directly. On the required D3D12 render target,
        // its top row arrives as the lowest row of ReadPixels for this URP render request.
        private static int ReadbackIndex(int x, int clipY) => (Size - 1 - clipY) * Size + x;

        private static void CheckFullFrame(Color[] values, bool right, float copiedDepth)
        {
            float leftEdge = right ? -0.12f : -0.82f;
            float rightEdge = right ? 0.82f : 0.12f;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float sx = (x + 0.5f) * (2f / Size) - 1f;
                float sy = (y + 0.5f) * (2f / Size) - 1f;
                bool painted = Mathf.Abs(sx) < 0.94f && Mathf.Abs(sy) < 0.5f;
                bool front = painted && sy > 0f;
                bool window = painted && !front && sx > leftEdge && sx < rightEdge;
                bool marker = sx > CopyMarker.x && sx < CopyMarker.z && sy > CopyMarker.y && sy < CopyMarker.w;
                float expectedDepth = front ? 1f - FrontFraction : window ? 1f - WindowFraction
                    : painted ? 1f - BackFraction : marker ? copiedDepth : 0f;
                Color value = values[ReadbackIndex(x, y)];
                float tolerance = marker ? Math.Max(1e-7f, copiedDepth * 0.01f) : 0.002f;
                if (!(Mathf.Abs(value.r - (front || marker ? 1f : 0f)) <= 0.002f &&
                      Mathf.Abs(value.b - (window || marker ? 1f : 0f)) <= 0.002f &&
                      Mathf.Abs(value.g - expectedDepth) <= tolerance))
                    Assert.Fail($"Unexpected stencil or depth at ({x}, {y}), RGB {value}, mapped depth {expectedDepth}.");
            }
        }

        private sealed class FrameObservation
        {
            internal bool Right;
            internal TextureHandle Attachment;
            internal GraphicsFormat BeforeFormat, AfterFormat, CopySourceFormat, CopyFormat;
            internal bool SameAttachment;
            internal Vector4 LinearRange;
            internal float Mode;
            internal float ExpectedCopyDepth;

            internal void Reset(bool right)
            {
                Right = right;
                Attachment = TextureHandle.nullHandle;
                BeforeFormat = AfterFormat = CopySourceFormat = CopyFormat = GraphicsFormat.None;
                SameAttachment = false;
                LinearRange = default;
                Mode = float.NaN;
                ExpectedCopyDepth = float.NaN;
            }
        }

        private sealed class WindowPass : ScriptableRenderPass
        {
            private readonly Material material;
            private readonly FrameObservation frame;
            private readonly bool before;

            private sealed class PassData
            {
                internal Material Material;
                internal Draw[] Draws;
                internal TextureHandle DepthCopy;
            }

            private readonly struct Draw
            {
                internal readonly int Pass;
                internal readonly MaterialPropertyBlock Properties;

                internal Draw(int pass, Vector4 rectangle, Vector4 curve, float logDistance, Color color)
                {
                    Pass = pass;
                    Properties = new MaterialPropertyBlock();
                    Properties.SetVector(WindowRect, rectangle);
                    Properties.SetVector(WindowCurve, curve);
                    Properties.SetFloat(Log2LogicalDistance, logDistance);
                    Properties.SetColor(WindowColor, color);
                }
            }

            internal WindowPass(Material material, FrameObservation frame, bool before)
            {
                this.material = material;
                this.frame = frame;
                this.before = before;
                renderPassEvent = RenderPassEvent.AfterRenderingPrePasses + (before ? -1 : 1);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                var cameraData = data.Get<UniversalCameraData>();
                var camera = cameraData.camera;
                var attachment = resources.activeDepthTexture;
                if (!attachment.IsValid() || !RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet))
                    return;

                var format = graph.GetRenderTargetInfo(attachment).format;
                var copy = TextureHandle.nullHandle;
                if (before)
                {
                    frame.Attachment = attachment;
                    frame.BeforeFormat = format;
                }
                else
                {
                    frame.AfterFormat = format;
                    frame.SameAttachment = attachment == frame.Attachment;
                    copy = OmniCameraDepthSampling.GetPerspectiveDepth(data, resources);
                    if (copy.IsValid() && copy != attachment && copy != resources.cameraDepthTexture)
                    {
                        frame.CopyFormat = graph.GetRenderTargetInfo(copy).format;
                        frame.CopySourceFormat = graph.GetRenderTargetInfo(resources.cameraDepthTexture).format;
                        Vector4 row = packet.SplitProjection.x > 0.5f
                            ? new Vector4(0f, 0f, packet.SplitProjection.z, packet.SplitProjection.w)
                            : GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), true).GetRow(2);
                        double seedMapped = packet.LinearDepthRange.z < 0 ? 1.0 :
                            packet.LinearDepthRange.x + 0.375 * packet.LinearDepthRange.z;
                        frame.ExpectedCopyDepth = (float)(row.w / seedMapped - row.z);
                    }
                }
                frame.Mode = packet.Curve.y;
                frame.LinearRange = packet.LinearDepthRange;
                if (!(packet.LinearDepthRange.w > 0f))
                    return;

                var window = frame.Right ? new Vector4(-0.12f, -0.5f, 0.82f, 0.5f)
                    : new Vector4(-0.82f, -0.5f, 0.12f, 0.5f);
                using var builder = graph.AddRasterRenderPass<PassData>(before ? "D24S8 Window Mask" : "D24S8 Through Window", out var pass);
                pass.Material = material;
                pass.DepthCopy = frame.CopyFormat == GraphicsFormat.R32_SFloat ? copy : TextureHandle.nullHandle;
                pass.Draws = before
                    ? new[] { new Draw(0, window, packet.Curve, 0f, Color.black),
                        Surface(1, new Vector4(-0.94f, 0f, 0.94f, 0.5f), FrontFraction, Color.red),
                        Surface(1, new Vector4(-0.94f, -0.5f, 0.94f, 0f), BackFraction, Color.black) }
                    : new[] { Surface(2, new Vector4(-0.94f, -0.5f, 0.94f, 0.5f), WindowFraction, Color.blue),
                        new Draw(4, CopyMarker, packet.Curve, 0f, Color.black) };
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(attachment, AccessFlags.ReadWrite);
                if (pass.DepthCopy.IsValid())
                    builder.UseGlobalTexture(CameraDepthTexture, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (PassData commands, RasterGraphContext context) =>
                {
                    foreach (var draw in commands.Draws)
                    {
                        if (draw.Pass == 4 && !commands.DepthCopy.IsValid())
                            continue;
                        context.cmd.DrawProcedural(Matrix4x4.identity, commands.Material, draw.Pass,
                            MeshTopology.Triangles, 3, 1, draw.Properties);
                    }
                });

                Draw Surface(int index, Vector4 rect, float fraction, Color color)
                {
                    // Independent double-precision inverse of F(d) = log2(1 + d*M).
                    double mapped = packet.LinearDepthRange.x + (double)packet.LinearDepthRange.z * fraction;
                    float logDistance = packet.LinearDepthRange.z < 0
                        ? (float)(Math.Log(packet.LogicalNearClip,2) +
                            fraction * Math.Log((double)packet.LogicalFarClip/packet.LogicalNearClip,2))
                        : (float)(Math.Log(Math.Pow(2, mapped) - 1, 2) - packet.Curve.w);
                    return new Draw(index, rect, packet.Curve, logDistance, color);
                }
            }
        }
    }
}
