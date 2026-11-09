using System;
using System.Collections.Generic;
using Omni.GasGiants;
using Omni.Rendering.Radial;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEngine;
using Vector3=UnityEngine.Vector3;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VirtualizedGeometry;
using L=Omni.Logical;

[assembly:Omni.OmniRuntimeShaderLookup("Omni/SolarSystem/GasCloudVG","共通ガス惑星のVG雲塊")]
[assembly:Omni.OmniRuntimeShaderLookup("Omni/SolarSystem/GasGiantVolume","Windows/WebGPU共通のガス内部")]

namespace Omni.SolarSystem
{
    /// <summary>Logicalの天体固定座標にVG雲塊と体積雲を置く。Unity絶対float位置を密度の座標に使わない。</summary>
    internal sealed partial class SolarGasGiantRenderer:IDisposable,IVirtualGeometryMotionProvider
    {
        private readonly Dictionary<SolarBody,Double3> anchors=new Dictionary<SolarBody,Double3>();
        private readonly List<Cloud> clouds=new List<Cloud>();
        private struct CloudPose { internal L.Vector3 Center;internal Matrix3 Basis;internal double Size; }
        private Dictionary<Vector3Int,CloudPose> previousPoses=new Dictionary<Vector3Int,CloudPose>(),currentPoses=new Dictionary<Vector3Int,CloudPose>();
        private VirtualGeometryGpuPage page;
        private Material surface,volume;
        private GasPass pass;
        private SolarSystemShading physicalLighting;
        private Camera owner;
        private SolarBody? previousBody;
        private Double3 previousEye;
        private Matrix4x4 previousProjection,currentProjection;
        private Double3 currentEye;private double currentTime;private SolarBody? currentBody;private Camera currentOwner;
        
