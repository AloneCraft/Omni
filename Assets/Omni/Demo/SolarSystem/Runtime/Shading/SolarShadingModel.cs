using System;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;

namespace Omni.SolarSystem{
    /// <summary>shader の global 配列（Shaders/Common/SolarShading.hlsl）へ入れる、天体ごとの太陽方向・放射照度・掩蔽体。</summary>
    public sealed class SolarShadingData{
        public const int MaxBodies=32,OccludersPerBody=4;
        /// <summary>_SolarSun[i]: xyz = 天体中心から太陽へ向かう単位ベクトル（Mesh ローカル）、w = 放射照度。</summary>
        public readonly Vector4[] Sun=new Vector4[MaxBodies];
        /// <summary>_SolarSunWorld[i]: xyz = 同じ向き（Unity 座標）、w = 太陽の見かけの角半径（rad）。</summary>
        public readonly Vector4[] SunWorld=new Vector4[MaxBodies];
        /// <summary>_SolarOcc[i*4+k]: xyz = 掩蔽球の中心（受光天体中心からの Mesh ローカル、メートル）、w = 半径（メートル、0 で無効）。</summary>
        public readonly Vector4[] Occluders=new Vector4[MaxBodies*OccludersPerBody];
    }

    /// <summary>
    /// 照明と影の入力を暦の1時刻から求める純粋な計算（shader は SolarBodyLit）。太陽円板の可視率の式（円板の重なり面積）は
    /// <see cref="DiscVisibleFraction"/> が CPU の参照実装で、SolarShading.hlsl の SolarDiscVisibleFraction と同じ式です。
    /// 位置は Unity 座標の日心位置（倍精度）で、方向と距離を求めてから float へ落とします。
    /// </summary>
    public static class SolarShadingModel{
        /// <summary>天体 body を受光天体として data[body] へ書きます。太陽自身は発光なので書きません。</summary>
        public static void Compute(SolarSystemFrame frame,double intensityAt1Au,double compensation,SolarShadingData data){
            if(frame==null){throw new ArgumentNullException(nameof(frame));}
            if(data==null){throw new ArgumentNullException(nameof(data));}
            double sunRadius=SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X;
            foreach(SolarBody body in SolarBodies.All){
                if(body==SolarBody.Sun){continue;}
                int index=(int)body;
                Double3 position=frame.UnityPosition(body);
                double distance=position.Length;
                Double3 sunWorld=distance>0?position*(-1.0/distance):new Double3(0,0,1);
                Matrix3 toLocal=frame.UnityRotation(body).Transposed;
                Double3 sunLocal=toLocal*sunWorld;
                double sunAngle=Math.Asin(Math.Min(1.0,sunRadius/Math.Max(distance,sunRadius)));
                data.Sun[index]=new Vector4((float)sunLocal.X,(float)sunLocal.Y,(float)sunLocal.Z,
                    (float)SolarSystemLighting.IntensityFor(distance,intensityAt1Au,compensation));
                data.SunWorld[index]=new Vector4((float)sunWorld.X,(float)sunWorld.Y,(float)sunWorld.Z,(float)sunAngle);
                FillOccluders(frame,body,position,sunWorld,sunAngle,toLocal,data);
            }
        }

        /// <summary>
        /// 大きさ比較用の一様な照明: 全天体を同じ向き（天体から光源へ、Unity 座標）と強さで照らし、掩蔽体は無し。位置が表示用の配置で
        /// 暦の太陽方向が意味を持たないため、本来の影（日食・環）は出さず、並べた天体を同じ条件で見比べられるようにします。
        /// </summary>
        public static void ComputeUniform(SolarSystemFrame frame,Double3 lightDirectionWorld,double intensity,SolarShadingData data){
            if(frame==null){throw new ArgumentNullException(nameof(frame));}
            if(data==null){throw new ArgumentNullException(nameof(data));}
            Double3 light=lightDirectionWorld.Normalized;
            double sunAngle=Math.Asin(SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X/PlanetEphemeris.AstronomicalUnitMeters);
            foreach(SolarBody body in SolarBodies.All){
                if(body==SolarBody.Sun){continue;}
                int index=(int)body;
                Double3 local=frame.UnityRotation(body).Transposed*light;
                data.Sun[index]=new Vector4((float)local.X,(float)local.Y,(float)local.Z,(float)intensity);
                data.SunWorld[index]=new Vector4((float)light.X,(float)light.Y,(float)light.Z,(float)sunAngle);
                for(int k=0;k<SolarShadingData.OccludersPerBody;k++){data.Occluders[index*SolarShadingData.OccludersPerBody+k]=Vector4.zero;}
            }
        }

