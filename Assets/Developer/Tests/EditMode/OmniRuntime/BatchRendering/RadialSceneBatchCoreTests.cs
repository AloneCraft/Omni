using NUnit.Framework;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering.Tests
{
    /// <summary>
    /// GardenSceneのMeshRendererをBRGへ平坦化するときの、識別子・Batch分割・GPU配置契約を検証します。
    /// </summary>
    public sealed class RadialSceneBatchCoreTests
    {
        /// <summary>
        /// URPが既に使用するBuiltin／Material blockと衝突させず、Scene Mesh BRGの
        /// Radial値をUnity公式のUser metadata blockとして公開する契約を固定します。
        /// 独自block名はShader importに成功してもBRGがmetadataを反映しないため禁止します。
        /// </summary>
        [Test, Category("Unit")]
        public void RadialInject_UsesSupportedUserPropertyMetadataBlock()
        {
            const string path =
                "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl";
            string source = File.ReadAllText(path);

            StringAssert.Contains(
                "UNITY_DOTS_INSTANCING_START(UserPropertyMetadata)",
                source);
            StringAssert.Contains(
                "UNITY_DOTS_INSTANCING_END(UserPropertyMetadata)",
                source);
            StringAssert.DoesNotContain(
                "OmniRadialScenePropertyMetadata",
                source);
            StringAssert.Contains(
                "OmniRadialCameraStateValue().w > 0.5f",
                source,
                "BRGのcamera相対位置は、camera packetが明示した場合だけ直接使う必要があります。");
            const string cullingPath =
                "Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs";
            string cullingSource = File.ReadAllText(cullingPath);
            StringAssert.Contains("activeMeshLod = 0", cullingSource);
            StringAssert.DoesNotContain(
                "activeMeshLod = byte.MaxValue",
                cullingSource);
        }

        /// <summary>
        /// DOTSのLogical transformは、sidecarの有無に関係なくCamera packetが有効な描画だけで使います。
        /// Standard Cameraでpacketが無効な場合は、DOTS LocalToWorldとUnityのView平行移動へ戻します。
        /// </summary>
        [Test, Category("Unit")]
        public void RadialInject_DotsPreciseLogicalTransformRequiresEnabledCameraPacket()
        {
            const string path =
                "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl";
            string source = File.ReadAllText(path);
            Match function = Regex.Match(
                source,
                @"bool\s+OmniRadialUsesPreciseLogicalTransform\s*\(\s*\)\s*\{(?<body>.*?)\n\}",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
            Assert.That(function.Success, Is.True,
                "OmniRadialUsesPreciseLogicalTransformが見つかりません。");
            string body = function.Groups["body"].Value.Replace("\r\n", "\n");

            StringAssert.Contains("#if defined(UNITY_DOTS_INSTANCING_ENABLED)", body);
            StringAssert.Contains(
                "return OmniRadialUseTransformValue() > 0.5f &&\n" +
                "        OmniRadialCameraStateValue().x > 0.5f;",
                body,
                "DOTS precise transformをinstance flagだけで有効にすると、Standard Scene ViewでCamera平行移動が抜けます。");
            StringAssert.Contains(
                "#else\n    return OmniRadialUseTransformValue() > 0.5f;",
                body,
                "非DOTSのprecise Logical transform契約までCamera packetへ依存させてはいけません。");
            StringAssert.DoesNotContain("OMNI_BRG_SIDECAR", body,
                "Camera packet gateをBRG sidecarだけへ限定してはいけません。");
        }

        /// <summary>既定値は無効で、indexとgenerationを持つ値だけが登録済みHandleになります。</summary>
        [Test, Category("Unit")]
        public void InstanceHandle_Generation付きの値だけが有効になる()
        {
            Assert.That(default(RadialBatchInstanceHandle).IsValid, Is.False);

            var handle = new RadialBatchInstanceHandle(17, 3U);

            Assert.That(handle.IsValid, Is.True);
            Assert.That(handle.Index, Is.EqualTo(17));
            Assert.That(handle.Generation, Is.EqualTo(3U));
            Assert.That(handle, Is.Not.EqualTo(new RadialBatchInstanceHandle(17, 4U)));
        }

        /// <summary>同じ描画状態だけが同一Batchへ入り、SubMeshやFilter差分では必ず分離します。</summary>
        [Test, Category("Unit")]
        public void BatchKey_描画状態の差分で分割される()
        {
            var first = new RadialSceneBatchKey(
                meshInstanceId: 10,
                materialInstanceId: 20,
                submeshIndex: 0,
                renderQueue: 2000,
                layer: 8,
                renderingLayerMask: 5U,
                lightmapIndex: 2,
                shadowCastingMode: ShadowCastingMode.On,
                receiveShadows: true,
                staticShadowCaster: false,
                motionMode: MotionVectorGenerationMode.Object,
                rendererPriority: 0,
                transparent: false);
            var same = first;
            var otherSubmesh = first.WithSubmeshIndex(1);
            var transparent = first.WithTransparency(true, 3000);
            var otherSceneMask = new RadialSceneBatchKey(
                meshInstanceId: 10,
                materialInstanceId: 20,
                submeshIndex: 0,
                renderQueue: 2000,
                layer: 8,
                renderingLayerMask: 5U,
                lightmapIndex: 2,
                shadowCastingMode: ShadowCastingMode.On,
                receiveShadows: true,
                staticShadowCaster: false,
                motionMode: MotionVectorGenerationMode.Object,
                rendererPriority: 0,
                transparent: false,
                sceneCullingMask: 2UL);

            Assert.That(first, Is.EqualTo(same));
            Assert.That(first.GetHashCode(), Is.EqualTo(same.GetHashCode()));
            Assert.That(first, Is.Not.EqualTo(otherSubmesh));
            Assert.That(first, Is.Not.EqualTo(transparent));
            Assert.That(first, Is.Not.EqualTo(otherSceneMask));
            Assert.That(first.CompareTo(otherSubmesh), Is.LessThan(0));
        }

        /// <summary>
        /// BatchKeyのMesh/Materialは、EntityIdを32bitへ畳んだ値です。別のMeshが同じキーになっても、
        /// 描画束(SceneBatchData)は実際のMesh/Materialごとに分かれ、各residentを自分のMeshで描きます。
        /// 観測: EarthToMoonの地球LODで684個のMeshがキーを共有し、351 residentが別パッチのMesh
        /// (最大2000km級)で描かれて、画面を覆う巨大な面になりました。
        /// </summary>
        [Test, Category("Unit")]
        public void BatchArrays_同じキーでも別Meshは別の描画束になる()
        {
            const System.Reflection.BindingFlags any =
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public;
            var key = new RadialSceneBatchKey(
                meshInstanceId: 10,
                materialInstanceId: 20,
                submeshIndex: 0,
                renderQueue: 2000,
                layer: 0,
                renderingLayerMask: 1U,
                lightmapIndex: -1,
                shadowCastingMode: ShadowCastingMode.On,
                receiveShadows: true,
                staticShadowCaster: false,
                motionMode: MotionVectorGenerationMode.Object,
                rendererPriority: 0,
                transparent: false);
            var meshA = new Mesh { name = "A" };
            var meshB = new Mesh { name = "B" };
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            try
            {
                using var backend = new RadialSceneBatchBackend();
                System.Type backendType = typeof(RadialSceneBatchBackend);
                var meshIds = (Dictionary<Mesh, BatchMeshID>)backendType
                    .GetField("m_MeshIds", any).GetValue(backend);
                var materialIds = (Dictionary<Material, BatchMaterialID>)backendType
                    .GetField("m_MaterialIds", any).GetValue(backend);
                meshIds.Add(meshA, new BatchMeshID { value = 1U });
                meshIds.Add(meshB, new BatchMeshID { value = 2U });
                materialIds.Add(material, new BatchMaterialID { value = 3U });
                System.Type recordType = backendType.GetNestedType(
                    "DrawReferenceBuildRecord", any);
                System.Reflection.MethodInfo create = backendType.GetMethod(
                    "CreateBatchArrays", any);

                // residentごとのMeshと、作られた描画束のMesh(BatchMeshID)を突き合わせます。
                List<(uint Mesh, int[] Residents)> Build(params (Mesh Mesh, int Resident)[] sources)
                {
                    var references = (System.Collections.IList)System.Activator.CreateInstance(
                        typeof(List<>).MakeGenericType(recordType));
                    foreach ((Mesh mesh, int resident) in sources)
                    {
                        references.Add(System.Activator.CreateInstance(
                            recordType, any, null,
                            new object[] { key, resident, mesh, material }, null));
                    }

                    object[] arguments = { references, null, null };
                    create.Invoke(backend, arguments);
                    object batches = arguments[1];
                    var instanceIds = (NativeArray<int>)arguments[2];
                    var result = new List<(uint, int[])>();
                    try
                    {
                        int length = (int)batches.GetType().GetProperty("Length").GetValue(batches);
                        System.Reflection.MethodInfo item = batches.GetType().GetMethod(
                            "get_Item", new[] { typeof(int) });
                        for (int index = 0; index < length; index++)
                        {
                            object batch = item.Invoke(batches, new object[] { index });
                            System.Type batchType = batch.GetType();
                            var meshId = (BatchMeshID)batchType.GetField("MeshId").GetValue(batch);
                            int start = (int)batchType.GetField("InstanceStart").GetValue(batch);
                            int count = (int)batchType.GetField("InstanceCount").GetValue(batch);
                            var residents = new int[count];
                            for (int offset = 0; offset < count; offset++)
                            {
                                residents[offset] = instanceIds[start + offset];
                            }

                            result.Add((meshId.value, residents));
                        }
                    }
                    finally
                    {
                        batches.GetType().GetMethod("Dispose", System.Type.EmptyTypes).Invoke(batches, null);
                        instanceIds.Dispose();
                    }

                    return result;
                }

                {
                    // 同じキーでMeshがA,B,Aと並ぶと、Aの束(1,3)とBの束(2)に分かれる
                    List<(uint Mesh, int[] Residents)> batches =
                        Build((meshA, 1), (meshB, 2), (meshA, 3));
                    Assert.That(batches.Count, Is.EqualTo(2));
                    Assert.That(batches[0].Mesh, Is.EqualTo(1U));
                    Assert.That(batches[0].Residents, Is.EqualTo(new[] { 1, 3 }));
                    Assert.That(batches[1].Mesh, Is.EqualTo(2U));
                    Assert.That(batches[1].Residents, Is.EqualTo(new[] { 2 }));
                }
                {
                    // 同じMeshだけのキーは、従来どおり1つの描画束のまま
                    List<(uint Mesh, int[] Residents)> batches =
                        Build((meshA, 4), (meshA, 5), (meshA, 6));
                    Assert.That(batches.Count, Is.EqualTo(1));
                    Assert.That(batches[0].Residents, Is.EqualTo(new[] { 4, 5, 6 }));
                }
            }
            finally
            {
                Object.DestroyImmediate(meshA);
                Object.DestroyImmediate(meshB);
                Object.DestroyImmediate(material);
            }
        }

        /// <summary>同じMesh/Materialの多数のinstanceをソートしてもenumを毎回boxingしません。</summary>
        [Test, Category("Unit")]
        public void BatchKey_CompareEqualKeys_DoesNotAllocate()
        {
            var first = new RadialSceneBatchKey(10, 20, 0, 2000, 8, 5U, 2,
                ShadowCastingMode.On, true, false, MotionVectorGenerationMode.Object, 0, false);
            var second = first;
            int result = 0;
            for (int index = 0; index < 16; index++) result += first.CompareTo(second);
            using var recorder = StartCalibratedAllocationRecorder();
            for (int index = 0; index < 256; index++) result += first.CompareTo(second);
            recorder.Stop();
            Assert.That(result, Is.Zero);
            Assert.That(GetAllocationCount(recorder), Is.Zero, "同一キーの比較は全フィールドを通るため、enum比較にも割り当てを許さない");
        }

        /// <summary>無効な計測器の0を合格とせず、Unity自身のGC.Allocが実際の確保を検出してから計測します。</summary>
        internal static Unity.Profiling.ProfilerRecorder StartCalibratedAllocationRecorder()
        {
            var recorder = new Unity.Profiling.ProfilerRecorder(Unity.Profiling.ProfilerCategory.Memory,
                "GC.Alloc", 1, Unity.Profiling.ProfilerRecorderOptions.WrapAroundWhenCapacityReached |
                Unity.Profiling.ProfilerRecorderOptions.SumAllSamplesInFrame |
                Unity.Profiling.ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            if (!recorder.Valid)
            {
                recorder.Dispose();
                throw new System.InvalidOperationException("GC.Alloc recorder is unavailable.");
            }
            recorder.Start();
            System.GC.KeepAlive(new byte[1024]);
            recorder.Stop();
            if (GetAllocationCount(recorder) <= 0)
            {
                recorder.Dispose();
                throw new System.InvalidOperationException("GC.Alloc recorder did not detect the positive-control allocation.");
            }
            recorder.Reset();
            recorder.Start();
            return recorder;
        }

        /// <summary>GC.AllocのValueはバイト数と仮定せず、サンプルCountを確保イベント数として扱います。</summary>
        internal static long GetAllocationCount(Unity.Profiling.ProfilerRecorder recorder)
        {
            if (recorder.Count == 0) return 0;
            return recorder.GetSample(0).Count;
        }

        /// <summary>boxingを除いてもShadow/Motionの従来の昇順と比較の対称性を維持します。</summary>
        [Test, Category("Unit")]
        public void BatchKey_EnumOrdering_PreservesNumericOrder()
        {
            for (int shadow = 0; shadow <= 3; shadow++)
            {
                for (int motion = 0; motion <= 2; motion++)
                {
                    var key = new RadialSceneBatchKey(10, 20, 0, 2000, 8, 5U, 2,
                        (ShadowCastingMode)shadow, true, false, (MotionVectorGenerationMode)motion, 0, false);
                    for (int otherShadow = 0; otherShadow <= 3; otherShadow++)
                    {
                        for (int otherMotion = 0; otherMotion <= 2; otherMotion++)
                        {
                            var other = new RadialSceneBatchKey(10, 20, 0, 2000, 8, 5U, 2,
                                (ShadowCastingMode)otherShadow, true, false, (MotionVectorGenerationMode)otherMotion, 0, false);
                            int expected = (shadow * 3 + motion).CompareTo(otherShadow * 3 + otherMotion);
                            Assert.That(System.Math.Sign(key.CompareTo(other)), Is.EqualTo(System.Math.Sign(expected)));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Editor view maskは維持し、Playerの0 maskは全Scene許可へ正規化します。
        /// </summary>
        [Test, Category("Unit")]
        public void DrawRangeSceneMask_PlayerZeroは全Scene許可になる()
        {
            const ulong editorViewMask = 0x1234UL;

            Assert.That(
                RadialSceneBatchBackend.ResolveDrawRangeSceneCullingMask(editorViewMask),
                Is.EqualTo(editorViewMask));
            Assert.That(
                RadialSceneBatchBackend.ResolveDrawRangeSceneCullingMask(0UL),
                Is.EqualTo(ulong.MaxValue));
        }

        /// <summary>
        /// 焼成用Reflection CameraはReflection Probe StaticのRendererだけを写すUnityの契約を、
        /// Camera位置のProbeの種類から判定します。RealtimeやDynamic Objectsを含むProbe、
        /// 一致するProbeが無いCaptureはstatic限定にしません。
        /// </summary>
        [Test, Category("Unit")]
        public void ReflectionCapture_焼成型Probeの位置だけをstatic限定にする()
        {
            var owners = new List<GameObject>();
            ReflectionProbe CreateProbe(Vector3 position, ReflectionProbeMode mode, bool dynamicObjects)
            {
                var owner = new GameObject("ReflectionCaptureProbe") { hideFlags = HideFlags.HideAndDontSave };
                owners.Add(owner);
                owner.transform.position = position;
                var probe = owner.AddComponent<ReflectionProbe>();
                probe.mode = mode;
                probe.renderDynamicObjects = dynamicObjects;
                return probe;
            }
            try
            {
                var capture = new Vector3(74f, 366.6707f, -2425.367f);
                ReflectionProbe baked = CreateProbe(capture, ReflectionProbeMode.Baked, false);
                ReflectionProbe realtime = CreateProbe(capture, ReflectionProbeMode.Realtime, false);
                ReflectionProbe customStatic = CreateProbe(capture, ReflectionProbeMode.Custom, false);
                ReflectionProbe customDynamic = CreateProbe(capture, ReflectionProbeMode.Custom, true);
                ReflectionProbe elsewhere = CreateProbe(capture + Vector3.right, ReflectionProbeMode.Baked, false);

                Assert.That(RadialSceneBatchBackend.IsStaticOnlyReflectionCapture(
                    capture, new[] { baked, elsewhere }), Is.True);
                Assert.That(RadialSceneBatchBackend.IsStaticOnlyReflectionCapture(
                    capture, new[] { customStatic }), Is.True);
                Assert.That(RadialSceneBatchBackend.IsStaticOnlyReflectionCapture(
                    capture, new[] { realtime }), Is.False);
                Assert.That(RadialSceneBatchBackend.IsStaticOnlyReflectionCapture(
                    capture, new[] { customDynamic }), Is.False);
                Assert.That(RadialSceneBatchBackend.IsStaticOnlyReflectionCapture(
                    capture, new[] { baked, realtime }), Is.False);
                Assert.That(RadialSceneBatchBackend.IsStaticOnlyReflectionCapture(
                    capture, new[] { elsewhere }), Is.False);
            }
            finally
            {
                foreach (GameObject owner in owners)
                {
                    Object.DestroyImmediate(owner);
                }
            }
        }

        /// <summary>
        /// Player登録値の0をCamera maskとANDして描画を全除外しないことを固定します。
        /// Editor登録値は従来どおりCamera maskとの共通bitだけをDrawRangeへ渡します。
        /// </summary>
        [Test, Category("Unit")]
        public void BatchSceneMask_PlayerZeroはCameraMaskへ追従する()
        {
            const ulong cameraMask = 0x8000000000000000UL;

            Assert.That(
                RadialSceneBatchBackend.ResolveBatchSceneCullingMask(0UL, cameraMask),
                Is.EqualTo(cameraMask));
            Assert.That(
                RadialSceneBatchBackend.ResolveBatchSceneCullingMask(0x06UL, 0x03UL),
                Is.EqualTo(0x02UL));
            Assert.That(
                RadialSceneBatchBackend.ResolveBatchSceneCullingMask(0UL, 0UL),
                Is.EqualTo(ulong.MaxValue));
        }

        /// <summary>
        /// Skybox等でBRG callbackがCamera Snapshot公開より先に走っても、物理Frustumで
        /// 論理遠距離instanceを消さず、安全側で全Residentを出す契約を固定します。
        /// </summary>
        [Test, Category("Unit")]
        public void CameraCulling_CurrentSnapshot欠落時はFailOpenする()
        {
            Assert.That(
                RadialSceneBatchBackend.ShouldFailOpenCameraCulling(
                    hasCurrentSnapshot: false,
                    isRadialActive: false,
                    isSnapshotFailOpen: false),
                Is.True);
            Assert.That(
                RadialSceneBatchBackend.ShouldFailOpenCameraCulling(
                    hasCurrentSnapshot: true,
                    isRadialActive: false,
                    isSnapshotFailOpen: false),
                Is.False);
            Assert.That(
                RadialSceneBatchBackend.ShouldFailOpenCameraCulling(
                    hasCurrentSnapshot: true,
                    isRadialActive: true,
                    isSnapshotFailOpen: false),
                Is.True);
        }

        [Test, Category("Unit")]
        public void CullingBounds_NonFiniteValuesAreRejected()
        {
            Assert.That(RadialSceneBatchBackend.IsFiniteBoundsForTests(
                new Vector3(float.NaN, 0f, 0f), Vector3.one), Is.False);
            Assert.That(RadialSceneBatchBackend.IsFiniteBoundsForTests(
                Vector3.zero, new Vector3(float.PositiveInfinity, 1f, 1f)), Is.False);
            Assert.That(RadialSceneBatchBackend.IsFiniteBoundsForTests(
                Vector3.zero, new Vector3(-1f, 1f, 1f)), Is.False);
            Assert.That(RadialSceneBatchBackend.IsFiniteBoundsForTests(
                Vector3.zero, Vector3.one), Is.True);
        }

        [Test, Category("Unit")]
        public void SortingPosition_UsesVisibleInstanceIndex()
        {
            // 並べ替え位置は表示インスタンスごとのfloat3です。commandの値は最初の表示インスタンスの
            // floatオフセットなので、表示インスタンス2番から始まるcommandは6を指します。
            Assert.That(
                RadialSceneBatchBackend.ResolveSortingPositionOffset(0),
                Is.Zero);
            Assert.That(
                RadialSceneBatchBackend.ResolveSortingPositionOffset(2),
                Is.EqualTo(6));
        }

        [Test, Category("Unit")]
        public void CameraDiagnostics_RetainsLatestPacketPerView()
        {
            using var backend = new RadialSceneBatchBackend();
            var sceneView = new RadialBatchViewKey(0xA11CEUL);
            var gameView = new RadialBatchViewKey(0xB22CEUL);

            int firstSceneSequence = backend.RecordCameraCullingDiagnostics(
                sceneView, visibleCount: 24, commandCount: 8);
            backend.RecordCameraCullingDiagnostics(
                gameView, visibleCount: 12, commandCount: 4);

            Assert.That(
                backend.TryGetCameraCullingDiagnostics(
                    sceneView,
                    out int retainedSequence,
                    out int retainedVisible,
                    out int retainedCommands),
                Is.True);
            Assert.That(retainedSequence, Is.EqualTo(firstSceneSequence));
            Assert.That(retainedVisible, Is.EqualTo(24));
            Assert.That(retainedCommands, Is.EqualTo(8));

            int latestSceneSequence = backend.RecordCameraCullingDiagnostics(
                sceneView, visibleCount: 29, commandCount: 11);
            Assert.That(
                backend.TryGetCameraCullingDiagnostics(
                    sceneView,
                    out retainedSequence,
                    out retainedVisible,
                    out retainedCommands),
                Is.True);
            Assert.That(retainedSequence, Is.EqualTo(latestSceneSequence));
            Assert.That(retainedVisible, Is.EqualTo(29));
            Assert.That(retainedCommands, Is.EqualTo(11));
            Assert.That(backend.TryGetCameraCullingBatchIdForDiagnostics(
                sceneView, out uint retainedBatchId), Is.True);
            Assert.That(retainedBatchId, Is.Zero);
        }

        /// <summary>
        /// Unity 6のDirect commandはvisibleCountが2以上必要なため、単独instanceと
        /// opaque batchの単独residentへzero sentinelを追加するslotを確保します。
        /// </summary>
        [TestCase(0, false, 0)]
        [TestCase(1, false, 2)]
        [TestCase(2, false, 2)]
        [TestCase(3, false, 3)]
        [TestCase(1, true, 2)]
        [TestCase(3, true, 6)]
        public void RequiredVisibleSlotCount_Unity6DirectCommand用sentinelを予約する(
            int actual,
            bool perInstance,
            int expected)
        {
            Assert.That(
                RadialSceneBatchBackend.RequiredVisibleSlotCount(actual, perInstance),
                Is.EqualTo(expected));
        }

        /// <summary>
        /// BRGではUnityがdraw commandをlayerで選別しないため、CameraのCulling Maskに無いlayerの描画束を
        /// culling側で除外します（Camera Stackingで別Camera用のlayerが全Cameraに描かれた不具合の回帰）。
        /// </summary>
        [TestCase(0, 0xFFFFFFFFu, false)]
        [TestCase(4, 0x25u, true)]
        [TestCase(0, 0x25u, false)]
        [TestCase(5, 0x25u, false)]
        [TestCase(31, 0x80000000u, false)]
        [TestCase(31, 0x7FFFFFFFu, true)]
        [TestCase(-1, 0u, false)]
        [TestCase(32, 0u, false)]
        public void IsLayerExcluded_CameraのCullingMaskに無いlayerを除外する(
            int layer,
            uint cullingLayerMask,
            bool expected)
        {
            Assert.That(
                RadialSceneBatchBackend.IsLayerExcluded(layer, cullingLayerMask),
                Is.EqualTo(expected));
        }

        /// <summary>
        /// URPのDirectional shadowはCamera描画中にLight viewとしてBRGへ来ます。
        /// Light自身のview IDにはcamera-relative packetがないため、描画中Cameraのslotを使います。
        /// </summary>
        [TestCase(BatchCullingViewType.Camera, 2, 5, 8, 2)]
        [TestCase(BatchCullingViewType.Picking, 3, 5, 8, 3)]
        [TestCase(BatchCullingViewType.Light, 2, 5, 8, 5)]
        [TestCase(BatchCullingViewType.Light, 2, 0, 8, 0)]
        [TestCase(BatchCullingViewType.Light, 2, 8, 8, 0)]
        public void ResolveCullingCameraPacketSlot_Lightは描画中Cameraを使う(
            BatchCullingViewType viewType,
            int directViewSlot,
            int renderingCameraSlot,
            int capacity,
            int expected)
        {
            Assert.That(
                RadialSceneBatchBackend.ResolveCullingCameraPacketSlot(
                    viewType, directViewSlot, renderingCameraSlot, capacity),
                Is.EqualTo(expected));
        }

        [TestCase(BatchCullingViewType.Camera, false)]
        [TestCase(BatchCullingViewType.Light, true)]
        [TestCase(BatchCullingViewType.Picking, true)]
        [TestCase(BatchCullingViewType.SelectionOutline, true)]
        public void CullingView_LightはRadial変形をせず候補をFailOpenする(
            BatchCullingViewType viewType,
            bool expectedFailOpen)
        {
            Assert.That(
                RadialSceneBatchBackend.ShouldFailOpenCullingView(viewType),
                Is.EqualTo(expectedFailOpen));
        }

        /// <summary>計測用の上書きは既定値で通常規則を一切変えず、上書き時だけ指定どおりに働きます。</summary>
        [TestCase(BatchCullingViewType.Camera)]
        [TestCase(BatchCullingViewType.Light)]
        [TestCase(BatchCullingViewType.Picking)]
        [TestCase(BatchCullingViewType.SelectionOutline)]
        public void CullingDiagnosticMode_Defaultは通常規則を保つ(BatchCullingViewType viewType)
        {
            foreach (bool failOpen in new[] { false, true })
            {
                Assert.That(
                    RadialSceneBatchBackend.ApplyCullingDiagnosticMode(
                        RadialSceneCullingDiagnosticMode.Default, viewType, failOpen),
                    Is.EqualTo(failOpen));
                Assert.That(
                    RadialSceneBatchBackend.ApplyCullingDiagnosticMode(
                        RadialSceneCullingDiagnosticMode.ForceFailOpen, viewType, failOpen),
                    Is.True);
                Assert.That(
                    RadialSceneBatchBackend.ApplyCullingDiagnosticMode(
                        RadialSceneCullingDiagnosticMode.ForcePlaneCulling, viewType, failOpen),
                    Is.EqualTo(viewType == BatchCullingViewType.Camera ? false : failOpen));
            }
        }

        [Test]
        public void GlobalCullingProxyBoundsはCamera近傍の有限範囲を使う()
        {
            Bounds bounds = RadialSceneBatchBackend.ResolveGlobalCullingProxyBounds(
                new Vector3(12.0f, -3.0f, 8.0f),
                0.3f);

            Assert.That(bounds.center, Is.EqualTo(new Vector3(12.0f, -3.0f, 8.0f)));
            Assert.That(bounds.extents, Is.EqualTo(Vector3.one));
        }

        [Test]
        public void GlobalCullingProxyBoundsは非有限Camera位置を有限値へ倒す()
        {
            Bounds bounds = RadialSceneBatchBackend.ResolveGlobalCullingProxyBounds(
                new Vector3(float.PositiveInfinity, 0.0f, 0.0f),
                float.NaN);

            Assert.That(bounds.center, Is.EqualTo(Vector3.zero));
            Assert.That(bounds.extents, Is.EqualTo(Vector3.one));
        }

        /// <summary>各DOTS property配列が16 byte境界で重ならず、reserved slotを含む容量を確保します。</summary>
        [Test, Category("Unit")]
        public void GpuLayout_Soa領域を整列して重複なく配置する()
        {
            const int instanceCapacity = 4097;
            RadialSceneBatchGpuLayout layout = RadialSceneBatchGpuLayout.Create(instanceCapacity);

            Assert.That(layout.InstanceCapacity, Is.EqualTo(instanceCapacity));
            Assert.That(layout.ObjectToWorldOffset, Is.EqualTo(64));
            Assert.That(layout.WorldToObjectOffset, Is.GreaterThan(layout.ObjectToWorldOffset));
            Assert.That(layout.PreviousObjectToWorldOffset, Is.GreaterThan(layout.WorldToObjectOffset));
            Assert.That(layout.LightmapScaleOffsetOffset, Is.GreaterThan(layout.PreviousWorldToObjectOffset));
            Assert.That(layout.RadialUseTransformOffset, Is.GreaterThan(layout.SphericalHarmonicsOffset));
            Assert.That(
                layout.CameraRelativeTransformRelativeOffset,
                Is.GreaterThan(layout.RadialLabelVisibleOffset));
            Assert.That(
                layout.CameraRelativeTransformExponentsOffset,
                Is.GreaterThan(layout.CameraRelativeTransformRelativeOffset));
            Assert.That(layout.TotalByteCount % 16, Is.Zero);

            foreach (int offset in layout.PropertyOffsets)
            {
                Assert.That(offset % 16, Is.Zero, $"DOTS property offset must be 16-byte aligned: {offset}");
            }

            Assert.That(layout.Validate(out string reason), Is.True, reason);
        }

        /// <summary>
        /// cameraごとのBatchIDは同じshader property名を使いながら、それぞれ固有の
        /// relative position領域を読む必要があります。ここが共有のままだとGame、Scene、
        /// Previewのいずれかが他のcameraの位置を上書きします。
        /// </summary>
        [Test, Category("Unit")]
        public void GpuLayout_CameraSlotごとに相対位置Metadataを分離する()
        {
            RadialSceneBatchGpuLayout layout = RadialSceneBatchGpuLayout.Create(32);
            var first = new NativeArray<MetadataValue>(
                RadialSceneBatchGpuLayout.MetadataCount,
                Allocator.Temp);
            var second = new NativeArray<MetadataValue>(
                RadialSceneBatchGpuLayout.MetadataCount,
                Allocator.Temp);
            try
            {
                layout.WriteMetadata(first, cameraPacketSlot: 1);
                layout.WriteMetadata(second, cameraPacketSlot: 2);

                const int lightmapIndexMetadataIndex = 5;
                const int relativeMetadataIndex = 8;
                const int exponentMetadataIndex = 9;
                Assert.That(
                    first[lightmapIndexMetadataIndex].NameID,
                    Is.EqualTo(Shader.PropertyToID("unity_LightmapIndex")));
                Assert.That(
                    first[lightmapIndexMetadataIndex].Value,
                    Is.EqualTo((uint)(RadialSceneBatchGpuLayout.HeaderByteCount -
                        System.Runtime.InteropServices.Marshal.SizeOf<Vector4>())));
                Assert.That(
                    first[relativeMetadataIndex].Value,
                    Is.EqualTo(RadialSceneBatchGpuLayout.PerInstanceDataBit |
                        (uint)layout.GetCameraRelativeTransformRelativeOffset(1)));
                Assert.That(
                    second[relativeMetadataIndex].Value,
                    Is.EqualTo(RadialSceneBatchGpuLayout.PerInstanceDataBit |
                        (uint)layout.GetCameraRelativeTransformRelativeOffset(2)));
                Assert.That(
                    first[exponentMetadataIndex].Value,
                    Is.EqualTo(RadialSceneBatchGpuLayout.PerInstanceDataBit |
                        (uint)layout.GetCameraRelativeTransformExponentsOffset(1)));
                Assert.That(
                    second[exponentMetadataIndex].Value,
                    Is.EqualTo(RadialSceneBatchGpuLayout.PerInstanceDataBit |
                        (uint)layout.GetCameraRelativeTransformExponentsOffset(2)));
            }
            finally
            {
                first.Dispose();
                second.Dispose();
            }
        }

        /// <summary>
        /// 月距離の絶対float値へ変換する前にcameraとの差分を取れば、1cmのcamera移動が
        /// 32m単位へ丸められません。ここではGPUと同じfloat仮数・指数への符号化後に
        /// 1mm未満の変化を確認します。
        /// </summary>
        [Test, Category("Unit")]
        public void CameraRelativeDrawTransform_月距離でも1cm移動を保持する()
        {
            Assert.That(
                Omni.Logical.Scalar.TryFromFloat(384_400_000f,
                    out Omni.Logical.Scalar moonZ),
                Is.True);
            Assert.That(
                Omni.Logical.Scalar.TryFromFloat(176.3619f,
                    out Omni.Logical.Scalar targetOffsetZ),
                Is.True);
            Assert.That(
                Omni.Logical.Scalar.TryFromFloat(0.01f,
                    out Omni.Logical.Scalar oneCentimetre),
                Is.True);

            var zero = Omni.Logical.Scalar.Zero;
            var moonCenter = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(zero, zero, moonZ));
            var targetOffset = new Omni.Logical.Vector3(
                zero, zero, targetOffsetZ);
            var cameraOffset = new Omni.Logical.Vector3(
                zero, zero, oneCentimetre);
            Assert.That(
                Omni.Logical.Position3.TryAdd(
                    moonCenter, targetOffset,
                    out Omni.Logical.Position3 targetPosition),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryAdd(
                    moonCenter, cameraOffset,
                    out Omni.Logical.Position3 movedCameraCenter),
                Is.True);
            Assert.That(
                Omni.Logical.RenderPose.TryCreate(
                    targetPosition,
                    Omni.Logical.Matrix3x3.Identity,
                    precisionGuaranteed: true,
                    out Omni.Logical.RenderPose pose),
                Is.True);
            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(
                    moonCenter, pose,
                    out Omni.Rendering.Radial.DrawTransform beforeMove),
                Is.True);
            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(
                    movedCameraCenter, pose,
                    out Omni.Rendering.Radial.DrawTransform afterMove),
                Is.True);

            float beforeZ = DecodeRelativeZ(beforeMove);
            float afterZ = DecodeRelativeZ(afterMove);
            Assert.That(
                Mathf.Abs((beforeZ - afterZ) - 0.01f),
                Is.LessThan(0.001f),
                "月距離でもcameraの1cm移動がrelative transformへ1mm未満の誤差で反映される必要があります。");

            // 参考値: 絶対floatを別々に丸めてから減算すると、同じ1cm移動が消えます。
            float legacyBefore = (384_400_000f + 176.3619f) - 384_400_000f;
            float legacyAfter = (384_400_000f + 176.3619f) -
                (384_400_000f + 0.01f);
            Assert.That(legacyBefore, Is.EqualTo(legacyAfter));
        }

        private static float DecodeRelativeZ(
            in Omni.Rendering.Radial.DrawTransform transform)
        {
            return transform.RelativePositionMantissa.z * Mathf.Pow(
                2f,
                transform.RelativePositionExponent);
        }

        /// <summary>既存Runtime material cloneを一意な正本Materialのsidecarへ戻します。</summary>
        [Test, Category("Unit")]
        public void Manifest_OmniRuntimeCloneを正本Sidecarへ解決する()
        {
            Shader shader = Shader.Find("Hidden/InternalErrorShader");
            var source = new Material(shader) { name = "GardenMaterial" };
            var sidecar = new Material(shader) { name = "GardenMaterial BRG" };
            var runtime = new Material(source) { name = "GardenMaterial (Omni Runtime)" };
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            try
            {
                var entry = new RadialBrgMaterialManifestEntry();
                entry.Initialize(source, sidecar, "hash");
                manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { entry });

                Assert.That(
                    manifest.TryResolve(runtime, out Material resolved, out string hash),
                    Is.True);
                Assert.That(resolved, Is.SameAs(sidecar));
                Assert.That(hash, Is.EqualTo("hash"));
            }
            finally
            {
                Object.DestroyImmediate(runtime);
                Object.DestroyImmediate(sidecar);
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(manifest);
            }
        }
        /// <summary>
        /// 3枚のうち後ろの変換で失敗しても、既に作ったTexture2DArrayを漏らさず、
        /// 失敗をキャッシュせず理由つきで返します（CORE-S2-01）。
        /// </summary>
        [Test, Category("Unit")]
        public void LightmapMaterialCache_変換が途中で失敗したら作済みのArrayを破棄する()
        {
            LightmapData[] originalLightmaps = LightmapSettings.lightmaps;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null);
            var source = new Material(shader) { name = "Lightmapped BRG Sidecar" };
            var color = new Texture2D(4, 4, TextureFormat.RGBA32, false, false);
            var direction = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            var mask = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            var created = new List<Texture2DArray>();
            var cache = new RadialBrgLightmapMaterialCache(
                (texture, index, component) =>
                {
                    if (component == "ShadowMask")
                        throw new System.InvalidOperationException("mask copy failed");
                    var array = new Texture2DArray(4, 4, 1, TextureFormat.RGBA32, false, false)
                    {
                        hideFlags = HideFlags.DontSave
                    };
                    created.Add(array);
                    return array;
                });
            try
            {
                LightmapSettings.lightmaps = new[]
                {
                    new LightmapData
                    {
                        lightmapColor = color,
                        lightmapDir = direction,
                        shadowMask = mask
                    }
                };

                Assert.That(
                    cache.TryResolve(source, 0, out Material resolved, out string reason),
                    Is.False);
                Assert.That(resolved, Is.Null);
                Assert.That(reason, Does.Contain("mask copy failed"));
                Assert.That(created.Count, Is.EqualTo(2), "Color と Direction が先に作られている前提");
                foreach (Texture2DArray array in created)
                    Assert.That(array == null, Is.True, "失敗時に作済みのArrayが破棄されていない");
            }
            finally
            {
                cache.Dispose();
                foreach (Texture2DArray array in created)
                    if (array != null) Object.DestroyImmediate(array);
                LightmapSettings.lightmaps = originalLightmaps;
                Object.DestroyImmediate(mask);
                Object.DestroyImmediate(direction);
                Object.DestroyImmediate(color);
                Object.DestroyImmediate(source);
            }
        }

        /// <summary>DOTS Litが参照するlightmap arrayとkeywordをruntime variantへ設定します。</summary>
        [Test, Category("Unit")]
        public void LightmapMaterialCache_DotsLightmapArray契約を構築する()
        {
            LightmapData[] originalLightmaps = LightmapSettings.lightmaps;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null);
            var source = new Material(shader) { name = "Lightmapped BRG Sidecar" };
            var color = new Texture2D(4, 4, TextureFormat.RGBA32, true, false);
            var direction = new Texture2D(4, 4, TextureFormat.RGBA32, true, true);
            var cache = new RadialBrgLightmapMaterialCache();
            try
            {
                LightmapSettings.lightmaps = new[]
                {
                    new LightmapData
                    {
                        lightmapColor = color,
                        lightmapDir = direction
                    }
                };

                Assert.That(
                    cache.TryResolve(source, 0, out Material resolved, out string reason),
                    Is.True,
                    reason);
                Assert.That(resolved, Is.Not.SameAs(source));
                Assert.That(resolved.IsKeywordEnabled("LIGHTMAP_ON"), Is.True);
                Assert.That(resolved.IsKeywordEnabled("DIRLIGHTMAP_COMBINED"), Is.True);
                Assert.That(resolved.GetTexture("unity_Lightmaps"),
                    Is.TypeOf<Texture2DArray>());
                Assert.That(
                    ((Texture2DArray)resolved.GetTexture("unity_Lightmaps")).depth,
                    Is.EqualTo(1));
                Assert.That(resolved.GetTexture("unity_LightmapsInd"),
                    Is.TypeOf<Texture2DArray>());
                Assert.That(
                    cache.TryResolve(source, 0, out Material repeated, out reason),
                    Is.True,
                    reason);
                Assert.That(repeated, Is.SameAs(resolved));
            }
            finally
            {
                cache.Dispose();
                LightmapSettings.lightmaps = originalLightmaps;
                Object.DestroyImmediate(direction);
                Object.DestroyImmediate(color);
                Object.DestroyImmediate(source);
            }
        }

        /// <summary>負スケール鏡像のFlipWinding差分がBatchKeyを分割し、派生キーにも引き継がれることを固定します。</summary>
        [Test, Category("Unit")]
        public void BatchKey_FlipWinding差分で分割され派生生成でも維持される()
        {
            var normal = new RadialSceneBatchKey(
                meshInstanceId: 10,
                materialInstanceId: 20,
                submeshIndex: 0,
                renderQueue: 2000,
                layer: 0,
                renderingLayerMask: 1U,
                lightmapIndex: -1,
                shadowCastingMode: ShadowCastingMode.On,
                receiveShadows: true,
                staticShadowCaster: false,
                motionMode: MotionVectorGenerationMode.Object,
                rendererPriority: 0,
                transparent: false,
                flipWinding: false);
            var flipped = new RadialSceneBatchKey(
                meshInstanceId: 10,
                materialInstanceId: 20,
                submeshIndex: 0,
                renderQueue: 2000,
                layer: 0,
                renderingLayerMask: 1U,
                lightmapIndex: -1,
                shadowCastingMode: ShadowCastingMode.On,
                receiveShadows: true,
                staticShadowCaster: false,
                motionMode: MotionVectorGenerationMode.Object,
                rendererPriority: 0,
                transparent: false,
                flipWinding: true);

            Assert.That(normal, Is.Not.EqualTo(flipped));
            Assert.That(normal.CompareTo(flipped), Is.LessThan(0));
            Assert.That(flipped.WithSubmeshIndex(1).FlipWinding, Is.True);
            Assert.That(flipped.WithTransparency(true, 3000).FlipWinding, Is.True);
            Assert.That(normal.WithSubmeshIndex(1).FlipWinding, Is.False);
        }

        /// <summary>LODGroupが管理するMeshRendererはScene BRGから除外し、通常MeshRendererは除外しない契約を固定します。</summary>
        [Test, Category("Unit")]
        public void SceneBatchExclusion_LODGroup管理下Rendererを除外し通常Rendererは維持する()
        {
            var root = new GameObject("LodGroupRoot") { hideFlags = HideFlags.HideAndDontSave };
            var lodChild = new GameObject("Lod0") { hideFlags = HideFlags.HideAndDontSave };
            var unlistedChild = new GameObject("Unlisted") { hideFlags = HideFlags.HideAndDontSave };
            var plain = new GameObject("Plain") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                lodChild.transform.SetParent(root.transform, false);
                unlistedChild.transform.SetParent(root.transform, false);
                var rLod = lodChild.AddComponent<MeshRenderer>();
                var rUnlisted = unlistedChild.AddComponent<MeshRenderer>();
                var rPlain = plain.AddComponent<MeshRenderer>();
                var group = root.AddComponent<LODGroup>();
                group.SetLODs(new[] { new LOD(0.25f, new Renderer[] { rLod }) });

                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(rLod), Is.True);
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(rUnlisted), Is.False);
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(rPlain), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(plain);
            }
        }

        /// <summary>通常Transformと宇宙スケールLogical基底の負スケール行列式判定が桁あふれせず符号一致することを固定します。</summary>
        [Test, Category("Unit")]
        public void NegativeScaleDeterminant_通常Transformと宇宙スケールLogical基底の符号を判定する()
        {
            const System.Reflection.BindingFlags anyStatic =
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            System.Reflection.MethodInfo method = typeof(RadialSceneBatchBackend).GetMethod(
                "HasNegativeScaleDeterminant", anyStatic);
            Assert.That(method, Is.Not.Null);

            var cosmicPos = new GameObject("CosmicPos") { hideFlags = HideFlags.HideAndDontSave };
            var cosmicNeg = new GameObject("CosmicNeg") { hideFlags = HideFlags.HideAndDontSave };
            var ordinaryEven = new GameObject("OrdinaryEven") { hideFlags = HideFlags.HideAndDontSave };
            var ordinaryOdd = new GameObject("OrdinaryOdd") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var rPos = cosmicPos.AddComponent<MeshRenderer>();
                var rNeg = cosmicNeg.AddComponent<MeshRenderer>();
                var rEven = ordinaryEven.AddComponent<MeshRenderer>();
                var rOdd = ordinaryOdd.AddComponent<MeshRenderer>();

                var ltPos = Omni.Logical.Transform.AddTo(cosmicPos);
                var ltNeg = Omni.Logical.Transform.AddTo(cosmicNeg);
                Assert.That(Omni.Logical.Scalar.TryFromDouble(1e18, out var bigPos), Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromDouble(1e12, out var bigScale), Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromDouble(-1e12, out var negBigScale), Is.True);
                ltPos.LocalPosition = new Omni.Logical.Vector3(bigPos, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
                ltPos.LocalScale = new Omni.Logical.Vector3(bigScale, bigScale, bigScale);
                ltNeg.LocalPosition = new Omni.Logical.Vector3(bigPos, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
                ltNeg.LocalScale = new Omni.Logical.Vector3(negBigScale, bigScale, bigScale);

                Assert.That(Omni.Logical.RenderPose.TryResolve(cosmicPos.transform, out var posePos), Is.True);
                Assert.That(Omni.Logical.RenderPose.TryResolve(cosmicNeg.transform, out var poseNeg), Is.True);

                Assert.That((bool)method.Invoke(null, new object[] { rPos, true, posePos }), Is.False);
                Assert.That((bool)method.Invoke(null, new object[] { rNeg, true, poseNeg }), Is.True);

                ordinaryEven.transform.localScale = new Vector3(-2f, -3f, 5f);
                ordinaryOdd.transform.localScale = new Vector3(-2f, 3f, 5f);
                Assert.That((bool)method.Invoke(null, new object[] { rEven, false, default(Omni.Logical.RenderPose) }), Is.False);
                Assert.That((bool)method.Invoke(null, new object[] { rOdd, false, default(Omni.Logical.RenderPose) }), Is.True);

                // 行列の各成分が非ゼロでも、行列式は float の最小値より小さくなります。
                ordinaryOdd.transform.localScale = new Vector3(-1e-16f, 1e-16f, 1e-16f);
                Assert.That((bool)method.Invoke(null, new object[] { rOdd, false, default(Omni.Logical.RenderPose) }), Is.True);

                ordinaryOdd.transform.localScale = new Vector3(-1e-16f, 0f, 1e-16f);
                Assert.That((bool)method.Invoke(null, new object[] { rOdd, false, default(Omni.Logical.RenderPose) }), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(cosmicPos);
                Object.DestroyImmediate(cosmicNeg);
                Object.DestroyImmediate(ordinaryEven);
                Object.DestroyImmediate(ordinaryOdd);
            }
        }
    }
}
