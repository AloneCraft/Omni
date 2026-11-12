using System;
using UnityEngine;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoonのテザー、乗り物、接続通路、乗客が共有するLogical経路。秒は演出時間です。
    /// 旧EarthToMoonRideModelのforkで、地上アンカーを太平洋赤道の島(経度-150)へ移し、上昇区間を雲・カーマン線・静止軌道の章へ分けています。
    /// 月側(125秒以降)の時刻と移動は旧EarthToMoonと同一です。
    /// </summary>
    public static class EarthToMoonRideModel{
        public const double Duration=360,PreviewStart=265,Floor=0.5,EyeHeight=1.7,CabinOffset=6,ShipOffset=30;
        /// <summary>地上アンカー。太平洋赤道上の外洋で、架空の火山島の風下平野に置きます。</summary>
        public const double EarthLatitude=0,EarthLongitude=-150,MoonLatitude=0,MoonLongitude=0;
        /// <summary>地上施設パッド(島の造成面)の海抜メートル。EarthPointの高さ0はこの面です。</summary>
        public const double EarthPadElevation=12;
        /// <summary>SLDEM2015で測定した0N/0Eの、平均半径からの標高メートルです(旧EarthToMoonと同じ月面アンカー)。</summary>
        public const double MoonAnchorElevation=-718.4874420166016;
        /// <summary>上昇曲線の節点時刻(秒)。乗車後の上昇開始、1km、30km、200km、静止軌道です。</summary>
        public static readonly double[] AscentTimes={28,45,60,85,125};
        /// <summary>L1施設の月心距離を保った、実測アンカー面からの高さです。</summary>
        public static double MoonStationHeight=>EarthToMoonTetherModel.MoonL1Altitude-MoonAnchorElevation;
        /// <summary>地球の地理座標を、赤道アンカーが+Zを向く静的配置へ変換します。</summary>
        public static L.Vector3 EarthGeographic(double latitude,double longitude,double altitude){
            double lat=latitude*Math.PI/180,lon=(longitude-EarthLongitude+90)*Math.PI/180;
            double radius=EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)+altitude;
            return EarthToMoonMath.Local(radius*Math.Cos(lat)*Math.Cos(lon),radius*Math.Sin(lat),radius*Math.Cos(lat)*Math.Sin(lon));
        }
        public static readonly Q EarthRotation=Q.Euler(90,0,0),MoonRotation=Q.Euler(-90,0,0);
        /// <summary>
        /// 月の本体(MoonRoot)の向き。月のローカル座標は VG の向き(+X が到着地点 0N/0E、+Z が東経90度、+Y が北極。Moon デモのパックと同じ)で、
        /// それを地上フレーム(<see cref="MoonRotation"/>の 上 = ローカル+Y、東 = +X、北 = +Z)へ合わせる回転です
        /// (到着地点 → 地上の上、東経90度 → 東、北極 → 北)。外から見た月の位置と向きは 2026-11-12 より前と同じです。
        /// </summary>
        public static readonly Q MoonBodyRotation=MoonRotation*Q.LookRotation(new V(1,0,0),new V(0,0,1));
        public struct Pose{
            public L.Vector3 Position;
            public Q Rotation;
            public Pose(L.Vector3 position,Q rotation){this.Position=position;this.Rotation=rotation;}
        }
        public struct Frame{
            public Pose Camera,EarthCabin,MoonCabin,Ship;
            public double EarthAltitude,MoonAltitude;
            public float EarthDoor,MoonDoor,ShipDoor;
            public int Chapter;
        }
        public static readonly double[] ChapterTimes={0,25,45,60,85,125,155,240,265,343,360};
        public static readonly string[] Titles={"赤道の島へ","クライマーに乗って","雲を抜けて","空が黒くなる","静止軌道へ","軌道施設で乗り換え","地球から月へ","月側の降下キャビン","月の全景から人間スケールへ","月面に到着","自由に観察"};
        public static readonly string[] Captions={
            "太平洋の赤道上。礁湖に囲まれた島から、宇宙への道が始まります。",
            "駆動輪がリボンを挟み、クライマーが塔に沿って上昇します。",
            "高度2kmで雲の層を抜けます。空の青はまだ濃いままです。",
            "高度100kmのカーマン線。空は黒くなり、地球の縁に大気が光ります。",
            "静止軌道まで約3万6千km。地球がひとつの球として見えてきます。",
            "つながった通路を通り、地球―月輸送船へ乗り換えます。",
            "地球と月の距離は縮めていません。移動時間を演出上短縮しています。",
            "地球に面する月側の施設から、降下キャビンへ。",
            "惑星間距離から、再び人間スケールへ。",
            "ここは月面アンカーと一体になった到着施設です。",
            "ここからは自由カメラで観察できます。"};
        /// <summary>英語の章名と字幕です。ASCIIだけにします(内蔵フォントで欠ける記号を出さない)。Web(WebGPU)は常にこちらです。</summary>
        public static readonly string[] TitlesEnglish={"To the equatorial island","Riding the climber","Through the clouds","The sky turns black","To geostationary orbit","Transfer at the orbital station","From Earth to the Moon","The descent cabin on the Moon side","From the whole Moon to human scale","Arrival on the Moon","Free observation"};
        public static readonly string[] CaptionsEnglish={
            "On the equator in the Pacific. The road to space begins on an island ringed by a lagoon.",
            "Drive wheels grip the ribbon and the climber rises along the tower.",
            "At 2 km altitude you pass through the cloud layer. The sky is still deep blue.",
            "The Karman line, 100 km up. The sky turns black and the atmosphere glows along Earth's limb.",
            "About 36,000 km to geostationary orbit. Earth comes into view as a single sphere.",
            "Through the connected passage, you transfer to the Earth-Moon transport ship.",
            "The distance between Earth and Moon is not shortened. Only the travel time is shortened for the presentation.",
            "From the facility on the Earth-facing side of the Moon, into the descent cabin.",
            "From interplanetary distance back to human scale.",
            "This is the arrival facility, built as one piece with the lunar anchor.",
            "From here you can observe with the free camera."};
        /// <summary>章の見出しを実行環境の言語で返します(アセットに焼き込んだ日本語ではなく、章番号から引きます)。</summary>
        public static string Title(int chapter)=>EarthToMoonText.Japanese?Titles[chapter]:TitlesEnglish[chapter];
        /// <summary>章の字幕を実行環境の言語で返します。</summary>
        public static string Caption(int chapter)=>EarthToMoonText.Japanese?Captions[chapter]:CaptionsEnglish[chapter];
        /// <summary>LunarGate確認区間の最初の章番号です(本編265秒)。</summary>
        public const int PreviewFirstChapter=8;

        /// <summary>赤道の出発地点を+Zへ向けた静的地理フレーム。入力は局所メートルで、高さは施設パッド面(海抜EarthPadElevation)基準です。</summary>
        public static L.Vector3 EarthPoint(double x,double height,double z){
            return EarthToMoonMath.Add(new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,EarthToMoonMath.EarthRadius),EarthToMoonMath.Local(x,-z,height+EarthPadElevation));
        }
        /// <summary>月直下点の局所フレーム。+Yが地球方向、+Zが月の北方向です。</summary>
        public static L.Vector3 MoonPoint(double x,double height,double z){
            L.Scalar surfaceRadius=EarthToMoonMath.Number(EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)+MoonAnchorElevation);
            L.Vector3 origin=EarthToMoonMath.Subtract(EarthToMoonMath.MoonCenter,new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,surfaceRadius));
            return EarthToMoonMath.Add(origin,EarthToMoonMath.Local(x,z,-height));
        }
        public static double Ease(double t){t=Math.Clamp(t,0,1);return t*t*t*(t*(t*6-15)+10);}
        private static double U(double time,double start,double end)=>Ease((time-start)/(end-start));
        private static double Blend(double a,double b,double t)=>a+(b-a)*t;
        private static double Height(double a,double b,double t)=>Math.Exp(Blend(Math.Log(a+10),Math.Log(b+10),t))-10;
        private static Q View(Q frame,double pitch,double yaw=0)=>frame*Q.Euler((float)pitch,(float)yaw,0);
        // 軌道施設で横へ移る間も地球を窓内へ残す。水平の通路へ振り向くと地球が画面外へ消えるため、見下ろす角度を維持します。
        private static Q EarthTransferView=>View(EarthRotation,82,90);

        /// <summary>上昇節点の高度(メートル)。床、1km、30km、200km、静止軌道です。</summary>
        public static double[] AscentHeights=>new[]{Floor,1000,30000,200000,EarthToMoonTetherModel.EarthStationAltitude};

        /// <summary>
        /// 地上キャビン床の高度を、log(高度+10)上の単調3次Hermite(Fritsch–Butland)で求めます。
        /// 節点ごとに停止せず連続した速度で上昇し、両端(乗車直後・静止軌道到着)だけ速度0になります。
        /// </summary>
        public static double AscentHeight(double time){
            double[] t=AscentTimes,h=AscentHeights;
            if(time<=t[0]){return h[0];}
            int last=t.Length-1;
            if(time>=t[last]){return h[last];}
            var y=new double[t.Length];var d=new double[last];var m=new double[t.Length];
            for(int i=0;i<t.Length;i++){y[i]=Math.Log(h[i]+10);}
            for(int i=0;i<last;i++){d[i]=(y[i+1]-y[i])/(t[i+1]-t[i]);}
            for(int i=1;i<last;i++){
                if(d[i-1]*d[i]<=0){m[i]=0;}
                else{double h0=t[i]-t[i-1],h1=t[i+1]-t[i];m[i]=3*(h0+h1)/((2*h1+h0)/d[i-1]+(h1+2*h0)/d[i]);}
            }
            int k=0;while(k<last-1&&time>=t[k+1]){k++;}
            double span=t[k+1]-t[k],s=(time-t[k])/span,s2=s*s,s3=s2*s;
            double value=(2*s3-3*s2+1)*y[k]+(s3-2*s2+s)*span*m[k]+(-2*s3+3*s2)*y[k+1]+(s3-s2)*span*m[k+1];
            return Math.Exp(value)-10;
        }

        /// <summary>地表から見た水平線の見下ろし角(度)。高度をメートルで受け取り、地球の縁を画面上に保つ視線計算へ使います。</summary>
        public static double HorizonDipDegrees(double altitude){
            double r=EarthToMoonMath.Read(EarthToMoonMath.EarthRadius);
            return Math.Acos(r/(r+Math.Max(0,altitude)))*180/Math.PI;
        }

        /// <summary>冒頭の上空3kmから礁湖を越え、エプロン入口の床上1.70mへ連続して降ります。</summary>
        private static Pose Approach(double time){
            Q overview=EarthRotation*Q.LookRotation(new V(-2600,-3000,4800),V.up);
            if(time<=13){
                double u=U(time,2,13);
                return new Pose(EarthPoint(Blend(2600,CabinOffset,u),Height(3000,18,u),Blend(-4800,-80,u)),Q.Slerp(overview,View(EarthRotation,10),(float)u));
            }
            double landing=U(time,13,19);
            return new Pose(EarthPoint(CabinOffset,Blend(18,Floor+EyeHeight,landing),Blend(-80,-8,landing)),Q.Slerp(View(EarthRotation,10),EarthRotation,(float)landing));
        }

        /// <summary>副作用なしで全移動体・扉・視点を同時評価します。接続状態はシークでも復元できます。</summary>
        public static Frame Evaluate(double seconds){
            double t=Math.Clamp(seconds,0,Duration),eh=AscentHeight(t),mh=MoonStationHeight;
            if(t>=265){mh=Height(MoonStationHeight,Floor,U(t,265,343));}
            var f=new Frame{EarthAltitude=eh,MoonAltitude=mh};
            f.EarthCabin=new Pose(EarthPoint(CabinOffset,eh,0),EarthRotation);
            f.MoonCabin=new Pose(MoonPoint(CabinOffset,mh,0),MoonRotation);
            L.Vector3 shipStart=EarthPoint(ShipOffset,EarthToMoonTetherModel.EarthStationAltitude,0);
            L.Vector3 shipEnd=MoonPoint(ShipOffset,MoonStationHeight,0);
            double travel=U(t,155,240);
            L.Vector3 shipPosition=EarthToMoonMath.Lerp(shipStart,shipEnd,EarthToMoonMath.Number(travel));
            // 両テザーと終端を避ける横方向の連続航路。端点の速度・加速度はゼロです。
            shipPosition=EarthToMoonMath.Add(shipPosition,EarthToMoonMath.Local(100000*Math.Pow(Math.Sin(Math.PI*travel),2),0,0));
            Q shipRotation=Q.Slerp(EarthRotation,MoonRotation,(float)travel);
            f.Ship=new Pose(shipPosition,shipRotation);
            f.EarthDoor=1-(float)U(t,25,28);
            if(t>=125){f.EarthDoor=(float)U(t,125,128);}
            f.MoonDoor=1-(float)U(t,260,265);
            if(t>=343){f.MoonDoor=(float)U(t,343,346);}
            f.ShipDoor=(float)(1-U(t,151,155));
            if(t>=240){f.ShipDoor=(float)U(t,240,243);}
            if(t<125){
                double z=Blend(-8,0,U(t,19,25));
                // 上昇中は水平線の見下ろし角だけ視線を下げ、地球の縁と黒くなる空を同時に画面へ入れます。
                double pitch=Blend(0,6,U(t,28,45))+HorizonDipDegrees(eh);
                if(t>=85){pitch=Blend(pitch,80,U(t,85,115));}
                Q view=View(EarthRotation,pitch);if(t>=115){view=Q.Slerp(view,EarthTransferView,(float)U(t,115,125));}
                f.Camera=new Pose(EarthPoint(CabinOffset,eh+EyeHeight,z),view);
                if(t<19){f.Camera=Approach(t);}
            }else if(t<155){
                double u=U(t,130,150),x=Blend(CabinOffset,ShipOffset,u);
                f.Camera=new Pose(EarthPoint(x,eh+EyeHeight,0),EarthTransferView);
            }else if(t<240){
                V eyeOffset=shipRotation*new V(0,(float)EyeHeight,0);
                // 乗り換えから出港まで画面の上方向も連続させ、地球を中央へ寄せる際の不要なロールを抑えます。
                L.Vector3 earthDelta=EarthToMoonMath.Subtract(L.Vector3.Zero,shipPosition);
                V earthDirection=new V((float)EarthToMoonMath.Read(earthDelta.X),(float)EarthToMoonMath.Read(earthDelta.Y),(float)EarthToMoonMath.Read(earthDelta.Z));
                Q earthLook=Q.LookRotation(earthDirection.normalized,V.right);
                Q moonLook=EarthToMoonMath.UnityRotation(EarthToMoonMath.Look(EarthToMoonMath.Subtract(EarthToMoonMath.MoonCenter,shipPosition)));
                Q looking=Q.Slerp(earthLook,moonLook,(float)U(t,180,205));
                Q q=Q.Slerp(EarthTransferView,looking,(float)U(t,155,170));
                if(t>=230){q=Q.Slerp(q,View(MoonRotation,0,-90),(float)U(t,230,240));}
                f.Camera=new Pose(EarthToMoonMath.Add(shipPosition,EarthToMoonMath.Local(eyeOffset.x,eyeOffset.y,eyeOffset.z)),q);
            }else if(t<265){
                double x=Blend(ShipOffset,CabinOffset,U(t,245,259));
                Q q=View(MoonRotation,0,-90);
                if(t>=259){q=Q.Slerp(View(MoonRotation,0,-90),View(MoonRotation,80),(float)U(t,259,265));}
                f.Camera=new Pose(MoonPoint(x,mh+EyeHeight,0),q);
            }else{
                double pitch=Blend(80,0,U(t,333,343)),z=Blend(0,-6,U(t,347,356));
                Q q=View(MoonRotation,pitch);
                if(t>=343){q=Q.Slerp(q,View(MoonRotation,0,-180),(float)U(t,343,347));}
                if(t>=356){q=Q.Slerp(q,View(MoonRotation,25,-145),(float)U(t,356,360));}
                f.Camera=new Pose(MoonPoint(CabinOffset,mh+EyeHeight,z),q);
            }
            for(int i=0;i<ChapterTimes.Length;i++){if(t>=ChapterTimes[i]){f.Chapter=i;}}
            return f;
        }
    }
}
