using System;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>1段分の配置（Logical の中心、半径、見た目の半径、姿勢）。</summary>
    public readonly struct CosmicPlacement{
        public readonly L.Vector3 Center;
        public readonly double Radius,VisualRadius;
        public readonly Q Rotation;
        public CosmicPlacement(L.Vector3 center,double radius,double visualRadius,Q rotation){this.Center=center;this.Radius=radius;this.VisualRadius=visualRadius;this.Rotation=rotation;}
    }

    /// <summary>
    /// 梯子の配置（純関数）。Logical の原点は天の川銀河の中心です。
    /// 比較の並び（Row）: 中心（ピボット）を横一直線（Y = 0、天の川の中心の高さ）に揃え（2026-10-04 のユーザーの判断。下端を揃えると大きい天体ほど
    /// 中心が上がり、カメラの注視点が斜めに動いていた）、左（−X）から小さい順に、縁と縁の間に小さい方の天体に比例した隙間を空けて並べます（<see cref="Spacing"/>）。
    /// 平面 Z=0 に並ぶので、カメラ（−Z 側）から見て互いに重なりません。中心の間隔は倍精度で求め、Logical で順に足します
    /// （各段の差は自分の大きさ程度なので倍精度で十分、絶対位置は Logical の固定小数点で誤差なく積み上がります）。
    /// 入れ子（Map）: 赤経・赤緯・距離を、おとめ座銀河団とグレートアトラクターの方向が画面の面（XY）に来る座標系へ回して置きます。
    /// </summary>
    public sealed class CosmicLayout{
        /// <summary>
        /// 隣どうしの縁と縁の隙間 = 小さい方の間隔の半径 × この値。隙間を両方の半径の和に比例させると、ずっと大きい次の天体
        /// （ブラックホールのレンズの球など）との隙間も大きくなり、主役の段で次の天体が画面の外に出ていたため、小さい方に合わせます
        /// （2026-10-04 のユーザーの判断。同じ大きさどうしでは以前の「和の 1.15 倍」と同じ間隔）。
        /// </summary>
        public const double GapFactor=0.3;
        /// <summary>ブラックホールのレンズの境界の球の、見た目の半径（Extent Rs。光子リング型は 10 Rs、クエーサー型は円盤の外縁 50 Rs）に対する倍率
        /// （CosmicBlackHole の境界の球）。</summary>
        public const double BlackHoleLensScale=1.5;

        /// <summary>
        /// 並びのクエーサー型（降着円盤のあるブラックホール）のレンズの境界の球と、厳密に曲げる範囲の、見た目の半径（円盤の外縁 50 Rs）に対する倍率
        /// （2026-10-06 のユーザーの判断 A「物理に近づける」。150 Rs と 75 Rs）。1.5 倍（75 Rs）の球はカメラ（中心から約 90 Rs）より小さく、
        /// 6 Rs から外で曲がりを弱めていたので、円盤の外の星のずれが物理の約 2 割しかなかった。CosmicScale の梯子だけで、
        /// CosmicEvents が CosmicScaleLooks.For から作る OJ 287 などは 1.5 倍のまま（<see cref="BlackHoleLensScale"/>）。
        /// </summary>
        public const double WideLensScale=3.0,WideLensCoreScale=1.5;

        /// <summary>梯子でレンズを広げる天体か（クエーサー型: 降着円盤のあるブラックホール）。</summary>
        public static bool HasWideLens(CosmicEntry entry)=>entry.Kind==CosmicKind.BlackHole&&entry.HasBrightDisk;

        /// <summary>梯子のレンズの境界の球の、見た目の半径に対する倍率（Scene の物体の大きさと材質の _CosmicP0.x）。</summary>
        public static double LensScale(CosmicEntry entry)=>HasWideLens(entry)?WideLensScale:BlackHoleLensScale;

        /// <summary>
        /// レンズを持つ天体（ブラックホールと中性子星）の描画の順位（renderQueue − 2950）。直径の大きいものから先に描きます。
        /// 広げたレンズが、先に描いた天体のレンズの範囲で星空を置き換えないための添字（<see cref="CosmicScaleDirector.LensNeighbors"/>）。
        /// レンズの無い天体は −1。カタログは変わらないので一度だけ求めます（毎フレーム呼ぶため）。
        /// </summary>
        public static int LensDrawRank(CosmicEntry entry){
            if(s_LensRanks==null){
                var ranks=new int[CosmicCatalog.Count];
                for(int i=0;i<ranks.Length;i++){
                    CosmicEntry e=CosmicCatalog.All[i];
                    ranks[i]=-1;
                    if(!e.Lensing){continue;}
                    double diameter=e.DiameterMeters;
                    int rank=0;
                    for(int j=0;j<ranks.Length;j++){if(CosmicCatalog.All[j].Lensing&&CosmicCatalog.All[j].DiameterMeters>diameter){rank++;}}
                    ranks[i]=rank;
                }
                s_LensRanks=ranks;
            }
            int index=CosmicCatalog.IndexOf(entry.Id);
            return index>=0?s_LensRanks[index]:-1;
        }
        private static int[] s_LensRanks;

        /// <summary>
        /// 並べる間隔に使う半径。ブラックホールは見た目の半径の <see cref="BlackHoleLensScale"/> 倍にします
        /// （中心を横一直線に並べると、大きいブラックホールのレンズの球が隣の小さいブラックホールに重なり、その空を曲げた星空で塗っていたため）。
        /// 並びのクエーサー型のレンズの球（<see cref="WideLensScale"/> 倍）はこれより大きく隣にかかるので、先に描いた天体のレンズが曲げる光線では
        /// 星空を置き換えません（CosmicBlackHoleShading.hlsl の CosmicLensGuardScale）。
        /// </summary>
        public static double SpacingRadius(CosmicEntry entry)=>entry.VisualRadiusMeters*(entry.Lensing?BlackHoleLensScale:1.0);

        /// <summary>並びで隣り合う2つの中心の間隔 = 間隔の半径の和 + 小さい方の間隔の半径 × <see cref="GapFactor"/>。</summary>
        public static double Spacing(CosmicEntry a,CosmicEntry b){
            double ra=SpacingRadius(a),rb=SpacingRadius(b);
            return ra+rb+GapFactor*Math.Min(ra,rb);
        }
        /// <summary>
        /// 2 つ先の天体を、主画面の外に置くための余裕（度）。主画面の横の半角（縦の画角 50°・縦横比 <see cref="CosmicShot.MaxMainAspect"/> で約 59°）と、
        /// カメラのヨー（<see cref="CosmicShot.BaseYawDegrees"/>、視線が右へ向く）の外側へ、さらにこの角だけ離します。
        /// </summary>
        public const double HiddenMarginDegrees=4;

        /// <summary>
        /// 段 a（枠取りの距離 framingDistance）のカメラの主画面に、天体 b（見た目の半径 radius の球）が入らない最小の距離 X（a の中心から b の中心まで、並びの方向）。
        /// カメラは a の中心から視線の反対へ framingDistance だけ下がり、並びの平面（Z = 0）を横から見ます。球の画面に最も近い縁の視線との角
        /// （中心の方向の角 − 球の見かけの半径）が、主画面の横の半角 + ヨー + <see cref="HiddenMarginDegrees"/> 以上になる X です
        /// （2026-10-06 のユーザーの指示: 2 つ以上先の天体は、離れた位置に置いて見えなくする）。
        /// b の平面上の縁を画面の外に出すだけでは足りません。大きい球は、平面の奥側が画面に入るためです（中心の角が 90° に近づき、見かけの半径が約 24° 以下になる X）。
        /// </summary>
        public static double HiddenDistance(double radius,double framingDistance){
            double halfFov=Math.Atan(Math.Tan(CosmicShot.VerticalFovDegrees*Math.PI/360)*CosmicShot.MaxMainAspect);
            double limit=halfFov+(CosmicShot.BaseYawDegrees+HiddenMarginDegrees)*Math.PI/180;
            double Edge(double x){
                double distance=Math.Sqrt(x*x+framingDistance*framingDistance);
                return Math.Atan2(x,framingDistance)-Math.Asin(Math.Min(1.0,radius/distance));
            }
            double low=0,high=Math.Max(radius,framingDistance);
            while(Edge(high)<limit){high*=2;}
            for(int i=0;i<80;i++){
                double mid=0.5*(low+high);
                if(Edge(mid)<limit){low=mid;}else{high=mid;}
            }
            return high;
        }

        /// <summary>電波パルサー（降着円盤の無い中性子星）のビームの長さ（星の半径の倍数、片側）。CosmicScaleLooks.PulsarBeamLengthRadii と同じ値（テストで固定）。</summary>
        public const double PulsarBeamLengthRadii=40;

        /// <summary>
        /// 並びの天体の、画面から隠すときの球の半径。レンズのある天体は、レンズの境界の球（星空を曲げる範囲）まで、
        /// 電波パルサーはビームの先（星の半径の <see cref="PulsarBeamLengthRadii"/> 倍）まで、画面に入れないようにします
        /// （ビームは細長いので、球の外へ長く伸びて、ずっと小さい段の主画面を横切った）。
        /// </summary>
        public static double HiddenRadius(CosmicEntry entry){
            double radius=entry.VisualRadiusMeters*(entry.Lensing?LensScale(entry):1.0);
            if(entry.Kind==CosmicKind.NeutronStar&&!entry.HasBrightDisk){radius=Math.Max(radius,entry.RadiusMeters*PulsarBeamLengthRadii);}
            return radius;
        }

        /// <summary>月が近づき始める位置までの、着地の位置（<see cref="CosmicMoonApproach"/>）からの距離（m、+X 方向）。月はこの位置では 2 つ前の段のカメラの主画面の外にある。</summary>
        public double MoonFarDistance{get;private set;}
        private readonly CosmicPlacement[] m_Placements;
        private readonly L.Vector3[] m_Markers;
        public static CosmicLayout Default=>s_Default??=new CosmicLayout();
        private static CosmicLayout s_Default;

        public CosmicLayout(){
            int count=CosmicCatalog.Count;
            this.m_Placements=new CosmicPlacement[count];
            var x=new L.Scalar[count];
            int anchor=CosmicCatalog.AnchorIndex;
            if(anchor<0){throw new InvalidOperationException("天の川（原点）が梯子にありません。");}
            // 比較の並び: X を左から積み上げ、天の川の X を後で引いて原点に合わせます。
            // 2 つ先の天体は、2 つ前の段のカメラの主画面の外に置きます（HiddenDistance）。1 つ前の段へ進むと、右端から入ってきます。
            // 2 つ前の段が入れ子（陽子・鉄原子核）のときのカメラは、それを内側に含む並びの天体（鉄原子）の中心にいます。
            // その段の中のカメラが同じ天体の中なら（その天体自身が b を含む）、隠しません。
            L.Scalar cursor=L.Scalar.Zero;int previous=-1;
            for(int i=0;i<count;i++){
                CosmicEntry entry=CosmicCatalog.All[i];
                if(entry.Phase!=CosmicPhase.Row){continue;}
                if(previous>=0){
                    double step=Spacing(CosmicCatalog.All[previous],entry);
                    int stage=i-2;
                    int owner=stage;
                    while(owner>=0&&owner<i&&CosmicCatalog.All[owner].Phase==CosmicPhase.Nested){owner++;}
                    if(stage>=0&&owner<i&&CosmicCatalog.All[owner].Phase==CosmicPhase.Row){
                        double hidden=HiddenDistance(HiddenRadius(entry),CosmicShot.FramingDistance(stage));
                        L.Scalar.TrySubtract(cursor,x[owner],out L.Scalar difference);
                        double offset=CosmicMath.Read(difference);
                        step=Math.Max(step,hidden-offset);
                    }
                    step=CosmicMath.CeilToResolution(step);
                    if(!L.Scalar.TryAdd(cursor,CosmicMath.Number(step),out cursor)){throw new ArithmeticException("並びの位置が範囲外です。");}
                }
                if(entry.Id=="Moon"&&previous>=0&&CosmicCatalog.All[previous].Id=="SoccerBall"){
                    // 月は着地の位置に置く（サッカーボールに月面がちょうど触れる位置。地形を解く前の見積もり。実際の位置は CosmicMoonApproach が足す差で変わる）。
                    // 上で求めた「2 つ先は隠す」の位置は、月が近づき始める遠い位置（MoonFarDistance）。以降の天体はこの着地の位置から積み上げる。
                    L.Scalar farX=cursor;
                    if(!L.Scalar.TryAdd(x[previous],CosmicMath.Number(-CosmicMoonApproach.DefaultLanding().Soccer.X),out cursor)){throw new ArithmeticException("並びの位置が範囲外です。");}
                    if(!L.Scalar.TrySubtract(farX,cursor,out L.Scalar farDistance)){throw new ArithmeticException("並びの位置が範囲外です。");}
                    this.MoonFarDistance=CosmicMath.Read(farDistance);
                }
                x[i]=cursor;previous=i;
            }
            L.Scalar anchorX=x[anchor];
            CosmicVector[] basis=MapBasis();
            for(int i=0;i<count;i++){
                CosmicEntry entry=CosmicCatalog.All[i];
                double radius=entry.RadiusMeters;
                L.Vector3 center;
                if(entry.Phase==CosmicPhase.Nested){continue;}
                if(entry.Phase==CosmicPhase.Row){
                    if(!L.Scalar.TrySubtract(x[i],anchorX,out L.Scalar cx)){throw new ArithmeticException("並びの位置が範囲外です。");}
                    // 中心を横一直線に揃える（天の川の中心 = 原点の高さ）。
                    center=new L.Vector3(cx,L.Scalar.Zero,L.Scalar.Zero);
                }else{
                    center=CosmicMath.Vector(MapPosition(entry.RaHours,entry.DecDegrees,entry.DistanceLightYears,basis));
                }
                this.m_Placements[i]=new CosmicPlacement(center,radius,entry.VisualRadiusMeters,OrientationOf(entry));
            }
            // 入れ子の段は、次の段の物の内側に置きます（陽子 ⊂ 原子核 ⊂ 原子）。後ろから順に決めます。
            for(int i=count-2;i>=0;i--){
                CosmicEntry entry=CosmicCatalog.All[i];
                if(entry.Phase!=CosmicPhase.Nested){continue;}
                L.Vector3 center=CosmicMath.Offset(this.m_Placements[i+1].Center,NestedOffset(entry));
                this.m_Placements[i]=new CosmicPlacement(center,entry.RadiusMeters,entry.VisualRadiusMeters,OrientationOf(entry));
            }
            this.m_Markers=new L.Vector3[CosmicMapMarker.All.Length];
            for(int i=0;i<this.m_Markers.Length;i++){
                CosmicMapMarker marker=CosmicMapMarker.All[i];
                this.m_Markers[i]=CosmicMath.Vector(MapPosition(marker.RaHours,marker.DecDegrees,marker.DistanceLightYears,basis));
            }
        }

        /// <summary>入れ子の段の、次の段の物の中心からの差（メートル）。陽子は原子核の模型の中の陽子の段の位置、原子核は原子の中心。</summary>
        public static CosmicVector NestedOffset(CosmicEntry entry){
            return entry.Id=="Proton"?CosmicNucleusModel.StageProtonOffset(OrientationOf(CosmicCatalog.Find("FeNucleus"))):new CosmicVector(0,0,0);
        }

        public CosmicPlacement this[int index]=>this.m_Placements[index];
        public int Count=>this.m_Placements.Length;
        public L.Vector3 Marker(int index)=>this.m_Markers[index];

        /// <summary>
        /// 天体ごとの姿勢（見せ方として決めた傾き）。惑星は自転軸の傾き、ブラックホールは円盤の見え方、銀河は円盤の傾き。
        /// 自転や流れは姿勢を毎フレーム書き換えず、シェーダーが時間で描きます（Logical の書き込みは静止）。
        /// </summary>
        public static Q OrientationOf(CosmicEntry entry){
            switch(entry.Id){
                // 原子の殻は少し傾け、ヘモグロビンは 4 本の鎖が見える向き、赤血球はくぼみが見えるよう上から見下ろす向きにします。
                case "FeAtom":return Q.Euler(-15,-10,0);
                // ヘモグロビン: 4 本の鎖（正四面体の頂点の向き）の 4 回回反軸（物体の Z）を主カメラの視線（ピッチ 7°・ヨー 7°）に
                // 5° ほど傾けて合わせ、4 本が四角形の 4 隅に並んで見えるようにします（以前の (-20, 30, 0) は 1 本が奥に隠れた。2026-10-06 のユーザーの指摘）。
                case "Hemoglobin":return Q.Euler(12,12,0);
                case "RedBloodCell":return Q.Euler(-40,-20,0);
                case "Earth":return Q.Euler(0,0,23.44f);
                // 海王星: 自転軸の傾き 28.3°（実際の値）に、環が開いて見えるようカメラの側へ 18° 傾ける（見せ方の演出。真横から見ると環が線になる）。
                case "Neptune":return Q.Euler(-18f,0,28.3f);
                case "Jupiter":return Q.Euler(0,0,3.1f);
                // 土星: 環の面（物体の Y が法線）を主カメラの水平面からカメラの側へ傾けた向き（CosmicShot.RingOrientation）。
                case "Saturn":return CosmicShot.RingOrientation;
                case "Sun":return Q.Euler(0,0,7.25f);
                // 中性子星: 自転軸（物体の Y）。PSR J0740+6620 は自転軸をカメラ（並びの −Z 側）の方へ 56° 傾け、磁軸のビームが回るたびに視線を横切る向き
                // （磁軸の傾きは主役のカメラの向きから決める。CosmicScaleLooks）。梯子の外のデータで、CosmicEvents が使います。
                case "PSRJ0740":return Q.Euler(-56,0,0);
                // ブラックホール: 円盤（物体の XZ 面）をほぼ真横から（重力レンズで円盤の裏側が上下に見える角度）。
                case "SgrA":return Q.Euler(-58,0,0);
                case "M87":return Q.Euler(-73,0,0);
                case "CygnusA":return Q.Euler(-14,0,8);
                case "OJ287":return Q.Euler(-10,0,-6);
                case "TON618":return Q.Euler(-9,0,4);
                case "MilkyWay":return Q.Euler(-55,0,12);
                // 円盤の天の川側（左）が奥へ下がる向きに傾けます。逆向き（Z まわり −20°）だと左側がカメラ側へせり出し、天の川の段では
                // その手前の部分がカメラの後ろに回り、画面の右に何も写らなかったため（2026-10-04）。
                case "Malin1":return Q.Euler(-62,0,20);
                case "LMC":return Q.Euler(-35,0,10);
                case "Barnard":return Q.Euler(-20,0,40);
                case "IC1101":return Q.Euler(0,0,35);
                case "Alcyoneus":return Q.Euler(0,0,-28);
                case "Ring":return Q.Euler(-80,0,0);
                case "Helix":return Q.Euler(-70,0,15);
                case "CatsEye":return Q.Euler(-20,0,25);
                default:return Q.identity;
            }
        }

        /// <summary>
        /// 入れ子の座標系の基底（赤道座標の単位ベクトルを Logical の XYZ へ写す行）。X = おとめ座銀河団の方向、
        /// Z = おとめ座銀河団とグレートアトラクター（じょうぎ座銀河団）の方向が張る面の法線。両者が画面の面に並びます。
        /// </summary>
        public static CosmicVector[] MapBasis(){
            CosmicVector virgo=Equatorial(12.45,12.72),norma=Equatorial(16.25,-60.9);
            CosmicVector e1=virgo.Normalized;
            CosmicVector e3=CosmicVector.Cross(virgo,norma).Normalized;
            CosmicVector e2=CosmicVector.Cross(e3,e1).Normalized;
            return new[]{e1,e2,e3};
        }

        public static CosmicVector Equatorial(double raHours,double decDegrees){
            double ra=raHours*Math.PI/12,dec=decDegrees*Math.PI/180;
            return new CosmicVector(Math.Cos(dec)*Math.Cos(ra),Math.Cos(dec)*Math.Sin(ra),Math.Sin(dec));
        }

        public static CosmicVector MapPosition(double raHours,double decDegrees,double distanceLightYears,CosmicVector[] basis){
            if(distanceLightYears<=0){return CosmicVector.Zero;}
            CosmicVector d=Equatorial(raHours,decDegrees);
            var local=new CosmicVector(CosmicVector.Dot(d,basis[0]),CosmicVector.Dot(d,basis[1]),CosmicVector.Dot(d,basis[2]));
            return local*(distanceLightYears*CosmicCatalog.LightYearMeters);
        }
    }
}
