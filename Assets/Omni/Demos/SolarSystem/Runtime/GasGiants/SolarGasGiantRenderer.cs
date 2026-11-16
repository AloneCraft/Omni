using System;
using Omni.GasGiants;
using Omni.Rendering.Radial;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Vector3=UnityEngine.Vector3;

[assembly:Omni.OmniRuntimeShaderLookup("Omni/SolarSystem/GasGiantVolume","Windows/WebGPU共通フラクタル体積雲")]
namespace Omni.SolarSystem
{
    /// <summary>SolarSystem Directorが所有する体積雲。旧VG pageの生成・常駐を要求しない。</summary>
    internal sealed partial class SolarGasGiantRenderer:IDisposable
    {
        private Material volume;private GasPass pass;private SolarSystemShading physicalLighting;
        private bool disposed;private Camera owner,currentOwner;private SolarBody? currentBody;
        private double currentTime,weatherEpoch;private int frame=-1;private uint revision;
        private Double3 currentEye,previousEye;private Matrix4x4 currentProjection,previousProjection;private double previousTime;
        internal int Submitted=>0;internal int Drawn=>0; // 旧VG測定との互換。体積成功を捏造しない。
        internal int VolumeDraws{get;private set;}
        internal string Status{get;private set;}="Inactive";
        internal SolarBody? ActiveBody{get;private set;}
        internal double AltitudeKm{get;private set;}
        internal int Samples{get;private set;}
        internal bool HistoryValid{get;private set;}
        internal long GpuBytes=>noiseBytes+(pass?.AllocatedBytes??0);
        internal double VolumeGpuMilliseconds=>pass?.GpuMilliseconds??-1;
        internal const string Backend="FractalVolumeV1";
        internal static int DiagnosticMode; // 0 combined, 1 base, 2 detail, 3 off, 4 flow, 5 transmission, 6 light, 7 history
        internal static RTHandle MotionEvidenceTarget;
        internal static Camera MotionEvidenceCamera;
        internal int MotionEvidenceFrame{get;private set;}=-1;
        private long noiseBytes;
        private static readonly SolarBody[] Giants={SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune};
        internal const double LightningPeriodSeconds=3.7;
        internal const long LightningCycleSpan=1L<<20;
        /// <summary>固定の基準時刻（2026-10-30 23:43:35 UTC）の前後で、渦と風の基準を動かさない幅（秒、約48.5日）。この中は固定の基準時刻からの秒をそのまま渡す（floatの刻みは0.25秒以下）。</summary>
        internal const double FixedWeatherEpochRangeSeconds=1<<22;
        /// <summary>固定の幅の外で、渦と風の基準を置く間隔（秒）。置いた直後の秒は±半分以内で、floatの刻みは約0.0005秒以下。</summary>
        internal const double WeatherEpochGridSeconds=8192;
        /// <summary>Shaderへ渡す雲の時刻。固定の基準時刻からの秒をそのままfloatにすると、離れた日付で刻みが秒単位まで粗くなる。doubleのまま小さい値にしてから渡す。</summary>
        internal readonly struct StormClock{
            /// <summary>渦と風に使う秒。渦と風の基準（ResolveWeatherEpoch）からの秒。</summary>
            internal readonly float WeatherSeconds;
            /// <summary>雷の周期の中の秒（0以上 LightningPeriodSeconds 以下）。</summary>
            internal readonly float LightningPhaseSeconds;
            /// <summary>雷の周期の番号（位置を決める乱数の種）。floatが整数を区別できる ±LightningCycleSpan/2 に折り返す。</summary>
            internal readonly float LightningCycle;
            internal StormClock(float weatherSeconds,float lightningPhaseSeconds,float lightningCycle){
                WeatherSeconds=weatherSeconds;LightningPhaseSeconds=lightningPhaseSeconds;LightningCycle=lightningCycle;
            }
        }
        /// <summary>
        /// 前のフレームから雲の絵が続いているか。続いていないのは、前のフレームに同じ天体の雲を描いていないときと、
        /// 1フレームの時刻の差で渦の中心が1周以上回るとき（時刻を飛ばした、または1日/秒以上の速送り）。
        /// </summary>
        internal static bool WeatherContinues(bool drawnLastFrame,double stepSeconds,double vortexRadiansPerSecond)=>drawnLastFrame&&Math.Abs(stepSeconds*vortexRadiansPerSecond)<2*Math.PI;
        /// <summary>
        /// 渦と風の基準（固定の基準時刻からの秒）を決める。渦と風は時間とともに巻き続ける量なので、基準を動かすと雲の配置が切り替わる。
        /// 絵が続いている間は動かさず、続いていないフレームでだけ選び直す。固定の基準時刻の近くは0（固定の基準時刻そのもの）、遠くは今に最も近い格子の点。
        /// </summary>
        internal static double ResolveWeatherEpoch(double epoch,double now,bool continuous){
            if(continuous)return epoch;
            return Math.Abs(now)<=FixedWeatherEpochRangeSeconds?0:Math.Round(now/WeatherEpochGridSeconds)*WeatherEpochGridSeconds;
        }
        /// <summary>前のフレームの絵を混ぜてよいか。渦と風の基準を付け替えたフレームと、時刻がふつうの進みの2倍（最低0.5秒）以上動いたフレームは混ぜない。</summary>
        internal static bool WeatherHistoryUsable(double stepSeconds,double ordinaryStepSeconds,bool timeOverridden,bool rebased)=>!rebased&&Math.Abs(stepSeconds)<(timeOverridden?.5:Math.Max(.5,ordinaryStepSeconds*2));
        /// <summary>固定の基準時刻からの秒を、Shaderへ渡す形にする。雷は時刻だけで決まり、渦と風は weatherEpoch からの秒になる。</summary>
        internal static StormClock ResolveStormClock(double now,double weatherEpoch){
            long cycle=(long)Math.Floor(now/LightningPeriodSeconds);
            double phase=Math.Min(Math.Max(now-cycle*LightningPeriodSeconds,0),LightningPeriodSeconds);
            long half=LightningCycleSpan/2,folded=((cycle+half)%LightningCycleSpan+LightningCycleSpan)%LightningCycleSpan-half;
            return new StormClock((float)(now-weatherEpoch),(float)phase,folded);
        }
        internal SolarGasGiantRenderer(){}
        private bool Ensure(){
            if(volume!=null)return true;
            var shader=Resources.Load<Shader>("SolarSystem/GasGiantVolume");
            if(shader==null||!shader.isSupported){Status="GasVolumeShaderUnavailable";return false;}
            volume=CoreUtils.CreateEngineMaterial(shader);pass=new GasPass(this,volume);return true;
        }
        private static Double3 Cross(Double3 a,Double3 b)=>new Double3(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        private static Vector4 Vector(Double3 p,float w=0)=>new Vector4((float)p.X,(float)p.Y,(float)p.Z,w);
        private static Matrix4x4 Matrix(Matrix3 b){var m=Matrix4x4.identity;m.SetColumn(0,Vector(new Double3(b.M00,b.M10,b.M20)));m.SetColumn(1,Vector(new Double3(b.M01,b.M11,b.M21)));m.SetColumn(2,Vector(new Double3(b.M02,b.M12,b.M22)));return m;}
        internal void Submit(SolarSystemDirector director,Camera camera,int layer){
            ActiveBody=null;Status="Inactive";Shader.SetGlobalFloat("_GasActiveBody",-1);
            if(disposed||camera!=director.RenderCamera||!director.Started||director.CompareActive)return;
            SolarBody? body=null;Double3 bodyEye=default;double nearest=double.PositiveInfinity;
            foreach(var candidate in Giants){
                var eye=director.BodyToWorld(candidate).Transposed*SolarSystemMath.Difference(director.CameraController.Position,director.Position(candidate));
                double altitude=eye.Length-director.Radius(candidate);
                if(altitude<400000&&altitude>-60001&&Math.Abs(altitude)<nearest){nearest=Math.Abs(altitude);body=candidate;bodyEye=eye;}
            }
            if(!body.HasValue||!Ensure())return;
            var profile=Resources.Load<GasGiantCloudProfile>("SolarSystem/"+body.Value+"GasCloud");
            if(profile==null||!profile.Ready){Status="GasNoiseAssetsUnavailable";return;}
            var lighting=ResolvePhysicalLighting(director);
            if(lighting==null||!lighting.Valid){Status="GasPhysicalLightingUnavailable";return;}
            if(!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(),out _)){Status="GasCameraSnapshotUnavailable";return;}
            owner=camera;ActiveBody=body;double radius=director.Radius(body.Value);
            // 原点と嵐の軸は生成資産に固定する。再接近やcamera移動でリセットしない。
            var axis=profile.StormAxis.normalized;var up=new Double3(axis.x,axis.y,axis.z);
            var east=Cross(new Double3(0,1,0),up).Normalized;if(east.Length<.1)east=new Double3(1,0,0);
            var north=Cross(up,east).Normalized;
            var basis=new Matrix3(east.X,up.X,north.X,east.Y,up.Y,north.Y,east.Z,up.Z,north.Z);
            var worldBasis=director.BodyToWorld(body.Value)*basis;
            var eyeKm=basis.Transposed*(bodyEye-up*radius)*.001;
            AltitudeKm=(bodyEye.Length-radius)*.001;
            double? overridden=SaturnRingAppearance.TimeOverride;
            double now=overridden??director.Clock.TtSeconds-SolarTime.UtcToTtSeconds(new DateTime(2026,10,30,23,43,35,DateTimeKind.Utc));
            bool sameFrame=frame==Time.frameCount&&currentOwner==camera;
            if(!sameFrame){
                bool drawnBefore=currentBody==body&&frame>=0&&Time.frameCount-frame<=2;
                double step=now-currentTime,ordinaryStep=Math.Abs(director.Clock.Scale*director.CameraDeltaSeconds);
                // 録画・検査の固定の時刻（TimeOverride）は、固定の基準時刻からの秒をそのまま渡す。
                double epoch=overridden.HasValue?0:ResolveWeatherEpoch(weatherEpoch,now,WeatherContinues(drawnBefore,step,profile.VortexRadiansPerSecond));
                // 渦と風の基準を付け替えたフレームは雲の配置が前と続かないので、前フレームの絵を混ぜない。
                HistoryValid=drawnBefore&&currentOwner==camera&&revision==SaturnRingAppearance.MotionRevision&&WeatherHistoryUsable(step,ordinaryStep,overridden.HasValue,epoch!=weatherEpoch);
                weatherEpoch=epoch;
                previousEye=currentEye;previousProjection=currentProjection;previousTime=currentTime;
            }
            var clock=ResolveStormClock(now,weatherEpoch);
            Samples=SaturnRingAppearance.QualityLevel>=2?32:AltitudeKm<=profile.TopKm?64:48;
            Shader.SetGlobalVector("_GasEye",Vector(eyeKm,(float)(radius*.001)));
            Shader.SetGlobalColor("_GasCloudColor",profile.CloudColor.linear);Shader.SetGlobalColor("_GasDeepColor",profile.DeepColor.linear);
            Shader.SetGlobalVector("_GasSettings",new Vector4(0,profile.Density,profile.StormRadiusKm,0));
            Shader.SetGlobalVector("_GasLayer",new Vector4(profile.TopKm,profile.BottomKm,profile.Seed,Samples));
            Shader.SetGlobalVector("_GasStorm",new Vector4(clock.WeatherSeconds,profile.Lightning,profile.VortexRadiansPerSecond,profile.VerticalShear));
            Shader.SetGlobalVector("_GasLightningClock",new Vector4(clock.LightningPhaseSeconds,clock.LightningCycle,0,0));
            Shader.SetGlobalVector("_GasNorth",Vector(basis.Transposed*new Double3(0,1,0)));
            new GasGiantCloudParameters(profile).ApplyGlobals();noiseBytes=profile.NoiseBytes;
            var sun=lighting.Data.Sun[(int)body.Value];Shader.SetGlobalVector("_GasSun",Vector(basis.Transposed*new Double3(sun.x,sun.y,sun.z),sun.w));
            var rotation=director.CameraController.Rotation;
            Double3 Local(Vector3 v)=>worldBasis.Transposed*new Double3(v.x,v.y,v.z);
            double tan=Math.Tan(camera.fieldOfView*Math.PI/360);
            Shader.SetGlobalVector("_GasRight",Vector(Local(rotation*Vector3.right)*(tan*camera.aspect)));
            Shader.SetGlobalVector("_GasUp",Vector(Local(rotation*Vector3.up)*tan));Shader.SetGlobalVector("_GasForward",Vector(Local(rotation*Vector3.forward)));
            var view=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation))*Matrix(worldBasis);
            var projection=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true)*view;
            Shader.SetGlobalMatrix("_GasPreviousViewProjection",HistoryValid?previousProjection:projection);
            Shader.SetGlobalVector("_GasPreviousEye",Vector(HistoryValid?previousEye:eyeKm));
            Shader.SetGlobalVector("_GasHistory",new Vector4(HistoryValid?1:0,HistoryValid?(float)(now-previousTime):0,profile.HistoryWeight,DiagnosticMode));
            Shader.SetGlobalVector("_GasTemporal",new Vector4(Time.frameCount%16,SaturnRingAppearance.DebugEnabled?1:0,0,0));
            Shader.SetGlobalFloat("_GasActiveBody",(int)body.Value);Shader.SetGlobalFloat("_GasSurfaceFade",(float)SolarGasCinematicPath.Ease((220-AltitudeKm)/120));
            if(DiagnosticMode!=3)camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            if(!sameFrame){currentEye=eyeKm;currentProjection=projection;currentTime=now;currentBody=body;currentOwner=camera;frame=Time.frameCount;revision=SaturnRingAppearance.MotionRevision;}
            Status=Backend;
        }
        private SolarSystemShading ResolvePhysicalLighting(SolarSystemDirector director){
            if(physicalLighting!=null&&physicalLighting.isActiveAndEnabled&&physicalLighting.gameObject.scene==director.gameObject.scene)return physicalLighting;
            SolarSystemShading found=null;
            foreach(var root in director.gameObject.scene.GetRootGameObjects())foreach(var candidate in root.GetComponentsInChildren<SolarSystemShading>(true))if(candidate.isActiveAndEnabled){if(found!=null){Status="AmbiguousPhysicalLighting";return null;}found=candidate;}
            physicalLighting=found;return found;
        }
        internal void EndCamera(Camera camera){if(camera==owner)Shader.SetGlobalFloat("_GasActiveBody",-1);}
        public void Dispose(){disposed=true;Shader.SetGlobalFloat("_GasActiveBody",-1);pass?.Dispose();pass=null;CoreUtils.Destroy(volume);volume=null;}
    }
}
