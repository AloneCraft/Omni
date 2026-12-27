using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Localization;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Omni.BatchRendering
{
    internal sealed unsafe partial class RadialSceneBatchBackend
    {
        private const float MinimumGlobalCullingProxyExtent = 1.0f;
        internal static float GlobalCullingProxyExtentOverrideForDiagnostics { get; set; } =
            float.NaN;
        internal static bool SuppressLightViewForDiagnostics { get; set; }
        private RadialBrgRuntimeMaterialCache m_RuntimeMaterialCache;
        private RadialBrgLightmapMaterialCache m_LightmapMaterialCache;
        /// <summary>membership構築で実際に姿勢を解決した回数。通常の姿勢更新とは別の診断です。</summary>
        internal int BuildPoseResolutionCount { get; private set; }
        /// <summary>構築中に実際にmanifestを照合した回数。共有材質の重複処理を診断します。</summary>
        internal int BuildManifestResolutionCount { get; private set; }
        /// <summary>構築対象としてRendererのMesh・材質・BatchKeyを評価した累計件数です。</summary>
        internal int BuildRendererEvaluationCount { get; private set; }

        /// <summary>ロード済み通常Sceneだけを登録時に走査します。</summary>
        private static void CollectSceneRenderers(List<MeshRenderer> destination)
        {
            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded || IsPreviewScene(scene)) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (IsEligible(renderer)) destination.Add(renderer);
                    }
                }
            }
        }

        /// <summary>Authoringデータを検証し、ListをBatchKey順へ平坦化できるrecordへ変換します。</summary>
        private RadialSceneBatchInitializationResult TryBuildRecords(
            List<MeshRenderer> renderers,
            RadialBrgMaterialManifest manifest,
            List<InstanceBuildRecord> instances,
            List<DrawReferenceBuildRecord> references,
            out string reason,
            bool preserveResidentPoses = false,
            IReadOnlyList<RadialSceneResidentHandle> replacementHandles = null)
        {
            using var profile = s_BuildRecordsMarker.Auto();
            reason = string.Empty;
            HashSet<MeshRenderer> seen = m_BuildRendererSeen;
            seen.Clear();
            // 月面LODなど同じ材質を共有する多数のRendererで、構築1回の中だけ照合を共有します。
            // Renderer固有の正本選択・動的材質生成はこの辞書へ入れず、次の構築へ持ち越しません。
            Dictionary<Material, Material> manifestMaterials =
                m_BuildManifestMaterials;
            manifestMaterials.Clear();
            Dictionary<Material, Material> runtimeMaterials = m_BuildRuntimeMaterials;
            runtimeMaterials.Clear();
            List<Material> materials = m_BuildMaterials;
            materials.Clear();
            List<Material> sidecars = m_BuildSidecars;
            sidecars.Clear();
            bool playRules = RadialSceneBatchRendererService.UsesPlayRules;
            foreach (MeshRenderer renderer in renderers)
            {
                if (!IsEligible(renderer) || !seen.Add(renderer)) continue;
                BuildRendererEvaluationCount++;
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                // TMP等は有効化前にMeshRendererだけを持ち、Meshを遅延生成します。
                // 描画物が存在しない段階では所有権を取得せず、次回再構築で再評価します。
                if (mesh == null)
                {
                    continue;
                }
                int submeshCount = mesh.subMeshCount;
                if (submeshCount <= 0)
                {
                    continue;
                }
                // Rendererごとの配列確保を避けます。内容は毎回取り直し、前のRendererを混ぜません。
                materials.Clear();
                renderer.GetSharedMaterials(materials);
                sidecars.Clear();
                if (materials.Count == 0)
                {
                    reason = OmniL10n.Tr(
                        "{0}: Material is missing for a drawable Mesh.", renderer.name);
                    return RadialSceneBatchInitializationResult.Failed;
                }

                // 通常描画の判定は、MPB検証・resident取得より先に全slotへ適用します。
                bool direct;
                string directReason = null;
                using (s_BuildDirectMarker.Auto())
                {
                    direct = manifest != null && manifest.TryGetDirectDrawReason(renderer, materials, out directReason);
                }
                if (direct)
                {
                    if (!string.IsNullOrEmpty(directReason))
                        RadialSceneBatchRendererExclusion.LogNativeExclusionOnce(renderer, directReason);
                    continue;
                }

                int firstSubmesh = renderer.subMeshStartIndex;
                bool staticBatch = renderer.isPartOfStaticBatch;
                if (staticBatch)
                {
#if UNITY_EDITOR
                    submeshCount = RadialBrgSceneManifest.ReadNativeStaticBatchSubmeshCount(renderer);
#else
                    submeshCount = RadialSceneBatchRendererService.GetStaticBatchSubmeshCount(
                        renderer, mesh, firstSubmesh);
#endif
                }
                if (firstSubmesh < 0 || submeshCount <= 0 || submeshCount > mesh.subMeshCount - firstSubmesh)
                {
                    RadialSceneBatchRendererExclusion.LogNativeExclusionOnce(renderer,
                        "the native submesh range could not be verified");
                    continue;
                }

                // Unityと同じく、Materialの無いSubmeshは描きません。静的バッチでは材料スロットが変わっても、
                // 隣のRendererの範囲へ進めません。
                int drawCount = staticBatch ? materials.Count : Math.Min(submeshCount, materials.Count);

                // Omni自身が配ったRadial MPBは所有移管時に外すため許可します。
                bool explicitlyRegistered = RadialBatchRendererRegistry.TryGetValues(renderer, out _);
                if (materials.Count > drawCount && !explicitlyRegistered)
                {
                    // UnityはSubmeshより多いMaterialを最後のSubmeshへ重ねて描きます。BRGはSubmeshの数だけ描くので、
                    // そのRendererを通常の描画へ残します。同じMeshを使うRendererが多くても、知らせるのは1回です。
                    RadialSceneBatchRendererExclusion.LogNativeExclusionOnce(renderer,
                        "has more Materials than Submeshes (batched rendering draws one Material per Submesh)", mesh);
                    continue;
                }

                if (RadialSceneBatchRendererExclusion.HasExternalPropertyBlock(renderer))
                {
                    reason = OmniL10n.Tr(
                        "{0}: external MaterialPropertyBlock requires IRadialBatchInstanceDataProvider.",
                        renderer.name) + FormatRendererFailureIdentity(renderer);
                    return RadialSceneBatchInitializationResult.Failed;
                }

                bool materialUnprepared = false;
                using (s_BuildMaterialsMarker.Auto())
                {
                    for (int draw = 0; draw < drawCount; draw++)
                    {
                        Material source = materials[draw];
                        Material sidecar = null;
                        bool replaced = source != null && RadialBrgRuntimeMaterialCache.HasReplacedShader(source);
                        bool resolved = source != null && !replaced &&
                            TryResolveBuildManifestMaterial(manifest, manifestMaterials, source, out sidecar);
                        Material authoring = null;
                        // Omniの複製は元MaterialのShaderに追従するので、元MaterialのShaderが替わった場合も除きます。
                        bool hasAuthoring = !resolved && !replaced &&
                            RadialGlobalRenderSystem.TryGetRuntimeOriginalMaterial(
                                renderer, draw, out authoring) &&
                            !RadialBrgRuntimeMaterialCache.HasReplacedShader(authoring) &&
                            // 実行中に別のShaderのMaterialへ替えていたら、前のMaterialでは描きません。
                            (!playRules || source == null || authoring == null || authoring.shader == source.shader);
                        if (!resolved && hasAuthoring)
                        {
                            resolved = TryResolveBuildManifestMaterial(manifest, manifestMaterials, authoring, out sidecar);
                        }
                        bool followsSource = resolved && playRules && !explicitlyRegistered;
                        if (!resolved && explicitlyRegistered)
                        {
                            // 動的textureを保ちつつ、実際のBRG shaderへ複製します。
                            // Source Shaderが既知というだけではSRP/DOTS互換性の証拠になりません。
                            if (runtimeMaterials.TryGetValue(source, out sidecar))
                            {
                                resolved = sidecar != null;
                            }
                            else
                            {
                                this.m_RuntimeMaterialCache ??= CreateRuntimeMaterialCache();
                                resolved = this.m_RuntimeMaterialCache.TryResolve(source, manifest, out sidecar);
                                runtimeMaterials.Add(source, resolved ? sidecar : null);
                            }
                        }

                        if (!resolved && playRules && !explicitlyRegistered)
                        {
                            // 実行中に作ったMaterialにはBRG用のMaterialがありません。そのRendererだけを通常の描画へ残します。
                            RadialSceneBatchRendererExclusion.LogUnpreparedMaterialOnce(renderer, source);
                            materialUnprepared = true;
                            break;
                        }

                        if (!resolved)
                        {
                            reason = OmniL10n.Tr(
                                "{0}: BRG sidecar is missing for submesh {1}; material={2}, " +
                                "shader={3}, registered={4}, authoringFound={5}, authoring={6}.",
                                renderer.name,
                                firstSubmesh + Math.Min(draw, submeshCount - 1),
                                source?.name ?? "<null>",
                                source?.shader?.name ?? "<null>",
                                explicitlyRegistered,
                                hasAuthoring,
                                authoring?.name ?? "<null>") +
                                FormatRendererFailureIdentity(renderer) +
                                OmniL10n.Tr(
                                    " Hint: a Material created at run time (new Material) or taken from a Prefab that no build Scene references has no BRG sidecar. " +
                                    "Add the RadialSceneBatchRendererExclusion component to this renderer to keep it on the regular path, " +
                                    "or assign a persistent Material asset that a build Scene references.");
                            return RadialSceneBatchInitializationResult.Failed;
                        }

                        if (followsSource)
                        {
                            // 実行中は、元Materialの値の変更を複製へ写します。資産のBRG用Materialは書き換えません。
                            this.m_RuntimeMaterialCache ??= CreateRuntimeMaterialCache();
                            sidecar = this.m_RuntimeMaterialCache.ResolveShared(source != null ? source : authoring, sidecar);
                        }

                        if (renderer.lightmapIndex >= 0 && renderer.lightmapIndex < 65534)
                        {
                            m_LightmapMaterialCache ??= CreateLightmapMaterialCache();
                            if (!m_LightmapMaterialCache.TryResolve(
                                    sidecar,
                                    renderer.lightmapIndex,
                                    out sidecar,
                                    out string lightmapReason))
                            {
                                reason = OmniL10n.Tr(
                                    "{0}: Scene BRG lightmap material preparation failed: {1}",
                                    renderer.name,
                                    lightmapReason) + FormatRendererFailureIdentity(renderer);
                                return RadialSceneBatchInitializationResult.Failed;
                            }
                        }
                        if (!sidecar.enableInstancing)
                        {
                            reason = OmniL10n.Tr(
                                "{0}: sidecar instancing is disabled ({1}).", renderer.name, sidecar.name);
                            return RadialSceneBatchInitializationResult.Failed;
                        }

                        sidecars.Add(sidecar);
                    }
                }

                if (materialUnprepared)
                {
                    continue;
                }

                ulong rendererEntityId =
                    EntityId.ToULong(renderer.GetEntityId());
                RadialSceneResidentHandle residentHandle =
                    replacementHandles != null &&
                    instances.Count < replacementHandles.Count
                        ? m_ResidentStateIndex.AcquireReplacement(
                            replacementHandles[instances.Count],
                            rendererEntityId)
                        : m_ResidentStateIndex.Acquire(rendererEntityId);
                int residentIndex = residentHandle.Slot;
                bool knownResident = preserveResidentPoses &&
                    residentIndex < m_RendererByResident.Length &&
                    ReferenceEquals(m_RendererByResident[residentIndex], renderer);
                bool poseResolved;
                Omni.Logical.RenderPose pose;
                bool cameraFacingLabel;
                if (knownResident)
                {
                    // membership差分は既存residentの姿勢へ書き戻しません。
                    // 同フレームの姿勢変更は、この後のUpdateResidentDataが依存通知から反映します。
                    pose = m_LogicalPoseByResident[residentIndex];
                    cameraFacingLabel = m_UseRigidAnchor[residentIndex] == 2f;
                    poseResolved = true;
                }
                else
                {
                    BuildPoseResolutionCount++;
                    using (s_BuildPoseMarker.Auto())
                    {
                        poseResolved = TryResolveResidentPose(renderer, out pose, out cameraFacingLabel);
                    }
                }
                bool precise = poseResolved && pose.PrecisionGuaranteed;
                bool usesRadialPose = precise || cameraFacingLabel;
                if (cameraFacingLabel && !poseResolved)
                {
                    reason = OmniL10n.Tr(
                        "{0}: camera-facing label anchor pose cannot be encoded precisely " +
                        "(resolved={1}, precision={2}, parent={3}, scene={4}).",
                        GetHierarchyPath(renderer.transform),
                        poseResolved,
                        pose.PrecisionGuaranteed,
                        GetHierarchyPath(renderer.transform.parent),
                        renderer.gameObject.scene.path);
                    return RadialSceneBatchInitializationResult.Failed;
                }
                Omni.Rendering.Radial.DrawTransform radialTransform = default;
                if (!knownResident && usesRadialPose && !Omni.Rendering.Radial.DrawTransform.TryCreate(
                        Omni.Logical.Position3.Zero, in pose, out radialTransform))
                {
                    reason = OmniL10n.Tr(
                        "{0}: LogicalTransform cannot be encoded for BRG.", renderer.name);
                    return RadialSceneBatchInitializationResult.Failed;
                }

                bool flipWinding = HasNegativeScaleDeterminant(renderer, usesRadialPose, in pose);
                instances.Add(new InstanceBuildRecord(
                    renderer, mesh, residentHandle, precise, cameraFacingLabel,
                    flipWinding, in pose,
                    in radialTransform));
                for (int draw = 0; draw < drawCount; draw++)
                {
                    Material sidecar = sidecars[draw];
                    int submesh = firstSubmesh + Math.Min(draw, submeshCount - 1);
                    bool transparent = sidecar.renderQueue >= (int)RenderQueue.Transparent;
                    var key = new RadialSceneBatchKey(
                        EntityIdHash(mesh), EntityIdHash(sidecar), submesh,
                        sidecar.renderQueue, renderer.gameObject.layer,
                        renderer.renderingLayerMask, renderer.lightmapIndex,
                        renderer.shadowCastingMode, renderer.receiveShadows,
                        renderer.staticShadowCaster, renderer.motionVectorGenerationMode,
                        renderer.rendererPriority, transparent,
                        (int)renderer.lightProbeUsage, (int)renderer.reflectionProbeUsage,
                        GetSceneCullingMask(renderer),
                        flipWinding);
                    references.Add(new DrawReferenceBuildRecord(
                        in key, residentIndex, mesh, sidecar));
                }
            }

            if (instances.Count != 0)
            {
                return RadialSceneBatchInitializationResult.Ready;
            }

            // 空SceneやTMPのMesh生成前は構成不備ではありません。Backendを作らず、
            // Hierarchy・Scene・Registryの次回変更通知まで通常Renderer経路で待機します。
            reason = string.Empty;
            return RadialSceneBatchInitializationResult.Empty;
        }

        /// <summary>1回の同期構築中だけ、同じ正本材質の成功/失敗結果を再利用します。</summary>
        private bool TryResolveBuildManifestMaterial(RadialBrgMaterialManifest manifest,
            Dictionary<Material, Material> resolvedMaterials, Material source, out Material sidecar)
        {
            if (resolvedMaterials.TryGetValue(source, out sidecar))
            {
                return sidecar != null;
            }
            BuildManifestResolutionCount++;
            bool resolved = manifest.TryResolve(source, out sidecar, out _);
            resolvedMaterials.Add(source, sidecar);
            return resolved;
        }

        /// <summary>Renderer単位のSoA配列とTransformAccessArrayを一度だけ確保します。</summary>
        private void AllocateResidentData(
            List<InstanceBuildRecord> instances,
            List<DrawReferenceBuildRecord> references)
        {
            int capacity = m_ResidentStateIndex.RequiredGpuCapacity;
            m_ResidentCount = instances.Count;
            m_Layout = RadialSceneBatchGpuLayout.Create(capacity);
            if (!m_Layout.Validate(out string reason)) throw new InvalidOperationException(reason);

            // 最初のLOD差分中に大容量backing arrayを拡張しないよう、初期構築時に
            // page上限と現在のdraw reference数から一度だけ予約します。
            int referenceCapacity = Math.Max(
                references.Count + 64,
                checked(capacity * 2));
            m_KnownPatchRemovalEntityIds.EnsureCapacity(capacity);
            m_KnownPatchRemovalSlots.EnsureCapacity(capacity);
            m_KnownPatchRemovals.Capacity = Math.Max(
                m_KnownPatchRemovals.Capacity,
                capacity);
            m_KnownPatchAdditionEntityIds.EnsureCapacity(capacity);
            m_KnownPatchAdditionCandidates.Capacity = Math.Max(
                m_KnownPatchAdditionCandidates.Capacity,
                capacity);
            m_KnownPatchRebindEntityIds.EnsureCapacity(capacity);
            m_KnownPatchRebindSlots.EnsureCapacity(capacity);
            m_KnownPatchRebindCandidates.Capacity = Math.Max(
                m_KnownPatchRebindCandidates.Capacity,
                capacity);
            m_KnownPatchInstances.Capacity = Math.Max(
                m_KnownPatchInstances.Capacity,
                capacity);
            m_KnownPatchRebindInstances.Capacity = Math.Max(
                m_KnownPatchRebindInstances.Capacity,
                capacity);
            m_KnownPatchReferences.Capacity = Math.Max(
                m_KnownPatchReferences.Capacity,
                referenceCapacity);
            m_KnownPatchAddedSlots.Capacity = Math.Max(
                m_KnownPatchAddedSlots.Capacity,
                capacity);
            m_BuildRendererSeen.EnsureCapacity(capacity);
            m_BuildManifestMaterials.EnsureCapacity(capacity);
            m_BatchBuildScratch.Capacity = Math.Max(
                m_BatchBuildScratch.Capacity,
                referenceCapacity);
            m_BatchInstanceIdBuildScratch.Capacity = Math.Max(
                m_BatchInstanceIdBuildScratch.Capacity,
                referenceCapacity);
            m_PruneUsedMeshes.EnsureCapacity(referenceCapacity);
            m_PruneUsedMaterials.EnsureCapacity(referenceCapacity);
            m_PruneUnusedMeshes.Capacity = Math.Max(
                m_PruneUnusedMeshes.Capacity,
                referenceCapacity);
            m_PruneUnusedMaterials.Capacity = Math.Max(
                m_PruneUnusedMaterials.Capacity,
                referenceCapacity);
            m_EmptyDependencyScratch.Capacity = Math.Max(
                m_EmptyDependencyScratch.Capacity,
                capacity);
            m_DrawReferences.Capacity = Math.Max(
                m_DrawReferences.Capacity,
                referenceCapacity);

            m_ObjectToWorld = NewArray<RadialPackedMatrix>(capacity);
            m_WorldToObject = NewArray<RadialPackedMatrix>(capacity);
            m_PreviousObjectToWorld = NewArray<RadialPackedMatrix>(capacity);
            m_PreviousWorldToObject = NewArray<RadialPackedMatrix>(capacity);
            m_LightmapScaleOffset = NewArray<Vector4>(capacity);
            m_SphericalHarmonics = NewArray<SHCoefficients>(capacity);
            m_UseRadialTransform = NewArray<float>(capacity);
            m_RadialTransformRelative = NewArray<Vector4>(capacity);
            m_RadialTransformExponents = NewArray<Vector4>(capacity);
            int cameraRelativeCapacity = checked(
                capacity * RadialSceneBatchGpuLayout.CameraPacketCapacity);
            m_CameraRelativeTransformRelative =
                NewArray<Vector4>(cameraRelativeCapacity);
            m_CameraRelativeTransformExponents =
                NewArray<Vector4>(cameraRelativeCapacity);
            m_CameraRelativeFacePlaneEyeHigh =
                NewArray<Vector4>(cameraRelativeCapacity);
            m_CameraRelativeFacePlaneEyeLow =
                NewArray<Vector4>(cameraRelativeCapacity);
            m_RadialBasisRow0 = NewArray<Vector4>(capacity);
            m_RadialBasisRow1 = NewArray<Vector4>(capacity);
            m_RadialBasisRow2 = NewArray<Vector4>(capacity);
            m_RadialNormalRow0 = NewArray<Vector4>(capacity);
            m_RadialNormalRow1 = NewArray<Vector4>(capacity);
            m_RadialNormalRow2 = NewArray<Vector4>(capacity);
            m_UseRigidAnchor = NewArray<float>(capacity);
            m_LabelVisible = NewArray<float>(capacity);
            m_LocalBoundsCenter = NewArray<Vector3>(capacity);
            m_LocalBoundsExtents = NewArray<Vector3>(capacity);
            m_Instances = NewArray<SceneInstanceData>(capacity);
            m_StaticBatchResidents = new NativeParallelHashSet<int>(capacity, Allocator.Persistent);
            m_TransformChanged = NewArray<int>(1);
            m_TransformChangedResidents = NewArray<byte>(capacity);
            // TransformAccessArrayはlive件数、対応表はGPU page容量で保持します。
            // Patch時にNativeArrayを再確保せず、先頭Transforms.length件だけを使用します。
            m_TransformResidentIndices = NewArray<int>(capacity);
            m_DirtyResidents = new HashSet<int>(instances.Count);
            m_DirtyResidentScratch.Capacity = Math.Max(
                m_DirtyResidentScratch.Capacity,
                instances.Count);
            m_TransformUploadResidentScratch.Capacity = Math.Max(
                m_TransformUploadResidentScratch.Capacity,
                instances.Count);
            m_RadialUploadResidentScratch.Capacity = Math.Max(
                m_RadialUploadResidentScratch.Capacity,
                instances.Count);
            m_UploadResidentScratch.Capacity = Math.Max(
                m_UploadResidentScratch.Capacity,
                instances.Count);
            m_BasisUploadResidentScratch.Capacity = Math.Max(
                m_BasisUploadResidentScratch.Capacity,
                instances.Count);
            m_CameraRelativeUploadResidentScratch.Capacity = Math.Max(
                m_CameraRelativeUploadResidentScratch.Capacity,
                instances.Count);
            ResetResidentRenderers(new MeshRenderer[capacity]);
            m_MeshByResident = new Mesh[capacity];
            m_PreciseRendererByResident = new MeshRenderer[capacity];
            m_LogicalPoseByResident = NewArray<Omni.Logical.RenderPose>(capacity);
            m_FacePlaneBasisByResident =
                NewArray<Omni.Rendering.Radial.FacePlaneEyeObject.PreparedBasis>(capacity);
            m_CameraRelativeJobResidents = NewArray<int>(capacity);
            m_CameraRelativeJobStatuses = NewArray<byte>(capacity);
            m_VisibilityRelayByResident =
                new RadialSceneBatchVisibilityRelay[capacity];
            m_TransformIndexByResident = new int[capacity];
            Array.Fill(m_TransformIndexByResident, -1);

            var transforms = new Transform[instances.Count];
            for (int index = 0; index < instances.Count; index++)
            {
                InstanceBuildRecord source = instances[index];
                int resident = source.ResidentIndex;
                transforms[index] = source.Renderer.transform;
                m_TransformResidentIndices[index] = resident;
                m_TransformIndexByResident[resident] = index;
                SetResidentRenderer(resident, source.Renderer);
                m_MeshByResident[resident] = source.Mesh;
                Matrix4x4 objectToWorld = source.Renderer.localToWorldMatrix;
                Matrix4x4 worldToObject = objectToWorld.inverse;
                m_ObjectToWorld[resident] = RadialPackedMatrix.FromMatrix(in objectToWorld);
                m_WorldToObject[resident] = RadialPackedMatrix.FromMatrix(in worldToObject);
                m_PreviousObjectToWorld[resident] = m_ObjectToWorld[resident];
                m_PreviousWorldToObject[resident] = m_WorldToObject[resident];
                m_LightmapScaleOffset[resident] = source.Renderer.lightmapScaleOffset;
                m_SphericalHarmonics[resident] =
                    ComputeResidentSHCoefficients(source.Renderer, in objectToWorld);
                m_UseRadialTransform[resident] = source.UsesRadialPose ? 1f : -1f;
                m_UseRigidAnchor[resident] =
                    source.CameraFacingLabel
                        ? 2f
                        : RadialGlobalRenderSystem.IsRigidAnchorWarp(source.Renderer) ? 1f : 0f;
                m_LabelVisible[resident] = 1f;
                Bounds localBounds = CreateResidentLocalBounds(in source);
                m_LocalBoundsCenter[resident] = localBounds.center;
                m_LocalBoundsExtents[resident] = localBounds.extents;
                if (source.Renderer.isPartOfStaticBatch)
                {
                    m_StaticBatchResidents.Add(resident);
                }
                m_Instances[resident] = CreateInstanceData(
                    source.Renderer, localBounds, objectToWorld, source.FlipWinding);
                if (source.UsesRadialPose)
                {
                    WriteRadialTransform(resident, in source.RadialTransform);
                    WriteCameraRelativeTransform(
                        0,
                        resident,
                        in source.RadialTransform);
                    m_LogicalPoseByResident[resident] = source.LogicalPose;
                    AddResidentEntry(new Resident(
                        source.ResidentHandle,
                        source.Renderer));
                    m_PreciseRendererByResident[resident] = source.Renderer;
                    if (source.Precise)
                    {
                        RegisterDependencies(
                            source.Renderer.transform,
                            source.ResidentHandle);
                    }
                }
            }

            m_Transforms = new TransformAccessArray(transforms);
            m_LogicalPoseVersion = 1;
        }

        /// <summary>
        /// Rendererの描画姿勢へ寄与するLogicalTransformだけを登録時に依存表へ格納します。
        /// 毎フレームHierarchyを探索せず、変更通知から影響residentへ直接到達するための表です。
        /// </summary>
        private void RegisterDependencies(
            Transform target,
            RadialSceneResidentHandle residentHandle)
        {
            Omni.Logical.Transform owner = null;
            for (Transform current = target; current != null; current = current.parent)
            {
                if (current.TryGetComponent(out owner))
                {
                    break;
                }
            }

            if (owner == null)
            {
                throw new InvalidOperationException(
                    $"{GetHierarchyPath(target)} was classified as Logical without an owner.");
            }

            for (Omni.Logical.Transform dependency = owner;
                 dependency != null;
                 dependency = dependency.transform.parent != null
                     ? dependency.transform.parent.GetComponent<Omni.Logical.Transform>()
                     : null)
            {
                ulong dependencyEntityId =
                    EntityId.ToULong(dependency.GetEntityId());
                if (!m_Dependents.TryGetValue(
                        dependencyEntityId,
                        out List<RadialSceneResidentHandle> residents))
                {
                    residents = new List<RadialSceneResidentHandle>();
                    m_Dependents.Add(dependencyEntityId, residents);
                }

                residents.Add(residentHandle);
                if (!m_DependencyKeysByResident.TryGetValue(residentHandle, out List<ulong> keys))
                {
                    keys = m_DependencyKeyListPool.Count > 0 ? m_DependencyKeyListPool.Pop() : new List<ulong>();
                    m_DependencyKeysByResident.Add(residentHandle, keys);
                }

                keys.Add(dependencyEntityId);
            }
        }

        private void AddResidentEntry(Resident resident)
        {
            m_ResidentListIndex[resident.Handle] = m_Residents.Count;
            m_Residents.Add(resident);
        }

        /// <summary>Mesh/Materialを登録し、BatchKeyごとの連続Native範囲を確定します。</summary>
        private void CreateBatchRendererGroup(List<DrawReferenceBuildRecord> references)
        {
            m_Group = new BatchRendererGroup(new BatchRendererGroupCreateInfo
            {
                cullingCallback = OnPerformCulling,
                userContext = IntPtr.Zero
            });
            m_Group.SetEnabledViewTypes(SuppressLightViewForDiagnostics
                ? new[]
                {
                    BatchCullingViewType.Camera,
                    BatchCullingViewType.Picking,
                    BatchCullingViewType.SelectionOutline,
                    BatchCullingViewType.Filtering
                }
                : new[]
                {
                    BatchCullingViewType.Camera,
                    BatchCullingViewType.Light,
                    BatchCullingViewType.Picking,
                    BatchCullingViewType.SelectionOutline,
                    BatchCullingViewType.Filtering
                });
            m_Group.SetGlobalBounds(ResolveGlobalCullingProxyBounds(
                Vector3.zero,
                MinimumGlobalCullingProxyExtent));
            EnsureBatchResources(references);

            BuildBatchArrays(references);
            m_Buffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Raw,
                m_Layout.TotalByteCount / sizeof(uint), sizeof(uint));
            m_CameraPacketUpload = new NativeArray<Vector4>(
                RadialSceneBatchGpuLayout.CameraPacketVectorCount,
                Allocator.Persistent,
                NativeArrayOptions.UninitializedMemory);
            m_CameraBatchIds = new BatchID[
                RadialSceneBatchGpuLayout.CameraPacketCapacity];
            var metadata = new NativeArray<MetadataValue>(
                RadialSceneBatchGpuLayout.MetadataCount, Allocator.Temp);
            try
            {
                m_Layout.WriteMetadata(metadata, cameraPacketSlot: 0);
                m_BatchId = m_Group.AddBatch(metadata, m_Buffer.bufferHandle);
            }
            finally
            {
                metadata.Dispose();
            }

            if (m_BatchId == BatchID.Null)
                throw new InvalidOperationException("BatchRendererGroup returned BatchID.Null.");

            m_CameraBatchIds[0] = m_BatchId;
        }

        /// <summary>
        /// Camera依存のRadial頂点変形を持つBRGをUnityのgroup-level cullingへ残すための
        /// 有限proxy Boundsです。宇宙全体を包むBoundsはDirectional Shadowのcaster範囲を
        /// 破壊するため使いません。実instanceの可視性はculling callback内で判定します。
        /// </summary>
        internal static Bounds ResolveGlobalCullingProxyBounds(
            Vector3 cameraPosition,
            float nearClipPlane)
        {
            Vector3 center = float.IsFinite(cameraPosition.x) &&
                float.IsFinite(cameraPosition.y) &&
                float.IsFinite(cameraPosition.z)
                    ? cameraPosition
                    : Vector3.zero;
            float diagnosticExtent = GlobalCullingProxyExtentOverrideForDiagnostics;
            float extent = float.IsFinite(diagnosticExtent) && diagnosticExtent > 0.0f
                ? diagnosticExtent
                : float.IsFinite(nearClipPlane) && nearClipPlane > 0.0f
                    ? Mathf.Max(MinimumGlobalCullingProxyExtent, nearClipPlane * 2.0f)
                    : MinimumGlobalCullingProxyExtent;
            return new Bounds(center, Vector3.one * (extent * 2.0f));
        }

        /// <summary>
        /// camera packet slotを参照するBatchIDを作ります。Metadataはbufferの固定領域を
        /// 参照するため、同じResident dataを共有したままCameraだけを分離できます。
        /// </summary>
        private BatchID CreateCameraBatch(int cameraPacketSlot)
        {
            var metadata = new NativeArray<MetadataValue>(
                RadialSceneBatchGpuLayout.MetadataCount,
                Allocator.Temp);
            try
            {
                m_Layout.WriteMetadata(metadata, cameraPacketSlot);
                return m_Group.AddBatch(metadata, m_Buffer.bufferHandle);
            }
            finally
            {
                metadata.Dispose();
            }
        }

        // CreateBatchArraysが同じキーの範囲を実Mesh/Materialごとに分けるときの作業領域です。
        private readonly List<bool> m_BatchRunConsumedScratch = new();

        private void BuildBatchArrays(List<DrawReferenceBuildRecord> references)
        {
            CreateBatchArrays(
                references,
                out NativeArray<SceneBatchData> batches,
                out NativeArray<int> instanceIds);
            m_Batches = batches;
            m_BatchInstanceIds = instanceIds;
        }

