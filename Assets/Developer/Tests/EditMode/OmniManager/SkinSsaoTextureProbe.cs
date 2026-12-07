using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>既存Skinned原点gateで、SSAOの実入力と出力を変更せず保存する診断scopeです。</summary>
    internal sealed class SkinSsaoTextureProbe : IDisposable
    {
        [Serializable]
        internal sealed class Resource
        {
            public string name;
            public string status = "Unrecorded";
            public string reason;
            public string format;
            public string graphUvOrigin="Unrecorded";
            public int width, height, layers, bytes;
            [NonSerialized] public byte[] data;
        }

        [Serializable]
        internal sealed class Ticket
        {
            public string label;
            public SkinSsaoNormalCausalDiagnostic.Audit normalCausal;
            [NonSerialized] internal SkinSsaoNormalCausalDiagnostic normalDiagnostic;
            public DepthContractSnapshot depthContract;
            [NonSerialized] internal Material depthAaoMaterial;
            [NonSerialized] internal ScriptableRenderPass depthAaoPass;
            [NonSerialized] internal RadialGlobalRenderSystem.SharedCameraPacket observedPacket;
            [NonSerialized] internal bool metadataCandidateValid;
            [NonSerialized] internal int packetCount, projectionCount;
            [NonSerialized] internal Matrix4x4 observedProjection;
            [NonSerialized] internal float observedNear, observedFar;
            public string camera;
            public string graphicsDevice;
            public string rig, clip, poseTime, ssaoFeatureSettings, ssaoVolumeSettings;
            public string rendererDataPath, renderingMode, effectiveSsaoSettings, preconditionReason;
            public string observationStatus = "Unavailable", rgbNonInterferenceStatus = "Unrun";
            public bool preconditionsVerified, closed;
            public Matrix4x4 viewMatrix, projectionMatrix, gpuProjectionMatrix;
            public bool reversedZ, graphicsUVStartsAtTop, littleEndian;
            public bool recorded;
            public int frameCount;
            public Resource[] resources = { new Resource { name = "depth" }, new Resource { name = "normal" }, new Resource { name = "ao" } };
            public bool Done => closed || (recorded && resources.All(r => r.status == "Captured" || r.status == "Unavailable"));
        }

// コンパイル前metadata候補。SkinSsaoTextureProbe class内へ挿入。GPU readback/描画/設定変更を追加しない。
[Serializable]
internal sealed class DepthContractSnapshot
{
    public string status="Unavailable",reason,cameraId,ssaoShader,ssaoMaterial,logicalNear;
    public int graphFrame,diagnosticEnabledCpu,diagnosticMaskCpu,packetObserverCount,projectionObserverCount;
    public string projectionEvidence;
    public Matrix4x4 effectiveProjection;
    public float effectiveNear,effectiveFar;
    public bool warpEnabled,radialDriverEnabled,orthographic,stereoEnabled,allowDynamicResolution,hasPacket,lastPacketCameraMatches,reversedZ;
    public float graphNear,graphFar,aspect,fieldOfView,log2ViewScale;
    public Matrix4x4 graphView,graphProjection,gpuProjectionFalse,gpuProjectionTrue;
    public Vector4 zBufferParamsRebuiltCpu,packetState,packetCurve,packetEye,packetView0,packetView1,packetView2;
    public Vector4 ssaoProjectionParams2;
    public Vector4[] ssaoTopLeft,ssaoXExtent,ssaoYExtent,ssaoZExtent;
    public Matrix4x4[] ssaoViewProjections;
    public string[] ssaoKeywords;
}
internal static void CaptureDepthContract(Ticket ticket,UniversalCameraData cameraData)
{
    var result=new DepthContractSnapshot();ticket.depthContract=result;
    try
    {
        Camera camera=cameraData.camera;result.cameraId=camera.GetEntityId().ToString();result.graphFrame=Time.frameCount;
        result.graphNear=camera.nearClipPlane;result.graphFar=camera.farClipPlane;result.aspect=camera.aspect;result.fieldOfView=camera.fieldOfView;
        result.orthographic=camera.orthographic;result.stereoEnabled=camera.stereoEnabled;result.allowDynamicResolution=camera.allowDynamicResolution;result.reversedZ=SystemInfo.usesReversedZBuffer;
        result.graphView=cameraData.GetViewMatrix();result.graphProjection=cameraData.GetProjectionMatrix();
        // URPの公開graph projectionから両Y向き候補を保存。実resource UV originを各readbackと別に関連付ける。
        result.gpuProjectionFalse=GL.GetGPUProjectionMatrix(result.graphProjection,false);
        result.gpuProjectionTrue=GL.GetGPUProjectionMatrix(result.graphProjection,true);
        float invNear=Mathf.Approximately(result.graphNear,0f)?0f:1f/result.graphNear;
        float invFar=Mathf.Approximately(result.graphFar,0f)?0f:1f/result.graphFar;
        float zc0=1f-result.graphFar*invNear,zc1=result.graphFar*invNear;
        var z=new Vector4(zc0,zc1,zc0*invFar,zc1*invFar);
        if(result.reversedZ){z.y+=z.x;z.x=-z.x;z.w+=z.z;z.z=-z.z;}result.zBufferParamsRebuiltCpu=z;
        result.warpEnabled=RadialGlobalRenderSystem.WarpEnabled;
        var radial=camera.GetComponent<RadialCamera>();result.radialDriverEnabled=radial!=null&&radial.isActiveAndEnabled;
        if(radial!=null){result.logicalNear=radial.EffectiveNearClip.ToString();result.log2ViewScale=radial.EffectiveLog2ViewScale;}
        result.hasPacket=RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(),out var packet);
        result.lastPacketCameraMatches=RadialGlobalRenderSystem.LastSharedPacketCameraId==camera.GetEntityId();
        if(result.hasPacket){result.packetState=packet.State;result.packetCurve=packet.Curve;result.packetEye=packet.EyeRelative;result.packetView0=packet.ViewRow0;result.packetView1=packet.ViewRow1;result.packetView2=packet.ViewRow2;}
        // Shader.GetGlobal*はCPU mirror参考値。cmdで配布したGPU値そのものと表記しない。
        result.diagnosticEnabledCpu=Shader.GetGlobalInt("_OmniRadialDiagnosticEnabled");result.diagnosticMaskCpu=Shader.GetGlobalInt("_OmniRadialDiagnosticMask");
        Material material=ticket.depthAaoMaterial;
        if(material==null || material.shader==null || ticket.depthAaoPass==null){result.reason="ActualAaoMaterialOrPassUnavailable";return;}
        result.ssaoMaterial=material.GetEntityId().ToString();result.ssaoShader=material.shader.name+" "+AssetDatabase.GetAssetPath(material.shader);
        // AAOPass.SetupCameraViewMatrices の同じCPU配列を記録。ShaderLab Propertiesにない
        // uniformをMaterial.Get*で読み、Unity native警告やError Pauseを起こす経路を避ける。
        object viewData=ticket.depthAaoPass.GetType().GetField("m_CameraViewData",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(ticket.depthAaoPass);
        if(viewData==null){result.reason="ActualAaoCameraViewDataUnavailable";return;}
        object ReadField(string name)=>viewData.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)?.GetValue(viewData);
        Vector4[] CopyVectors(string name)=>(ReadField(name) as Vector4[])?.Clone() as Vector4[];
        result.ssaoTopLeft=CopyVectors("topLeftCorner");result.ssaoXExtent=CopyVectors("xExtent");
        result.ssaoYExtent=CopyVectors("yExtent");result.ssaoZExtent=CopyVectors("zExtent");
        result.ssaoViewProjections=(ReadField("viewProjections") as Matrix4x4[])?.Clone() as Matrix4x4[];
        // SSAOUtils.CalculateProjectionParams2 と同じCPU計算であり、Material/GPU読み戻しではない。
        result.ssaoProjectionParams2=new Vector4(1f/result.graphNear,0,0,0);result.ssaoKeywords=material.shaderKeywords;
        bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        bool FiniteVector(Vector4 value)=>Finite(value.x)&&Finite(value.y)&&Finite(value.z)&&Finite(value.w);
        bool FiniteMatrix(Matrix4x4 value){for(int i=0;i<16;i++)if(!Finite(value[i]))return false;return true;}
        bool VectorArrayReady(Vector4[] value)=>value!=null&&value.Length>0&&FiniteVector(value[0]);
        if(!result.hasPacket||!result.lastPacketCameraMatches||!result.radialDriverEnabled||
           (result.warpEnabled != (result.packetState.x>0.5f)) || !Finite(result.graphNear)||!Finite(result.graphFar)||
           result.graphNear<=0||result.graphFar<=result.graphNear||!FiniteMatrix(result.graphView)||
           !FiniteMatrix(result.graphProjection)||!FiniteMatrix(result.gpuProjectionTrue)||!FiniteMatrix(result.gpuProjectionFalse)||
           !FiniteVector(result.zBufferParamsRebuiltCpu)||!FiniteVector(result.packetState)||!FiniteVector(result.packetCurve)||
           !FiniteVector(result.packetEye)||!FiniteVector(result.packetView0)||!FiniteVector(result.packetView1)||!FiniteVector(result.packetView2)||
           !VectorArrayReady(result.ssaoTopLeft)||!VectorArrayReady(result.ssaoXExtent)||!VectorArrayReady(result.ssaoYExtent)||!VectorArrayReady(result.ssaoZExtent)||
           result.ssaoViewProjections==null||result.ssaoViewProjections.Length==0||!FiniteMatrix(result.ssaoViewProjections[0])||
           result.orthographic||result.stereoEnabled||result.allowDynamicResolution)
        {result.reason="IncompleteOrUnsupportedCameraPacketOrAaoCpuReconstruction";return;}
        // Draw-scoped observer must have published exactly this CPU packet during this Camera.Render.
        if(ticket.packetCount!=1 || !ticket.observedPacket.Equals(packet))
        {result.reason="DrawScopedPacketMissingAmbiguousOrDifferent";return;}
        ticket.metadataCandidateValid=true;
        result.status="Unavailable";result.reason="AwaitingEndCameraProjectionObserver";
    }
    catch(Exception exception){result.reason=exception.ToString();}
}

        private readonly Camera camera;
        private readonly List<ScriptableRendererFeature> runtime;
        private readonly ScriptableRendererFeature[] before;
        private readonly SkinSsaoTextureProbeFeature feature;
        private readonly ScriptableRenderer renderer;
        private readonly PropertyInfo featureProperty;
        private readonly UniversalRenderPipelineAsset pipeline;
        private readonly ScriptableRendererData selectedData;
        private readonly List<Ticket> tickets = new List<Ticket>();
        private readonly List<AssetGuard> guards = new List<AssetGuard>();
        private readonly List<KeyValuePair<Scene, bool>> scenes = new List<KeyValuePair<Scene, bool>>();
        private readonly SkinSsaoNormalCausalDiagnostic normalDiagnostic;
        private Ticket armed;
        private Ticket activeTicket;
        private readonly Action<Camera,RadialGlobalRenderSystem.SharedCameraPacket> packetObserver;
        private readonly Action<Camera,Matrix4x4,float,float> projectionObserver;
        private readonly Delegate[] priorPacketObservers, priorProjectionObservers;

        private static Delegate[] InvocationList(Delegate value) => value?.GetInvocationList() ?? Array.Empty<Delegate>();
        // Render observer: copy callback arguments only; no Camera/Unity getters or GPU calls.
        private void ObservePacket(Camera observed,RadialGlobalRenderSystem.SharedCameraPacket packet)
        {
            if (!ReferenceEquals(observed,camera) || activeTicket==null || activeTicket.closed) return;
            activeTicket.packetCount++;activeTicket.observedPacket=packet;
        }
        private void ObserveProjection(Camera observed,Matrix4x4 projection,float near,float far)
        {
            if (!ReferenceEquals(observed,camera) || activeTicket==null || activeTicket.closed) return;
            activeTicket.projectionCount++;activeTicket.observedProjection=projection;activeTicket.observedNear=near;activeTicket.observedFar=far;
        }

        private sealed class AssetGuard
        {
            internal UnityEngine.Object asset;
            internal string json, metaPath, metaHash;
            internal int dirty;
            internal static string Hash(string path)
            {
                if (!File.Exists(path)) return "Missing";
                using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path)));
            }
        }

        /// <summary>実選択rendererのruntime一覧だけへ追加します。製品assetは保存しません。</summary>
        public SkinSsaoTextureProbe(Camera camera, SkinSsaoNormalCausalDiagnostic.Mode normalMode = SkinSsaoNormalCausalDiagnostic.Mode.Off)
        {
            this.camera = camera;
            if (!SystemInfo.supportsAsyncGPUReadback) throw new NotSupportedException("AsyncGPUReadback unsupported");
            pipeline = UniversalRenderPipeline.asset;
            if (pipeline == null) throw new NotSupportedException("Active pipeline is not URP");
            camera.TryGetComponent(out UniversalAdditionalCameraData additional);
            renderer = additional != null ? additional.scriptableRenderer : pipeline.GetRenderer(-1);
            featureProperty = typeof(ScriptableRenderer).GetProperty("rendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic);
            runtime = featureProperty?.GetValue(renderer) as List<ScriptableRendererFeature>;
            if (runtime == null) throw new NotSupportedException("Runtime feature list unavailable");
            before = runtime.ToArray();
            var assets = new List<UnityEngine.Object> { pipeline };
            var dataList = new SerializedObject(pipeline).FindProperty("m_RendererDataList");
            if (dataList == null) throw new NotSupportedException("Serialized renderer data list unavailable");
            var defaultIndex = new SerializedObject(pipeline).FindProperty("m_DefaultRendererIndex");
            var requestedIndex = additional != null ? new SerializedObject(additional).FindProperty("m_RendererIndex") : null;
            if (defaultIndex == null || (additional != null && requestedIndex == null))
                throw new NotSupportedException("Selected renderer index unavailable");
            int index = requestedIndex?.intValue ?? -1;
            if (index < 0) index = defaultIndex.intValue;
            if (index < 0 || index >= dataList.arraySize) throw new NotSupportedException("Selected renderer index invalid");
            selectedData = dataList.GetArrayElementAtIndex(index).objectReferenceValue as ScriptableRendererData;
            if (selectedData == null) throw new NotSupportedException("Selected renderer data unavailable");
            for (int i = 0; i < dataList.arraySize; i++) assets.Add(dataList.GetArrayElementAtIndex(i).objectReferenceValue);
            assets.AddRange(before);
            foreach (var asset in assets.Where(value => value != null).Distinct())
            {
                string path = AssetDatabase.GetAssetPath(asset);
                guards.Add(new AssetGuard { asset = asset, json = EditorJsonUtility.ToJson(asset), dirty = EditorUtility.GetDirtyCount(asset),
                    metaPath = string.IsNullOrEmpty(path) ? null : path + ".meta", metaHash = string.IsNullOrEmpty(path) ? null : AssetGuard.Hash(path + ".meta") });
            }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                scenes.Add(new KeyValuePair<Scene, bool>(scene, scene.isDirty));
            }
            priorPacketObservers=InvocationList(RadialGlobalRenderSystem.SharedCameraPacketSink);
            priorProjectionObservers=InvocationList(RadialGlobalRenderSystem.EffectiveProjectionSink);
            packetObserver=ObservePacket;projectionObserver=ObserveProjection;
            feature = ScriptableObject.CreateInstance<SkinSsaoTextureProbeFeature>();
            try
            {
                feature.hideFlags = HideFlags.HideAndDontSave;
                feature.owner = this;
                feature.Create();
                runtime.Add(feature);
                normalDiagnostic = SkinSsaoNormalCausalDiagnostic.Create(camera, renderer, runtime, normalMode);
                RadialGlobalRenderSystem.SharedCameraPacketSink += packetObserver;
                RadialGlobalRenderSystem.EffectiveProjectionSink += projectionObserver;
            }
            catch
            {
                RadialGlobalRenderSystem.SharedCameraPacketSink -= packetObserver;
                RadialGlobalRenderSystem.EffectiveProjectionSink -= projectionObserver;
                normalDiagnostic?.Dispose();
                runtime.Remove(feature);
                if(feature!=null) UnityEngine.Object.DestroyImmediate(feature);
                throw;
            }
        }

        /// <summary>次の対象Camera.Render一回だけに紐付けます。SSAO有効の対照でのみ呼びます。</summary>
        public Ticket Arm(string label, string rig, string clip, double poseTime)
        {
            // 前のCamera.Renderでfeatureが呼ばれない場合も、診断だけを閉じて次へ進める。
            if (armed != null) EndRender(armed);
            if (string.IsNullOrEmpty(label) || label.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("A safe filename label is required", nameof(label));
            armed = new Ticket
            {
                label = label, camera = camera.name, frameCount = Time.frameCount,
                graphicsDevice = SystemInfo.graphicsDeviceType.ToString(), reversedZ = SystemInfo.usesReversedZBuffer,
                graphicsUVStartsAtTop = SystemInfo.graphicsUVStartsAtTop, littleEndian = BitConverter.IsLittleEndian,
                rig = rig, clip = clip, poseTime = poseTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                viewMatrix = camera.worldToCameraMatrix, projectionMatrix = camera.projectionMatrix,
                gpuProjectionMatrix = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true),
                ssaoFeatureSettings = string.Join("\n", before.OfType<ScreenSpaceAmbientOcclusion>().Select(value => EditorJsonUtility.ToJson(value))),
                ssaoVolumeSettings = ReadVolumeSettings()
            };
            armed.normalDiagnostic = normalDiagnostic;
            normalDiagnostic?.Arm(armed);
            tickets.Add(armed);
            activeTicket=armed;
            return armed;
        }

        private static string ReadVolumeSettings()
        {
            // MODERN_SSAO定義の有無に依存する型はoptionalとして解決する。
            var type = typeof(ScreenSpaceAmbientOcclusion).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusionVolumeOverride");
            var component = type != null ? VolumeManager.instance.stack.GetComponent(type) : null;
            return component != null ? JsonUtility.ToJson(component) : "Unavailable:ModernSsaoVolumeTypeOrComponentAbsent";
        }

        internal Ticket Take(Camera renderingCamera, ScriptableRenderer renderingRenderer)
        {
            if (renderingCamera != camera) return null;
            var result = armed;
            armed = null;
            // volume stackは対象cameraの描画設定更新後、AddRenderPassesで採る。
            if (result != null)
            {
                result.ssaoVolumeSettings = ReadVolumeSettings();
                result.preconditionsVerified = ValidatePreconditions(result, renderingRenderer, out string reason);
                result.preconditionReason = reason;
                if (!result.preconditionsVerified) Close(result, "Precondition:" + reason);
            }
            return result;
        }

        private bool ValidatePreconditions(Ticket ticket, ScriptableRenderer renderingRenderer, out string reason)
        {
            reason = "Unverified";
            ticket.rendererDataPath = AssetDatabase.GetAssetPath(selectedData);
            if (!ReferenceEquals(renderingRenderer, renderer) || UniversalRenderPipeline.asset != pipeline ||
                ticket.rendererDataPath != "Assets/Settings/PC/PC_High_Renderer.asset")
            { reason = "ActiveRendererIsNotExpectedPcHighInstance"; return false; }
            var modeProperty = renderer.GetType().GetProperty("renderingModeActual", BindingFlags.Instance | BindingFlags.NonPublic);
            ticket.renderingMode = modeProperty?.GetValue(renderer)?.ToString();
            if (ticket.renderingMode != "Forward" && ticket.renderingMode != "ForwardPlus")
            { reason = "ActualForwardModeUnverified"; return false; }
            var active = runtime.OfType<ScreenSpaceAmbientOcclusion>().Where(value => value.isActive).ToArray();
            if (active.Length != 1) { reason = "ExpectedExactlyOneActiveSsaoFeature"; return false; }
            var queueProperty = typeof(ScriptableRenderer).GetProperty("activeRenderPassQueue", BindingFlags.Instance | BindingFlags.NonPublic);
            var queue = queueProperty?.GetValue(renderer) as List<ScriptableRenderPass>;
            var aaoField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_AAOPass", BindingFlags.Instance | BindingFlags.NonPublic);
            var aao = aaoField?.GetValue(active[0]) as ScriptableRenderPass;
            if (aao == null || queue == null || queue.Count(value => ReferenceEquals(value, aao)) != 1 ||
                aao.renderPassEvent != (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPrePasses + 1))
            { reason = "ActualSsaoAaoPassNotQueuedAtExpectedEvent"; return false; }
            // m_CurrentSettingsはこのcameraのSSAO.Setup後の値。volume適用済みの実効設定を検査する。
            var settingsField = aao.GetType().GetField("m_CurrentSettings", BindingFlags.Instance | BindingFlags.NonPublic);
            var settings = settingsField?.GetValue(aao);
            if (settings == null) { reason = "EffectiveSsaoSettingsUnavailable"; return false; }
            ticket.effectiveSsaoSettings = JsonUtility.ToJson(settings);
            ticket.depthAaoMaterial = aao.GetType().GetField("m_Material", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(aao) as Material;
            ticket.depthAaoPass = aao;
            object Read(string name) => settings.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(settings);
            if (!(Read("AfterOpaque") is bool afterOpaque) || afterOpaque || Read("Source")?.ToString() != "DepthNormals" ||
                !(Read("Intensity") is float intensity) || !(intensity > 0f) ||
                !(Read("Radius") is float radius) || !(radius > 0f) || !(Read("Falloff") is float falloff) || !(falloff > 0f))
            { reason = "EffectiveSsaoAfterOpaqueSourceOrActivityMismatch"; return false; }
            // optional型が存在しない/stackが読めない状態を「volume確認済み」にしない。
            var volumeType = typeof(ScreenSpaceAmbientOcclusion).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusionVolumeOverride");
            if (volumeType == null)
            {
                // 既知DLLのみ: feature-only Setup は m_Settings 自体を m_CurrentSettings へ渡す。
                // 未知binary、別経路、reflection失敗をlegacy成功と推定しない。
                try
                {
                    string assemblyPath = typeof(ScreenSpaceAmbientOcclusion).Assembly.GetLoadedAssemblyPath();
                    const string reviewedSha256 = "93312EB6975E98C05205ECC43093E67C65862419791454FBC8579D5052B81C65";
                    var featureType = typeof(ScreenSpaceAmbientOcclusion);
                    var legacySettingsField = featureType.GetField("m_Settings", BindingFlags.Instance | BindingFlags.NonPublic);
                    var gtaoField = featureType.GetField("m_GTAOPass", BindingFlags.Instance | BindingFlags.NonPublic);
                    object featureSettings = legacySettingsField?.GetValue(active[0]);
                    if (string.IsNullOrEmpty(assemblyPath) || !File.Exists(assemblyPath) ||
                        AssetGuard.Hash(assemblyPath).Replace("-", "") != reviewedSha256 ||
                        gtaoField != null || featureSettings == null || !ReferenceEquals(featureSettings, settings))
                    { reason = "LegacyFeatureOnlyBinaryOrSettingsUnverified"; return false; }
                    ticket.ssaoVolumeSettings = "ExplicitLegacyFeatureSettings: ReviewedBinaryHasNoVolumeOverride";
                    reason = "VerifiedActualAaoSettingsExplicitLegacyFeatureSettings";
                    return true;
                }
                catch (Exception)
                { reason = "LegacyFeatureOnlyBinaryOrSettingsUnavailable"; return false; }
            }
            var volume = VolumeManager.instance.stack.GetComponent(volumeType);
            var overridesMethod = typeof(VolumeComponent).GetMethod("AnyPropertiesIsOverridden", BindingFlags.Instance | BindingFlags.Public);
            if (volume == null || overridesMethod == null || !(overridesMethod.Invoke(volume, null) is bool useVolume))
            { reason = "EffectiveVolumeStateUnavailable"; return false; }
            if (useVolume)
            {
                var activeMethod = volumeType.GetMethod("IsActive", BindingFlags.Instance | BindingFlags.Public);
                var standardMethod = volumeType.GetMethod("IsStandardMode", BindingFlags.Instance | BindingFlags.Public);
                if (!(activeMethod?.Invoke(volume, null) is bool isActive) || !isActive ||
                    !(standardMethod?.Invoke(volume, null) is bool isStandard) || !isStandard)
                { reason = "EffectiveVolumeInactiveOrNotStandardSsao"; return false; }
            }
            reason = useVolume ? "VerifiedActualAaoSettingsWithActiveVolume" : "VerifiedActualAaoSettingsWithNoVolumeOverrides";
            return true;
        }

        /// <summary>Camera.Render復帰後に未到達ticketだけを閉じ、次の撮影を妨げません。</summary>
        public void EndRender(Ticket ticket)
        {
            if (ReferenceEquals(armed, ticket)) armed = null;
            if (ticket != null && !ticket.closed && !ticket.recorded) Close(ticket, "RenderGraphPassNotRecordedBeforeCameraRenderReturned");
            if (ticket != null && ticket.depthContract != null)
            {
                var depth=ticket.depthContract;
                depth.packetObserverCount=ticket.packetCount;depth.projectionObserverCount=ticket.projectionCount;
                if(ticket.projectionCount==1)
                {
                    depth.effectiveProjection=ticket.observedProjection;depth.effectiveNear=ticket.observedNear;depth.effectiveFar=ticket.observedFar;
                    depth.projectionEvidence="EndCameraBeforeRestore";
                }
                else depth.projectionEvidence = ticket.projectionCount==0 && !depth.warpEnabled
                    ? "NativeProjectionObserverMissingGraphCameraDataOnlyUnverified" : "ProjectionObserverMissingOrAmbiguous";
                bool projectionMatch=ticket.projectionCount==1 && ticket.observedNear==depth.graphNear && ticket.observedFar==depth.graphFar;
                for(int i=0;i<16 && projectionMatch;i++) projectionMatch=ticket.observedProjection[i]==depth.graphProjection[i];
                if(ticket.metadataCandidateValid && ticket.packetCount==1 && projectionMatch)
                {depth.status="CapturedCpuPublishedParameters";depth.reason="DrawScopedPacketAndEndCameraProjectionMatched; NotGpuUniformReadback";}
                else if(ticket.metadataCandidateValid)
                {depth.status="Unavailable";depth.reason="EffectiveProjectionMissingAmbiguousOrMismatch";}
            }
            normalDiagnostic?.EndRender(ticket);
            if (ReferenceEquals(activeTicket,ticket)) activeTicket=null;
        }

        private static void Close(Ticket ticket, string reason)
        {
            ticket.closed = true;
            foreach (var resource in ticket.resources.Where(value => value.status == "Unrecorded" || value.status == "Pending"))
            { resource.status = "Unavailable"; resource.reason = reason; }
            ticket.observationStatus = "Unavailable";
        }

        [Serializable]
        private sealed class ScopeResult
        {
            public string status, reason;
        }

        /// <summary>診断初期化の未対応/異常を本試験とは別の証跡として残します。</summary>
        public static void SaveScopeResult(string directory, string status, string reason)
        {
            File.WriteAllText(Path.Combine(directory, "ssao-texture-scope.json"),
                JsonUtility.ToJson(new ScopeResult { status = status, reason = reason }, true));
        }

        /// <summary>callback完了後に所有RunDirectoryへ保存します。timeoutを合格へ変えません。</summary>
        public static void Save(Ticket ticket, string directory)
        {
            bool complete = ticket.preconditionsVerified && ticket.recorded && ticket.resources.All(value => value.status == "Captured");
            Close(ticket, ticket.recorded ? "BoundedReadbackDeadlineOrScopeEnded" : "RenderGraphPassNotRecorded");
            // bytes取得と受入を分離。外部PNG完全一致control未実行のままPassedにしない。
            if (complete) ticket.observationStatus = "InputsCapturedPendingRgbNonInterferenceControl";
            foreach (var resource in ticket.resources)
            {
                if (resource.status == "Unrecorded" || resource.status == "Pending")
                {
                    resource.status = "Unavailable";
                    resource.reason = ticket.recorded ? "BoundedReadbackDeadlineExceeded" : "RenderGraphPassNotRecorded";
                }
                if (resource.data != null)
                    File.WriteAllBytes(Path.Combine(directory, ticket.label + "_" + resource.name + ".bin"), resource.data);
            }
            File.WriteAllText(Path.Combine(directory, ticket.label + "_textures.json"), JsonUtility.ToJson(ticket, true));
        }

        /// <summary>所有featureだけ除去し、他者によるruntime一覧変更を上書きしません。</summary>
        public void Dispose()
        {
            foreach (var ticket in tickets.Where(value => !value.closed)) Close(ticket, "ProbeScopeEnded");
            armed = null;activeTicket=null;
            // Remove only our handlers and detect external changes without overwriting them.
            bool ownObserversPresent=InvocationList(RadialGlobalRenderSystem.SharedCameraPacketSink).Count(value => value.Equals(packetObserver))==1 &&
                InvocationList(RadialGlobalRenderSystem.EffectiveProjectionSink).Count(value => value.Equals(projectionObserver))==1;
            RadialGlobalRenderSystem.SharedCameraPacketSink -= packetObserver;
            RadialGlobalRenderSystem.EffectiveProjectionSink -= projectionObserver;
            bool observersRestored=ownObserversPresent && InvocationList(RadialGlobalRenderSystem.SharedCameraPacketSink).SequenceEqual(priorPacketObservers) &&
                InvocationList(RadialGlobalRenderSystem.EffectiveProjectionSink).SequenceEqual(priorProjectionObservers);
            Exception normalCleanupFailure = null;
            try { normalDiagnostic?.Dispose(); }
            catch (Exception exception) { normalCleanupFailure = exception; }
            bool removed = runtime.Remove(feature);
            bool restored = observersRestored && ReferenceEquals(featureProperty.GetValue(renderer), runtime) && runtime.SequenceEqual(before);
            feature.Dispose();
            UnityEngine.Object.DestroyImmediate(feature);
            foreach (var guard in guards)
                restored &= guard.asset != null && EditorUtility.GetDirtyCount(guard.asset) == guard.dirty &&
                    EditorJsonUtility.ToJson(guard.asset) == guard.json && (guard.metaPath == null || AssetGuard.Hash(guard.metaPath) == guard.metaHash);
            restored &= SceneManager.sceneCount == scenes.Count && scenes.All(value => value.Key.IsValid() && value.Key.isDirty == value.Value);
            if (!removed || !restored || normalCleanupFailure != null)
                throw new InvalidOperationException("Runtime renderer feature list or normal diagnostic cleanup failed", normalCleanupFailure);
        }
    }

    /// <summary>Assets外のcompile前候補。既存受入Camera専用で、製品RendererDataへ登録しません。</summary>
    internal sealed class SkinSsaoTextureProbeFeature : ScriptableRendererFeature
    {
        internal SkinSsaoTextureProbe owner;
        public override void Create() { }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var ticket = owner?.Take(renderingData.cameraData.camera, renderer);
            if (ticket != null && ticket.preconditionsVerified) renderer.EnqueuePass(new ProbePass(ticket));
        }

        private sealed class ProbePass : ScriptableRenderPass
        {
            private readonly SkinSsaoTextureProbe.Ticket ticket;
            private sealed class Data
            {
                public TextureHandle source;
                public SkinSsaoTextureProbe.Resource result;
                public SkinSsaoTextureProbe.Ticket ticket;
            }

            public ProbePass(SkinSsaoTextureProbe.Ticket ticket)
            {
                this.ticket = ticket;
                // URP17.6 Forward AAO/AfterOpaque=false は AfterRenderingPrePasses+1。
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPrePasses + 2);
                // ConfigureInputを呼ばず、SSAO自身が要求した既存textureだけ観測する。
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (ticket.closed) return;
                ticket.recorded = true;
                var resources = frameData.Get<UniversalResourceData>();
                var handles = new[] { resources.cameraDepthTexture, resources.cameraNormalsTexture, resources.ssaoTexture };
                // AAOはdepth/normal不足で早期returnする。その際の前cameraのmaterial/CPU配列を成功にしない。
                if (handles[0].IsValid() && handles[1].IsValid() && handles[2].IsValid())
                    SkinSsaoTextureProbe.CaptureDepthContract(ticket, frameData.Get<UniversalCameraData>());
                else
                    ticket.depthContract = new SkinSsaoTextureProbe.DepthContractSnapshot { reason = "AaoGraphResourcesUnavailable" };
                ticket.normalDiagnostic?.RecordAfterAao(renderGraph, frameData, ticket, this);
                for (int i = 0; i < handles.Length; i++)
                {
                    var result = ticket.resources[i];
                    if (!handles[i].IsValid())
                    {
                        result.status = "Unavailable";
                        result.reason = "SSAOResourceHandleInvalidAtExpectedEvent";
                        continue;
                    }
                    result.status = "Pending";
                    using (var builder = renderGraph.AddUnsafePass<Data>("SkinSSAOReadback_" + result.name, out var pass))
                    {
                        pass.source = handles[i];
                        pass.result = result;
                        pass.ticket = ticket;
                        builder.UseTexture(pass.source, AccessFlags.Read);
                        builder.AllowPassCulling(false);
                        builder.SetRenderFunc(static (Data data, UnsafeGraphContext context) =>
                        {
                            // TextureHandleはgraph実行内でのみ実textureへ解決する。
                            RenderTexture source = data.source;
                            var output = data.result;
                            try { output.graphUvOrigin = context.GetTextureUVOrigin(data.source).ToString(); }
                            catch (Exception) { output.graphUvOrigin = "Unavailable"; }
                            var captureTicket = data.ticket;
                            var format = source.graphicsFormat != GraphicsFormat.None ? source.graphicsFormat : source.depthStencilFormat;
                            output.format = format.ToString();
                            output.width = source.width;
                            output.height = source.height;
                            output.layers = source.volumeDepth;
                            if (source.antiAliasing != 1 || source.dimension != TextureDimension.Tex2D ||
                                !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.ReadPixels))
                            {
                                output.status = "Unavailable";
                                output.reason = "UnsupportedRawReadbackFormatOrLayout";
                                return;
                            }
                            // 変換formatを指定せず、取得時のbit列を保つ。decodeは後段で行う。
                            captureTicket.normalDiagnostic?.NoteReadbackQueued(captureTicket, output.name);
                            context.cmd.RequestAsyncReadback((Texture)source, 0, request =>
                            {
                                // 所有RTのGPU完了通知はdeadline後も行い、診断結果bytesは書き換えない。
                                captureTicket.normalDiagnostic?.NotifyReadback(captureTicket, output.name, request.hasError);
                                // deadline後のcallbackで結果を書き換えない。
                                if (captureTicket.closed || output.status != "Pending") return;
                                if (request.hasError)
                                {
                                    output.status = "Unavailable";
                                    output.reason = "AsyncGPUReadbackError";
                                    return;
                                }
                                output.data = request.GetData<byte>().ToArray();
                                output.bytes = output.data.Length;
                                output.status = output.bytes > 0 ? "Captured" : "Unavailable";
                                if (output.bytes == 0) output.reason = "EmptyReadback";
                            });
                        });
                    }
                }
            }
        }
    }
}
