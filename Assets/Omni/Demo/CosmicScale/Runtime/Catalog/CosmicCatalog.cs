using System;
using System.Collections.Generic;
using System.Globalization;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>天体の種類。描画方式（シェーダー）とラベルの分類を決めます。Everyday は身の回りの物（サッカーボール）、
    /// Micro は半導体の部品の階層（EPYC プロセッサ → CPU チップレット → CPU コア → … → シリコン原子）。</summary>
    public enum CosmicKind{Rocky,GasGiant,Star,BlackHole,Nebula,Cluster,Galaxy,RadioGalaxy,Structure,Universe,Everyday,Micro}

    /// <summary>
    /// 配置の段階。Row は「比較のための横並び」（下端を揃えて左から小さい順）、Map は天の川を中心にした実際の位置（入れ子）。
    /// 2026-10-02 のユーザー判断: 銀河までは横並び、大規模構造（超銀河団〜観測可能な宇宙）だけ入れ子。
    /// </summary>
    public enum CosmicPhase{Row,Map}

    /// <summary>寸法の単位。十進の値と掛け合わせて Logical（メートル）を作ります。</summary>
    public enum CosmicUnit{Meter,LightYear,SolarRadius,SolarMassHorizon}

    /// <summary>
    /// 梯子の1段。寸法は十進文字列（浮動小数点を経由せず Logical へ読む）と単位で持ちます。
    /// ブラックホールは太陽質量で持ち、直径は事象の地平面（シュバルツシルト半径の2倍、4GM/c²）です。
    /// 説明文は出典の文章を写さず、自前で書いています（出典は <see cref="Source"/>）。
    /// </summary>
    public sealed class CosmicEntry{
        public readonly string Id,NameEn,NameJa;
        public readonly CosmicKind Kind;
        public readonly CosmicPhase Phase;
        public readonly string Value;
        public readonly CosmicUnit Unit;
        /// <summary>見た目の広がり（円盤・外層大気・光の広がり）の半径 ÷ 天体の半径。配置の隙間と枠取りに使います。</summary>
        public readonly double Extent;
        public readonly string FactEn,FactJa,Source;
        /// <summary>推定の幅が大きい値か（HUD と README で幅を明示する）。</summary>
        public readonly bool Uncertain;
        /// <summary>入れ子の段階の中心位置（赤経 時、赤緯 度、天の川からの距離 光年）。Row の段は使いません。</summary>
        public readonly double RaHours,DecDegrees,DistanceLightYears;
        /// <summary>箱の形の物体（半導体の部品）の半辺 ÷ 半径（x, y, z）。null なら球。枠取りと配置は見た目の半径（球）で行い、
        /// 論理 near が物体に食い込まないかの検査（<see cref="SurfaceDistance"/>）だけが箱の形を使います。</summary>
        public readonly CosmicVector? BoxHalf;

        public CosmicEntry(string id,string nameEn,string nameJa,CosmicKind kind,CosmicPhase phase,string value,CosmicUnit unit,double extent,
            string factEn,string factJa,string source,bool uncertain=false,double raHours=0,double decDegrees=0,double distanceLightYears=0,CosmicVector? box=null){
            this.BoxHalf=box;
            this.Id=id;this.NameEn=nameEn;this.NameJa=nameJa;this.Kind=kind;this.Phase=phase;this.Value=value;this.Unit=unit;this.Extent=extent;
            this.FactEn=factEn;this.FactJa=factJa;this.Source=source;this.Uncertain=uncertain;
            this.RaHours=raHours;this.DecDegrees=decDegrees;this.DistanceLightYears=distanceLightYears;
        }

        /// <summary>直径（メートル、Logical）。</summary>
        public L.Scalar Diameter=>CosmicCatalog.DiameterOf(this);
        public double DiameterMeters=>CosmicMath.Read(this.Diameter);
        /// <summary>表示用の直径（メートル）。メートルで書いた値は書いたとおりの値（Logical の刻み 2^-32 m に丸めた <see cref="DiameterMeters"/> ではなく、
        /// 50 nm が 50.06 nm と出ないように）。ほかの単位は <see cref="DiameterMeters"/>。</summary>
        public double NominalDiameterMeters=>this.Unit==CosmicUnit.Meter?double.Parse(this.Value,NumberStyles.Float,CultureInfo.InvariantCulture):this.DiameterMeters;
        public double RadiusMeters=>this.DiameterMeters*0.5;
        /// <summary>見た目の半径（メートル）。</summary>
        public double VisualRadiusMeters=>this.RadiusMeters*this.Extent;
        /// <summary>
        /// カメラから物体の面までの距離（メートル）。offset はカメラの位置 − 物体の中心、rotation は並びの中での物体の姿勢。
        /// 球は見た目の半径まで、箱の形は向きを考えた箱の面まで。内側は負です。
        /// </summary>
        public double SurfaceDistance(CosmicVector offset,Q rotation){
            if(!this.BoxHalf.HasValue){return offset.Length-this.VisualRadiusMeters;}
            CosmicVector local=CosmicVector.Rotate(Q.Inverse(rotation),offset);
            CosmicVector half=this.BoxHalf.Value*this.RadiusMeters;
            double qx=Math.Abs(local.X)-half.X,qy=Math.Abs(local.Y)-half.Y,qz=Math.Abs(local.Z)-half.Z;
            double outside=Math.Sqrt(Math.Max(qx,0)*Math.Max(qx,0)+Math.Max(qy,0)*Math.Max(qy,0)+Math.Max(qz,0)*Math.Max(qz,0));
            return outside+Math.Min(Math.Max(qx,Math.Max(qy,qz)),0);
        }
        public bool IsStar=>this.Kind==CosmicKind.Star;
        /// <summary>不透明な物体として描く段（ラベルを隠す側になれる）。体積・ブラックホールは隠す側に入れません。</summary>
        public bool IsOpaque=>this.Kind==CosmicKind.Rocky||this.Kind==CosmicKind.GasGiant||this.Kind==CosmicKind.Star||this.Kind==CosmicKind.Everyday||this.Kind==CosmicKind.Micro;
    }

    /// <summary>
    /// 集積回路のダイから観測可能な宇宙までの梯子。月から後の各段の直径比は 2〜10 倍（2026-10-02 のユーザー判断）。
    /// サッカーボールから月へは約 1,600 万倍、砂粒からゴルフボールへは約 85 倍の意図した跳びです（2026-10-04 のユーザー判断。
    /// 現実の大きさから、いきなり超巨大な月へ移るスケールの衝撃を見せる。小さい側の段は Radial カメラの論理 near を段ごとに小さくして見せる、
    /// 2026-10-05 のユーザー判断）。
    /// 値は NASA・ESA の資料と査読論文から取り、推定の幅が大きいものは <see cref="CosmicEntry.Uncertain"/> にします。
    /// 天の川（MilkyWay）が Logical の原点です。
    /// </summary>
    public static class CosmicCatalog{
        public const double LightYearMeters=9460730472580800.0;
        public const string LightYearText="9460730472580800";
        /// <summary>IAU 2015 の公称太陽半径。</summary>
        public const string SolarRadiusText="695700000";
        /// <summary>太陽の GM（m³/s²）と光速（m/s）。事象の地平面の直径 4GM/c² に使います。</summary>
        public const double SolarGm=1.32712440018e20,SpeedOfLight=299792458.0;
        public static double HorizonDiameterPerSolarMass=>4*SolarGm/(SpeedOfLight*SpeedOfLight);
        public const string AnchorId="MilkyWay";

        public static readonly IReadOnlyList<CosmicEntry> All=Build();
        public static int Count=>All.Count;

        public static int IndexOf(string id){
            for(int i=0;i<All.Count;i++){if(All[i].Id==id){return i;}}
            return -1;
        }
        public static CosmicEntry Find(string id){int i=IndexOf(id);return i>=0?All[i]:null;}
        public static int AnchorIndex=>IndexOf(AnchorId);
        /// <summary>最初の入れ子（Map）の段の添字。</summary>
        public static int FirstMapIndex{get{for(int i=0;i<All.Count;i++){if(All[i].Phase==CosmicPhase.Map){return i;}}return All.Count;}}

        internal static L.Scalar DiameterOf(CosmicEntry entry){
            L.Scalar value=CosmicMath.Parse(entry.Value);
            L.Scalar unit;
            switch(entry.Unit){
                case CosmicUnit.Meter:return value;
                case CosmicUnit.LightYear:unit=CosmicMath.Parse(LightYearText);break;
                // 直径 = 半径の倍数 × 太陽の直径。
                case CosmicUnit.SolarRadius:unit=CosmicMath.Parse("1391400000");break;
                case CosmicUnit.SolarMassHorizon:unit=CosmicMath.Number(HorizonDiameterPerSolarMass);break;
                default:throw new ArgumentOutOfRangeException(nameof(entry));
            }
            if(!L.Scalar.TryMultiply(value,unit,out L.Scalar result)){throw new ArithmeticException("直径の計算に失敗しました: "+entry.Id);}
            return result;
        }

        private static List<CosmicEntry> Build(){
            const CosmicPhase R=CosmicPhase.Row,M=CosmicPhase.Map;
            const CosmicUnit m=CosmicUnit.Meter,ly=CosmicUnit.LightYear,rs=CosmicUnit.SolarRadius,bh=CosmicUnit.SolarMassHorizon;
            return new List<CosmicEntry>{
                new CosmicEntry("SiAtom","Silicon atom","シリコン原子",CosmicKind.Micro,R,"0.000000000235",m,1,
                    "A silicon atom, what chips are made of. Logical's finest step, 2^-32 m, is about this size.",
                    "チップの材料、シリコンの原子。Logical の最小の刻み（2^-32 m）が、ほぼこの大きさ。",
                    "Si-Si bond length in crystalline silicon, 0.235 nm (stored at Logical's resolution, 2^-32 m = 0.233 nm)"),
                new CosmicEntry("FinFET","Transistor (FinFET)","トランジスター（FinFET）",CosmicKind.Micro,R,"0.00000005",m,1,
                    "The switch inside every chip: a gate wrapped around thin silicon fins. Modern chips hold billions.",
                    "チップの中のスイッチ。細いシリコンのフィンをゲートが包む。いまのチップには数十億個入る。",
                    "Contacted gate pitch of 5 nm-class logic processes, about 50 nm (published process data)",false,0,0,0,new CosmicVector(1,0.7,0.76)),
                new CosmicEntry("SramArray","SRAM cell array","SRAM セルの配列",CosmicKind.Micro,R,"0.000001",m,1,
                    "Memory cells in rows. Each cell keeps one bit with six transistors.",
                    "メモリセルの並び。1 つのセルは 6 個のトランジスターで 1 ビットを覚える。",
                    "TSMC N5 high-density 6T SRAM cell, 0.021 um^2 (IEDM 2019); a 1 um patch holds about 48 cells",false,0,0,0,new CosmicVector(1,1,0.3)),
                new CosmicEntry("CircuitSlice","Slice of a circuit","回路の一区画（断面）",CosmicKind.Micro,R,"0.000008",m,1,
                    "About as wide as a red blood cell (7.5 um). Layers of copper wiring sit on top of the transistors.",
                    "赤血球（約 7.5 µm）と同じくらいの幅。トランジスターの上に銅配線が何層にも重なる。",
                    "Red blood cell diameter about 7.5 um (typical 6-8 um); a modern chip stacks 10 to 15 metal layers over the transistors",false,0,0,0,new CosmicVector(1,1,0.5)),
                new CosmicEntry("SramMacro","SRAM block (L2 cache)","SRAM の区画（L2 キャッシュ）",CosmicKind.Micro,R,"0.0001",m,1,
                    "A block of the core's cache: arrays of SRAM cells, with row and column circuits along their edges.",
                    "コアのキャッシュの一区画。SRAM セルの配列が並び、その縁に行と列を選ぶ回路がある。",
                    "Estimated from 1 MB of L2 per Zen 4 core and the TSMC N5 SRAM density (31.8 Mib/mm^2): blocks of about 0.1 mm",true,0,0,0,new CosmicVector(1,1,0.12)),
                new CosmicEntry("CpuCore","CPU core (Zen 4)","CPU コア（Zen 4）",CosmicKind.Micro,R,"0.00196",m,1,
                    "Circuits that fetch and run instructions, plus 1 MB of L2 cache: 3.84 mm^2 in all.",
                    "命令を読んで実行する回路と、1 MB の L2 キャッシュ。合わせて 3.84 mm²。",
                    "AMD Zen 4 core with its L2 cache, 3.84 mm^2 (shown as a square, about 1.96 mm; the floorplan is approximate)",false,0,0,0,new CosmicVector(1,1,0.12)),
                new CosmicEntry("Ccd","CPU chiplet (CCD)","CPU チップレット（CCD）",CosmicKind.Micro,R,"0.0104",m,1,
                    "One die with eight CPU cores and 32 MB of L3 cache: 6.57 billion transistors.",
                    "8 個の CPU コアと 32 MB の L3 キャッシュを載せた 1 枚のダイ。トランジスターは 65.7 億個。",
                    "AMD Zen 4 CCD, 5 nm, about 66-72 mm^2 and 6.57 billion transistors (ISSCC 2023); the 10.4 x 6.9 mm outline is estimated",true,0,0,0,new CosmicVector(1,0.66,0.14)),
                new CosmicEntry("Epyc","AMD EPYC 9004 processor","AMD EPYC 9004 プロセッサ",CosmicKind.Micro,R,"0.0754",m,1,
                    "A server CPU: twelve CPU chiplets (CCDs) around one I/O die, on one substrate.",
                    "1 枚の基板に、12 個の CPU チップレット（CCD）と 1 個の I/O ダイを載せたサーバーの CPU。",
                    "AMD EPYC 9004 (Genoa): SP5 package 72 x 75.4 mm, up to 12 CCDs and one 6 nm I/O die of about 397 mm^2",false,0,0,0,new CosmicVector(1,0.955,0.12)),
                new CosmicEntry("SoccerBall","Soccer ball","サッカーボール",CosmicKind.Everyday,R,"0.22",m,1,
                    "A regulation size-5 match ball, 32 stitched panels.","公式の5号球。32 枚のパネルを縫い合わせたもの。","IFAB Laws of the Game, Law 2 (circumference 68-70 cm)"),
                new CosmicEntry("Moon","Moon","月",CosmicKind.Rocky,R,"3474800",m,1,
                    "Earth's only natural satellite.","地球のただ一つの衛星。","NASA Moon Fact Sheet (mean radius 1737.4 km)"),
                new CosmicEntry("Earth","Earth","地球",CosmicKind.Rocky,R,"12742000",m,1.02,
                    "Our home planet.","私たちの惑星。","NASA Earth Fact Sheet (volumetric mean radius 6371.0 km)"),
                new CosmicEntry("Neptune","Neptune","海王星",CosmicKind.GasGiant,R,"49244000",m,1,
                    "An ice giant with the fastest winds in the Solar System.","太陽系で最も速い風が吹く氷の巨大惑星。","NASA Neptune Fact Sheet (volumetric mean radius 24622 km)"),
                new CosmicEntry("Jupiter","Jupiter","木星",CosmicKind.GasGiant,R,"139822000",m,1,
                    "The largest planet. Its bands flow at different speeds.","最大の惑星。帯ごとに違う速さで大気が流れる。","NASA Jupiter Fact Sheet (volumetric mean radius 69911 km)"),
                new CosmicEntry("Sun","Sun","太陽",CosmicKind.Star,R,"1391400000",m,1.25,
                    "A G-type main-sequence star.","G 型の主系列星。","IAU 2015 nominal solar radius 695700 km"),
                new CosmicEntry("Pollux","Pollux","ポルックス",CosmicKind.Star,R,"8.8",rs,1.2,
                    "An orange giant in Gemini.","ふたご座の橙色巨星。","Hatzes et al. 2012, A&A 543, A98 (8.8 solar radii)"),
                new CosmicEntry("SgrA","Sagittarius A*","いて座A*",CosmicKind.BlackHole,R,"4.297e6",bh,10,
                    "The black hole at the center of the Milky Way. Its event horizon is smaller than many giant stars.","天の川銀河の中心のブラックホール。事象の地平面は多くの巨星より小さい。",
                    "GRAVITY Collaboration 2023, A&A 677, L10 (4.297 million solar masses)"),
                new CosmicEntry("Aldebaran","Aldebaran","アルデバラン",CosmicKind.Star,R,"44.13",rs,1.25,
                    "The red eye of Taurus, a K-type giant.","おうし座の赤い目。K 型の巨星。","Richichi & Roccatagliata 2005, A&A 433, 305 (44.13 solar radii)"),
                new CosmicEntry("Deneb","Deneb","デネブ",CosmicKind.Star,R,"203",rs,1.3,
                    "A white supergiant, one of the most luminous stars visible to the naked eye.","白色超巨星。肉眼で見える最も明るい恒星の一つ。",
                    "Schiller & Przybilla 2008, A&A 479, 849 (203 solar radii; distance uncertain)",true),
                new CosmicEntry("Betelgeuse","Betelgeuse","ベテルギウス",CosmicKind.Star,R,"764",rs,1.35,
                    "A red supergiant in Orion with a few giant convection cells.","オリオン座の赤色超巨星。表面に巨大な対流セルが数個ある。",
                    "Joyce et al. 2020, ApJ 902, 63 (764 +116/-62 solar radii)",true),
                new CosmicEntry("Stephenson2-18","Stephenson 2-18","Stephenson 2-18",CosmicKind.Star,R,"2150",rs,1.35,
                    "One of the largest known stars. Its size estimate is very uncertain.","知られている最大級の恒星。大きさの推定は幅が大きい。",
                    "Davies et al. 2007, ApJ 671, 781 (luminosity and temperature; radius about 2150 solar radii)",true),
                new CosmicEntry("CygnusA","Cygnus A black hole","はくちょう座A のブラックホール",CosmicKind.BlackHole,R,"2.5e9",bh,10,
                    "The engine of a powerful radio galaxy.","強力な電波銀河の中心のエンジン。","Tadhunter et al. 2003, MNRAS 342, 861 (2.5 billion solar masses)",true),
                new CosmicEntry("M87","M87*","M87*",CosmicKind.BlackHole,R,"6.5e9",bh,10,
                    "The first black hole whose shadow was imaged (2019).","影が初めて撮影されたブラックホール（2019 年）。","Event Horizon Telescope Collaboration 2019, ApJL 875, L6 (6.5 billion solar masses)"),
                new CosmicEntry("OJ287","OJ 287 primary","OJ 287 主ブラックホール",CosmicKind.BlackHole,R,"1.835e10",bh,10,
                    "A blazar where a smaller black hole orbits a giant one.","小さなブラックホールが巨大なものを周回するブレーザー。","Dey et al. 2018, ApJ 866, 11 (18.35 billion solar masses)",true),
                new CosmicEntry("TON618","TON 618","TON 618",CosmicKind.BlackHole,R,"6.6e10",bh,10,
                    "One of the most massive known black holes, powering an extremely bright quasar.","知られている最も重いブラックホールの一つ。非常に明るいクエーサーを光らせる。",
                    "Shemmer et al. 2004, ApJ 614, 547 (66 billion solar masses; estimates vary)",true),
                new CosmicEntry("CatsEye","Cat's Eye Nebula (core)","キャッツアイ星雲（中心部）",CosmicKind.Nebula,R,"0.4",ly,1,
                    "Shells of gas thrown off by a dying star.","死にゆく星が放ったガスの殻。","ESA/Hubble: core radius about 0.2 light-years"),
                new CosmicEntry("Ring","Ring Nebula","環状星雲",CosmicKind.Nebula,R,"1",ly,1,
                    "A planetary nebula seen almost end-on as a ring.","ほぼ正面から環に見える惑星状星雲。","NASA (Hubble/Webb): main ring about one light-year across"),
                new CosmicEntry("Helix","Helix Nebula","らせん星雲",CosmicKind.Nebula,R,"2.5",ly,1,
                    "One of the nearest planetary nebulae.","最も近い惑星状星雲の一つ。","NASA Hubble: about 2.5 light-years across"),
                new CosmicEntry("Crab","Crab Nebula","かに星雲",CosmicKind.Nebula,R,"11",ly,1,
                    "The remnant of a supernova seen in 1054.","1054 年に観測された超新星の残骸。","NASA Hubble: about 11 light-years across"),
                new CosmicEntry("Orion","Orion Nebula","オリオン大星雲",CosmicKind.Nebula,R,"24",ly,1,
                    "The nearest large star-forming region.","最も近い大きな星形成領域。","NASA Hubble: about 24 light-years across"),
                new CosmicEntry("Eagle","Eagle Nebula","わし星雲",CosmicKind.Nebula,R,"70",ly,1,
                    "Home of the Pillars of Creation.","「創造の柱」がある星雲。","NASA: about 70 by 55 light-years"),
                new CosmicEntry("OmegaCen","Omega Centauri","オメガ星団",CosmicKind.Cluster,R,"150",ly,1,
                    "The largest globular cluster of the Milky Way, about 10 million stars.","天の川銀河で最大の球状星団。約1000万個の星。","NASA Hubble: about 150 light-years across"),
                new CosmicEntry("Tarantula","Tarantula Nebula","タランチュラ星雲",CosmicKind.Nebula,R,"1000",ly,1,
                    "The largest star-forming region of the Local Group.","局所銀河群で最大の星形成領域。","NASA APOD 2024-03-08: about 1,000 light-years across",true),
                new CosmicEntry("Barnard","Barnard's Galaxy","バーナード銀河",CosmicKind.Galaxy,R,"7000",ly,1,
                    "A small irregular galaxy drifting alone near the Local Group.","局所銀河群の近くを単独で漂う小さな不規則銀河。","NASA APOD 2021-12-02: about 7,000 light-years across"),
                new CosmicEntry("LMC","Large Magellanic Cloud","大マゼラン雲",CosmicKind.Galaxy,R,"14000",ly,1,
                    "A satellite galaxy of the Milky Way.","天の川銀河の伴銀河。","NASA: about 14,000 light-years across"),
                new CosmicEntry(AnchorId,"Milky Way","天の川銀河",CosmicKind.Galaxy,R,"100000",ly,1,
                    "Our galaxy. Everything before this point fits inside it.","私たちの銀河。ここまでの天体はすべてこの中に収まる。","NASA: about 100,000 light-years across"),
                new CosmicEntry("Malin1","Malin 1","マリン1",CosmicKind.Galaxy,R,"650000",ly,1,
                    "A giant, faint spiral galaxy.","巨大で淡い渦巻銀河。","Galaz et al. 2015, ApJL 815, L29 (about 650,000 light-years)",true),
                new CosmicEntry("IC1101","IC 1101","IC 1101",CosmicKind.Galaxy,R,"1700000",ly,1,
                    "One of the largest known galaxies, a giant elliptical.","知られている最大級の銀河。巨大な楕円銀河。","Marrero-de la Rosa et al. 2026 (radius about 260 kpc)",true),
                new CosmicEntry("Alcyoneus","Alcyoneus","アルキオネウス",CosmicKind.RadioGalaxy,R,"16.3e6",ly,1,
                    "A giant radio galaxy. Its radio lobes span 16 million light-years.","巨大電波銀河。電波を出すローブが1600万光年に広がる。","Oei et al. 2022, A&A 660, A2 (5 Mpc)",true),
                new CosmicEntry("LocalSupercluster","Local Supercluster","局所超銀河団",CosmicKind.Structure,M,"110e6",ly,1,
                    "The Virgo Cluster and its surroundings. The Milky Way lies near its edge.","おとめ座銀河団とその周り。天の川銀河は端の近くにある。","de Vaucouleurs 1953; Virgo Cluster at 16.5 Mpc",true,12.45,12.72,53.8e6),
                new CosmicEntry("Laniakea","Laniakea Supercluster","ラニアケア超銀河団",CosmicKind.Structure,M,"520e6",ly,1,
                    "The basin of galaxy flows that contains us. The shape shown is approximate.","私たちを含む銀河の流れの集まり。形は概略。","Tully et al. 2014, Nature 513, 71 (about 160 Mpc)",true,16.25,-60.9,220e6),
                new CosmicEntry("SloanWall","Sloan Great Wall","スローン・グレートウォール",CosmicKind.Structure,M,"1.38e9",ly,1,
                    "A huge wall of galaxies about 1 billion light-years away.","約10億光年先にある銀河の巨大な壁。","Gott et al. 2005, ApJ 624, 463 (1.37 billion light-years)",true,13.0,1.0,1.0e9),
                new CosmicEntry("HerculesWall","Hercules-Corona Borealis Great Wall","ヘルクレス座・かんむり座グレートウォール",CosmicKind.Structure,M,"10e9",ly,1,
                    "The largest proposed structure, traced by gamma-ray bursts. Its existence is debated.","ガンマ線バーストでたどった最大の構造の候補。実在は議論中。",
                    "Horvath et al. 2015, A&A 584, A48 (about 10 billion light-years)",true,16.0,27.0,16.0e9),
                new CosmicEntry("ObservableUniverse","Observable Universe","観測可能な宇宙",CosmicKind.Universe,M,"93e9",ly,1,
                    "Everything whose light could have reached us. Its center is the observer: us.","光が私たちに届きうる範囲のすべて。その中心は観測者、つまり私たち。",
                    "Planck 2018 cosmology (comoving radius about 46.5 billion light-years)"),
            };
        }
    }

    /// <summary>入れ子の段階でラベルだけを出す天体（梯子の段ではない）。位置は赤経・赤緯・距離。</summary>
    public readonly struct CosmicMapMarker{
        public readonly string Id,NameEn,NameJa;
        public readonly double RaHours,DecDegrees,DistanceLightYears;
        public CosmicMapMarker(string id,string nameEn,string nameJa,double raHours,double decDegrees,double distanceLightYears){
            this.Id=id;this.NameEn=nameEn;this.NameJa=nameJa;this.RaHours=raHours;this.DecDegrees=decDegrees;this.DistanceLightYears=distanceLightYears;
        }
        public static readonly CosmicMapMarker[] All={
            new CosmicMapMarker("Andromeda","Andromeda Galaxy","アンドロメダ銀河",0.7122,41.27,2.537e6),
            new CosmicMapMarker("Virgo","Virgo Cluster","おとめ座銀河団",12.45,12.72,53.8e6),
            new CosmicMapMarker("Norma","Great Attractor (Norma Cluster)","グレートアトラクター（じょうぎ座銀河団）",16.25,-60.9,220e6),
            new CosmicMapMarker("Coma","Coma Cluster","かみのけ座銀河団",12.998,27.98,321e6),
            new CosmicMapMarker("Malin1Map","Malin 1","マリン1",12.6164,14.33,1.19e9),
            new CosmicMapMarker("IC1101Map","IC 1101","IC 1101",15.182,5.745,1.045e9),
        };
    }
}
