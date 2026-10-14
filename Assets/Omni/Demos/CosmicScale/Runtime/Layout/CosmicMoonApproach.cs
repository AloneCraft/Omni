using System;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>
    /// ゴルフボールとサッカーボールが月に着地したときの、ボールの中心の位置（月の中心からの差。世界の軸、メートル）。
    /// 実行時は月の地形（VG）の三角形とボールのメッシュから接地を解いた値（<see cref="CosmicMoonTerrain"/>）、解く前は球の面に載せた近似（<see cref="CosmicMoonApproach.DefaultLanding"/>）。
    /// </summary>
    public readonly struct CosmicBallLanding{
        public readonly CosmicVector Soccer,Golf;
        public CosmicBallLanding(CosmicVector soccer,CosmicVector golf){this.Soccer=soccer;this.Golf=golf;}
    }

    /// <summary>
    /// サッカーボールの段から月の段への区間（再生位置 u = サッカーボール … 月）の撮り方と、月・ゴルフボールの位置（再生位置 u の純関数。同じ u は常に同じ画面）。
    /// 2026-10-15 のユーザーの指示: ボールがゆっくり月に着陸する。視点をサッカーボールに固定して月を近づけると、画面ではボールが落下して月面（細かい凸凹の砂）に
    /// 着陸し、停止するように見える。ボールを動かして落とすと、約 3,300 km を一瞬で通り過ぎて画面から消えたので、動かすのは月のほうにする。
    /// 段階（<c>p = u − サッカーボールの段</c>）:
    /// 1. A 向く: カメラがサッカーボールのまま、月面が下になる向き（上 = −X、視線 +Z）へ回る。ゴルフボールは着地する位置（サッカーボールの横）へ滑る。月はまだ遠く、見えない。
    /// 2. B 近づく: 月が −X から近づき、月面が画面の下から現れる。月の面までの距離 d は対数で縮める（遠い間は速く、近づくほど遅く、最後の数 cm は mm/s）。
    /// 3. C 着地: 月面がボールに触れて止まる。寄りのまま砂の凸凹とボールの接点を見せる。
    /// 4. D 引く: 着地の寄りから、月の段の標準の姿勢（月の中心を、標準の距離から見る）まで、距離の対数で後退する。
    /// 着地の位置は <see cref="Landing"/>（地形から解いた接地）。月の段以降、月は着地の位置のままで、ほかの天体の並びはそこから積み上げる（<see cref="CosmicLayout"/>）。
    /// </summary>
    public static class CosmicMoonApproach{
        /// <summary>区間の長さ（秒）。ほかの段（<see cref="CosmicScaleDirector.SegmentSeconds"/>）より長く、着地を落ち着いて見せる。</summary>
        public const double SegmentSeconds=24.0;
        /// <summary>段階の終わりの p（A、B、C。D は 1 まで）。</summary>
        public const double EndA=0.15,EndB=0.53,EndC=0.60;
        /// <summary>カメラからボールの中点までの距離（m）。着地の寄り。</summary>
        public const double DistanceLanded=0.42;
        /// <summary>着地の寄りの、地面への見下ろしの角（度）と、地面からの持ち上げ（m）。</summary>
        public const double LandedPitch=8,LandedHeight=0.05;
        /// <summary>着地の位置の横の間隔（世界の Y、m）。サッカーボールは月の軸の上、ゴルフボールは −Y（画面の左）。</summary>
        public const double SoccerLateral=0,GolfLateral=-0.30;
        /// <summary>近づく最後の距離（m）の底。d = exp(...) − ε で、τ = 1 で d = 0（接触）。ε が小さいほど最後がゆっくり。</summary>
        public const double Epsilon=0.005;

        public static int GolfIndex=>CosmicCatalog.IndexOf("GolfBall");
        public static int SoccerIndex=>CosmicCatalog.IndexOf("SoccerBall");
        public static int MoonIndex=>CosmicCatalog.IndexOf("Moon");
        public static double GolfRadius=>CosmicCatalog.Find("GolfBall").RadiusMeters;
        public static double SoccerRadius=>CosmicCatalog.Find("SoccerBall").RadiusMeters;
        public static double MoonRadius=>CosmicCatalog.Find("Moon").RadiusMeters;

        /// <summary>この区間か（サッカーボールの段から月の段の手前まで）。</summary>
        public static bool Covers(double u){int s=SoccerIndex;return s>=0&&u>=s&&u<s+1;}

        /// <summary>再生位置 u の 1 段あたりの秒数（この区間だけ長い）。</summary>
        public static double SegmentSecondsAt(double u)=>Covers(u)?SegmentSeconds:CosmicScaleDirector.SegmentSeconds;

        private static CosmicBallLanding s_Landing;
        private static bool s_HasLanding;
        /// <summary>接地の位置。月の地形が解いた値があればそれ、なければ球の面に載せた近似。</summary>
        public static CosmicBallLanding Landing{
            get=>s_HasLanding?s_Landing:DefaultLanding();
            set{s_Landing=value;s_HasLanding=true;}
        }
        public static bool HasSolvedLanding=>s_HasLanding;
        public static void ClearLanding(){s_HasLanding=false;}

        /// <summary>月がボールへ近づく向き（月面の外向きの法線は −X）。ボールから見て月は +X にある。</summary>
        public static readonly CosmicVector ApproachAxis=new CosmicVector(1,0,0);
        /// <summary>ボールを月へ落とす向き（月の局所の接地の解で使う。月から見て、ボールは −X にある）。</summary>
        public static readonly CosmicVector FallDirection=new CosmicVector(1,0,0);

        /// <summary>
        /// 月を高さ 0 の球とみなした接地の位置: 球面の外向きの法線の上にボールの半径だけ離れた中心。地形を解く前の見積もり。
        /// </summary>
        public static CosmicBallLanding DefaultLanding(){
            double r=MoonRadius;
            CosmicVector Place(double radius,double lateral){
                double x=Math.Sqrt(Math.Max(0,(r+radius)*(r+radius)-lateral*lateral));
                return new CosmicVector(-x,lateral,0);
            }
            return new CosmicBallLanding(Place(SoccerRadius,SoccerLateral),Place(GolfRadius,GolfLateral));
        }

        /// <summary>
        /// 月の着地の中心（月の段の位置）。サッカーボールの中心から、接地の解の中心の差を引いた位置: 月面にサッカーボールがちょうど触れる。
        /// </summary>
        public static L.Vector3 FinalMoonCenter(CosmicLayout layout,CosmicBallLanding landing){
            return CosmicMath.Offset(layout[SoccerIndex].Center,-landing.Soccer);
        }

        /// <summary>
        /// 月・ゴルフボール・カメラ（この区間のとき）を state に書く。区間の外では、月は遠い位置（u が手前）か着地の位置（u が月の段以降）、ゴルフボールは並びか着地の位置。
        /// </summary>
        public static void Apply(CosmicLayout layout,double u,CosmicShotState state){
            int soccer=SoccerIndex,golf=GolfIndex,moon=MoonIndex;
            if(soccer<0||golf<0||moon<0||moon!=soccer+1){state.HasBalls=false;return;}
            double p=Math.Clamp(u-soccer,0,1);
            CosmicBallLanding landing=Landing;
            L.Vector3 soccerPosition=layout[soccer].Center,golfStart=layout[golf].Center;
            L.Vector3 final=FinalMoonCenter(layout,landing);
            L.Vector3 golfLand=CosmicMath.Offset(final,landing.Golf);
            // 月: 着地の位置から、+X へ距離 d だけ離れた位置（d は近づくにつれて 0 へ）。
            state.MoonPosition=MoonCenterAt(layout,u);
            // ゴルフボール: 並びの位置から、着地の位置（サッカーボールの横）へ滑る（A）。
            double drift=Ease(Math.Clamp(p/EndA,0,1));
            CosmicVector slide=CosmicMath.Difference(golfLand,golfStart);
            state.GolfPosition=CosmicMath.Offset(golfStart,slide*drift);
            state.SoccerPosition=soccerPosition;
            state.HasBalls=true;
            if(!Covers(u)){return;}
            ApplyCamera(layout,p,state,soccerPosition,state.GolfPosition);
        }

        /// <summary>再生位置 u の月の中心（Logical）。u が手前なら遠い位置、月の段以降は着地の位置。</summary>
        public static L.Vector3 MoonCenterAt(CosmicLayout layout,double u){
            int soccer=SoccerIndex;
            if(soccer<0||MoonIndex!=soccer+1){return layout[MoonIndex].Center;}
            double p=Math.Clamp(u-soccer,0,1);
            return CosmicMath.Offset(FinalMoonCenter(layout,Landing),ApproachAxis*ApproachDistance(p,layout.MoonFarDistance));
        }

        /// <summary>
        /// 月の面からボールまでの距離（m）。B で、遠い位置 <paramref name="far"/> から 0 へ（対数で縮め、最後は ease-out で止まる）。A の前は far、C 以降は 0。
        /// </summary>
        public static double ApproachDistance(double p,double far){
            if(p<=EndA){return far;}
            if(p>=EndB){return 0;}
            double tau=(p-EndA)/(EndB-EndA);
            double e=Ease(tau);
            double logFar=Math.Log(far+Epsilon),logEnd=Math.Log(Epsilon);
            return Math.Max(0,Math.Exp(CosmicMath.Lerp(logFar,logEnd,e))-Epsilon);
        }

        private static double Ease(double x)=>CosmicMath.SmoothStep(0,1,x);

        private static void ApplyCamera(CosmicLayout layout,double p,CosmicShotState state,L.Vector3 soccer,L.Vector3 golf){
            int soccerIndex=SoccerIndex;
            double standardDistance=CosmicShot.FramingDistance(soccerIndex);
            Q standardRotation=Q.Euler((float)CosmicShot.PitchDegrees,(float)CosmicShot.BaseYawDegrees,0);
            // 見る点: 2 つのボールの中点。
            L.Vector3 mid=Midpoint(soccer,golf);
            L.Vector3 position;Q rotation;double distance;
            if(p<=EndA){
                // A: サッカーボールの標準の姿勢から、月面が下になる着地の寄りの姿勢へ回る。
                double a=Ease(p/EndA);
                rotation=Q.Slerp(standardRotation,LandedRotation(),(float)a);
                distance=Math.Exp(CosmicMath.Lerp(Math.Log(standardDistance),Math.Log(DistanceLanded),a));
                // 見る点は、サッカーボール（a = 0。サッカーボールの段の標準の撮り方）から 2 つのボールの中点へ寄せる。
                L.Vector3 aimPoint=CosmicMath.Offset(soccer,CosmicMath.Difference(golf,soccer)*(0.5*a));
                position=CosmicMath.Offset(Behind(aimPoint,rotation,distance),new CosmicVector(-1,0,0)*(LandedHeight*a));
            }else if(p<=EndC){
                // B・C: 着地の寄りのまま（月が近づき、着地して止まる）。
                rotation=LandedRotation();distance=DistanceLanded;
                position=CosmicMath.Offset(mid,LandedOffset());
            }else{
                // D: 引く。着地の寄りから、月の段の標準の姿勢（月の中心を、標準の距離から見る）まで。
                // カメラの位置は月の中心を原点にした極座標で補間する（方向は球面補間、月の面からの高さは対数）。注視点と距離で補間すると、
                // 途中でカメラが月の中に入る（月の半径は、着地の寄りの距離よりずっと大きい）。
                double q=(p-EndC)/(1-EndC);
                double e=Ease(q);
                L.Vector3 moonFinal=FinalMoonCenter(layout,Landing);
                L.Vector3 moonStandard=layout[MoonIndex].Center;
                CosmicVector landedRelative=CosmicMath.Difference(CosmicMath.Offset(mid,LandedOffset()),moonFinal);
                CosmicVector standardRelative=-CosmicVector.Rotate(standardRotation,new CosmicVector(0,0,1))*CosmicShot.FramingDistance(MoonIndex);
                double radius=MoonRadius;
                double landedHeight=Math.Max(landedRelative.Length-radius,1e-3),standardHeight=Math.Max(standardRelative.Length-radius,1.0);
                double height=Math.Exp(CosmicMath.Lerp(Math.Log(landedHeight),Math.Log(standardHeight),e));
                // 横への動き（回り込みと月の中心の寄せ）は、高さの増え方（対数）と同じ速さの比で進める。線形や e で進めると、月の半径が大きいので引き始めの数フレームで数 km 動き、ボールの大きさに対して跳ぶ。
                double g=Math.Min(1.0,Math.Max(0.0,(height-landedHeight)/Math.Max(standardHeight-landedHeight,1e-300)));
                UnityEngine.Vector3 from=landedRelative.Normalized.ToVector3(),to=standardRelative.Normalized.ToVector3();
                CosmicVector direction=CosmicVector.Rotate(Q.Slerp(Q.identity,Q.FromToRotation(from,to),(float)g),landedRelative.Normalized);
                // state.Distance は「見ている物からの距離」で、後退の間は単調に増える（着地の寄りの距離 → 月の面からの高さ → 標準の距離）。
                distance=Math.Max(DistanceLanded,height);
                rotation=Q.Slerp(LandedRotation(),standardRotation,(float)e);
                // 月の中心は、着地の位置から月の段の位置（標準の撮り方が見る位置）へ、高さと同じ比 g で寄せる。q = 1 で標準の姿勢に一致する。
                L.Vector3 center=CosmicMath.Offset(moonFinal,CosmicMath.Difference(moonStandard,moonFinal)*g);
                position=CosmicMath.Offset(center,direction*(radius+height));
            }
            state.CameraPosition=position;state.CameraRotation=rotation;state.Distance=distance;
        }

        /// <summary>着地の寄りの向き: 視線はほぼ +Z（地面の高さ、わずかに地面 +X へ下向き）で、上は −X（月面の外向き）。</summary>
        public static Q LandedRotation(){
            double pitch=LandedPitch*Math.PI/180;
            return Q.LookRotation(new UnityEngine.Vector3((float)Math.Sin(pitch),0,(float)Math.Cos(pitch)),new UnityEngine.Vector3(-1,0,0));
        }

        /// <summary>着地の寄りのカメラの、見る点（2 つのボールの中点）からの差。視線の後ろへ <see cref="DistanceLanded"/>、上（−X）へ <see cref="LandedHeight"/>。</summary>
        public static CosmicVector LandedOffset(){
            CosmicVector forward=CosmicVector.Rotate(LandedRotation(),new CosmicVector(0,0,1));
            return -forward*DistanceLanded+new CosmicVector(-1,0,0)*LandedHeight;
        }

        private static L.Vector3 Behind(L.Vector3 target,Q rotation,double distance){
            return CosmicMath.Offset(target,-CosmicVector.Rotate(rotation,new CosmicVector(0,0,1))*distance);
        }

        private static L.Vector3 Midpoint(L.Vector3 a,L.Vector3 b){
            CosmicVector delta=CosmicMath.Difference(b,a);
            return CosmicMath.Offset(a,delta*0.5);
        }
    }
}
