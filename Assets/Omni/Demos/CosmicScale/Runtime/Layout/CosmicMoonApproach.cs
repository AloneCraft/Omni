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
        /// <summary>
        /// 段階ごとの長さ（秒）。A 向く、B 近づく、C 着地、D 引く。D は 2026-10-18 のユーザーの指示で 9.6 → 18 秒にし、2026-10-21 に 24 秒へ（7 本の台詞を話す速さ 1.0 のまま収めるため。区間は 38.4 秒）（俯瞰の高さが 1 コマ（u の 0.005）で 8% を超えて変わらない上限が、桁の速さで約 0.9 e倍/秒。15 秒では超えた）
        /// （対数の高さが 6.7×10⁶ 倍になるので、速さを桁ごとに一定にして長くしないと、途中で桁が飛んでワープに見える）。
        /// </summary>
        public const double SecondsA=3.6,SecondsB=9.12,SecondsC=1.68,SecondsD=24.0;
        /// <summary>区間の長さ（秒）。ほかの段（<see cref="CosmicScaleDirector.SegmentSeconds"/>）より長く、着地を落ち着いて見せる。</summary>
        public const double SegmentSeconds=SecondsA+SecondsB+SecondsC+SecondsD;
        /// <summary>段階の終わりの p（A、B、C。D は 1 まで）。秒から求める。</summary>
        public const double EndA=SecondsA/SegmentSeconds,EndB=(SecondsA+SecondsB)/SegmentSeconds,EndC=(SecondsA+SecondsB+SecondsC)/SegmentSeconds;
        /// <summary>D で、速さが 0 から一定になるまでの秒数（ease-in）と、一定から 0 へ戻る秒数（月の段の標準の姿勢へ静かに着く）。</summary>
        public const double PullbackRampInSeconds=1.0,PullbackRampOutSeconds=1.5;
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

        /// <summary>月の地形（接地の Cell）が描かれている必要がある位置か。月が近づき始める（B の半ばの手前）から月の段の手前まで。</summary>
        public static bool NeedsTerrain(double u){int s=SoccerIndex;return Covers(u)&&u-s>=EndA*0.5;}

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
            state.MoonHeight=-1;
            state.KeyLight=CosmicScaleDirector.KeyLightDirection;
            if(soccer<0||golf<0||moon<0||moon!=soccer+1){state.HasBalls=false;return;}
            double p=Math.Clamp(u-soccer,0,1);
            if(Covers(u)){state.KeyLight=UnityEngine.Vector3.Slerp(CosmicScaleDirector.KeyLightDirection,GrazingKeyLight,(float)LightBlend(p));}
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

        /// <summary>
        /// 着地点の太陽高度（度）。2026-10-18 のユーザーの指示「陰影をもっと強く。太陽光を水平線に近く」。
        /// 標準の主光源（<see cref="CosmicScaleDirector.KeyLightDirection"/>）は着地点の地面に対して約 51° と高く、砂の凹凸の陰影が出なかった。
        /// 着地点の法線は −<see cref="FallDirection"/>、光の水平の向きは標準の主光源のまま、高度だけを下げる。
        /// </summary>
        public const double GrazingSunElevationDegrees=6.0;

        /// <summary>着地点の地平線すれすれの主光源（天体から太陽へ向かう単位ベクトル。世界の軸）。</summary>
        public static UnityEngine.Vector3 GrazingKeyLight{get{
            UnityEngine.Vector3 normal=-new UnityEngine.Vector3((float)FallDirection.X,(float)FallDirection.Y,(float)FallDirection.Z);
            UnityEngine.Vector3 baseLight=CosmicScaleDirector.KeyLightDirection;
            UnityEngine.Vector3 horizontal=baseLight-normal*UnityEngine.Vector3.Dot(baseLight,normal);
            horizontal=horizontal.sqrMagnitude>1e-8f?horizontal.normalized:UnityEngine.Vector3.Cross(normal,UnityEngine.Vector3.up).normalized;
            float elevation=(float)(GrazingSunElevationDegrees*Math.PI/180);
            return (normal*(float)Math.Sin(elevation)+horizontal*(float)Math.Cos(elevation)).normalized;
        }}

        /// <summary>
        /// 区間の p での、主光源を地平線すれすれへ寄せる重み（0〜1）。A（向く）で 0 → 1、B・C（近づく・着地）と D の始め（高さが地形の細部の間）は 1、
        /// D の途中から月の段の標準の向きへ 0 まで戻す（月の段の始めは標準の光で、ほかの天体と同じ）。
        /// </summary>
        public static double LightBlend(double p){
            if(p<=0){return 0;}
            if(p<EndA){return CosmicMath.SmoothStep(0,1,p/EndA);}
            if(p<EndC){return 1;}
            double q=(p-EndC)/(1-EndC);
            return 1-CosmicMath.SmoothStep(0.30,0.90,q);
        }

        /// <summary>引く間の注記の境の高さ（月面から、m）。砂（〜3 m）、足跡・小さなクレーター（〜300 m）、丘・クレーターの壁（〜30 km）、地平線が曲がり始める（〜600 km）、球体。</summary>
        public static readonly double[] PullbackBandTops={3,300,30000,600000};

        /// <summary>
        /// 引く間にカメラの月面からの高さ <paramref name="heightMeters"/> で出す注記の文言 ID（<see cref="CosmicStrings"/>。引数は高さの文字）。
        /// 砂の凹凸 → 地形のスケール → 月の丸み → 地球と宇宙、と空間が変わっていくのを示す。
        /// </summary>
        public static string PullbackNoteKey(double heightMeters){
            if(heightMeters<PullbackBandTops[0]){return "pullback.sand";}
            if(heightMeters<PullbackBandTops[1]){return "pullback.craters";}
            if(heightMeters<PullbackBandTops[2]){return "pullback.mountains";}
            if(heightMeters<PullbackBandTops[3]){return "pullback.horizon";}
            return "pullback.sphere";
        }

        /// <summary>
        /// D の進み具合 q（0〜1）から、対数の高さの進み具合（0〜1）。始めの <see cref="PullbackRampInSeconds"/> 秒だけ加速（ease-in）、
        /// 終わりの <see cref="PullbackRampOutSeconds"/> 秒だけ減速し、間は一定の速さ（1 秒あたりに増える桁が一定）。
        /// SmoothStep（中盤の速さが平均の 1.5 倍）では、1 秒に桁が飛ぶ所があり、通った空間が見えなかった。
        /// </summary>
        public static double PullbackProgress(double q){
            q=Math.Clamp(q,0,1);
            double a=PullbackRampInSeconds/SecondsD,b=PullbackRampOutSeconds/SecondsD;
            double v=1/(1-0.5*a-0.5*b);
            if(q<a){return v*q*q/(2*a);}
            if(q>1-b){double r=1-q;return 1-v*r*r/(2*b);}
            return v*(q-0.5*a);
        }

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
                double e=PullbackProgress(q);
                L.Vector3 moonFinal=FinalMoonCenter(layout,Landing);
                L.Vector3 moonStandard=layout[MoonIndex].Center;
                CosmicVector landedRelative=CosmicMath.Difference(CosmicMath.Offset(mid,LandedOffset()),moonFinal);
                CosmicVector standardRelative=-CosmicVector.Rotate(standardRotation,new CosmicVector(0,0,1))*CosmicShot.FramingDistance(MoonIndex);
                // 高さは、平均半径ではなく着地点の地面の半径（接地を解いた中心の半径 − ボールの半径）から測る。着地点は月の平均半径より約 2.7 km 高く
                // （LOLA の標高）、平均半径から測ると、着地の寄り（0.42 m）の次の 1 コマで距離が 2.7 km へ跳び（論理 near と露出が一緒に跳ぶ）、
                // ワープに見えた（2026-10-18）。標準の姿勢の側も同じ半径から測るので、q = 1 で標準の姿勢に厳密に一致する。
                double radius=Math.Max(Landing.Soccer.Length-SoccerRadius,0);
                double landedHeight=Math.Max(landedRelative.Length-radius,1e-3),standardHeight=Math.Max(standardRelative.Length-radius,1.0);
                double height=Math.Exp(CosmicMath.Lerp(Math.Log(landedHeight),Math.Log(standardHeight),e));
                // 横への動き（回り込みと月の中心の寄せ）は、高さの増え方（対数）と同じ速さの比で進める。線形や e で進めると、月の半径が大きいので引き始めの数フレームで数 km 動き、ボールの大きさに対して跳ぶ。
                double g=Math.Min(1.0,Math.Max(0.0,(height-landedHeight)/Math.Max(standardHeight-landedHeight,1e-300)));
                UnityEngine.Vector3 from=landedRelative.Normalized.ToVector3(),to=standardRelative.Normalized.ToVector3();
                CosmicVector direction=CosmicVector.Rotate(Q.Slerp(Q.identity,Q.FromToRotation(from,to),(float)g),landedRelative.Normalized);
                // state.Distance は「見ている物からの距離」で、後退の間は単調に増える（着地の寄りの距離 → 月の面からの高さ → 標準の距離）。
                distance=Math.Max(DistanceLanded,height);
                state.MoonHeight=height;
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
