using System;
using System.Collections.Generic;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    public enum CosmicFlybyKind{Star,Nebula,Galaxy}

    /// <summary>通過天体の種類（数密度、明るさ、大きさ、見た目の型）。数密度は太陽の近くの銀河面（恒星・星雲、個/pc³）。</summary>
    public sealed class CosmicFlybyClass{
        public readonly string Id;
        public readonly CosmicFlybyKind Kind;
        public readonly double Density;
        /// <summary>V 等級の絶対等級の平均と広がり（恒星）。</summary>
        public readonly double Magnitude,Spread;
        /// <summary>表面温度（K、恒星の色）。</summary>
        public readonly float Temperature;
        /// <summary>銀河面からの厚さ（kpc）。</summary>
        public readonly double ScaleHeight;
        /// <summary>銀河の中心の膨らみ（バルジ）にもいる古い星か。</summary>
        public readonly bool InBulge;
        /// <summary>直径の範囲（pc、星雲）。</summary>
        public readonly double DiameterMin,DiameterMax;
        /// <summary>見た目の型（<see cref="CosmicFlybyModel.VolumeLooks"/> の番号、恒星は -1）。</summary>
        public readonly int Variant;
        /// <summary>恒星の円盤の見かけの大きさの倍率（拡大の演出。巨星・超巨星は大きく、白色矮星は小さく）。</summary>
        public readonly double DiskScale;
        public CosmicFlybyClass(string id,CosmicFlybyKind kind,double density,double magnitude,double spread,float temperature,double scaleHeight,bool inBulge,double diameterMin,double diameterMax,int variant,double diskScale=1){
            this.Id=id;this.Kind=kind;this.Density=density;this.Magnitude=magnitude;this.Spread=spread;this.Temperature=temperature;this.ScaleHeight=scaleHeight;this.InBulge=inBulge;
            this.DiameterMin=diameterMin;this.DiameterMax=diameterMax;this.Variant=variant;this.DiskScale=diskScale;
        }
    }

    /// <summary>1 つの通過（カメラの経路のそばの天体）。位置は錨のノードからの相対ベクトル（ワールドの軸、m）。</summary>
    public struct CosmicFlybyEvent{
        public int Class;
        public double U;
        public int Anchor;
        public double OffsetX,OffsetY,OffsetZ;
        /// <summary>カメラの経路への最接近の距離（m、置いたときの経路で測った値）。</summary>
        public double Closest;
        /// <summary>目に留まりうる再生位置の範囲（U ± Window、u）。毎フレームの判定をこの範囲の天体だけにします。</summary>
        public double Window;
        public double AbsoluteMagnitude,Diameter;
        public double RotationX,RotationY,RotationZ,RotationW;
        public CosmicFlybyEvent(int cls,double u,double window,int anchor,CosmicVector offset,double closest,double absoluteMagnitude,double diameter,CosmicRotation rotation){
            this.Class=cls;this.U=u;this.Window=window;this.Anchor=anchor;this.OffsetX=offset.X;this.OffsetY=offset.Y;this.OffsetZ=offset.Z;this.Closest=closest;
            this.AbsoluteMagnitude=absoluteMagnitude;this.Diameter=diameter;this.RotationX=rotation.X;this.RotationY=rotation.Y;this.RotationZ=rotation.Z;this.RotationW=rotation.W;
        }
        public CosmicFlybyClass Info=>CosmicFlybyModel.Classes[this.Class];
        public CosmicVector Offset=>new CosmicVector(this.OffsetX,this.OffsetY,this.OffsetZ);
        public CosmicRotation Rotation=>new CosmicRotation(this.RotationX,this.RotationY,this.RotationZ,this.RotationW);
    }

    /// <summary>今の画面で目に留まる通過天体（<see cref="CosmicFlybyModel"/> の一覧の番号、ワールド位置、目に留まる度合い）。</summary>
    public readonly struct CosmicFlybyView{
        public readonly int Event;
        public readonly L.Vector3 Position;
        public readonly double Score;
        /// <summary>描いている半径（m、恒星は拡大した円盤）。ラベルを円盤の外に置くために使います。</summary>
        public readonly double Radius;
        public CosmicFlybyView(int e,L.Vector3 position,double score,double radius){this.Event=e;this.Position=position;this.Score=score;this.Radius=radius;}
    }

    /// <summary>
    /// 点群の中を進むカメラのそばを通る天体（2026-10-03 のユーザーの要望: めったにないがたまにある、恒星として確率的にあり得る距離で、銀河や星雲も）。純関数。
    /// 目に留まる天体: 画面の端（視線から 45°）に来たとき、恒星は見かけで <see cref="StarNotableMagnitude"/> 等より明るい（夜空で最も明るい星の仲間）、
    /// 星雲・銀河は角度で <see cref="NotableAngle"/> rad 以上。カメラは毎秒、注視点までの距離の約 0.4 倍進むので、目に留まる距離（恒星はその明るさに見える距離、
    /// 星雲・銀河はその角度に見える距離）が <see cref="VisibleSeconds"/> 秒にカメラが進む距離より短いと、1 フレームで通り過ぎて見えません。
    /// その条件を満たす距離の筒の中に実際の数密度で天体を置き（ポアソン分布、再生ごとの種）、最接近の距離は筒の断面に一様に引くので確率的にあり得る距離です。
    /// 観測で分かっている範囲には置きません（実在のカタログと食い違うため）: 太陽から見て 6.5 等より明るい恒星（エール輝星カタログ）、天の川から見て
    /// 2MRS の限界より明るい銀河と局所銀河群の中の M_V &lt; −8 の銀河、太陽から 1.5 kpc 以内の星雲。数密度は概略値（推定）です。
    /// 2MRS の実在の銀河も経路のそばを通るかを調べましたが、この速さで目に留まるものはありませんでした（2026-10-03 の試算）。
    /// </summary>
    public static class CosmicFlybyModel{
        /// <summary>
        /// 恒星の枠の数（<see cref="Classes"/> の先頭の恒星の型の数、型ごとに 1 つ）。恒星は球（CosmicScale の恒星の見た目）で描き、円盤は拡大して見せます
        /// （2026-10-05 のユーザー判断。物理どおりの距離では円盤は 1 画素に届かない）。
        /// </summary>
        public const int StarSlots=12;
        /// <summary>
        /// 恒星の円盤の見かけの半径（画素、基準 1080p）: 目に留まる度合い（1 等に対する明るさの比）の 0.3 乗に比例、上限あり。
        /// 1 等で 6 画素、100 倍で約 24 画素、1 万倍で約 95 画素（型ごとの表面の模様とコロナが見える大きさ。基準 2 画素・1/4 乗では 20 画素に届かなかった）。
        /// </summary>
        public const double StarDiskBasePixels=6.0,StarDiskMinPixels=1.0,StarDiskMaxPixels=120.0,StarDiskExponent=0.3;
        public static double StarDiskPixels(CosmicFlybyClass cls,double score)=>
            Math.Clamp(StarDiskBasePixels*cls.DiskScale*Math.Pow(Math.Max(score,0),StarDiskExponent),StarDiskMinPixels,StarDiskMaxPixels);
        /// <summary>体積の枠の見た目（CosmicScaleLooks の Id）。0..5 星雲、6..9 銀河。</summary>
        /// <remarks>
        /// 矮小不規則銀河は不規則銀河と同じ見た目（大マゼラン雲）の枠を使います。2026-10-07 に土星のノードを足したとき、シェーダーへ渡す状態の数が上限
        /// （COSMIC_MAX_BODIES = 64）を 1 つ超えたので、ほぼ同じ形だった「Barnard」の枠を外しました。
        /// </remarks>
        public static readonly string[] VolumeLooks={"Ring","CatsEye","Helix","Crab","Orion","Eagle",CosmicCatalog.AnchorId,"LMC","IC1101"};
        public static int SlotCount=>StarSlots+VolumeLooks.Length;
        /// <summary>
        /// 目に留まる条件。見えている時間の下限 0.3 秒（18 フレーム）は、0.5 秒では銀河が一度も出ず、0.2 秒では 60 回に 1 回だった試算から、
        /// 点の星でも気づける長さとして決めた値です（2026-10-03）。
        /// </summary>
        public const double StarNotableMagnitude=1.0,NotableAngle=0.035,VisibleSeconds=0.3;
        /// <summary>経路を調べる刻み（u）。</summary>
        public const double PathStep=0.005;
        /// <summary>天の川の点群の露出（CosmicPointCloudShading の基準の等級、MilkyWayCloud と同じ値）。通過する恒星の明るさもこれで決めます。</summary>
        public const double StarExposureAbsolute=-3,StarExposureBias=2,StarExposureFloor=6.5,StarExposureCap=16.4;
        public const double BrightStarCatalogLimit=6.5,GalaxySurveyLimitV=14.5,KnownLocalGroupMagnitude=-8,NebulaKnownRadiusPc=1500;
        /// <summary>銀河の光度関数（Schechter、V 等級、h = 0.674 の概略値）。</summary>
        public const double GalaxyPhiStar=0.0016,GalaxyMStar=-21.0,GalaxyAlpha=-1.25,GalaxyMagnitudeMin=-23,GalaxyMagnitudeMax=-8,GalaxyMagnitudeStep=0.5;
        /// <summary>銀河の直径（L* の銀河で 30 kpc、L^0.3）。</summary>
        public static double GalaxyDiameter(double magnitude)=>30*CosmicHierarchyCatalog.Kiloparsec*Math.Pow(10,-0.12*(magnitude-GalaxyMStar));

        public static readonly CosmicFlybyClass[] Classes={
            // 恒星（太陽の近くの銀河面の数密度、個/pc³、概略値）。
            new CosmicFlybyClass("star.o",CosmicFlybyKind.Star,2.5e-8,-4.8,0.6,38000,0.09,false,0,0,-1,1.4),
            new CosmicFlybyClass("star.b",CosmicFlybyKind.Star,1.0e-4,-0.8,1.0,16000,0.09,false,0,0,-1,1.3),
            new CosmicFlybyClass("star.a",CosmicFlybyKind.Star,5.0e-4,1.6,0.6,8800,0.3,false,0,0,-1,1.1),
            new CosmicFlybyClass("star.f",CosmicFlybyKind.Star,3.0e-3,3.3,0.6,6600,0.3,false,0,0,-1,1.0),
            new CosmicFlybyClass("star.g",CosmicFlybyKind.Star,7.0e-3,5.0,0.6,5700,0.3,true,0,0,-1,1.0),
            new CosmicFlybyClass("star.k",CosmicFlybyKind.Star,1.4e-2,6.8,0.8,4600,0.3,true,0,0,-1,0.95),
            new CosmicFlybyClass("star.m",CosmicFlybyKind.Star,6.0e-2,11.0,2.0,3300,0.3,true,0,0,-1,0.8),
            new CosmicFlybyClass("star.kgiant",CosmicFlybyKind.Star,4.0e-4,0.7,0.6,4600,0.3,true,0,0,-1,1.6),
            new CosmicFlybyClass("star.mgiant",CosmicFlybyKind.Star,3.0e-5,-0.6,0.8,3500,0.3,true,0,0,-1,1.8),
            new CosmicFlybyClass("star.bsupergiant",CosmicFlybyKind.Star,5.0e-8,-6.5,0.8,15000,0.09,false,0,0,-1,2.4),
            new CosmicFlybyClass("star.rsupergiant",CosmicFlybyKind.Star,5.0e-8,-5.5,0.8,3600,0.09,false,0,0,-1,2.8),
            new CosmicFlybyClass("star.wd",CosmicFlybyKind.Star,5.0e-3,12.0,1.0,10000,0.3,true,0,0,-1,0.6),
            // 星雲（個/pc³、直径 pc）。惑星状星雲は約 7e-9（Frew 2008 の局所の数密度）を形で分けます。
            new CosmicFlybyClass("nebula.ring",CosmicFlybyKind.Nebula,2.8e-9,0,0,0,0.2,false,0.2,1.0,0),
            new CosmicFlybyClass("nebula.bipolar",CosmicFlybyKind.Nebula,2.4e-9,0,0,0,0.2,false,0.2,1.0,1),
            new CosmicFlybyClass("nebula.helix",CosmicFlybyKind.Nebula,1.8e-9,0,0,0,0.2,false,0.3,1.2,2),
            new CosmicFlybyClass("nebula.remnant",CosmicFlybyKind.Nebula,1.0e-8,0,0,0,0.09,false,5,40,3),
            new CosmicFlybyClass("nebula.hii",CosmicFlybyKind.Nebula,1.5e-7,0,0,0,0.05,false,2,30,4),
            new CosmicFlybyClass("nebula.pillars",CosmicFlybyKind.Nebula,1.0e-7,0,0,0,0.05,false,3,40,5),
            // 銀河（確率で置くもの。形の割合は明るさで分けます）。
            new CosmicFlybyClass("galaxy.spiral",CosmicFlybyKind.Galaxy,0,0,0,0,0,false,0,0,6),
            new CosmicFlybyClass("galaxy.irregular",CosmicFlybyKind.Galaxy,0,0,0,0,0,false,0,0,7),
            new CosmicFlybyClass("galaxy.dwarf",CosmicFlybyKind.Galaxy,0,0,0,0,0,false,0,0,7),
            new CosmicFlybyClass("galaxy.elliptical",CosmicFlybyKind.Galaxy,0,0,0,0,0,false,0,0,8),
            new CosmicFlybyClass("galaxy.dwarfelliptical",CosmicFlybyKind.Galaxy,0,0,0,0,0,false,0,0,8),
        };
        public static int ClassIndex(string id){for(int i=0;i<Classes.Length;i++){if(Classes[i].Id==id){return i;}}return -1;}

        /// <summary>カメラと注視点の距離 D（m）での恒星の基準の等級（明るさ 1 の見かけの等級）。</summary>
        public static double StarReference(double distance){
            double pc=Math.Max(distance,1)/CosmicHierarchyCatalog.Parsec;
            return Math.Clamp(StarExposureAbsolute+5*Math.Log10(pc)-5+StarExposureBias,StarExposureFloor,StarExposureCap);
        }

        /// <summary>見かけの等級（距離 m）。</summary>
        public static double Apparent(double absoluteMagnitude,double distance)=>absoluteMagnitude+5*Math.Log10(Math.Max(distance,1e-3)/CosmicHierarchyCatalog.Parsec)-5;

        /// <summary>目に留まる距離（m）: 恒星は見かけで <see cref="StarNotableMagnitude"/> 等になる距離、星雲・銀河は角度 <see cref="NotableAngle"/> になる距離。</summary>
        public static double NotableRange(CosmicFlybyKind kind,double magnitude,double diameter)=>
            kind==CosmicFlybyKind.Star?10*CosmicHierarchyCatalog.Parsec*Math.Pow(10,(StarNotableMagnitude-magnitude)/5):diameter/NotableAngle;

        /// <summary>天の川の中の相対的な数密度（太陽の近くの銀河面 = 1）。円盤（指数、スケール長 2.6 kpc）とバルジ（古い星だけ）。</summary>
        public static double MilkyWayDensity(double radiusKpc,double heightKpc,double sphericalKpc,CosmicFlybyClass cls){
            double r0=CosmicHierarchyCatalog.GalacticCenterDistance/CosmicHierarchyCatalog.Kiloparsec;
            double edge=1-Smooth(15,20,radiusKpc);
            double disk=Math.Exp(-(radiusKpc-r0)/2.6)*Math.Exp(-Math.Abs(heightKpc)/cls.ScaleHeight)*edge;
            double bulge=cls.InBulge?50*Math.Exp(-sphericalKpc/0.4):0;
            return disk+bulge;
        }

        /// <summary>銀河の数の密度の倍率（宇宙の平均 = 1）。局所銀河群の中 80、おとめ座超銀河団 3、ラニアケア 1.5（概略値）。天の川のまわり（半径の 3 倍）は 0。</summary>
        public static double GalaxyOverdensity(L.Vector3[] world,L.Vector3 position){
            double Inside(string id,double radius){int i=CosmicHierarchyCatalog.IndexOf(id);return CosmicMath.Difference(position,world[i]).Length/radius;}
            if(Inside("MilkyWay",CosmicHierarchyCatalog.Find("MilkyWay").Radius*3)<1){return 0;}
            if(Inside("LocalGroup",CosmicHierarchyCatalog.LocalGroupZeroVelocityRadius)<1){return 80;}
            if(Inside("VirgoSC",CosmicHierarchyCatalog.Find("VirgoSC").Radius)<1){return 3;}
            if(Inside("Laniakea",CosmicHierarchyCatalog.Find("Laniakea").Radius)<1){return 1.5;}
            return 1;
        }

        /// <summary>銀河の光度関数（Schechter、1 等あたり 個/Mpc³）。</summary>
        public static double GalaxyLuminosityFunction(double magnitude){
            double x=Math.Pow(10,0.4*(GalaxyMStar-magnitude));
            return 0.4*Math.Log(10)*GalaxyPhiStar*Math.Pow(x,GalaxyAlpha+1)*Math.Exp(-x);
        }

        /// <summary>経路の1刻み（u0..u1）のカメラの位置（観測可能な宇宙のノードから）、進む向き、距離、注視点までの距離 D、速さ（m/秒、自動再生）。</summary>
        public readonly struct PathStepInfo{
            public readonly double U0,U1;
            public readonly CosmicVector Start,End,Direction;
            public readonly double Length,Distance,Speed;
            public readonly int Anchor;
            public PathStepInfo(double u0,double u1,CosmicVector start,CosmicVector end,double distance,int anchor){
                this.U0=u0;this.U1=u1;this.Start=start;this.End=end;CosmicVector d=end-start;this.Length=d.Length;this.Direction=this.Length>0?d/this.Length:CosmicVector.Zero;
                this.Distance=distance;this.Anchor=anchor;
                double seconds=CosmicHierarchyShot.SegmentSeconds((int)Math.Floor(u0),CosmicHierarchyDirector.SegmentSeconds)*(u1-u0);
                this.Speed=seconds>0?this.Length/seconds:0;
            }
        }

        /// <summary>カメラの経路（<paramref name="time"/> の配置、ドラッグなし）。位置は観測可能な宇宙のノード（ワールドの原点の役）からの相対ベクトル。</summary>
        public static List<PathStepInfo> Path(CosmicHierarchyModel model,double time,out L.Vector3[] world){
            var steps=new List<PathStepInfo>();
            var state=new CosmicHierarchyState();
            var next=new CosmicHierarchyState();
            int root=CosmicHierarchyCatalog.IndexOf("ObservableUniverse");
            double maxU=CosmicHierarchyShot.MaxU;
            CosmicHierarchyShot.Evaluate(model,0,time,0,0,state);
            world=(L.Vector3[])state.World.Clone();
            for(double u=0;u<maxU-1e-9;u+=PathStep){
                double u1=Math.Min(u+PathStep,maxU);
                CosmicHierarchyShot.Evaluate(model,u1,time,0,0,next);
                int anchor=CosmicHierarchyCatalog.IndexOf(CosmicHierarchyShot.Keys[(int)Math.Round(0.5*(u+u1))].Pivot);
                steps.Add(new PathStepInfo(u,u1,CosmicMath.Difference(state.CameraPosition,state.World[root]),CosmicMath.Difference(next.CameraPosition,next.World[root]),state.Distance,anchor));
                (state,next)=(next,state);
            }
            return steps;
        }

        /// <summary>
        /// 確率で置く通過天体を生成します（<paramref name="seed"/> が同じなら同じ結果）。経路（<see cref="Path"/>）を u = 0..最後まで調べ、
        /// 刻みごと・種類ごとの期待値からポアソン分布で数を引きます。突入（最後の場面の後）には置きません。経路は時刻でほとんど変わらないので
        /// （位置は錨のノードからの相対で持つ）、再生ごとに引き直すときは同じ経路を使えます。
        /// </summary>
        public static List<CosmicFlybyEvent> Generate(CosmicHierarchyModel model,List<PathStepInfo> path,L.Vector3[] world,int seed){
            var random=new Random(seed);
            var events=new List<CosmicFlybyEvent>();
            int root=CosmicHierarchyCatalog.IndexOf("ObservableUniverse"),milkyWay=CosmicHierarchyCatalog.IndexOf("MilkyWay"),sun=CosmicHierarchyCatalog.IndexOf("Sun");
            CosmicVector center=CosmicMath.Difference(world[milkyWay],world[root]),sunPosition=CosmicMath.Difference(world[sun],world[root]);
            var anchors=new CosmicVector[world.Length];
            for(int i=0;i<world.Length;i++){anchors[i]=CosmicMath.Difference(world[i],world[root]);}
            CosmicRotation disk=model.CloudRotation(1);
            var inverseDisk=new CosmicRotation(-disk.X,-disk.Y,-disk.Z,disk.W);
            double pc=CosmicHierarchyCatalog.Parsec,mpc=CosmicHierarchyCatalog.Megaparsec;
            foreach(PathStepInfo step in path){
                if(step.Length<=0||step.Speed<=0){continue;}
                double minimumRange=VisibleSeconds*step.Speed;
                // カメラのすぐそば（注視点までの距離の 0.1% 未満）は置きません（画面いっぱいの光の塊になるため）。
                double floor=1e-3*step.Distance;
                CosmicVector local=inverseDisk.Rotate(step.Start-center)/CosmicHierarchyCatalog.Kiloparsec;
                double radiusKpc=Math.Sqrt(local.X*local.X+local.Z*local.Z),heightKpc=local.Y,sphericalKpc=local.Length;
                for(int c=0;c<Classes.Length;c++){
                    CosmicFlybyClass cls=Classes[c];
                    if(cls.Kind==CosmicFlybyKind.Star){
                        double density=cls.Density*MilkyWayDensity(radiusKpc,heightKpc,sphericalKpc,cls);
                        if(density<=0){continue;}
                        // 明るさを 5 つの区間に分け、それぞれ目に留まる距離までの筒で期待値を求めます。
                        for(int j=0;j<5;j++){
                            // 区間の中の明るさの揺らぎを先に足し、目に留まる距離もその明るさで求めます（後から足すと、暗い側に揺れた星が範囲の外に置かれた）。
                            double magnitude=cls.Magnitude+cls.Spread*(j-2)*0.8+cls.Spread*0.4*(random.NextDouble()-0.5);
                            double weight=j==2?0.38:(j==1||j==3)?0.24:0.07;
                            double range=NotableRange(CosmicFlybyKind.Star,magnitude,0);
                            if(range<minimumRange){continue;}
                            double bHigh=range/Math.Sqrt(2);
                            if(bHigh<=floor){continue;}
                            double lambda=density*weight/(pc*pc*pc)*Math.PI*(bHigh*bHigh-floor*floor)*step.Length;
                            Sample(random,lambda,events,step,floor,bHigh,c,magnitude,0,sunPosition,anchors);
                        }
                    }else if(cls.Kind==CosmicFlybyKind.Nebula){
                        double density=cls.Density*MilkyWayDensity(radiusKpc,heightKpc,sphericalKpc,cls);
                        if(density<=0){continue;}
                        double total=0;for(int k=0;k<4;k++){total+=Math.Pow(cls.DiameterMax/cls.DiameterMin,-1.5*(k+0.5)/4);}
                        for(int j=0;j<4;j++){
                            double diameter=cls.DiameterMin*Math.Pow(cls.DiameterMax/cls.DiameterMin,(j+0.5)/4)*pc;
                            double range=NotableRange(CosmicFlybyKind.Nebula,0,diameter);
                            if(range<minimumRange){continue;}
                            double bLow=Math.Max(floor,0.75*diameter),bHigh=range/Math.Sqrt(2);
                            if(bHigh<=bLow){continue;}
                            // 大きい星雲ほど少ない（直径の対数の 4 区間に、直径の −1.5 乗の重みを合計 1 で配る）。
                            double weight=Math.Pow(cls.DiameterMax/cls.DiameterMin,-1.5*(j+0.5)/4)/total;
                            double lambda=density*weight/(pc*pc*pc)*Math.PI*(bHigh*bHigh-bLow*bLow)*step.Length;
                            Sample(random,lambda,events,step,bLow,bHigh,c,0,diameter,sunPosition,anchors);
                        }
                    }
                }
                L.Vector3 camera=CosmicMath.Offset(world[root],step.Start);
                double overdensity=GalaxyOverdensity(world,camera);
                if(overdensity<=0){continue;}
                for(double magnitude=GalaxyMagnitudeMin;magnitude<=GalaxyMagnitudeMax+1e-9;magnitude+=GalaxyMagnitudeStep){
                    double diameter=GalaxyDiameter(magnitude);
                    double range=NotableRange(CosmicFlybyKind.Galaxy,magnitude,diameter);
                    if(range<minimumRange){continue;}
                    double bLow=Math.Max(floor,0.75*diameter),bHigh=range/Math.Sqrt(2);
                    if(bHigh<=bLow){continue;}
                    double density=GalaxyLuminosityFunction(magnitude)*GalaxyMagnitudeStep*overdensity/(mpc*mpc*mpc);
                    double lambda=density*Math.PI*(bHigh*bHigh-bLow*bLow)*step.Length;
                    double pick=random.NextDouble();
                    string id=magnitude<-18?(pick<0.6?"galaxy.spiral":pick<0.75?"galaxy.irregular":"galaxy.elliptical"):(pick<0.5?"galaxy.dwarf":"galaxy.dwarfelliptical");
                    Sample(random,lambda,events,step,bLow,bHigh,ClassIndex(id),magnitude,diameter,sunPosition,anchors);
                }
            }
            events.Sort((a,b)=>a.U.CompareTo(b.U));
            return events;
        }

        private static void Sample(Random random,double lambda,List<CosmicFlybyEvent> events,PathStepInfo step,double bLow,double bHigh,int cls,double magnitude,double diameter,CosmicVector sunPosition,CosmicVector[] anchors){
            int count=Poisson(random,lambda);
            for(int n=0;n<count;n++){
                double f=random.NextDouble();
                double b=Math.Sqrt(bLow*bLow+random.NextDouble()*(bHigh*bHigh-bLow*bLow));
                double azimuth=random.NextDouble()*2*Math.PI;
                CosmicVector e1=CosmicVector.Cross(step.Direction,Math.Abs(step.Direction.Y)<0.9?new CosmicVector(0,1,0):new CosmicVector(1,0,0)).Normalized;
                CosmicVector e2=CosmicVector.Cross(step.Direction,e1);
                CosmicVector position=step.Start*(1-f)+step.End*f+(e1*Math.Cos(azimuth)+e2*Math.Sin(azimuth))*b;
                CosmicFlybyClass info=Classes[cls];
                // 観測で分かっている範囲には置きません。
                double sunDistance=(position-sunPosition).Length;
                if(info.Kind==CosmicFlybyKind.Star&&Apparent(magnitude,sunDistance)<=BrightStarCatalogLimit){continue;}
                if(info.Kind==CosmicFlybyKind.Nebula&&sunDistance<NebulaKnownRadiusPc*CosmicHierarchyCatalog.Parsec){continue;}
                if(info.Kind==CosmicFlybyKind.Galaxy){
                    if(Apparent(magnitude,sunDistance)<=GalaxySurveyLimitV){continue;}
                    if(sunDistance<1.5*CosmicHierarchyCatalog.Megaparsec&&magnitude<KnownLocalGroupMagnitude){continue;}
                }
                // 位置は錨（その場面の注視点のノード）からの相対位置で持ち、錨とともに動かします（太陽の近くの星は太陽とともに銀河を回る）。
                double range=NotableRange(info.Kind,magnitude,diameter);
                double secondsPerU=CosmicHierarchyShot.SegmentSeconds((int)Math.Floor(step.U0),CosmicHierarchyDirector.SegmentSeconds);
                double window=Math.Min(1.0,1.5*range/Math.Max(step.Speed*secondsPerU,1e-30));
                events.Add(new CosmicFlybyEvent(cls,step.U0+f*(step.U1-step.U0),window,step.Anchor,position-anchors[step.Anchor],b,magnitude,diameter,RandomRotation(random)));
            }
        }

        private static CosmicRotation RandomRotation(Random random){
            var axis=new CosmicVector(random.NextDouble()*2-1,random.NextDouble()*2-1,random.NextDouble()*2-1);
            return axis.Length>1e-6?CosmicHierarchyShot.AxisAngle(axis.Normalized,random.NextDouble()*2*Math.PI):CosmicRotation.Identity;
        }

        private static int Poisson(Random random,double lambda){
            if(lambda<=0){return 0;}
            if(lambda>30){return Math.Max(0,(int)Math.Round(lambda+Math.Sqrt(lambda)*Gaussian(random)));}
            double limit=Math.Exp(-lambda),p=1;int k=0;
            do{k++;p*=random.NextDouble();}while(p>limit);
            return k-1;
        }

        private static double Gaussian(Random random){
            double u1=1-random.NextDouble(),u2=random.NextDouble();
            return Math.Sqrt(-2*Math.Log(u1))*Math.Cos(2*Math.PI*u2);
        }

        private static double Smooth(double a,double b,double x){double t=Math.Clamp((x-a)/(b-a),0,1);return t*t*(3-2*t);}

        /// <summary>今の状態での、通過天体のワールド位置（錨のノード + 相対位置）。</summary>
        public static L.Vector3 WorldPosition(CosmicFlybyEvent flyby,L.Vector3[] world)=>CosmicMath.Offset(world[flyby.Anchor],flyby.Offset);
    }
}
