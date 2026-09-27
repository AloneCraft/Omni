using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Tests
{
    /// <summary>Functions/Decalの元入力検証を、非trace→trace→非traceの順序で観測します。</summary>
    public sealed class DecalBrgGraphicsStateTraceDiagnosticTests
    {
        [Test, Order(0)] public void ControlBefore_OriginalSurfaceInputs() => Run(0, false);
        [Test, Order(1)] public void Trace_OriginalSurfaceInputs() => Run(1, true);
        [Test, Order(2)] public void ControlAfter_OriginalSurfaceInputs() => Run(2, false);

        private static void Run(int sequence, bool traceEnabled)
        {
            var helper = new DecalVerificationSceneTests();
            helper.UseSynchronousShaderCompilationForMeasurements();
            try { helper.RunGraphicsStateTraceDiagnostic(sequence, traceEnabled); }
            finally { helper.RestoreShaderCompilationState(); }
        }
    }

    public sealed partial class DecalVerificationSceneTests
    {
        // nullなら既存テストに観測追加を行いません。製品描画やSceneの設定値ではありません。
        private GraphicsTraceCaseObserver graphicsTraceObserver;

        internal void RunGraphicsStateTraceDiagnostic(int sequence, bool traceEnabled)
        {
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgGraphicsTrace",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + sequence + (traceEnabled ? "-trace" : "-control")));
            Directory.CreateDirectory(directory);
            var observer = new GraphicsTraceCaseObserver(directory, sequence, traceEnabled);
            GraphicsTraceCaseObserver previousObserver = graphicsTraceObserver;
            bool previousRequest = useStandardCameraRenderRequest;
            bool previousResidentReadback = readResidentBeforeCapture;
            bool previousIndependentMask = drawIndependentFootprintMask;
            graphicsTraceObserver = observer;
            useStandardCameraRenderRequest = false;
            readResidentBeforeCapture = false;
            drawIndependentFootprintMask = false;
            try
            {
                // 元検証の準備・描画・順序・判定を変更せず、1回だけ実行します。
                SurfaceInputs_RemainFixedAcrossOctaveSteps(RenderingRegressionRenderingMode.ForwardPlus, false, true);
                observer.report.originalTestPassed = true;
            }
            catch (Exception exception)
            {
                observer.report.originalFailure = exception.ToString();
                throw;
            }
            finally
            {
                graphicsTraceObserver = previousObserver;
                useStandardCameraRenderRequest = previousRequest;
                readResidentBeforeCapture = previousResidentReadback;
                drawIndependentFootprintMask = previousIndependentMask;
                observer.Finish();
            }
            Assert.That(observer.report.observationErrors, Is.Empty, "Graphics state observation failed: " + directory);
            if (traceEnabled)
                Assert.That(observer.report.requests.All(request => request.traceStatus == "Captured" || request.traceStatus == "CapturedEmpty"),
                    Is.True, "GraphicsStateCollection unavailable/incomplete; no draw conclusion may be drawn: " + directory);
        }

        /// <summary>3つの対照ごとに所有し、requestと原検証の失敗を対応付けます。</summary>
        private sealed class GraphicsTraceCaseObserver
        {
            internal readonly GraphicsTraceCaseReport report;
            private readonly string directory;
            private readonly HashSet<string> observedVariants = new();
            private readonly HashSet<string> observedStates = new();

            internal GraphicsTraceCaseObserver(string directory, int sequence, bool traceEnabled)
            {
                this.directory = directory;
                report = new GraphicsTraceCaseReport
                {
                    sequence = sequence, traceEnabled = traceEnabled, testName = TestContext.CurrentContext.Test.Name,
                    graphicsDevice = SystemInfo.graphicsDeviceType.ToString(), unityVersion = Application.unityVersion,
                    startedUtc = DateTime.UtcNow.ToString("O")
                };
            }

            internal GraphicsTraceRequest Begin(Camera camera, Renderer receiver, string captureDirectory, string stem)
            {
                var request = new GraphicsTraceRequest(this, camera, receiver, captureDirectory, stem);
                report.requests.Add(request.record);
                request.Begin();
                return request;
            }

            internal bool FirstVariant(string key) => observedVariants.Add(key);
            internal bool FirstState(string key) => observedStates.Add(key);

            internal void Finish()
            {
                report.finishedUtc = DateTime.UtcNow.ToString("O");
                try { File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(report, true)); }
                catch (Exception exception)
                {
                    // 元テストの例外を、計測結果保存の例外で置き換えません。
                    report.observationErrors.Add("Case report save failed: " + exception);
                    TestContext.Error.WriteLine("Graphics trace report could not be saved: " + directory + "\n" + exception);
                }
                TestContext.WriteLine(directory);
            }
        }

        /// <summary>一つの本Captureだけを囲み、自分が開始したtrace以外を停止しません。</summary>
        private sealed class GraphicsTraceRequest
        {
            internal readonly GraphicsTraceRequestRecord record;
            private readonly GraphicsTraceCaseObserver owner;
            private readonly Camera camera;
            private readonly Renderer receiver;
            private GraphicsStateCollection collection;
            private bool ownsStartedTrace;
            private bool completed;

            internal GraphicsTraceRequest(GraphicsTraceCaseObserver owner, Camera camera, Renderer receiver,
                string directory, string stem)
            {
                this.owner = owner;
                this.camera = camera;
                this.receiver = receiver;
                record = new GraphicsTraceRequestRecord
                {
                    stem = stem, captureDirectory = directory, traceEnabled = owner.report.traceEnabled,
                    requestFile = Path.Combine(directory, stem + "-graphics-trace.json"),
                    traceStatus = owner.report.traceEnabled ? "NotStarted" : "ControlDisabled"
                };
            }

            internal void Begin()
            {
                record.beginTime = EditorApplication.timeSinceStartup;
                try { record.before = ReadGraphicsTraceCpuState(camera, receiver); }
                catch (Exception exception) { ObservationError("before CPU state", exception); }
                if (!record.traceEnabled) return;
                try
                {
                    if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                    {
                        record.traceStatus = "Unavailable";
                        record.unavailableReason = "Null graphics device.";
                        return;
                    }
                    collection = new GraphicsStateCollection
                    {
                        name = "Owned Decal request graphics trace: " + record.stem,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    record.beginSucceeded = collection.BeginTrace();
                    ownsStartedTrace = record.beginSucceeded;
                    record.traceStatus = ownsStartedTrace ? "Tracing" : "Unavailable";
                    if (!ownsStartedTrace)
                        record.unavailableReason = "BeginTrace returned false; no other collection is stopped or cleared.";
                }
                catch (Exception exception)
                {
                    record.traceStatus = "Unavailable";
                    record.unavailableReason = "GraphicsStateCollection begin failed: " + exception;
                }
            }

            internal void Complete(LightingVerificationCaptureService.Capture capture)
            {
                if (completed) return;
                completed = true;
                try
                {
                    // CaptureHdrが戻った直後に停止します。呼出し元の独立DepthOnlyはまだ実行されていません。
                    if (ownsStartedTrace && collection != null)
                    {
                        record.ownedTraceWasActiveAtEnd = collection.isTracing;
                        if (record.ownedTraceWasActiveAtEnd)
                        {
                            record.endAttempted = true;
                            collection.EndTrace();
                            record.endSucceeded = !collection.isTracing;
                        }
                        else
                        {
                            record.traceStatus = "Unavailable";
                            record.unavailableReason = "Owned trace stopped before request completion; trace completeness is unknown.";
                        }
                        ownsStartedTrace = false;
                    }
                    record.endTime = EditorApplication.timeSinceStartup;
                    record.after = ReadGraphicsTraceCpuState(camera, receiver);
                    record.captureReturned = capture != null;
                    if (capture != null)
                    {
                        record.imageSignal = MeasureBrgImageSignal(capture);
                        record.hasRadialSnapshot = capture.HasRadialSnapshot;
                        record.radialActive = capture.RadialActive;
                        record.octaveStep = capture.RadialGpuFrame.RadialScale;
                        record.log2ViewScale = capture.RadialGpuFrame.Log2ViewScale;
                    }
                    if (record.beginSucceeded && record.endSucceeded)
                    {
                        ExportStates();
                        record.traceStatus = record.variants.Count == 0 || record.totalGraphicsStateCount == 0 ? "CapturedEmpty" : "Captured";
                    }
                    else if (record.beginSucceeded && record.traceStatus == "Tracing")
                    {
                        record.traceStatus = "Unavailable";
                        record.unavailableReason = "Owned EndTrace did not confirm completion.";
                    }
                }
                catch (Exception exception)
                {
                    ObservationError("request trace completion", exception);
                    if (record.traceEnabled)
                    {
                        record.traceStatus = "Unavailable";
                        record.unavailableReason = exception.ToString();
                    }
                }
                finally
                {
                    if (ownsStartedTrace && !record.endAttempted && collection != null)
                    {
                        // 上で別の処理が例外になっても、開始成功した自分のcollectionだけを終了します。
                        try
                        {
                            if (collection.isTracing)
                            {
                                record.endAttempted = true;
                                collection.EndTrace();
                            }
                            record.endSucceeded = !collection.isTracing;
                        }
                        catch (Exception exception) { ObservationError("owned trace cleanup", exception); }
                        ownsStartedTrace = false;
                    }
                    if (collection != null)
                    {
                        try { UnityEngine.Object.DestroyImmediate(collection); }
                        catch (Exception exception) { ObservationError("owned collection disposal", exception); }
                        collection = null;
                    }
                    record.completed = true;
                    try { File.WriteAllText(record.requestFile, JsonUtility.ToJson(record, true)); }
                    catch (Exception exception) { ObservationError("request report save", exception); }
                }
            }

            private void ObservationError(string stage, Exception exception)
            {
                string failure = record.stem + ": " + stage + ": " + exception;
                record.errors.Add(failure);
                owner.report.observationErrors.Add(failure);
            }

            private void ExportStates()
            {
                record.variantCount = collection.variantCount;
                record.totalGraphicsStateCount = collection.totalGraphicsStateCount;
                record.traceGraphicsDevice = collection.graphicsDeviceType.ToString();
                record.tracePlatform = collection.runtimePlatform.ToString();
                var variants = new List<GraphicsStateCollection.ShaderVariant>();
                collection.GetVariants(variants);
                foreach (var variant in variants)
                {
                    var item = new GraphicsTraceVariant
                    {
                        shader = variant.shader != null ? variant.shader.name : "<null>",
                        shaderPath = variant.shader != null ? AssetDatabase.GetAssetPath(variant.shader) : "",
                        shaderEntityId = variant.shader != null ? EntityId.ToULong(variant.shader.GetEntityId()).ToString() : "",
                        subshaderIndex = variant.passId.SubshaderIndex, passIndex = variant.passId.PassIndex,
                        keywords = (variant.keywords ?? Array.Empty<LocalKeyword>()).Select(keyword => keyword.name).OrderBy(name => name).ToArray()
                    };
                    if (variant.shader != null)
                    {
                        item.shaderGuid = AssetDatabase.AssetPathToGUID(item.shaderPath);
                        try
                        {
                            var pass = ShaderUtil.GetShaderData(variant.shader).GetSubshader((int)item.subshaderIndex).GetPass((int)item.passIndex);
                            item.passName = pass.Name;
                            item.lightMode = pass.FindTagValue(new ShaderTagId("LightMode")).name;
                        }
                        catch (Exception exception) { item.passMetadataUnavailable = exception.Message; }
                    }
                    item.key = item.shaderPath + "|" + item.shaderEntityId + "|" + item.subshaderIndex + ":" + item.passIndex + "|" + string.Join(",", item.keywords);
                    item.firstObservedInThisDiagnostic = owner.FirstVariant(item.key);
                    item.receiverShader = record.before != null && record.before.receiverShaderPaths.Contains(item.shaderPath);
                    var states = new List<GraphicsStateCollection.GraphicsState>();
                    collection.GetGraphicsStatesForVariant(variant, states);
                    foreach (var state in states)
                    {
                        GraphicsTraceState stateRecord = ReadGraphicsTraceState(state);
                        using var sha = SHA256.Create();
                        stateRecord.stateHash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(JsonUtility.ToJson(stateRecord)))).Replace("-", "");
                        stateRecord.firstObservedInThisDiagnostic = owner.FirstState(item.key + "|" + stateRecord.stateHash);
                        item.states.Add(stateRecord);
                    }
                    record.variants.Add(item);
                }
            }
        }

        private static GraphicsTraceCpuState ReadGraphicsTraceCpuState(Camera camera, Renderer receiver)
        {
            var key = RadialBatchViewKey.FromCamera(camera);
            object[] culling = { key, 0, 0, 0 };
            bool hasCulling = (bool)InvokeBrgDiagnostic("TryGetCameraCullingDiagnosticsForView", culling);
            var shaders = new HashSet<string>();
            var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>("Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
            foreach (Material material in receiver.sharedMaterials)
            {
                if (material == null) continue;
                if (material.shader != null) shaders.Add(AssetDatabase.GetAssetPath(material.shader));
                if (manifest != null && manifest.TryResolve(material, out Material sidecar, out _) && sidecar != null && sidecar.shader != null)
                    shaders.Add(AssetDatabase.GetAssetPath(sidecar.shader));
            }
            return new GraphicsTraceCpuState
            {
                cameraEntityId = key.Value.ToString(), backendGeneration = RadialSceneBatchRendererService.BackendGeneration,
                hasCulling = hasCulling, cullingSequence = (int)culling[1], visible = (int)culling[2], commands = (int)culling[3],
                brgActive = RadialSceneBatchRendererService.IsActive, receiverSuppressed = receiver.forceRenderingOff,
                materialPath = AssetDatabase.GetAssetPath(receiver.sharedMaterial), receiverShaderPaths = shaders.OrderBy(path => path).ToArray(),
                packets = (string)ReadBrgDiagnostic("CameraPacketDiagnosticsForBackend"),
                drawCommands = (string)InvokeBrgDiagnostic("DrawCommandDiagnosticsForBackend", new object[] { key })
            };
        }

        private static GraphicsTraceState ReadGraphicsTraceState(GraphicsStateCollection.GraphicsState state)
        {
            RenderStateBlock render = state.renderState;
            BlendState blend = render.blendState;
            var result = new GraphicsTraceState
            {
                renderStateMask = render.mask.ToString(), depthWrite = render.depthState.writeEnabled,
                depthCompare = render.depthState.compareFunction.ToString(), sampleCount = state.sampleCount,
                depthAttachmentIndex = state.depthAttachmentIndex, subPassIndex = state.subPassIndex,
                topology = state.topology.ToString(), forceCullMode = state.forceCullMode.ToString(),
                rasterCullMode = render.rasterState.cullingMode.ToString(), depthClip = render.rasterState.depthClip,
                depthBias = state.depthBias, slopeDepthBias = state.slopeDepthBias,
                rasterOffsetUnits = render.rasterState.offsetUnits, rasterOffsetFactor = render.rasterState.offsetFactor,
                alphaToMask = blend.alphaToMask, separateMrtBlendStates = blend.separateMRTBlendStates,
                invertCulling = state.invertCulling, invertProjection = state.invertProjection,
                negativeScale = state.negativeScale, wireframe = state.wireframe,
                stencilEnabled = render.stencilState.enabled, stencilReference = render.stencilReference,
                stencilReadMask = render.stencilState.readMask, stencilWriteMask = render.stencilState.writeMask,
                stencilCompareFront = render.stencilState.compareFunctionFront.ToString(),
                stencilCompareBack = render.stencilState.compareFunctionBack.ToString()
            };
            foreach (var attribute in state.vertexAttributes ?? Array.Empty<VertexAttributeDescriptor>())
                result.vertexLayout.Add(new GraphicsTraceVertexAttribute
                {
                    attribute = attribute.attribute.ToString(), format = attribute.format.ToString(),
                    dimension = attribute.dimension, stream = attribute.stream
                });
            foreach (var attachment in state.attachments ?? Array.Empty<AttachmentDescriptor>())
                result.attachments.Add(new GraphicsTraceAttachment
                {
                    format = attachment.graphicsFormat.ToString(), loadAction = attachment.loadAction.ToString(),
                    storeAction = attachment.storeAction.ToString(), loadStoreTarget = attachment.loadStoreTarget.ToString(),
                    resolveTarget = attachment.resolveTarget.ToString(), clearColor = attachment.clearColor,
                    clearDepth = attachment.clearDepth, clearStencil = attachment.clearStencil
                });
            foreach (var subPass in state.subPasses ?? Array.Empty<SubPassDescriptor>())
                result.subPasses.Add(new GraphicsTraceSubPass
                {
                    flags = subPass.flags.ToString(),
                    inputs = Enumerable.Range(0, subPass.inputs.Length).Select(index => subPass.inputs[index]).ToArray(),
                    colorOutputs = Enumerable.Range(0, subPass.colorOutputs.Length).Select(index => subPass.colorOutputs[index]).ToArray()
                });
            foreach (var target in new[] { blend.blendState0, blend.blendState1, blend.blendState2, blend.blendState3,
                         blend.blendState4, blend.blendState5, blend.blendState6, blend.blendState7 })
                result.blendTargets.Add(new GraphicsTraceBlendTarget
                {
                    writeMask = target.writeMask.ToString(), sourceColor = target.sourceColorBlendMode.ToString(),
                    destinationColor = target.destinationColorBlendMode.ToString(), sourceAlpha = target.sourceAlphaBlendMode.ToString(),
                    destinationAlpha = target.destinationAlphaBlendMode.ToString(), colorOperation = target.colorBlendOperation.ToString(),
                    alphaOperation = target.alphaBlendOperation.ToString()
                });
            return result;
        }

        [Serializable]
        private sealed class GraphicsTraceCaseReport
        {
            public string status = "diagnostic-not-accepted";
            public string scope = "Original ForwardPlus/origin/BRG/Single SurfaceInputs, no warmup/compile/retry. Request trace is aggregate state, not draw order or proof of shader execution/PSO readiness. Empty trace is not missing-draw evidence.";
            public string testName, graphicsDevice, unityVersion, startedUtc, finishedUtc, originalFailure;
            public int sequence;
            public bool traceEnabled, originalTestPassed;
            public List<GraphicsTraceRequestRecord> requests = new();
            public List<string> observationErrors = new();
        }

        [Serializable]
        private sealed class GraphicsTraceRequestRecord
        {
            public string stem, captureDirectory, requestFile, traceStatus, unavailableReason, traceGraphicsDevice, tracePlatform;
            public double beginTime, endTime;
            public bool traceEnabled, beginSucceeded, ownedTraceWasActiveAtEnd, endAttempted, endSucceeded, completed, captureReturned;
            public bool hasRadialSnapshot, radialActive;
            public float octaveStep, log2ViewScale;
            public int variantCount, totalGraphicsStateCount;
            public GraphicsTraceCpuState before, after;
            public BrgImageSignal imageSignal;
            public List<GraphicsTraceVariant> variants = new();
            public List<string> errors = new();
        }

        [Serializable]
        private sealed class GraphicsTraceCpuState
        {
            public string cameraEntityId, materialPath, packets, drawCommands;
            public string[] receiverShaderPaths;
            public int backendGeneration, cullingSequence, visible, commands;
            public bool hasCulling, brgActive, receiverSuppressed;
        }

        [Serializable]
        private sealed class GraphicsTraceVariant
        {
            public string key, shader, shaderPath, shaderGuid, shaderEntityId, passName, lightMode, passMetadataUnavailable;
            public uint subshaderIndex, passIndex;
            public string[] keywords;
            public bool firstObservedInThisDiagnostic, receiverShader;
            public List<GraphicsTraceState> states = new();
        }

        [Serializable]
        private sealed class GraphicsTraceState
        {
            public string stateHash, renderStateMask, depthCompare, topology, forceCullMode, rasterCullMode, stencilCompareFront, stencilCompareBack;
            public bool firstObservedInThisDiagnostic, depthWrite, depthClip, alphaToMask, separateMrtBlendStates;
            public bool invertCulling, invertProjection, negativeScale, wireframe, stencilEnabled;
            public int sampleCount, depthAttachmentIndex, subPassIndex, rasterOffsetUnits, stencilReference, stencilReadMask, stencilWriteMask;
            public float depthBias, slopeDepthBias, rasterOffsetFactor;
            public List<GraphicsTraceVertexAttribute> vertexLayout = new();
            public List<GraphicsTraceAttachment> attachments = new();
            public List<GraphicsTraceSubPass> subPasses = new();
            public List<GraphicsTraceBlendTarget> blendTargets = new();
        }

        [Serializable] private sealed class GraphicsTraceVertexAttribute { public string attribute, format; public int dimension, stream; }
        [Serializable] private sealed class GraphicsTraceAttachment
        {
            public string format, loadAction, storeAction, loadStoreTarget, resolveTarget;
            public Color clearColor;
            public float clearDepth;
            public uint clearStencil;
        }
        [Serializable] private sealed class GraphicsTraceSubPass { public string flags; public int[] inputs, colorOutputs; }
        [Serializable] private sealed class GraphicsTraceBlendTarget
        {
            public string writeMask, sourceColor, destinationColor, sourceAlpha, destinationAlpha, colorOperation, alphaOperation;
        }
    }
}
