using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem.unity の1天体（太陽・惑星・月）。Logical Transform が位置と姿勢の正本で、SolarSystemDirector が毎フレーム
    /// 暦から書き込みます。形状は単位直径の球 Mesh を IAU の三軸半径でスケールしたもので、近づいても LOD・大気は切り替えません（地形のある天体は、近づくと SolarSurfaceController が VG の地形へ切り替え、この Mesh は縮めて隠します）。
    /// LocalScale は Mesh ローカル（X=本初子午線、Y=北極、Z=東経90°）の直径（メートル）です。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class SolarSystemBody:MonoBehaviour{
        [SerializeField]private SolarBody m_Body;
        private L.Transform m_Pose;
        public SolarBody Body=>this.m_Body;
        public string DisplayName=>this.m_Body.ToString();
        public L.Transform Pose{get{if(this.m_Pose==null){this.m_Pose=this.GetComponent<L.Transform>();}return this.m_Pose;}}
        /// <summary>赤道半径（メートル、IAU/NAIF pck00011）。カメラの最低高度・照明対象の選択・ラベルに使います。</summary>
        public double EquatorialRadiusMeters=>SolarSystemEphemeris.RadiiMeters(this.m_Body).X;
        /// <summary>SolarSystemSceneBuilder が天体を割り当てます。</summary>
        public void Configure(SolarBody body){this.m_Body=body;}

        /// <summary>Mesh ローカルの直径（メートル）。三軸半径 (a, b, c) を (2a, 2c, 2b) に並べ替えたもの。</summary>
        public static L.Vector3 DiameterScale(SolarBody body){
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            return SolarSystemMath.Vector(radii.X*2,radii.Z*2,radii.Y*2);
        }

        /// <summary>親空間（LogicalWorld）での位置と姿勢を書き込み、Unity Transform の表示 Proxy を同期します。</summary>
        public void Apply(L.Vector3 position,L.Quaternion rotation){
            L.Transform pose=this.Pose;
            pose.LocalPosition=position;pose.LocalRotation=rotation;pose.SyncUnityTransform();
        }
    }
}
