using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// 親球の論理表面上へ、描画中カメラを向くTMPラベル姿勢を供給します。
/// Transformへ位置または回転を書き戻さず、GPU本体と同じLogicalRenderPoseを使用します。
/// </summary>
[ExecuteAlways]
public sealed class SphereLabelBillboard : MonoBehaviour,ILogicalRenderPoseProvider
{
    private MeshRenderer m_LabelRenderer;

    private void OnEnable()
    {
        this.RegisterRenderer();
        RadialGlobalRenderSystem.MarkDirty();
    }

    private void OnDisable()
    {
        if(this.m_LabelRenderer!=null)
        {
            RadialGlobalRenderSystem.SetRigidAnchorWarp(this.m_LabelRenderer,false);
        }

        RadialGlobalRenderSystem.MarkDirty();
    }

    private void OnValidate()
    {
        this.RegisterRenderer();
        RadialGlobalRenderSystem.MarkDirty();
    }

    /// <summary>
    /// 球面アンカー、カメラ向き回転、親球の累積Scaleをカメラ単位の論理姿勢として返します。
    /// </summary>
    public bool TryGetLogicalRenderPose(
        Camera camera, in SceneViewLogicalRenderContext context, out LogicalRenderPose pose)
    {
        pose = default;
        Transform parent = this.transform.parent;
        if (camera == null ||
            parent == null ||
            !LogicalRenderPose.TryResolve(parent, out LogicalRenderPose spherePose) ||
            !TryGetLogicalCameraPosition(camera, in context, out LogicalPosition3 cameraPosition) ||
            !spherePose.TryGetRelative(cameraPosition, out LogicalVector3 sphereFromCamera) ||
            !LogicalVector3.TryNegate(sphereFromCamera, out LogicalVector3 directionToCamera) ||
            !LogicalVector3.TryNormalize(
                directionToCamera, out LogicalVector3 normalizedDirectionToCamera) ||
            !spherePose.Basis.TryInverse(out LogicalMatrix3x3 inverseSphereBasis) ||
            !LogicalMatrix3x3.TryMultiplyVector(
                inverseSphereBasis, normalizedDirectionToCamera, out LogicalVector3 localDirection) ||
            !LogicalVector3.TryNormalize(
                localDirection, out LogicalVector3 normalizedLocalDirection) ||
            !LogicalScalar.TryFromFloat(0.5f, out LogicalScalar half) ||
            !LogicalVector3.TryScale(
                normalizedLocalDirection, half, out LogicalVector3 halfLocalDirection) ||
            !LogicalMatrix3x3.TryMultiplyVector(
                spherePose.Basis, halfLocalDirection, out LogicalVector3 surfaceOffset) ||
            !TryCreateBillboardBasis(
                normalizedDirectionToCamera, camera.transform.up, spherePose.Basis,
                out LogicalMatrix3x3 billboardBasis))
        {
            return false;
        }

        return spherePose.TryCreateWorldDerived(
            surfaceOffset, billboardBasis, out pose);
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
        }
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
        in LogicalVector3 directionToCamera,
        Vector3 cameraUp,
        in LogicalMatrix3x3 parentBasis,
        out LogicalMatrix3x3 billboardBasis)
    {
        billboardBasis = LogicalMatrix3x3.Identity;
        if (!LogicalVector3.TryNegate(directionToCamera, out LogicalVector3 forward) ||
            !LogicalVector3.TryFromFloat3(
                new float3(cameraUp.x, cameraUp.y, cameraUp.z), out LogicalVector3 cameraUpLogical) ||
            !TryRejectForwardComponent(cameraUpLogical, forward, out LogicalVector3 rejectedUp))
        {
            return false;
        }

        LogicalVector3 up;
        if (!LogicalVector3.TryNormalize(rejectedUp, out up))
        {
            LogicalVector3 fallback = new LogicalVector3(
                LogicalScalar.Zero, LogicalScalar.One, LogicalScalar.Zero);
            if (!LogicalScalar.TryFromFloat(0.9f, out LogicalScalar verticalThreshold) ||
                !LogicalScalar.TryNegate(verticalThreshold, out LogicalScalar negativeVerticalThreshold))
            {
                return false;
            }

            if (forward.Y > verticalThreshold || forward.Y < negativeVerticalThreshold)
            {
                fallback = new LogicalVector3(
                    LogicalScalar.One, LogicalScalar.Zero, LogicalScalar.Zero);
            }

            if (!TryRejectForwardComponent(
                    fallback, forward, out LogicalVector3 fallbackRejectedUp) ||
                !LogicalVector3.TryNormalize(fallbackRejectedUp, out up))
            {
                return false;
            }
        }

        if (!LogicalVector3.TryCross(up, forward, out LogicalVector3 right) ||
            !LogicalVector3.TryNormalize(right, out LogicalVector3 normalizedRight) ||
            !LogicalVector3.TryCross(
                forward, normalizedRight, out LogicalVector3 orthogonalUp))
        {
            return false;
        }

        LogicalVector3 parentX = new LogicalVector3(
            parentBasis.M00, parentBasis.M10, parentBasis.M20);
        LogicalVector3 parentY = new LogicalVector3(
            parentBasis.M01, parentBasis.M11, parentBasis.M21);
        LogicalVector3 parentZ = new LogicalVector3(
            parentBasis.M02, parentBasis.M12, parentBasis.M22);
        if (!LogicalVector3.TryLength(parentX, out LogicalScalar scaleX) ||
            !LogicalVector3.TryLength(parentY, out LogicalScalar scaleY) ||
            !LogicalVector3.TryLength(parentZ, out LogicalScalar scaleZ) ||
            !LogicalVector3.TryScale(normalizedRight, scaleX, out LogicalVector3 rightColumn) ||
            !LogicalVector3.TryScale(orthogonalUp, scaleY, out LogicalVector3 upColumn) ||
            !LogicalVector3.TryScale(forward, scaleZ, out LogicalVector3 forwardColumn))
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
    /// <paramref name="value"/>から<paramref name="forward"/>方向の射影を引きます。
    /// Unityカメラのupをラベル用のLogical直交基底へ持ち込むときに使います。
    /// </summary>
    private static bool TryRejectForwardComponent(
        in LogicalVector3 value,
        in LogicalVector3 forward,
        out LogicalVector3 result)
    {
        result = LogicalVector3.Zero;
        return LogicalVector3.TryDot(value, forward, out LogicalScalar projection) &&
            LogicalVector3.TryScale(forward, projection, out LogicalVector3 forwardComponent) &&
            LogicalVector3.TrySubtract(value, forwardComponent, out result);
    }
}
