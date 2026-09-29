using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon.unityのEarthRootに付き、カメラごとに島の近景描画(Shaders/Common/E2IslandSurface.hlsl)の基準を設定します。
    /// カメラのLogical位置を地球中心からの差分としてdoubleで求め、島の東・北・上の平面座標だけをfloatにして渡します。
    /// シェーダーはこれに画素のLogicalカメラ相対位置を足すので、巨大な絶対座標をfloatへ変換しません。
    /// Logical位置を解決できないカメラには無効(w=0)を渡し、島を描かずに地球の画像のまま表示します。
    /// 月面の近景(Shaders/Common/E2LunarSurface.hlsl)のために、到着施設を原点とする月面座標も同じ方法で渡します。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EarthToMoonIslandShading:MonoBehaviour{
        private static readonly int CameraId=Shader.PropertyToID("_E2IslandCamera");
        private static readonly int EastId=Shader.PropertyToID("_E2IslandEast");
        private static readonly int NorthId=Shader.PropertyToID("_E2IslandNorth");
        private static readonly int UpId=Shader.PropertyToID("_E2IslandUp");
        private static readonly int MoonCameraId=Shader.PropertyToID("_E2MoonCamera");
        private static readonly int MoonEastId=Shader.PropertyToID("_E2MoonEast");
        private static readonly int MoonNorthId=Shader.PropertyToID("_E2MoonNorth");
        private static readonly int MoonUpId=Shader.PropertyToID("_E2MoonUp");
        /// <summary>診断用: 最後に設定したカメラ名と島平面座標(w=1で有効)です。</summary>
        public static string LastCamera{get;private set;}
        public static Vector4 LastIslandCamera{get;private set;}
        public static Vector4 LastMoonCamera{get;private set;}

        private void OnEnable(){
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
        }
        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            Shader.SetGlobalVector(CameraId,Vector4.zero);
            Shader.SetGlobalVector(MoonCameraId,Vector4.zero);
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            // EarthRootの親(LogicalWorld)は回転しない前提で、島の軸は地上フレーム(EarthRotation)から求めます。
            // 地上フレームの+Xは西、+Zは南、+Yは上です(EarthToMoonRideModel.EarthPoint)。
            Quaternion ground=EarthToMoonRideModel.EarthRotation;
            Vector3 east=ground*Vector3.left,north=ground*Vector3.back,up=ground*Vector3.up;
            double radius=EarthToMoonMath.Read(EarthToMoonMath.EarthRadius);
            Shader.SetGlobalVector(EastId,east);
            Shader.SetGlobalVector(NorthId,north);
            Shader.SetGlobalVector(UpId,new Vector4(up.x,up.y,up.z,(float)radius));
            Vector4 value=Vector4.zero;
            if(TryGetEye(camera,out L.Position3 eye)&&
                L.RenderPose.TryResolve(this.transform,out L.RenderPose center)&&center.TryGetPosition(out L.Position3 earth)&&
                L.Position3.TryDifference(eye,earth,out L.Vector3 d)){
                double x=EarthToMoonMath.Read(d.X),y=EarthToMoonMath.Read(d.Y),z=EarthToMoonMath.Read(d.Z);
                double e=x*east.x+y*east.y+z*east.z,n=x*north.x+y*north.y+z*north.z,u=x*up.x+y*up.y+z*up.z;
                value=new Vector4((float)e,(float)n,(float)(u-radius),1);
            }
            Shader.SetGlobalVector(CameraId,value);
            LastCamera=camera.name;LastIslandCamera=value;
            // 月面: 地上フレーム(EarthToMoonRideModel.MoonRotation)の東=+X、北=+Y、上=-Z。原点は到着地点の月面(半径=月半径+実測標高)。
            Quaternion moonGround=EarthToMoonRideModel.MoonRotation;
            Vector3 moonEast=moonGround*Vector3.right,moonNorth=moonGround*Vector3.forward,moonUp=moonGround*Vector3.up;
            double moonRadius=EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)+EarthToMoonRideModel.MoonAnchorElevation;
            Shader.SetGlobalVector(MoonEastId,moonEast);
            Shader.SetGlobalVector(MoonNorthId,moonNorth);
            Shader.SetGlobalVector(MoonUpId,new Vector4(moonUp.x,moonUp.y,moonUp.z,(float)moonRadius));
            Vector4 moonValue=Vector4.zero;
            if(TryGetEye(camera,out L.Position3 moonEye)&&L.Position3.TryDifference(moonEye,new L.Position3(EarthToMoonMath.MoonCenter),out L.Vector3 m)){
                double x=EarthToMoonMath.Read(m.X),y=EarthToMoonMath.Read(m.Y),z=EarthToMoonMath.Read(m.Z);
                double e=x*moonEast.x+y*moonEast.y+z*moonEast.z,n=x*moonNorth.x+y*moonNorth.y+z*moonNorth.z,u=x*moonUp.x+y*moonUp.y+z*moonUp.z;
                moonValue=new Vector4((float)e,(float)n,(float)(u-moonRadius),1);
            }
            Shader.SetGlobalVector(MoonCameraId,moonValue);
            LastMoonCamera=moonValue;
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
