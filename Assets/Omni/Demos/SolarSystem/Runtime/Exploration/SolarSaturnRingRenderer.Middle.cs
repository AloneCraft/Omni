using System;
using System.Collections.Generic;
using Omni.Rendering.Radial;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using L = Omni.Logical;
using Vector3 = UnityEngine.Vector3;

[assembly:Omni.OmniRuntimeShaderLookup("Omni/SolarSystem/SaturnRingParticleField","中距離の固定氷粒をGPU上で同じfieldから生成するため")]

namespace Omni.SolarSystem.Exploration
{
    internal sealed partial class SolarSaturnRingRenderer
    {
        private Material middleMaterial;
        public int LastMiddleBlockCount { get; private set; }
        private sealed class MiddleView
        {
            internal readonly List<Vector4> Blocks = new List<Vector4>();
            internal GraphicsBuffer Buffer;
        }
        private readonly Dictionary<Camera,MiddleView> middleViews = new Dictionary<Camera,MiddleView>();
        private bool RenderMiddleField(Camera camera,int layer,ViewSnapshot snapshot,Matrix3 frame,Double3 eye,double projection,BuildLighting lighting)
        {
            LastMiddleBlockCount=0;
            if(middleMaterial==null)
            {
                var shader=Resources.Load<Shader>("SolarSystem/SaturnRingParticleField");
                if(shader==null||!shader.isSupported)return Fail("MiddleFieldShaderUnavailable");
                middleMaterial=new Material(shader){name="Saturn GPU 2D field (owned)",hideFlags=HideFlags.HideAndDontSave,enableInstancing=true};
            }
            if(!middleViews.TryGetValue(camera,out var view)){view=new MiddleView();middleViews.Add(camera,view);}view.Blocks.Clear();
            const int tiles=32;const double width=tiles*SaturnRingParticleField.TileMeters;const double bound=363;
            double range=SaturnRingParticleField.MaximumResolvedDistance(projection);
            long bx=(long)Math.Floor(eye.X/width),bz=(long)Math.Floor(eye.Z/width);int extent=(int)Math.Ceiling(range/width)+1;
            var frustum=snapshot.Frustum;double tanV=Math.Tan(frustum.VerticalFieldOfViewDegrees*Math.PI/360),tanH=tanV*frustum.Aspect;
            Vector3 forward=frustum.Forward,up=frustum.Up,right=Vector3.Cross(up,forward).normalized;
            for(long x=bx-extent;x<=bx+extent;x++)for(long z=bz-extent;z<=bz+extent;z++)
            {
                double dx=x*width-eye.X,dz=z*width-eye.Z;
                var center=new Double3(dx+width*.5,-eye.Y,dz+width*.5);
                if(center.Length-bound>range)continue;
                Double3 world=frame*center;var c=new Vector3((float)world.X,(float)world.Y,(float)world.Z);
                double depth=Vector3.Dot(forward,c),horizontal=Vector3.Dot(right,c),vertical=Vector3.Dot(up,c);
                if(depth+bound<0||Math.Abs(horizontal)>depth*tanH+bound*Math.Sqrt(1+tanH*tanH)||Math.Abs(vertical)>depth*tanV+bound*Math.Sqrt(1+tanV*tanV))continue;
                long tx=x*tiles,tz=z*tiles;
                view.Blocks.Add(new Vector4((float)dx,(float)dz,(tx%16+16)%16,(tz%16+16)%16));
            }
            if(view.Blocks.Count==0)return true;
            if(view.Buffer==null||view.Buffer.count<view.Blocks.Count)
            {
                var old=view.Buffer;if(old!=null)VirtualGeometryRetiredResources.Retire(old.Dispose);
                view.Buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Mathf.NextPowerOfTwo(view.Blocks.Count),16);
            }
            view.Buffer.SetData(view.Blocks);
            if(!lighting(snapshot.Eye.Value,range,out var solar))return Fail("MiddlePhysicalLightingUnavailable");
            var basis=new L.Matrix3x3(SolarSystemMath.Number(frame.M00),SolarSystemMath.Number(frame.M01),SolarSystemMath.Number(frame.M02),
                SolarSystemMath.Number(frame.M10),SolarSystemMath.Number(frame.M11),SolarSystemMath.Number(frame.M12),
                SolarSystemMath.Number(frame.M20),SolarSystemMath.Number(frame.M21),SolarSystemMath.Number(frame.M22));
            if(!L.RenderPose.TryCreate(snapshot.Eye,basis,true,out var pose)||!DrawTransform.TryCreate(snapshot.WarpCenter,pose,out var draw))return Fail("MiddleLogicalPoseUnavailable");
            var properties=new MaterialPropertyBlock();var gpu=snapshot.GpuFrame;
            Omni.RadialGlobalRenderSystem.WriteRadialTransformParameters(properties,in draw);Omni.RadialGlobalRenderSystem.WriteGpuFrameParameters(properties,in gpu);
            PreviousField(camera,properties);
            properties.SetBuffer("_RingFieldBlocks",view.Buffer);properties.SetVector("_RingFieldEye",new Vector4((float)eye.X,(float)eye.Y,(float)eye.Z,(float)projection));
            properties.SetVector("_RingFieldWindow",new Vector4((float)SaturnRingParticleField.WindowStart(projection),(float)SaturnRingParticleField.WindowEnd(projection),0,0));
            properties.SetFloat("_RingBatch",2);properties.SetVector(SunId,solar.Sun);properties.SetFloat(AngleId,solar.SunAngle);properties.SetVectorArray(OccId,solar.Occluders);properties.SetFloat(AlbedoId,.6f);
            float diameter=(float)(range*2);properties.SetFloat(DiameterId,diameter);
            properties.SetVector(Row0Id,new Vector4((float)frame.M00,(float)frame.M01,(float)frame.M02,0)/diameter);
            properties.SetVector(Row1Id,new Vector4((float)frame.M10,(float)frame.M11,(float)frame.M12,0)/diameter);
            properties.SetVector(Row2Id,new Vector4((float)frame.M20,(float)frame.M21,(float)frame.M22,0)/diameter);
            var args=new RenderParams(middleMaterial){camera=camera,layer=layer,matProps=properties,worldBounds=new Bounds(camera.transform.position,Vector3.one*(camera.farClipPlane*2)),motionVectorMode=MotionVectorGenerationMode.Object,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
            Graphics.RenderPrimitives(args,MeshTopology.Triangles,tiles*tiles*SaturnRingParticleField.GrainsPerTile*6,view.Blocks.Count);
            LastMiddleBlockCount=view.Blocks.Count;return true;
        }
        private void ReleaseMiddleField()
        {
            foreach(var view in middleViews.Values){var buffer=view.Buffer;if(buffer!=null)VirtualGeometryRetiredResources.Retire(buffer.Dispose);}middleViews.Clear();
            var owned=middleMaterial;middleMaterial=null;VirtualGeometryRetiredResources.Retire(()=>Release(owned));
        }
    }
}
