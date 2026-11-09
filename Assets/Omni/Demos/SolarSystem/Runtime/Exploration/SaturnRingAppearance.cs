using System;
using UnityEngine;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Exploration
{
    /// <summary>SolarSystemの固定粒の姿勢と撮影条件。絶対時刻から求め、再表示やLOD切替で積算し直さない。</summary>
    internal static class SaturnRingAppearance
    {
        internal const int ShapeCount=8;
        internal static bool DebugEnabled;
        internal static double? TimeOverride;
        internal static int QualityLevel;
        internal static bool AutomaticQuality=true;
        internal static uint MotionRevision;
        internal static float MotionRate=1,SpinRate=1;
        private static double spinSeconds;
        private static double spinAnchor,phaseAnchor,rateAnchor=1,spinTarget=1;
        private static bool spinInitialized;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]internal static void Reset(){
            DebugEnabled=false;TimeOverride=null;QualityLevel=0;AutomaticQuality=true;MotionRate=SpinRate=1;
            spinSeconds=spinAnchor=phaseAnchor=0;rateAnchor=spinTarget=1;spinInitialized=false;MotionRevision++;areaFactors=null;
        }
        internal static double Seconds=>TimeOverride??spinSeconds;
        internal static void Advance(float delta)=>AdvanceAt(Time.realtimeSinceStartupAsDouble,delta);
        internal static void AdvanceAt(double now,float delta){
            float t=1-Mathf.Exp(-Mathf.Max(0,delta)/1.2f);
            MotionRate=Mathf.Lerp(MotionRate,QualityLevel>=4?.5f:1,t);
            if(!spinInitialized){spinInitialized=true;spinAnchor=now;}
            double elapsed=Math.Max(0,now-spinAnchor),decay=Math.Exp(-elapsed/1.2);
            spinSeconds=phaseAnchor+spinTarget*elapsed+(rateAnchor-spinTarget)*1.2*(1-decay);
            SpinRate=(float)(spinTarget+(rateAnchor-spinTarget)*decay);
            double target=QualityLevel>=3?0:1;
            if(target!=spinTarget){spinAnchor=now;phaseAnchor=spinSeconds;rateAnchor=SpinRate;spinTarget=target;}
        }
        [Serializable]internal sealed class Statistics{public float[] areas;}
        private static float[] areaFactors;
        internal static float AreaFactor(uint seed){
            if(areaFactors==null){
                var data=Resources.Load<TextAsset>("SolarSystem/SaturnRingShapeStatistics");
                if(data==null){
#if UNITY_EDITOR
                    return 1; // 生成コマンドを初めて実行する直前のEditorだけを許可する。
#else
                    throw new InvalidOperationException("Saturn shape statistics are missing; regenerate ring assets.");
#endif
                }
                areaFactors=JsonUtility.FromJson<Statistics>(data.text).areas;
                if(areaFactors==null||areaFactors.Length!=8)throw new InvalidOperationException("Invalid Saturn shape statistics");
            }
            return areaFactors[seed%8];
        }
        internal static void ReloadStatistics(){areaFactors=null;}
        internal static float SpinDegrees(uint seed)=>1+(seed%5001)/1000f;
        internal static Quaternion Rotation(uint seed,double seconds)
        {
            float a=(seed&1023)/1023f,b=((seed>>10)&1023)/1023f,c=((seed>>20)&1023)/1023f;
            var initial=new Quaternion(Mathf.Sqrt(1-a)*Mathf.Sin(2*Mathf.PI*b),Mathf.Sqrt(1-a)*Mathf.Cos(2*Mathf.PI*b),
                Mathf.Sqrt(a)*Mathf.Sin(2*Mathf.PI*c),Mathf.Sqrt(a)*Mathf.Cos(2*Mathf.PI*c));
            var axis=new Vector3(2*b-1,2*c-1,2*a-1);if(axis.sqrMagnitude<.001f)axis=Vector3.up;
            return Quaternion.AngleAxis((float)((seconds*SpinDegrees(seed))%360),axis.normalized)*initial;
        }
        internal static Matrix3 Orientation(uint seed,double seconds)
        {
            var q=Rotation(seed,seconds);var x=q*Vector3.right;var y=q*Vector3.up;var z=q*Vector3.forward;
            return new Matrix3(x.x,y.x,z.x,x.y,y.y,z.y,x.z,y.z,z.z);
        }
        /// <summary>VG、CPU近傍2D、GPU中距離、遠景の相補重み。窓の分割も保存量へ含める。</summary>
        internal static Vector4 Weights(double pixels,double distance,double projection)
        {
            double resolved=SaturnRingParticleField.Smooth((pixels-.3)/1.2);
            double window=SaturnRingParticleField.Smooth((SaturnRingParticleField.WindowEnd(projection)-distance)/128);
            double mesh=SaturnRingParticleField.Smooth((pixels-24)/16)*window;
            return new Vector4((float)(resolved*mesh),(float)(resolved*(window-mesh)),(float)(resolved*(1-window)),(float)(1-resolved));
        }
    }
}
