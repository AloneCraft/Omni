using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>同時刻のBakeで乗り物を動かし、扉と把持間隔を時刻から復元します。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoonRideRig:MonoBehaviour{
        [SerializeField]private EarthToMoonRideBake m_Bake;
        [SerializeField]private EarthToMoonRideBake m_PreviewBake;
        [SerializeField]private L.Transform[] m_Vehicles;
        [SerializeField]private Transform[] m_Doors;
        [SerializeField]private Transform[] m_Grips;
        public void Configure(EarthToMoonRideBake bake,EarthToMoonRideBake preview,L.Transform[] vehicles,Transform[] doors,Transform[] grips){this.m_Bake=bake;this.m_PreviewBake=preview;this.m_Vehicles=vehicles;this.m_Doors=doors;this.m_Grips=grips;}
        public void Apply(double time,bool preview=false){
            if(this.m_Bake==null){return;}
            var bake=this.m_Bake;if(preview){bake=this.m_PreviewBake;}
            for(int i=0;i<3;i++){
                var pose=bake.Sample(i,time);this.m_Vehicles[i].LocalPosition=pose.Position;this.m_Vehicles[i].LocalRotation=EarthToMoonMath.Rotation(pose.Rotation);this.m_Vehicles[i].SyncUnityTransform();
            }
            double mainTime=time;if(preview){mainTime=265+time*95/85;}var frame=EarthToMoonRideModel.Evaluate(mainTime);
            for(int i=0;i<this.m_Doors.Length;i++){
                float open=frame.EarthDoor;if(i%3==1){open=frame.MoonDoor;}if(i%3==2){open=frame.ShipDoor;}
                Vector3 p=this.m_Doors[i].localPosition;p.y=1.15f+open*2.5f;this.m_Doors[i].localPosition=p;
            }
            for(int i=0;i<this.m_Grips.Length;i++){
                double thickness=EarthToMoonTetherModel.EarthArea(frame.EarthAltitude);if(i>=2){thickness=EarthToMoonTetherModel.MoonArea(frame.MoonAltitude);}
                float sign=1;if(i%2==0){sign=-1;}Vector3 p=this.m_Grips[i].localPosition;p.z=sign*(0.15f+(float)thickness/2);this.m_Grips[i].localPosition=p;
            }
        }
    }
}
