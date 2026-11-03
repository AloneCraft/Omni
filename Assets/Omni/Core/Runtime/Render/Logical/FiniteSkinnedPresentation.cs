using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// Asteria の runtime actor root など、巨大な Unity 祖先を持たない専用骨格だけを
    /// 有限 native 空間で更新する明示 opt-in です。Logical raw 姿勢は変更しません。
    /// </summary>
    /// <remarks>
    /// Scene root の Logical Transform と、その plain FBX 子階層専用です。
    /// Site への論理 anchor と world 姿勢の合成は actor owner が保持します。
    /// 巨大な Unity 親の逆変換相殺、Cloth、VFX、入れ子の Logical owner は対応に含めません。
    /// 可視性の外部操作は Renderer.enabled、共同抑止は suppression registry の lease を使います。
    /// lease 中の forceRenderingOff への非参加 writer の直接代入は識別・復元できません。
    /// </remarks>
    [ExecuteAlways]
    [DefaultExecutionOrder(-32000)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Omni.Logical.Transform))]
    public sealed class FiniteSkinnedPresentation : MonoBehaviour
    {
        private sealed class RendererState
        {
            internal readonly SkinnedMeshRenderer Renderer;
            internal readonly bool UpdateWhenOffscreen;
            internal readonly bool ForceMatrixRecalculation;
            internal RadialRendererTransientSuppressionLease SuppressionLease;

            internal RendererState(SkinnedMeshRenderer renderer)
            {
                Renderer = renderer;
                UpdateWhenOffscreen = renderer.updateWhenOffscreen;
                ForceMatrixRecalculation = renderer.forceMatrixRecalculationPerRender;
            }
        }

        private static readonly Dictionary<SkinnedMeshRenderer, FiniteSkinnedPresentation> s_Owners = new();
        [NonSerialized] private readonly List<RendererState> m_Renderers = new();
        [NonSerialized] private readonly List<MonoBehaviour> m_PoseProviderScratch = new();
        [NonSerialized] private Omni.Logical.Transform m_Logical;
        [NonSerialized] private bool m_OwnsPresentation;
        [NonSerialized] private bool m_Ready;
        [NonSerialized] private string m_FailureReason;

        /// <summary>現在の opt-in 前提が成立している場合に true です。</summary>
        public bool IsReady => m_Ready && m_OwnsPresentation && m_Logical != null &&
            m_Logical.isActiveAndEnabled && transform.parent == null &&
            m_Logical.IsPresentationPlaceholderOwnedBy(this) &&
            (!m_Logical.IsPoseNeutralizedForFiniteProxy || m_Logical.IsPresentationPlaceholderApplied());

        /// <summary>前提が成立しなかった理由です。空なら初期化済みです。</summary>
        public string FailureReason => m_FailureReason;

        internal bool RequiresFinitePresentation => m_Logical != null && m_Logical.IsPoseNeutralizedForFiniteProxy;

        private void OnEnable()
        {
            // 同じmanaged instanceの再有効化でも、前回所有を先に冪等解放します。
            Release();
            m_Logical = GetComponent<Omni.Logical.Transform>();
            m_FailureReason = null;
            if (transform.parent != null || GetComponent<Renderer>() != null)
            {
                m_FailureReason = "FiniteSkinnedPresentation requires a dedicated scene root without a Renderer.";
                return;
            }
            if (m_Logical == null || !m_Logical.isActiveAndEnabled || m_Logical.HasPresentationPlaceholder)
            {
                m_FailureReason = m_Logical == null ? "The Logical root is missing." :
                    !m_Logical.isActiveAndEnabled ? "The Logical root is inactive or disabled." :
                    "Another presentation owner already exists.";
                return;
            }
            Omni.Logical.Transform[] logicals = GetComponentsInChildren<Omni.Logical.Transform>(true);
            if (logicals.Length != 1 || logicals[0] != m_Logical)
            {
                m_FailureReason = "Nested Logical owners cannot share this native skeleton presentation.";
                return;
            }
            SkinnedMeshRenderer[] renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length == 0)
            {
                m_FailureReason = "No SkinnedMeshRenderer exists under the dedicated actor root.";
                return;
            }
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is not SkinnedMeshRenderer)
                {
                    m_FailureReason = "Only an explicitly owned SkinnedMeshRenderer subtree is supported.";
                    return;
                }
            }
            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                if (renderer.sharedMesh == null || renderer.rootBone == null ||
                    !renderer.rootBone.IsChildOf(transform) || renderer.GetComponent<Cloth>() != null ||
                    s_Owners.ContainsKey(renderer))
                {
                    m_FailureReason = "A skin mesh, root bone, or exclusive subtree ownership is invalid.";
                    return;
                }
                if (HasPoseProviderInHierarchy(renderer.transform))
                {
                    m_FailureReason = "A camera-dependent render pose provider cannot own this finite skeleton.";
                    return;
                }
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null || !RadialMaterialContract.DeclaresRadialTransform(material))
                    {
                        m_FailureReason = "Every opted-in skin material must declare RadialTransform before enabling the owner.";
                        return;
                    }
                }
                foreach (global::UnityEngine.Transform bone in renderer.bones)
                {
                    if (bone == null || !bone.IsChildOf(transform))
                    {
                        m_FailureReason = "Every skin bone must belong to the dedicated finite actor root.";
                        return;
                    }
                }
            }

            // 専用 root に Renderer が無いため、同一 root を使う VFX anchor と共存しません。
            // 既存 owner の無いことを確認した後だけ既存 presentation API を所有します。
            if (!m_Logical.TryAcquirePresentationPlaceholder(this, global::UnityEngine.Vector3.zero))
            {
                m_FailureReason = "Another presentation owner acquired the dedicated actor root.";
                return;
            }
            m_OwnsPresentation = true;
            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                m_Renderers.Add(new RendererState(renderer));
                renderer.updateWhenOffscreen = true;
                renderer.forceMatrixRecalculationPerRender = true;
                s_Owners.Add(renderer, this);
            }
            m_Ready = true;
            RestoreOwnedSuppression();
            RadialGlobalRenderSystem.MarkDirty();
        }

        private void Update()
        {
            if (!m_Ready) return;
            if (transform.parent != null || GetComponent<Renderer>() != null ||
                m_Logical == null || !m_Logical.IsPresentationPlaceholderOwnedBy(this))
            {
                m_FailureReason = "The dedicated root hierarchy or presentation ownership changed.";
                Release();
                return;
            }
            // 次の animation 評価より前に維持します。raw setter からの Sync も同じ指定を使います。
            if (!m_Logical.TryAcquirePresentationPlaceholder(this, global::UnityEngine.Vector3.zero))
            {
                m_FailureReason = "Presentation ownership was preempted; automatic reacquisition is disabled.";
                Release();
            }
            else RestoreOwnedSuppression();
        }

        private void OnDisable() => Release();
        private void OnDestroy() => Release();

        private void Release()
        {
            m_Ready = false;
            foreach (RendererState state in m_Renderers)
            {
                SkinnedMeshRenderer renderer = state.Renderer;
                // Unity nullになったRendererもmanaged keyは残る。参照同一性で先に外す。
                if (!ReferenceEquals(renderer, null) &&
                    s_Owners.TryGetValue(renderer, out FiniteSkinnedPresentation owner) &&
                    ReferenceEquals(owner, this))
                    s_Owners.Remove(renderer);
                if (renderer != null)
                {
                    RenderProxyRegistry.Restore(renderer);
                    RadialRendererBoundsRegistry.Restore(renderer);
                    if (renderer.updateWhenOffscreen) renderer.updateWhenOffscreen = state.UpdateWhenOffscreen;
                    if (renderer.forceMatrixRecalculationPerRender)
                        renderer.forceMatrixRecalculationPerRender = state.ForceMatrixRecalculation;
                }
                RadialRendererSuppressionRegistry.ReleaseTransient(state.SuppressionLease);
                state.SuppressionLease = default;
            }
            m_Renderers.Clear();
            if (m_OwnsPresentation && m_Logical != null) m_Logical.TryReleasePresentationPlaceholder(this);
            m_OwnsPresentation = false;
            RadialGlobalRenderSystem.MarkDirty();
        }

        internal static bool TryGetOwner(Renderer renderer, out FiniteSkinnedPresentation owner)
        {
            owner = null;
            return renderer is SkinnedMeshRenderer skinned &&
                s_Owners.TryGetValue(skinned, out owner) && owner != null && owner.IsReady;
        }

        /// <summary>DontSave runtime root の明示登録分だけを cold-path の対象収集へ追加します。</summary>
        internal static void AppendRenderers(List<Renderer> destination)
        {
            foreach (KeyValuePair<SkinnedMeshRenderer, FiniteSkinnedPresentation> pair in s_Owners)
                if (pair.Key != null && pair.Value != null && pair.Value.IsReady) destination.Add(pair.Key);
        }

        // 有限骨格はカメラ間ではowner bitで抑止する。Renderer.enabledには触れない。
        internal static void RestoreDefaultSuppression()
        {
            foreach (KeyValuePair<SkinnedMeshRenderer, FiniteSkinnedPresentation> pair in s_Owners)
                if (pair.Key != null && pair.Value != null)
                    pair.Value.RestoreDefaultSuppression(pair.Key);
        }

        /// <summary>影用の専用root配置を許すCameraからの距離（m）。骨行列のfloat精度を保つための上限です。</summary>
        private const float ShadowPlacementMaxDistance = 1.0e4f;

        /// <summary>
        /// 影を落とす追加ライト（Spot／Point）がある間だけ、専用rootのnative位置を描画Cameraの物理位置
        /// （native Camera位置 + Logical相対位置）へ置きます。それ以外は原点に戻します。
        /// </summary>
        /// <remarks>
        /// URPは追加ライトの影のcasterを、Unity Transformの位置で光の錐台と照合します。rootが原点
        /// （安全域外ではnative Cameraの位置）のままだと、Spotの円錐がCameraを含まない限り影から外れます
        /// （SHADOW-HUGE-001）。描画はrootBone基準のskin頂点とLogical姿勢を使うため、rootの平行移動は
        /// 描画位置を変えません。<see cref="Update"/>が毎フレーム原点へ戻すので、Cameraごとに置き直します。
        /// </remarks>
        internal void PlaceForAdditionalLightShadows(Camera camera)
        {
            if (!IsReady || camera == null || !m_Logical.IsPoseNeutralizedForFiniteProxy) return;
            global::UnityEngine.Vector3 pivot = global::UnityEngine.Vector3.zero;
            if (RadialGlobalRenderSystem.HasShadowedAdditionalLightForBounds() &&
                RadialLightProxy.TryGetPhysicalPosition(transform, camera, out global::UnityEngine.Vector3 physical) &&
                (physical - camera.transform.position).sqrMagnitude <=
                    ShadowPlacementMaxDistance * ShadowPlacementMaxDistance)
                pivot = physical;
            m_Logical.TryAcquirePresentationPlaceholder(this, pivot);
        }

        internal void RevealForRadialCamera(SkinnedMeshRenderer renderer)
        {
            if (!IsReady || renderer == null) return;
            foreach (RendererState state in m_Renderers)
                if (state.Renderer == renderer)
                {
                    RadialRendererSuppressionRegistry.ReleaseTransient(state.SuppressionLease);
                    state.SuppressionLease = default;
                    return;
                }
        }

        private void RestoreOwnedSuppression()
        {
            foreach (RendererState state in m_Renderers)
                RestoreDefaultSuppression(state.Renderer);
        }

        private void RestoreDefaultSuppression(SkinnedMeshRenderer renderer)
        {
            if (renderer == null) return;
            foreach (RendererState state in m_Renderers)
            {
                if (!ReferenceEquals(state.Renderer, renderer)) continue;
                if (RequiresFinitePresentation)
                    state.SuppressionLease = RadialRendererSuppressionRegistry.AcquireTransient(
                        renderer, RadialTransientSuppressionOwner.FiniteSkinned);
                else
                {
                    RadialRendererSuppressionRegistry.ReleaseTransient(state.SuppressionLease);
                    state.SuppressionLease = default;
                }
                return;
            }
        }

        private bool HasPoseProviderInHierarchy(global::UnityEngine.Transform leaf)
        {
            for (global::UnityEngine.Transform current = leaf; current != null; current = current.parent)
            {
                m_PoseProviderScratch.Clear();
                current.GetComponents(m_PoseProviderScratch);
                foreach (MonoBehaviour behaviour in m_PoseProviderScratch)
                    if (behaviour is IRenderPoseProvider)
                    {
                        m_PoseProviderScratch.Clear();
                        return true;
                    }
                if (current == transform) break;
            }
            m_PoseProviderScratch.Clear();
            return false;
        }

        /// <summary>GPU描画姿勢と、従来のfull rootBone Bounds姿勢を別々に解決します。</summary>
        internal bool TryResolveState(SkinnedMeshRenderer renderer, out RenderPose drawPose,
            out PhysicalSafetyResult safety)
        {
            drawPose = default;
            safety = default;
            if (!IsReady || renderer == null || renderer.rootBone == null ||
                HasPoseProviderInHierarchy(renderer.transform) ||
                SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D12 ||
                !TryGetNativeBoneColumnScales(renderer, out Vector3 nativeScale) ||
                !RenderPose.TryResolve(renderer.rootBone, out RenderPose boundsPose) ||
                !boundsPose.PrecisionGuaranteed ||
                !TryRemoveNativeScale(in boundsPose.Basis, in nativeScale, out Matrix3x3 drawBasis) ||
                !RenderPose.TryCreate(in boundsPose.Position, in drawBasis, true, out drawPose) ||
                !RadialRendererBoundsRegistry.TryGetSharedFailOpenSourceLocalBounds(renderer, out Bounds sourceLocalBounds))
                return false;
            return EvaluateBounds(in boundsPose, in sourceLocalBounds, out safety);
        }

        // D3D12のAndroid/Mech 21 Rendererで、GPU入力basisとrootBoneの正規化列の対応を観測した。
        // nativeの列長だけを補正し、Logical raw値と正本basisは変えない。他backendの保証へ拡張しない。
        private bool TryGetNativeBoneColumnScales(SkinnedMeshRenderer renderer, out Vector3 nativeScale)
        {
            nativeScale = default;
            Vector3 logicalScale = m_Logical.LocalScale;
            if (logicalScale.X <= Scalar.Zero || !logicalScale.X.Equals(logicalScale.Y) ||
                !logicalScale.X.Equals(logicalScale.Z)) return false;
            int depth = 0;
            bool foundOwner = false;
            for (global::UnityEngine.Transform current = renderer.rootBone; current != null; current = current.parent)
            {
                if (++depth > 256) return false;
                global::UnityEngine.Vector3 s = current.localScale;
                global::UnityEngine.Quaternion q = current.localRotation;
                if (!float.IsFinite(s.x) || !float.IsFinite(s.y) || !float.IsFinite(s.z) ||
                    s.x <= 0f || s.y <= 0f || s.z <= 0f || !float.IsFinite(q.x) ||
                    !float.IsFinite(q.y) || !float.IsFinite(q.z) || !float.IsFinite(q.w)) return false;
                if (current == transform) { foundOwner = true; break; }
            }
            if (!foundOwner) return false;
            global::UnityEngine.Matrix4x4 m = renderer.rootBone.localToWorldMatrix;
            double x0 = m.m00, x1 = m.m10, x2 = m.m20;
            double y0 = m.m01, y1 = m.m11, y2 = m.m21;
            double z0 = m.m02, z1 = m.m12, z2 = m.m22;
            double x = System.Math.Sqrt(x0*x0 + x1*x1 + x2*x2);
            double y = System.Math.Sqrt(y0*y0 + y1*y1 + y2*y2);
            double z = System.Math.Sqrt(z0*z0 + z1*z1 + z2*z2);
            if (double.IsNaN(x) || double.IsInfinity(x) || x <= 0.0 ||
                double.IsNaN(y) || double.IsInfinity(y) || y <= 0.0 ||
                double.IsNaN(z) || double.IsInfinity(z) || z <= 0.0) return false;
            // 1e-4 は観測された float 誤差を包含する試験用 guard であり精度保証ではない。
            const double tolerance = 1e-4;
            double max = System.Math.Max(x, System.Math.Max(y, z));
            double min = System.Math.Min(x, System.Math.Min(y, z));
            if (max - min > max * tolerance ||
                System.Math.Abs((x0*y0 + x1*y1 + x2*y2) / x / y) > tolerance ||
                System.Math.Abs((x0*z0 + x1*z1 + x2*z2) / x / z) > tolerance ||
                System.Math.Abs((y0*z0 + y1*z1 + y2*z2) / y / z) > tolerance) return false;
            double determinant = x0 * (y1*z2-y2*z1) - y0 * (x1*z2-x2*z1) + z0 * (x1*y2-x2*y1);
            if (double.IsNaN(determinant) || double.IsInfinity(determinant) || determinant <= 0.0 ||
                !Scalar.TryFromDouble(x, out Scalar sx) || !Scalar.TryFromDouble(y, out Scalar sy) ||
                !Scalar.TryFromDouble(z, out Scalar sz) || sx <= Scalar.Zero || sy <= Scalar.Zero || sz <= Scalar.Zero)
                return false;
            nativeScale = new Vector3(sx, sy, sz);
            return true;
        }

        private static bool TryRemoveNativeScale(in Matrix3x3 b, in Vector3 scale, out Matrix3x3 result)
        {
            result = default;
            if (!Scalar.TryDivide(b.M00, scale.X, out Scalar a00) || !Scalar.TryDivide(b.M01, scale.Y, out Scalar a01) ||
                !Scalar.TryDivide(b.M02, scale.Z, out Scalar a02) || !Scalar.TryDivide(b.M10, scale.X, out Scalar a10) ||
                !Scalar.TryDivide(b.M11, scale.Y, out Scalar a11) || !Scalar.TryDivide(b.M12, scale.Z, out Scalar a12) ||
                !Scalar.TryDivide(b.M20, scale.X, out Scalar a20) || !Scalar.TryDivide(b.M21, scale.Y, out Scalar a21) ||
                !Scalar.TryDivide(b.M22, scale.Z, out Scalar a22)) return false;
            result = new Matrix3x3(a00, a01, a02, a10, a11, a12, a20, a21, a22);
            return true;
        }

        private static bool EvaluateBounds(in RenderPose boundsPose, in Bounds localBounds, out PhysicalSafetyResult safety)
        {
            safety = PhysicalSafety.Evaluate(in boundsPose, in localBounds);
            return true;
        }
    }
}
