using Omni;
using Omni.BatchRendering;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// 親球の論理表面上へ、描画中カメラを向くTMPラベル姿勢を供給します。
/// Transformへ位置または回転を書き戻さず、GPU本体と同じLogicalRenderPoseを使用します。
/// </summary>
[ExecuteAlways]
public sealed class SphereLabelBillboard : MonoBehaviour,
    ILogicalRenderPoseProvider,IRadialBatchCameraFacingLabelProvider
{
    private MeshRenderer m_LabelRenderer;
    private RadialBatchInstanceHandle m_BatchHandle;
#if UNITY_EDITOR
    private bool m_ValidationRegistrationScheduled;
#endif

    private void OnEnable()
    {
        this.RegisterRenderer();
        RadialGlobalRenderSystem.MarkDirty();
    }

    private void OnDisable()
    {
        if(this.m_BatchHandle.IsValid)
        {
            RadialBatchRendererRegistry.Unregister(this.m_BatchHandle);
            this.m_BatchHandle=default;
        }

        if(this.m_LabelRenderer!=null)
        {
            RadialGlobalRenderSystem.SetRigidAnchorWarp(this.m_LabelRenderer,false);
        }

        RadialGlobalRenderSystem.MarkDirty();
    }

    /// <summary>
    /// BRGへ親球の論理中心・基底だけを渡します。球面アンカーとカメラ正対姿勢は
    /// Shaderが共有カメラpacketから算出するため、Scene/Game/Lightの描画順に依存しません。
    /// </summary>
    public bool TryGetBatchAnchorPose(out LogicalRenderPose pose)
    {
        Transform parent=this.transform.parent;
        if(parent==null)
        {
            pose=default;
            return false;
        }

        return LogicalRenderPose.TryResolve(parent,out pose);
    }

    private void OnValidate()
    {
#if UNITY_EDITOR
        // OnValidateはAddComponent直後のOnDidAddComponentからも同期的に呼ばれるため、
        // ここでそのままRegisterRendererを呼ぶとOnEnableより前の未初期化状態で
        // 登録してしまう。EditorApplication.delayCallへ一度だけ遅延させ、
        // 安全なEditor更新境界まで実登録を待つ。
        if (!this.m_ValidationRegistrationScheduled)
        {
            this.m_ValidationRegistrationScheduled = true;
            EditorApplication.delayCall += this.DeferredValidateRegistration;
        }
#else
        this.RegisterRenderer();
        RadialGlobalRenderSystem.MarkDirty();
#endif
    }

#if UNITY_EDITOR
    private void DeferredValidateRegistration()
    {
        this.m_ValidationRegistrationScheduled = false;
        if (this == null || !this.isActiveAndEnabled)
        {
            return;
        }

        this.RegisterRenderer();
        RadialGlobalRenderSystem.MarkDirty();
    }
#endif

    /// <summary>
    /// 球面アンカー、カメラ向き回転、親球の累積Scaleをカメラ単位の論理姿勢として返します。
    /// </summary>
    public bool TryGetLogicalRenderPose(
        Camera camera, in SceneViewLogicalRenderContext context, out LogicalRenderPose pose)
    {
        pose = default;
        Transform parent = this.transform.parent;
        if (camera == null || parent == null)
        {
            return false;
        }

        if (!LogicalRenderPose.TryResolve(parent, out LogicalRenderPose spherePose))
        {
            return false;
        }

        if (!TryGetLogicalCameraPosition(
                camera, in context, out LogicalPosition3 cameraPosition))
        {
            return false;
        }

        if (!spherePose.TryGetRelative(
                cameraPosition, out LogicalVector3 sphereFromCamera))
        {
            return false;
        }

        if (!LogicalVector3.TryNegate(
                sphereFromCamera, out LogicalVector3 directionToCamera))
        {
            return false;
        }

        if (!TryGetNormalizedDirection(
                directionToCamera, out float3 normalizedDirectionToCamera))
        {
            return false;
        }

        if (!RadialTransform.TryEncodeBasis(
                spherePose.Basis, out float3x3 sphereBasis, out int basisExponent))
        {
            return false;
        }

        if (!TryGetNormalizedLocalDirection(
                sphereBasis, normalizedDirectionToCamera, out float3 normalizedLocalDirection))
        {
            return false;
        }

        if (!TryCreateLogicalVector(
                math.mul(sphereBasis, normalizedLocalDirection * 0.5f),
                basisExponent,
                out LogicalVector3 surfaceOffset))
        {
            return false;
        }

        if (!TryCreateBillboardBasis(
                normalizedDirectionToCamera, camera.transform.up, sphereBasis, basisExponent,
                out LogicalMatrix3x3 billboardBasis))
        {
            return false;
        }

        if (!spherePose.TryCreateWorldDerived(
                surfaceOffset, billboardBasis, out pose))
        {
            return false;
        }

        return true;
    }

    private void RegisterRenderer()
    {
        if(this.m_LabelRenderer==null)
        {
            this.m_LabelRenderer=this.GetComponent<MeshRenderer>();
        }

        if(this.m_LabelRenderer!=null)
        {
            RadialGlobalRenderSystem.SetRigidAnchorWarp(this.m_LabelRenderer,true);
            if(!this.m_BatchHandle.IsValid)
            {
                this.m_BatchHandle=RadialBatchRendererRegistry.Register(
                    this.m_LabelRenderer);
            }
        }
    }

    /// <summary>
    /// Scene読込後の診断Bootstrapから、既存Handleを壊さず登録済み状態だけを保証します。
    /// </summary>
    internal void RefreshBatchRegistration()
    {
        this.RegisterRenderer();
    }

    private static bool TryGetNormalizedDirection(
        in LogicalVector3 value,
        out float3 direction)
    {
        direction = float3.zero;
        if (!RadialTransform.TryEncodeRelativeVector(
                value, out Vector3 mantissa, out _) ||
            !IsFinite(mantissa))
        {
            return false;
        }

        float lengthSquared = math.lengthsq((float3)mantissa);
        if (!float.IsFinite(lengthSquared) || lengthSquared <= math.FLT_MIN_NORMAL)
        {
            return false;
        }

        direction = math.normalize((float3)mantissa);
        return math.all(math.isfinite(direction));
    }

    private static bool TryGetNormalizedLocalDirection(
        in float3x3 basis,
        in float3 worldDirection,
        out float3 localDirection)
    {
        localDirection = float3.zero;
        float determinant = math.determinant(basis);
        if (!float.IsFinite(determinant) || math.abs(determinant) <= math.FLT_MIN_NORMAL)
        {
            return false;
        }

        float3 candidate = math.mul(math.inverse(basis), worldDirection);
        float lengthSquared = math.lengthsq(candidate);
        if (!math.all(math.isfinite(candidate)) ||
            !float.IsFinite(lengthSquared) ||
            lengthSquared <= math.FLT_MIN_NORMAL)
        {
            return false;
        }

        localDirection = math.normalize(candidate);
        return math.all(math.isfinite(localDirection));
    }

    private static bool TryGetLogicalCameraPosition(
        Camera camera,in SceneViewLogicalRenderContext context,
        out LogicalPosition3 cameraPosition)
    {
        cameraPosition=LogicalPosition3.Zero;
        if(context.IsActive&&
            context.TryGetLogicalCameraPosition(camera.transform,out cameraPosition))
        {
            return true;
        }

        if(!LogicalRenderPose.TryResolve(
            camera.transform,out LogicalRenderPose cameraPose))
        {
            return false;
        }

        return cameraPose.TryGetLogicalPosition(out cameraPosition);
    }

    private static bool TryCreateBillboardBasis(
        in float3 directionToCamera,
        Vector3 cameraUp,
        in float3x3 parentBasis,
        int basisExponent,
        out LogicalMatrix3x3 billboardBasis)
    {
        billboardBasis = LogicalMatrix3x3.Identity;
        float3 forward = -directionToCamera;
        float3 cameraUpFloat = new float3(cameraUp.x, cameraUp.y, cameraUp.z);
        float3 rejectedUp = cameraUpFloat - (forward * math.dot(cameraUpFloat, forward));
        if (!math.all(math.isfinite(rejectedUp)))
        {
            return false;
        }

        float3 up;
        float upLengthSquared = math.lengthsq(rejectedUp);
        if (!float.IsFinite(upLengthSquared) || upLengthSquared <= math.FLT_MIN_NORMAL)
        {
            float3 fallback = math.abs(forward.y) > 0.9f
                ? new float3(1f, 0f, 0f)
                : new float3(0f, 1f, 0f);
            rejectedUp = fallback - (forward * math.dot(fallback, forward));
            upLengthSquared = math.lengthsq(rejectedUp);
            if (!float.IsFinite(upLengthSquared) ||
                upLengthSquared <= math.FLT_MIN_NORMAL)
            {
                return false;
            }
        }

        up = math.normalize(rejectedUp);
        float3 right = math.cross(up, forward);
        float rightLengthSquared = math.lengthsq(right);
        if (!float.IsFinite(rightLengthSquared) ||
            rightLengthSquared <= math.FLT_MIN_NORMAL)
        {
            return false;
        }

        right = math.normalize(right);
        float3 orthogonalUp = math.cross(forward, right);
        float3 parentScale = new float3(
            math.length(parentBasis.c0),
            math.length(parentBasis.c1),
            math.length(parentBasis.c2));
        if (!math.all(math.isfinite(parentScale)) ||
            math.any(parentScale <= math.FLT_MIN_NORMAL) ||
            !TryCreateLogicalVector(
                right * parentScale.x, basisExponent, out LogicalVector3 rightColumn) ||
            !TryCreateLogicalVector(
                orthogonalUp * parentScale.y, basisExponent, out LogicalVector3 upColumn) ||
            !TryCreateLogicalVector(
                forward * parentScale.z, basisExponent, out LogicalVector3 forwardColumn))
        {
            return false;
        }

        billboardBasis = new LogicalMatrix3x3(
            rightColumn.X, upColumn.X, forwardColumn.X,
            rightColumn.Y, upColumn.Y, forwardColumn.Y,
            rightColumn.Z, upColumn.Z, forwardColumn.Z);
        return true;
    }

    /// <summary>
    /// 共通指数を除いた有限floatベクトルをLogicalへ戻します。
    /// 球中心から表面までの局所offsetと、カメラ向きBasis列だけに使用し、
    /// 巨大な絶対座標は復元しません。
    /// </summary>
    private static bool TryCreateLogicalVector(
        in float3 mantissa,
        int exponent,
        out LogicalVector3 result)
    {
        result = LogicalVector3.Zero;
        if (!math.all(math.isfinite(mantissa)) ||
            !LogicalScalar.TryFromFloat(mantissa.x, out LogicalScalar x) ||
            !LogicalScalar.TryFromFloat(mantissa.y, out LogicalScalar y) ||
            !LogicalScalar.TryFromFloat(mantissa.z, out LogicalScalar z) ||
            !LogicalScalar.TryScaleByPowerOfTwo(x, exponent, out LogicalScalar scaledX) ||
            !LogicalScalar.TryScaleByPowerOfTwo(y, exponent, out LogicalScalar scaledY) ||
            !LogicalScalar.TryScaleByPowerOfTwo(z, exponent, out LogicalScalar scaledZ))
        {
            return false;
        }

        result = new LogicalVector3(scaledX, scaledY, scaledZ);
        return true;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
}
