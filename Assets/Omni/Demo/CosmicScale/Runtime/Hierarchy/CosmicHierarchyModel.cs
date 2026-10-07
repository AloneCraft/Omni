using System;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>軌道線（CosmicOrbitLine）1本の配置。親ノードの中心からの相対で、楕円の中心・向き・長半径と、天体の現在の離心近点角。</summary>
    public struct CosmicOrbitLinePlacement{
        public CosmicVector Center;
        public CosmicRotation Rotation;
        public double SemiMajorAxis,AxisRatio,Angle;
    }

    /// <summary>境界の殻（CosmicBoundaryShell、「この範囲に属する」を示す）1つ。親ノードの中心に置き、楕円体の半軸（メートル）と向きを持ちます。</summary>
    public readonly struct CosmicShellPlacement{
        public readonly string Id,NodeId;
        public readonly CosmicVector Axes;
        public readonly CosmicRotation Rotation;
        public CosmicShellPlacement(string id,string nodeId,CosmicVector axes,CosmicRotation rotation){this.Id=id;this.NodeId=nodeId;this.Axes=axes;this.Rotation=rotation;}
        public double Radius=>Math.Max(this.Axes.X,Math.Max(this.Axes.Y,this.Axes.Z));
    }

    /// <summary>
    /// 階層の配置（時刻 T の純関数。T は J2000.0 からの秒）。全ノードの親は向きを持たない枠（ワールドの軸のまま）で、
    /// 子の位置は親の中心からの相対ベクトル（ワールドの軸、倍精度）を Logical へ書きます。ワールドの位置は親から順に Logical で足すので、
    /// 観測可能な宇宙の大きさ（4e26 m）の中でも月の位置は Logical の分解能のまま決まります（回転を合成しないので誤差が積み上がりません）。
    /// 各段の座標系（黄道・銀河・超銀河）は、相対ベクトルと天体の向きを作るときだけ使います（<see cref="CosmicFrames"/>）。
    /// 位置: 天体は太陽から見た赤経・赤緯・距離（J2000 の観測値）を太陽中心のベクトルにし、親との差を相対位置にします。
    /// 太陽・地球・月だけが時刻で動きます（太陽は銀河中心のまわり、地球は太陽のまわり、月は地球のまわり）。
    /// 観測可能な宇宙の中心は観測者（J2000 の太陽の位置）です。
    /// </summary>
    public sealed class CosmicHierarchyModel{
        public const int OrbitLineCount=3,ShellCount=4,CloudCount=4;
        /// <summary>
        /// 点群（内部構造）の Id・親ノード・半径（物体空間の 1 に当たるメートル）。恒星は太陽とともに動き、天の川は銀河の円盤の向き、
        /// 銀河と宇宙の網は観測可能な宇宙の中心（J2000 の観測者）に置きます。
        /// </summary>
        public static readonly string[] CloudIds={"StarCloud","MilkyWayCloud","GalaxyCloud","WebCloud"};
        /// <summary>宇宙の網の点群の番号（<see cref="CloudIds"/> の順）。</summary>
        public const int WebCloud=3;
        public static readonly string[] CloudParents={"Sun","MilkyWay","ObservableUniverse","ObservableUniverse"};
        public static readonly double[] CloudRadii={CosmicHierarchyCatalogData.StarCloudRadius,CosmicHierarchyCatalogData.MilkyWayCloudRadius,CosmicHierarchyCatalogData.GalaxyCloudRadius,CosmicHierarchyCatalogData.WebCloudRadius};
        public static int CloudStateIndex(int cloud)=>CosmicHierarchyCatalog.Count+OrbitLineCount+ShellCount+cloud;
        /// <summary>点群の向き（天の川の点群だけ円盤の向き、ほかはワールドの軸）。</summary>
        public CosmicRotation CloudRotation(int cloud)=>cloud==1?this.m_StaticRotation[this.m_MilkyWay]:CosmicRotation.Identity;
        /// <summary>軌道線の Id（親ノードの子に置きます）と親ノード。</summary>
        public static readonly string[] OrbitLineIds={"MoonOrbit","EarthOrbit","SunOrbit"};
        public static readonly string[] OrbitLineParents={"Earth","Sun","MilkyWay"};
        /// <summary>shader の global 配列の添字: ノード 0..N-1、軌道線、境界の殻の順。</summary>
        public static int OrbitLineStateIndex(int line)=>CosmicHierarchyCatalog.Count+line;
        public static int ShellStateIndex(int shell)=>CosmicHierarchyCatalog.Count+OrbitLineCount+shell;
        /// <summary>通過天体の枠（CosmicFlybyModel: 恒星 6、体積は VolumeLooks の順）の添字。</summary>
        public static int FlybyStateIndex(int slot)=>CosmicHierarchyCatalog.Count+OrbitLineCount+ShellCount+CloudCount+slot;
        public static int StateCount=>CosmicHierarchyCatalog.Count+OrbitLineCount+ShellCount+CloudCount+CosmicFlybyModel.SlotCount;

        private readonly int m_Count;
        private readonly int[] m_Parent;
        private readonly CosmicVector[] m_Heliocentric;
        private readonly CosmicVector[] m_StaticLocal;
        private readonly CosmicRotation[] m_StaticRotation;
        private readonly CosmicShellPlacement[] m_Shells;
        private readonly int m_Sun,m_Earth,m_Moon,m_MilkyWay,m_Saturn;
        private readonly CosmicVector m_GalacticNormal,m_SunRadial,m_SunTangent;
        private readonly double m_SunOrbitRadius;

        public static CosmicHierarchyModel Default=>s_Default??=new CosmicHierarchyModel();
        private static CosmicHierarchyModel s_Default;

        public CosmicHierarchyModel(){
            this.m_Count=CosmicHierarchyCatalog.Count;
            this.m_Parent=new int[this.m_Count];
            for(int i=0;i<this.m_Count;i++){
                this.m_Parent[i]=CosmicHierarchyCatalog.ParentIndex(i);
                if(this.m_Parent[i]>=i){throw new InvalidOperationException("親は子より前に並べてください: "+CosmicHierarchyCatalog.All[i].Id);}
            }
            this.m_Sun=Index("Sun");this.m_Earth=Index("Earth");this.m_Moon=Index("Moon");this.m_MilkyWay=Index("MilkyWay");this.m_Saturn=Index("Saturn");
            this.m_Heliocentric=new CosmicVector[this.m_Count];
            for(int i=0;i<this.m_Count;i++){
                CosmicNode node=CosmicHierarchyCatalog.All[i];
                if(node.HasSkyPosition){this.m_Heliocentric[i]=CosmicFrames.Heliocentric(node.RaDegrees,node.DecDegrees,node.DistanceMeters);}
            }
            // 銀河中心（いて座A*）: 公表された銀経・銀緯の方向に R0。
            CosmicVector toCenter=CosmicFrames.WorldFromGalactic.Transform(CosmicFrames.Galactic(CosmicHierarchyCatalog.SgrAL,CosmicHierarchyCatalog.SgrAB));
            CosmicVector center=toCenter*CosmicHierarchyCatalog.GalacticCenterDistance;
            this.m_Heliocentric[this.m_MilkyWay]=center;
            this.m_Heliocentric[Index("SgrA")]=center;
            // 銀河の円盤の法線: 北銀極をわずかに傾け、太陽が円盤の面から z⊙ だけ北にあるようにします（銀河座標の赤道面は いて座A* を厳密には通らないため）。
            // 法線 n は北銀極と銀河中心の方向 u の張る面の中で、n · (−u) = z⊙ / R0 となる単位ベクトルです。
            CosmicVector north=CosmicFrames.WorldFromGalactic.Transform(new CosmicVector(0,0,1));
            CosmicVector northPerpendicular=(north-toCenter*CosmicVector.Dot(north,toCenter)).Normalized;
            double sine=CosmicHierarchyCatalog.SunHeight/CosmicHierarchyCatalog.GalacticCenterDistance;
            this.m_GalacticNormal=(northPerpendicular*Math.Sqrt(1-sine*sine)-toCenter*sine).Normalized;
            CosmicVector sunFromCenter=-center;
            double height=CosmicVector.Dot(sunFromCenter,this.m_GalacticNormal);
            CosmicVector radial=sunFromCenter-this.m_GalacticNormal*height;
            this.m_SunOrbitRadius=radial.Length;
            this.m_SunRadial=radial.Normalized;
            // 銀河の回転の向き（銀経 90° の方向、円盤の面へ射影）。
            CosmicVector l90=CosmicFrames.WorldFromGalactic.Transform(CosmicFrames.Galactic(90,0));
            this.m_SunTangent=(l90-this.m_GalacticNormal*CosmicVector.Dot(l90,this.m_GalacticNormal)-this.m_SunRadial*CosmicVector.Dot(l90,this.m_SunRadial)).Normalized;
            this.SunHeightAboveDisk=height;
            // 局所銀河群の重心（推定）: 天の川の中心からアンドロメダへの線の上。
            int m31=Index("M31");
            this.m_Heliocentric[Index("LocalGroup")]=center+(this.m_Heliocentric[m31]-center)*CosmicHierarchyCatalog.LocalGroupBarycenterFraction;
            // おとめ座超銀河団の中心 = おとめ座銀河団、ラニアケアの中心 = グレートアトラクター（じょうぎ座銀河団）。
            this.m_Heliocentric[Index("VirgoSC")]=this.m_Heliocentric[Index("VirgoCluster")];
            this.m_Heliocentric[Index("Laniakea")]=this.m_Heliocentric[Index("Norma")];
            // うお座・くじら座超銀河団（推定）: 南銀極の方向、赤方偏移 0.06 に相当する約 250 Mpc。
            CosmicVector southPole=CosmicFrames.WorldFromGalactic.Transform(new CosmicVector(0,0,-1));
            this.m_Heliocentric[Index("PiscesCetusSC")]=southPole*(250*CosmicHierarchyCatalog.Megaparsec);
            // 複合体の中心（推定）: ラニアケアの中心とうお座・くじら座超銀河団の中点。
            this.m_Heliocentric[Index("PiscesCetus")]=(this.m_Heliocentric[Index("Laniakea")]+this.m_Heliocentric[Index("PiscesCetusSC")])*0.5;
            // 観測可能な宇宙の中心は観測者。
            this.m_Heliocentric[Index("ObservableUniverse")]=CosmicVector.Zero;
            this.m_StaticLocal=new CosmicVector[this.m_Count];
            for(int i=0;i<this.m_Count;i++){
                this.m_StaticLocal[i]=this.m_Parent[i]<0?CosmicVector.Zero:this.m_Heliocentric[i]-this.m_Heliocentric[this.m_Parent[i]];
            }
            this.m_StaticRotation=new CosmicRotation[this.m_Count];
            for(int i=0;i<this.m_Count;i++){this.m_StaticRotation[i]=this.StaticOrientation(CosmicHierarchyCatalog.All[i].Id);}
            // 天の川の座標系で、太陽の公転（銀河の回転）の向きに θ = atan2(z, x) が増えるなら +1。
            CosmicRotation disk=this.m_StaticRotation[this.m_MilkyWay];
            var inverse=new CosmicRotation(-disk.X,-disk.Y,-disk.Z,disk.W);
            CosmicVector radialLocal=inverse.Rotate(this.m_SunRadial),tangentLocal=inverse.Rotate(this.m_SunTangent);
            this.GalacticRotationSign=radialLocal.X*tangentLocal.Z-radialLocal.Z*tangentLocal.X>=0?1:-1;
            this.m_Shells=this.BuildShells();
        }

        public int Count=>this.m_Count;
        /// <summary>天の川の座標系（<see cref="CloudRotation"/>(1)）で、銀河の回転の向きに θ = atan2(z, x) が増えるなら +1、減るなら −1。</summary>
        public double GalacticRotationSign{get;}
        /// <summary>天の川の体積の向き: 静的な向きを、円盤の法線のまわりに腕の角度 <paramref name="armAngle"/>（θ が増える向きが正）だけ回したもの。</summary>
        public CosmicRotation MilkyWayBodyRotation(double armAngle){
            CosmicRotation r=this.m_StaticRotation[this.m_MilkyWay];
            return CosmicRotation.FromAxes(r.Rotate(new CosmicVector(Math.Cos(armAngle),0,Math.Sin(armAngle))),r.Rotate(new CosmicVector(0,1,0)));
        }
        public int Parent(int index)=>this.m_Parent[index];
        /// <summary>太陽の円盤の面からの高さ（メートル、構成の検査用）。</summary>
        public double SunHeightAboveDisk{get;}
        public double SunOrbitRadius=>this.m_SunOrbitRadius;
        public CosmicVector GalacticNormal=>this.m_GalacticNormal;
        public CosmicShellPlacement Shell(int index)=>this.m_Shells[index];
        /// <summary>太陽から見た J2000 の位置（ワールドの軸、メートル）。太陽・地球・月は J2000 の値です。</summary>
        public CosmicVector Heliocentric(int index)=>this.m_Heliocentric[index];

        private static int Index(string id){
            int i=CosmicHierarchyCatalog.IndexOf(id);
            if(i<0){throw new InvalidOperationException("階層のノードがありません: "+id);}
            return i;
        }

        /// <summary>時刻 T の親からの相対位置（ワールドの軸、メートル）。</summary>
        public CosmicVector LocalPosition(int index,double t){
            if(index==this.m_Sun){
                double phase=CosmicOrbit.SunGalacticPhase(t);
                CosmicVector inPlane=this.m_SunRadial*Math.Cos(phase)+this.m_SunTangent*Math.Sin(phase);
                return this.m_GalacticNormal*this.SunHeightAboveDisk+inPlane*this.m_SunOrbitRadius;
            }
            if(index==this.m_Earth){return CosmicFrames.WorldFromEcliptic.Transform(CosmicOrbit.Earth(t).Position);}
            if(index==this.m_Moon){return CosmicFrames.WorldFromEcliptic.Transform(CosmicOrbit.Moon(t).Position);}
            if(index==this.m_Saturn){return CosmicFrames.WorldFromEcliptic.Transform(CosmicOrbit.Saturn(t).Position);}
            return this.m_StaticLocal[index];
        }

        /// <summary>時刻 T のノードの向き（ワールドの軸）。地球は自転（グリニッジ恒星時）、月は地球へ同じ面を向けます。</summary>
        public CosmicRotation Rotation(int index,double t){
            if(index==this.m_Earth){
                double theta=CosmicOrbit.Degrees(CosmicOrbit.GreenwichSiderealDegrees(t));
                CosmicVector greenwich=CosmicFrames.WorldFromEquatorial.Transform(new CosmicVector(Math.Cos(theta),Math.Sin(theta),0));
                CosmicVector pole=CosmicFrames.WorldFromEquatorial.Transform(new CosmicVector(0,0,1));
                return CosmicRotation.FromAxes(greenwich,pole);
            }
            if(index==this.m_Moon){
                CosmicVector toEarth=-this.LocalPosition(this.m_Moon,t);
                return CosmicRotation.FromAxes(toEarth,CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(0,0,1)));
            }
            if(index==this.m_Saturn){
                // 自転軸（物体の Y）を IAU の極へ向けます。環は物体の赤道面（XZ）にあるので、環の傾き（約 27°）もこれで決まります。
                CosmicVector pole=CosmicFrames.WorldFromEquatorial.Transform(CosmicOrbit.SaturnPoleEquatorial);
                CosmicVector right=CosmicVector.Cross(pole,CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(0,0,1))).Normalized;
                return CosmicRotation.FromAxes(right,pole);
            }
            return this.m_StaticRotation[index];
        }

        /// <summary>全ノードのワールド位置（Logical、親から順に相対位置を足す）。</summary>
        public void WorldPositions(double t,L.Vector3[] result){
            if(result==null||result.Length<this.m_Count){throw new ArgumentException("結果の配列が短すぎます。",nameof(result));}
            for(int i=0;i<this.m_Count;i++){
                L.Vector3 local=CosmicMath.Vector(this.LocalPosition(i,t));
                result[i]=this.m_Parent[i]<0?local:CosmicMath.Add(result[this.m_Parent[i]],local);
            }
        }

        public L.Vector3 WorldPosition(int index,double t){
            L.Vector3 position=CosmicMath.Vector(this.LocalPosition(index,t));
            for(int p=this.m_Parent[index];p>=0;p=this.m_Parent[p]){position=CosmicMath.Add(position,CosmicMath.Vector(this.LocalPosition(p,t)));}
            return position;
        }

        /// <summary>軌道線の配置（親ノードの中心からの相対）。0 = 月、1 = 地球、2 = 太陽。</summary>
        public CosmicOrbitLinePlacement OrbitLine(int line,double t){
            if(line==2){
                // 太陽の銀河の公転（円）: 中心は円盤の面から z⊙ の高さ、向きは角運動量（銀河は北銀極から見て時計回り）。
                return Line(this.m_GalacticNormal*this.SunHeightAboveDisk,this.m_SunRadial,this.m_SunTangent,this.m_SunOrbitRadius,1,CosmicOrbit.SunGalacticPhase(t));
            }
            CosmicOrbitState s=line==0?CosmicOrbit.Moon(t):CosmicOrbit.Earth(t);
            CosmicMatrix3 w=CosmicFrames.WorldFromEcliptic;
            return Line(w.Transform(s.Center),w.Transform(s.P),w.Transform(s.Q),s.SemiMajorAxis,s.AxisRatio,s.EccentricAnomaly);
        }

        private static CosmicOrbitLinePlacement Line(CosmicVector center,CosmicVector p,CosmicVector q,double a,double ratio,double angle){
            // 物体の X = 近点の向き、Y = 角運動量の向き（右手系の P × Q。ワールドは左手系なので成分の外積の符号を反転）、Z = Q。
            CosmicVector normal=-CosmicVector.Cross(p,q);
            return new CosmicOrbitLinePlacement{Center=center,Rotation=CosmicRotation.FromAxes(p,normal),SemiMajorAxis=a,AxisRatio=ratio,Angle=angle};
        }

        /// <summary>主光源の向き（地球から太陽へ、ワールド）。月・地球の照明（満ち欠け）に使います。</summary>
        public CosmicVector SunDirectionFromEarth(double t)=>(-this.LocalPosition(this.m_Earth,t)).Normalized;

        private CosmicRotation StaticOrientation(string id){
            CosmicMatrix3 sg=CosmicFrames.WorldFromSupergalactic;
            CosmicVector sgNorth=sg.Transform(new CosmicVector(0,0,1));
            CosmicVector Helio(string node)=>this.m_Heliocentric[Index(node)];
            switch(id){
                case "Sun":return CosmicRotation.FromAxes(CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(1,0,0)),CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(0,0,1)));
                // 天の川: 円盤の法線と、J2000 の太陽の向き。
                case "MilkyWay":return CosmicRotation.FromAxes(this.m_SunRadial,this.m_GalacticNormal);
                // いて座A*: 自転軸の向きは観測で決まっていない（EHT は地球から見て傾きが小さいことを示唆）。太陽の方向から 30° 傾けた推定値。
                case "SgrA":return CosmicRotation.FromAxes(this.m_SunTangent,(this.m_SunRadial*Math.Cos(CosmicOrbit.Degrees(30))+this.m_GalacticNormal*Math.Sin(CosmicOrbit.Degrees(30))));
                // 円盤銀河の傾き i と長軸の位置角 PA（度）: M31 は i=77°, PA=38°、M33 は i=55°, PA=23°、LMC は i=35°, PA=170°。
                case "M31":return Disk(Index(id),77,38);
                case "M33":return Disk(Index(id),55,23);
                case "LMC":return Disk(Index(id),35,170);
                case "SMC":return Disk(Index(id),60,45);
                // 超銀河団は超銀河面に沿って平たく、長い向きは局所銀河群の方向（推定）。
                case "VirgoSC":return CosmicRotation.FromAxes(Helio("LocalGroup")-Helio("VirgoCluster"),sgNorth);
                case "Laniakea":return CosmicRotation.FromAxes(Helio("VirgoCluster")-Helio("Norma"),sgNorth);
                // 複合体: 長い軸はラニアケアからうお座・くじら座超銀河団へ（推定）。
                case "PiscesCetus":return CosmicRotation.FromAxes(Helio("PiscesCetusSC")-Helio("Laniakea"),sgNorth);
                default:return CosmicRotation.Identity;
            }
        }

        /// <summary>傾き i・位置角 PA（度）の円盤の向き（物体の X = 長軸、Y = 円盤の法線）。手前に来る側は観測で区別しないので推定です。</summary>
        private CosmicRotation Disk(int index,double inclination,double positionAngle){
            CosmicNode node=CosmicHierarchyCatalog.All[index];
            CosmicVector los=CosmicFrames.Equatorial(node.RaDegrees,node.DecDegrees);
            var pole=new CosmicVector(0,0,1);
            CosmicVector northSky=(pole-los*CosmicVector.Dot(pole,los)).Normalized;
            CosmicVector eastSky=CosmicVector.Cross(pole,los).Normalized;
            double pa=CosmicOrbit.Degrees(positionAngle),i=CosmicOrbit.Degrees(inclination);
            CosmicVector major=northSky*Math.Cos(pa)+eastSky*Math.Sin(pa);
            CosmicVector minor=northSky*-Math.Sin(pa)+eastSky*Math.Cos(pa);
            CosmicVector normal=los*-Math.Cos(i)+minor*Math.Sin(i);
            CosmicMatrix3 w=CosmicFrames.WorldFromEquatorial;
            return CosmicRotation.FromAxes(w.Transform(major),w.Transform(normal));
        }

        private CosmicShellPlacement[] BuildShells(){
            double r(string id)=>CosmicHierarchyCatalog.Find(id).Radius;
            double mpc=CosmicHierarchyCatalog.Megaparsec;
            return new[]{
                // 局所銀河群: ゼロ速度面の球（Karachentsev et al. 2009）。
                new CosmicShellPlacement("LocalGroupBoundary","LocalGroup",new CosmicVector(1,1,1)*CosmicHierarchyCatalog.LocalGroupZeroVelocityRadius,CosmicRotation.Identity),
                // おとめ座超銀河団: 超銀河面に沿った扁平な楕円体（形は推定）。
                new CosmicShellPlacement("VirgoSCBoundary","VirgoSC",new CosmicVector(1,0.35,0.6)*r("VirgoSC"),this.m_StaticRotation[Index("VirgoSC")]),
                // ラニアケア: 直径 160 Mpc の球で概略（実際の形は不規則）。
                new CosmicShellPlacement("LaniakeaBoundary","Laniakea",new CosmicVector(1,1,1)*r("Laniakea"),this.m_StaticRotation[Index("Laniakea")]),
                // 複合体: 長さは公表値（約10億光年）、幅はラニアケアを含むよう広げた推定値。
                new CosmicShellPlacement("PiscesCetusBoundary","PiscesCetus",new CosmicVector(r("PiscesCetus"),85*mpc,85*mpc),this.m_StaticRotation[Index("PiscesCetus")]),
            };
        }
    }
}
