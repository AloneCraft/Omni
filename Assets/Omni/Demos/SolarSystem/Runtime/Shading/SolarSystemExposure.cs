using System;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem の Main Camera 用の露出。Volume（Builder が作る PostProcess.asset）の ColorAdjustments.postExposure を毎フレーム設定します。
    /// 目標 EV は、照明の対象（見かけの大きさが最大の天体、または選択中の天体）で、画面に映る昼面の明るさ（放射照度 × 平均反射率 × 太陽円板の可視率）が
    /// 地球と同じ明るさになるように求めます。太陽に近いほど明るく、遠い惑星や反射率の低い月は大きく持ち上げます。
    /// 屋外の補正はMinEv〜MaxEv。ガス内部では最大6EVのカメラ順応を加えます（光源の物理値は変えません）。
    /// 変化の上限は EarthToMoonPhaseExposure と同じで、変化は 1 フレームあたり <see cref="MaxStepEv"/> 以下、時刻を飛ばしたとき（日付の指定・現在へ戻す）と最初のフレームだけ目標へ合わせます。
    /// 時計の倍率を上げて 1 フレームに何日進んでも、時刻を飛ばしたことにはしません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SolarSystemExposure:MonoBehaviour{
        /// <summary>地球を映すときの基準の露出補正（EarthToMoon の地球と同じ）。</summary>
        public const float EarthEv=0.2f;
        public const float MinEv=-1.0f,MaxEv=4.0f,MaxStepEv=0.1f;
        /// <summary>基準の昼面の明るさ（地球: 放射照度 2 × 平均反射率 0.3）。</summary>
        public const float ReferenceRadiance=0.6f;
        [SerializeField]private SolarSystemDirector m_Director;
        [SerializeField]private SolarSystemShading m_Shading;
        [SerializeField]private Volume m_Volume;
        private ColorAdjustments m_Adjustments;
        private bool m_Settled;
        private SolarSystemClock m_LastClock;
        private int m_LastJumpCount;
        private float m_GasAdaptation;
        private double m_LastGasAltitude=double.NaN;
        private SolarBody m_LastGasBody;
        public float CurrentEv{get;private set;}
        public float TargetEv{get;private set;}

        public void Configure(SolarSystemDirector director,SolarSystemShading shading,Volume volume){this.m_Director=director;this.m_Shading=shading;this.m_Volume=volume;}

        /// <summary>天体の平均反射率（線形、見た目の昼面の目安）。表にない天体は 0.3。</summary>
        public static float MeanAlbedo(SolarBody body)=>body switch{
            SolarBody.Sun=>1.0f,SolarBody.Mercury=>0.12f,SolarBody.Venus=>0.5f,SolarBody.Earth=>0.3f,SolarBody.Moon=>0.12f,SolarBody.Mars=>0.2f,
            SolarBody.Jupiter=>0.45f,SolarBody.Saturn=>0.45f,SolarBody.Uranus=>0.5f,SolarBody.Neptune=>0.4f,_=>0.3f,
        };

        /// <summary>放射照度・平均反射率・太陽円板の可視率から目標 EV を返します（地球の昼面で <see cref="EarthEv"/>）。</summary>
        public static float EvFor(float irradiance,float albedo,float visibility){
            float radiance=Mathf.Max(irradiance*albedo*Mathf.Max(visibility,1e-4f),1e-6f);
            return Mathf.Clamp(EarthEv+Mathf.Log(ReferenceRadiance/radiance,2f),MinEv,MaxEv);
        }

        /// <summary>
        /// 露出に使う反射率。地形の天体の表面の近く（天体の半径より低い）では、地表に描いている色の平均反射率（地形の定義の値）を使う。
        /// 球の画像と地表の色で明るさの基準が違う（月は元の画像が実際の反射率の 4 倍ほどに正規化されている）ので、表の値のままだと地面が白く飛ぶ。
        /// </summary>
        public static float AlbedoFor(SolarBody body,double altitudeRadii,ISolarSurfaceProbe surface){
            if(surface!=null&&altitudeRadii<1.0&&surface.IsSurfaceBody(body)){return (float)surface.MeanAlbedo(body);}
            return MeanAlbedo(body);
        }

        public static float Step(float current,float target,float maxStep){
            float delta=target-current;
            if(Mathf.Abs(delta)<=maxStep){return target;}
            return delta>0?current+maxStep:current-maxStep;
        }

        private void OnEnable(){this.m_Settled=false;this.m_GasAdaptation=0;this.m_LastGasAltitude=double.NaN;}

        private void LateUpdate(){
            if(!Application.isPlaying||this.m_Director==null||!this.m_Director.Started||this.m_Volume==null||this.m_Shading==null){return;}
            if(this.m_Adjustments==null){
                // profile は実行時の複製を返すので、資産の値を書き換えません。
                if(!this.m_Volume.profile.TryGet(out this.m_Adjustments)){return;}
                this.m_Adjustments.postExposure.overrideState=true;
            }
            SolarBody target=this.m_Director.SelectedBody??this.m_Director.Lighting.Target;
            this.TargetEv=this.m_Director.TryCatalogMinorExposure(out float minorEv)?minorEv:this.ComputeTarget(target);
            double nearest=double.PositiveInfinity;SolarBody nearestBody=SolarBody.Saturn;
            foreach(var giant in GasBodies){double altitude=SolarSystemMath.Difference(this.m_Director.CameraController.Position,this.m_Director.Position(giant)).Length-this.m_Director.Radius(giant);if(altitude<nearest){nearest=altitude;nearestBody=giant;}}
            float desired=GasInteriorBoost(nearest);
            float seconds=(float)Math.Max(0,this.m_Director.CameraDeltaSeconds);
            // カメラ保存状態の復元・他惑星への置換で、前の内部順応を次の撮影へ持ち越さない。
            // 通常の30km/sの連続落下では100km/フレームの不連続条件に入らない。
            bool discontinuity=double.IsNaN(m_LastGasAltitude)||nearestBody!=m_LastGasBody||Math.Abs(nearest-m_LastGasAltitude)>100000;
            if(discontinuity){m_GasAdaptation=desired;this.m_Settled=false;}
            else m_GasAdaptation=Mathf.MoveTowards(m_GasAdaptation,desired,seconds*2.5f);
            m_LastGasAltitude=nearest;m_LastGasBody=nearestBody;
            this.AdvanceFrame(this.TargetEv+m_GasAdaptation,this.m_Director.Clock);
            this.m_Adjustments.postExposure.value=this.CurrentEv;
        }

        /// <summary>
        /// 1 フレーム分、<see cref="CurrentEv"/> を目標へ近づけます。時刻が飛んだか（<see cref="SolarSystemClock.JumpCount"/> の変化、時計の置き換え）で判定し、
        /// 暦の秒の差では判定しません（倍率を上げると 1 フレームに 1 秒を超えて進むのは普通の進みで、飛んだのではないため）。
        /// </summary>
        internal void AdvanceFrame(float targetEv,SolarSystemClock clock){
            this.TargetEv=targetEv;
            bool jumped=!ReferenceEquals(clock,this.m_LastClock)||clock.JumpCount!=this.m_LastJumpCount;
            if(!this.m_Settled||jumped){this.CurrentEv=this.TargetEv;this.m_Settled=true;}
            else{this.CurrentEv=Step(this.CurrentEv,this.TargetEv,MaxStepEv);}
            this.m_LastClock=clock;this.m_LastJumpCount=clock.JumpCount;
        }

        private static readonly SolarBody[] GasBodies={SolarBody.Saturn,SolarBody.Jupiter,SolarBody.Uranus,SolarBody.Neptune};
        /// <summary>雲頂外から深部へ入るカメラの露出順応。放射照度・密度を変えない。</summary>
        internal static float GasInteriorBoost(double altitudeMeters){
            double t=Math.Clamp((80000-altitudeMeters)/130000,0,1);
            return (float)(6*t*t*t*(10+t*(-15+6*t)));
        }
        private float ComputeTarget(SolarBody body){
            if(body==SolarBody.Sun){return EarthEv;}
            int index=(int)body;
            float irradiance=this.m_Shading.Data.Sun[index].w;
            // カメラに最も近い表面の点（天体中心からカメラへの方向）で太陽円板がどれだけ見えるか。
            Double3 toCamera=SolarSystemMath.Difference(this.m_Director.CameraController.Position,this.m_Director.Position(body));
            double radius=this.m_Director.Radius(body);
            float albedo=AlbedoFor(body,toCamera.Length/radius-1,this.m_Director.CameraController.Surface);
            if(!(toCamera.Length>0)){return EvFor(irradiance,albedo,1f);}
            Double3 local=this.m_Director.Simulation.Frame.UnityRotation(body).Transposed*toCamera.Normalized;
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            var point=new Double3(local.X*radii.X,local.Y*radii.Z,local.Z*radii.Y);
            float visibility=(float)SolarShadingModel.EffectiveSunFraction(this.m_Shading.Data,body,point);
            return EvFor(irradiance,albedo,visibility);
        }
    }
}