#if UNITY_EDITOR
        private readonly HashSet<Shader> m_PreparedBrgShaders = new();
        private static readonly ShaderTagId s_LightModeTagId = new("LightMode");
        private static readonly ShaderTagId s_AlwaysTagId = new("Always");
        private static readonly ShaderTagId s_DefaultUnlitTagId = new("SRPDefaultUnlit");

        // Unity が専用の種類を割り当てる印です。URP の描画の Pass ではないため、準備の対象にしません。
        private static readonly HashSet<ShaderTagId> s_BuiltInLightModes = new()
        {
            new("ForwardBase"), new("ForwardAdd"), new("Deferred"), new("ShadowCaster"),
            new("MotionVectors"), new("Meta"), new("Vertex"), new("VertexLM"), new("VertexLMRGBM"),
            new("PrepassBase"), new("PrepassFinal"),
        };

        /// <summary>
        /// 初回の描画の前に準備する Pass の種類を、実際にある Pass から選びます。
        /// 無い種類を <see cref="ShaderVariantCollection.ShaderVariant"/> へ渡すと例外になり、Scene 全体の BRG が止まります。
        /// </summary>
        /// <remarks>
        /// Unity が返す印の名前は、シェーダーに書いた大文字と小文字のままとは限りません。文字列でなく番号で比べます。
        /// </remarks>
        /// <returns>準備できる種類があれば true です。影だけを描くシェーダーなど、準備の対象が無ければ false です。</returns>
        internal static bool TryGetWarmUpPassType(Shader shader, out PassType passType)
        {
            bool hasUntagged = false;
            bool hasDefaultUnlit = false;
            for (int pass = 0; pass < shader.passCount; pass++)
            {
                ShaderTagId lightMode = shader.FindPassTagValue(pass, s_LightModeTagId);
                if (lightMode == ShaderTagId.none || lightMode == s_AlwaysTagId)
                {
                    hasUntagged = true;
                }
                else if (lightMode == s_DefaultUnlitTagId)
                {
                    hasDefaultUnlit = true;
                }
                else if (!s_BuiltInLightModes.Contains(lightMode))
                {
                    passType = PassType.ScriptableRenderPipeline;
                    return true;
                }
            }

            passType = hasUntagged ? PassType.Normal : PassType.ScriptableRenderPipelineDefaultUnlit;
            return hasUntagged || hasDefaultUnlit;
        }

        // Editor の D3D12 と Vulkan で生成 BRG shader の初回に色と深度の欠落を確認。
        // カメラ描画や材質ごとに繰り返さず、登録時に共通の DOTS variant を準備する。
        private void PrepareBrgShader(Shader shader)
        {
            if (!NeedsBrgPreparation(shader) || m_PreparedBrgShaders.Contains(shader))
                return;

            if (!TryGetWarmUpPassType(shader, out PassType passType))
            {
                m_PreparedBrgShaders.Add(shader);
                return;
            }

            var variants = new ShaderVariantCollection();
            try
            {
                variants.Add(new ShaderVariantCollection.ShaderVariant(
                    shader, passType, "DOTS_INSTANCING_ON"));
                WarmUpBrgVariants(variants);
                m_PreparedBrgShaders.Add(shader);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(variants);
            }
        }

        private static bool NeedsBrgPreparation(Shader shader) =>
            SystemInfo.graphicsDeviceType is GraphicsDeviceType.Direct3D12 or GraphicsDeviceType.Vulkan &&
            shader.name.StartsWith("Omni/Generated/BRG/", StringComparison.Ordinal) &&
            shader.keywordSpace.FindKeyword("DOTS_INSTANCING_ON").isValid;

        private static void WarmUpBrgVariants(ShaderVariantCollection variants)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan)
            {
                var previous = RenderTexture.active;
                var target = RenderTexture.GetTemporary(1, 1, 24, RenderTextureFormat.ARGB32);
                try
                {
                    RenderTexture.active = target;
                    variants.WarmUp();
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(target);
                }
            }
            else
                variants.WarmUp();
        }

        /// <summary>準備したBRG用Materialの、その時の値とキーワードの印です。</summary>
        private readonly Dictionary<Material, (int Crc, ulong Keywords)> m_PreparedBrgMaterials = new();
        private readonly Dictionary<Shader, LocalKeyword[]> m_BrgShaderKeywords = new();
        private readonly HashSet<string> m_PreparedBrgVariants = new(StringComparer.Ordinal);
        private static readonly ProfilerMarker s_PrepareBrgMaterialMarker = new("Omni.BRG.PrepareMaterial");

        /// <summary>
        /// Materialが実際に使うキーワードの組み合わせを、描く前に準備します。EditorのD3D12では、組み合わせを
        /// 初めて使う1枚で、法線・発光・遮蔽・Lightmapなどの効果が欠けます。共通のvariantの準備では防げません。
        /// </summary>
        private void PrepareBrgMaterial(Material material)
        {
            PrepareBrgShader(material.shader);
            if (!NeedsBrgPreparation(material.shader))
                return;

            using var profile = s_PrepareBrgMaterialMarker.Auto();
            m_PreparedBrgMaterials[material] = (material.ComputeCRC(), ReadBrgKeywords(material));
            var variants = new ShaderVariantCollection();
            try
            {
                AddBrgVariants(material, Shader.enabledGlobalKeywords, m_PreparedBrgVariants, variants);
                if (variants.variantCount > 0)
                    WarmUpBrgVariants(variants);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(variants);
            }
        }

        /// <summary>
        /// 登録ずみのMaterialへ値を写した後に呼びます。毎フレーム色だけが変わるMaterialでは準備を繰り返さず、
        /// キーワードが変わった時だけ準備します。
        /// </summary>
        private void PrepareChangedBrgMaterial(Material material)
        {
            if (!m_PreparedBrgMaterials.TryGetValue(material, out (int Crc, ulong Keywords) prepared))
                return;

            int crc = material.ComputeCRC();
            if (crc == prepared.Crc)
                return;

            ulong keywords = ReadBrgKeywords(material);
            if (keywords == prepared.Keywords)
                m_PreparedBrgMaterials[material] = (crc, keywords);
            else
                PrepareBrgMaterial(material);
        }

        /// <summary>有効なキーワードの印を、配列を確保せずに作ります。</summary>
        private ulong ReadBrgKeywords(Material material)
        {
            Shader shader = material.shader;
            if (!m_BrgShaderKeywords.TryGetValue(shader, out LocalKeyword[] keywords))
            {
                keywords = shader.keywordSpace.keywords;
                m_BrgShaderKeywords.Add(shader, keywords);
            }

            ulong hash = 14695981039346656037UL;
            for (int index = 0; index < keywords.Length; index++)
            {
                if (material.IsKeywordEnabled(keywords[index]))
                    hash = unchecked((hash ^ (uint)index) * 1099511628211UL);
            }

            return hash;
        }

        /// <summary>
        /// 描画のPassごとに、Materialと全体のキーワードのうち、そのPassが受け取る組み合わせを加えます。
        /// <paramref name="prepared"/>にある組み合わせは加えません。
        /// </summary>
        internal static void AddBrgVariants(
            Material material,
            GlobalKeyword[] globalKeywords,
            HashSet<string> prepared,
            ShaderVariantCollection variants)
        {
            Shader shader = material.shader;
            ShaderData data = ShaderUtil.GetShaderData(shader);
            int subshader = data.ActiveSubshaderIndex;
            if (subshader < 0)
                return;

            var enabled = new HashSet<string>(material.shaderKeywords, StringComparer.Ordinal);
            foreach (GlobalKeyword keyword in globalKeywords)
                enabled.Add(keyword.name);

            var keys = new List<string>();
            int passCount = Math.Min(shader.passCount, data.ActiveSubshader.PassCount);
            for (int pass = 0; pass < passCount; pass++)
            {
                ShaderTagId lightMode = shader.FindPassTagValue(pass, s_LightModeTagId);
                if (s_BuiltInLightModes.Contains(lightMode))
                    continue;

                PassType passType =
                    lightMode == ShaderTagId.none || lightMode == s_AlwaysTagId ? PassType.Normal :
                    lightMode == s_DefaultUnlitTagId ? PassType.ScriptableRenderPipelineDefaultUnlit :
                    PassType.ScriptableRenderPipeline;
                keys.Clear();
                foreach (LocalKeyword keyword in ShaderUtil.GetPassKeywords(
                    shader, new PassIdentifier((uint)subshader, (uint)pass)))
                {
                    if ((enabled.Contains(keyword.name) || keyword.name == "DOTS_INSTANCING_ON") &&
                        !keys.Contains(keyword.name))
                        keys.Add(keyword.name);
                }

                keys.Sort(StringComparer.Ordinal);
                if (!prepared.Add($"{shader.GetEntityId()}/{passType}/{string.Join(" ", keys)}"))
                    continue;

                try
                {
                    variants.Add(new ShaderVariantCollection.ShaderVariant(shader, passType, keys.ToArray()));
                }
                catch (ArgumentException)
                {
                    // シェーダーに無い組み合わせです。Unityは描画の時に近いvariantを選ぶので、準備する物はありません。
                }
            }
        }
