using Omni;
using Omni.Core;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// 親球の論理表面上へ、描画中カメラを向くTMPラベル姿勢を供給します。
/// Transformへ位置または回転を書き戻さず、GPU本体と同じLogicalRenderPoseを使用します。
/// </summary>
[ExecuteAlways]
public sealed class SphereLabelBillboard : MonoBehaviour,ILogicalRenderPoseProvider
{
    private const double MinimumDirectionLength=1.0e-24;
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
        Camera camera,in SceneViewLogicalRenderContext context,out LogicalRenderPose pose)
    {
        pose=default;
        Transform parent=this.transform.parent;
        if(camera==null||parent==null||
            !LogicalRenderPose.TryResolve(parent,out LogicalRenderPose spherePose)||
            !TryGetLogicalCameraPosition(camera,in context,out LogicalPosition3 cameraPosition)||
            !spherePose.TryGetRelative(cameraPosition,out double3 sphereFromCamera)||
            !TryNormalize(-sphereFromCamera,out double3 directionToCamera))
        {
            return false;
        }

        double determinant=math.determinant(spherePose.Basis);
        if(!double.IsFinite(determinant)||math.abs(determinant)<1.0e-300)
        {
            return false;
        }

        double3 localDirection=math.mul(math.inverse(spherePose.Basis),directionToCamera);
        if(!TryNormalize(localDirection,out localDirection))
        {
            return false;
        }

        double3 surfaceOffset=math.mul(spherePose.Basis,localDirection*0.5);
        if(!TryCreateBillboardBasis(
            directionToCamera,camera.transform.up,in spherePose.Basis,out double3x3 billboardBasis))
        {
            return false;
        }

        return spherePose.TryCreateWorldDerived(
            surfaceOffset,billboardBasis,this.transform,out pose);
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
        in double3 directionToCamera,Vector3 cameraUp,in double3x3 parentBasis,
        out double3x3 billboardBasis)
    {
        billboardBasis=double3x3.identity;
        double3 forward=-directionToCamera;
        double3 up=new double3(cameraUp.x,cameraUp.y,cameraUp.z);
        up-=forward*math.dot(up,forward);
        if(!TryNormalize(up,out up))
        {
            double3 fallback=new double3(0.0,1.0,0.0);
            if(math.abs(forward.y)>0.9)
            {
                fallback=new double3(1.0,0.0,0.0);
            }

            up=fallback-forward*math.dot(fallback,forward);
            if(!TryNormalize(up,out up))
            {
                return false;
            }
        }

        if(!TryNormalize(math.cross(up,forward),out double3 right))
        {
            return false;
        }

        up=math.cross(forward,right);
        double3 scale=new double3(
            math.length(parentBasis.c0),math.length(parentBasis.c1),math.length(parentBasis.c2));
        if(!math.all(math.isfinite(scale)))
        {
            return false;
        }

        billboardBasis=new double3x3(right*scale.x,up*scale.y,forward*scale.z);
        return math.all(math.isfinite(billboardBasis.c0))&&
            math.all(math.isfinite(billboardBasis.c1))&&
            math.all(math.isfinite(billboardBasis.c2));
    }

    // valueは値渡し(in不可)。呼び出し側にTryNormalize(x,out x)という自己代入形が複数あり、
    // in(参照)のままだとoutパラメータの先頭代入がinの読み取り前に同じ実体を0で潰してしまう
    // (実測: 常にfalseを返し続けていた不具合)。値渡しならこの別名化が起きない。
    private static bool TryNormalize(double3 value,out double3 normalized)
    {
        normalized=double3.zero;
        double maximum=math.cmax(math.abs(value));
        if(!double.IsFinite(maximum)||maximum<=MinimumDirectionLength)
        {
            return false;
        }

        double3 scaled=value/maximum;
        double length=math.length(scaled);
        if(!double.IsFinite(length)||length<=0.0)
        {
            return false;
        }

        normalized=scaled/length;
        return math.all(math.isfinite(normalized));
    }
}