        private static void FillOccluders(SolarSystemFrame frame,SolarBody receiver,Double3 position,Double3 sunWorld,double sunAngle,Matrix3 toLocal,SolarShadingData data){
            double receiverRadius=SolarSystemEphemeris.RadiiMeters(receiver).X;
            var candidates=new System.Collections.Generic.List<(double angle,SolarBody body)>(4);
            foreach(SolarBody other in SolarBodies.All){
                if(other==receiver||other==SolarBody.Sun){continue;}
                Double3 toOther=frame.UnityPosition(other)-position;
                double distance=toOther.Length;
                double radius=SolarSystemEphemeris.RadiiMeters(other).X;
                if(!(distance>radius)){continue;}
                double cosine=Double3.Dot(toOther*(1.0/distance),sunWorld);
                if(cosine<=0){continue;}
                double occluderAngle=Math.Asin(radius/distance);
                // 受光天体の表面のどこかで太陽円板へ重なる可能性のあるものだけ（受光天体の大きさ分の余裕を持つ。皆既日食は地球の縁でも起こる）。
                double receiverMargin=receiverRadius/distance;
                if(Math.Acos(Math.Clamp(cosine,-1,1))>=sunAngle+occluderAngle+receiverMargin){continue;}
                candidates.Add((occluderAngle,other));
            }
            // 見かけの大きい順に最大 4 つ。
            candidates.Sort((x,y)=>y.angle.CompareTo(x.angle));
            int baseIndex=(int)receiver*SolarShadingData.OccludersPerBody;
            for(int k=0;k<SolarShadingData.OccludersPerBody;k++){
                if(k>=candidates.Count){data.Occluders[baseIndex+k]=Vector4.zero;continue;}
                SolarBody other=candidates[k].body;
                Double3 local=toLocal*(frame.UnityPosition(other)-position);
                data.Occluders[baseIndex+k]=new Vector4((float)local.X,(float)local.Y,(float)local.Z,(float)SolarSystemEphemeris.RadiiMeters(other).X);
            }
        }

        /// <summary>
        /// 角半径 sunRadius の円板（太陽）のうち、角半径 occluderRadius の円板（中心の角距離 separation）に隠されない割合（0〜1）。
        /// 分離していれば 1、掩蔽体が太陽を完全に覆えば 0（皆既）、掩蔽体が小さく太陽に入れば 1 − (r2/r1)²（金環）。
        /// </summary>
        public static double DiscVisibleFraction(double sunRadius,double occluderRadius,double separation){
            double r1=sunRadius,r2=occluderRadius,d=separation;
            if(d>=r1+r2){return 1.0;}
            if(d<=Math.Abs(r1-r2)){return r2>=r1?0.0:1.0-(r2*r2)/(r1*r1);}
            double a1=(d*d+r1*r1-r2*r2)/(2*d*r1),a2=(d*d+r2*r2-r1*r1)/(2*d*r2);
            double lens=r1*r1*Math.Acos(Math.Clamp(a1,-1,1))+r2*r2*Math.Acos(Math.Clamp(a2,-1,1))
                -0.5*Math.Sqrt(Math.Max(0,(-d+r1+r2)*(d+r1-r2)*(d-r1+r2)*(d+r1+r2)));
            return Math.Clamp(1.0-lens/(Math.PI*r1*r1),0,1);
        }

        /// <summary>地球の大気で屈折した光の明るさ（太陽が見えるときに対する比）。SolarShading.hlsl の SOLAR_REFRACTED_BRIGHTNESS と同じ値。</summary>
        public const double RefractedBrightness=0.04;

        /// <summary>本影へ屈折光を足す受光天体（月）。_SolarBody.z と同じ規則。</summary>
        public static bool ReceivesRefractedLight(SolarBody body)=>body==SolarBody.Moon;

