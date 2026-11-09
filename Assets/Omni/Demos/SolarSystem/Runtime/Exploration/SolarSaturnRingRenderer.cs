using System;
using System.Collections.Generic;
using VirtualizedGeometry;
using Omni;
using Omni.Rendering.Radial;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.Rendering;
using L = Omni.Logical;
using Object = UnityEngine.Object;
using Vector3 = UnityEngine.Vector3;

[assembly: Omni.OmniRuntimeShaderLookup("Omni/SolarSystem/SaturnRingRock", "土星環近景がResources.Load<Shader>で読むため。SolarSystem Playerのruntime lookup closureへ残す")]
[assembly: Omni.OmniRuntimeShaderLookup("Omni/SolarSystem/SaturnRingIceMesh", "土星の近距離VG氷をResourcesから読むため")]

namespace Omni.SolarSystem.Exploration
{
    /// <summary>
    /// SolarSystemの自由飛行・編集Game View・Scene ViewのVG氷と2D粒をcamera別に描く。
    /// CPU近傍とGPU中景の相補coverageを使い、遠景は同じfieldの断面積へ接続する。
    /// </summary>
    internal sealed partial class SolarSaturnRingRenderer : IDisposable, IVirtualGeometryMotionProvider
    {
        private readonly Camera sceneOwner;
        private readonly EntityId sceneOwnerId;
        private readonly bool editGameOwner;
        private delegate bool BuildLighting(L.Vector3 center,double radius,out SolarSelectedMinorLighting.Data data);
        private readonly IDisposable lease;
        private Material material;
        private bool disposed;
        public string LastStatus { get; private set; } = "NotSubmitted";
        public string LastFailure { get; private set; } = "NotSubmitted";
        public int LastSubmittedCount { get; private set; }
        public int LastSnapshotFrame { get; private set; } = -1;
        private static readonly int SunId=Shader.PropertyToID("_MinorSun"), AngleId=Shader.PropertyToID("_MinorSunAngle"),
            OccId=Shader.PropertyToID("_MinorOccluders"), AlbedoId=Shader.PropertyToID("_MinorAlbedo"),
            TintId=Shader.PropertyToID("_RingTint"), OpacityId=Shader.PropertyToID("_RingOpacity"),
            DiameterId=Shader.PropertyToID("_RingDiameter"), SeedId=Shader.PropertyToID("_RingSeed"),
            Row0Id=Shader.PropertyToID("_RingBasisRow0"), Row1Id=Shader.PropertyToID("_RingBasisRow1"), Row2Id=Shader.PropertyToID("_RingBasisRow2");

        /// <summary>Coreのcamera packet callbackを先に登録する。要求がない間は余分なpacketを作らない。</summary>
        internal SolarSaturnRingRenderer(Func<bool> wantsPacket):this(null,wantsPacket){}
        internal static SolarSaturnRingRenderer ForSceneView(Camera camera,Func<bool> wantsPacket)
        {
            if(camera==null||camera.cameraType!=CameraType.SceneView)throw new ArgumentException("SceneView owner required");
            return new SolarSaturnRingRenderer(camera,wantsPacket);
        }
        internal static SolarSaturnRingRenderer ForEditGame(Camera camera,Func<bool> wantsPacket)
        {
            if(camera==null||camera.cameraType!=CameraType.Game)throw new ArgumentException("Game camera owner required");
            return new SolarSaturnRingRenderer(camera,wantsPacket,true);
        }
        private SolarSaturnRingRenderer(Camera owner,Func<bool> wantsPacket,bool editGame=false)
        {
            editGameOwner=editGame;
            EnsureParticleAtlas();
            sceneOwner=owner;sceneOwnerId=owner!=null?owner.GetEntityId():EntityId.None;
            VirtualGeometryDrawableProviders.Add(this);
            lease=ExternalDrawPaths.Register(()=>!disposed&&wantsPacket()?
                ExternalDrawRequirements.CameraPacket|(sceneOwnerId!=EntityId.None&&!editGameOwner?ExternalDrawRequirements.SceneViewContent:ExternalDrawRequirements.None):ExternalDrawRequirements.None);
        }

