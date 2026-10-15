using System;
using System.Collections.Generic;
using System.Linq;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>受入の固定ショット1件（時刻・天体・カメラの相対配置）。</summary>
    public readonly struct SolarSystemShot{
        public readonly string Id;
        public readonly SolarBody Body;
        public readonly DateTime EpochUtc;
        /// <summary>天体中心からの距離（赤道半径の倍数）。</summary>
        public readonly double DistanceInRadii;
        public readonly double PhaseDegrees,ElevationDegrees;
        /// <summary>true なら円板の位置・大きさの検査を行います（環のある土星と全景は対象外）。</summary>
        public readonly bool CheckDisk;
        /// <summary>影の検査（影ありと影なしの輝度比を CPU の予測と比べる）の種類。None なら行いません。</summary>
        public readonly SolarShadowKind Shadow;
        /// <summary>影の検査: 掩蔽の予測との許容差（比の絶対値）、赤い屈折光を期待するか、予測した影の中の平均比の上限。</summary>
        public readonly double ShadowTolerance,MaxMeanShadowedRatio;
        public readonly bool ExpectRed;
        public SolarSystemShot(string id,SolarBody body,DateTime epochUtc,double distanceInRadii,double phaseDegrees,double elevationDegrees,bool checkDisk,
            SolarShadowKind shadow=SolarShadowKind.None,double shadowTolerance=0.08,bool expectRed=false,double maxMeanShadowedRatio=1.0){
            this.Id=id;this.Body=body;this.EpochUtc=epochUtc;this.DistanceInRadii=distanceInRadii;
            this.PhaseDegrees=phaseDegrees;this.ElevationDegrees=elevationDegrees;this.CheckDisk=checkDisk;
            this.Shadow=shadow;this.ShadowTolerance=shadowTolerance;this.ExpectRed=expectRed;this.MaxMeanShadowedRatio=maxMeanShadowedRatio;
        }
    }

    /// <summary>
    /// SolarSystem デモの受入ショット。Editor の自動化（shot:&lt;Id&gt;）と Player の受入（solar-acceptance=shots）が同じ定義を使います。
    /// 時刻は固定し時間倍率 0 で撮ります。各天体は赤道半径の3倍・太陽を背にした真正面（位相角 0）で満ちた円板を撮り、
    /// 描かれた円板の中心と半径を暦と投影から求めた値と比べます（背景だけが一致する画像を合格にしないため）。
    /// R1 は環が大きく開いた 2017-10-15 の土星、C1 は最低高度付近の木星（巨大な球の角張りの確認）です。
    /// </summary>
    public static class SolarSystemShots{
        public static readonly DateTime DefaultEpochUtc=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);
        public static readonly DateTime RingEpochUtc=new DateTime(2017,10,15,0,0,0,DateTimeKind.Utc);

        public static IReadOnlyList<SolarSystemShot> All{get;}=Build();

        private static SolarSystemShot[] Build(){
            var shots=new List<SolarSystemShot>();
            foreach(SolarBody body in SolarBodies.All){
                // 位相角 0（太陽を背にした真正面）で撮り、明暗境界による重心のずれを避けます（10° では約 3px ずれる見積もり）。
                // 円板の検査は球に近い太陽・惑星・月・準惑星だけ（土星は環、実形状の天体は輪郭が楕円体と違い、衛星とカロンは背景に親の天体が写る）。
                bool checkDisk=!SolarBodies.Satellites.Contains(body)&&body!=SolarBody.Saturn&&body!=SolarBody.Charon;
                shots.Add(new SolarSystemShot("B-"+body,body,DefaultEpochUtc,3,0,0,checkDisk));
            }
            shots.Add(new SolarSystemShot("R1",SolarBody.Saturn,RingEpochUtc,6,20,25,false));
            shots.Add(new SolarSystemShot("C1",SolarBody.Jupiter,DefaultEpochUtc,1.1,30,5,false));
            // 影の検査（P5）。時刻は Tools/SolarSystemOffline の events（暦から求めた食の最大・衛星の影が木星の中心近くを通る時刻）。
            // E1: 2027-08-02 の皆既日食の最大（月の影が地球の昼面に落ちる）。E2: 2028-12-31 の皆既月食の最大（月が地球の本影に入り、屈折光で赤く見える）。
            // E3: 木星へ落ちるイオの影（2026-10-03）。R2: 土星の環が南半球へ落とす影（環が開いた 2017-10-15、南から見る）。
            shots.Add(new SolarSystemShot("E1",SolarBody.Earth,new DateTime(2027,8,2,10,7,0,DateTimeKind.Utc),3,0,0,false,SolarShadowKind.Occultation,0.08));
            shots.Add(new SolarSystemShot("E2",SolarBody.Moon,new DateTime(2028,12,31,16,52,0,DateTimeKind.Utc),3,0,0,false,SolarShadowKind.Occultation,0.02,true));
            shots.Add(new SolarSystemShot("E3",SolarBody.Jupiter,new DateTime(2026,10,3,21,22,0,DateTimeKind.Utc),2,0,0,false,SolarShadowKind.Occultation,0.08));
            shots.Add(new SolarSystemShot("R2",SolarBody.Saturn,RingEpochUtc,5,30,-20,false,SolarShadowKind.RingShadow,0.08,false,0.7));
            return shots.ToArray();
        }

        public static SolarSystemShot Resolve(string id){
            foreach(SolarSystemShot shot in All){if(string.Equals(shot.Id,id,StringComparison.Ordinal)){return shot;}}
            throw new ArgumentException("未知のショット: "+id);
        }
    }

    /// <summary>撮影画像の検査結果。</summary>
    public struct SolarSystemImageMetrics{
        public int Width,Height,NonFinite,LitPixels;
        public double CenterX,CenterY,EquivalentRadius,MeanLuminance;
        public double ExpectedX,ExpectedY,ExpectedRadius;
        public bool DiskChecked,DiskPassed;
        public string Note;
    }

    /// <summary>
    /// 黒背景で撮った画像（線形 RGB、行は下から上＝Unity の ReadPixels と同じ）から、描かれた天体の円板を測ります。
    /// 輝度がしきい値を超える画素の重心と、面積から求めた等価半径を、投影から予測した中心・半径と比べます。
    /// 扁平な天体（木星・土星）は等価半径が赤道半径より小さくなるので、半径は [極半径比 − 3%, 1 + 3%] の範囲で合格とします。
    /// </summary>
    public static class SolarSystemImageAnalysis{
        /// <summary>
        /// 検査用の撮影は黒背景・ポストエフェクトなしで背景が厳密に 0 なので、描かれた画素はごく小さなしきい値で拾えます
        /// （0.004 では地球の深海の暗い色を取りこぼした）。
        /// </summary>
        public const float LitThreshold=1e-6f;
        public const double CenterTolerancePixels=3,RadiusTolerance=0.03;

        public static SolarSystemImageMetrics Measure(float[] linearRgb,int width,int height,SolarSystemLabelPlacement expected,double polarRatio,bool checkDisk){
            if(linearRgb==null||linearRgb.Length<width*height*3){throw new ArgumentException("画像の画素数が足りません。",nameof(linearRgb));}
            var metrics=new SolarSystemImageMetrics{Width=width,Height=height,DiskChecked=checkDisk};
            double sumX=0,sumY=0,sumLuminance=0;
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    int i=(y*width+x)*3;
                    float r=linearRgb[i],g=linearRgb[i+1],b=linearRgb[i+2];
                    if(float.IsNaN(r)||float.IsNaN(g)||float.IsNaN(b)||float.IsInfinity(r)||float.IsInfinity(g)||float.IsInfinity(b)){metrics.NonFinite++;continue;}
                    float luminance=0.2126f*r+0.7152f*g+0.0722f*b;
                    sumLuminance+=luminance;
                    if(luminance>LitThreshold){
                        metrics.LitPixels++;
                        // 画像は下から上の行順なので、上端原点の y に直します。
                        sumX+=x+0.5;sumY+=(height-1-y)+0.5;
                    }
                }
            }
            metrics.MeanLuminance=sumLuminance/Math.Max(1,width*height-metrics.NonFinite);
            if(metrics.LitPixels>0){metrics.CenterX=sumX/metrics.LitPixels;metrics.CenterY=sumY/metrics.LitPixels;}
            metrics.EquivalentRadius=Math.Sqrt(metrics.LitPixels/Math.PI);
            metrics.ExpectedX=expected.X;metrics.ExpectedY=expected.Y;metrics.ExpectedRadius=expected.RadiusPixels;
            if(!checkDisk){metrics.DiskPassed=metrics.NonFinite==0&&metrics.LitPixels>0;metrics.Note="disk check skipped";return metrics;}
            double centerError=Math.Sqrt((metrics.CenterX-expected.X)*(metrics.CenterX-expected.X)+(metrics.CenterY-expected.Y)*(metrics.CenterY-expected.Y));
            double lower=expected.RadiusPixels*(polarRatio-RadiusTolerance),upper=expected.RadiusPixels*(1+RadiusTolerance);
            metrics.DiskPassed=metrics.NonFinite==0&&metrics.LitPixels>0&&centerError<=CenterTolerancePixels&&metrics.EquivalentRadius>=lower&&metrics.EquivalentRadius<=upper;
            metrics.Note=FormattableString.Invariant($"centerError={centerError:0.00}px radius={metrics.EquivalentRadius:0.0}px allowed=[{lower:0.0},{upper:0.0}]");
            return metrics;
        }

        /// <summary>
        /// 描かれた天体の輪郭の画素（明るい画素のうち4近傍に暗い画素があるもの、画面端を除く）ごとに、その画素中心を通る視線と
        /// 暦の三軸楕円体との接し方のずれを画素で測ります（正なら描画が大きい、負なら小さい）。画面の外に中心がある接近時の縁にも使えます。
        /// 画素中心は真の輪郭から平均半画素ずれるので、完全な描画でも最大 1px 程度の値が出ます。
        /// </summary>
        /// <param name="bodyFromCamera">天体中心 − カメラ位置（Unity 軸、メートル。Logical で差を取ってから倍精度にした値）。</param>
        /// <param name="cameraRotation">カメラの向き（Unity）。</param>
        /// <param name="bodyRotation">天体の Mesh ローカルから Unity 軸への回転。</param>
        /// <param name="meshRadii">Mesh ローカル軸の半径（x=赤道 a、y=極 c、z=赤道 b、メートル）。</param>
        public static void MeasureSilhouette(float[] linearRgb,int width,int height,float verticalFovDegrees,UnityEngine.Quaternion cameraRotation,
            Double3 bodyFromCamera,Matrix3 bodyRotation,Double3 meshRadii,out int edgePixels,out double maxDeviation,out double p95Deviation,out double meanSignedDeviation){
            double tanHalf=Math.Tan(verticalFovDegrees*Math.PI/360.0),aspect=(double)width/height;
            Matrix3 toLocal=bodyRotation.Transposed;
            Double3 cameraLocal=toLocal*(-bodyFromCamera);
            Double3 p=new Double3(cameraLocal.X/meshRadii.X,cameraLocal.Y/meshRadii.Y,cameraLocal.Z/meshRadii.Z);
            double distance=p.Length;
            var deviations=new System.Collections.Generic.List<double>();double signed=0;
            bool Lit(int x,int y){int i=(y*width+x)*3;return 0.2126f*linearRgb[i]+0.7152f*linearRgb[i+1]+0.0722f*linearRgb[i+2]>LitThreshold;}
            for(int y=1;y<height-1;y++){
                for(int x=1;x<width-1;x++){
                    if(!Lit(x,y)||(Lit(x-1,y)&&Lit(x+1,y)&&Lit(x,y-1)&&Lit(x,y+1))){continue;}
                    // 画像の行は下から上なので ndcY は下端 −1。
                    double ndcX=(x+0.5)/width*2-1,ndcY=(y+0.5)/height*2-1;
                    var view=new UnityEngine.Vector3((float)(ndcX*tanHalf*aspect),(float)(ndcY*tanHalf),1f);
                    double cosOffAxis=1/view.magnitude;
                    Double3 world=new Double3((cameraRotation*view.normalized).x,(cameraRotation*view.normalized).y,(cameraRotation*view.normalized).z);
                    Double3 local=toLocal*world;
                    Double3 q=new Double3(local.X/meshRadii.X,local.Y/meshRadii.Y,local.Z/meshRadii.Z);
                    double lineDistance=Double3.Cross(p,q).Length/q.Length;
                    double angle=(lineDistance-1)/Math.Sqrt(Math.Max(distance*distance-1,1e-12));
                    double pixels=angle*(height*0.5)/tanHalf/(cosOffAxis*cosOffAxis);
                    deviations.Add(Math.Abs(pixels));signed+=pixels;
                }
            }
            deviations.Sort();
            edgePixels=deviations.Count;
            maxDeviation=edgePixels>0?deviations[edgePixels-1]:double.NaN;
            p95Deviation=edgePixels>0?deviations[(int)(edgePixels*0.95)]:double.NaN;
            meanSignedDeviation=edgePixels>0?signed/edgePixels:double.NaN;
        }
    }
}