        /// <summary>
        /// 本影の中の点（Mesh ローカル、メートル）へ、大気で屈折して届く光の重み（0〜1）。掩蔽体の円板の縁の近くが明るく、中心へ向かって弱まり、
        /// 円板の外では 0。SolarShading.hlsl の SolarRefractedWeight と同じ式。
        /// </summary>
        public static double RefractedWeight(SolarShadingData data,SolarBody body,Double3 positionLocal){
            int index=(int)body;
            Vector4 sun=data.Sun[index];
            double sunAngle=data.SunWorld[index].w;
            var sunDirection=new Double3(sun.x,sun.y,sun.z);
            double weight=0;
            for(int k=0;k<SolarShadingData.OccludersPerBody;k++){
                Vector4 occluder=data.Occluders[index*SolarShadingData.OccludersPerBody+k];
                if(!(occluder.w>0)){continue;}
                Double3 toOccluder=new Double3(occluder.x,occluder.y,occluder.z)-positionLocal;
                double distance=Math.Max(toOccluder.Length,occluder.w);
                double cosine=Double3.Dot(toOccluder*(1.0/distance),sunDirection);
                if(cosine<=0){continue;}
                double occluderAngle=Math.Asin(Math.Min(occluder.w/distance,1.0));
                double separation=Math.Acos(Math.Clamp(cosine,-1,1));
                double umbraEdge=Math.Max(occluderAngle-sunAngle,0);
                double inside=1.0-SmoothStep(umbraEdge,Math.Max(occluderAngle+sunAngle,umbraEdge+1e-7),separation);
                double depth=0.25+0.75*SmoothStep(0,occluderAngle,separation);
                weight=Math.Max(weight,inside*depth);
            }
            return weight;
        }

        /// <summary>直接光の可視率と屈折光を合わせた、太陽の明るさに対する実効の割合（露出の計算用）。</summary>
        public static double EffectiveSunFraction(SolarShadingData data,SolarBody body,Double3 positionLocal){
            double visible=SunVisibility(data,body,positionLocal);
            if(!ReceivesRefractedLight(body)){return visible;}
            return visible+(1-visible)*RefractedBrightness*RefractedWeight(data,body,positionLocal);
        }

        /// <summary>
        /// 太陽へ向かう光線が環の面（Mesh ローカルの Y=0）を横切る位置を、環の内縁 0・外縁 1 に正規化した座標で返します（環に当たらなければ −1）。
        /// SolarShading.hlsl の SolarRingCoordinate と同じ式。equatorialRadius はメートル、inner と outer は赤道半径の倍数。
        /// </summary>
        public static double RingCoordinate(Double3 positionLocal,Double3 sunLocal,double equatorialRadius,double inner,double outer){
            if(Math.Abs(sunLocal.Y)<1e-5){return -1;}
            double t=-positionLocal.Y/sunLocal.Y;
            if(t<=0){return -1;}
            double hitX=positionLocal.X+t*sunLocal.X,hitZ=positionLocal.Z+t*sunLocal.Z;
            double u=(Math.Sqrt(hitX*hitX+hitZ*hitZ)/equatorialRadius-inner)/(outer-inner);
            return u>0&&u<1?u:-1;
        }

        private static double SmoothStep(double edge0,double edge1,double x){
            double t=Math.Clamp((x-edge0)/(edge1-edge0),0,1);
            return t*t*(3-2*t);
        }

        /// <summary>受光天体の表面の点（Mesh ローカル、メートル）で見える太陽円板の割合。data は <see cref="Compute"/> の結果。</summary>
        public static double SunVisibility(SolarShadingData data,SolarBody body,Double3 positionLocal){
            int index=(int)body;
            Vector4 sun=data.Sun[index];
            double sunAngle=data.SunWorld[index].w;
            var sunDirection=new Double3(sun.x,sun.y,sun.z);
            double visible=1.0;
            for(int k=0;k<SolarShadingData.OccludersPerBody;k++){
                Vector4 occluder=data.Occluders[index*SolarShadingData.OccludersPerBody+k];
                if(!(occluder.w>0)){continue;}
                Double3 toOccluder=new Double3(occluder.x,occluder.y,occluder.z)-positionLocal;
                double distance=Math.Max(toOccluder.Length,occluder.w);
                double cosine=Double3.Dot(toOccluder*(1.0/distance),sunDirection);
                if(cosine<=0){continue;}
                double occluderAngle=Math.Asin(Math.Min(occluder.w/distance,1.0));
                visible*=DiscVisibleFraction(sunAngle,occluderAngle,Math.Acos(Math.Clamp(cosine,-1,1)));
            }
            return visible;
        }
    }
}
