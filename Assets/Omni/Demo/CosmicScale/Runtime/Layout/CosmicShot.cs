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
        /// <summary>ブラックホールの降着円盤を粒子（近距離、CosmicAccretionParticles）で描く重み（0 = 光線追跡の円盤、1 = 粒子）。</summary>
        public float[] DiskNear;
        public CosmicShotState(int count){this.Fade=new float[count];this.Emission=new float[count];this.DiskNear=new float[count];}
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
        /// <summary>粒子と光線追跡の円盤を切り替える、円盤の外縁の見かけの半径（画面の高さ 1080 の画素）。</summary>
        public const double DiskNearPixelsLow=150,DiskNearPixelsHigh=280;
        /// <summary>切り替えの判定に使う円盤の外縁（Rs）。</summary>
        public const double DiskOuterRadiusRs=8.5;
        public const double BaseYawDegrees=7,LateYawDegrees=16,PitchDegrees=7;
        /// <summary>カメラと次の天体の見た目の表面の間に保つ距離（注視点までの距離に対する比）。</summary>
        public const double NextClearanceFraction=0.1;
        /// <summary>注視点を次の天体へ寄せる割合を上限で抑えるときの、滑らかにする幅（割合の単位）。</summary>
        public const double ApproachSmoothing=0.03;
        /// <summary>小さい恒星の発光を抑えるときの倍率（物理則ではなく比較の演出）。</summary>
        public const float ComparedStarEmission=0.5f;

        public static double MaxU=>CosmicCatalog.Count-1;

        /// <summary>枠取りの半径。ブラックホールは円盤の見た目の 0.7 倍、恒星は外層大気の一部まで含めます。
        /// ブラックホールは 0.5〜0.6 倍だと、主役を主画面の上下いっぱい（FillFraction 0.9）にしたとき、ずっと小さい前の段から近づく途中で
        /// カメラが見た目の半径（10 Rs）の 1.05 倍の内側をかすめたため 0.7 倍にしています。</summary>
        public static double FrameRadius(CosmicEntry entry){
            if(entry.Kind==CosmicKind.BlackHole){return entry.RadiusMeters*entry.Extent*0.7;}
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
            L.Vector3 aim=CosmicMath.Offset(layout[i].Center,delta*w);
            state.U=u;state.Distance=distance;state.Focus=(int)Math.Round(u);
            state.CameraPosition=CosmicMath.Offset(aim,back);
            state.CameraRotation=rotation;
            EvaluateWeights(u,state);
            // 入れ子の構造は、カメラがその外へ出てから現れます（中から見た構造が画面を急に覆わないように）。
            for(int k=CosmicCatalog.FirstMapIndex;k<count;k++){
                if(state.Fade[k]<=0){continue;}
                double outside=CosmicMath.Difference(state.CameraPosition,layout[k].Center).Length/layout[k].VisualRadius;
                state.Fade[k]*=(float)CosmicMath.SmoothStep(1.08,1.6,outside);
            }
            // 降着円盤: 画面の高さ 1080 で円盤の外縁が DiskNearPixels より大きく見える間は粒子で、小さくなったら光線追跡で描きます。
            double tanHalf=Math.Tan(VerticalFovDegrees*Math.PI/360.0);
            for(int k=0;k<count;k++){
                CosmicEntry entry=CosmicCatalog.All[k];
                if(entry.Kind!=CosmicKind.BlackHole){state.DiskNear[k]=0;continue;}
                double range=Math.Max(CosmicMath.Difference(state.CameraPosition,layout[k].Center).Length,1e-30);
                double pixels=entry.RadiusMeters*DiskOuterRadiusRs/range/tanHalf*540.0;
                state.DiskNear[k]=(float)CosmicMath.SmoothStep(DiskNearPixelsLow,DiskNearPixelsHigh,pixels);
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
                case CosmicKind.Rocky:case CosmicKind.Everyday:return 0.2;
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
