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
        /// <summary>注視点からカメラまでの実際の距離（メートル）。小さすぎる距離（<see cref="CosmicShot.MinCameraDistance"/> 未満）は、カメラを後ろへ離して画角を絞る
        /// （望遠）ので、<see cref="Distance"/>（その画面の大きさを望遠なしで得る距離）より大きくなります。</summary>
        public double CameraDistance;
        /// <summary>描画するカメラの縦の画角の tan(半角)。望遠のとき <see cref="CosmicShot.VerticalFovDegrees"/> の画角より小さくなります。</summary>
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
        /// <summary>論理 near を、カメラから最も近い物の面までの距離の何割にするか。残りが余裕で、移動の途中でも near の平面が物の面に食い込みません。</summary>
        public const double NearClearanceFraction=0.75;
        /// <summary>論理 near の下限（メートル）。Logical の分解能（2^-32 m = 0.23 nm）の数倍。</summary>
        public const double MinLogicalNear=1e-9;
        /// <summary>
        /// 注視点からカメラまでの距離の下限（メートル）= Logical の分解能 2^-32 m の 64 倍（約 15 nm）。カメラの位置は 2^-32 m の格子にしか置けず、
        /// 丸めの誤差（最大で格子 1 個ぶん）がシリコン原子や C60（格子の 1〜3 個ぶん）の大きさに当たります。そこで、これより近く見る段は
        /// カメラをこの距離まで離し、画角の tan を同じ比で絞って（望遠）、画面に写る大きさと構図を保ちます。
        /// </summary>
        public const double MinCameraDistance=64.0/4294967296.0;
        /// <summary>カメラ距離がこれ未満のとき、格子に丸めたカメラの位置から、丸める前の注視点へカメラを向け直します（メートル）。</summary>
        public const double LookAtBelow=1e-6;

        public static double MaxU=>CosmicCatalog.Count-1;

        /// <summary>
        /// 望遠のときの縦の画角の tan(半角)。カメラを telephoto 倍に離しても、枠取りで収めた球（距離 d、画面の高さの <see cref="FillFraction"/>）の輪郭が
        /// 同じ大きさで写るようにします（近い球の輪郭は距離 d で asin(r/d) の角度を張るので、単純に tan を 1/telephoto にすると小さくなります）。
        /// telephoto = 1 では望遠なしの画角。
        /// </summary>
        public static double TelephotoTanHalfFov(double telephoto){
            double tanFull=Math.Tan(VerticalFovDegrees*Math.PI/360);
            if(!(telephoto>1)){return tanFull;}
            double sinFraming=Math.Sin(Math.Atan(FillFraction*tanFull));
            return Math.Tan(Math.Asin(sinFraming/telephoto))/FillFraction;
        }

        /// <summary>
        /// カメラの位置での論理 near（メートル）。近くの物（再生位置 u の前後の比較の並び）の面（球は見た目の半径、ダイは箱）までの距離の <see cref="NearClearanceFraction"/> 倍を
        /// <see cref="MinLogicalNear"/> 〜 <see cref="DefaultLogicalNear"/> に収めます。小さい物は、near の平面を面の手前へ寄せないと
        /// （M = 10 のままだと near が面より遠くなり）手前が切れるので、論理 near を物の大きさに合わせて小さくします。
        /// 大きい物（面まで 4 cm 以上）では上限のままで、見た目は変わりません。
        /// </summary>
        public static double LogicalNearAt(CosmicLayout layout,L.Vector3 camera,double u){
            int count=CosmicCatalog.Count;
            int center=(int)Math.Round(u);
            double surface=double.PositiveInfinity;
            for(int k=Math.Max(0,center-1);k<=Math.Min(count-1,center+2);k++){
                CosmicEntry entry=CosmicCatalog.All[k];
                if(entry.Phase!=CosmicPhase.Row){continue;}
                surface=Math.Min(surface,entry.SurfaceDistance(CosmicMath.Difference(camera,layout[k].Center),layout[k].Rotation));
            }
            return Math.Clamp(NearClearanceFraction*surface,MinLogicalNear,DefaultLogicalNear);
        }

        /// <summary>枠取りの半径。ブラックホールは円盤の見た目の 0.7 倍、恒星は外層大気の一部まで含めます。
        /// ブラックホールは 0.5〜0.6 倍だと、主役を主画面の上下いっぱい（FillFraction 0.9）にしたとき、ずっと小さい前の段から近づく途中で
        /// カメラが見た目の半径（10 Rs）の 1.05 倍の内側をかすめたため 0.7 倍にしています。</summary>
        public static double FrameRadius(CosmicEntry entry){
            if(entry.Kind==CosmicKind.BlackHole){return entry.RadiusMeters*entry.Extent*0.7;}
            if(entry.BoxHalf.HasValue){
                // 箱の形は、姿勢で傾けた箱の高さ（Y）の半分まで収める（傾けた箱の角が球の外へ出て、画面の上下から切れないように）。
                UnityEngine.Matrix4x4 m=UnityEngine.Matrix4x4.Rotate(CosmicLayout.OrientationOf(entry));
                CosmicVector half=entry.BoxHalf.Value*entry.RadiusMeters;
                return Math.Max(entry.RadiusMeters,Math.Abs(m.m10)*half.X+Math.Abs(m.m11)*half.Y+Math.Abs(m.m12)*half.Z);
            }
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
        /// 次の物が箱の形（トランジスター、SRAM、チップの断面、集積回路のダイ）のとき、注視点を寄せる進み w を遅らせます。
        /// 箱は厚みがあり、次の物が前の物よりずっと大きいと、前の段のカメラの距離は箱の厚みより短く、注視点が箱の幅の中へ入ったとき
        /// カメラが箱の中（厚みの範囲）に入ってしまいます。カメラが箱の手前の面の外（厚みを視線方向へ投影した長さを、後ろへの向きの成分と余裕を引いた比で割った距離）
        /// へ下がるまで注視点を寄せず、それから最後の段の距離へ向けて 0 から 1 へ進めます（連続で、段の終わりで w = 1）。
        /// </summary>
        public static double DelayApproachForBox(CosmicEntry next,Q nextRotation,double backZ,double cameraDistance,double finalCameraDistance,double w){
            if(!next.BoxHalf.HasValue){return w;}
            UnityEngine.Matrix4x4 m=UnityEngine.Matrix4x4.Rotate(nextRotation);
            CosmicVector half=next.BoxHalf.Value*next.RadiusMeters;
            // 視線方向（カメラの z）に投影した箱の半分の厚み。
            double extent=Math.Abs(m.m20)*half.X+Math.Abs(m.m21)*half.Y+Math.Abs(m.m22)*half.Z;
            double need=extent/Math.Max(backZ-NextClearanceFraction,0.2);
            if(!(need>0)||need>=finalCameraDistance){return w;}
            return Math.Min(w,Math.Max(0,(cameraDistance-need)/(finalCameraDistance-need)));
        }

        /// <summary>
        /// 次の物が箱の形（集積回路のダイ）のとき、カメラが箱の面から clearance 以内に入らないよう、箱の面の外向きへ押し出します。
        /// 球の判定（<see cref="ApproachLimit"/>）は四角形の角と側面が球の外へ出るのを見ないので、側面すれすれを通らないよう、箱までの距離で調べます。
        /// 位置の関数として連続（clearance 以上離れていれば動かさず、近ければ面から clearance の所へ寄せる）なので、軌道が飛びません。
        /// 箱の中にいる（距離 0）ときは動かしません。
        /// </summary>
        public static L.Vector3 PushOutOfBox(CosmicEntry entry,Q rotation,L.Vector3 center,L.Vector3 camera,double clearance){
            if(!entry.BoxHalf.HasValue){return camera;}
            CosmicVector local=CosmicVector.Rotate(Q.Inverse(rotation),CosmicMath.Difference(camera,center));
            CosmicVector half=entry.BoxHalf.Value*entry.RadiusMeters;
            var nearest=new CosmicVector(Math.Clamp(local.X,-half.X,half.X),Math.Clamp(local.Y,-half.Y,half.Y),Math.Clamp(local.Z,-half.Z,half.Z));
            CosmicVector away=local-nearest;
            double distance=away.Length;
            if(!(distance>0)||distance>=clearance){return camera;}
            return CosmicMath.Offset(center,CosmicVector.Rotate(rotation,nearest+away*(clearance/distance)));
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
            // 近すぎる距離は望遠: カメラを MinCameraDistance まで離し、画角を同じ比で絞ります（画面の大きさと構図は変わりません）。
            double telephoto=Math.Max(1.0,MinCameraDistance/distance);
            double cameraDistance=distance*telephoto;
            w=DelayApproachForBox(CosmicCatalog.All[i+1],layout[i+1].Rotation,Math.Abs(back.Z)/distance,cameraDistance,Math.Max(d1,MinCameraDistance),w);
            state.U=u;state.Distance=distance;state.CameraDistance=cameraDistance;state.Focus=(int)Math.Round(u);
            state.TanHalfFov=TelephotoTanHalfFov(telephoto);
            double clearance=distance*NextClearanceFraction;
            if(cameraDistance<LookAtBelow){
                // 位置は 2^-32 m の格子に丸まります。画角に比べて丸めの誤差が無視できない距離なので、丸めた位置から、丸める前の注視点へ向けます。
                state.CameraPosition=CosmicMath.Offset(layout[i].Center,delta*w+back*telephoto);
                state.CameraPosition=PushOutOfBox(CosmicCatalog.All[i+1],layout[i+1].Rotation,layout[i+1].Center,state.CameraPosition,clearance);
                CosmicVector forward=CosmicMath.Difference(layout[i].Center,state.CameraPosition)+delta*w;
                rotation=Q.LookRotation(forward.Normalized.ToVector3(),UnityEngine.Vector3.up);
            }else{
                L.Vector3 aim=CosmicMath.Offset(layout[i].Center,delta*w);
                state.CameraPosition=CosmicMath.Offset(aim,back);
                state.CameraPosition=PushOutOfBox(CosmicCatalog.All[i+1],layout[i+1].Rotation,layout[i+1].Center,state.CameraPosition,clearance);
            }
            state.CameraRotation=rotation;
            state.LogicalNear=LogicalNearAt(layout,state.CameraPosition,u);
            EvaluateWeights(u,state);
            // 入れ子の構造は、カメラがその外へ出てから現れます（中から見た構造が画面を急に覆わないように）。
            for(int k=CosmicCatalog.FirstMapIndex;k<count;k++){
                if(state.Fade[k]<=0){continue;}
                double outside=CosmicMath.Difference(state.CameraPosition,layout[k].Center).Length/layout[k].VisualRadius;
                state.Fade[k]*=(float)CosmicMath.SmoothStep(1.08,1.6,outside);
            }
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
                else if(entry.Phase==CosmicPhase.Row){fade=1-map;}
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
                case CosmicKind.BlackHole:return -0.3;
                case CosmicKind.Nebula:return 0.2;
                case CosmicKind.Cluster:return 0.3;
                case CosmicKind.Galaxy:case CosmicKind.RadioGalaxy:return 0.9;
                default:return 0.9;
            }
        }
    }
}
