using System;
using Omni;
using Omni.Exploration;
using Omni.Rendering.Radial;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;
using Object=UnityEngine.Object;
using Vector3=UnityEngine.Vector3;

namespace Omni.SolarSystem.Exploration{
    /// <summary>選択中 Procedural 小天体1件の camera別近景描画。呼出し元が Dispose を所有する。</summary>
    public sealed class SolarSelectedMinorRenderer:IDisposable{
        private const string ShaderResource="SolarSystem/SolarSelectedMinor";
        private static readonly int SunId=Shader.PropertyToID("_MinorSun"),AngleId=Shader.PropertyToID("_MinorSunAngle"),OccId=Shader.PropertyToID("_MinorOccluders"),AlbedoId=Shader.PropertyToID("_MinorAlbedo");
        private readonly Camera sceneCamera;private readonly EntityId sceneCameraId;
        private readonly IDisposable lease;private readonly MaterialPropertyBlock block=new MaterialPropertyBlock();
        private Mesh mesh;private Material material;private ExplorationTargetId meshId;private double meshRadius;private bool disposed;
        /// <summary>所有中の登録 lease 数。Core 側の登録台帳の件数ではない。</summary>
        public static int OwnedLeaseCount{get;private set;}
        /// <summary>直近の拒否理由。submitはGPU可視性の証明ではない。</summary>
        public string LastFailure{get;private set;}="NotSubmitted";
        /// <summary>直近の処理結果。Submitted はAPI受付でありGPU描画結果ではない。</summary>
        public string LastStatus{get;private set;}="NotSubmitted";
        /// <summary>直近に取得したsnapshotのframe。未取得は -1。</summary>
        public int LastSnapshotFrame{get;private set;}=-1;
        /// <summary>明示描画経路を登録する。Scene Viewの有効化は呼出し側の別経路で扱う。</summary>
        public SolarSelectedMinorRenderer(Func<bool> wantsCameraPacket=null):this(null,wantsCameraPacket){}
        /// <summary>Scene View の所有 camera を明示し、その EntityId 以外を受け付けない。</summary>
        public static SolarSelectedMinorRenderer ForSceneView(Camera ownerCamera,Func<bool> wantsCameraPacket){
            if(ownerCamera==null||ownerCamera.cameraType!=CameraType.SceneView)throw new ArgumentException("SceneView camera required",nameof(ownerCamera));
            return new SolarSelectedMinorRenderer(ownerCamera,wantsCameraPacket);
        }
        private SolarSelectedMinorRenderer(Camera ownerCamera,Func<bool> wantsCameraPacket){
            sceneCamera=ownerCamera;sceneCameraId=ownerCamera!=null?ownerCamera.GetEntityId():EntityId.None;
            lease=ExternalDrawPaths.Register(()=>{
                if(disposed)return ExternalDrawRequirements.None;
                try{return wantsCameraPacket==null||wantsCameraPacket()?(sceneCameraId!=EntityId.None?ExternalDrawRequirements.CameraPacket|ExternalDrawRequirements.SceneViewContent:ExternalDrawRequirements.CameraPacket):ExternalDrawRequirements.None;}
                catch{return ExternalDrawRequirements.None;}
            });
            OwnedLeaseCount++;
        }
        /// <summary>実cameraに1 meshを提出する。成功時だけcallerは同cameraの点を抑止できる。</summary>
        public bool TrySubmit(ExplorationTarget target,in L.Vector3 center,Camera camera,double ttSeconds,double albedo,SolarSystemSimulation simulation,SolarSystemLighting lighting,int layer){
            if(sceneCameraId!=EntityId.None)return RejectCamera("GameRendererRequired");
            return TrySubmitCore(target,center,camera,ttSeconds,albedo,simulation,lighting,default,false,false,layer);
        }
        /// <summary>明示 opt-in した Scene View camera と同 TT の Scene Logical frame を提出する。</summary>
        public bool TrySubmitSceneView(ExplorationTarget target,in L.Vector3 center,Camera camera,double ttSeconds,double albedo,in SolarMinorLightingFrame frame,int layer){
            if(sceneCameraId==EntityId.None||sceneCamera==null||camera!=sceneCamera||camera.GetEntityId()!=sceneCameraId)return RejectCamera("SceneViewOwnerMismatch");
            return TrySubmitCore(target,center,camera,ttSeconds,albedo,null,null,frame,true,true,layer);
        }
#if UNITY_EDITOR
        /// <summary>編集時のGame cameraへ、同時刻のScene姿勢を使って小天体を提出する。</summary>
        internal bool TrySubmitEditGame(ExplorationTarget target,in L.Vector3 center,Camera camera,double ttSeconds,double albedo,in SolarMinorLightingFrame frame,int layer){
            if(sceneCameraId!=EntityId.None)return RejectCamera("GameRendererRequired");
            return TrySubmitCore(target,center,camera,ttSeconds,albedo,null,null,frame,false,true,layer);
        }
#endif
        private bool TrySubmitCore(ExplorationTarget target,in L.Vector3 center,Camera camera,double ttSeconds,double albedo,SolarSystemSimulation simulation,SolarSystemLighting lighting,in SolarMinorLightingFrame frame,bool sceneView,bool useFrame,int layer){
            if(disposed)return Fail("Disposed");
            LastStatus="NotSubmitted";LastFailure="Unavailable";LastSnapshotFrame=-1;
            if(target==null||target.Id.IsEmpty||target.LegacyBody>=0||target.MinorRow<0||target.SurfaceEvidence!=SurfaceEvidence.Procedural){ClearTarget();return Fail("TargetUnsupported");}
            if(mesh!=null&&(meshId!=target.Id||meshRadius!=target.RadiusMeters))ClearTarget();
            if(!double.IsFinite(albedo)||albedo<0||albedo>1)return Fail("AlbedoUnavailable");
            // Scene View は disabled Camera を明示描画する。owner callback と snapshot を境界にし、Camera.enabled は変更しない。
            if(camera==null||(sceneView?!camera.gameObject.activeInHierarchy:!camera.isActiveAndEnabled)||camera.cameraType!=(sceneView?CameraType.SceneView:CameraType.Game)||layer<0||layer>31||(camera.cullingMask&(1<<layer))==0)return Fail("CameraUnavailable");
            if(!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(),out var snapshot))return Fail("CameraSnapshotUnavailable");
            LastSnapshotFrame=snapshot.UnityFrameIndex;
            if(snapshot.CameraInstanceId!=camera.GetEntityId()||snapshot.UnityFrameIndex!=Time.frameCount||
                !snapshot.IsRadialActive||!snapshot.GpuFrame.IsUsable||!snapshot.IsCullingDataUsable||!snapshot.CanUseConeCulling||snapshot.Frustum.IsOrthographic)return Fail("CameraSnapshotUnavailable");
            try{
                Double3 offset=SolarSystemMath.Difference(center,snapshot.Eye.Value);double distance=offset.Length;
                double radius=target.RadiusMeters;double bound=radius*1.08+Math.Min(.05,radius*.0001);
                if(!offset.IsFinite||!double.IsFinite(distance)||!double.IsFinite(bound)||!(distance>0)||!(radius>0))return Fail("InvalidViewDistance");
                var frustum=snapshot.Frustum;var forward=frustum.Forward;
                if(!float.IsFinite(forward.x)||!float.IsFinite(forward.y)||!float.IsFinite(forward.z)||!float.IsFinite(frustum.Aspect)||!(frustum.Aspect>0)||
                    !float.IsFinite(frustum.VerticalFieldOfViewDegrees)||!(frustum.VerticalFieldOfViewDegrees>0&&frustum.VerticalFieldOfViewDegrees<179)||camera.pixelHeight<=0)return Fail("InvalidView");
                double forwardLength=Math.Sqrt(forward.x*(double)forward.x+forward.y*(double)forward.y+forward.z*(double)forward.z);
                if(!(forwardLength>0)||!double.IsFinite(forwardLength))return Fail("InvalidViewDirection");
                double cosine=(offset.X*forward.x+offset.Y*forward.y+offset.Z*forward.z)/(distance*forwardLength);
                if(!double.IsFinite(cosine))return Fail("InvalidViewDirection");
                double half=frustum.VerticalFieldOfViewDegrees*Math.PI/360;
                double cone=Math.Atan(Math.Tan(half)*Math.Sqrt(1+frustum.Aspect*(double)frustum.Aspect));
                // 境界球の内部では中心方向だけで視錐台外と断定しない。
                if(distance>bound&&Math.Acos(Math.Clamp(cosine,-1,1))>cone+Math.Asin(Math.Min(1,bound/distance)))return Fail("OutsideView");
                double projectedPixels=radius/distance*camera.pixelHeight/(2*Math.Tan(half));
                if(!double.IsFinite(projectedPixels)||projectedPixels<2)return Fail("BelowNearThreshold");
                SolarSelectedMinorLighting.Data solar;
                if(!(useFrame?SolarSelectedMinorLighting.TryBuild(center,radius,ttSeconds,frame,out solar):SolarSelectedMinorLighting.TryBuild(center,radius,ttSeconds,simulation,lighting,out solar)))return Fail("PhysicalLightingUnavailable");
                if(!L.Scalar.TryFromDouble(radius*2,out var scale))return Fail("ScaleUnavailable");
                var basis=new L.Matrix3x3(scale,L.Scalar.Zero,L.Scalar.Zero,L.Scalar.Zero,scale,L.Scalar.Zero,L.Scalar.Zero,L.Scalar.Zero,scale);
                var position=new L.Position3(center);
                if(!L.RenderPose.TryCreate(position,basis,true,out var pose)||!DrawTransform.TryCreate(snapshot.WarpCenter,pose,out var draw))return Fail("LogicalPoseUnavailable");
                Vector3 cameraPosition=camera.transform.position;float far=camera.farClipPlane;float limit=L.PhysicalSafety.Limit;
                if(!float.IsFinite(cameraPosition.x)||!float.IsFinite(cameraPosition.y)||!float.IsFinite(cameraPosition.z)||!float.IsFinite(limit)||!(limit>0)||
                    Math.Abs(cameraPosition.x)>limit||Math.Abs(cameraPosition.y)>limit||Math.Abs(cameraPosition.z)>limit||!float.IsFinite(far)||!(far>0)||far>1e9f)return Fail("PhysicalBoundsUnavailable");
                float diameter=far*2;if(!float.IsFinite(diameter))return Fail("PhysicalBoundsUnavailable");
                if(!EnsureAssets(target))return false;
                block.Clear();RadialGlobalRenderSystem.WriteRadialTransformParameters(block,in draw);
                var gpu=snapshot.GpuFrame;RadialGlobalRenderSystem.WriteGpuFrameParameters(block,in gpu);
                block.SetVector(SunId,solar.Sun);block.SetFloat(AngleId,solar.SunAngle);block.SetFloat(AlbedoId,(float)albedo);block.SetVectorArray(OccId,solar.Occluders);
                var args=new RenderParams(material){camera=camera,layer=layer,matProps=block,worldBounds=new Bounds(cameraPosition,Vector3.one*diameter),shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
                Graphics.RenderMesh(args,mesh,0,Matrix4x4.identity);LastFailure="";LastStatus="Submitted";return true;
            }catch(Exception e){return Fail("SubmitFailed: "+e.GetType().Name+": "+e.Message);}
        }
        private bool EnsureAssets(ExplorationTarget target){
            if(material==null){
                Shader shader=Resources.Load<Shader>(ShaderResource);
                if(shader==null||!shader.isSupported)return Fail("ShaderUnavailable");
                material=new Material(shader){name="Solar selected minor (owned)",hideFlags=HideFlags.HideAndDontSave};
                if(!material.HasProperty(SunId)||!material.HasProperty(AngleId)||!material.HasProperty(AlbedoId)||material.FindPass("ForwardLit")<0||material.FindPass("DepthOnly")<0||material.FindPass("DepthNormals")<0){ReleaseObject(material);material=null;return Fail("ShaderPassUnavailable");}
            }
            if(mesh==null||meshId!=target.Id||meshRadius!=target.RadiusMeters){
                ReleaseObject(mesh);mesh=null;meshId=default;meshRadius=0;
                mesh=SolarMinorMeshBuilder.Build(target);meshId=target.Id;meshRadius=target.RadiusMeters;
            }
            return true;
        }
        /// <summary>選択解除時に所有 mesh を解放する。material と登録は次の選択まで保持する。</summary>
        public void ClearTarget(){ReleaseObject(mesh);mesh=null;meshId=default;meshRadius=0;LastStatus="NotSubmitted";LastFailure="NoSelection";}
        private bool RejectCamera(string reason){LastStatus="NotSubmitted";LastSnapshotFrame=-1;return Fail(reason);}
        private bool Fail(string reason){LastFailure=reason;return false;}
        private static void ReleaseObject(Object value){if(value==null)return;if(Application.isPlaying)Object.Destroy(value);else Object.DestroyImmediate(value);}
        /// <summary>所有 mesh / material / camera packet lease を解放する。</summary>
        public void Dispose(){
            if(disposed)return;disposed=true;
            try{lease?.Dispose();OwnedLeaseCount--;}
            finally{try{ReleaseObject(mesh);}finally{mesh=null;ReleaseObject(material);material=null;LastStatus="Disposed";LastFailure="Disposed";}}
        }
    }
}
