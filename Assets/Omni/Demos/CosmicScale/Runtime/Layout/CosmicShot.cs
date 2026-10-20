using System;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>ある再生位置 u のカメラ姿勢と、天体ごとの表示の重み（純関数 <see cref="CosmicShot.Evaluate"/> の結果）。</summary>
    public sealed class CosmicShotState{
        public double U;
        public L.Vector3 CameraPosition;
        public Q CameraRotation;
        /// <summary>注視点からカメラまでの距離（メートル）。</summary>
        public double Distance;
        /// <summary>主役の段（u を丸めた添字）。</summary>
        public int Focus;
        /// <summary>天体ごとの表示の重み（0 = 消す、1 = 表示）。入れ子へ移る区間で並びを消し、構造を出します。</summary>
        public float[] Fade;
        /// <summary>天体ごとの発光の倍率（演出。大きい恒星と比べる区間で小さい恒星の発光を抑える）。</summary>
        public float[] Emission;
        /// <summary>露出補正（EV、Volume の postExposure）。</summary>
        public float ExposureEv;
        /// <summary>入れ子（実際の位置）の段階の重み（0 = 比較の並び、1 = 宇宙地図）。字幕と星空の切り替えに使います。</summary>
        public float MapWeight;
        /// <summary>主カメラ（Radial）の論理 near（メートル）。小さい物の段では、カメラから最も近い物の面の手前に収まるよう小さくします
        /// （<see cref="CosmicShot.LogicalNearAt"/>）。Camera の Near ÷ この値が View Scale M です。</summary>
        public double LogicalNear;
        /// <summary>
        /// 主カメラの論理 far（m）。観測可能な宇宙の奥側の縁まで（中心までの距離 + 見た目の半径）の <see cref="CosmicShot.LogicalFarMargin"/> 倍
        /// （<see cref="CosmicShot.LogicalFarAt"/>。2026-10-06 のユーザーの指示「観測可能な宇宙が収まるよう、その位置から自動で計算」）。
        /// 俯瞰の視錐台のワイヤーフレームは、この far を写した距離まで描きます。</summary>
        public double LogicalFar;
        /// <summary>ゴルフボールとサッカーボールの Logical の位置（<see cref="CosmicMoonApproach"/>。ゴルフボールは並びから着地の位置へ滑り、サッカーボールは並びのまま。梯子に無い構成では <see cref="HasBalls"/> が false）。</summary>
        public L.Vector3 GolfPosition,SoccerPosition;
        /// <summary>月の中心の Logical の位置（<see cref="CosmicMoonApproach"/>。遠い位置から近づき、着地の位置で止まる）。</summary>
        public L.Vector3 MoonPosition;
        public bool HasBalls;
        /// <summary>月へ着地したあとに引く間（<see cref="CosmicMoonApproach"/> の D）の、カメラの月面からの高さ（m）。D の外は負。注記の切り替えに使う。</summary>
        public double MoonHeight=-1;
        /// <summary>
        /// 主光源の向き（天体から太陽へ向かう単位ベクトル。世界の軸）。月へ着地する区間（<see cref="CosmicMoonApproach"/>）だけ、着地点の地平線すれすれ
        /// （太陽高度 <see cref="CosmicMoonApproach.GrazingSunElevationDegrees"/>）へ寄せて、砂の凹凸とボールの影を強く見せる。ほかは <see cref="CosmicScaleDirector.KeyLightDirection"/>。
        /// </summary>
        public UnityEngine.Vector3 KeyLight=CosmicScaleDirector.KeyLightDirection;
        /// <summary>天体 i の中心（Logical）。月は近づく途中の位置（<see cref="MoonPosition"/>）、ほかは並びの位置。</summary>
        public L.Vector3 CenterOf(CosmicLayout layout,int i)=>this.HasBalls&&i==CosmicMoonApproach.MoonIndex?this.MoonPosition:layout[i].Center;
        /// <summary>描画するカメラの縦の画角の tan(半角)（<see cref="CosmicShot.VerticalFovDegrees"/>）。</summary>
        public double TanHalfFov=Math.Tan(CosmicShot.VerticalFovDegrees*Math.PI/360);
        /// <summary>描画するカメラの縦の画角（度）。</summary>
        public double VerticalFovDegrees=>2*Math.Atan(this.TanHalfFov)*180/Math.PI;
        public CosmicShotState(int count){this.Fade=new float[count];this.Emission=new float[count];}
    }

    /// <summary>
    /// カメラの軌道（再生位置 u の純関数）。u = i のとき i 段目を主役に、天体が画面の高さの <see cref="FillFraction"/> を占める距離から見ます。
    /// 段と段の間は距離の対数を補間し（見かけの縮小速度が一定）、注視点を「距離の増え方に比例して」次の段へ移します
    /// （横移動量が距離に比例するので、画面上は緩やかで一定の流れになり、次の天体は画面の端から現れます）。
    /// 向きは比較の面（Z=0）を斜め上・少し右から見るほぼ一定の姿勢で、後半（入れ子の段階）だけヨーを増やして横への広がりを見せます。
    /// 同じ u は常に同じ画面になります（受入とテストのため）。
    /// </summary>
    public static class CosmicShot{
        public const double VerticalFovDegrees=50;
        /// <summary>主役の天体（見た目の枠取り半径）が占める、画面の高さの半分に対する割合。主画面は画面の上半分（横長）なので、
        /// 上下いっぱい近くまで大きく見せます（2026-10-04 のユーザーの判断。0.42 では上下に余白が残っていた）。</summary>
        public const double FillFraction=0.9;
        /// <summary>最初（サッカーボール）は画面いっぱいに近く見せます。</summary>
        public const double OpeningFillFraction=0.92;
        /// <summary>段の中の速度の緩急（0 = 一定、1 未満）。主役の段の近くで遅く、間で速くなります。</summary>
        public const double Easing=0.72;
        public const double BaseYawDegrees=7,LateYawDegrees=16,PitchDegrees=7;
        /// <summary>カメラと次の天体の見た目の表面の間に保つ距離（注視点までの距離に対する比）。</summary>
        public const double NextClearanceFraction=0.1;
        /// <summary>注視点を次の天体へ寄せる割合を上限で抑えるときの、滑らかにする幅（割合の単位）。</summary>
        public const double ApproachSmoothing=0.03;
        /// <summary>小さい恒星の発光を抑えるときの倍率（物理則ではなく比較の演出）。</summary>
        public const float ComparedStarEmission=0.5f;
        /// <summary>論理 near の上限（メートル）。Camera の Near 0.3 に対して M = 10 で、サッカーボール（面まで約 0.17 m）以降はずっとこの値です。</summary>
        public const double DefaultLogicalNear=0.03;
        /// <summary>論理 far の、観測可能な宇宙の奥側の縁までの距離に対する倍率（縁を確実に含める余裕）。</summary>
        public const double LogicalFarMargin=1.02;

        /// <summary>
        /// 主カメラの論理 far（m）: 観測可能な宇宙（カタログの最後の構造）の奥側の縁まで（中心までの距離 + 見た目の半径）× <see cref="LogicalFarMargin"/>。
        /// 以前は Radial の上限（Scalar の最大値）で、写すと俯瞰の外の遠くになり、視錐台の far の面が見えなかった。空（スカイボックス）は far に依りません。
        /// </summary>
        public static double LogicalFarAt(CosmicLayout layout,L.Vector3 cameraPosition){
            int universe=CosmicCatalog.IndexOf("ObservableUniverse");
            double distance=CosmicMath.Difference(layout[universe].Center,cameraPosition).Length;
            return (distance+layout[universe].VisualRadius)*LogicalFarMargin;
        }
        /// <summary>Camera の Near（描画空間の距離）。View Scale M = この値 ÷ 論理 near。</summary>
        public const double CameraNear=0.3;
        /// <summary>主画面の縦横比の最大。俯瞰を表示している間は画面の上半分なので、16:9 の 2 倍です。</summary>
        public const double MaxMainAspect=16.0/9.0*2.0;
        /// <summary>
        /// 論理 near を、画面の隅の方向でも面を切らない限界（<see cref="NearPlaneFactor"/> × 面までの距離）の何割にするか。
        /// 残りが余裕で、移動の途中でも near の平面が物の面に食い込みません。
        /// </summary>
        public const double NearClearanceFraction=0.75;
        /// <summary>
        /// 論理 near の下限（メートル）。Logical の刻み（2^-96 m ≈ 1.26×10^-29 m）より十分大きく、陽子（約 1.7×10^-15 m）より十分小さい値です。
        /// Logical が Q95.32（刻み 0.23 nm）だったころは 1 nm で、原子の段はカメラを 15 nm 離して画角を絞っていました（望遠。Q95.96 でやめた）。
        /// </summary>
        public const double MinLogicalNear=1e-20;
        /// <summary>カメラ距離がこれ未満のとき、Logical の刻みに丸めたカメラの位置から、丸める前の注視点へカメラを向け直します（メートル）。</summary>
        public const double LookAtBelow=1e-6;

        public static double MaxU=>CosmicCatalog.Count-1;

        /// <summary>
        /// 面までの距離 s の物を、主画面の中のどの方向でも near の平面が切らない論理 near の上限 ÷ s。tanHalfFov は縦の画角の tan(半角)。
        /// near は平面で、描画空間（距離 d を F(d) = log2(1 + d·M) へ縮めた空間、M = <see cref="CameraNear"/> ÷ 論理 near）で切ります。
        /// 視線から角度 θ の方向の点は、F(d)·cos θ が F(論理 near) = log2(1 + CameraNear) を下回ると切れます。
        /// 主画面の隅（縦横比 <see cref="MaxMainAspect"/>）の θ で F(s)·cos θ ≥ log2(1 + CameraNear) となる near は
        /// s × CameraNear ÷ ((1 + CameraNear)^(1/cos θ) − 1) です（視線の上の点だけなら 1 倍。俯瞰を表示中の 50° の画角では約 0.44 倍）。
        /// 面までの距離だけで near を決めると、視線から外れた近い物（砂粒の段の横のゴルフボール）の手前が切れ、穴から後ろの物が見えていました。
        /// </summary>
        public static double NearPlaneFactor(double tanHalfFov){
            double cosine=1/Math.Sqrt(1+tanHalfFov*tanHalfFov*(1+MaxMainAspect*MaxMainAspect));
            return CameraNear/(Math.Pow(1+CameraNear,1/cosine)-1);
        }

        /// <summary>
        /// カメラの位置での論理 near（メートル）。近くの物（再生位置 u の前後の比較の並び）の見た目の面までの距離の
        /// <see cref="NearPlaneFactor"/> × <see cref="NearClearanceFraction"/> 倍を <see cref="MinLogicalNear"/> 〜 <see cref="DefaultLogicalNear"/> に収めます。
        /// 小さい物は、near の平面を面の手前へ寄せないと（M = 10 のままだと near が面より遠くなり）手前が切れるので、論理 near を物の大きさに合わせて小さくします。
        /// 大きい物（サッカーボール以降）では上限のままで、見た目は変わりません。
        /// </summary>
        public static double LogicalNearAt(CosmicLayout layout,L.Vector3 camera,double u,double tanHalfFov){
            int count=CosmicCatalog.Count;
            int center=(int)Math.Round(u);
            double surface=double.PositiveInfinity;
            for(int k=Math.Max(0,center-1);k<=Math.Min(count-1,center+2);k++){
                CosmicEntry entry=CosmicCatalog.All[k];
                if(!entry.IsRowLike){continue;}
                CosmicVector offset=CosmicMath.Difference(camera,k==CosmicMoonApproach.MoonIndex?CosmicMoonApproach.MoonCenterAt(layout,u):layout[k].Center);
                // 中空の物（鉄原子: 殻の線と電子の点だけ）は、見た目の球を固い面として扱わず、中心までの距離で near を決めます
                // （カメラが殻を抜けて外へ出る所で、面までの距離が負から正へ変わり near が 48 倍跳んだ）。
                double s=entry.Hollow?offset.Length:entry.SurfaceDistance(offset);
                if(!(s>0)){continue;}
                surface=Math.Min(surface,s);
            }
            return Math.Clamp(NearClearanceFraction*NearPlaneFactor(tanHalfFov)*surface,MinLogicalNear,DefaultLogicalNear);
        }

        /// <summary>中性子星の見かけの半径 ÷ 半径 = 1 / √(1 − Rs/R)（遠くから見たとき、縁をかすめる光の衝突径数。Rs は天体の質量から）。</summary>
        public static double NeutronStarApparentRadius(CosmicEntry entry){
            double rs=CosmicCatalog.SchwarzschildRadiusMeters(entry.MassSolar);
            return 1.0/Math.Sqrt(Math.Max(1.0-rs/entry.RadiusMeters,1e-3));
        }

        /// <summary>枠取りの半径。ブラックホールと円盤のある中性子星は見た目の広がり（光子リング型は 10 Rs、円盤のあるものは円盤の外縁）の 0.7 倍、
        /// 恒星は外層大気の一部まで含めます。ブラックホールは 0.5〜0.6 倍だと、主役を主画面の上下いっぱい（FillFraction 0.9）にしたとき、
        /// ずっと小さい前の段から近づく途中でカメラが見た目の半径の 1.05 倍の内側をかすめたため 0.7 倍にしています。</summary>
        public static double FrameRadius(CosmicEntry entry){
            if(entry.Kind==CosmicKind.BlackHole||entry.HasBrightDisk){return entry.RadiusMeters*entry.Extent*0.7;}
            // 中性子星は光が曲がって見かけの半径が R / √(1 − Rs/R)（PSR J0740+6620 で約 1.4 R）になるので、その少し外まで入れます。
            if(entry.Kind==CosmicKind.NeutronStar){return entry.RadiusMeters*NeutronStarApparentRadius(entry)*1.08;}
            return entry.RadiusMeters*Math.Min(entry.Extent,1.15);
        }

        /// <summary>
        /// i 段目を主役にするときのカメラの距離。自分を画面の <see cref="FillFraction"/> で収める距離と、それまでの段の距離の大きい方です
        /// （ブラックホールの円盤のように前の段の見た目が大きいとき、カメラが前へ戻らず常に後退し続けるため）。
        /// </summary>
        public static double FramingDistance(int index){
            double distance=0;
            for(int k=0;k<=index;k++){distance=Math.Max(distance,OwnFramingDistance(k));}
            return distance;
        }

        /// <summary>i 段目だけを見たときの枠取りの距離。</summary>
        public static double OwnFramingDistance(int index){
            CosmicEntry entry=CosmicCatalog.All[index];
            double fill=index==0?OpeningFillFraction:FillFraction;
            double angular=Math.Atan(fill*Math.Tan(VerticalFovDegrees*Math.PI/360));
            return FrameRadius(entry)/Math.Sin(angular);
        }

        /// <summary>
        /// 注視点を次の天体へ寄せる割合 w の上限。カメラ（注視点 + back）が、次の天体の中心から radius 以内に入らない最大の w です
        /// （入らないなら 2 = 上限なし、主役の位置ですでに入るなら 0）。delta は主役から次の天体の中心への差。
        /// 冒頭のサッカーボールから約 1,600 万倍の月へ後退するとき、注視点が月の中心へ寄る速さが、カメラが月の面から離れる速さを上回り、
        /// カメラが月の中を通っていたため（2026-10-04）。ほかの段（比 2〜10 倍）では上限は効きません。
        /// </summary>
        public static double ApproachLimit(CosmicVector delta,CosmicVector back,double radius){
            // カメラの位置（次の中心から）は c(t) = t·delta + back、t = w − 1（w = 0 で主役、w = 1 で次の天体）。|c(t)| < radius の区間を求めます。
            double a=CosmicVector.Dot(delta,delta),b=CosmicVector.Dot(delta,back),c=CosmicVector.Dot(back,back)-radius*radius;
            if(!(a>0)){return 2;}
            double discriminant=b*b-a*c;
            if(discriminant<=0){return 2;}
            double root=Math.Sqrt(discriminant);
            double enter=(-b-root)/a,leave=(-b+root)/a;
            if(leave<=-1||enter>=0){return 2;}
            return enter<=-1?0:1+enter;
        }

        /// <summary>
        /// w を上限 limit で滑らかに抑えます。上限から <see cref="ApproachSmoothing"/> 以上離れていれば w のまま（ほかの段と主役の位置は元の式と同じ）、
        /// 超えれば上限、その間は1階微分まで連続につなぎます（常に上限以下）。
        /// </summary>
        public static double LimitApproach(double w,double limit){
            double k=ApproachSmoothing,x=w-limit;
            if(x<=-k){return w;}
            double excess=x>=k?x:(x+k)*(x+k)/(4*k);
            return Math.Max(0,w-excess);
        }

        /// <summary>段の中の進み f（0..1）を緩急付きの s（0..1、単調増加）へ。</summary>
        public static double Ease(double f)=>f-Easing/(2*Math.PI)*Math.Sin(2*Math.PI*f);

        public static void Evaluate(CosmicLayout layout,double u,CosmicShotState state){
            int count=CosmicCatalog.Count;
            u=Math.Clamp(u,0,MaxU);
            int i=Math.Min((int)Math.Floor(u),count-2);
            double s=Ease(u-i);
            double d0=FramingDistance(i),d1=FramingDistance(i+1);
            double distance=Math.Exp(CosmicMath.Lerp(Math.Log(d0),Math.Log(d1),s));
            double w=Math.Abs(d1-d0)>0?(distance-d0)/(d1-d0):s;
            double yaw=BaseYawDegrees+LateYawDegrees*CosmicMath.SmoothStep(CosmicCatalog.FirstMapIndex-0.5,MaxU,u);
            Q rotation=Q.Euler((float)PitchDegrees,(float)yaw,0);
            CosmicVector back=CosmicVector.Rotate(rotation,new CosmicVector(0,0,-distance));
            // 注視点 = 主役の中心 + w × (次の中心 − 主役の中心)。差は Logical で引いてから倍精度にします。
            CosmicVector delta=CosmicMath.Difference(layout[i+1].Center,layout[i].Center);
            w=LimitApproach(w,ApproachLimit(delta,back,layout[i+1].VisualRadius+distance*NextClearanceFraction));
            state.U=u;state.Distance=distance;state.Focus=(int)Math.Round(u);
            state.TanHalfFov=Math.Tan(VerticalFovDegrees*Math.PI/360);
            if(distance<LookAtBelow){
                // 位置は Logical の刻みに丸まります。丸めた位置から、丸める前の注視点へ向けます（刻みは距離より十分細かいので、向きは滑らかに変わる）。
                state.CameraPosition=CosmicMath.Offset(layout[i].Center,delta*w+back);
                CosmicVector forward=CosmicMath.Difference(layout[i].Center,state.CameraPosition)+delta*w;
                rotation=Q.LookRotation(forward.Normalized.ToVector3(),UnityEngine.Vector3.up);
            }else{
                L.Vector3 aim=CosmicMath.Offset(layout[i].Center,delta*w);
                state.CameraPosition=CosmicMath.Offset(aim,back);
            }
            state.CameraRotation=rotation;
            // サッカーボールの段から月の段への区間は、月がボールへ近づいて着地する撮り方（CosmicMoonApproach）が標準の撮り方を置き換える。
            CosmicMoonApproach.Apply(layout,u,state);
            ApplyRingHover(layout,u,state);
            state.LogicalNear=LogicalNearAt(layout,state.CameraPosition,u,state.TanHalfFov);
            state.LogicalFar=LogicalFarAt(layout,state.CameraPosition);
            EvaluateWeights(u,state);
            // 入れ子の構造は、カメラがその外へ出てから現れます（中から見た構造が画面を急に覆わないように）。
            for(int k=CosmicCatalog.FirstMapIndex;k<count;k++){
                if(state.Fade[k]<=0){continue;}
                double outside=CosmicMath.Difference(state.CameraPosition,layout[k].Center).Length/layout[k].VisualRadius;
                state.Fade[k]*=(float)CosmicMath.SmoothStep(1.08,1.6,outside);
            }
        }

        /// <summary>
        /// 土星の段の撮り方（2026-10-06 のユーザーの指示「輪が視点のすぐ近くに来る。氷が一瞬で通り過ぎたり、止まって土星が見えないのは避ける。
        /// 土星が見えて輪がやや下」）。環の面は主カメラの水平面を <see cref="RingTiltDegrees"/> だけカメラの側へ傾けた面（CosmicLayout.OrientationOf）で、
        /// 木星から来るカメラは環の面の上側にいます。段の前後（u = k ± <see cref="RingHoverStart"/>）からカメラを環の面の座標（半径・方位・高さ）で
        /// 補間して、土星の段では A 環の上（中心から <see cref="RingHoverRadii"/> × 半径、面から <see cref="RingHoverHeight"/> m。氷の粒の層は厚さ ±6 m）に降ろします。
        /// 高さは対数で補間するので、面に近づくほどゆっくり降り、面を横切りません。視線は土星の中心より <see cref="RingHoverLookUpDegrees"/> 上
        /// （土星が画面の上寄り、環の面が画面の下、足元に氷の粒）。向きは段の前後の通常の向きから球面補間します。
        /// </summary>
        public const double RingApproachElevationDegrees=7,RingDescendEnd=0.60,RingTiltDegrees=20,RingHoverRadii=2.2,RingHoverHeight=12,RingHoverLookUpDegrees=8,RingHoverStart=0.85,RingHoverFull=0.6,RingDescendLow=0.12;

        /// <summary>環の面の向き（物体の Y が環の面の法線）。主カメラの水平面をカメラの側へ <see cref="RingTiltDegrees"/> 傾けた面。</summary>
        public static Q RingOrientation=>Q.Euler((float)PitchDegrees,(float)BaseYawDegrees,0)*Q.Euler(-(float)RingTiltDegrees,0,0);

        /// <summary>土星の段 k の降りる重み（0..1）。u = k ± <see cref="RingHoverFull"/> の間は 1、u = k ± <see cref="RingHoverStart"/> の外は 0、間はなめらかに。</summary>
        public static double RingHoverWeight(int k,double u){
            double d=Math.Abs(u-k);
            if(d>=RingHoverStart){return 0;}
            if(d<=RingHoverFull){return 1;}
            double t=(RingHoverStart-d)/(RingHoverStart-RingHoverFull);
            return t*t*t*(t*(t*6-15)+10);
        }

        /// <summary>土星の段の降りた位置（土星の中心からの差、メートル）と向き。</summary>
        public static void RingHoverPose(int k,out CosmicVector offset,out Q rotation){
            CosmicEntry entry=CosmicCatalog.All[k];
            CosmicVector n=CosmicVector.Rotate(CosmicLayout.OrientationOf(entry),new CosmicVector(0,1,0)).Normalized;
            CosmicVector back=CosmicVector.Rotate(Q.Euler((float)PitchDegrees,(float)BaseYawDegrees,0),new CosmicVector(0,0,-1));
            CosmicVector along=(back-n*CosmicVector.Dot(back,n)).Normalized;
            offset=along*(RingHoverRadii*entry.RadiusMeters)+n*RingHoverHeight;
            double e=RingHoverLookUpDegrees*Math.PI/180;
            CosmicVector forward=(-along)*Math.Cos(e)+n*Math.Sin(e);
            rotation=Q.LookRotation(forward.ToVector3(),n.ToVector3());
        }

        /// <summary>環のある天体の添字（無ければ −1）。</summary>
        public static int RingIndex{get{if(s_RingIndex==-2){s_RingIndex=-1;for(int i=0;i<CosmicCatalog.Count;i++){if(CosmicCatalog.All[i].RingHover){s_RingIndex=i;break;}}}return s_RingIndex;}}
        private static int s_RingIndex=-2;

        private static void ApplyRingHover(CosmicLayout layout,double u,CosmicShotState state){
            int k=RingIndex;
            if(k<0){return;}
            double w=RingHoverWeight(k,u);
            if(w<=0){return;}
            CosmicVector n=CosmicVector.Rotate(CosmicLayout.OrientationOf(CosmicCatalog.All[k]),new CosmicVector(0,1,0)).Normalized;
            CosmicVector g=CosmicMath.Difference(state.CameraPosition,layout[k].Center);
            RingHoverPose(k,out CosmicVector h,out Q hoverRotation);
            double gz=CosmicVector.Dot(g,n),hz=CosmicVector.Dot(h,n);
            CosmicVector gp=g-n*gz,hp=h-n*hz;
            double gr=Math.Max(gp.Length,1),hr=hp.Length;
            CosmicVector ga=gp/gr,ha=hp/hr;
            // 方位は環の面の中で球面補間します。
            double cosine=Math.Clamp(CosmicVector.Dot(ga,ha),-1,1),angle=Math.Acos(cosine);
            CosmicVector a=angle<1e-9?ha:(ga*Math.Sin((1-w)*angle)+ha*Math.Sin(w*angle))/Math.Sin(angle);
            double r=Math.Exp(CosmicMath.Lerp(Math.Log(gr),Math.Log(hr),w));
            // 高さ（2026-10-06 のユーザーの指摘「土星の輪が見えない」。以前は高さだけを先に面へ落としたので、木星から来る途中で土星の中心まで
            // 約 1 億 m 離れたまま面の上 1 km になり、輪を真横から見て線にもならなかった）: 輪を斜め（仰角 RingApproachElevation）から見せたまま
            // 土星へ寄り、環の上の位置（半径 hr）に近づくにつれて、高さを対数で面の上 RingHoverHeight m へ降ろします。
            // 降ろす割合 s は半径の比 r ÷ hr の smoothstep（比 1〜RingDescendRatio）で、面に近いほど変化が遅く、氷の粒が一瞬で通り過ぎません。
            double elevation=Math.Tan(RingApproachElevationDegrees*Math.PI/180);
            double natural=Math.Max(Math.Max(gz,hz),r*elevation);
            double design=Math.Max(r*elevation,hz);
            double blend=CosmicMath.SmoothStep(0,0.3,w);
            double z0=Math.Exp(CosmicMath.Lerp(Math.Log(natural),Math.Log(design),blend));
            // 降りる割合 s は段からの距離 d = |u − k| の smoothstep（d が RingDescendLow〜RingDescendEnd）。環の上の位置の半径（d ≤ RingHoverFull で到着）に着いてから、
            // （環の外から低い仰角で見ると輪は線になって見えなくなる。2026-10-07 の確認で、半径が環の外縁の外のうちに高さを落とすと、u = k − 0.4 で輪も氷も消えた）
            // 対数の高さを面の上 RingHoverHeight m まで、段の前後の約 0.48（約 3 秒）でなめらかに降ろします（それまでは仰角 7° のまま輪を斜めから見せる）。
            // 高さの変化は u の 0.01 あたり最大 1.9 倍（面から 200 m 以内は 1.6 倍以内）。s を 2 乗するので、面に近づくほど高さの変化がゆっくりになります。
            double d=Math.Abs(u-k);
            double s=CosmicMath.SmoothStep(RingDescendLow,RingDescendEnd,d);
            s*=s;
            double z=Math.Exp(CosmicMath.Lerp(Math.Log(hz),Math.Log(Math.Max(z0,hz)),s));
            state.CameraPosition=CosmicMath.Offset(layout[k].Center,a.Normalized*r+n*z);
            state.CameraRotation=Q.Slerp(state.CameraRotation,hoverRotation,(float)w);
        }

        /// <summary>表示の重み・発光の倍率・露出・入れ子の重み。</summary>
        public static void EvaluateWeights(double u,CosmicShotState state){
            int count=CosmicCatalog.Count;
            int firstMap=CosmicCatalog.FirstMapIndex,anchor=CosmicCatalog.AnchorIndex;
            // 並びの最後（最大の電波銀河）から入れ子の最初へ移る区間で、並びを消して構造を出します。天の川は両方に属します。
            double handover=firstMap-1;
            float map=(float)CosmicMath.SmoothStep(handover+0.2,handover+0.75,u);
            state.MapWeight=map;
            for(int k=0;k<count;k++){
                CosmicEntry entry=CosmicCatalog.All[k];
                float fade;
                if(k==anchor){fade=1;}
                else if(entry.IsRowLike){fade=1-map;}
                // 入れ子の構造は、カメラが近づく直前の区間で1つずつ現れます（カメラを内側に含む大きな構造が先に画面を覆わないように）。
                else{fade=(float)CosmicMath.SmoothStep(Math.Max(handover,k-1)+0.35,Math.Max(handover,k-1)+0.95,u);}
                state.Fade[k]=fade;
                float emission=1;
                if(entry.IsStar){
                    // 自分より大きい恒星が主役になる区間で、自分の発光を抑えます（大きさの比較を見やすくする演出）。
                    int next=NextStar(k);
                    if(next>=0){emission=(float)CosmicMath.Lerp(1,ComparedStarEmission,CosmicMath.SmoothStep(next-0.8,next,u));}
                }
                state.Emission[k]=emission;
            }
            state.ExposureEv=(float)ExposureAt(u);
        }

        private static int NextStar(int index){
            for(int k=index+1;k<CosmicCatalog.Count;k++){if(CosmicCatalog.All[k].IsStar){return k;}}
            return -1;
        }

        /// <summary>段ごとの露出の目安（EV）を u で補間します。描画の明るさはシェーダー側で種類ごとに正規化してあり、ここは微調整だけです。</summary>
        public static double ExposureAt(double u){
            int i=Math.Clamp((int)Math.Floor(u),0,CosmicCatalog.Count-1);
            int j=Math.Min(i+1,CosmicCatalog.Count-1);
            return CosmicMath.Lerp(ExposureOf(CosmicCatalog.All[i]),ExposureOf(CosmicCatalog.All[j]),CosmicMath.SmoothStep(0,1,u-i));
        }

        public static double ExposureOf(CosmicEntry entry){
            switch(entry.Kind){
                case CosmicKind.Rocky:case CosmicKind.Everyday:case CosmicKind.Micro:return 0.2;
                case CosmicKind.GasGiant:return 0.1;
                case CosmicKind.Star:return -0.5;
                case CosmicKind.BlackHole:case CosmicKind.NeutronStar:return -0.3;
                case CosmicKind.Nebula:return 0.2;
                case CosmicKind.Cluster:return 0.3;
                case CosmicKind.Galaxy:case CosmicKind.RadioGalaxy:return 0.9;
                default:return 0.9;
            }
        }
    }
}