        private double previousTime;
        private int frame=-1,used;
        private uint revision;
        private bool disposed;
        internal int Submitted {get;private set;}
        internal int Drawn {get;private set;}
        internal int VolumeDraws {get;private set;}
        internal string Status {get;private set;}="Inactive";
        internal SolarBody? ActiveBody {get;private set;}
        internal double AltitudeKm {get;private set;}
        internal int Samples {get;private set;}
        internal bool HistoryValid {get;private set;}
        internal static int DiagnosticMode;
        internal SolarGasGiantRenderer(){VirtualGeometryDrawableProviders.Add(this);for(int i=0;i<512;i++)clouds.Add(new Cloud{Owner=this});Ensure();}
        private bool Ensure()
        {
            if(page!=null)return true;
            var data=Resources.Load<TextAsset>("SolarSystem/GasCloudPage");
            var meshShader=Resources.Load<Shader>("SolarSystem/GasCloudVG");
            var fogShader=Resources.Load<Shader>("SolarSystem/GasGiantVolume");
            if(data==null||meshShader==null||fogShader==null||!meshShader.isSupported||!fogShader.isSupported){Status="GasResourcesUnavailable";return false;}
            surface=CoreUtils.CreateEngineMaterial(meshShader);volume=CoreUtils.CreateEngineMaterial(fogShader);
            page=VirtualGeometryGpuPage.Load(VirtualGeometryPageCodec.Read(data.bytes));
            page.RequireVisibleIndexBudget(this,512*page.VisibleIndexCapacity,8*1024*1024/4);
            pass=new GasPass(this,volume);
            Shader.SetGlobalVectorArray("_GasLobes",GasGiantCloudField.Lobes);
            return true;
        }
        private static Matrix4x4 Matrix(Matrix3 b,Double3 p,float scale=1)
        {
            var m=Matrix4x4.identity;
            m.SetColumn(0,new Vector4((float)b.M00,(float)b.M10,(float)b.M20,0)*scale);
            m.SetColumn(1,new Vector4((float)b.M01,(float)b.M11,(float)b.M21,0)*scale);
            m.SetColumn(2,new Vector4((float)b.M02,(float)b.M12,(float)b.M22,0)*scale);
            m.SetColumn(3,new Vector4((float)p.X,(float)p.Y,(float)p.Z,1));return m;
        }
        private static Vector4 Vector(Double3 p,float w=0)=>new Vector4((float)p.X,(float)p.Y,(float)p.Z,w);
        private static L.Matrix3x3 LogicalBasis(Matrix3 b,double scale)=>new L.Matrix3x3(
            SolarSystemMath.Number(b.M00*scale),SolarSystemMath.Number(b.M01*scale),SolarSystemMath.Number(b.M02*scale),
            SolarSystemMath.Number(b.M10*scale),SolarSystemMath.Number(b.M11*scale),SolarSystemMath.Number(b.M12*scale),
            SolarSystemMath.Number(b.M20*scale),SolarSystemMath.Number(b.M21*scale),SolarSystemMath.Number(b.M22*scale));
        private static Double3 Cross(Double3 a,Double3 b)=>new Double3(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        internal void Submit(SolarSystemDirector director,Camera camera,int layer)
        {
            used=0;Submitted=Drawn=0;ActiveBody=null;Status="Inactive";
            Shader.SetGlobalFloat("_GasActiveBody",-1);
            if(disposed||camera!=director.RenderCamera||!director.Started||director.CompareActive)return;
            SolarBody? body=null;double nearest=double.PositiveInfinity;Double3 bodyEye=default;
            foreach(var candidate in new[]{SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune})
            {
                var eye=director.BodyToWorld(candidate).Transposed*SolarSystemMath.Difference(director.CameraController.Position,director.Position(candidate));
                double h=eye.Length-director.Radius(candidate);
                if(h<400000&&h>-60000&&Math.Abs(h)<nearest){nearest=Math.Abs(h);body=candidate;bodyEye=eye;}
            }
            if(!body.HasValue||!Ensure())return;
            var profile=Resources.Load<GasGiantCloudProfile>("SolarSystem/"+body.Value+"GasCloud");
            var lighting=ResolvePhysicalLighting(director);
            if(profile==null||lighting==null||!lighting.Valid){Status="GasProfileOrPhysicalLightingUnavailable";return;}
            if(!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(),out var snapshot)){Status="GasCameraSnapshotUnavailable";return;}
            owner=camera;ActiveBody=body;double radius=director.Radius(body.Value);
            if(!anchors.TryGetValue(body.Value,out var up)||(bodyEye.Normalized-up).Length>.1)
            {
                // 初回の進入点で固定し、視点が動くたびに雲を追従移動させない。
                up=body.Value==SolarBody.Saturn&&director.CameraController.SaturnRingTravelActive?director.CameraController.GasEntryDirection:bodyEye.Normalized;anchors[body.Value]=up;
            }
            var east=Cross(new Double3(0,1,0),up).Normalized;if(east.Length<.1)east=new Double3(1,0,0);
            var north=Cross(up,east).Normalized;
            var basis=new Matrix3(east.X,up.X,north.X,east.Y,up.Y,north.Y,east.Z,up.Z,north.Z);
            var bodyFrame=director.BodyToWorld(body.Value);var worldBasis=bodyFrame*basis;
            var eyeKm=basis.Transposed*(bodyEye-up*radius)*.001;
            AltitudeKm=(bodyEye.Length-radius)*.001;
            double now=SaturnRingAppearance.TimeOverride??Time.timeAsDouble;
            bool sameFrame=frame==Time.frameCount&&currentOwner==camera;
            if(!sameFrame){
                HistoryValid=currentBody==body&&currentOwner==camera&&frame>=0&&Time.frameCount-frame<=2&&revision==SaturnRingAppearance.MotionRevision&&now>=currentTime&&now-currentTime<.5;
                previousEye=currentEye;previousProjection=currentProjection;previousTime=currentTime;previousBody=currentBody;var old=previousPoses;previousPoses=currentPoses;currentPoses=old;currentPoses.Clear();
            }
            bool history=HistoryValid;
            double drift=GasGiantCloudField.Drift(now,profile.WindMetersPerSecond);
            Samples=SaturnRingAppearance.QualityLevel>=2?16:AltitudeKm<=profile.TopKm?40:24;
            Shader.SetGlobalVector("_GasEye",Vector(eyeKm,(float)(radius*.001)));
            Shader.SetGlobalColor("_GasCloudColor",profile.CloudColor.linear);
            Shader.SetGlobalColor("_GasDeepColor",profile.DeepColor.linear);
            Shader.SetGlobalVector("_GasSettings",new Vector4((float)drift,profile.Density,profile.VortexRadiusKm,0));
            Shader.SetGlobalVector("_GasLayer",new Vector4(profile.TopKm,profile.BottomKm,profile.Seed,Samples));
            Shader.SetGlobalVector("_GasStorm",new Vector4((float)now,profile.Lightning,profile.VortexRadiansPerSecond,profile.VerticalShear));
            var sun=lighting.Data.Sun[(int)body.Value];var localSun=basis.Transposed*new Double3(sun.x,sun.y,sun.z);
            Shader.SetGlobalVector("_GasSun",Vector(localSun,sun.w));
            var rotation=director.CameraController.Rotation;
            Double3 Local(Vector3 v)=>worldBasis.Transposed*new Double3(v.x,v.y,v.z);
            double tan=Math.Tan(camera.fieldOfView*Math.PI/360);
            Shader.SetGlobalVector("_GasRight",Vector(Local(rotation*Vector3.right)*(tan*camera.aspect)));
            Shader.SetGlobalVector("_GasUp",Vector(Local(rotation*Vector3.up)*tan));
            Shader.SetGlobalVector("_GasForward",Vector(Local(rotation*Vector3.forward)));
            var view=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation))*Matrix(worldBasis,Double3.Zero);
            var projection=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true)*view;
            Shader.SetGlobalMatrix("_GasPreviousViewProjection",history?previousProjection:projection);
            Shader.SetGlobalVector("_GasPreviousEye",Vector(history?previousEye:eyeKm));
            Shader.SetGlobalVector("_GasHistory",new Vector4(history?1:0,0,(float)(history?(now-previousTime)*profile.VortexRadiansPerSecond:0),(float)GasGiantCloudField.Drift(history?previousTime:now,profile.WindMetersPerSecond)));
            // 雲頂への接近中から球の描画を相補ditherで雲へ受け渡す。
            Shader.SetGlobalFloat("_GasActiveBody",(int)body.Value);
            Shader.SetGlobalFloat("_GasSurfaceFade",(float)SolarGasCinematicPath.Ease((220-AltitudeKm)/120));
            if(DiagnosticMode!=2&&DiagnosticMode!=3)BuildClouds(camera,layer,snapshot,director,body.Value,profile,up,basis,worldBasis,eyeKm,drift,history,now);
            if(DiagnosticMode!=1&&DiagnosticMode!=3)camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            if(!sameFrame){currentEye=eyeKm;currentProjection=projection;currentTime=now;currentBody=body;currentOwner=camera;frame=Time.frameCount;revision=SaturnRingAppearance.MotionRevision;}
            Status="Submitted";
        }
        private SolarSystemShading ResolvePhysicalLighting(SolarSystemDirector director){
            if(physicalLighting!=null&&physicalLighting.isActiveAndEnabled&&physicalLighting.gameObject.scene==director.gameObject.scene)return physicalLighting;
            SolarSystemShading found=null;
            foreach(var root in director.gameObject.scene.GetRootGameObjects())foreach(var candidate in root.GetComponentsInChildren<SolarSystemShading>(true)){
                if(!candidate.isActiveAndEnabled)continue;
                if(found!=null){Status="AmbiguousPhysicalLighting";return null;}found=candidate;
            }
            physicalLighting=found;return found;
        }
        private void BuildClouds(Camera camera,int layer,ViewSnapshot snapshot,SolarSystemDirector director,SolarBody body,GasGiantCloudProfile profile,Double3 up,Matrix3 basis,Matrix3 worldBasis,Double3 eye,double drift,bool history,double now)
        {
            double eyeAngle=now*profile.VortexRadiansPerSecond+eye.Y*profile.VerticalShear;
            Double3 Rotate(Double3 p,double a)=>new Double3(Math.Cos(a)*p.X-Math.Sin(a)*p.Z,p.Y,Math.Sin(a)*p.X+Math.Cos(a)*p.Z);
            var restEye=Rotate(eye-new Double3(drift,0,0),-eyeAngle);
            int cx=(int)Math.Floor(restEye.X/8+.5),cy=(int)Math.Floor(eye.Y/8+.5),cz=(int)Math.Floor(restEye.Z/8+.5);
            int reach=SaturnRingAppearance.QualityLevel>=2?2:3;
            for(int y=cy-reach;y<=cy+reach;y++)for(int z=cz-reach;z<=cz+reach;z++)for(int x=cx-reach;x<=cx+reach;x++)
            {
                if(used>=512)break;
                var id=new Vector3Int(x,y,z);double angle=now*profile.VortexRadiansPerSecond+y*8*profile.VerticalShear;
                var center=Rotate(new Double3(x*8,y*8,z*8),angle)+new Double3(drift,0,0);
                var turn=new Matrix3(Math.Cos(angle),0,-Math.Sin(angle),0,1,0,Math.Sin(angle),0,Math.Cos(angle));
                var orientation=worldBasis*turn;
                if(center.Y<profile.BottomKm-4||center.Y>profile.TopKm+4||(center-eye).Length>reach*8+5)continue;
                uint hash=GasGiantCloudField.Hash(x,y,z,profile.Seed);double scale=.87+.20*(hash&65535u)/65535.0;
                double size=8000*scale;
                var local=up*director.Radius(body)+basis*(center*1000);
                var world=SolarSystemMath.Add(director.Position(body),SolarSystemMath.Vector(director.BodyToWorld(body)*local));
                var relative=SolarSystemMath.Difference(world,snapshot.Eye.Value);
                double tan=Math.Tan(camera.fieldOfView*Math.PI/360);
                var q=director.CameraController.Rotation;
                if(SolarSaturnRingRenderer.OutsideCameraCone(relative,size*.65,q*Vector3.forward,q*Vector3.up,q*Vector3.right,tan,tan*camera.aspect))continue;
                if(!L.RenderPose.TryCreate(new L.Position3(world),LogicalBasis(orientation,size),true,out var pose)||!DrawTransform.TryCreate(snapshot.WarpCenter,pose,out var draw))continue;
                if(used==clouds.Count)clouds.Add(new Cloud{Owner=this});
                var cloud=clouds[used++];cloud.Active=true;cloud.DrawLayer=layer;
                var properties=cloud.Properties;properties.Clear();Omni.RadialGlobalRenderSystem.WriteRadialTransformParameters(properties,in draw);
                var gpu=snapshot.GpuFrame;Omni.RadialGlobalRenderSystem.WriteGpuFrameParameters(properties,in gpu);
                properties.SetVector("_GasChunk",Vector(center,(float)(size*.001)));properties.SetFloat("_GasChunkAngle",(float)angle);
                bool seen=history&&previousPoses.TryGetValue(id,out _);
                var previous=Matrix4x4.identity;
                if(seen){var old=previousPoses[id];previous=Matrix(orientation.Transposed*old.Basis,orientation.Transposed*SolarSystemMath.Difference(old.Center,world)*(1/size),(float)(old.Size/size));}
                properties.SetMatrix("_RingPreviousLocal",previous);properties.SetFloat("_RingHistoryValid",seen?1:0);
                currentPoses[id]=new CloudPose{Center=world,Basis=orientation,Size=size};
                cloud.Placement=new VirtualGeometryDrawPlacement{ObjectToWorld=Matrix4x4.identity,ObjectToCull=Matrix(orientation,SolarSystemMath.Difference(world,snapshot.Eye.Value),(float)size),CameraPosition=Vector3.zero,MaximumScale=(float)size,Properties=properties,OcclusionAllowed=false};
            }
            Submitted=used;
            for(int i=used;i<clouds.Count;i++)clouds[i].Active=false;

        }
        public bool WantsMotionFor(Camera camera)=>camera==owner&&used>0&&!disposed;
        public void SetCameraSupport(Camera camera,string reason){if(camera==owner&&reason!=null)Status=reason;}
        public void CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output)
        {if(disposed||camera!=owner)return;for(int i=0;i<used;i++)if(clouds[i].Active)output.Add(clouds[i]);}
        internal void EndCamera(Camera camera){if(camera==owner)Shader.SetGlobalFloat("_GasActiveBody",-1);}
        public void Dispose()
        {
            disposed=true;VirtualGeometryDrawableProviders.Remove(this);Shader.SetGlobalFloat("_GasActiveBody",-1);
            var old=page;var a=surface;var b=volume;page=null;
            VirtualGeometryRetiredResources.Retire(()=>{old?.Dispose();CoreUtils.Destroy(a);CoreUtils.Destroy(b);});
        }
        private sealed class Cloud:IVirtualGeometryMotionDrawable
        {
            internal SolarGasGiantRenderer Owner;internal bool Active;internal int DrawLayer;internal VirtualGeometryDrawPlacement Placement;
            internal readonly MaterialPropertyBlock Properties=new MaterialPropertyBlock();
            public Shader ApprovedShader=>Owner.surface.shader;public bool IsAlive=>Active&&!Owner.disposed;
            public int Layer=>DrawLayer;public bool EnableFrustumCulling=>false;public bool EnableOcclusionCulling=>false;
            public float LodErrorThresholdPixels=>SaturnRingAppearance.QualityLevel>=2?2:1;public float LodHysteresis=>.1f;
            public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage result){result=Owner.page;return IsAlive;}
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] planes,out VirtualGeometryDrawPlacement result){result=Placement;result.ViewProjection=view.ViewProjection;result.NearPlane=view.NearPlane;return IsAlive;}
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){material=Owner.surface;pass=material.FindPass(VirtualGeometryMaterials.PassName);return slot==0&&pass>=0;}
            public void MarkVirtualDrawn(){Owner.Drawn++;}
        }
    }
}