        /// <summary>cameraはDirector所有Game cameraのみ。SubmittedはAPI提出であり実画素の合格ではない。</summary>
        internal bool TrySubmit(SolarSystemDirector director, Camera camera, int layer)
        {
            LastStatus="NotSubmitted"; LastFailure="Unavailable"; LastSubmittedCount=0; LastSnapshotFrame=-1;
            if(disposed)return Fail("Disposed");
            if(sceneOwnerId!=EntityId.None)return Fail("GameRendererRequired");
            if(director==null || !director.Started || !director.isActiveAndEnabled || director.CompareActive)return Fail("Inactive");
            if(camera!=director.RenderCamera)return Fail("CameraUnavailable");
            return TrySubmitCore(camera,layer,director.Position(SolarBody.Saturn),director.BodyToWorld(SolarBody.Saturn),
                1,
                (L.Vector3 p,double r,out SolarSelectedMinorLighting.Data data)=>SolarSelectedMinorLighting.TryBuild(p,r,director.Simulation.Frame.TtSeconds,director.Simulation,director.Lighting,out data));
        }
        /// <summary>編集Sceneの同epochの実poseと照明を受ける。owner以外のcameraやGame入力は受け付けない。</summary>
        internal bool TrySubmitSceneView(Camera camera,int layer,L.Vector3 saturnCenter,Matrix3 bodyToWorld,double tt,
            SolarMinorLightingFrame lighting,double proximity)
        {
            LastStatus="NotSubmitted";LastFailure="Unavailable";LastSubmittedCount=0;LastSnapshotFrame=-1;
            if(editGameOwner||sceneOwnerId==EntityId.None||sceneOwner==null||camera!=sceneOwner||camera.GetEntityId()!=sceneOwnerId)return Fail("SceneViewOwnerMismatch");
            return TrySubmitCore(camera,layer,saturnCenter,bodyToWorld,proximity,
                (L.Vector3 p,double r,out SolarSelectedMinorLighting.Data data)=>SolarSelectedMinorLighting.TryBuild(p,r,tt,lighting,out data));
        }
        /// <summary>Game View編集時も、専用Travel状態を要求せず、そのcameraのLogical eyeから粒を選ぶ。</summary>
        internal bool TrySubmitEditGame(Camera camera,int layer,L.Vector3 saturnCenter,Matrix3 bodyToWorld,double tt,SolarMinorLightingFrame lighting)
        {
            LastStatus="NotSubmitted";LastFailure="Unavailable";LastSubmittedCount=0;LastSnapshotFrame=-1;
            if(!editGameOwner||sceneOwner==null||camera!=sceneOwner||camera.GetEntityId()!=sceneOwnerId)return Fail("GameOwnerMismatch");
            return TrySubmitCore(camera,layer,saturnCenter,bodyToWorld,1,
                (L.Vector3 p,double r,out SolarSelectedMinorLighting.Data data)=>SolarSelectedMinorLighting.TryBuild(p,r,tt,lighting,out data));
        }
        internal Vector4 TrackedWeights{get;private set;}
        internal float TrackedDiameter{get;private set;}
        internal uint TrackedSeed{get;private set;}
        internal ulong TrackedId{get;private set;}
        public bool WantsMotionFor(Camera camera)=>!disposed&&camera!=null&&particleViews.ContainsKey(camera);
        private bool TrySubmitCore(Camera camera,int layer,L.Vector3 saturnCenter,Matrix3 frame,double proximity,BuildLighting lighting)
        {
            TrackedWeights=new Vector4(0,0,0,1);TrackedDiameter=0;TrackedSeed=0;TrackedId=0;
            Shader.SetGlobalFloat("_SaturnRingDebug",SaturnRingAppearance.DebugEnabled?1:0);
            Shader.SetGlobalFloat("_SaturnRingSeconds",(float)SaturnRingAppearance.Seconds);
            if(camera!=null){BeginParticles(camera);}
            if(disposed)return Fail("Disposed");
            if(!double.IsFinite(proximity)||proximity<=0||proximity>1)return Fail("Inactive");
            bool sceneView=sceneOwnerId!=EntityId.None&&!editGameOwner;
            if(camera==null || camera.cameraType!=(sceneView?CameraType.SceneView:CameraType.Game) ||
                (sceneView?!camera.gameObject.activeInHierarchy:!camera.isActiveAndEnabled) ||
                layer<0 || layer>31 || (camera.cullingMask&(1<<layer))==0)return Fail("CameraUnavailable");
            if(!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(),out var snapshot))return Fail("CameraSnapshotUnavailable");
            LastSnapshotFrame=snapshot.UnityFrameIndex;
            if(snapshot.CameraInstanceId!=camera.GetEntityId() || snapshot.UnityFrameIndex!=Time.frameCount ||
                (!snapshot.IsRadialActive && snapshot.GpuFrame.Mode!=-1f) ||
                !snapshot.GpuFrame.IsUsable || !snapshot.IsCullingDataUsable || !snapshot.CanUseConeCulling || snapshot.Frustum.IsOrthographic)return Fail("CameraSnapshotUnavailable");
            Vector3 proxy=camera.transform.position; float far=camera.farClipPlane;
            if(!Finite(proxy) || Mathf.Max(Mathf.Abs(proxy.x),Mathf.Abs(proxy.y),Mathf.Abs(proxy.z))>L.PhysicalSafety.Limit ||
                !float.IsFinite(far) || far<=0 || far>1e9f)return Fail("PhysicalBoundsUnavailable");
            try
            {
                // カメラControllerの保存offsetではなく、このcamera snapshotのLogical eyeを使う。
                Double3 local=frame.Transposed*SolarSystemMath.Difference(snapshot.Eye.Value,saturnCenter);
                if(!local.IsFinite)return Fail("RingFrameUnavailable");
                double projection=.5*Math.Max(1,camera.pixelHeight)/Math.Tan(snapshot.Frustum.VerticalFieldOfViewDegrees*Math.PI/360);
                TrackFieldRay(snapshot,frame,local,projection);
                double windowEnd=SaturnRingParticleField.WindowEnd(projection);
                LastMiddleBlockCount=0;
                double resolvedRange=SaturnRingParticleField.MaximumResolvedDistance(projection);
                double eyeRadius=Math.Sqrt(local.X*local.X+local.Z*local.Z);
                if(Math.Abs(local.Y)>resolvedRange+5||eyeRadius<SaturnRingParticleField.InnerRadius-resolvedRange||eyeRadius>SaturnRingParticleField.OuterRadius+resolvedRange)
                {LastStatus="OutsideNearLayer";LastFailure="";return true;}
                if(!EnsureAssets())return false;
                Shader.SetGlobalFloat("_SaturnRingDebug",SaturnRingAppearance.DebugEnabled?1:0);
                Shader.SetGlobalFloat("_SaturnRingSeconds",(float)SaturnRingAppearance.Seconds);
                Shader.SetGlobalTexture("_SaturnRockNormals",Resources.Load<Texture2DArray>("SolarSystem/SaturnRockNormals"));

                BeginParticles(camera);PrepareMotion(camera,saturnCenter,frame,local,snapshot);
                double trackedDistance=double.PositiveInfinity;
                long tx=SaturnRingParticleField.Tile(local.X), tz=SaturnRingParticleField.Tile(local.Z);
                int nearTiles=(int)Math.Ceiling(windowEnd/SaturnRingParticleField.TileMeters)+1;
                var frustum=snapshot.Frustum;
                Vector3 forward=frustum.Forward,up=frustum.Up,right=Vector3.Cross(up,forward).normalized;
                double tanV=Math.Tan(frustum.VerticalFieldOfViewDegrees*Math.PI/360),tanH=tanV*frustum.Aspect;
                for(long x=tx-nearTiles;x<=tx+nearTiles;x++)for(long z=tz-nearTiles;z<=tz+nearTiles;z++)
                for(int slot=0;slot<SaturnRingParticleField.GrainsPerTile;slot++)
                {
                    var grain=SaturnRingParticleField.GrainAt(x,z,slot);
                    double radial=Math.Sqrt(grain.X*grain.X+grain.Z*grain.Z);
                    double density=SaturnRingParticleField.BandDensity(radial);
                    if(density<=0)continue;
                    double radius=grain.Radius*Math.Sqrt(density);
                    var offset=new Double3(grain.X-local.X,grain.Y-local.Y,grain.Z-local.Z);
                    double distance=offset.Length;double spriteRadius=radius*Math.Sqrt(SaturnRingAppearance.AreaFactor(grain.Seed));
                    if(distance>windowEnd||distance<radius+.01)continue;
                    Double3 relative=frame*offset;
                    // billboardの四隅とVGの形状が視野境界に触れる粒は残す。
                    if(OutsideCameraCone(relative,radius*2+.01,forward,up,right,tanV,tanH))continue;
                    var allWeights=SaturnRingAppearance.Weights(2*spriteRadius*projection/Math.Max(distance,.001),distance,projection);
                    var weights=new Vector3(allWeights.x,allWeights.y,allWeights.w);
                    if(weights.x+weights.y<=0)continue;
                    if(nearPage==null||ParticleCount(camera)>=MaximumNearParticles){weights.y+=weights.x;weights.x=0;}
                    if(distance<trackedDistance){trackedDistance=distance;TrackedWeights=new Vector4(weights.x,weights.y,allWeights.z,allWeights.w);TrackedDiameter=(float)(radius*2);TrackedSeed=grain.Seed;TrackedId=grain.Id;}
                    if(weights.y>0)AddBillboard(camera,offset,(float)(spriteRadius*2),weights.x,weights.x+weights.y,grain.Seed);
                    if(weights.x<=0) { LastSubmittedCount++;continue; }
                    L.Vector3 center=SolarSystemMath.Add(snapshot.Eye.Value,SolarSystemMath.Vector(relative));
                    if(!lighting(center,radius,out var solar))return Fail("PhysicalLightingUnavailable");
                    Matrix3 orientation=frame*SaturnRingAppearance.Orientation(grain.Seed,SaturnRingAppearance.Seconds);
                    double d=radius*2;
                    var basis=new L.Matrix3x3(
                        SolarSystemMath.Number(orientation.M00*d),SolarSystemMath.Number(orientation.M01*d),SolarSystemMath.Number(orientation.M02*d),
                        SolarSystemMath.Number(orientation.M10*d),SolarSystemMath.Number(orientation.M11*d),SolarSystemMath.Number(orientation.M12*d),
                        SolarSystemMath.Number(orientation.M20*d),SolarSystemMath.Number(orientation.M21*d),SolarSystemMath.Number(orientation.M22*d));
                    if(!L.RenderPose.TryCreate(new L.Position3(center),basis,true,out var pose)||!DrawTransform.TryCreate(snapshot.WarpCenter,pose,out var draw))return Fail("LogicalPoseUnavailable");
                    var properties=new MaterialPropertyBlock();
                    RadialGlobalRenderSystem.WriteRadialTransformParameters(properties,in draw);
                    var gpu=snapshot.GpuFrame;RadialGlobalRenderSystem.WriteGpuFrameParameters(properties,in gpu);
                    properties.SetVector(SunId,solar.Sun);properties.SetFloat(AngleId,solar.SunAngle);properties.SetVectorArray(OccId,solar.Occluders);
                    properties.SetFloat(DiameterId,(float)d);properties.SetVector(SeedId,new Vector4(grain.Seed&65535u,grain.Seed>>16,0,0));
                    properties.SetFloat(AlbedoId,.6f);properties.SetColor(TintId,Color.white);
                    properties.SetVector(Row0Id,new Vector4((float)orientation.M00,(float)orientation.M01,(float)orientation.M02,0));
                    properties.SetVector(Row1Id,new Vector4((float)orientation.M10,(float)orientation.M11,(float)orientation.M12,0));
                    properties.SetVector(Row2Id,new Vector4((float)orientation.M20,(float)orientation.M21,(float)orientation.M22,0));
                    // 同じ画素の相補coverageを使い、VGとbillboardの重複した明るさを作らない。
                    properties.SetFloat("_RingNearCoverage",weights.x);
                    properties.SetFloat("_RingResolvedCoverage",weights.x+weights.y);
                    properties.SetFloat(OpacityId,1);PreviousParticle(camera,grain.Id,center,orientation,d,properties);
                    if(weights.x>0&&nearPage!=null&&ParticleCount(camera)<MaximumNearParticles)
                    { AddParticle(camera,properties,relative,orientation,(float)d,layer,(int)(grain.Seed%8)); }
                    else { properties.SetFloat("_RingNearCoverage",0); }
                    if(nearPage==null)AddBillboard(camera,offset,(float)(spriteRadius*2),0,weights.x+weights.y,grain.Seed);
                    LastSubmittedCount++;
                }
                if(!RenderBillboards(camera,layer,snapshot,frame,lighting))return false;
                if(!RenderMiddleField(camera,layer,snapshot,frame,local,projection,lighting))return false;
                LastStatus=LastSubmittedCount>0||LastMiddleBlockCount>0?"Submitted":"EmptyNearLayer";LastFailure="";return true;
            }
            catch(Exception e){return Fail("SubmitFailed: "+e.GetType().Name+": "+e.Message);}
        }

