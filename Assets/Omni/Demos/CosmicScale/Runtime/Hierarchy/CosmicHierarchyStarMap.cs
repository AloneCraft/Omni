using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// いて座A* から見たデータの星の地図（CosmicMilkyWayLight.BuildMap、レンズの画面外と突入の背景）を、点群のメッシュから作ります。
    /// Scene の生成時（CosmicHierarchySceneBuilder）と、天の川の差動回転で星が動いた後の実行時（CosmicHierarchyDirector）の両方が同じ処理を使います。
    /// 天の川の点は時刻 t の位置（<see cref="CosmicGalacticRotation.Position"/>）と今の腕の位相の明るさ（<see cref="CosmicGalacticRotation.Weight"/>）で、
    /// 太陽の 1 kpc 以内は恒星のカタログに任せます（点群のシェーダーと同じ）。恒星のカタログの星は太陽とともに動きます。
    /// 点群の頂点の uv2.w（形の無い点）には、種族と表面温度を −(種族 + 温度 / 10⁵) で入れます（<see cref="Encode"/>）。
    /// </summary>
    public static class CosmicHierarchyStarMap{
        public const float TemperatureScale=1e5f;
        /// <summary>太陽のまわりで天の川の点を描かない半径（kpc、恒星のカタログが受け持つ）。</summary>
        public const double SunHoleKpc=1;

        public static float Encode(int population,float temperatureK)=>-(population+Mathf.Clamp(temperatureK,0,TemperatureScale-1)/TemperatureScale);
        public static void Decode(float w,out int population,out float temperatureK){
            if(!(w<0)){population=CosmicGalacticRotation.PopulationNone;temperatureK=0;return;}
            float v=-w;population=(int)Math.Floor(v);temperatureK=(v-population)*TemperatureScale;
        }

        /// <summary>天の川の座標系（kpc）での太陽の位置（時刻 t）。</summary>
        public static CosmicVector SunKpc(CosmicHierarchyModel model,double t){
            CosmicRotation r=model.CloudRotation(1);
            var inverse=new CosmicRotation(-r.X,-r.Y,-r.Z,r.W);
            return inverse.Rotate(model.LocalPosition(CosmicHierarchyCatalog.IndexOf("Sun"),t))/CosmicHierarchyCatalog.Kiloparsec;
        }

        /// <summary>地図に入れる星（いて座A* からの向き、見かけの等級、温度 K）。</summary>
        public static List<(CosmicVector,double,float)> Stars(CosmicHierarchyModel model,double t,Mesh milkyWay,Mesh starCloud){
            var stars=new List<(CosmicVector,double,float)>();
            double pc=CosmicHierarchyCatalog.Parsec,kpc=CosmicHierarchyCatalog.Kiloparsec;
            CosmicRotation disk=model.CloudRotation(1);
            double sign=model.GalacticRotationSign,armAngle=CosmicGalacticRotation.ArmAngle(t,sign);
            CosmicVector sun=SunKpc(model,t);
            if(milkyWay!=null){
                Vector3[] vertices=milkyWay.vertices;Color32[] colors=milkyWay.colors32;
                var data=new List<Vector4>();milkyWay.GetUVs(1,data);
                double unit=CosmicHierarchyCatalogData.MilkyWayCloudRadius/kpc;
                for(int i=0;i<vertices.Length;i+=4){
                    Decode(data[i].w,out int population,out float kelvin);
                    CosmicVector j2000=new CosmicVector(vertices[i].x,vertices[i].y,vertices[i].z)*unit;
                    CosmicVector p=CosmicGalacticRotation.Position(j2000,population,t,sign);
                    if((p-sun).Length<SunHoleKpc){continue;}
                    double distancePc=p.Length*1000;
                    if(distancePc<=0){continue;}
                    double radius=Math.Sqrt(p.X*p.X+p.Z*p.Z);
                    double weight=CosmicGalacticRotation.Weight(population,CosmicGalacticRotation.ArmStrength(radius,Math.Atan2(p.Z,p.X),armAngle));
                    if(weight<=1e-6){continue;}
                    if(!(kelvin>0)){kelvin=colors[i].b>colors[i].r?12000f:4800f;}
                    stars.Add((disk.Rotate(p*kpc),data[i].x+5*Math.Log10(distancePc)-5-2.5*Math.Log10(weight),kelvin));
                }
            }
            if(starCloud!=null){
                Vector3[] vertices=starCloud.vertices;Color32[] colors=starCloud.colors32;
                var data=new List<Vector4>();starCloud.GetUVs(1,data);
                CosmicVector sunFromHole=CosmicMath.Difference(model.WorldPosition(CosmicHierarchyCatalog.IndexOf("Sun"),t),model.WorldPosition(CosmicHierarchyCatalog.IndexOf("SgrA"),t));
                for(int i=0;i<vertices.Length;i+=4){
                    Decode(data[i].w,out _,out float kelvin);
                    CosmicVector fromHole=sunFromHole+new CosmicVector(vertices[i].x,vertices[i].y,vertices[i].z)*CosmicHierarchyCatalogData.StarCloudRadius;
                    if(!(kelvin>0)){kelvin=colors[i].b>colors[i].r?9000f:4500f;}
                    stars.Add((fromHole,data[i].x+5*Math.Log10(fromHole.Length/pc)-5,kelvin));
                }
            }
            return stars;
        }

        /// <summary>地図を焼きます。<paramref name="target"/> が同じ大きさ・形式ならそれへ書き、そうでなければ新しく作ります。</summary>
        public static Texture2D Bake(CosmicHierarchyModel model,double t,Mesh milkyWay,Mesh starCloud,Texture2D target,out int stored,out int dropped){
            CosmicMilkyWayLight.MapStar[] map=CosmicMilkyWayLight.BuildMap(Stars(model,t,milkyWay,starCloud),out stored,out dropped);
            int n=CosmicMilkyWayLight.MapCells;
            var pixels=new Color[6*n*n];
            for(int face=0;face<6;face++){
                for(int v=0;v<n;v++){
                    for(int u=0;u<n;u++){
                        CosmicMilkyWayLight.MapStar star=map[face*n*n+v*n+u];
                        pixels[v*6*n+face*n+u]=new Color(star.OffsetU,star.OffsetV,Mathf.Min(star.Flux,1e4f),star.Temperature/10000f);
                    }
                }
            }
            bool create=target==null||target.width!=6*n||target.height!=n||target.format!=TextureFormat.RGBAHalf;
            if(create){target=new Texture2D(6*n,n,TextureFormat.RGBAHalf,false,true){name="HierarchySgrAStarMap"};}
            target.filterMode=FilterMode.Point;target.wrapMode=TextureWrapMode.Clamp;
            target.SetPixels(pixels);target.Apply(false,false);
            return target;
        }
    }
}
