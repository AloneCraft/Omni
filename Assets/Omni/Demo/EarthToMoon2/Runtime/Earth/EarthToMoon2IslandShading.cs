using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2.unityのEarthRootに付き、カメラごとに島の近景描画(Shaders/Common/E2IslandSurface.hlsl)の基準を設定します。
    /// カメラのLogical位置を地球中心からの差分としてdoubleで求め、島の東・北・上の平面座標だけをfloatにして渡します。
    /// シェーダーはこれに画素のLogicalカメラ相対位置を足すので、巨大な絶対座標をfloatへ変換しません。
    /// Logical位置を解決できないカメラには無効(w=0)を渡し、島を描かずに地球の画像のまま表示します。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2IslandShading:MonoBehaviour{
        private static readonly int CameraId=Shader.PropertyToID("_E2IslandCamera");
        private static readonly int EastId=Shader.PropertyToID("_E2IslandEast");
        private static readonly int NorthId=Shader.PropertyToID("_E2IslandNorth");
        private static readonly int UpId=Shader.PropertyToID("_E2IslandUp");
        /// <summary>診断用: 最後に設定したカメラ名と島平面座標(w=1で有効)です。</summary>
        public static string LastCamera{get;private set;}
        public static Vector4 LastIslandCamera{get;private set;}

        private void OnEnable(){
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
        }
        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            Shader.SetGlobalVector(CameraId,Vector4.zero);
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            // EarthRootの親(LogicalWorld)は回転しない前提で、島の軸は地上フレーム(EarthRotation)から求めます。
            // 地上フレームの+Xは西、+Zは南、+Yは上です(EarthToMoon2RideModel.EarthPoint)。
            Quaternion ground=EarthToMoon2RideModel.EarthRotation;
            Vector3 east=ground*Vector3.left,north=ground*Vector3.back,up=ground*Vector3.up;
            double radius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);
            Shader.SetGlobalVector(EastId,east);
            Shader.SetGlobalVector(NorthId,north);
            Shader.SetGlobalVector(UpId,new Vector4(up.x,up.y,up.z,(float)radius));
            Vector4 value=Vector4.zero;
            if(TryGetEye(camera,out L.Position3 eye)&&
                L.RenderPose.TryResolve(this.transform,out L.RenderPose center)&&center.TryGetPosition(out L.Position3 earth)&&
                L.Position3.TryDifference(eye,earth,out L.Vector3 d)){
                double x=EarthToMoon2Math.Read(d.X),y=EarthToMoon2Math.Read(d.Y),z=EarthToMoon2Math.Read(d.Z);
                double e=x*east.x+y*east.y+z*east.z,n=x*north.x+y*north.y+z*north.z,u=x*up.x+y*up.y+z*up.z;
                value=new Vector4((float)e,(float)n,(float)(u-radius),1);
            }
            Shader.SetGlobalVector(CameraId,value);
            LastCamera=camera.name;LastIslandCamera=value;
        }

        /// <summary>RadialGlobalRenderSystemと同じ順序(Scene Viewの仮想論理視点、次にTransformのLogical姿勢)で視点を解決します。</summary>
        private static bool TryGetEye(Camera camera,out L.Position3 eye){
            eye=default;
            var provider=RadialGlobalRenderSystem.SceneViewContextProvider;
            if(provider!=null){
                L.SceneViewRenderContext logical=provider(camera);
                if(logical.IsActive&&logical.TryGetCameraPosition(camera.transform,out eye)){return true;}
            }
            return L.RenderPose.TryResolve(camera.transform,out L.RenderPose pose)&&pose.TryGetPosition(out eye);
        }
    }
}
