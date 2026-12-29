using System.Collections.Generic;
using Omni.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni
{
    /// <summary>
    /// Radial描画用の保守BoundsをRendererへ適用し、Camera間では再利用しながら
    /// 現viewで触られなかった対象だけを元のBoundsへ戻すRegistryです。
    /// Galaxy、Gardenなど通常MeshRendererのUnity標準カリング経路で使い、BRGは扱いません。
    /// </summary>
    public static class RadialRendererBoundsRegistry
    {
        private sealed class Record
        {
            internal Renderer Renderer;
            internal Bounds OriginalLocalBounds;
            internal bool OriginalLocalBoundsWasCustom;
            internal bool UsingForwardPhysical;
            internal Bounds AppliedLocalBounds;
            internal Bounds AppliedWorldBounds;
            internal Matrix4x4 AppliedLocalToWorldMatrix;
            internal bool PreservesImplicitProbeCenter;
            internal int TouchedScopeRevision;
            internal int AppliedIndex = -1;
            internal bool IsApplied;
        }

        // ordinary Unity Transform shared-pathのworld BoundsはCamera非依存です。
        // Camera scope Recordと混ぜるとidentity viewやEndScopeで誤復元されるため、所有権を分離します。
        private sealed class SharedFailOpenRecord
        {
            internal Renderer Renderer;
            internal Bounds OriginalWorldBounds;
            internal Bounds AppliedWorldBounds;
            internal bool OriginalWorldBoundsWasCustom;
            // 適用前のworld Bounds中心。Unityはprobe anchorが無いRendererのLight Probeをこの中心で引くため、
            // 保守Boundsの中心もここに固定し、再適用（coverage拡張）でも同じ中心を使う。
            internal Vector3 ProbeCenter;
            internal Matrix4x4 SourceMatrix;
            internal Bounds SourceLocalBounds;
            internal bool UsingForwardPhysical;
        }

        // 透明物・骨格・Local Particleのソート／カリング中心はCameraごとに変わります。
        // 描画終了時に必ず元のworld Bounds所有権へ戻すため、persistent sharedとは分離します。
        private sealed class TransientWorldRecord
        {
            internal Renderer Renderer;
            internal Bounds OriginalWorldBounds;
            internal Bounds AppliedWorldBounds;
            internal bool OriginalWorldBoundsWasCustom;
            internal int AppliedIndex = -1;
            internal bool IsApplied;
        }

        /// <summary>Bounds Registryの累積処理量と直近viewの処理量です。</summary>
        public readonly struct Diagnostics
        {
            internal Diagnostics(
                int cachedRecordCount,
                int appliedCount,
                long recordCreationCount,
                long boundsWriteCount,
                long boundsWriteSkipCount,
                long restoreWriteCount,
                int lastScopeTouchedCount,
                int lastScopeMissingRestoreCount)
            {
                this.CachedRecordCount = cachedRecordCount;
                this.AppliedCount = appliedCount;
                this.RecordCreationCount = recordCreationCount;
                this.BoundsWriteCount = boundsWriteCount;
                this.BoundsWriteSkipCount = boundsWriteSkipCount;
                this.RestoreWriteCount = restoreWriteCount;
                this.LastScopeTouchedCount = lastScopeTouchedCount;
                this.LastScopeMissingRestoreCount = lastScopeMissingRestoreCount;
            }

            /// <summary>再利用可能なRecord数です。</summary>
            public int CachedRecordCount { get; }

            /// <summary>現在保守Boundsを保持しているRenderer数です。</summary>
            public int AppliedCount { get; }

            /// <summary>起動後に生成したRecord総数です。</summary>
            public long RecordCreationCount { get; }

            /// <summary>Renderer.localBoundsへ適用した総回数です。</summary>
            public long BoundsWriteCount { get; }

            /// <summary>厳密一致によりlocalBounds書込みを省略した総回数です。</summary>
            public long BoundsWriteSkipCount { get; }

            /// <summary>元のlocalBoundsへ復元した総回数です。</summary>
            public long RestoreWriteCount { get; }

            /// <summary>直近viewで触ったRenderer数です。</summary>
            public int LastScopeTouchedCount { get; }

            /// <summary>直近viewでmissingとして差分復元したRenderer数です。</summary>
            public int LastScopeMissingRestoreCount { get; }
        }

        private const float MinimumUsableLossyScale = 1.0e-6f;
        private const float LocalBoundsPadding = 0.001f;

        private static readonly Dictionary<Renderer, Record> s_Records = new();
        private static readonly List<Record> s_AppliedRecords = new();
        private static readonly List<Renderer> s_RendererScratch = new();
        private static readonly List<SharedFailOpenRecord> s_ForwardPhysical = new();
        private static readonly List<Record> s_ForwardLocal = new();
        private static readonly Dictionary<Renderer, SharedFailOpenRecord> s_SharedFailOpenRecords = new();
        private static readonly List<Renderer> s_SharedRendererScratch = new();
        private static readonly Dictionary<Renderer, TransientWorldRecord> s_TransientWorldRecords = new();
        private static readonly List<TransientWorldRecord> s_AppliedTransientWorldRecords = new();
        private static int s_ScopeDepth;
        private static int s_ScopeRevision;
        private static long s_RecordCreationCount;
        private static long s_BoundsWriteCount;
        private static long s_BoundsWriteSkipCount;
        private static long s_RestoreWriteCount;
        private static int s_ScopeRecordCreations;
        private static int s_ScopeBoundsWrites;
        private static int s_ScopeBoundsWriteSkips;
        private static int s_ScopeRestoreWrites;
        private static int s_ScopeTouchedCount;
        private static int s_ScopeMissingRestoreCount;
        private static int s_LastScopeTouchedCount;
        private static int s_LastScopeMissingRestoreCount;

        /// <summary>現在保守Boundsを適用しているRenderer数です。</summary>
        public static int AppliedCount => s_AppliedRecords.Count;

        /// <summary>現在再利用可能なRecord数です。</summary>
        public static int CachedRecordCount => s_Records.Count;

        /// <summary>Camera非依存の有限fail-open world Boundsを保持するshared Renderer数です。</summary>
        public static int SharedFailOpenCount => s_SharedFailOpenRecords.Count;

        /// <summary>一時的なworld Boundsの記録数です（適用中でない、使い回し用の記録も含みます）。</summary>
        internal static int TransientWorldRecordCount => s_TransientWorldRecords.Count;

        /// <summary>
        /// 1回のCamera viewを開始します。未完了viewがあれば差分確定してから新しいrevisionへ進めます。
        /// 通常Camera間ではRecordと適用済みBoundsを保持するため、managed allocationを発生させません。
        /// </summary>
        public static void BeginScope()
        {
            if (s_ScopeDepth > 0)
            {
                EndScope();
            }

            unchecked
            {
                s_ScopeRevision++;
                if (s_ScopeRevision == 0)
                {
                    s_ScopeRevision = 1;
                }
            }

            s_ScopeDepth = 1;
            s_ScopeRecordCreations = 0;
            s_ScopeBoundsWrites = 0;
            s_ScopeBoundsWriteSkips = 0;
            s_ScopeRestoreWrites = 0;
            s_ScopeTouchedCount = 0;
            s_ScopeMissingRestoreCount = 0;
        }

        /// <summary>
        /// 現viewを終了します。現viewで触られたBoundsは次のCameraまで保持し、
        /// 前viewにだけ存在したmissing Rendererを差分復元します。
        /// </summary>
        public static void EndScope()
        {
            if (s_ScopeDepth <= 0)
            {
                return;
            }

            s_ScopeDepth = 0;
            for (int i = s_AppliedRecords.Count - 1; i >= 0; i--)
            {
                Record record = s_AppliedRecords[i];
                if (record.Renderer == null || record.TouchedScopeRevision != s_ScopeRevision)
                {
                    RestoreAppliedRecordAt(i);
                    s_ScopeMissingRestoreCount++;
                }
            }

            s_LastScopeTouchedCount = s_ScopeTouchedCount;
            s_LastScopeMissingRestoreCount = s_ScopeMissingRestoreCount;
            OmniPerformanceMarkers.PublishRadialBoundsWork(
                s_Records.Count,
                s_AppliedRecords.Count,
                s_ScopeRecordCreations,
                s_ScopeBoundsWrites,
                s_ScopeBoundsWriteSkips,
                s_ScopeRestoreWrites);
        }

        /// <summary>
        /// RendererへGPU変形後のワールドBoundsを適用します。同一world/local Boundsがbit一致する場合は、
        /// 8点逆変換とRenderer.localBoundsのネイティブ書込みを省略します。
        /// </summary>
        /// <param name="renderer">適用先Renderer。nullならfalseです。</param>
        /// <param name="worldBounds">GPU変形後を保守的に包む有限ワールドBoundsです。</param>
        /// <returns>適用済み状態を保証できた場合はtrueです。厳密一致で書込みを省略した場合もtrueです。</returns>
        public static bool TryApply(Renderer renderer, in Bounds worldBounds)
        {
            if (renderer == null)
            {
                return false;
            }

            if (!IsFinite(worldBounds.center) || !IsFinite(worldBounds.extents) ||
                worldBounds.extents.x < 0.0f || worldBounds.extents.y < 0.0f ||
                worldBounds.extents.z < 0.0f)
            {
                Restore(renderer);
                return false;
            }

            bool createdRecord = false;
            if (!s_Records.TryGetValue(renderer, out Record record))
            {
                CaptureLocalBoundsOwnership(
                    renderer,
                    out Bounds originalLocalBounds,
                    out bool originalLocalBoundsWasCustom);
                record = new Record
                {
                    Renderer = renderer,
                    OriginalLocalBounds = originalLocalBounds,
                    OriginalLocalBoundsWasCustom = originalLocalBoundsWasCustom,
                };
                s_Records.Add(renderer, record);
                s_RecordCreationCount++;
                s_ScopeRecordCreations++;
                createdRecord = true;
            }

            EndForwardOverride(record);
            Bounds currentLocalBounds = renderer.localBounds;
            Bounds currentRendererWorldBounds = renderer.bounds;
            Matrix4x4 currentLocalToWorldMatrix = renderer.transform.localToWorldMatrix;
            int lightmapIndex = renderer.lightmapIndex;
            bool preserveProbeCenter = renderer.probeAnchor == null && renderer.lightProbeUsage == LightProbeUsage.BlendProbes &&
                (lightmapIndex < 0 || lightmapIndex >= 65534);
            if (record.IsApplied &&
                record.PreservesImplicitProbeCenter == preserveProbeCenter &&
                record.AppliedWorldBounds.Equals(worldBounds) &&
                record.AppliedLocalBounds.Equals(currentLocalBounds) &&
                record.AppliedLocalToWorldMatrix.Equals(currentLocalToWorldMatrix) &&
                AppliedBoundsAreUsable(in currentRendererWorldBounds, in worldBounds))
            {
                TouchRecord(record);
                s_BoundsWriteSkipCount++;
                s_ScopeBoundsWriteSkips++;
                return true;
            }

            if (!TryCreateLocalBounds(renderer.transform, in worldBounds, out Bounds localBounds))
            {
                // 前viewの適用値を現viewで触った扱いにしません。変換不能へ遷移した瞬間に
                // Authoring値へ戻し、古いCamera Boundsによるfalse negativeを残しません。
                if (record.IsApplied)
                {
                    RestoreAppliedRecordAt(record.AppliedIndex);
                }

                if (createdRecord)
                {
                    s_Records.Remove(renderer);
                }

                return false;
            }

            // 前回復元後、または適用中に別ownerがlocalBoundsを変更した場合は、現在の
            // native/custom所有権を新しい復元先として取り直します。値だけを保存すると、
            // native Boundsまでcustom固定へ変えてMesh／Particleの自動追従を止めてしまいます。
            if ((!record.IsApplied && !createdRecord) ||
                (record.IsApplied && !record.AppliedLocalBounds.Equals(currentLocalBounds)))
            {
                CaptureLocalBoundsOwnership(
                    renderer,
                    out record.OriginalLocalBounds,
                    out record.OriginalLocalBoundsWasCustom);
            }

            // 明示アンカーのない Light Probe は Renderer Bounds の中心で評価される。
            // 描画に必要な範囲を維持しながら、ローカル箱の中心を適用前の物理位置へ揃える。
            bool probeCenterPreserved = false;
            if (preserveProbeCenter && TryCreateCenterPreservingBounds(
                record.OriginalLocalBounds.center, in localBounds, out Bounds probeBounds))
            {
                localBounds = probeBounds;
                probeCenterPreserved = true;
            }

            TouchRecord(record);
            renderer.localBounds = localBounds;
            Bounds appliedRendererWorldBounds = renderer.bounds;
            if (!AppliedBoundsAreUsable(in appliedRendererWorldBounds, in worldBounds))
            {
                // custom world BoundsがlocalBoundsを遮断している場合など、Unityへ書けても
                // 要求world Boundsを実際には包まない状態を成功扱いにしません。
                RestoreLocalBoundsOwnership(
                    renderer,
                    in record.OriginalLocalBounds,
                    record.OriginalLocalBoundsWasCustom);
                if (record.IsApplied)
                {
                    RemoveAppliedRecordAt(record.AppliedIndex);
                }

                if (createdRecord)
                {
                    s_Records.Remove(renderer);
                }

                return false;
            }

            record.AppliedLocalBounds = localBounds;
            record.AppliedWorldBounds = worldBounds;
            record.AppliedLocalToWorldMatrix = currentLocalToWorldMatrix;
            record.PreservesImplicitProbeCenter = probeCenterPreserved;
            s_BoundsWriteCount++;
            s_ScopeBoundsWrites++;
            if (!record.IsApplied)
            {
                record.IsApplied = true;
                record.AppliedIndex = s_AppliedRecords.Count;
                s_AppliedRecords.Add(record);
            }

            return true;
        }
        /// <summary>
        /// shared fail-open適用前の正本localBoundsを返します。shared persistentはworld Boundsだけを
        /// 所有するためlocalBoundsには干渉しません。Camera scopeがlocalBoundsを所有中の場合だけ、
        /// 適用前のnative/custom値を返します。
        /// </summary>
        internal static bool TryGetSharedFailOpenSourceLocalBounds(
            Renderer renderer, out Bounds sourceLocalBounds)
        {
            sourceLocalBounds = default;
            if (renderer == null)
            {
                return false;
            }

            Bounds current = renderer.localBounds;
            if (s_Records.TryGetValue(renderer, out Record cameraRecord) &&
                cameraRecord.IsApplied &&
                current.Equals(cameraRecord.AppliedLocalBounds))
            {
                if (cameraRecord.OriginalLocalBoundsWasCustom)
                {
                    sourceLocalBounds = cameraRecord.OriginalLocalBounds;
                }
                else
                {
                    // native BoundsはMesh差替えやParticle更新で変化します。dirty refreshでだけ
                    // 一時的にnative値を読み、Camera scopeの適用値を直ちに戻します。
                    renderer.ResetLocalBounds();
                    sourceLocalBounds = renderer.localBounds;
                    renderer.localBounds = current;
                }
            }
            else
            {
                sourceLocalBounds = current;
            }

            return IsFinite(sourceLocalBounds.center) && IsFinite(sourceLocalBounds.extents) &&
                sourceLocalBounds.extents.x >= 0.0f && sourceLocalBounds.extents.y >= 0.0f &&
                sourceLocalBounds.extents.z >= 0.0f;
        }
        /// <summary>
        /// ordinary Unity Transform shared-pathへCamera非依存の有限world Boundsを一度だけ適用します。
        /// custom world Boundsも一時退避し、復元時は元のnative/custom所有権へ正確に戻します。
        /// Camera scopeのTryApplyからは独立しています。
        /// </summary>
        /// <param name="renderer">適用先のRendererです。</param>
        /// <param name="coverageBounds">
        /// 保守的に包むべきCamera領域です。適用するworld Boundsはこれを包みつつ、中心を
        /// Rendererの適用前のBounds中心に保ちます。Unityはprobe anchorが無いRendererの
        /// Light Probeをworld Boundsの中心で引くため、中心を原点へ動かすと標準と違うProbeを読みます。
        /// </param>
        internal static bool TryApplySharedFailOpen(Renderer renderer, in Bounds coverageBounds)
        {
            if (renderer == null)
            {
                return false;
            }

            if (!IsUsableWorldBounds(in coverageBounds))
            {
                RestoreSharedFailOpen(renderer);
                return false;
            }

            // 直前までCamera localまたはtransient worldが所有していた場合は、Authoring値へ
            // 戻してからshared persistent所有へ移します。
            Restore(renderer);
            RestoreTransientWorld(renderer);
            if (!s_SharedFailOpenRecords.TryGetValue(renderer, out SharedFailOpenRecord record))
            {
                CaptureWorldBoundsOwnership(
                    renderer,
                    out Bounds originalWorldBounds,
                    out bool originalWorldBoundsWasCustom);
                if (!TryCreateCenterPreservingBounds(
                        originalWorldBounds.center, in coverageBounds, out Bounds desiredBounds))
                {
                    RestoreWorldBoundsOwnership(
                        renderer,
                        in originalWorldBounds,
                        originalWorldBoundsWasCustom);
                    return false;
                }

                renderer.bounds = desiredBounds;
                Bounds appliedWorldBounds = renderer.bounds;
                if (!AppliedBoundsAreUsable(in appliedWorldBounds, in coverageBounds))
                {
                    RestoreWorldBoundsOwnership(
                        renderer,
                        in originalWorldBounds,
                        originalWorldBoundsWasCustom);
                    return false;
                }

                record = new SharedFailOpenRecord
                {
                    Renderer = renderer,
                    OriginalWorldBounds = originalWorldBounds,
                    AppliedWorldBounds = appliedWorldBounds,
                    OriginalWorldBoundsWasCustom = originalWorldBoundsWasCustom,
                    ProbeCenter = originalWorldBounds.center,
                    SourceMatrix = renderer.localToWorldMatrix,
                    SourceLocalBounds = renderer.localBounds,
                };
                s_SharedFailOpenRecords.Add(renderer, record);
                return true;
            }

            EndForwardOverride(record);
            Bounds currentWorldBounds = renderer.bounds;
            if (!currentWorldBounds.Equals(record.AppliedWorldBounds))
            {
                // 別ownerがshared適用後にworld Boundsを書き換えています。その値を上書きせず、
                // sharedの所有権だけを放棄してprecise/transient fallbackへ委譲します。
                s_SharedFailOpenRecords.Remove(renderer);
                return false;
            }

            if (BoundsContainsBounds(in currentWorldBounds, in coverageBounds))
            {
                return true;
            }

            if (!TryCreateCenterPreservingBounds(
                    record.ProbeCenter, in coverageBounds, out Bounds expandedBounds))
            {
                RestoreWorldBoundsOwnership(
                    renderer,
                    in record.OriginalWorldBounds,
                    record.OriginalWorldBoundsWasCustom);
                s_SharedFailOpenRecords.Remove(renderer);
                return false;
            }

            renderer.bounds = expandedBounds;
            Bounds updatedWorldBounds = renderer.bounds;
            if (!AppliedBoundsAreUsable(in updatedWorldBounds, in coverageBounds))
            {
                RestoreWorldBoundsOwnership(
                    renderer,
                    in record.OriginalWorldBounds,
                    record.OriginalWorldBoundsWasCustom);
                s_SharedFailOpenRecords.Remove(renderer);
                return false;
            }

            record.AppliedWorldBounds = updatedWorldBounds;
            return true;
        }

        // 自己中心の透視投影は物理的な視線の方向を保存する。奥行きが描画可能な通常 Mesh は
        // 元の Bounds でカリングできるので、Forward の per-object light/probe 選択にも同じ箱を渡す。
        internal static void ApplyForwardPhysicalBounds(Camera camera)
        {
            if ((s_SharedFailOpenRecords.Count == 0 && s_AppliedRecords.Count == 0 &&
                 s_AppliedTransientWorldRecords.Count == 0) || camera.stereoEnabled ||
                !camera.TryGetCullingParameters(out var culling))
                return;
            Vector4 viewDepth = -camera.worldToCameraMatrix.GetRow(2);
            float[] layerDistances = GetLayerCullDistances(camera, in culling, in viewDepth);
            foreach (var record in s_SharedFailOpenRecords.Values)
            {
                var renderer = record.Renderer;
                if (!(renderer is MeshRenderer) || !renderer ||
                    (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                    !renderer.bounds.Equals(record.AppliedWorldBounds))
                    continue;

                if (!record.OriginalWorldBoundsWasCustom &&
                    (!record.SourceMatrix.Equals(renderer.localToWorldMatrix) ||
                     !record.SourceLocalBounds.Equals(renderer.localBounds)))
                {
                    // 自動 Bounds を一度読み直し、移動や Mesh 変更後も Unity 自身の範囲を使う。
                    renderer.ResetBounds();
                    record.OriginalWorldBounds = renderer.bounds;
                    record.SourceLocalBounds = renderer.localBounds;
                    record.SourceMatrix = renderer.localToWorldMatrix;
                    renderer.bounds = record.AppliedWorldBounds;
                }
                Bounds physical = record.OriginalWorldBounds;
                if (!CanUsePhysicalBounds(camera, layerDistances, in viewDepth, renderer, in physical))
                    continue;
                renderer.bounds = physical;
                record.UsingForwardPhysical = true;
                s_ForwardPhysical.Add(record);
            }
            foreach (var record in s_AppliedRecords)
            {
                var renderer = record.Renderer;
                if (!(renderer is MeshRenderer) || !renderer ||
                    (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                    !renderer.localBounds.Equals(record.AppliedLocalBounds))
                    continue;

                // 標準 Mesh の元の局所箱を現在の行列でワールドの軸平行箱にする。
                var matrix = renderer.localToWorldMatrix;
                var local = record.OriginalLocalBounds;
                Bounds physical = TransformLocalBounds(in matrix, in local);
                if (!CanUsePhysicalBounds(camera, layerDistances, in viewDepth, renderer, in physical))
                    continue;
                renderer.localBounds = local;
                record.UsingForwardPhysical = true;
                s_ForwardLocal.Add(record);
            }

            if (camera.orthographic)
                return;

            // 骨格の保守範囲が離れた Reflection Probe に重なると、Forward の反射選択が変わる。
            // この Camera だけの一時範囲なので、物理範囲でカリングできればここで所有権を返す。
            // 復元でリストから要素が外れるため末尾から処理する。
            for (int i = s_AppliedTransientWorldRecords.Count - 1; i >= 0; --i)
            {
                var record = s_AppliedTransientWorldRecords[i];
                if (record.Renderer is not SkinnedMeshRenderer skin || !skin ||
                    (camera.cullingMask & (1 << skin.gameObject.layer)) == 0 ||
                    !IsUsableWorldBounds(in record.OriginalWorldBounds) ||
                    !CanUsePhysicalBounds(camera, layerDistances, in viewDepth, skin, in record.OriginalWorldBounds) ||
                    !RadialGlobalRenderSystem.IsOpaqueSharedSkin(skin))
                    continue;

                RestoreTransientWorldRecordAt(i);
            }
        }

        // 自己中心の透視投影では側面の視錐台を共有できる。物理箱を丸ごと使える
        // 通常 Mesh だけ戻す。中心だけを動かした保守箱は光源・プローブの選択も変える。
        internal static void RestorePhysicalMeshBoundsForVfx(Camera camera)
        {
            if (camera.orthographic || camera.stereoEnabled ||
                !camera.TryGetCullingParameters(out var culling))
                return;

            Vector4 viewDepth = -camera.worldToCameraMatrix.GetRow(2);
            float[] layerDistances = GetLayerCullDistances(camera, in culling, in viewDepth);
            float limit = Omni.Logical.PhysicalSafety.Limit;
            for (int i = s_AppliedTransientWorldRecords.Count - 1; i >= 0; --i)
            {
                var record = s_AppliedTransientWorldRecords[i];
                if (record.Renderer is not MeshRenderer mesh || !mesh ||
                    !RadialGlobalRenderSystem.IsSharedUnityTransformBoundsTarget(mesh) ||
                    !RadialGlobalRenderSystem.IsRendererLayerVisibleToCamera(camera, mesh))
                    continue;

                Bounds physical = record.OriginalWorldBounds;
                if (!IsUsableWorldBounds(in physical) ||
                    physical.center.magnitude + physical.extents.magnitude > limit ||
                    !CanUsePhysicalBounds(camera, layerDistances, in viewDepth, mesh, in physical, requireInside: true))
                    continue;
                RestoreTransientWorldRecordAt(i);
            }
        }

        internal static Bounds TransformLocalBounds(in Matrix4x4 matrix, in Bounds localBounds)
        {
            Vector3 center = matrix.MultiplyPoint3x4(localBounds.center);
            Vector3 localExtent = localBounds.extents;
            Vector3 extent = new(
                Mathf.Abs(matrix.m00) * localExtent.x +
                    Mathf.Abs(matrix.m01) * localExtent.y +
                    Mathf.Abs(matrix.m02) * localExtent.z,
                Mathf.Abs(matrix.m10) * localExtent.x +
                    Mathf.Abs(matrix.m11) * localExtent.y +
                    Mathf.Abs(matrix.m12) * localExtent.z,
                Mathf.Abs(matrix.m20) * localExtent.x +
                    Mathf.Abs(matrix.m21) * localExtent.y +
                    Mathf.Abs(matrix.m22) * localExtent.z);
            return new Bounds(center, extent * 2f);
        }

        // Unity が返す層の距離は、未設定の層では「カメラからの距離」でなく、奥の境の面とワールドの原点との位置関係を表す。
        // そのまま距離として使うと、カメラの置き場所で判定が変わる。設定された層がある時だけ、設定値を読む（未設定なら null）。
        private static float[] GetLayerCullDistances(Camera camera, in ScriptableCullingParameters culling,
            in Vector4 viewDepth)
        {
            float cullingFar = RadialCameraProjectionOverrides.GetCullingFar(camera);
            float unset = cullingFar - viewDepth.w;
            float tolerance = (cullingFar + Mathf.Abs(viewDepth.w)) * 1e-4f;
            for (int layer = 0; layer < ScriptableCullingParameters.layerCount; ++layer)
                if (!(Mathf.Abs(culling.GetLayerCullingDistance(layer) - unset) <= tolerance))
                    return camera.layerCullDistances;
            return null;
        }

        private static bool CanUsePhysicalBounds(Camera camera, float[] layerDistances,
            in Vector4 viewDepth, Renderer renderer, in Bounds bounds, bool requireInside = false)
        {
            float range = layerDistances == null ? 0f : layerDistances[renderer.gameObject.layer];
            if (range > 0f && Vector3.Distance(camera.transform.position, bounds.center) + bounds.extents.magnitude >= range)
                return false;
            // 左右・上下の錐台面は自己中心写像で不変。画面外の影の投射物にも物理の箱が必要。
            // near より手前の物体が写像で可視になる場合と、far を越える物体は保守範囲へ残す。
            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;
            float depth = viewDepth.x * center.x + viewDepth.y * center.y + viewDepth.z * center.z + viewDepth.w;
            float radius = Mathf.Abs(viewDepth.x) * extents.x + Mathf.Abs(viewDepth.y) * extents.y +
                Mathf.Abs(viewDepth.z) * extents.z;
            float maximum = depth + radius;
            // 影用に Camera Far だけを戻すと、カリング行列の Far の方が短くなる。その距離より完全に奥の箱は
            // Unity が捨てるので、写像で手前に描かれる物には保守範囲が必要。またぐ箱は物理のままで残る。
            float far = camera.farClipPlane;
            float cullingFar = RadialCameraProjectionOverrides.GetCullingFar(camera);
            if (maximum > 0f && depth - radius >= cullingFar)
                return false;
            if (requireInside || renderer is SkinnedMeshRenderer)
                far = Mathf.Min(far, cullingFar);
            if (requireInside)
                return depth - radius > camera.nearClipPlane && maximum < far;
            return maximum <= 0f || (maximum >= camera.nearClipPlane && maximum < far);
        }

        internal static void RestoreForwardPhysicalBounds()
        {
            foreach (var record in s_ForwardPhysical)
                EndForwardOverride(record);
            s_ForwardPhysical.Clear();
            foreach (var record in s_ForwardLocal)
                EndForwardOverride(record);
            s_ForwardLocal.Clear();
        }

        private static void EndForwardOverride(SharedFailOpenRecord record)
        {
            if (!record.UsingForwardPhysical) return;
            record.UsingForwardPhysical = false;
            if (record.Renderer && record.Renderer.bounds.Equals(record.OriginalWorldBounds))
                record.Renderer.bounds = record.AppliedWorldBounds;
        }

        private static void EndForwardOverride(Record record)
        {
            if (!record.UsingForwardPhysical) return;
            record.UsingForwardPhysical = false;
            if (record.Renderer && record.Renderer.localBounds.Equals(record.OriginalLocalBounds))
                record.Renderer.localBounds = record.AppliedLocalBounds;
        }

        /// <summary>指定shared Rendererのworld Boundsを正確な適用前所有権へ戻します。</summary>
        internal static void RestoreSharedFailOpen(Renderer renderer)
        {
            if (renderer == null || !s_SharedFailOpenRecords.Remove(renderer, out SharedFailOpenRecord record))
            {
                return;
            }

            EndForwardOverride(record);
            // 適用後に別ownerが書いた値は上書きしません。shared recordだけを破棄します。
            if (renderer.bounds.Equals(record.AppliedWorldBounds))
            {
                RestoreWorldBoundsOwnership(
                    renderer,
                    in record.OriginalWorldBounds,
                    record.OriginalWorldBoundsWasCustom);
            }
        }

        /// <summary>現在集合から外れたshared Rendererだけを復元します。dirty refresh専用です。</summary>
        internal static void RestoreMissingSharedFailOpen(ISet<Renderer> activeRenderers)
        {
            s_SharedRendererScratch.Clear();
            foreach (Renderer renderer in s_SharedFailOpenRecords.Keys)
            {
                if (renderer == null || activeRenderers == null || !activeRenderers.Contains(renderer))
                {
                    s_SharedRendererScratch.Add(renderer);
                }
            }

            for (int i = 0; i < s_SharedRendererScratch.Count; i++)
            {
                Renderer renderer = s_SharedRendererScratch[i];
                if (renderer != null)
                {
                    RestoreSharedFailOpen(renderer);
                }
                else if (!ReferenceEquals(renderer, null))
                {
                    s_SharedFailOpenRecords.Remove(renderer);
                }
            }

            s_SharedRendererScratch.Clear();
        }

        /// <summary>全shared Rendererを元のworld Bounds所有権へ戻します。</summary>
        internal static void RestoreAllSharedFailOpen()
        {
            RestoreForwardPhysicalBounds();
            s_SharedRendererScratch.Clear();
            foreach (Renderer renderer in s_SharedFailOpenRecords.Keys)
            {
                s_SharedRendererScratch.Add(renderer);
            }

            for (int i = 0; i < s_SharedRendererScratch.Count; i++)
            {
                Renderer renderer = s_SharedRendererScratch[i];
                if (renderer != null)
                {
                    RestoreSharedFailOpen(renderer);
                }
                else if (!ReferenceEquals(renderer, null))
                {
                    s_SharedFailOpenRecords.Remove(renderer);
                }
            }

            s_SharedRendererScratch.Clear();
            s_SharedFailOpenRecords.Clear();
        }

        /// <summary>
        /// 現Cameraだけで使う有限world Boundsを適用します。透明Rendererのmapped sort中心と
        /// Local Particleの動的Boundsに使用し、描画終了時に
        /// <see cref="RestoreAllTransientWorldBounds"/>で完全復元します。
        /// </summary>
        internal static bool TryApplyTransientWorld(Renderer renderer, in Bounds worldBounds)
        {
            if (renderer == null)
            {
                return false;
            }

            if (!IsUsableWorldBounds(in worldBounds))
            {
                RestoreTransientWorld(renderer);
                return false;
            }

            // persistent sharedとCamera localの二重所有を許しません。
            RestoreSharedFailOpen(renderer);
            Restore(renderer);

            if (!s_TransientWorldRecords.TryGetValue(renderer, out TransientWorldRecord record))
            {
                record = new TransientWorldRecord
                {
                    Renderer = renderer,
                };
                s_TransientWorldRecords.Add(renderer, record);
            }

            if (record.IsApplied)
            {
                Bounds currentWorldBounds = renderer.bounds;
                if (!currentWorldBounds.Equals(record.AppliedWorldBounds))
                {
                    // 描画中に別ownerが値を書いた場合、その値を維持したままtransient所有を放棄します。
                    ForgetTransientWorldRecord(record);
                    return false;
                }

                if (BoundsContainsBounds(in currentWorldBounds, in worldBounds))
                {
                    return true;
                }
            }
            else
            {
                CaptureWorldBoundsOwnership(
                    renderer,
                    out record.OriginalWorldBounds,
                    out record.OriginalWorldBoundsWasCustom);
            }

            renderer.bounds = worldBounds;
            Bounds appliedWorldBounds = renderer.bounds;
            if (!AppliedBoundsAreUsable(in appliedWorldBounds, in worldBounds))
            {
                RestoreWorldBoundsOwnership(
                    renderer,
                    in record.OriginalWorldBounds,
                    record.OriginalWorldBoundsWasCustom);
                if (record.IsApplied)
                {
                    ForgetTransientWorldRecord(record);
                }
                return false;
            }

            record.AppliedWorldBounds = appliedWorldBounds;
            if (!record.IsApplied)
            {
                record.IsApplied = true;
                record.AppliedIndex = s_AppliedTransientWorldRecords.Count;
                s_AppliedTransientWorldRecords.Add(record);
            }

            return true;
        }

        /// <summary>
        /// 現Cameraで適用した全transient world Boundsを元のnative/custom所有権へ戻します。
        /// Camera描画終了、例外、Camera破棄の全境界から呼べる冪等APIです。
        /// </summary>
        internal static void RestoreAllTransientWorldBounds()
        {
            for (int index = s_AppliedTransientWorldRecords.Count - 1; index >= 0; index--)
            {
                RestoreTransientWorldRecordAt(index);
            }
        }
        /// <summary>指定Rendererだけを元Boundsへ戻します。Recordは次回適用のため再利用します。</summary>
        /// <param name="renderer">復元するRenderer。nullなら何もしません。</param>
        public static void Restore(Renderer renderer)
        {
            if (renderer == null || !s_Records.TryGetValue(renderer, out Record record) || !record.IsApplied)
            {
                return;
            }

            RestoreAppliedRecordAt(record.AppliedIndex);
        }

        /// <summary>
        /// Logical proxyなど別のBounds所有者へ移るとき、現在値を一切書き戻さずRadial適用状態を放棄します。
        /// 現在値は次回Radial適用時の復元先として保持します。
        /// </summary>
        public static void RelinquishPreservingCurrent(Renderer renderer)
        {
            if (renderer == null || !s_Records.TryGetValue(renderer, out Record record) || !record.IsApplied)
            {
                return;
            }

            RemoveAppliedRecordAt(record.AppliedIndex);
        }

        /// <summary>
        /// identity／非Radial Cameraへの遷移時に、適用中Boundsだけを元へ戻します。
        /// RecordとList容量は保持するため、次のRadial Cameraで再割当しません。
        /// </summary>
        public static void RestoreActiveBounds()
        {
            int restoreStart = s_ScopeRestoreWrites;
            for (int i = s_AppliedRecords.Count - 1; i >= 0; i--)
            {
                RestoreAppliedRecordAt(i);
            }

            s_ScopeDepth = 0;
            OmniPerformanceMarkers.PublishRadialBoundsWork(
                s_Records.Count,
                s_AppliedRecords.Count,
                0,
                0,
                0,
                s_ScopeRestoreWrites - restoreStart);
        }

        /// <summary>
        /// 未完了viewを破棄し、元Boundsへ完全復元してRecordも解放します。
        /// 例外、Scene unload、Assembly Reload、Editor終了の境界で使用します。
        /// </summary>
        public static void AbortScope()
        {
            RestoreForwardPhysicalBounds();
            for (int i = s_AppliedRecords.Count - 1; i >= 0; i--)
            {
                RestoreAppliedRecordAt(i);
            }

            s_AppliedRecords.Clear();
            s_Records.Clear();
            s_RendererScratch.Clear();
            s_ScopeDepth = 0;
        }

        /// <summary>全Rendererを元Boundsへ復元し、永続Recordも破棄します。</summary>
        public static void RestoreAll()
        {
            RestoreAllTransientWorldBounds();
            AbortScope();
            RestoreAllSharedFailOpen();
            s_TransientWorldRecords.Clear();
        }

        /// <summary>
        /// 登録元一覧から外れたRendererを復元し、再利用Recordからも除去します。
        /// 一時的なworld Boundsの記録も同じ条件で掃除します。
        /// dirty時専用で、Camera/Repaint Hot Pathからは呼びません。
        /// </summary>
        /// <param name="activeRenderers">引き続き登録されるRenderer集合。nullなら全破棄します。</param>
        public static void RestoreMissing(ISet<Renderer> activeRenderers)
        {
            if (activeRenderers == null)
            {
                RestoreAll();
                return;
            }

            s_RendererScratch.Clear();
            foreach (Renderer renderer in s_Records.Keys)
            {
                if (renderer == null || !activeRenderers.Contains(renderer))
                {
                    s_RendererScratch.Add(renderer);
                }
            }

            for (int i = 0; i < s_RendererScratch.Count; i++)
            {
                Renderer renderer = s_RendererScratch[i];
                if (renderer != null && s_Records.TryGetValue(renderer, out Record record) && record.IsApplied)
                {
                    RestoreAppliedRecordAt(record.AppliedIndex);
                }

                if (!ReferenceEquals(renderer, null))
                {
                    s_Records.Remove(renderer);
                }
            }

            s_RendererScratch.Clear();

            // 一時的なworld Boundsの記録は、描画の終わりに適用を解いても辞書に残します（次の適用で使い回すため）。
            // ここで掃除しないと、作っては壊した透明RendererやLocal Particleの分だけ増え続けます。
            foreach (Renderer renderer in s_TransientWorldRecords.Keys)
            {
                if (renderer == null || !activeRenderers.Contains(renderer))
                {
                    s_RendererScratch.Add(renderer);
                }
            }

            for (int i = 0; i < s_RendererScratch.Count; i++)
            {
                Renderer renderer = s_RendererScratch[i];
                if (ReferenceEquals(renderer, null))
                {
                    continue;
                }

                if (s_TransientWorldRecords.TryGetValue(renderer, out TransientWorldRecord transient) &&
                    transient.IsApplied)
                {
                    // 生きているRendererは元のworld Boundsへ戻し、壊れたRendererは適用中の一覧から外すだけです。
                    RestoreTransientWorldRecordAt(transient.AppliedIndex);
                }

                s_TransientWorldRecords.Remove(renderer);
            }

            s_RendererScratch.Clear();
        }

        /// <summary>指定Rendererが保守Boundsを適用中かを返します。</summary>
        public static bool IsApplied(Renderer renderer)
        {
            return renderer != null &&
                s_Records.TryGetValue(renderer, out Record record) &&
                record.IsApplied;
        }

        /// <summary>指定Rendererへ最後に適用したワールドBoundsを返します。</summary>
        public static bool TryGetAppliedBounds(Renderer renderer, out Bounds worldBounds)
        {
            if (renderer != null &&
                s_Records.TryGetValue(renderer, out Record record) &&
                record.IsApplied)
            {
                worldBounds = record.AppliedWorldBounds;
                return true;
            }

            worldBounds = default;
            return false;
        }

        /// <summary>現在のview revisionを返します。</summary>
        public static int CurrentScopeRevision => s_ScopeRevision;

        /// <summary>現在のRegistry診断値を返します。</summary>
        public static Diagnostics GetDiagnostics()
        {
            return new Diagnostics(
                s_Records.Count,
                s_AppliedRecords.Count,
                s_RecordCreationCount,
                s_BoundsWriteCount,
                s_BoundsWriteSkipCount,
                s_RestoreWriteCount,
                s_LastScopeTouchedCount,
                s_LastScopeMissingRestoreCount);
        }

        /// <summary>テストとProfiler基準取得のため、累積診断値だけを0へ戻します。</summary>
        internal static void ResetDiagnostics()
        {
            s_RecordCreationCount = 0;
            s_BoundsWriteCount = 0;
            s_BoundsWriteSkipCount = 0;
            s_RestoreWriteCount = 0;
            s_LastScopeTouchedCount = 0;
            s_LastScopeMissingRestoreCount = 0;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            RestoreAll();
            s_ScopeRevision = 0;
            ResetDiagnostics();
        }

        private static void TouchRecord(Record record)
        {
            if (record.TouchedScopeRevision == s_ScopeRevision)
            {
                return;
            }

            record.TouchedScopeRevision = s_ScopeRevision;
            s_ScopeTouchedCount++;
        }
        private static void RestoreAppliedRecordAt(int index)
        {
            if (index < 0 || index >= s_AppliedRecords.Count)
            {
                return;
            }

            Record record = s_AppliedRecords[index];
            EndForwardOverride(record);
            Renderer renderer = record.Renderer;
            if (renderer != null)
            {
                // 適用後に別ownerが値を書き換えていた場合、その新しい所有権を上書きしません。
                if (renderer.localBounds.Equals(record.AppliedLocalBounds))
                {
                    RestoreLocalBoundsOwnership(
                        renderer,
                        in record.OriginalLocalBounds,
                        record.OriginalLocalBoundsWasCustom);
                    s_RestoreWriteCount++;
                    s_ScopeRestoreWrites++;
                }
            }

            RemoveAppliedRecordAt(index);
        }

        private static void RemoveAppliedRecordAt(int index)
        {
            if (index < 0 || index >= s_AppliedRecords.Count)
            {
                return;
            }

            Record record = s_AppliedRecords[index];
            int lastIndex = s_AppliedRecords.Count - 1;
            Record last = s_AppliedRecords[lastIndex];
            s_AppliedRecords[index] = last;
            last.AppliedIndex = index;
            s_AppliedRecords.RemoveAt(lastIndex);
            record.AppliedIndex = -1;
            record.IsApplied = false;
        }

        private static void RestoreTransientWorld(Renderer renderer)
        {
            if (renderer == null ||
                !s_TransientWorldRecords.TryGetValue(renderer, out TransientWorldRecord record) ||
                !record.IsApplied)
            {
                return;
            }

            RestoreTransientWorldRecordAt(record.AppliedIndex);
        }

        private static void RestoreTransientWorldRecordAt(int index)
        {
            if (index < 0 || index >= s_AppliedTransientWorldRecords.Count)
            {
                return;
            }

            TransientWorldRecord record = s_AppliedTransientWorldRecords[index];
            Renderer renderer = record.Renderer;
            if (renderer != null && renderer.bounds.Equals(record.AppliedWorldBounds))
            {
                // 外部ownerの書込みが無い場合だけ、取得時と同じnative/custom所有権へ戻します。
                RestoreWorldBoundsOwnership(
                    renderer,
                    in record.OriginalWorldBounds,
                    record.OriginalWorldBoundsWasCustom);
            }

            ForgetTransientWorldRecord(record);
        }

        private static void ForgetTransientWorldRecord(TransientWorldRecord record)
        {
            if (record == null || !record.IsApplied)
            {
                return;
            }

            int index = record.AppliedIndex;
            int lastIndex = s_AppliedTransientWorldRecords.Count - 1;
            if (index < 0 || index > lastIndex)
            {
                record.AppliedIndex = -1;
                record.IsApplied = false;
                return;
            }

            TransientWorldRecord last = s_AppliedTransientWorldRecords[lastIndex];
            s_AppliedTransientWorldRecords[index] = last;
            last.AppliedIndex = index;
            s_AppliedTransientWorldRecords.RemoveAt(lastIndex);
            record.AppliedIndex = -1;
            record.IsApplied = false;
        }

        private static void CaptureLocalBoundsOwnership(
            Renderer renderer,
            out Bounds originalLocalBounds,
            out bool originalLocalBoundsWasCustom)
        {
            originalLocalBounds = renderer.localBounds;
            renderer.ResetLocalBounds();
            Bounds nativeLocalBounds = renderer.localBounds;
            originalLocalBoundsWasCustom = !originalLocalBounds.Equals(nativeLocalBounds);
            if (originalLocalBoundsWasCustom)
            {
                renderer.localBounds = originalLocalBounds;
            }
        }

        private static void RestoreLocalBoundsOwnership(
            Renderer renderer,
            in Bounds originalLocalBounds,
            bool originalLocalBoundsWasCustom)
        {
            if (originalLocalBoundsWasCustom)
            {
                renderer.localBounds = originalLocalBounds;
            }
            else
            {
                renderer.ResetLocalBounds();
            }
        }

        private static void CaptureWorldBoundsOwnership(
            Renderer renderer,
            out Bounds originalWorldBounds,
            out bool originalWorldBoundsWasCustom)
        {
            originalWorldBounds = renderer.bounds;
            renderer.ResetBounds();
            Bounds nativeWorldBounds = renderer.bounds;
            originalWorldBoundsWasCustom = !originalWorldBounds.Equals(nativeWorldBounds);
            if (originalWorldBoundsWasCustom)
            {
                renderer.bounds = originalWorldBounds;
            }
        }

        private static void RestoreWorldBoundsOwnership(
            Renderer renderer,
            in Bounds originalWorldBounds,
            bool originalWorldBoundsWasCustom)
        {
            if (originalWorldBoundsWasCustom)
            {
                renderer.bounds = originalWorldBounds;
            }
            else
            {
                renderer.ResetBounds();
            }
        }

        /// <summary>
        /// 指定した中心を保ったまま、coverageを包む最小のworld Boundsを作ります。
        /// 中心がcoverageの中心から離れた分だけ半径を広げ、floatの丸めで包めなくなる場合は
        /// 相対的な余裕を足します。作れない場合はfalseです。
        /// </summary>
        private static bool TryCreateCenterPreservingBounds(
            Vector3 center,
            in Bounds coverage,
            out Bounds bounds)
        {
            bounds = default;
            if (!IsFinite(center))
            {
                return false;
            }

            Vector3 offset = new(
                Mathf.Abs(center.x - coverage.center.x),
                Mathf.Abs(center.y - coverage.center.y),
                Mathf.Abs(center.z - coverage.center.z));
            Vector3 extents = (coverage.extents + offset) * 1.0001f;
            bounds = new Bounds(center, extents * 2.0f);
            return IsUsableWorldBounds(in bounds) && BoundsContainsBounds(in bounds, in coverage);
        }

        private static bool AppliedBoundsAreUsable(
            in Bounds appliedWorldBounds,
            in Bounds requestedWorldBounds)
        {
            return IsUsableWorldBounds(in appliedWorldBounds) &&
                BoundsContainsBounds(in appliedWorldBounds, in requestedWorldBounds);
        }

        private static bool BoundsContainsBounds(in Bounds container, in Bounds content)
        {
            Vector3 containerMinimum = container.min;
            Vector3 containerMaximum = container.max;
            Vector3 contentMinimum = content.min;
            Vector3 contentMaximum = content.max;
            return containerMinimum.x <= contentMinimum.x &&
                containerMinimum.y <= contentMinimum.y &&
                containerMinimum.z <= contentMinimum.z &&
                containerMaximum.x >= contentMaximum.x &&
                containerMaximum.y >= contentMaximum.y &&
                containerMaximum.z >= contentMaximum.z;
        }

        private static bool IsUsableWorldBounds(in Bounds bounds)
        {
            return IsFinite(bounds.center) && IsFinite(bounds.extents) &&
                bounds.extents.x > 0.0f && bounds.extents.y > 0.0f &&
                bounds.extents.z > 0.0f &&
                float.IsFinite(bounds.center.sqrMagnitude) &&
                float.IsFinite(bounds.extents.sqrMagnitude);
        }

        private static bool TryCreateLocalBounds(
            Transform transform,
            in Bounds worldBounds,
            out Bounds localBounds)
        {
            localBounds = default;
            if (transform == null || !HasUsableScale(transform.lossyScale))
            {
                return false;
            }

            Vector3 minimum = worldBounds.min;
            Vector3 maximum = worldBounds.max;
            if (!IsFinite(minimum) || !IsFinite(maximum))
            {
                return false;
            }

            Vector3 localMinimum = Vector3.positiveInfinity;
            Vector3 localMaximum = Vector3.negativeInfinity;
            for (int x = 0; x < 2; x++)
            {
                for (int y = 0; y < 2; y++)
                {
                    for (int z = 0; z < 2; z++)
                    {
                        Vector3 worldPoint = new Vector3(
                            x == 0 ? minimum.x : maximum.x,
                            y == 0 ? minimum.y : maximum.y,
                            z == 0 ? minimum.z : maximum.z);
                        Vector3 localPoint = transform.InverseTransformPoint(worldPoint);
                        if (!IsFinite(localPoint))
                        {
                            return false;
                        }

                        localMinimum = Vector3.Min(localMinimum, localPoint);
                        localMaximum = Vector3.Max(localMaximum, localPoint);
                    }
                }
            }

            Vector3 localCenter = (localMinimum + localMaximum) * 0.5f;
            Vector3 localExtents = (localMaximum - localMinimum) * 0.5f;
            localExtents += new Vector3(LocalBoundsPadding, LocalBoundsPadding, LocalBoundsPadding);
            if (!IsFinite(localCenter) || !IsFinite(localExtents) ||
                localExtents.x <= 0.0f || localExtents.y <= 0.0f || localExtents.z <= 0.0f)
            {
                return false;
            }

            localBounds = new Bounds(localCenter, localExtents * 2.0f);
            return IsFinite(localBounds.center) && IsFinite(localBounds.extents);
        }

        private static bool HasUsableScale(Vector3 lossyScale)
        {
            return float.IsFinite(lossyScale.x) && float.IsFinite(lossyScale.y) && float.IsFinite(lossyScale.z) &&
                Mathf.Abs(lossyScale.x) >= MinimumUsableLossyScale &&
                Mathf.Abs(lossyScale.y) >= MinimumUsableLossyScale &&
                Mathf.Abs(lossyScale.z) >= MinimumUsableLossyScale;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