#endif

        private RadialBrgRuntimeMaterialCache CreateRuntimeMaterialCache()
        {
            var cache = new RadialBrgRuntimeMaterialCache();
#if UNITY_EDITOR
            cache.ValuesCopied = PrepareChangedBrgMaterial;
#endif
            return cache;
        }

        private RadialBrgLightmapMaterialCache CreateLightmapMaterialCache()
        {
            var cache = new RadialBrgLightmapMaterialCache();
#if UNITY_EDITOR
            cache.ValuesCopied = PrepareChangedBrgMaterial;
#endif
            return cache;
        }

        /// <summary>
        /// 稼働中Patchでも再利用できるよう、Mesh/Material登録だけを独立させます。
        /// 失敗時は呼び出し元がbackend全体をFaultへ遷移させます。
        /// </summary>
        private void EnsureBatchResources(List<DrawReferenceBuildRecord> references)
        {
            foreach (DrawReferenceBuildRecord reference in references)
            {
                if (!m_MeshIds.ContainsKey(reference.Mesh))
                {
                    BatchMeshID meshId = m_Group.RegisterMesh(reference.Mesh);
                    if (meshId == BatchMeshID.Null)
                    {
                        throw new InvalidOperationException(
                            $"BatchRendererGroup rejected Mesh: {reference.Mesh.name}.");
                    }

                    m_MeshIds.Add(reference.Mesh, meshId);
                }

                if (!m_MaterialIds.ContainsKey(reference.Material))
                {
#if UNITY_EDITOR
                    PrepareBrgMaterial(reference.Material);
#endif
                    BatchMaterialID materialId =
                        m_Group.RegisterMaterial(reference.Material);
                    if (materialId == BatchMaterialID.Null)
                    {
                        throw new InvalidOperationException(
                            $"BatchRendererGroup rejected Material: {reference.Material.name}.");
                    }

                    m_MaterialIds.Add(reference.Material, materialId);
                }
            }
        }

        /// <summary>
        /// BatchKey順のmanaged recordから、カリングcallbackが参照するNative snapshotを作ります。
        /// 完成した2配列だけを呼び出し元が一括swapします。
        /// </summary>
        private void CreateBatchArrays(
            List<DrawReferenceBuildRecord> references,
            out NativeArray<SceneBatchData> nativeBatches,
            out NativeArray<int> nativeInstanceIds)
        {
            List<SceneBatchData> batches = m_BatchBuildScratch;
            batches.Clear();
            List<int> instanceIds = m_BatchInstanceIdBuildScratch;
            instanceIds.Clear();
            List<bool> consumed = m_BatchRunConsumedScratch;
            int cursor = 0;
            while (cursor < references.Count)
            {
                // キーのMesh/MaterialはEntityIdを32bitへ畳んだ値なので、別のMesh/Materialが
                // 同じキーになります(LODパッチで684個のMeshが衝突し、351 residentが別Meshで描かれた)。
                // 同じキーの範囲を実際のMesh/Material参照ごとの描画束へ分け、別Meshで描きません。
                int runEnd = cursor + 1;
                while (runEnd < references.Count &&
                    references[runEnd].Key == references[cursor].Key)
                {
                    runEnd++;
                }

                consumed.Clear();
                for (int index = cursor; index < runEnd; index++)
                {
                    consumed.Add(false);
                }

                for (int head = cursor; head < runEnd; head++)
                {
                    if (consumed[head - cursor])
                    {
                        continue;
                    }

                    DrawReferenceBuildRecord first = references[head];
                    int start = instanceIds.Count;
                    for (int index = head; index < runEnd; index++)
                    {
                        DrawReferenceBuildRecord candidate = references[index];
                        if (consumed[index - cursor] ||
                            !ReferenceEquals(candidate.Mesh, first.Mesh) ||
                            !ReferenceEquals(candidate.Material, first.Material))
                        {
                            continue;
                        }

                        consumed[index - cursor] = true;
                        instanceIds.Add(candidate.ResidentIndex);
                    }

                    batches.Add(new SceneBatchData(
                        in first, start, instanceIds.Count - start,
                        m_MeshIds[first.Mesh], m_MaterialIds[first.Material]));
                }

                cursor = runEnd;
            }

            nativeBatches = new NativeArray<SceneBatchData>(
                batches.Count,
                Allocator.Persistent);
            nativeInstanceIds = new NativeArray<int>(
                instanceIds.Count,
                Allocator.Persistent);
            for (int index = 0; index < batches.Count; index++)
            {
                nativeBatches[index] = batches[index];
            }

            for (int index = 0; index < instanceIds.Count; index++)
            {
                nativeInstanceIds[index] = instanceIds[index];
            }
        }

        /// <summary>候補構築中はRendererを変更せず、所有対象だけを保持します。</summary>
        private void PrepareRendererOwnership(List<InstanceBuildRecord> instances)
        {
            foreach (InstanceBuildRecord instance in instances)
            {
                m_PendingOwnership.Add(new PendingRendererOwnership(
                    instance.ResidentHandle,
                    instance.Renderer));
            }
        }

        private static bool IsEligible(MeshRenderer renderer)
        {
            if (renderer == null || renderer.gameObject == null ||
                !renderer.gameObject.scene.IsValid() || !renderer.gameObject.scene.isLoaded ||
                RadialBatchRendererRegistry.IsExplicitlyUnregistered(renderer))
                return false;
            // BRGのInstanceごとに恒等へ切り替える仕組みは無いため、恒等の印は明示登録より優先して外します。
            if (RadialIdentityWarp.IsApplied(renderer))
                return false;
            bool explicitlyRegistered =
                RadialBatchRendererRegistry.TryGetValues(renderer, out _);
            if (!explicitlyRegistered &&
                (!RadialSceneBatchRendererExclusion.HasAutomaticDrawMaterial(renderer) ||
                 RadialSceneBatchRendererExclusion.IsExcluded(renderer)))
            {
                return false;
            }

            for (Transform current = renderer.transform; current != null; current = current.parent)
            {
                HideFlags flags = current.gameObject.hideFlags | current.hideFlags;
                if (!explicitlyRegistered &&
                    (flags & (HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave)) != 0)
                    return false;
            }
#if UNITY_EDITOR
            if (EditorUtility.IsPersistent(renderer) ||
                EditorSceneManager.IsPreviewScene(renderer.gameObject.scene)) return false;
#endif
            return true;
        }

        private static string FormatRendererFailureIdentity(MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return " rendererEntityId=0, scene=<null>.";
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            Scene scene = renderer.gameObject.scene;
            string scenePath = string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;
            return $" rendererEntityId={entityId}, scene={scenePath}.";
        }

        /// <summary>
        /// 通常Rendererは自身、カメラ正対ラベルは親球の安定した論理姿勢を正本にします。
        /// カメラ依存の表面位置・回転はGPUだけで導出し、Resident cacheへ混入させません。
        /// </summary>
        private static bool TryResolveResidentPose(
            MeshRenderer renderer,
            out Omni.Logical.RenderPose pose,
            out bool cameraFacingLabel)
        {
            pose = default;
            Omni.Logical.IRadialBatchCameraFacingLabelProvider provider =
                renderer != null
                    ? renderer.GetComponent<Omni.Logical.IRadialBatchCameraFacingLabelProvider>()
                    : null;
            cameraFacingLabel = provider != null;
            if (cameraFacingLabel)
            {
                return provider.TryGetBatchAnchorPose(out pose);
            }

            return renderer != null &&
                Omni.Logical.RenderPose.TryResolve(renderer.transform, out pose);
        }

        /// <summary>
        /// resident用のunity_SHCoefficients(環境光SH)を求めます。
        /// URPのDOTSインスタンシング経路(UniversalDOTSInstancing.hlsl)では、unity_SHAr等が
        /// 通常RendererでUnityが自動的に行うper-object補間を経由せず、per-instance
        /// メタデータunity_SHCoefficientsから読まれます。これを埋めないとBRG描画は常に
        /// 環境光ゼロになり、直射光の乏しいシーンでは完全な黒として描画されます。
        /// 全体の作り直しでは、焼成空間を解決できない物があれば構築全体を失敗させます。
        /// </summary>
        private static SHCoefficients ComputeResidentSHCoefficients(
            MeshRenderer renderer, in Matrix4x4 objectToWorld)
        {
            if (!TryComputeResidentSHCoefficients(
                    renderer,
                    in objectToWorld,
                    out SHCoefficients coefficients,
                    out string reason))
            {
                throw new InvalidOperationException(reason);
            }

            return coefficients;
        }

        /// <summary>
        /// 全体の作り直しと差分更新で共有するSHの規則です。Light Probeの焼成空間を
        /// 解決できない場合はfalseと理由を返し、根拠のない環境光を作りません(Fail Closed)。
        /// </summary>
        private static bool TryComputeResidentSHCoefficients(
            MeshRenderer renderer,
            in Matrix4x4 objectToWorld,
            out SHCoefficients coefficients,
            out string reason)
        {
            coefficients = default;
            reason = string.Empty;
            if (renderer.lightProbeUsage == LightProbeUsage.Off)
            {
                // 通常Rendererと同じ既定値: プローブ補間を使わない場合はシーンの
                // ambient probeがそのまま使われます。
                coefficients = new SHCoefficients(RenderSettings.ambientProbe);
                return true;
            }

            if (!RadialLightProbeSampling.TryResolve(
                    renderer,
                    in objectToWorld,
                    out Vector3 position,
                    out string resolveReason))
            {
                reason = resolveReason + FormatRendererFailureIdentity(renderer);
                return false;
            }

            LightProbes.GetInterpolatedProbe(
                position, renderer, out SphericalHarmonicsL2 sh);
            coefficients = new SHCoefficients(sh);
            return true;
        }

        /// <summary>
        /// カメラ正対ラベルは球面上を移動するため、元TMP矩形だけでなく正規化球面も
        /// local boundsへ含めます。通常Rendererのbounds契約は変更しません。
        /// </summary>
        private static Bounds CreateResidentLocalBounds(in InstanceBuildRecord source)
        {
            Bounds bounds = source.Mesh.bounds;
            if (source.CameraFacingLabel)
            {
                bounds.Encapsulate(new Vector3(0.5f, 0.5f, 0.5f));
                bounds.Encapsulate(new Vector3(-0.5f, -0.5f, -0.5f));
            }

            return bounds;
        }

        private static bool IsPreviewScene(Scene scene)
        {
#if UNITY_EDITOR
            return EditorSceneManager.IsPreviewScene(scene);
#else
            return false;
#endif
        }

        private static int EntityIdHash(UnityEngine.Object value)
        {
            ulong raw = EntityId.ToULong(value.GetEntityId());
            return unchecked((int)(raw ^ (raw >> 32)));
        }

        private static bool HasNegativeScaleDeterminant(
            Renderer renderer,
            bool usesRadialPose,
            in Omni.Logical.RenderPose pose)
        {
            if (usesRadialPose &&
                pose.Basis.M00.TryToDouble(out double m00) &&
                pose.Basis.M01.TryToDouble(out double m01) &&
                pose.Basis.M02.TryToDouble(out double m02) &&
                pose.Basis.M10.TryToDouble(out double m10) &&
                pose.Basis.M11.TryToDouble(out double m11) &&
                pose.Basis.M12.TryToDouble(out double m12) &&
                pose.Basis.M20.TryToDouble(out double m20) &&
                pose.Basis.M21.TryToDouble(out double m21) &&
                pose.Basis.M22.TryToDouble(out double m22))
            {
                double maxAbs = Math.Max(Math.Abs(m00), Math.Max(Math.Abs(m01), Math.Max(Math.Abs(m02),
                    Math.Max(Math.Abs(m10), Math.Max(Math.Abs(m11), Math.Max(Math.Abs(m12),
                    Math.Max(Math.Abs(m20), Math.Max(Math.Abs(m21), Math.Abs(m22)))))))));
                if (maxAbs > 0.0)
                {
                    double inv = 1.0 / maxAbs;
                    m00 *= inv; m01 *= inv; m02 *= inv;
                    m10 *= inv; m11 *= inv; m12 *= inv;
                    m20 *= inv; m21 *= inv; m22 *= inv;
                    return HasNegativeDeterminant(m00, m01, m02, m10, m11, m12, m20, m21, m22);
                }
            }

            // 静的バッチでは Transform 自身の行列と GPU に渡す行列が異なります。
            Matrix4x4 m = renderer.localToWorldMatrix;
            return HasNegativeDeterminant(m.m00, m.m01, m.m02, m.m10, m.m11, m.m12, m.m20, m.m21, m.m22);
        }

        private static bool HasNegativeDeterminant(
            double m00, double m01, double m02,
            double m10, double m11, double m12,
            double m20, double m21, double m22)
        {
            // 有限な float の基底でも、3 成分の積は float の範囲を外れます。
            double determinant = m00 * (m11 * m22 - m12 * m21)
                               - m01 * (m10 * m22 - m12 * m20)
                               + m02 * (m10 * m21 - m11 * m20);
            return determinant < 0.0;
        }

        private static ulong GetSceneCullingMask(MeshRenderer renderer)
        {
#if UNITY_EDITOR
            return EditorSceneManager.GetSceneCullingMask(renderer.gameObject.scene);
#else
            return 0UL;
#endif
        }
    }
}
