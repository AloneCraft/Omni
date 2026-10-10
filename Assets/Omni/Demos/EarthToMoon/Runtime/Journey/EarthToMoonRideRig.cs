using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoon.unityのDemo Directorに付き、同時刻のBakeで乗り物を動かし、扉と把持間隔を時刻から復元します。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoonRideRig:MonoBehaviour{
        [SerializeField]private EarthToMoonRideBake m_Bake;
        [SerializeField]private EarthToMoonRideBake m_PreviewBake;
        [SerializeField]private L.Transform[] m_Vehicles;
        [SerializeField]private Transform[] m_Doors;
        [SerializeField]private Transform[] m_Grips;
        private bool m_MissingBakeReported;
        public void Configure(EarthToMoonRideBake bake,EarthToMoonRideBake preview,L.Transform[] vehicles,Transform[] doors,Transform[] grips){this.m_Bake=bake;this.m_PreviewBake=preview;this.m_Vehicles=vehicles;this.m_Doors=doors;this.m_Grips=grips;}
        /// <summary>本編の乗り物Bake(Timeline/JourneyRides.asset)。資産が無ければnullです。</summary>
        public EarthToMoonRideBake Bake=>this.m_Bake;
        /// <summary>月側確認区間の乗り物Bake(Timeline/LunarGateRides.asset)。資産が無ければnullです。</summary>
        public EarthToMoonRideBake PreviewBake=>this.m_PreviewBake;
        /// <summary>演出時刻(秒)の乗り物・扉・把持部を適用します。</summary>
        /// <param name="time">再生中Timelineの秒。previewがtrueなら確認区間の0〜85秒です。</param>
        /// <param name="preview">月側確認区間のBakeを使うときtrueです。</param>
        public void Apply(double time,bool preview=false){
            var bake=this.m_Bake;if(preview){bake=this.m_PreviewBake;}
            if(this.m_Bake==null||bake==null){
                // 乗り物Bakeはgitで管理しない生成物なので、資産が無いまま読み込まれることがある。乗り物が止まる原因を黙らずに1回だけ知らせる。
                if(!this.m_MissingBakeReported){
                    this.m_MissingBakeReported=true;
                    Debug.LogError("[EarthToMoon] 乗り物の姿勢Bake(Timeline/JourneyRides.asset・LunarGateRides.asset)の参照がないため、乗り物と扉を動かせません。"+
                        "Editorでは起動時に固定GUIDで作り直されます(できなければConsoleに[EarthToMoon]のエラーが出ます)。Playerでは、ビルドに含まれていません。",this);
                }
                return;
            }
            for(int i=0;i<this.m_Vehicles.Length;i++){
                var pose=bake.Sample(i,time);this.m_Vehicles[i].LocalPosition=pose.Position;this.m_Vehicles[i].LocalRotation=EarthToMoonMath.Rotation(pose.Rotation);this.m_Vehicles[i].SyncUnityTransform();
            }
            double mainTime=time;
            if(preview){mainTime=EarthToMoonRideModel.PreviewStart+time*(EarthToMoonRideModel.Duration-EarthToMoonRideModel.PreviewStart)/85;}
            var frame=EarthToMoonRideModel.Evaluate(mainTime);
            for(int i=0;i<this.m_Doors.Length;i++){
                float open=frame.EarthDoor;if(i%3==1){open=frame.MoonDoor;}if(i%3==2){open=frame.ShipDoor;}
                Vector3 p=this.m_Doors[i].localPosition;p.y=1.15f+open*2.5f;this.m_Doors[i].localPosition=p;
            }
            for(int i=0;i<this.m_Grips.Length;i++){
                double thickness=EarthToMoonTetherModel.EarthArea(frame.EarthAltitude);if(i>=2){thickness=EarthToMoonTetherModel.MoonArea(frame.MoonAltitude);}
                float sign=1;if(i%2==0){sign=-1;}
                Vector3 p=this.m_Grips[i].localPosition;p.z=sign*(0.15f+(float)thickness/2);this.m_Grips[i].localPosition=p;
            }
        }
    }
}