        /// <summary>錐台外と証明できる粒だけを除外する。boundは粒の形状を囲む半径（m）。</summary>
        // GPU/遠景でも中心視線付近の固定粒を診断する。描画のCPU列挙窓は広げず、2候補だけを調べる。
        private void TrackFieldRay(ViewSnapshot snapshot,Matrix3 frame,Double3 eye,double projection){
            var f=snapshot.Frustum.Forward;var direction=frame.Transposed*new Double3(f.x,f.y,f.z);
            if(Math.Abs(direction.Y)<1e-9)return;double t=-eye.Y/direction.Y;if(t<=0||!double.IsFinite(t))return;
            var point=eye+direction*t;double density=SaturnRingParticleField.BandDensity(Math.Sqrt(point.X*point.X+point.Z*point.Z));if(density<=0)return;
            long x=SaturnRingParticleField.Tile(point.X),z=SaturnRingParticleField.Tile(point.Z);double best=double.PositiveInfinity;
            for(int slot=0;slot<2;slot++){
                var grain=SaturnRingParticleField.GrainAt(x,z,slot);var offset=new Double3(grain.X-eye.X,grain.Y-eye.Y,grain.Z-eye.Z);double distance=offset.Length;
                double radius=grain.Radius*Math.Sqrt(density),error=(new Double3(grain.X-point.X,grain.Y,grain.Z-point.Z)).Length;
                if(error>=best||distance<=radius+.01)continue;best=error;
                TrackedWeights=SaturnRingAppearance.Weights(2*radius*Math.Sqrt(SaturnRingAppearance.AreaFactor(grain.Seed))*projection/distance,distance,projection);
                TrackedDiameter=(float)(radius*2);TrackedSeed=grain.Seed;TrackedId=grain.Id;
            }
        }
        internal static bool OutsideCameraCone(Double3 relative,double bound,Vector3 forward,Vector3 up,Vector3 right,double tanV,double tanH)
        {
            double depth=relative.X*forward.x+relative.Y*forward.y+relative.Z*forward.z;
            double horizontal=relative.X*right.x+relative.Y*right.y+relative.Z*right.z;
            double vertical=relative.X*up.x+relative.Y*up.y+relative.Z*up.z;
            return depth+bound<0||Math.Abs(horizontal)>depth*tanH+bound*Math.Sqrt(1+tanH*tanH)||
                Math.Abs(vertical)>depth*tanV+bound*Math.Sqrt(1+tanV*tanV);
        }

