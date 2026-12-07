using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Omni.Earth.Demo;

namespace Omni.Earth2{
    /// <summary>
    /// Earth2 の自由飛行(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「カメラ」)。W/S で前後、A/D で左右、E/Space で上昇、Q/Ctrl で下降、Shift で 5 倍。
    /// 向きと俯角は <see cref="EarthOrbitCamera"/> の右ドラッグ(マウス)で変える。速さは地面からの高さに比例し(地上でも 1 秒に約 5 m 以上)、地面より下へは行かない
    /// (高さはカメラの部品が足元の地面から測る。下限は目の高さ)。入力は Input System。
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EarthOrbitCamera))]
    public sealed class Earth2FreeFlight:MonoBehaviour{
        /// <summary>1 秒に進む距離の、地面からの高さに対する比。</summary>
        [SerializeField,Min(0.01f)] private float speedPerAltitude=0.6f;
        [SerializeField,Min(0.1f)] private float minimumSpeed=5f;

        private EarthOrbitCamera orbit;

        /// <summary>自由飛行の動きのキーが押されているか(決まった飛行を止めるため)。</summary>
        public static bool AnyMoveKey(Keyboard keyboard){
            if(keyboard==null){return false;}
            return keyboard.wKey.isPressed||keyboard.sKey.isPressed||keyboard.aKey.isPressed||keyboard.dKey.isPressed||
                keyboard.qKey.isPressed||keyboard.eKey.isPressed||keyboard.spaceKey.isPressed||keyboard.leftCtrlKey.isPressed;
        }

        private void Update(){
            if(!Application.isPlaying){return;}
            Keyboard keyboard=Keyboard.current;
            if(!AnyMoveKey(keyboard)){return;}
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            double forward=(keyboard.wKey.isPressed?1:0)-(keyboard.sKey.isPressed?1:0);
            double right=(keyboard.dKey.isPressed?1:0)-(keyboard.aKey.isPressed?1:0);
            double up=(keyboard.eKey.isPressed||keyboard.spaceKey.isPressed?1:0)-(keyboard.qKey.isPressed||keyboard.leftCtrlKey.isPressed?1:0);
            double boost=keyboard.leftShiftKey.isPressed?5:1;
            double altitude=this.orbit.AltitudeMeters;
            double speed=Math.Max(this.minimumSpeed,altitude*this.speedPerAltitude)*boost;
            double dt=Time.deltaTime;
            Step(this.orbit.LatitudeDegrees,this.orbit.LongitudeDegrees,this.orbit.HeadingDegrees,forward*speed*dt,right*speed*dt,out double latitude,out double longitude);
            // 上下は高さの比で(上空でも地上でも同じ感覚)
            double newAltitude=altitude*Math.Pow(1.0+0.8*boost*dt,up);
            this.orbit.SetPose(latitude,longitude,newAltitude,this.orbit.HeadingDegrees,this.orbit.PitchDegrees);
        }

        /// <summary>緯度・経度から、向き heading(度、0 = 北)へ forward m、右へ right m 進んだ所(大円の上。地球の平均半径)。</summary>
        public static void Step(double latitude,double longitude,double heading,double forward,double right,out double newLatitude,out double newLongitude){
            double distance=Math.Sqrt(forward*forward+right*right);
            if(distance<=0){newLatitude=latitude;newLongitude=longitude;return;}
            double bearing=(heading+Math.Atan2(right,forward)*180.0/Math.PI)*Math.PI/180.0;
            double angular=distance/Omni.Earth.EarthDefinition.RadiusMeters;
            double la=latitude*Math.PI/180.0,lo=longitude*Math.PI/180.0;
            double la2=Math.Asin(Math.Sin(la)*Math.Cos(angular)+Math.Cos(la)*Math.Sin(angular)*Math.Cos(bearing));
            double lo2=lo+Math.Atan2(Math.Sin(bearing)*Math.Sin(angular)*Math.Cos(la),Math.Cos(angular)-Math.Sin(la)*Math.Sin(la2));
            newLatitude=la2*180.0/Math.PI;newLongitude=lo2*180.0/Math.PI;
        }
    }
}
