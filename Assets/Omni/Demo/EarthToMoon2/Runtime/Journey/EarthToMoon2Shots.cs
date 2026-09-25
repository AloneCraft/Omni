using System;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// 受入の固定ショット(計画書のS1〜S10)のカメラ姿勢です。島のショットは島座標(東・北の弧長、海抜)で定義し、
    /// 地球中心を原点とする親空間のLogical位置へdoubleのまま変換します。地上フレームの規約(+Zが上、-Xが東、+Yが北)に合わせます。
    /// 現在はS1(島の空撮)、S3(湾の砂浜の足元)と、海面の確認用W1(礁湖の上空25mから西の礁を見る)、
    /// 雲の確認用C1(島の南西15km・高度12kmから島を見下ろす)、S8(月面の足元)を定義しています。
    /// S3とS8は実行中だけ解決できます(島の高さ格子と月面の高さを、Sceneの表面の高さ正本から求めるため)。
    /// EditorのshotとPlayerの受入(EarthToMoon2PlayerAcceptance)が同じ姿勢を使います。
    /// </summary>
    public static class EarthToMoon2Shots{
        public static readonly string[] Ids={"S1","S3","W1","C1","S8"};
        /// <summary>
        /// 診断用の月への降下ショット(Idsには含めません。受入のe2-shots=M1,M2のように指定して撮ります)。
        /// 本編の降下(265〜343秒)の時刻の、Directorと同じ視点です。高度はおよそ440km、110km、27km、6km、1.6kmです。
        /// 月の表面LODの詳細度が変わる前後で、同じクレーターが同じ位置に見えるかを確かめます。
        /// </summary>
        public static readonly string[] MoonDescentIds={"M1","M2","M3","M4","M5"};
        private static readonly double[] MoonDescentTimes={296,300,304,308,312};
        /// <summary>月面のショットか(撮影の待ち合わせに月面LODを使います)。</summary>
        public static bool OnMoon(string id){
            if(id=="S8"){return true;}
            return Array.IndexOf(MoonDescentIds,id)>=0;
        }

        /// <summary>ショットの姿勢と、そのとき使う本編時刻(太陽の向き)を返します。</summary>
        public static void Resolve(string id,out L.Vector3 position,out Q rotation,out double time){
            time=0;
            int descent=Array.IndexOf(MoonDescentIds,id);
            if(descent>=0){
                time=MoonDescentTimes[descent];
                EarthToMoon2RideModel.Frame frame=EarthToMoon2RideModel.Evaluate(time);
                position=frame.Camera.Position;
                rotation=frame.Camera.Rotation;
                return;
            }
            if(id=="S1"){
                // 南西の上空2.3kmから、島の重心(火山と礁湖と砂浜)を見下ろします。
                Look(-3800,-4300,2300,1300,200,100,out position,out rotation);
                return;
            }
            if(id=="U1"){
                // 診断用(Idsに含めません): S3と同じ湾の30m内陸で、地面より10m下から海の方向を水平に見ます。
                // 自由カメラは毎フレーム地表から目の高さ以上へ戻されるので(EarthToMoon2Director.KeepOutsideEarth)、収束後は地表の上から撮れるはずです。
                // 地表の下に残ると、地表を下から見て、パッチの縁のスカートが縦縞の壁に見えました(ユーザー報告の画像)。
                double theta=152*Math.PI/180;
                var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoon2EarthSurface>();
                if(earth==null||!UnityEngine.Application.isPlaying){throw new InvalidOperationException("U1は実行中だけ撮れます。");}
                var island=earth.CreateIslandLayer();
                double cx=EarthToMoon2IslandLayout.CenterEastMeters,cy=EarthToMoon2IslandLayout.CenterNorthMeters;
                double waterline=double.NaN;
                for(double r=1500;r<3500;r+=0.5){
                    if(island.Sample(cx+r*Math.Cos(theta),cy+r*Math.Sin(theta))<0.3){waterline=r;break;}
                }
                if(double.IsNaN(waterline)){throw new InvalidOperationException("U1の汀線が見つかりません。");}
                double eye=waterline-30;
                double ex=cx+eye*Math.Cos(theta),ey=cy+eye*Math.Sin(theta);
                double depth=island.Sample(ex,ey)-10;
                Look(ex,ey,depth,cx+(eye+200)*Math.Cos(theta),cy+(eye+200)*Math.Sin(theta),depth,out position,out rotation);
                return;
            }
            if(id=="S3"){
                // 湾(島の重心から方位152度)の汀線を高さ格子から探し、30m内陸で目線1.7m、6m先の地面を見下ろします。
                double theta=152*Math.PI/180;
                var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoon2EarthSurface>();
                if(earth==null||!UnityEngine.Application.isPlaying){throw new InvalidOperationException("S3は実行中だけ撮れます。");}
                var island=earth.CreateIslandLayer();
                double cx=EarthToMoon2IslandLayout.CenterEastMeters,cy=EarthToMoon2IslandLayout.CenterNorthMeters;
                double waterline=double.NaN;
                for(double r=1500;r<3500;r+=0.5){
                    if(island.Sample(cx+r*Math.Cos(theta),cy+r*Math.Sin(theta))<0.3){waterline=r;break;}
                }
                if(double.IsNaN(waterline)){throw new InvalidOperationException("S3の汀線が見つかりません。");}
                double eye=waterline-30;
                double ex=cx+eye*Math.Cos(theta),ey=cy+eye*Math.Sin(theta);
                double tx=cx+(eye+6)*Math.Cos(theta),ty=cy+(eye+6)*Math.Sin(theta);
                double ground=island.Sample(ex,ey);
                Look(ex,ey,ground+EarthToMoon2RideModel.EyeHeight,tx,ty,island.Sample(tx,ty),out position,out rotation);
                return;
            }
            if(id=="W1"){
                // 西の礁湖(水深数m)の上空25mから、礁の砕波と外洋を見ます。太陽(朝の東)を背にします。
                Look(-2300,250,25,-3700,-150,0,out position,out rotation);
                return;
            }
            if(id=="C1"){
                // 積雲(高度2km)と巻雲(8km)の間から、積雲の層越しに島を見下ろします。
                Look(-10500,-10500,12000,1000,0,0,out position,out rotation);
                return;
            }
            if(id=="S8"){
                // 月面到着施設から約57m(東45m、北35m)、目線1.6m(参照写真と同じ)、見下ろし20度。
                // 太陽(方位35度、高度12度)に対して横向き(方位125度)に見て、長い影が画面を横切るようにします。
                time=300;
                var moon=UnityEngine.Object.FindAnyObjectByType<EarthToMoon2MoonSurface>();
                if(moon==null||!UnityEngine.Application.isPlaying){throw new InvalidOperationException("S8は実行中だけ撮れます。");}
                L.Vector3 ground=moon.SetParentSpaceSurfaceClearance(EarthToMoon2RideModel.MoonPoint(45,0,35),1.6);
                position=ground;
                // 月の地上フレーム(EarthToMoon2RideModel.MoonRotation): 上=-Z、東=+X、北=+Y。
                V upward=EarthToMoon2RideModel.MoonRotation*V.up,east=V.right,north=V.up;
                double azimuth=125*Math.PI/180,pitch=-20*Math.PI/180;
                V horizontal=east*(float)Math.Cos(azimuth)+north*(float)Math.Sin(azimuth);
                V forward=horizontal*(float)Math.Cos(pitch)+upward*(float)Math.Sin(pitch);
                rotation=Q.LookRotation(forward.normalized,upward);
                return;
            }
            throw new ArgumentException("未定義のショットです: "+id);
        }

        /// <summary>島座標(東・北の弧長、海抜)を、地球中心原点の親空間位置(メートル)へ変換します。</summary>
        public static void IslandToParent(double east,double north,double height,out double x,out double y,out double z){
            double radius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);
            // LocalSurfaceHeightOverrideの弧長(x=atan2(e,f)R、z=atan2(n,√(e²+f²))R)の逆変換です。
            double n=Math.Sin(north/radius),horizontal=Math.Cos(north/radius);
            double e=horizontal*Math.Sin(east/radius),f=horizontal*Math.Cos(east/radius);
            double r=radius+height;
            x=-e*r;y=n*r;z=f*r;
        }

        private static void Look(double east,double north,double height,double targetEast,double targetNorth,double targetHeight,out L.Vector3 position,out Q rotation){
            IslandToParent(east,north,height,out double x,out double y,out double z);
            IslandToParent(targetEast,targetNorth,targetHeight,out double tx,out double ty,out double tz);
            position=EarthToMoon2Math.Local(x,y,z);
            double length=Math.Sqrt(x*x+y*y+z*z);
            var up=new V((float)(x/length),(float)(y/length),(float)(z/length));
            var forward=new V((float)(tx-x),(float)(ty-y),(float)(tz-z));
            rotation=Q.LookRotation(forward.normalized,up);
        }
    }
}
