using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.SolarSystem.Exploration{
    /// <summary>同一 TT の詳細32天体の Logical 位置と照明設定を保持する読み取り専用入力。</summary>
    public readonly struct SolarMinorLightingFrame{
        private readonly L.Vector3[] positions;
        public double TtSeconds{get;}
        internal double IntensityAt1Au{get;}
        internal double ExposureCompensation{get;}
        internal bool Valid=>positions!=null&&positions.Length==SolarBodies.Count;
        private SolarMinorLightingFrame(double tt,L.Vector3[] values,double intensity,double exposure){TtSeconds=tt;positions=values;IntensityAt1Au=intensity;ExposureCompensation=exposure;}
        /// <summary>SolarBody の添字順の32件を複製する。欠測・不正設定は拒否する。</summary>
        public static bool TryCreate(double tt,IReadOnlyList<L.Vector3> values,double intensity,double exposure,out SolarMinorLightingFrame frame){
            frame=default;
            if(values==null||values.Count!=SolarBodies.Count||!double.IsFinite(tt)||!double.IsFinite(intensity)||!(intensity>0)||!double.IsFinite(exposure))return false;
            var copy=new L.Vector3[SolarBodies.Count];
            for(int i=0;i<copy.Length;i++)copy[i]=values[i];
            frame=new SolarMinorLightingFrame(tt,copy,intensity,exposure);return true;
        }
        internal L.Vector3 Position(SolarBody body)=>positions[(int)body];
    }

    /// <summary>選択小天体1件の物理太陽光と最大4遮蔽球。長さは unit-diameter mesh 基準。</summary>
    internal static class SolarSelectedMinorLighting{
        internal readonly struct Data{
            internal readonly Vector4 Sun;internal readonly float SunAngle;internal readonly Vector4[] Occluders;
            internal Data(Vector4 sun,float angle,Vector4[] occluders){Sun=sun;SunAngle=angle;Occluders=occluders;}
        }
        internal static bool TryBuild(L.Vector3 center,double radius,double ttSeconds,SolarSystemSimulation simulation,SolarSystemLighting lighting,out Data data){
            data=default;
            // Runtime の比較配置と epoch 不一致は、Scene 入力の追加後も受け入れない。
            if(simulation==null||lighting==null||simulation.HasDisplayPoses||simulation.Frame==null||!double.IsFinite(ttSeconds)||simulation.Frame.TtSeconds!=ttSeconds)return false;
            return TryBuildCore(center,radius,simulation.Position,lighting.IntensityAt1Au,lighting.ExposureCompensation,out data);
        }
        internal static bool TryBuild(L.Vector3 center,double radius,double ttSeconds,in SolarMinorLightingFrame frame,out Data data){
            data=default;
            if(!frame.Valid||!double.IsFinite(ttSeconds)||frame.TtSeconds!=ttSeconds)return false;
            return TryBuildCore(center,radius,frame.Position,frame.IntensityAt1Au,frame.ExposureCompensation,out data);
        }
        private static bool TryBuildCore(L.Vector3 center,double radius,Func<SolarBody,L.Vector3> position,double intensityAt1Au,double exposure,out Data data){
            data=default;
            if(!(radius>0)||!double.IsFinite(radius)||!double.IsFinite(intensityAt1Au)||!(intensityAt1Au>0)||!double.IsFinite(exposure))return false;
            try{
                double diameter=radius*2;if(!double.IsFinite(diameter)||!(diameter>0))return false;
                // 未評価 simulation のデフォルト零配列を有効な天体配置として使わない。
                var earth=SolarSystemMath.Difference(position(SolarBody.Earth),position(SolarBody.Sun));
                if(!earth.IsFinite||!double.IsFinite(earth.Length)||!(earth.Length>SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X))return false;
                Double3 toSun=SolarSystemMath.Difference(position(SolarBody.Sun),center);
                double distance=toSun.Length,sunRadius=SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X;
                if(!toSun.IsFinite||!double.IsFinite(distance)||!(distance>sunRadius+radius)||!(sunRadius>0))return false;
                Double3 sun=toSun*(1/distance);double sunAngle=Math.Asin(Math.Min(1,sunRadius/distance));
                double intensity=SolarSystemLighting.IntensityFor(distance,intensityAt1Au,exposure);
                if(!double.IsFinite(intensity)||!(intensity>0))return false;
                var sunValue=new Vector4((float)sun.X,(float)sun.Y,(float)sun.Z,(float)intensity);
                float angle=(float)sunAngle;if(!Finite(sunValue)||!float.IsFinite(angle)||!(angle>0))return false;
                // 微小凹凸を含む receiver の上限を使い、天体の端で見える食も落とさない。
                double receiverBound=radius*1.08+Math.Min(.05,radius*.0001);
                if(!double.IsFinite(receiverBound))return false;
                var candidates=new List<(double angle,int body,Vector4 value)>();
                foreach(SolarBody body in SolarBodies.All){
                    if(body==SolarBody.Sun)continue;
                    Double3 relative=SolarSystemMath.Difference(position(body),center);
                    double d=relative.Length,r=SolarSystemEphemeris.RadiiMeters(body).X;
                    if(!relative.IsFinite||!double.IsFinite(d)||!double.IsFinite(r)||!(r>0))return false;
                    if(!(d>r+receiverBound))return false;
                    if(d-r>distance+sunRadius)continue;
                    double cosine=Double3.Dot(relative*(1/d),sun);if(cosine<=0)continue;
                    double apparent=Math.Asin(Math.Min(1,r/d));double margin=Math.Asin(Math.Min(1,receiverBound/d));
                    if(Math.Acos(Math.Clamp(cosine,-1,1))>=sunAngle+apparent+margin)continue;
                    var value=new Vector4((float)(relative.X/diameter),(float)(relative.Y/diameter),(float)(relative.Z/diameter),(float)(r/diameter));
                    if(!Finite(value)||!(value.w>0))return false;candidates.Add((apparent,(int)body,value));
                }
                candidates.Sort((a,b)=>{int order=b.angle.CompareTo(a.angle);return order!=0?order:a.body.CompareTo(b.body);});var selected=new Vector4[4];
                for(int i=0;i<Math.Min(4,candidates.Count);i++)selected[i]=candidates[i].value;
                data=new Data(sunValue,angle,selected);return true;
            }catch(ArithmeticException){return false;}
        }
        private static bool Finite(Vector4 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z)&&float.IsFinite(v.w);
    }
}
