using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using Omni.Rendering.Radial;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.SolarSystem.Exploration
{
    internal sealed partial class SolarSaturnRingRenderer
    {
        private struct RockPose{internal L.Vector3 Center;internal Matrix3 Basis;internal double Diameter;}
        private sealed class MotionHistory
        {
            internal Dictionary<ulong,RockPose> Previous=new Dictionary<ulong,RockPose>(),Current=new Dictionary<ulong,RockPose>();
            internal int Frame=-1;internal double Time,PreviousTime;internal bool Valid;
            internal uint Revision;
            internal L.Vector3 Center,PreviousCenter;internal Matrix3 Basis,PreviousBasis;
            internal Matrix4x4 RingMatrix;
        }
        private readonly Dictionary<Camera,MotionHistory> motionHistory=new Dictionary<Camera,MotionHistory>();
        internal bool LastMotionHistoryValid{get;private set;}
        private static Matrix4x4 Matrix(Matrix3 basis,Double3 translation)
        {
            var m=Matrix4x4.identity;
            m.SetColumn(0,new Vector4((float)basis.M00,(float)basis.M10,(float)basis.M20,0));
            m.SetColumn(1,new Vector4((float)basis.M01,(float)basis.M11,(float)basis.M21,0));
            m.SetColumn(2,new Vector4((float)basis.M02,(float)basis.M12,(float)basis.M22,0));
            m.SetColumn(3,new Vector4((float)translation.X,(float)translation.Y,(float)translation.Z,1));return m;
        }
        private void PrepareMotion(Camera camera,L.Vector3 center,Matrix3 basis,Double3 local,ViewSnapshot snapshot)
        {
            if(!motionHistory.TryGetValue(camera,out var h)){h=new MotionHistory();motionHistory.Add(camera,h);}
            if(h.Frame!=Time.frameCount){
                double now=SaturnRingAppearance.Seconds;
                h.Valid=h.Frame>=0&&Time.frameCount-h.Frame<=2&&now>=h.Time&&now-h.Time<.5&&h.Revision==SaturnRingAppearance.MotionRevision;
                h.Revision=SaturnRingAppearance.MotionRevision;
                h.PreviousTime=h.Time;h.Time=now;h.PreviousCenter=h.Center;h.Center=center;h.PreviousBasis=h.Basis;h.Basis=basis;
                var old=h.Previous;h.Previous=h.Current;h.Current=old;h.Current.Clear();h.Frame=Time.frameCount;
            }
            h.RingMatrix=h.Valid?Matrix(basis.Transposed*h.PreviousBasis,
                basis.Transposed*SolarSystemMath.Difference(h.PreviousCenter,snapshot.Eye.Value)+(basis.Transposed*h.PreviousBasis)*local):Matrix4x4.identity;
            LastMotionHistoryValid=h.Valid;
        }
        private void PreviousParticle(Camera camera,ulong id,L.Vector3 center,Matrix3 basis,double diameter,MaterialPropertyBlock properties)
        {
            var h=motionHistory[camera];RockPose previous=default;bool valid=h.Valid&&h.Previous.TryGetValue(id,out previous);
            var matrix=Matrix4x4.identity;
            if(valid){
                matrix=Matrix(basis.Transposed*previous.Basis,basis.Transposed*SolarSystemMath.Difference(previous.Center,center)*(1/diameter));
                float scale=(float)(previous.Diameter/diameter);for(int c=0;c<3;c++)matrix.SetColumn(c,matrix.GetColumn(c)*scale);
            }
            properties.SetMatrix("_RingPreviousLocal",matrix);properties.SetFloat("_RingHistoryValid",valid?1:0);
            h.Current[id]=new RockPose{Center=center,Basis=basis,Diameter=diameter};
        }
        private void PreviousField(Camera camera,MaterialPropertyBlock properties)
        {
            if(!motionHistory.TryGetValue(camera,out var h))return;
            properties.SetMatrix("_RingPreviousLocal",h.RingMatrix);properties.SetFloat("_RingHistoryValid",h.Valid?1:0);
            properties.SetFloat("_RingPreviousSeconds",(float)h.PreviousTime);
        }
    }
}
