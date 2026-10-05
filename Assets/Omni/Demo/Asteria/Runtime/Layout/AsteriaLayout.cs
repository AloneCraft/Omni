using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>惑星の地表の区域の種類。HLSL（Shaders/Common/AsteriaLayout.hlsl）と Python の基準実装と同じ番号です。</summary>
    public enum AsteriaZone{
        Sea=0,
        Land=1,
        EquatorialBelt=2,
        Meridian=3,
        PolarHub=4,
        CentralCity=5,
        MegaCanyon=6,
        CrystalField=7,
        LayeredCity=8,
        OceanRing=9,
        SpirePlaza=10,
    }

    /// <summary>ある方向の区域と、区（L8）の稼働の有無・明るさのゆらぎ。</summary>
    public readonly struct AsteriaSurfaceSample{
        public readonly AsteriaZone Zone;
        /// <summary>区が今も稼働して灯りがともるか（区の約 25%）。</summary>
        public readonly bool Active;
        /// <summary>区ごとの明るさのゆらぎ [0,1)。</summary>
        public readonly double Tone;

        public AsteriaSurfaceSample(AsteriaZone zone,bool active,double tone){this.Zone=zone;this.Active=active;this.Tone=tone;}
    }

    /// <summary>
    /// 決定論的な整数ハッシュ（PCG 由来、uint32）。C#・HLSL・Python で同じ値を返します。
    /// 遠景の灯りと近景の建物を同じ規則から出すための土台です（Asteria の地表・都市・リング）。
    /// </summary>
    public static class AsteriaHash{
        /// <summary>PCG の 1 段。</summary>
        public static uint Pcg(uint v){
            unchecked{
                v=v*747796405u+2891336453u;
                uint w=((v>>(int)((v>>28)+4u))^v)*277803737u;
                return (w>>22)^w;
            }
        }

        /// <summary>4 つの整数をまとめたハッシュ。順番に意味があります（面、x、y、種 など）。</summary>
        public static uint Hash4(uint a,uint b,uint c,uint d){
            return Pcg(a^Pcg(b^Pcg(c^Pcg(d))));
        }

        /// <summary>ハッシュを [0,1) の実数へ（上位 24bit を使う。float へ戻しても厳密）。</summary>
        public static double Unit(uint h)=>(h>>8)*(1.0/16777216.0);
    }

    /// <summary>
    /// 立方体球の面と、等角補正（tan）した面内座標 [-1,1]、整数の区画。
    /// 面の番号: 0 +X、1 -X、2 +Y、3 -Y、4 +Z、5 -Z。+X が経度 0°（子午線）、+Z が北極。
    /// </summary>
    public static class AsteriaCube{
        /// <summary>単位方向 → 面と等角の面内座標。</summary>
        public static void Face(double x,double y,double z,out int face,out double a,out double b){
            double ax=Math.Abs(x),ay=Math.Abs(y),az=Math.Abs(z);
            double u,v;
            if(ax>=ay&&ax>=az){
                if(x>0){face=0;u=y/ax;v=z/ax;}else{face=1;u=-y/ax;v=z/ax;}
            }else if(ay>=az){
                if(y>0){face=2;u=-x/ay;v=z/ay;}else{face=3;u=x/ay;v=z/ay;}
            }else{
                if(z>0){face=4;u=y/az;v=-x/az;}else{face=5;u=y/az;v=x/az;}
            }
            a=Math.Atan(u)*(4/Math.PI);
            b=Math.Atan(v)*(4/Math.PI);
        }

        /// <summary>面と等角の面内座標 → 単位方向（Face の逆）。</summary>
        public static void Direction(int face,double a,double b,out double x,out double y,out double z){
            double u=Math.Tan(a*(Math.PI/4)),v=Math.Tan(b*(Math.PI/4));
            switch(face){
                case 0:x=1;y=u;z=v;break;
                case 1:x=-1;y=-u;z=v;break;
                case 2:x=-u;y=1;z=v;break;
                case 3:x=u;y=-1;z=v;break;
                case 4:x=-v;y=u;z=1;break;
                case 5:x=v;y=u;z=-1;break;
                default:throw new ArgumentOutOfRangeException(nameof(face));
            }
            double n=Math.Sqrt(x*x+y*y+z*z);
            x/=n;y/=n;z/=n;
        }

        /// <summary>階層 level の区画の番号と、区画の中の位置 [0,1]。</summary>
        public static void Cell(double a,double b,int level,out long ix,out long iy,out double fx,out double fy){
            long n=1L<<level;
            ix=Math.Clamp((long)Math.Floor((a+1)*0.5*n),0,n-1);
            iy=Math.Clamp((long)Math.Floor((b+1)*0.5*n),0,n-1);
            fx=(a+1)*0.5*n-ix;
            fy=(b+1)*0.5*n-iy;
        }

        /// <summary>緯度・経度（度）→ 単位方向。</summary>
        public static void FromLatLon(double latitudeDeg,double longitudeDeg,out double x,out double y,out double z){
            double lat=latitudeDeg*(Math.PI/180),lon=longitudeDeg*(Math.PI/180);
            x=Math.Cos(lat)*Math.Cos(lon);
            y=Math.Cos(lat)*Math.Sin(lon);
            z=Math.Sin(lat);
        }
    }

    /// <summary>3 次元の値ノイズと fBm（格子点の整数ハッシュを smoothstep で補間）。HLSL と Python も同じ式です。</summary>
    public static class AsteriaNoise{
        /// <summary>値ノイズ [0,1)。</summary>
        public static double Value(double px,double py,double pz,uint seed){
            double fx0=Math.Floor(px),fy0=Math.Floor(py),fz0=Math.Floor(pz);
            long ix=(long)fx0,iy=(long)fy0,iz=(long)fz0;
            double fx=px-fx0,fy=py-fy0,fz=pz-fz0;
            double wx=fx*fx*(3-2*fx),wy=fy*fy*(3-2*fy),wz=fz*fz*(3-2*fz);
            double total=0;
            for(int dx=0;dx<2;dx++){
                for(int dy=0;dy<2;dy++){
                    for(int dz=0;dz<2;dz++){
                        uint h=AsteriaHash.Hash4(unchecked((uint)(ix+dx)),unchecked((uint)(iy+dy)),unchecked((uint)(iz+dz)),seed);
                        double w=(dx==1?wx:1-wx)*(dy==1?wy:1-wy)*(dz==1?wz:1-wz);
                        total+=AsteriaHash.Unit(h)*w;
                    }
                }
            }
            return total;
        }

        /// <summary>単位方向の fBm（振幅は半分ずつ、周波数は 2 倍ずつ、オクターブごとに 17 ずらす）。値はおよそ [0,1)。</summary>
        public static double Fbm(double x,double y,double z,double frequency,int octaves,uint seed){
            double total=0,amplitude=0.5,norm=0;
            for(int o=0;o<octaves;o++){
                double f=frequency*(1<<o);
                total+=amplitude*Value(x*f+17.0*o,y*f+17.0*o,z*f+17.0*o,unchecked(seed+1013u*(uint)o));
                norm+=amplitude;
                amplitude*=0.5;
            }
            return total/norm;
        }
    }

    /// <summary>
    /// 惑星の区域の規則（基準実装は 仕様/Asteria/blender/asteria_layout.py）。寸法表から作り、方向ごとに区域を返します。
    /// 地表のシェーダー（遠景の色・灯り）、高さ源、都市の生成器が同じ規則を使うので、距離で表現を切り替えても位置がずれません。
    /// </summary>
    public sealed class AsteriaLayout{
        private readonly struct Circle{
            public readonly double X,Y,Z,Radius;
            public Circle(double latitudeDeg,double longitudeDeg,double radius){
                AsteriaCube.FromLatLon(latitudeDeg,longitudeDeg,out this.X,out this.Y,out this.Z);
                this.Radius=radius;
            }
        }

        private readonly struct Arc{
            public readonly double Ax,Ay,Az,Bx,By,Bz,Nx,Ny,Nz;
            public Arc(double lat0,double lon0,double lat1,double lon1){
                AsteriaCube.FromLatLon(lat0,lon0,out this.Ax,out this.Ay,out this.Az);
                AsteriaCube.FromLatLon(lat1,lon1,out this.Bx,out this.By,out this.Bz);
                Cross(this.Ax,this.Ay,this.Az,this.Bx,this.By,this.Bz,out double nx,out double ny,out double nz);
                double n=Math.Sqrt(nx*nx+ny*ny+nz*nz);
                this.Nx=nx/n;this.Ny=ny/n;this.Nz=nz/n;
            }
        }

        private readonly double radius;
        private readonly uint seed;
        private readonly int coastLevel;
        private readonly double continentFrequency,seaThreshold,crystalFrequency,crystalThreshold,activeFraction;
        private readonly int continentOctaves;
        private readonly double regionalFrequency,regionalLow,regionalHigh;
        private readonly int regionalOctaves;
        private double[] continentGrid,crystalGrid;
        private readonly Circle artificialSea;
        private readonly Circle[] crystalFields;
        private readonly double beltHalfAngle;
        private readonly double meridianHalfWidth;
        private readonly double meridianNx,meridianNy,meridianNz,meridianCx,meridianCy,meridianCz;
        private readonly double hubRadius,southRadius;
        private readonly Circle spire;
        private readonly double plazaRadius;
        private readonly Circle layered;
        private readonly Arc[] canyon;
        private readonly double[] canyonStart;
        private readonly double canyonHalfWidth,canyonFloorHalf,canyonStep,canyonRun,canyonLandMargin;
        private readonly int canyonSteps;
        private readonly Circle[] oceanRings;
        private readonly double oceanRingHalfWidth;

        /// <summary>中央都市区（スパイアのまわりの高層の区域）の半径（m）。基準実装と同じ固定値です。</summary>
        public const double CentralCityRadius=150000;

        /// <summary>寸法表から規則を作ります。</summary>
        public AsteriaLayout(AsteriaWorld world){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            this.radius=world.PlanetRadius;
            this.seed=world.Seed;
            AsteriaNode sp=world.Node("surfacePattern");
            this.coastLevel=sp.Integer("coastCellLevel");
            this.continentFrequency=sp.Number("continentFrequency");
            this.continentOctaves=sp.Integer("continentOctaves");
            this.seaThreshold=sp.Number("seaThreshold");
            this.crystalFrequency=sp.Number("crystalFrequency");
            this.crystalThreshold=sp.Number("crystalThreshold");
            this.activeFraction=sp.Number("activeDistrictFraction");
            this.regionalFrequency=sp.Number("regionalFrequency");
            this.regionalOctaves=sp.Integer("regionalOctaves");
            double[] contrast=sp.Numbers("regionalContrast");
            if(contrast.Length!=2||!(contrast[1]>contrast[0])){throw new FormatException("surfacePattern.regionalContrast は [下限, 上限] の 2 つの数です。");}
            this.regionalLow=contrast[0];this.regionalHigh=contrast[1];
            AsteriaNode lm=world.Node("landmarks");
            AsteriaNode sea=lm.Child("artificialSea");
            this.artificialSea=new Circle(sea.Number("latitudeDeg"),sea.Number("longitudeDeg"),sea.Number("radius"));
            var crystals=new List<Circle>();
            foreach(AsteriaNode c in lm.Children("crystalFields")){crystals.Add(new Circle(c.Number("latitudeDeg"),c.Number("longitudeDeg"),c.Number("radius")));}
            this.crystalFields=crystals.ToArray();
            AsteriaNode ms=world.Node("megastructures");
            this.beltHalfAngle=ms.Child("equatorialBelt").Number("width")/2/this.radius;
            AsteriaNode mer=ms.Child("meridian");
            this.meridianHalfWidth=mer.Number("width")/2;
            double lon=mer.Number("longitudeDeg");
            AsteriaCube.FromLatLon(0,lon+90,out this.meridianNx,out this.meridianNy,out this.meridianNz);
            AsteriaCube.FromLatLon(0,lon,out this.meridianCx,out this.meridianCy,out this.meridianCz);
            this.hubRadius=ms.Child("polarHub").Number("diameter")/2;
            this.southRadius=ms.Child("southPolarNode").Number("diameter")/2;
            AsteriaNode cs=lm.Child("centralSpire");
            this.spire=new Circle(cs.Number("latitudeDeg"),cs.Number("longitudeDeg"),CentralCityRadius);
            double[] plaza=cs.Numbers("plazaRingRadii");
            this.plazaRadius=plaza[plaza.Length-1];
            AsteriaNode lc=lm.Child("layeredCity");
            this.layered=new Circle(lc.Number("latitudeDeg"),lc.Number("longitudeDeg"),lc.Number("radius"));
            AsteriaNode mc=lm.Child("megaCanyon");
            IReadOnlyList<AsteriaNode> path=mc.Children("path");
            this.canyon=new Arc[path.Count-1];
            for(int i=0;i<this.canyon.Length;i++){
                this.canyon[i]=new Arc(path[i].Number("latitudeDeg"),path[i].Number("longitudeDeg"),path[i+1].Number("latitudeDeg"),path[i+1].Number("longitudeDeg"));
            }
            this.canyonStart=new double[this.canyon.Length];
            for(int i=1;i<this.canyon.Length;i++){
                Arc previous=this.canyon[i-1];
                this.canyonStart[i]=this.canyonStart[i-1]+Angle(previous.Ax,previous.Ay,previous.Az,previous.Bx,previous.By,previous.Bz)*this.radius;
            }
            this.canyonHalfWidth=mc.Number("width")/2;
            this.canyonFloorHalf=mc.Number("floorWidth")/2;
            this.canyonLandMargin=mc.Number("landMargin");
            this.canyonStep=mc.Number("wallTerraceSpacing");
            this.canyonSteps=(int)Math.Round(mc.Number("depth")/this.canyonStep);
            if(this.canyonSteps<1||!(this.canyonFloorHalf<this.canyonHalfWidth)){throw new FormatException("megaCanyon の depth・wallTerraceSpacing・floorWidth・width が段丘になりません。");}
            this.canyonRun=(this.canyonHalfWidth-this.canyonFloorHalf)/this.canyonSteps;
            var rings=new List<Circle>();
            foreach(AsteriaNode r in lm.Children("oceanRings")){rings.Add(new Circle(r.Number("latitudeDeg"),r.Number("longitudeDeg"),r.Number("diameter")/2));}
            this.oceanRings=rings.ToArray();
            this.oceanRingHalfWidth=lm.Child("oceanRingSection").Number("width")/2;
        }

        /// <summary>海岸と結晶の格子の階層（L7、区画の 1 辺 約 80 km）。</summary>
        public int CoastCellLevel=>this.coastLevel;
        /// <summary>海岸と結晶の格子の区画の 1 辺（m、等角の立方体面の近似。距離の換算に使う）。</summary>
        public double CoastCellSize=>this.radius*(Math.PI/2)/(1L<<this.coastLevel);
        /// <summary>海と陸を分ける大陸の値のしきい値（これより小さいと海）。</summary>
        public double SeaThreshold=>this.seaThreshold;
        /// <summary>結晶地帯の値のしきい値（これより大きい陸が結晶地帯）。</summary>
        public double CrystalThreshold=>this.crystalThreshold;
        /// <summary>惑星の半径（m）。</summary>
        public double Radius=>this.radius;
        /// <summary>乱数の種。</summary>
        public uint Seed=>this.seed;
        /// <summary>今も稼働する区の割合。</summary>
        public double ActiveFraction=>this.activeFraction;
        /// <summary>赤道の環状都市帯の半幅（ラジアン）。</summary>
        public double BeltHalfAngle=>this.beltHalfAngle;
        /// <summary>子午線の超大構造の半幅（m）。</summary>
        public double MeridianHalfWidth=>this.meridianHalfWidth;
        /// <summary>北極の中枢と南極の節点の半径（m）。</summary>
        public double HubRadius=>this.hubRadius;
        public double SouthNodeRadius=>this.southRadius;
        /// <summary>広場の外周の半径（m）。</summary>
        public double PlazaRadius=>this.plazaRadius;
        /// <summary>メガキャニオンの半幅（m）。</summary>
        public double CanyonHalfWidth=>this.canyonHalfWidth;
        /// <summary>峡谷の回廊（造成された陸）の、縁から外への幅（m、寸法表の landMargin）。</summary>
        public double CanyonLandMargin=>this.canyonLandMargin;

        /// <summary>
        /// 峡谷の回廊（中心線から半幅 + landMargin まで）の縁までの符号付きの距離（m、回廊の中が正）。回廊は造成された陸で、
        /// 経路が海や岸をまたいでも峡谷は陸に掘ります（海底からさらに掘ると、高さが高さ源の上限 ±6,000 m を超えた）。
        /// 陸と海の判定は、岸までの距離とこの距離の大きい方で決めます（高さ源・地表のシェーダー・区域で同じ）。
        /// </summary>
        public double CanyonCorridorSignedDistance(double x,double y,double z){
            return this.canyonHalfWidth+this.canyonLandMargin-this.CanyonDistance(x,y,z);
        }

        /// <summary>メガキャニオンの谷底の半幅（m）。</summary>
        public double CanyonFloorHalfWidth=>this.canyonFloorHalf;
        /// <summary>峡谷の段の高さ（m、寸法表の wallTerraceSpacing）。</summary>
        public double CanyonStep=>this.canyonStep;
        /// <summary>峡谷の段の数（深さ ÷ 段の高さ）。</summary>
        public int CanyonSteps=>this.canyonSteps;
        /// <summary>峡谷の段の奥行き（m）。縁から谷底の縁までを段の数で割った値（設計図 S07 と同じ）。</summary>
        public double CanyonRun=>this.canyonRun;
        /// <summary>縁の壁（設計図 S07）の、縁からの隙間と厚さ（m）。壁は縁の外 20〜220 m。</summary>
        public const double CanyonRimWallGap=20,CanyonRimWallThickness=200;
        /// <summary>地形を段の下の角を結ぶ斜面より下げる深さ（m）。近景の段のメッシュが地形に埋もれないようにします。</summary>
        public const double CanyonTerrainClearance=1;
        /// <summary>
        /// 縁の壁の下の斜面を、壁の外側の面から内へ寄せる距離（m）と、最初の段の下で地形を余分に下げる深さ（m）。
        /// 地表 LOD の格子（地上で約 50〜100 m）は斜面の折れ目を直線でつなぐので、外側の折れ目からは格子 1 つ分外まで凹み、
        /// 内側の折れ目（壁の内側の面）からは格子 1 つ分内まで真の形より上に出ます（急な斜面の傾き × 格子 / 4、格子 100 m で約 90 m）。
        /// 斜面を壁の外側の面から 100 m 内で始め、最初の段の下を 100 m 余分に下げて、どちらも壁と段のメッシュの下に収めます。
        /// 斜面を壁の外側の面のちょうど下から始めた版は、壁の外のふもとが格子の間隔で波打って凹みました（2026-10-05 撮影）。
        /// </summary>
        public const double CanyonTerrainRimInset=100,CanyonTerrainRimExtra=100;
        /// <summary>地形が峡谷のために下がり始める、中心線からの距離（m、縁の壁の外側の面から CanyonTerrainRimInset 内）。</summary>
        public double CanyonTerrainHalfWidth=>this.canyonHalfWidth+CanyonRimWallGap+CanyonRimWallThickness-CanyonTerrainRimInset;

        /// <summary>
        /// 設計の段の深さ（m、縁から、正）。中心線からの距離 distance の点の、設計図 S07 の断面: 縁（距離 = 半幅）で最初の段の壁が垂直に下がり、
        /// 段の上（踏み面）は段の奥行きごとに一定、最後の段は谷底へつながります。近景の段のメッシュと建物の足元に使います。
        /// </summary>
        public double CanyonTreadDepth(double distance){
            double x=(this.canyonHalfWidth-distance)/this.canyonRun;
            if(!(x>0)){return 0;}
            return Math.Min(this.canyonSteps,Math.Floor(x)+1)*this.canyonStep;
        }

        /// <summary>
        /// 地形（地表 LOD の高さ源）の峡谷の深さ（m、縁から、正）。段そのものは地形に持たせず、段の下の角（段の壁のふもと）を結ぶ斜面より
        /// CanyonTerrainClearance だけ下にします（谷底は段の数 × 段の高さ + 下げた深さ）。縁で最初の段の下まで下がる斜面は、縁の壁（縁の外 20〜220 m）の
        /// 真下（壁の外側の面から CanyonTerrainRimInset 内から、内側の面まで）に置き、壁が隠します。最初の段の下は CanyonTerrainRimExtra だけ余分に下げ、
        /// 余分は谷底へ向かって 0 にします（谷底と最後の段は地形が描くので、高さを変えない）。縁に幅 24 m の急斜面を置いた版は、
        /// 階層 14 の格子で縁がのこぎり状に見えました（壁の外に出ていたため）。段は近景のメッシュ（AsteriaCanyon）が正確な形で上に重ね、遠くでは地表のシェーダーが段の帯として塗ります。
        /// 段の形を地形に持たせると、帯域制限の幅がパッチの階層ごとに違い、隣り合うパッチの境で高さが段の半分ほど食い違ってスカートが板のように見えました。
        /// </summary>
        public double CanyonTerrainDepth(double distance){
            double fromRim=this.canyonHalfWidth-distance;
            double inner=-CanyonRimWallGap,outer=-(CanyonRimWallGap+CanyonRimWallThickness)+CanyonTerrainRimInset;
            // 余分の深さ: 縁から谷底の始まり（最後の段の壁のふもと）へ向かって CanyonTerrainRimExtra から 0 へ
            double floorStart=(this.canyonSteps-1)*this.canyonRun;
            double extra=CanyonTerrainRimExtra*Math.Clamp((floorStart-Math.Max(fromRim,0))/floorStart,0,1);
            double top=this.canyonStep+CanyonTerrainClearance+CanyonTerrainRimExtra;
            if(fromRim<=outer){return 0;}
            if(fromRim<inner){return top*(fromRim-outer)/(inner-outer);}
            if(fromRim<=0){return top;}
            // 段の壁のふもと（x = k で深さ (k+1) × 段の高さ）を結ぶ斜面
            return Math.Min(this.canyonSteps*this.canyonStep,this.canyonStep*(fromRim/this.canyonRun+1))+CanyonTerrainClearance+extra;
        }
        /// <summary>海上のリング施設の断面の半幅（m）。</summary>
        public double OceanRingHalfWidth=>this.oceanRingHalfWidth;

        /// <summary>配置の座標での円の中心（単位方向）と半径（m）。shader の global 配列とテストに使います。</summary>
        public readonly struct Disc{
            public readonly double X,Y,Z,Radius;
            public Disc(double x,double y,double z,double radius){this.X=x;this.Y=y;this.Z=z;this.Radius=radius;}
        }

        /// <summary>配置の座標での大円の弧（両端の単位方向）。</summary>
        public readonly struct ArcEnds{
            public readonly double Ax,Ay,Az,Bx,By,Bz;
            public ArcEnds(double ax,double ay,double az,double bx,double by,double bz){this.Ax=ax;this.Ay=ay;this.Az=az;this.Bx=bx;this.By=by;this.Bz=bz;}
        }

        public Disc ArtificialSea=>ToDisc(this.artificialSea);
        public Disc Spire=>ToDisc(this.spire);
        public Disc Layered=>ToDisc(this.layered);
        public Disc[] CrystalFields=>Array.ConvertAll(this.crystalFields,ToDisc);
        public Disc[] OceanRings=>Array.ConvertAll(this.oceanRings,ToDisc);
        public ArcEnds[] CanyonArcs=>Array.ConvertAll(this.canyon,a=>new ArcEnds(a.Ax,a.Ay,a.Az,a.Bx,a.By,a.Bz));
        /// <summary>峡谷の弧ごとの、経路の始点から弧の始点までの長さ（m）。</summary>
        public double[] CanyonArcStarts=>(double[])this.canyonStart.Clone();
        /// <summary>峡谷の経路の全長（m）。</summary>
        public double CanyonLength{
            get{
                Arc last=this.canyon[this.canyon.Length-1];
                return this.canyonStart[this.canyon.Length-1]+Angle(last.Ax,last.Ay,last.Az,last.Bx,last.By,last.Bz)*this.radius;
            }
        }

        /// <summary>
        /// 峡谷の経路に沿った長さ along（m、0 〜 CanyonLength）の中心線上の点（配置の座標の単位方向）と、経路の進む向き（単位の接線）。
        /// 弧の境では次の弧を使います。
        /// </summary>
        public void CanyonPoint(double along,out double x,out double y,out double z,out double tx,out double ty,out double tz){
            int i=this.canyon.Length-1;
            while(i>0&&along<this.canyonStart[i]){i--;}
            Arc arc=this.canyon[i];
            double theta=(along-this.canyonStart[i])/this.radius;
            // 弧の面の中での回転（a から b へ）。n = a × b / |a × b|、b⊥ = n × a
            Cross(arc.Ax,arc.Ay,arc.Az,arc.Bx,arc.By,arc.Bz,out double nx,out double ny,out double nz);
            double nl=Math.Sqrt(nx*nx+ny*ny+nz*nz);
            nx/=nl;ny/=nl;nz/=nl;
            Cross(nx,ny,nz,arc.Ax,arc.Ay,arc.Az,out double px,out double py,out double pz);
            double c=Math.Cos(theta),s=Math.Sin(theta);
            x=arc.Ax*c+px*s;y=arc.Ay*c+py*s;z=arc.Az*c+pz*s;
            tx=-arc.Ax*s+px*c;ty=-arc.Ay*s+py*c;tz=-arc.Az*s+pz*c;
        }

        /// <summary>
        /// 方向（配置の座標の単位方向）から峡谷の中心線へ下ろした足の、経路に沿った長さ（m、0 〜 CanyonLength に寄せる）と、中心線までの距離（m）。
        /// 最も近い弧で測ります（地表のシェーダーの AsteriaClassify と同じ）。
        /// </summary>
        public double CanyonProject(double x,double y,double z,out double along){
            double best=double.PositiveInfinity;
            along=0;
            for(int i=0;i<this.canyon.Length;i++){
                Arc arc=this.canyon[i];
                double d=AngleToArc(x,y,z,arc)*this.radius;
                if(!(d<best)){continue;}
                best=d;
                double s=x*arc.Nx+y*arc.Ny+z*arc.Nz;
                double fx=x-s*arc.Nx,fy=y-s*arc.Ny,fz=z-s*arc.Nz;
                Cross(arc.Ax,arc.Ay,arc.Az,fx,fy,fz,out double cx,out double cy,out double cz);
                double theta=Math.Atan2(cx*arc.Nx+cy*arc.Ny+cz*arc.Nz,arc.Ax*fx+arc.Ay*fy+arc.Az*fz);
                double length=Angle(arc.Ax,arc.Ay,arc.Az,arc.Bx,arc.By,arc.Bz);
                along=this.canyonStart[i]+Math.Clamp(theta,0,length)*this.radius;
            }
            return best;
        }
        private static Disc ToDisc(Circle c)=>new Disc(c.X,c.Y,c.Z,c.Radius);

        /// <summary>メガキャニオンの中心線までの距離（m、配置の座標の単位方向）。</summary>
        public double CanyonDistance(double x,double y,double z){
            double best=double.PositiveInfinity;
            foreach(Arc arc in this.canyon){best=Math.Min(best,AngleToArc(x,y,z,arc)*this.radius);}
            return best;
        }

        /// <summary>子午線の中心線までの距離（m）。子午線のある半球（経度 0° 側）でなければ無限大。</summary>
        public double MeridianDistance(double x,double y,double z){
            if(x*this.meridianCx+y*this.meridianCy+z*this.meridianCz<=0){return double.PositiveInfinity;}
            double s=Math.Clamp(x*this.meridianNx+y*this.meridianNy+z*this.meridianNz,-1,1);
            return Math.Abs(Math.Asin(s))*this.radius;
        }

        /// <summary>2 点の間の大円の距離（m、配置の座標の単位方向）。</summary>
        public double Distance(double x,double y,double z,Disc to)=>Angle(x,y,z,to.X,to.Y,to.Z)*this.radius;

        /// <summary>
        /// 海岸と結晶の格子（L7 の格子点、6 面 × (n+1)²、添字は (面 × (n+1) + iy) × (n+1) + ix）を、初めて使うときに計算します。
        /// 大陸と結晶の fBm を格子点だけで評価し、点の値は三角形ごとの線形補間（TriangleField）で求めます。
        /// 面の境の格子点は隣の面と同じ方向なので、場は面をまたいで連続します。
        /// </summary>
        private void EnsureGrids(){
            if(this.continentGrid!=null){return;}
            int n=1<<this.coastLevel,m=n+1;
            var continent=new double[6*m*m];
            var crystal=new double[6*m*m];
            for(int face=0;face<6;face++){
                for(int iy=0;iy<=n;iy++){
                    for(int ix=0;ix<=n;ix++){
                        AsteriaCube.Direction(face,(double)ix/n*2-1,(double)iy/n*2-1,out double x,out double y,out double z);
                        int i=(face*m+iy)*m+ix;
                        continent[i]=AsteriaNoise.Fbm(x,y,z,this.continentFrequency,this.continentOctaves,this.seed^0x5EAu);
                        crystal[i]=AsteriaNoise.Fbm(x,y,z,this.crystalFrequency,4,this.seed^0xC75u);
                    }
                }
            }
            this.crystalGrid=crystal;
            this.continentGrid=continent;
        }

        /// <summary>格子点の値（大陸と結晶）。テストで基準実装と照合します。</summary>
        public void CoastGridValue(int face,int ix,int iy,out double continent,out double crystal){
            this.EnsureGrids();
            int m=(1<<this.coastLevel)+1;
            int i=(face*m+iy)*m+ix;
            continent=this.continentGrid[i];
            crystal=this.crystalGrid[i];
        }

        /// <summary>
        /// 地表のシェーダーへ渡す格子（6 面 × (n+1)²、各点は大陸と結晶の 2 つの float）。容量に入らない実行時の生成物です。
        /// </summary>
        public float[] BakeCoastGrid(){
            this.EnsureGrids();
            var values=new float[this.continentGrid.Length*2];
            for(int i=0;i<this.continentGrid.Length;i++){
                values[i*2]=(float)this.continentGrid[i];
                values[i*2+1]=(float)this.crystalGrid[i];
            }
            return values;
        }

        /// <summary>
        /// 格子の値を、区画を対角線 (1,0)-(0,1) で 2 つに分けた三角形ごとに線形に補間します（基準実装の triangle_field と同じ式）。
        /// 勾配は区画の単位あたり。しきい値の線は三角形の中で直線なので、岸は任意の向きの直線をつないだ折れ線になります。
        /// </summary>
        private double TriangleField(double[] grid,int face,double a,double b,out double gx,out double gy){
            AsteriaCube.Cell(a,b,this.coastLevel,out long ix,out long iy,out double fx,out double fy);
            int m=(1<<this.coastLevel)+1;
            long i=(face*m+iy)*m+ix;
            double v00=grid[i],v10=grid[i+1],v01=grid[i+m],v11=grid[i+m+1];
            if(fx+fy<=1){
                gx=v10-v00;gy=v01-v00;
                return v00+fx*(v10-v00)+fy*(v01-v00);
            }
            gx=v11-v01;gy=v11-v10;
            return v11+(1-fx)*(v01-v11)+(1-fy)*(v10-v11);
        }

        /// <summary>値としきい値の差を、三角形の中の勾配で割った符号付きの距離（m）。三角形の中では等値線までの距離そのものです。</summary>
        private double SignedDistance(double value,double threshold,double gx,double gy){
            double g=Math.Sqrt(gx*gx+gy*gy)/this.CoastCellSize;
            return g>1e-15?(value-threshold)/g:(value>=threshold?1e9:-1e9);
        }

        /// <summary>岸までの符号付きの距離（m、陸が正。人工の海の円は含まない）。高さ源と地表のシェーダーが同じ式を使います。</summary>
        public double CoastSignedDistance(int face,double a,double b){
            this.EnsureGrids();
            double v=this.TriangleField(this.continentGrid,face,a,b,out double gx,out double gy);
            return this.SignedDistance(v,this.seaThreshold,gx,gy);
        }

        /// <summary>結晶地帯の候補の縁までの符号付きの距離（m、候補の中が正。陸のときだけ結晶地帯になる）。</summary>
        public double CrystalSignedDistance(int face,double a,double b){
            this.EnsureGrids();
            double v=this.TriangleField(this.crystalGrid,face,a,b,out double gx,out double gy);
            return this.SignedDistance(v,this.crystalThreshold,gx,gy);
        }

        /// <summary>
        /// 区（L8）が稼働する確率。地方の fBm を区の中心で評価し、0〜2×割合（最大 1）へ写します（平均はおよそ割合と同じ）。
        /// 灯りの多い地方と消えた地方ができ、遠景の夜側に灯りの塊として見えます。
        /// </summary>
        public double ActiveProbability(int face,long ix8,long iy8){
            AsteriaCube.Direction(face,(ix8+0.5)/256*2-1,(iy8+0.5)/256*2-1,out double x,out double y,out double z);
            double regional=AsteriaNoise.Fbm(x,y,z,this.regionalFrequency,this.regionalOctaves,this.seed^0xAC7u);
            double t=Math.Clamp((regional-this.regionalLow)/(this.regionalHigh-this.regionalLow),0,1);
            return Math.Min(1.0,2*this.activeFraction*(t*t*(3-2*t)));
        }

        /// <summary>区（L8）が稼働しているか（Classify の Active と同じ式）。</summary>
        public bool IsDistrictActive(int face,long ix8,long iy8){
            return AsteriaHash.Unit(AsteriaHash.Hash4((uint)face,(uint)ix8,(uint)iy8,this.seed^0xA11u))<this.ActiveProbability(face,ix8,iy8);
        }

        /// <summary>
        /// 区（L8）の稼働を面ごとに焼きます（6 面 × 256 × 256、添字は (面 × 256 + iy) × 256 + ix、稼働は 255、停止は 0）。
        /// 地表のシェーダーは区の中心の値を補間し、遠景ではミップマップの平均として引くので、夜の灯りがちらつかず、区の四角にも見えません。
        /// 容量に入らない実行時の生成物です。
        /// </summary>
        public byte[] BakeDistrictActivity(){
            const int n=256;
            var values=new byte[6*n*n];
            for(int face=0;face<6;face++){
                for(int iy=0;iy<n;iy++){
                    for(int ix=0;ix<n;ix++){
                        values[(face*n+iy)*n+ix]=this.IsDistrictActive(face,ix,iy)?(byte)255:(byte)0;
                    }
                }
            }
            return values;
        }

        /// <summary>緯度・経度（度）の区域。</summary>
        public AsteriaSurfaceSample ClassifyLatLon(double latitudeDeg,double longitudeDeg){
            AsteriaCube.FromLatLon(latitudeDeg,longitudeDeg,out double x,out double y,out double z);
            return this.Classify(x,y,z,latitudeDeg*(Math.PI/180));
        }

        /// <summary>単位方向（+X が経度 0°、+Z が北）の区域。</summary>
        public AsteriaSurfaceSample Classify(double x,double y,double z){
            return this.Classify(x,y,z,Math.Asin(Math.Clamp(z,-1,1)));
        }

        private AsteriaSurfaceSample Classify(double x,double y,double z,double latitude){
            AsteriaZone zone=AsteriaZone.Land;
            AsteriaCube.Face(x,y,z,out int face,out double a,out double b);
            // 海: 大きな形は fBm。L7 の格子点の値を三角形ごとに線形に補間するので、岸は任意の向きの直線をつないだ折れ線になる。
            this.EnsureGrids();
            double land=this.TriangleField(this.continentGrid,face,a,b,out _,out _);
            if(land<this.seaThreshold){zone=AsteriaZone.Sea;}
            if(this.Within(x,y,z,this.artificialSea)){zone=AsteriaZone.Sea;}
            // 結晶地帯（明示の円と、別の fBm の高い所。陸だけ）
            foreach(Circle c in this.crystalFields){
                if(zone==AsteriaZone.Land&&this.Within(x,y,z,c)){zone=AsteriaZone.CrystalField;}
            }
            double crystal=this.TriangleField(this.crystalGrid,face,a,b,out _,out _);
            if(crystal>this.crystalThreshold&&zone==AsteriaZone.Land){zone=AsteriaZone.CrystalField;}
            // メガキャニオンの回廊は造成された陸（海でも結晶地帯でもない）
            double canyonDistance=double.PositiveInfinity;
            foreach(Arc arc in this.canyon){canyonDistance=Math.Min(canyonDistance,AngleToArc(x,y,z,arc)*this.radius);}
            if(canyonDistance<this.canyonHalfWidth+this.canyonLandMargin){zone=AsteriaZone.Land;}
            // 赤道の環状都市帯
            if(Math.Abs(latitude)<this.beltHalfAngle){zone=AsteriaZone.EquatorialBelt;}
            // 子午線（経度 0 の大円の半分）
            double s=Math.Clamp(x*this.meridianNx+y*this.meridianNy+z*this.meridianNz,-1,1);
            if(Math.Abs(Math.Asin(s))*this.radius<this.meridianHalfWidth&&x*this.meridianCx+y*this.meridianCy+z*this.meridianCz>0){zone=AsteriaZone.Meridian;}
            // 北極の中枢と南極の節点
            if((Math.PI/2-latitude)*this.radius<this.hubRadius){zone=AsteriaZone.PolarHub;}
            if((Math.PI/2+latitude)*this.radius<this.southRadius){zone=AsteriaZone.PolarHub;}
            // 中央都市区・広場・レイヤードシティ
            double spireDistance=Angle(x,y,z,this.spire.X,this.spire.Y,this.spire.Z)*this.radius;
            if(spireDistance<CentralCityRadius){zone=AsteriaZone.CentralCity;}
            if(spireDistance<this.plazaRadius){zone=AsteriaZone.SpirePlaza;}
            if(this.Within(x,y,z,this.layered)){zone=AsteriaZone.LayeredCity;}
            // メガキャニオン
            if(canyonDistance<this.canyonHalfWidth){zone=AsteriaZone.MegaCanyon;}
            // 海上のリング施設
            foreach(Circle ring in this.oceanRings){
                double d=Angle(x,y,z,ring.X,ring.Y,ring.Z)*this.radius;
                if(Math.Abs(d-ring.Radius)<this.oceanRingHalfWidth){zone=AsteriaZone.OceanRing;}
            }
            // 区（L8）の稼働（地方の濃淡つき）と明るさのゆらぎ
            AsteriaCube.Cell(a,b,8,out long ix8,out long iy8,out _,out _);
            bool active=this.IsDistrictActive(face,ix8,iy8);
            double tone=AsteriaHash.Unit(AsteriaHash.Hash4((uint)face,(uint)ix8,(uint)iy8,this.seed^0x70Eu));
            return new AsteriaSurfaceSample(zone,active,tone);
        }

        private bool Within(double x,double y,double z,Circle c)=>Angle(x,y,z,c.X,c.Y,c.Z)*this.radius<c.Radius;

        private static double Angle(double x,double y,double z,double cx,double cy,double cz){
            return Math.Acos(Math.Clamp(x*cx+y*cy+z*cz,-1,1));
        }

        private static void Cross(double ax,double ay,double az,double bx,double by,double bz,out double x,out double y,out double z){
            x=ay*bz-az*by;y=az*bx-ax*bz;z=ax*by-ay*bx;
        }

        private static double AngleToArc(double x,double y,double z,Arc arc){
            double s=x*arc.Nx+y*arc.Ny+z*arc.Nz;
            double off=Math.Abs(Math.Asin(Math.Clamp(s,-1,1)));
            double fx=x-s*arc.Nx,fy=y-s*arc.Ny,fz=z-s*arc.Nz;
            double n=Math.Sqrt(fx*fx+fy*fy+fz*fz);
            fx/=n;fy/=n;fz/=n;
            Cross(arc.Ax,arc.Ay,arc.Az,fx,fy,fz,out double c0x,out double c0y,out double c0z);
            Cross(fx,fy,fz,arc.Bx,arc.By,arc.Bz,out double c1x,out double c1y,out double c1z);
            bool inside=c0x*arc.Nx+c0y*arc.Ny+c0z*arc.Nz>=0&&c1x*arc.Nx+c1y*arc.Ny+c1z*arc.Nz>=0;
            if(inside){return off;}
            return Math.Min(Angle(x,y,z,arc.Ax,arc.Ay,arc.Az),Angle(x,y,z,arc.Bx,arc.By,arc.Bz));
        }
    }
}
