using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>カメラ・注視点の位置の指定の種類（AsteriaStoryDirector が世界の座標へ解く）。</summary>
    public enum AsteriaStoryPointKind{
        /// <summary>惑星の中心から見た (緯度°, 経度°, 中心からの距離 m)。</summary>
        PlanetPolar,
        /// <summary>地表の (緯度°, 経度°, 地面からの高さ m)。地面は高さ源の値。</summary>
        SurfaceAboveGround,
        /// <summary>地表の (緯度°, 経度°, 基準半径からの高さ m)。峡谷の中など、地面の高さに頼らない所。</summary>
        SurfaceAbsolute,
        /// <summary>移民船の局所座標 (右 m, 上 m, 前 m)。</summary>
        ShipLocal,
        /// <summary>衛星（番号 Index。0 = イシュア、1 = ノクティス）の中心からの天体座標のずれ (x m, y m, z m)。</summary>
        MoonOffset,
        /// <summary>スウォームの集光板（Index −1 = 最も大きく割れた板）の局所座標 (横 m, 主星の向き（上面の法線）m, 奥 m)。板の中心が原点。</summary>
        SwarmLocal,
        /// <summary>
        /// 衛星（番号 Index）の表面の (緯度°, 経度°, 表面からの高さ m)。衛星の座標は、+X が惑星の中心の向き（衛星から見た）、+Z が軌道の法線（天体座標の Z）、
        /// +Y が両方に直交する向き。経度 0°・緯度 0° が惑星の真下の点で、経度が大きいほど惑星が地平線へ近づく（経度 90° で惑星が地平線）。
        /// </summary>
        MoonSurface,
        /// <summary>
        /// 衛星（番号 Index）の表面の (緯度°, 経度°, 表面からの高さ m)。MoonSurface と同じ形で、+X が主星の向きの座標（+Z は軌道の法線）。
        /// 経度は主星の真下の点（緯度 0°・経度 0°）からの角で、主星の高度は 90° − 経度（経度 80° で主星が地平線の上 10°）。惑星の位置とは無関係に、主星の当たり方を決められる。
        /// </summary>
        MoonSunSurface,
        /// <summary>
        /// 送電中継の局所座標 (x m, y m, z m)。板の中心が原点、+Y が主星の向き（板の上面の法線。惑星の反対側）。+X・+Z は板の面の中の軸
        /// （Quaternion.FromToRotation(上, 主星の向き) で回した X・Z）。
        /// </summary>
        RelayLocal,
        /// <summary>
        /// 夜の通りの局所座標 (x m = 東、y m = 床からの高さ、s m = 北)。原点は発着台の中心の真下の床（AsteriaStreetFrame。名所の塔の Site から求める）。
        /// 位置は台本の PadLatitude ではなく発着台のメッシュの式（AsteriaLandmarkModel.PadNorthOffset）による。
        /// </summary>
        StreetLocal,
    }

    /// <summary>位置の指定 1 つ。A、B、C の意味は種類による。Timeline のショットのクリップ(<see cref="AsteriaStoryShotClip"/>)に保存する。</summary>
    [Serializable]
    public struct AsteriaStoryPoint{
        public AsteriaStoryPointKind Kind;
        public double A,B,C;
        public int Index;
        public AsteriaStoryPoint(AsteriaStoryPointKind kind,double a,double b,double c,int index=0){this.Kind=kind;this.A=a;this.B=b;this.C=c;this.Index=index;}
        public static AsteriaStoryPoint Polar(double latitude,double longitude,double radius)=>new(AsteriaStoryPointKind.PlanetPolar,latitude,longitude,radius);
        public static AsteriaStoryPoint Above(double latitude,double longitude,double height)=>new(AsteriaStoryPointKind.SurfaceAboveGround,latitude,longitude,height);
        public static AsteriaStoryPoint Absolute(double latitude,double longitude,double altitude)=>new(AsteriaStoryPointKind.SurfaceAbsolute,latitude,longitude,altitude);
        public static AsteriaStoryPoint Ship(double right,double up,double forward)=>new(AsteriaStoryPointKind.ShipLocal,right,up,forward);
        public static AsteriaStoryPoint Moon(int index,double x,double y,double z)=>new(AsteriaStoryPointKind.MoonOffset,x,y,z,index);
        public static AsteriaStoryPoint Swarm(double x,double y,double z)=>new(AsteriaStoryPointKind.SwarmLocal,x,y,z,-1);
        public static AsteriaStoryPoint Relay(double x,double y,double z)=>new(AsteriaStoryPointKind.RelayLocal,x,y,z);
        public static AsteriaStoryPoint MoonSurface(int index,double latitude,double longitude,double height)=>new(AsteriaStoryPointKind.MoonSurface,latitude,longitude,height,index);
        public static AsteriaStoryPoint MoonSunSurface(int index,double latitude,double longitude,double height)=>new(AsteriaStoryPointKind.MoonSunSurface,latitude,longitude,height,index);
        public static AsteriaStoryPoint Street(double x,double y,double s)=>new(AsteriaStoryPointKind.StreetLocal,x,y,s);
    }

    /// <summary>
    /// 着陸艇の扱い（ショットごと）。Docked = 船の格子に係留（船の局所座標の固定の位置）、Separating = 係留を解いて船から離れる、Chase = カメラの前方に付いて降りる、
    /// Pad = 名所の塔の発着台（降下の着陸と、降りたあとの駐機）。None = 描かない。
    /// </summary>
    public enum AsteriaLanderMode{None,Docked,Separating,Chase,Pad}

    /// <summary>主星の時刻（探検の時刻 AsteriaTimeOfDay と同じ 3 段。Keep は変えない）。</summary>
    public enum AsteriaStorySun{Keep,Day,Dusk,Night}

    /// <summary>
    /// 1 つのショット: 開始と終了（物語の秒）、カメラと注視点の始点と終点、視野角、主星。始点から終点へなめらかに動く（ショットの間は切り替わる）。
    /// Timeline のショットのクリップ(<see cref="AsteriaStoryShotClip"/>)に保存する。開始と終了はクリップの置き方から決まる(保存した値は使わない)。
    /// </summary>
    [Serializable]
    public sealed class AsteriaStoryShot{
        public string Name;
        public double Start,End;
        public AsteriaStoryPoint CameraFrom,CameraTo,TargetFrom,TargetTo;
        public double Fov=60;
        /// <summary>
        /// 0 より大きければ、視野角を Fov から FovTo へ絞る（対数で補間。距離は変えずにズームする）。FovStart はそのショットの進み具合 0..1 のうち、絞り始める所。
        /// </summary>
        public double FovTo,FovStart;
        public AsteriaStorySun Sun=AsteriaStorySun.Keep;
        /// <summary>
        /// true なら、注視点を位置の補間ではなく視線の向きの補間（球面補間）で動かす（遠い天体へ向き直るとき。位置の補間だと、遠い点の重みで最初の数%で向き直ってしまう）。
        /// PanStart はそのショットの進み具合 0..1 のうち、向き直りを始める所。
        /// </summary>
        public bool AngularPan;
        public double PanStart;
        /// <summary>向き直りを終える所（ショットの進み具合 0..1。省略は 1）。ズームを伴うときは、視野が狭まる前に向きを合わせるため、ズームの終わりより早く終える。</summary>
        public double PanEnd=1;
        /// <summary>
        /// カメラ（と位置の補間の注視点）が動く区間（ショットの進み具合 0..1）。MoveStart より前は始点に止まり、MoveEnd より後は終点に止まる（間は smoothstep）。
        /// 既定（0..1）はショット全体で動く。
        /// </summary>
        public double MoveStart,MoveEnd=1;
        /// <summary>このショットでの着陸艇の扱い。</summary>
        public AsteriaLanderMode Lander;
        public double Length=>this.End-this.Start;
        /// <summary>同じ値の複製(開始と終了を替えて使う)。</summary>
        public AsteriaStoryShot Clone()=>(AsteriaStoryShot)this.MemberwiseClone();
    }

    /// <summary>
    /// 物語のショットの並び（台詞の章 A1〜D1 に合わせた約 591 秒と、台詞の無い D2 の 45 秒。Docs/Plans/AsteriaDesign.md の物語の長さ、
    /// Docs/Plans/AsteriaNightStreet.md「決定案」の降りる台本）。純粋なデータと時刻の検索だけで、世界の座標へは解かない。
    /// 章ごとの内容は声の台詞（Audio/Voice）に沿う: 船、ブラックホールの空、スウォーム、北極へのビーム、ノクティス、イシュア、アステリア、着陸艇の分離とリング、
    /// 大気圏、都市、峡谷、列車、スパイアと着陸、地上、日没。D2 は発着台の昇降台で夜の通りへ降り、着いたら自由歩行へ渡す（BGM だけ）。
    /// </summary>
    public static class AsteriaStoryTimeline{
        /// <summary>
        /// 物語の全体の長さ（秒。最後のショットの終わり = D2 の終わり。ここで物語を止めて自由カメラを歩行にする）。
        /// ショットの並びの正本は Timeline のアセット(<see cref="TryUse"/>)なので、最後のクリップを動かすと変わる。既定は <see cref="DefaultDuration"/>。
        /// </summary>
        public static double Duration=>s_Current[s_Current.Length-1].End;
        /// <summary>既定のショットの並びの長さ（秒）。</summary>
        public const double DefaultDuration=639;
        /// <summary>D1（日没）の終わり = エンディングの暗転とタイトルの基準の時刻（秒。AsteriaStoryDirector.EndingFade）。D2 はここから始まる。</summary>
        public const double EndingTime=594;
        /// <summary>D2 の中の、降り始め・着く時刻（D2 の頭からの秒）と、視線を通りの北端へ振り終える時刻。</summary>
        public const double DescentStartSeconds=3,DescentEndSeconds=41,DescentPanSeconds=6;
        /// <summary>
        /// D2 の視線の先: 通りの局所 s（北、m）の目の高さ。着いたときは目の高さなので水平。
        /// 通りは s = −26〜660 m（建物は −12〜640 m。<see cref="AsteriaStreetLayout.BuildingEnd"/>）まで続くので、150 m を見れば、高さ 900 m では俯角 80.7°（視野角 65° の縦で 48°〜113° が写る）の
        /// 通りの 約 800 m 先までが、降りてゆく間（高さ 600 m・300 m・目の高さ）は通りの奥が視野に入り続ける（story:612・630・638 の画像で確認）。切れ端（s = 0〜60 m）の時代の理由
        /// （北端を見ると切れ端が視野の下端より外れる）は、本番の通りに置き換えて無くなった。北端（歩ける区間の 260 m）まで見ても同じ構図だが、150 m のままにする。
        /// </summary>
        public const double DescentLookNorth=150;
        /// <summary>
        /// D2 でカメラが立つ所: 昇降台の北の縁から 0.15 m 内側（通りの局所 s、m。x = 0）。台の中心に立つと、俯角 26° より下は台の板で隠れ、見下ろす通りが見えない
        /// （縁から 0.15 m なら板が隠すのは俯角 85° より下だけ）。発着台の開口の縁（3.55 m）より内側なので、降り始めに開口の壁を抜けない。着いたらここから歩行を始める。
        /// </summary>
        public const double DescentStandNorth=3.35;
        /// <summary>目の高さ（m。AsteriaFreeCameraModel.EyeHeight と同じ）。</summary>
        public const double EyeHeight=1.7;
        /// <summary>着陸艇が降りる位置の、発着台の中心からの南へのずれ（緯度°。約 10 m）。着陸艇が降りる位置の緯度は 名所の塔の発着台の緯度 0.2610° からこれを引く。</summary>
        public const double LanderSouthDegrees=0.00009;
        /// <summary>名所の塔の発着台（高さ 900 m、直径 40 m）の中心の緯度・経度・基準半径からの高さ。乗員が立つ所。</summary>
        public const double PadLatitude=0.2610,PadLongitude=0.700,PadAltitude=900;
        /// <summary>着陸艇の係留解除の時刻（B2-1「係留を、解除する」の秒）と、降下の接地（着陸の確認 C3-5 の少し前）、着陸の降下を始める時刻。</summary>
        public const double SeparationStart=232,LandingStart=490,TouchdownTime=498;

        // 今のショットの並び。Timeline のアセットを読むまでは既定(コードの表)。
        private static AsteriaStoryShot[] s_Current=Build();

        /// <summary>今のショットの並び(開始の順)。</summary>
        public static IReadOnlyList<AsteriaStoryShot> All=>s_Current;
        /// <summary>既定のショットの並び(コードの表)。Timeline のアセットを最初に作るときだけ使う。毎回新しく作る。</summary>
        public static AsteriaStoryShot[] Defaults()=>Build();

        /// <summary>
        /// ショットの並びを使う(<see cref="AsteriaStoryShotTrack.TryRead"/> で Timeline のアセットから読んだもの)。1 本以上で、開始の順に重ならず、長さが正であること。
        /// 外れたら false と理由を返し、今の並びは変えない。
        /// </summary>
        public static bool TryUse(IReadOnlyList<AsteriaStoryShot> shots,out string error){
            if(shots==null||shots.Count==0){error="The story has no shots.";return false;}
            for(int i=0;i<shots.Count;i++){
                AsteriaStoryShot s=shots[i];
                if(s==null||!double.IsFinite(s.Start)||!(s.End>s.Start)){error="The shot "+i+" has an invalid placement.";return false;}
                if(i>0&&s.Start<shots[i-1].End-1e-9){error="The shot "+s.Name+" starts before "+shots[i-1].Name+" ends.";return false;}
            }
            var copy=new AsteriaStoryShot[shots.Count];for(int i=0;i<copy.Length;i++){copy[i]=shots[i];}
            s_Current=copy;error=null;return true;
        }

        /// <summary>時刻 time のショット（時刻が範囲外なら最初・最後のショット）と、ショットの中の進み具合 0..1（なめらかにする前）。</summary>
        public static AsteriaStoryShot ShotAt(double time,out double fraction){
            AsteriaStoryShot[] shots=s_Current;
            AsteriaStoryShot shot=shots[0];
            for(int i=0;i<shots.Length;i++){
                if(time>=shots[i].Start){shot=shots[i];}else{break;}
            }
            fraction=shot.Length>0?Math.Clamp((time-shot.Start)/shot.Length,0,1):1;
            return shot;
        }

        private static AsteriaStoryShot S(string name,double start,double end,AsteriaStoryPoint cameraFrom,AsteriaStoryPoint cameraTo,AsteriaStoryPoint targetFrom,AsteriaStoryPoint targetTo,double fov=60,AsteriaStorySun sun=AsteriaStorySun.Keep){
            return new AsteriaStoryShot{Name=name,Start=start,End=end,CameraFrom=cameraFrom,CameraTo=cameraTo,TargetFrom=targetFrom,TargetTo=targetTo,Fov=fov,Sun=sun};
        }

        private static AsteriaStoryShot[] Build(){
            AsteriaStoryPoint P(double lat,double lon,double radius)=>AsteriaStoryPoint.Polar(lat,lon,radius);
            AsteriaStoryPoint H(double lat,double lon,double h)=>AsteriaStoryPoint.Above(lat,lon,h);
            AsteriaStoryPoint X(double lat,double lon,double a)=>AsteriaStoryPoint.Absolute(lat,lon,a);
            AsteriaStoryPoint Sh(double r,double u,double f)=>AsteriaStoryPoint.Ship(r,u,f);
            AsteriaStoryPoint M(int i,double x,double y,double z)=>AsteriaStoryPoint.Moon(i,x,y,z);
            AsteriaStoryPoint W(double x,double y,double z)=>AsteriaStoryPoint.Swarm(x,y,z);
            // 名所の塔の発着台（北緯 0.259°・東経 0.700° の塔の北 226 m、地面から 900 m）の上に立つ目の位置は、地面から 901.7 m。発着台では北の街並みを向く（東は双子の塔が遮る）
            const double TowerLat=0.259,TowerLon=0.700,PadHeight=901.7;
            const double PadLat=PadLatitude,PadLon=PadLongitude;
            // 着陸艇が降りる位置: 発着台の中心の 10 m 南（緯度 1° ≈ 113 km のとき 0.00009°）
            const double LanderSouth=LanderSouthDegrees;
            // 衛星の低空通過: 経路は (緯度, 経度) の 2 点（高さ一定）。視線は経路の先の地面（経路を同じ向きに延ばした点、camera より 5 km 低い）へ 10° ほど見下ろす
            AsteriaStoryShot Pass(string name,double start,double end,int moon,double lat0,double lon0,double lat1,double lon1,double altitude,double ahead,double fov,bool sunFrame=false){
                AsteriaStoryPoint At(double lat,double lon,double h)=>sunFrame?AsteriaStoryPoint.MoonSunSurface(moon,lat,lon,h):AsteriaStoryPoint.MoonSurface(moon,lat,lon,h);
                return S(name,start,end,At(lat0,lon0,altitude),At(lat1,lon1,altitude),At(lat0+(lat1-lat0)*ahead,lon0+(lon1-lon0)*ahead,altitude-5000),At(lat1+(lat1-lat0)*ahead,lon1+(lon1-lon0)*ahead,altitude-5000),fov);
            }
            // ノクティス: 主星が横から低く当たる（高度 約 10°）ように、主星の真下から経度 80° の線を北へ飛ぶ
            AsteriaStoryShot a5=Pass("A5 ノクティスの低空",127,153,1,-4.5,80,4.5,80,30000,0.7,70,true);
            // イシュア: 主星が地平線の上 25° の氷原を、裂谷に沿って北へ飛ぶ。台本の「最後の 15 秒で上へ向き直り、昇るアステリアを中央へ」は、いまの衛星の位相
            // （寸法表 phaseAtEpochDeg。惑星に向いた半球が夜側に当たる）では惑星が地平線の上に昇る構図にならないので、行わない（位相は索の配置と合わせて決める値で、ここでは変えない）
            AsteriaStoryShot a6=Pass("A6 イシュアの低空",153,194,0,-6,65,2.6,65,20000,0.7,55,true);
            AsteriaStoryShot A4(){
                AsteriaStoryShot shot=S("A4 北極へのビーム（送電中継）",103,127,AsteriaStoryPoint.Relay(-26000,15000,0),AsteriaStoryPoint.Relay(-26000,15000,0),AsteriaStoryPoint.Relay(0,0,0),P(0,0,0),60);
                // 向き直りは 21 秒目で終える（ズームは最後まで続くので、視野が 1.6° まで狭まる前に、惑星を視野の中央へ入れておく）
                shot.AngularPan=true;shot.PanStart=8.0/24.0;shot.PanEnd=21.0/24.0;
                shot.FovTo=1.6;shot.FovStart=8.0/24.0;
                return shot;
            }
            // D2: 昇降台で夜の通りへ降りる（D1 の後の暗転の黒の間に主星を夜へ替える）。台の北の縁に立ち、0〜3 秒は止まり、3〜41 秒で発着台の上（地面 + 900 m の上の目の高さ）から
            // 通りの床の目の高さへ smoothstep で降り（最大 約 35.5 m/s）、41〜45 秒は止まる。視線は D1 の終わりの北東の空から最初の 6 秒で通りの先（s = 150 m の目の高さ）へ振り、
            // 降りる間はそこを見続ける（最後は目の高さで水平）。台は AsteriaStoryDirector がカメラの高さに合わせて動かす
            AsteriaStoryShot D2(AsteriaStoryPoint d1Target){
                const double start=EndingTime,length=45;
                AsteriaStoryShot shot=S("D2 夜の街へ",start,start+length,AsteriaStoryPoint.Street(0,PadAltitude+EyeHeight,DescentStandNorth),AsteriaStoryPoint.Street(0,EyeHeight,DescentStandNorth),
                    d1Target,AsteriaStoryPoint.Street(0,EyeHeight,DescentLookNorth),65,AsteriaStorySun.Night);
                shot.MoveStart=DescentStartSeconds/length;shot.MoveEnd=DescentEndSeconds/length;
                shot.AngularPan=true;shot.PanStart=0;shot.PanEnd=DescentPanSeconds/length;
                return shot;
            }
            AsteriaStoryShot B2(){
                AsteriaStoryShot shot=S("B2 着陸艇の分離とリングの通過",229,271,Sh(45,-6,-85),Sh(45,-60,-85),Sh(0,-40,-56),P(0,0,0),60);
                shot.AngularPan=true;shot.PanStart=0.3;shot.PanEnd=0.75;
                return shot;
            }
            var shots=new List<AsteriaStoryShot>{
                // A: 到着（移民船の画、ブラックホールの空、スウォーム、北極へのビーム）
                S("A1 船の遠景",0,31,Sh(900,160,-1100),Sh(380,60,-520),Sh(0,0,0),Sh(0,0,0),50,AsteriaStorySun.Day),
                S("A2 前方（炎の方へ）",31,80,Sh(30,18,-190),Sh(26,12,-80),Sh(0,0,1e5),Sh(0,0,1e5),65),
                S("A3 スウォーム（割れた集光板）",80,103,W(1.1e5,9e4,-1.3e5),W(4e4,3.5e4,-5e4),W(0,0,0),W(0,0,0),60),
                // 送電中継から 30 km、主星側（板は画面の左手前）に立ち、惑星の方を向く。最初の 8 秒は視野角 60° で板と帯を見せ、続く 16 秒で視野角を 1.6° まで絞りながら（距離は変えない）、ビームの先の惑星へ向く
                A4(),
                a5,
                a6,
                // B: 降下（アステリア、リング、着陸艇の分離、大気圏）
                S("B1 アステリアの全景（索とリング）",194,229,P(15,4,3.2e7),P(10,6,2.0e7),P(0,0,6.5e6),P(0,0,6.5e6),55),
                // 船の右 45 m から、係留解除（232 秒）で船の下（惑星の側）へ離れる着陸艇を見る。視線は着陸艇の離れ始め（船の局所 (0, −40, −56)）から、ショットの 3 割〜75% で惑星の中心の向きへ向き直る（着陸艇は惑星へ向かって加速して離れるので、向き直る間も視野（視野角 60°）に残る）
                B2(),
                S("B3 昼側の接近（現地 15 時）",271,311,P(6,6,1.6e7),H(4,3,1.2e6),P(2,2,6.5e6),X(1.2,1.4,0),60),
                S("B4 大気圏へ",311,349,H(4,3,1.2e6),H(1.8,1.6,1.4e5),X(1.2,1.4,0),X(0.7,1.0,0),70),
                S("B5 都市の上空",349,372,H(1.8,1.6,1.4e5),H(0.7,0.9,9000),X(0.4,0.7,0),X(0.3,0.6,0),70),
                // C: 峡谷、列車、スパイア、着陸
                S("C1 峡谷へ入る",372,411,H(0.18,0.62,2500),X(0.55,1.5,-1900),X(0.45,1.3,-3500),X(0.9,2.3,-3600),70),
                S("C2 峡谷の列車",411,442,X(0.55,1.5,-3300),X(0.82,2.0,-3600),X(0.9,2.15,-3900),X(1.1,2.6,-3800),65),
                S("C3 スパイアへ",442,490,H(0.12,0.30,6500),H(PadLat,TowerLon,PadHeight+90),H(0,0,6500),H(TowerLat-0.0015,TowerLon-0.002,PadHeight-100),60),
                // 着陸の瞬間（8:10〜8:16）は、発着台の脇 30 m（西）から艇を見る。艇は発着台の中心の 10 m 南へ降りる（中心は C4 で乗員が立つ所）
                S("C3 着陸（発着台の脇）",490,505,X(PadLat-LanderSouth,PadLon-0.00026,PadAltitude+3.2),X(PadLat-LanderSouth,PadLon-0.00026,PadAltitude+3.2),X(PadLat-LanderSouth,PadLon,PadAltitude+12),X(PadLat-LanderSouth,PadLon,PadAltitude+12),55),
                // C4: 発着台の上（ヘルメット越し）、D: 日没
                S("C4 発着台に立つ",505,554,H(PadLat,TowerLon,PadHeight),H(PadLat,TowerLon,PadHeight),H(PadLat+0.010,TowerLon-0.006,PadHeight+30),H(PadLat+0.010,TowerLon+0.006,PadHeight+30),65,AsteriaStorySun.Day),
                S("D1 日没の空（東の赤い円）",554,EndingTime,H(PadLat,TowerLon,PadHeight),H(PadLat,TowerLon,PadHeight),H(PadLat+0.004,TowerLon+0.012,PadHeight+250),H(PadLat+0.004,TowerLon+0.012,PadHeight+450),65,AsteriaStorySun.Dusk),
                D2(H(PadLat+0.004,TowerLon+0.012,PadHeight+450)),
            };
            foreach(AsteriaStoryShot shot in shots){
                string n=shot.Name;
                shot.Lander=n.StartsWith("A1")||n.StartsWith("A2")?AsteriaLanderMode.Docked
                    :n.StartsWith("B2")?AsteriaLanderMode.Separating
                    :n.StartsWith("C3 着陸")||n.StartsWith("C4")||n.StartsWith("D1")||n.StartsWith("D2")?AsteriaLanderMode.Pad
                    :n.StartsWith("B3")||n.StartsWith("B4")||n.StartsWith("B5")||n.StartsWith("C1")||n.StartsWith("C2")||n.StartsWith("C3 ")?AsteriaLanderMode.Chase
                    :AsteriaLanderMode.None;
            }
            return shots.ToArray();
        }
    }
}
