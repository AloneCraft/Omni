using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification.Tests
{
    /// <summary>Functions/Decalの元入力試験を、観測あり／なし／ありで一度ずつ実行します。</summary>
    public sealed class DecalBrgOpaqueColorDiagnosticTests
    {
        [Test, Order(0)] public void ObservedBefore_OriginalSurfaceInputs() => Run(0, true);
        [Test, Order(1)] public void Control_OriginalSurfaceInputs() => Run(1, false);
        [Test, Order(2)] public void ObservedAfter_OriginalSurfaceInputs() => Run(2, true);

        private static void Run(int sequence, bool observe)
        {
            var helper = new DecalVerificationSceneTests();
            helper.UseSynchronousShaderCompilationForMeasurements();
            try { helper.RunOpaqueColorDiagnostic(sequence, observe); }
            finally { helper.RestoreShaderCompilationState(); }
        }
    }

    public sealed partial class DecalVerificationSceneTests
    {
        private bool observeOpaqueColor;
        private Action<Camera, Renderer, string, string> opaqueColorRequestRecorded;
        private Action<Camera, Renderer, string, string> opaqueColorRequestCompleted;

        [Serializable]
        private sealed class NativeRegistrationFrame
        {
            public string scope = "CPU culling counters before/after; native BRG registration lookup only AFTER the original capture and opaque readback. No GPU GetData, draw, retry, registration or material mutation. Lookup success does not prove native draw/PSO execution.";
            public string cameraEntityId, error, drawCommands, packets, registrations;
            public int generationBefore, generationAfter, sequenceBefore, sequenceAfter, visible, commands;
            public bool hasCullingBefore, hasCullingAfter, active, receiverSuppressed;
            public List<NativeRegistrationItem> materials = new();
            public List<NativeRegistrationItem> meshes = new();
        }

        [Serializable]
        private sealed class NativeRegistrationItem
        {
            public uint registrationId;
            public string expectedEntityId, nativeEntityId, expectedName, nativeName, nativePath, shader;
            public bool expectedAvailable, nativeAvailable, sameNativeObject;
            public int renderQueue, vertexCount, subMeshCount;
            public Vector3 boundsCenter, boundsExtents;
            public string[] keywords, passNames;
            public bool[] passEnabled;
        }

        private static NativeRegistrationFrame BeginRegistrationObservation(Camera camera)
        {
            var frame = new NativeRegistrationFrame
            {
                cameraEntityId = EntityId.ToULong(camera.GetEntityId()).ToString(),
                generationBefore = RadialSceneBatchRendererService.BackendGeneration
            };
            object[] args = { RadialBatchViewKey.FromCamera(camera), 0, 0, 0 };
            frame.hasCullingBefore = (bool)InvokeBrgDiagnostic("TryGetCameraCullingDiagnosticsForView", args);
            frame.sequenceBefore = (int)args[1];
            return frame;
        }

        private static void CompleteRegistrationObservation(Camera camera, Renderer receiver,
            string directory, string stem, NativeRegistrationFrame frame)
        {
            try
            {
                frame.generationAfter = RadialSceneBatchRendererService.BackendGeneration;
                frame.active = RadialSceneBatchRendererService.IsActive;
                frame.receiverSuppressed = receiver.forceRenderingOff;
                var view = RadialBatchViewKey.FromCamera(camera);
                object[] args = { view, 0, 0, 0 };
                frame.hasCullingAfter = (bool)InvokeBrgDiagnostic("TryGetCameraCullingDiagnosticsForView", args);
                frame.sequenceAfter = (int)args[1];
                frame.visible = (int)args[2];
                frame.commands = (int)args[3];
                frame.drawCommands = (string)InvokeBrgDiagnostic("DrawCommandDiagnosticsForBackend", new object[] { view });
                frame.packets = (string)ReadBrgDiagnostic("CameraPacketDiagnosticsForBackend");
                frame.registrations = (string)ReadBrgDiagnostic("BatchRegistrationDiagnosticsForBackend");
                const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
                FieldInfo backendField = typeof(RadialSceneBatchRendererService).GetField("s_Backend", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(backendField, Is.Not.Null);
                object backend = backendField.GetValue(null);
                Assert.That(backend, Is.Not.Null);
                object ReadField(string name)
                {
                    FieldInfo field = backend.GetType().GetField(name, fields);
                    Assert.That(field, Is.Not.Null, name);
                    return field.GetValue(backend);
                }
                var group = (BatchRendererGroup)ReadField("m_Group");
                Assert.That(group, Is.Not.Null);
                foreach (var pair in (Dictionary<Material, BatchMaterialID>)ReadField("m_MaterialIds"))
                {
                    Material native = group.GetRegisteredMaterial(pair.Value);
                    var item = ReadRegistration(pair.Value.value, pair.Key, native);
                    if (native != null)
                    {
                        item.shader = native.shader != null ? native.shader.name : "<null>";
                        item.renderQueue = native.renderQueue;
                        item.keywords = native.enabledKeywords.Select(keyword => keyword.name).OrderBy(name => name).ToArray();
                        item.passNames = Enumerable.Range(0, native.passCount).Select(native.GetPassName).ToArray();
                        item.passEnabled = item.passNames.Select(native.GetShaderPassEnabled).ToArray();
                    }
                    frame.materials.Add(item);
                }
                foreach (var pair in (Dictionary<Mesh, BatchMeshID>)ReadField("m_MeshIds"))
                {
                    Mesh native = group.GetRegisteredMesh(pair.Value);
                    var item = ReadRegistration(pair.Value.value, pair.Key, native);
                    if (native != null)
                    {
                        item.vertexCount = native.vertexCount;
                        item.subMeshCount = native.subMeshCount;
                        item.boundsCenter = native.bounds.center;
                        item.boundsExtents = native.bounds.extents;
                    }
                    frame.meshes.Add(item);
                }
            }
            catch (Exception exception)
            {
                frame.error = exception.ToString();
                throw;
            }
            finally
            {
                File.WriteAllText(Path.Combine(directory, stem + "-native-registration.json"), JsonUtility.ToJson(frame, true));
            }
        }

        private static NativeRegistrationItem ReadRegistration(uint id, UnityEngine.Object expected, UnityEngine.Object native) => new()
        {
            registrationId = id,
            expectedAvailable = expected != null,
            nativeAvailable = native != null,
            sameNativeObject = expected != null && native != null && expected == native,
            expectedEntityId = expected != null ? EntityId.ToULong(expected.GetEntityId()).ToString() : "<null>",
            nativeEntityId = native != null ? EntityId.ToULong(native.GetEntityId()).ToString() : "<null>",
            expectedName = expected != null ? expected.name : "<null>",
            nativeName = native != null ? native.name : "<null>",
            nativePath = native != null ? AssetDatabase.GetAssetPath(native) : ""
        };

        [Serializable]
        private sealed class OpaqueColorCaseReport
        {
            public string scope = "Original synchronous SurfaceInputs/ForwardPlus/origin/BRG, observed/control/observed once each. First-failure assertions unchanged; no warmup, retry or independent ID draw. Copy changes RenderGraph dependencies; success alone does not establish a causal fix.";
            public int sequence;
            public bool observed, originalTestPassed;
            public string failure;
            public List<string> captures = new();
        }

        /// <summary>既存SurfaceInputsの準備・材質変更・閾値を維持し、観測だけを所有します。</summary>
        internal void RunOpaqueColorDiagnostic(int sequence, bool observe)
        {
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgOpaqueColor",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + sequence + (observe ? "-observed" : "-control")));
            Directory.CreateDirectory(directory);
            var report = new OpaqueColorCaseReport { sequence = sequence, observed = observe };
            bool previousObserve = observeOpaqueColor;
            var previousRecorded = opaqueColorRequestRecorded;
            var previousCompleted = opaqueColorRequestCompleted;
            bool previousRequest = useStandardCameraRenderRequest;
            bool previousResident = readResidentBeforeCapture;
            bool previousMask = drawIndependentFootprintMask;
            observeOpaqueColor = observe;
            NativeRegistrationFrame registration = null;
            opaqueColorRequestRecorded = (camera, receiver, path, stem) =>
            {
                report.captures.Add(Path.Combine(path, stem));
                if (observe) registration = BeginRegistrationObservation(camera);
            };
            opaqueColorRequestCompleted = observe
                ? (camera, receiver, path, stem) => CompleteRegistrationObservation(camera, receiver, path, stem, registration)
                : null;
            useStandardCameraRenderRequest = false;
            readResidentBeforeCapture = false;
            drawIndependentFootprintMask = false;
            try
            {
                SurfaceInputs_RemainFixedAcrossOctaveSteps(RenderingRegressionRenderingMode.ForwardPlus, false, true);
                report.originalTestPassed = true;
            }
            catch (Exception exception)
            {
                report.failure = exception.ToString();
                throw;
            }
            finally
            {
                observeOpaqueColor = previousObserve;
                opaqueColorRequestRecorded = previousRecorded;
                opaqueColorRequestCompleted = previousCompleted;
                useStandardCameraRenderRequest = previousRequest;
                readResidentBeforeCapture = previousResident;
                drawIndependentFootprintMask = previousMask;
                File.WriteAllText(Path.Combine(directory, "opaque-color-case.json"), JsonUtility.ToJson(report, true));
            }
        }
    }
}
