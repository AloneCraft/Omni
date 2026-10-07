using System;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>視点の基準の向き。</summary>
    public enum CosmicViewBasis{
        /// <summary>注視する天体の向こう側から親の天体の方向を見る（月の向こうに地球）。上は黄道の北。</summary>
        TowardParent,
        /// <summary>黄道面（基準 = 地球から太陽への向き）。照らされた側が見えるように太陽を基準にします。</summary>
        EclipticSun,
        /// <summary>黄道面（基準 = 春分点）。</summary>
        Ecliptic,
        /// <summary>銀河面（基準 = 銀河中心から太陽への向き、上 = 円盤の法線）。</summary>
        Galactic,
        /// <summary>重力レンズ: いて座A* の太陽と反対側から太陽の方向を見る（太陽がブラックホールの真後ろ）。上 = 円盤の法線。</summary>
        LensToSun,
        /// <summary>超銀河面（基準 = 超銀河座標の X、上 = 北超銀河極）。</summary>
        Supergalactic,
    }

    /// <summary>台本の1場面（u の整数位置）。</summary>
    public sealed class CosmicHierarchyKey{
        public string Pivot;
        public CosmicViewBasis Basis;
        /// <summary>基準の向きからの方位と仰角（度）、場面の間に方位をゆっくり回す速さ（度/段）。</summary>
        public double Yaw,Pitch,Drift;
        /// <summary>枠取りの半径（メートル）と、それが画面の高さの半分に占める割合。<see cref="Distance"/> が正ならそちらを使います。</summary>
        public double FrameRadius,Fill=0.42,Distance;
        /// <summary>時間の倍率（シミュレーションの秒 / 実時間の秒）。</summary>
        public double TimeRate;
        /// <summary>説明する関係（子の段 ⊂ 親の段）。同じなら1つの段の紹介。</summary>
        public int ChildLevel,ParentLevel;
        public double ExposureEv;
        public string CaptionId;
        /// <summary>この場面で見せる軌道線（1 月、2 地球、4 太陽）と境界の殻（1 局所銀河群、2 おとめ座超銀河団、4 ラニアケア、8 複合体）。</summary>
        public int Lines,Shells;
        /// <summary>重力レンズ（いて座A*）を描く場面か。</summary>
        public bool Lens;
        /// <summary>この場面から次の場面までの自動再生の秒数（0 なら既定）。</summary>
        public double Seconds;
    }

    /// <summary>ある u・T のカメラと表示の状態。</summary>
    public sealed class CosmicHierarchyState{
        public double U,Time,TimeRate,Distance;
        public L.Vector3 CameraPosition,Aim;
        public CosmicRotation CameraRotation;
        public int Key;
        public float ExposureEv;
        /// <summary>重力レンズの描画が要るか（いて座A* の場面の前後）。</summary>
        public bool LensActive;
        /// <summary>shader の global（x = 表示の重み、y = 発光、z = 軌道線の天体の角度、w = 光点の重み）。</summary>
        public readonly float[] Fade,Emission,Angle,Glow;
        /// <summary>全ノードのワールド位置（Logical）。</summary>
        public readonly L.Vector3[] World;
        public CosmicHierarchyState(){
            int states=CosmicHierarchyModel.StateCount;
            this.Fade=new float[states];this.Emission=new float[states];this.Angle=new float[states];this.Glow=new float[states];
            this.World=new L.Vector3[CosmicHierarchyCatalog.Count];
        }
    }

    /// <summary>
    /// 階層の Scene のカメラの台本（純関数）。u = k で k 番目の場面、場面の間は距離の対数・向きの slerp・注視点の Logical 差で補間します。
    /// CosmicScale の「横へずれるだけ」と違い、場面ごとに基準の座標系（黄道 → 銀河面 → 超銀河面）と方位・仰角を変え、
    /// 場面の中でも方位をゆっくり回し続けて視差を出します（2026-10-03 のユーザー指摘: 横移動だけではビルボードに見える）。
    /// 同じ (u, T, ドラッグ) は常に同じ画面になります（受入とテストのため）。
    /// </summary>
    public static class CosmicHierarchyShot{
        public const double VerticalFovDegrees=50;
        /// <summary>
        /// 場面の間の距離・向き・注視点・時間の倍率の ease in/out の強さ。1 で場面の上で速さ 0 になり、前後の場面の動きへ滑らかにつながる
        /// （2026-10-07 のユーザー指摘「視点移動がいきなりなる。ease in out してブレンドするように」。以前の 0.72 では場面の上でも速さが残り、
        /// 向きの回る向きが場面の上で一瞬で反転していた）。場面の上でも方位のゆっくりした回転（Drift）は続く。
        /// </summary>
        public const double Easing=1.0;
        public const double Day=86400,Year=CosmicOrbit.JulianYearSeconds;
        /// <summary>レンズの場面のカメラといて座A* の距離（シュバルツシルト半径 Rs の倍数）。</summary>
        public const double LensCameraRs=30;
        /// <summary>復路の最後にいて座A* を外から見る距離（Rs の倍数、境界の球 80 Rs の外）。</summary>
        public const double ApproachCameraRs=150;

        private const double Ly=CosmicHierarchyCatalog.LightYear,Mpc=CosmicHierarchyCatalog.Megaparsec;
        /// <summary>
        /// 場面の一覧。往路は月 → 観測可能な宇宙（銀河以上の段は「中から見る」場面と「外から見る」場面の対、2026-10-03 のユーザー判断）、
        /// 復路は観測可能な宇宙の外から各段を外から中へ入り、いて座A* へ向かいます。
        /// </summary>
        public static readonly CosmicHierarchyKey[] Keys={
            // ── 往路 ──
            new CosmicHierarchyKey{Pivot="Moon",Basis=CosmicViewBasis.TowardParent,Yaw=30,Pitch=10,Drift=3,FrameRadius=1737400,Fill=0.8,TimeRate=3600,ChildLevel=0,ParentLevel=0,ExposureEv=0.2,CaptionId="hier.key.moon",Lines=1},
            new CosmicHierarchyKey{Pivot="Earth",Basis=CosmicViewBasis.EclipticSun,Yaw=110,Pitch=32,Drift=6,FrameRadius=4.3e8,TimeRate=Day,ChildLevel=0,ParentLevel=1,ExposureEv=0.2,CaptionId="hier.key.earth",Lines=1|2},
            // 土星（2026-10-07 追加）: 昼の側から斜めに環を見る向き（基準 = 太陽から土星への向き、方位 150°、黄道面から仰角 18°。環は自転軸で約 27° 傾くので、環の面からは斜め上になる。開始時刻は環がよく照らされる 2017 年、CosmicHierarchyDirector.DefaultEpoch）。
            new CosmicHierarchyKey{Pivot="Saturn",Basis=CosmicViewBasis.TowardParent,Yaw=150,Pitch=18,Drift=6,FrameRadius=1.45e8,Fill=0.85,TimeRate=3600,ChildLevel=1,ParentLevel=2,ExposureEv=0.2,CaptionId="hier.key.saturn"},
            new CosmicHierarchyKey{Pivot="Sun",Basis=CosmicViewBasis.Ecliptic,Yaw=40,Pitch=28,Drift=6,FrameRadius=1.2*CosmicOrbit.AstronomicalUnit,TimeRate=12*Day,ChildLevel=1,ParentLevel=2,ExposureEv=0,CaptionId="hier.key.sun",Lines=2},
            new CosmicHierarchyKey{Pivot="Sun",Basis=CosmicViewBasis.Galactic,Yaw=70,Pitch=12,Drift=14,FrameRadius=120*Ly,Fill=0.6,TimeRate=1e3*Year,ChildLevel=2,ParentLevel=3,ExposureEv=0.3,CaptionId="hier.key.inmw"},
            new CosmicHierarchyKey{Pivot="Sun",Basis=CosmicViewBasis.Galactic,Yaw=110,Pitch=55,Drift=6,FrameRadius=6000*Ly,TimeRate=1e5*Year,ChildLevel=2,ParentLevel=3,ExposureEv=0.5,CaptionId="hier.key.leavemw",Lines=4},
            new CosmicHierarchyKey{Pivot="MilkyWay",Basis=CosmicViewBasis.Galactic,Yaw=-35,Pitch=38,Drift=5,FrameRadius=62000*Ly,TimeRate=8e6*Year,ChildLevel=2,ParentLevel=3,ExposureEv=0.9,CaptionId="hier.key.galaxy",Lines=4},
            new CosmicHierarchyKey{Pivot="SgrA",Basis=CosmicViewBasis.LensToSun,Yaw=0,Pitch=0,Drift=0,Distance=-1,TimeRate=Day,ChildLevel=3,ParentLevel=3,ExposureEv=-0.3,CaptionId="hier.key.lens",Lens=true},
            new CosmicHierarchyKey{Pivot="SgrA",Basis=CosmicViewBasis.LensToSun,Yaw=28,Pitch=9,Drift=0,Distance=-1,TimeRate=Day,ChildLevel=3,ParentLevel=3,ExposureEv=-0.3,CaptionId="hier.key.lens2",Lens=true},
            new CosmicHierarchyKey{Pivot="MilkyWay",Basis=CosmicViewBasis.Galactic,Yaw=150,Pitch=62,Drift=5,FrameRadius=75000*Ly,TimeRate=8e6*Year,ChildLevel=3,ParentLevel=3,ExposureEv=0.9,CaptionId="hier.key.galaxy2",Lines=4},
            new CosmicHierarchyKey{Pivot="LocalGroup",Basis=CosmicViewBasis.Supergalactic,Yaw=200,Pitch=12,Drift=10,Distance=0.55*Mpc,TimeRate=8e6*Year,ChildLevel=3,ParentLevel=4,ExposureEv=0.9,CaptionId="hier.key.inlg",Shells=1},
            new CosmicHierarchyKey{Pivot="LocalGroup",Basis=CosmicViewBasis.Supergalactic,Yaw=30,Pitch=25,Drift=6,FrameRadius=1.15*Mpc,TimeRate=8e6*Year,ChildLevel=3,ParentLevel=4,ExposureEv=0.9,CaptionId="hier.key.group",Shells=1|2},
            new CosmicHierarchyKey{Pivot="VirgoSC",Basis=CosmicViewBasis.Supergalactic,Yaw=75,Pitch=5,Drift=10,Distance=12*Mpc,TimeRate=8e6*Year,ChildLevel=4,ParentLevel=5,ExposureEv=0.9,CaptionId="hier.key.invirgo",Shells=1|2},
            new CosmicHierarchyKey{Pivot="VirgoSC",Basis=CosmicViewBasis.Supergalactic,Yaw=65,Pitch=35,Drift=6,FrameRadius=20*Mpc,Fill=0.85,TimeRate=8e6*Year,ChildLevel=4,ParentLevel=5,ExposureEv=0.9,CaptionId="hier.key.virgo",Shells=1|2|4},
            new CosmicHierarchyKey{Pivot="Laniakea",Basis=CosmicViewBasis.Supergalactic,Yaw=120,Pitch=5,Drift=10,Distance=55*Mpc,TimeRate=8e6*Year,ChildLevel=5,ParentLevel=6,ExposureEv=0.9,CaptionId="hier.key.inlaniakea",Shells=2|4},
            new CosmicHierarchyKey{Pivot="Laniakea",Basis=CosmicViewBasis.Supergalactic,Yaw=105,Pitch=30,Drift=6,FrameRadius=85*Mpc,Fill=0.7,TimeRate=8e6*Year,ChildLevel=5,ParentLevel=6,ExposureEv=0.9,CaptionId="hier.key.laniakea",Shells=2|4|8},
            new CosmicHierarchyKey{Pivot="PiscesCetus",Basis=CosmicViewBasis.Supergalactic,Yaw=145,Pitch=32,Drift=6,FrameRadius=165*Mpc,TimeRate=8e6*Year,ChildLevel=6,ParentLevel=7,ExposureEv=0.9,CaptionId="hier.key.filament",Shells=4|8},
            new CosmicHierarchyKey{Pivot="ObservableUniverse",Basis=CosmicViewBasis.Supergalactic,Yaw=200,Pitch=15,Drift=8,Distance=1500*Mpc,TimeRate=8e6*Year,ChildLevel=7,ParentLevel=8,ExposureEv=0.9,CaptionId="hier.key.inuniverse",Shells=8},
            new CosmicHierarchyKey{Pivot="ObservableUniverse",Basis=CosmicViewBasis.Supergalactic,Yaw=185,Pitch=25,Drift=4,FrameRadius=46.5e9*Ly,Fill=0.8,TimeRate=8e6*Year,ChildLevel=7,ParentLevel=8,ExposureEv=0.9,CaptionId="hier.key.universe",Seconds=18},
            // ── 復路（観測可能な宇宙の外から いて座A* へ） ──
            new CosmicHierarchyKey{Pivot="PiscesCetus",Basis=CosmicViewBasis.Supergalactic,Yaw=320,Pitch=-20,Drift=6,FrameRadius=200*Mpc,TimeRate=8e6*Year,ChildLevel=7,ParentLevel=8,ExposureEv=0.9,CaptionId="hier.key.back.filament",Shells=8|4},
            new CosmicHierarchyKey{Pivot="Laniakea",Basis=CosmicViewBasis.Supergalactic,Yaw=260,Pitch=-15,Drift=6,FrameRadius=85*Mpc,TimeRate=8e6*Year,ChildLevel=6,ParentLevel=7,ExposureEv=0.9,CaptionId="hier.key.back.laniakea",Shells=4|2},
            new CosmicHierarchyKey{Pivot="VirgoSC",Basis=CosmicViewBasis.Supergalactic,Yaw=230,Pitch=20,Drift=6,FrameRadius=20*Mpc,TimeRate=8e6*Year,ChildLevel=5,ParentLevel=6,ExposureEv=0.9,CaptionId="hier.key.back.virgo",Shells=2|1},
            new CosmicHierarchyKey{Pivot="LocalGroup",Basis=CosmicViewBasis.Supergalactic,Yaw=120,Pitch=-25,Drift=6,FrameRadius=1.15*Mpc,TimeRate=8e6*Year,ChildLevel=4,ParentLevel=5,ExposureEv=0.9,CaptionId="hier.key.back.group",Shells=1},
            new CosmicHierarchyKey{Pivot="MilkyWay",Basis=CosmicViewBasis.Galactic,Yaw=90,Pitch=70,Drift=5,FrameRadius=62000*Ly,TimeRate=8e6*Year,ChildLevel=3,ParentLevel=4,ExposureEv=0.9,CaptionId="hier.key.back.galaxy"},
            new CosmicHierarchyKey{Pivot="SgrA",Basis=CosmicViewBasis.Galactic,Yaw=200,Pitch=15,Drift=8,FrameRadius=300*Ly,Fill=0.6,TimeRate=1e3*Year,ChildLevel=3,ParentLevel=3,ExposureEv=0.6,CaptionId="hier.key.back.center"},
            new CosmicHierarchyKey{Pivot="SgrA",Basis=CosmicViewBasis.Galactic,Yaw=230,Pitch=12,Drift=4,Distance=-2,TimeRate=Day,ChildLevel=3,ParentLevel=3,ExposureEv=-0.3,CaptionId="hier.key.back.hole",Lens=true,Seconds=16},
        };
        public static double MaxU=>Keys.Length-1;
        /// <summary>重力レンズの場面の範囲（u）。</summary>
        public static int LensFirstKey=>FirstKey(k=>k.Lens);
        public static int LensLastKey=>FirstKey(k=>k.CaptionId=="hier.key.lens2");
        public static int FirstKey(Func<CosmicHierarchyKey,bool> predicate){for(int k=0;k<Keys.Length;k++){if(predicate(Keys[k])){return k;}}return -1;}
        /// <summary>場面 k から次の場面までの自動再生の秒数。</summary>
        public static double SegmentSeconds(int k,double fallback){CosmicHierarchyKey key=Keys[Math.Clamp(k,0,Keys.Length-1)];return key.Seconds>0?key.Seconds:fallback;}
        /// <summary>場面の印の重み: 印を持つ場面の ±0.6 段で 1、±1 段で 0。</summary>
        public static double KeyWeight(double u,Func<CosmicHierarchyKey,bool> predicate){
            double weight=0;
            for(int k=0;k<Keys.Length;k++){
                if(!predicate(Keys[k])){continue;}
                weight=Math.Max(weight,1-CosmicMath.SmoothStep(0.6,1.0,Math.Abs(u-k)));
            }
            return weight;
        }

        public static double Ease(double f)=>f-Easing/(2*Math.PI)*Math.Sin(2*Math.PI*f);


        /// <summary>場面 k の注視点からカメラまでの距離。</summary>
        public static double KeyDistance(int k){
            CosmicHierarchyKey key=Keys[k];
            if(key.Distance<0){return (key.Distance<-1.5?ApproachCameraRs:LensCameraRs)*CosmicHierarchyCatalog.Find("SgrA").Radius;}
            if(key.Distance>0){return key.Distance;}
            double angular=Math.Atan(key.Fill*Math.Tan(VerticalFovDegrees*Math.PI/360));
            return key.FrameRadius/Math.Sin(angular);
        }

        /// <summary>u・T・ドラッグのずれ（度）から状態を求めます。<paramref name="state"/>.World は先に <paramref name="model"/> で埋めます。</summary>
        public static void Evaluate(CosmicHierarchyModel model,double u,double t,double dragYaw,double dragPitch,CosmicHierarchyState state){
            u=Math.Clamp(u,0,MaxU);
            model.WorldPositions(t,state.World);
            int k=Math.Min((int)Math.Floor(u),Keys.Length-2);
            double s=Ease(u-k);
            double d0=KeyDistance(k),d1=KeyDistance(k+1);
            double distance=Math.Exp(CosmicMath.Lerp(Math.Log(d0),Math.Log(d1),s));
            // 注視点は距離の変わり方に合わせて移します（小さい主役が縮みきるまで画面の中央に残る）。
            double w=Math.Abs(d1-d0)>0?Math.Clamp((distance-d0)/(d1-d0),0,1):s;
            L.Vector3 p0=state.World[CosmicHierarchyCatalog.IndexOf(Keys[k].Pivot)],p1=state.World[CosmicHierarchyCatalog.IndexOf(Keys[k+1].Pivot)];
            L.Vector3 aim=CosmicMath.Offset(p0,CosmicMath.Difference(p1,p0)*w);
            CosmicRotation r0=KeyRotation(model,k,u,t,state.World),r1=KeyRotation(model,k+1,u,t,state.World);
            CosmicRotation rotation=Slerp(r0,r1,s);
            if(dragYaw!=0||dragPitch!=0){
                CosmicVector up=rotation.Rotate(new CosmicVector(0,1,0)),right=rotation.Rotate(new CosmicVector(1,0,0));
                CosmicRotation yaw=AxisAngle(up,dragYaw*Math.PI/180),pitch=AxisAngle(right,dragPitch*Math.PI/180);
                rotation=Multiply(yaw,Multiply(pitch,rotation));
            }
            CosmicVector forward=rotation.Rotate(new CosmicVector(0,0,1));
            state.U=u;state.Time=t;state.Distance=distance;state.Key=(int)Math.Round(u);state.Aim=aim;
            state.CameraRotation=rotation;
            state.CameraPosition=CosmicMath.Offset(aim,forward*-distance);
            state.TimeRate=Math.Exp(CosmicMath.Lerp(Math.Log(Keys[k].TimeRate),Math.Log(Keys[k+1].TimeRate),s));
            state.ExposureEv=(float)CosmicMath.Lerp(Keys[k].ExposureEv,Keys[k+1].ExposureEv,CosmicMath.SmoothStep(0,1,u-k));
            state.LensActive=KeyWeight(u,key=>key.Lens)>0;
            EvaluateWeights(model,state);
        }

        /// <summary>場面 k の向き（u で方位がゆっくり回る）。</summary>
        public static CosmicRotation KeyRotation(CosmicHierarchyModel model,int k,double u,double t,L.Vector3[] world){
            CosmicHierarchyKey key=Keys[k];
            int pivot=CosmicHierarchyCatalog.IndexOf(key.Pivot);
            CosmicVector up,reference;
            switch(key.Basis){
                case CosmicViewBasis.TowardParent:{
                    up=CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(0,0,1));
                    // カメラは注視する天体の向こう側（親と反対側）。基準の向き = 親から注視点への向き。
                    reference=CosmicMath.Difference(world[pivot],world[model.Parent(pivot)]);
                    break;
                }
                case CosmicViewBasis.EclipticSun:{
                    up=CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(0,0,1));
                    reference=model.SunDirectionFromEarth(t);
                    break;
                }
                case CosmicViewBasis.Ecliptic:up=CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(0,0,1));reference=CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(1,0,0));break;
                case CosmicViewBasis.Galactic:up=model.GalacticNormal;reference=CosmicMath.Difference(world[CosmicHierarchyCatalog.IndexOf("Sun")],world[pivot]);break;
                case CosmicViewBasis.LensToSun:{
                    up=model.GalacticNormal;
                    // カメラは太陽と反対側（基準 = 太陽から いて座A* への向き）。
                    reference=CosmicMath.Difference(world[pivot],world[CosmicHierarchyCatalog.IndexOf("Sun")]);
                    break;
                }
                default:{
                    CosmicMatrix3 sg=CosmicFrames.WorldFromSupergalactic;
                    up=sg.Transform(new CosmicVector(0,0,1));reference=sg.Transform(new CosmicVector(1,0,0));
                    break;
                }
            }
            up=up.Normalized;
            // 座標面の基準は面へ射影します。天体どうしの向き（月の向こうの地球、ブラックホールの真後ろの太陽）は射影せず、
            // その向きのまま方位・仰角を足します（太陽は銀河面から z⊙ 上にあり、射影すると真後ろから 0.14° ずれた）。
            bool exact=key.Basis==CosmicViewBasis.TowardParent||key.Basis==CosmicViewBasis.LensToSun;
            reference=exact?reference.Normalized:(reference-up*CosmicVector.Dot(reference,up)).Normalized;
            double yaw=(key.Yaw+key.Drift*(u-k))*Math.PI/180,pitch=key.Pitch*Math.PI/180;
            // カメラの位置の向き（注視点から見た）: 基準を上の軸まわりに方位だけ回し、上へ仰角だけ傾けます。前方はその逆向き。
            if(key.Basis==CosmicViewBasis.TowardParent){
                // 照らされた側が見えるよう、方位を太陽の側へ回します（どちらへ回すかは今の太陽の向きで決まる）。
                CosmicVector sun=model.SunDirectionFromEarth(t);
                if(CosmicVector.Dot(AxisAngle(up,-yaw).Rotate(reference),sun)>CosmicVector.Dot(AxisAngle(up,yaw).Rotate(reference),sun)){yaw=-yaw;}
            }
            CosmicVector yawed=AxisAngle(up,yaw).Rotate(reference);
            CosmicVector lift=(up-yawed*CosmicVector.Dot(up,yawed)).Normalized;
            CosmicVector offset=pitch==0?yawed:(yawed*Math.Cos(pitch)+lift*Math.Sin(pitch)).Normalized;
            return Look(-offset,up);
        }

        /// <summary>前方 <paramref name="forward"/>（物体の +Z）と上 <paramref name="up"/> の回転（Unity の LookRotation と同じ規約、倍精度）。</summary>
        public static CosmicRotation Look(CosmicVector forward,CosmicVector up){
            CosmicVector f=forward.Normalized;
            CosmicVector r=CosmicVector.Cross(up,f);
            if(r.Length<1e-9){r=CosmicVector.Cross(Math.Abs(f.Y)<0.9?new CosmicVector(0,1,0):new CosmicVector(1,0,0),f);}
            r=r.Normalized;
            return CosmicRotation.FromAxes(r,CosmicVector.Cross(f,r));
        }

        public static CosmicRotation AxisAngle(CosmicVector axis,double radians){
            CosmicVector a=axis.Normalized*Math.Sin(radians*0.5);
            return new CosmicRotation(a.X,a.Y,a.Z,Math.Cos(radians*0.5));
        }

        public static CosmicRotation Multiply(CosmicRotation a,CosmicRotation b)=>new CosmicRotation(
            a.W*b.X+a.X*b.W+a.Y*b.Z-a.Z*b.Y,
            a.W*b.Y-a.X*b.Z+a.Y*b.W+a.Z*b.X,
            a.W*b.Z+a.X*b.Y-a.Y*b.X+a.Z*b.W,
            a.W*b.W-a.X*b.X-a.Y*b.Y-a.Z*b.Z);

        public static CosmicRotation Slerp(CosmicRotation a,CosmicRotation b,double t){
            double dot=a.X*b.X+a.Y*b.Y+a.Z*b.Z+a.W*b.W;
            double bx=b.X,by=b.Y,bz=b.Z,bw=b.W;
            if(dot<0){dot=-dot;bx=-bx;by=-by;bz=-bz;bw=-bw;}
            double wa,wb;
            if(dot>0.9995){wa=1-t;wb=t;}
            else{double theta=Math.Acos(dot),sin=Math.Sin(theta);wa=Math.Sin((1-t)*theta)/sin;wb=Math.Sin(t*theta)/sin;}
            double x=a.X*wa+bx*wb,y=a.Y*wa+by*wb,z=a.Z*wa+bz*wb,w=a.W*wa+bw*wb;
            double length=Math.Sqrt(x*x+y*y+z*z+w*w);
            return new CosmicRotation(x/length,y/length,z/length,w/length);
        }

        /// <summary>
        /// 表示の重み。体積（銀河・構造）はカメラがその外へ出てから現れます（中から見た体積が画面を覆わないため）。
        /// 光点は親の系の広がりが画面上で十分に大きいときだけ出します（遠くで光点が1画素に重なって明るい塊にならないため）。
        /// 軌道線と境界の殻は、その関係を説明する場面の前後だけ出します。
        /// </summary>
        /// <summary>観測可能な宇宙の体積を出し始める、中心からの距離（半径の何倍か）。他の構造は 1.05（外へ出てから）。</summary>
        public const double UniverseFadeStart=0.25;
        /// <summary>宇宙の網の点群を消す、観測可能な宇宙の中心からの距離（半径の何倍か。始めと終わり）。</summary>
        public const double WebPointsFadeStart=0.8,WebPointsFadeEnd=1.3;

        public static void EvaluateWeights(CosmicHierarchyModel model,CosmicHierarchyState state){
            int count=CosmicHierarchyCatalog.Count;
            double u=state.U;
            double pixelsPerRadian=540/Math.Tan(VerticalFovDegrees*Math.PI/360);
            for(int i=0;i<count;i++){
                CosmicNode node=CosmicHierarchyCatalog.All[i];
                double distance=Math.Max(CosmicMath.Difference(state.World[i],state.CameraPosition).Length,1e-3);
                float fade=1;
                if(node.Visual==CosmicNodeVisual.Galaxy){fade=(float)CosmicMath.SmoothStep(1.02,1.3,distance/node.Radius);}
                else if(node.Visual==CosmicNodeVisual.Structure||node.Visual==CosmicNodeVisual.Universe){
                    // 構造は、その段を親として説明する場面の手前から出します（まだ説明していない上の段が先に画面を占めないように）。
                    // 観測可能な宇宙は中にいるうちから出し、中で見た網目が外へ出ても同じ網目として続くようにします（外へ出てから現れると、
                    // 中の網の点と外から見た球が結びつかなかった。2026-10-06 のユーザー指摘）。
                    double first=FirstKeyWithParentLevel(node.Level);
                    double near=node.Visual==CosmicNodeVisual.Universe?UniverseFadeStart:1.05;
                    fade=(float)(CosmicMath.SmoothStep(near,1.6,distance/node.Radius)*CosmicMath.SmoothStep(first-0.9,first-0.4,u));
                }
                state.Fade[i]=fade;state.Emission[i]=1;state.Angle[i]=0;
                // 光点: 親の系の広がり（親の半径と、親から見た自分の距離の大きい方）が画面で 15〜40 画素以上のとき。
                int parent=model.Parent(i);
                double extent=node.Radius;
                if(parent>=0){
                    extent=Math.Max(CosmicHierarchyCatalog.All[parent].Radius,CosmicMath.Difference(state.World[i],state.World[parent]).Length);
                    double parentDistance=Math.Max(CosmicMath.Difference(state.World[parent],state.CameraPosition).Length,1e-3);
                    distance=Math.Min(distance,parentDistance);
                }
                double extentPixels=extent/distance*pixelsPerRadian;
                state.Glow[i]=(float)CosmicMath.SmoothStep(15,40,extentPixels);
                // 銀河団（印と団内の光）は、銀河団の段を説明する場面だけ出します（地球の近くから見ても見かけは大きいが、場面の主役ではない）。
                if(CosmicHierarchyCatalog.IsCluster(node.Id)){state.Glow[i]=(float)KeyWeight(u,key=>key.ParentLevel>=CosmicHierarchyCatalog.ClusterParentLevel);}
            }
            for(int line=0;line<CosmicHierarchyModel.OrbitLineCount;line++){
                int index=CosmicHierarchyModel.OrbitLineStateIndex(line);
                int bit=1<<line;
                state.Fade[index]=(float)KeyWeight(u,key=>(key.Lines&bit)!=0);state.Emission[index]=1;state.Glow[index]=0;
                state.Angle[index]=(float)model.OrbitLine(line,state.Time).Angle;
            }
            for(int shell=0;shell<CosmicHierarchyModel.ShellCount;shell++){
                int index=CosmicHierarchyModel.ShellStateIndex(shell);
                int bit=1<<shell;
                state.Fade[index]=(float)KeyWeight(u,key=>(key.Shells&bit)!=0);state.Emission[index]=1;state.Angle[index]=0;state.Glow[index]=0;
            }
            // 宇宙の網の点群は、観測可能な宇宙の外では消し、網目は体積に任せます。外からは 3 万点を見分けられず、光速の旅の復路で近づくと
            // 光行差で狭い範囲に集まった点が青白く飽和して、白い点の球になった（2026-10-06 のユーザー指摘）。
            int universe=CosmicHierarchyCatalog.IndexOf("ObservableUniverse");
            double universeDistance=CosmicMath.Difference(state.World[universe],state.CameraPosition).Length/CosmicHierarchyCatalog.All[universe].Radius;
            for(int cloud=0;cloud<CosmicHierarchyModel.CloudCount;cloud++){
                int index=CosmicHierarchyModel.CloudStateIndex(cloud);
                double fade=cloud==CosmicHierarchyModel.WebCloud?1-CosmicMath.SmoothStep(WebPointsFadeStart,WebPointsFadeEnd,universeDistance):1;
                state.Fade[index]=(float)fade;state.Emission[index]=1;state.Angle[index]=0;state.Glow[index]=0;
            }
        }

        /// <summary>段 <paramref name="level"/> を親として説明する最初の場面の番号（無ければ最後の場面）。</summary>
        public static int FirstKeyWithParentLevel(int level){
            for(int k=0;k<Keys.Length;k++){if(Keys[k].ParentLevel==level){return k;}}
            return Keys.Length-1;
        }

        /// <summary>u が [a, b] の内側で 1、両端の 0.35 段で滑らかに 0 へ。</summary>
        public static double Window(double u,double a,double b)=>CosmicMath.SmoothStep(a-0.35,a,u)*(1-CosmicMath.SmoothStep(b,b+0.35,u));
    }
}