        /// <summary>選択変更やScene入力喪失時に古い提出診断を残さない。</summary>
        internal void ClearRequest(string reason){LastStatus="NotSubmitted";LastFailure=reason;LastSubmittedCount=0;LastSnapshotFrame=-1;LastMiddleBlockCount=0;
            foreach(var view in particleViews.Values){view.Used=0;foreach(var particle in view.Items){particle.Active=false;}}}
        private bool EnsureAssets()
        {
            if(material==null)
            {
                Shader shader=Resources.Load<Shader>("SolarSystem/SolarSaturnRingRock");
                if(shader==null || !shader.isSupported)return Fail("ShaderUnavailable");
                material=new Material(shader){name="Saturn near ice/rock (owned)",hideFlags=HideFlags.HideAndDontSave};
                if(!material.HasProperty(TintId) || !material.HasProperty(OpacityId) || !material.HasProperty(SunId) ||
                    material.FindPass("ForwardLit")<0 || material.FindPass("DepthOnly")<0 || material.FindPass("DepthNormals")<0)
                {Release(material);material=null;return Fail("ShaderPassUnavailable");}
            }
            EnsureNearPage();
            return true;
        }

        private static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        private bool Fail(string reason){LastFailure=reason;LastStatus=LastSubmittedCount>0?"PartialSubmissionFailed":"Unavailable";return false;}
        private static void Release(Object value){if(value==null)return;if(Application.isPlaying)Object.Destroy(value);else Object.DestroyImmediate(value);}
        public void Dispose(){if(disposed)return;disposed=true;ReleaseMiddleField();ReleaseParticles();try{lease.Dispose();}finally{Release(material);material=null;LastStatus="Disposed";}}
    }
}
