using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>EarthToMoon2.unityのDemo Directorに付き、同時刻のBakeで乗り物を動かし、扉と把持間隔を時刻から復元します。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoon2RideRig:MonoBehaviour{
        [SerializeField]private EarthToMoon2RideBake m_Bake;
        [SerializeField]private EarthToMoon2RideBake m_PreviewBake;
        [SerializeField]private L.Transform[] m_Vehicles;
        [SerializeField]private Transform[] m_Doors;
        [SerializeField]private Transform[] m_Grips;
        public void Configure(EarthToMoon2RideBake bake,EarthToMoon2RideBake preview,L.Transform[] vehicles,Transform[] doors,Transform[] grips){this.m_Bake=bake;this.m_PreviewBake=preview;this.m_Vehicles=vehicles;this.m_Doors=doors;this.m_Grips=grips;}
        /// <summary>演出時刻(秒)の乗り物・扉・把持部を適用します。</summary>
        /// <param name="time">再生中Timelineの秒。previewがtrueなら確認区間の0〜85秒です。</param>
        /// <param name="preview">月側確認区間のBakeを使うときtrueです。</param>
        public void Apply(double time,bool preview=false){
            if(this.m_Bake==null){return;}
            var bake=this.m_Bake;if(preview){bake=this.m_PreviewBake;}
            for(int i=0;i<this.m_Vehicles.Length;i++){
                var pose=bake.Sample(i,time);this.m_Vehicles[i].LocalPosition=pose.Position;this.m_Vehicles[i].LocalRotation=EarthToMoon2Math.Rotation(pose.Rotation);this.m_Vehicles[i].SyncUnityTransform();
            }
            double mainTime=time;
            if(preview){mainTime=EarthToMoon2RideModel.PreviewStart+time*(EarthToMoon2RideModel.Duration-EarthToMoon2RideModel.PreviewStart)/85;}
            var frame=EarthToMoon2RideModel.Evaluate(mainTime);
            for(int i=0;i<this.m_Doors.Length;i++){
                float open=frame.EarthDoor;if(i%3==1){open=frame.MoonDoor;}if(i%3==2){open=frame.ShipDoor;}
                Vector3 p=this.m_Doors[i].localPosition;p.y=1.15f+open*2.5f;this.m_Doors[i].localPosition=p;
            }
            for(int i=0;i<this.m_Grips.Length;i++){
                double thickness=EarthToMoon2TetherModel.EarthArea(frame.EarthAltitude);if(i>=2){thickness=EarthToMoon2TetherModel.MoonArea(frame.MoonAltitude);}
                float sign=1;if(i%2==0){sign=-1;}
                Vector3 p=this.m_Grips[i].localPosition;p.z=sign*(0.15f+(float)thickness/2);this.m_Grips[i].localPosition=p;
            }
        }
    }
}
