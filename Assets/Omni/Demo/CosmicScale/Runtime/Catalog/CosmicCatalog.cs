using System;
using System.Collections.Generic;
using System.Globalization;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>天体の種類。描画方式（シェーダー）とラベルの分類を決めます。Everyday は身の回りの物（砂粒、ゴルフボール、サッカーボール）、
    /// Micro は原子・分子・細胞（鉄原子 → ヘモグロビン → 赤血球）。</summary>
    /// <summary>
    /// 恒星の表面とコロナの作風（CosmicStarSurfaceShading.hlsl の _CosmicP3.y、CosmicStarCoronaShading.hlsl の _CosmicP3.x と同じ番号）。
    /// Photosphere は従来の光球（CosmicHierarchy の通過する恒星もこれ）。BrightRim は縁が強く光る球、Crumpled は金属箔のようなしわ・炎の表面、
    /// ExtremeUltraviolet は極端紫外線で見た姿のイメージ（演出、HUD に注記）。
    /// </summary>
    public enum CosmicStarStyle{Photosphere=0,BrightRim=1,Crumpled=2,ExtremeUltraviolet=3}

    public enum CosmicKind{Rocky,GasGiant,Star,BlackHole,Nebula,Cluster,Galaxy,RadioGalaxy,Structure,Universe,Everyday,Micro,NeutronStar}

    /// <summary>
    /// 配置の段階。Row は「比較のための横並び」（下端を揃えて左から小さい順）、Map は天の川を中心にした実際の位置（入れ子）。
    /// 2026-10-02 のユーザー判断: 銀河までは横並び、大規模構造（超銀河団〜観測可能な宇宙）だけ入れ子。
    /// </summary>
    public enum CosmicPhase{Row,Map,Nested}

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
        /// <summary>
        /// 中身の詰まった面を持たない物か（鉄原子: 殻の細い線と電子の点だけで、間はほとんど空っぽ）。カメラは原子核の段から後退して、
        /// この物の中を通って外へ出ます。論理 near と俯瞰は、この物の見た目の球を固い面として扱いません。
        /// </summary>
        public bool Hollow{get;set;}
        /// <summary>
        /// 明るく大きな降着円盤の外縁（天体の半径 <see cref="RadiusMeters"/> の倍数。ブラックホールは事象の地平面の半径 = Rs の倍数）。
        /// 0 は明るい円盤を持たない（EHT の光子リング型のブラックホール、降着していない中性子星、ほかの天体）。
        /// 円盤のある天体は、見た目の広がり <see cref="Extent"/> もこの値にし、梯子の順・配置の間隔・撮り方・レンズの境界の球が円盤を包みます。
        /// </summary>
        public double DiskOuterRadii{get;set;}
        /// <summary>明るく大きな降着円盤を持つか（クエーサー型のブラックホールと、降着中の中性子星）。</summary>
        public bool HasBrightDisk=>this.DiskOuterRadii>0;
        /// <summary>質量（太陽質量）。中性子星のシュバルツシルト半径（光の曲がりと重力赤方偏移）と扁平化に使います。ほかの天体は 0。</summary>
        public double MassSolar{get;set;}
        /// <summary>自転の実際の周期（秒）。中性子星の扁平化と説明に使います（描く速さは表示上の周期、CosmicScaleLooks）。ほかの天体は 0。</summary>
        public double SpinPeriodSeconds{get;set;}
        /// <summary>
        /// 惑星の環の内縁と外縁（天体の半径の倍数）。土星は D 環の内縁から A 環の外縁まで（2026-10-06 のユーザーの指示で土星を追加）。
        /// 外縁が 0 より大きい天体は、見た目の直径を環の外縁の直径にし（梯子の順）、環の物体を別に置きます（CosmicSaturnRing.shader）。
        /// <see cref="DiskOuterRadii"/>（降着円盤）とは別の値です（円盤のある天体の撮り方・レンズの分岐に入らないように）。
        /// </summary>
        public double RingInnerRadii{get;set;}
        public double RingOuterRadii{get;set;}
        public bool HasRings=>this.RingOuterRadii>0;
        /// <summary>環の描き分け（0 = 土星の D〜F 環、1 = 海王星の塵の環とアダムスの弧。CosmicSaturnRingShading.hlsl の CosmicRingTau）。</summary>
        public int RingProfile{get;set;}
        /// <summary>カメラが環の面のすぐ上へ降りて、足元の氷の粒を見せる段か（土星だけ。CosmicShot.ApplyRingHover）。</summary>
        public bool RingHover{get;set;}
        /// <summary>恒星の表面とコロナの作風（2026-10-06 のユーザーの判断。星ごとに 1 つ、CosmicStarSurfaceShading.hlsl）。ほかの天体は Photosphere。</summary>
        public CosmicStarStyle StarStyle{get;set;}

        public CosmicEntry(string id,string nameEn,string nameJa,CosmicKind kind,CosmicPhase phase,string value,CosmicUnit unit,double extent,
            string factEn,string factJa,string source,bool uncertain=false,double raHours=0,double decDegrees=0,double distanceLightYears=0){
            this.Id=id;this.NameEn=nameEn;this.NameJa=nameJa;this.Kind=kind;this.Phase=phase;this.Value=value;this.Unit=unit;this.Extent=extent;
            this.FactEn=factEn;this.FactJa=factJa;this.Source=source;this.Uncertain=uncertain;
            this.RaHours=raHours;this.DecDegrees=decDegrees;this.DistanceLightYears=distanceLightYears;
        }

        /// <summary>直径（メートル、Logical）。</summary>
        public L.Scalar Diameter=>CosmicCatalog.DiameterOf(this);
        public double DiameterMeters=>CosmicMath.Read(this.Diameter);
        /// <summary>表示用の直径（メートル）。メートルで書いた値は書いたとおりの値（Logical の刻み 2^-96 m に丸めた <see cref="DiameterMeters"/> ではなく、
        /// 50 nm が 50.06 nm と出ないように）。ほかの単位は <see cref="DiameterMeters"/>。</summary>
        public double NominalDiameterMeters=>this.Unit==CosmicUnit.Meter?double.Parse(this.Value,NumberStyles.Float,CultureInfo.InvariantCulture):this.DiameterMeters;
        public double RadiusMeters=>this.DiameterMeters*0.5;
        /// <summary>
        /// 見た目の直径（メートル）。梯子はこの値の昇順に並べます（2026-10-05 のユーザーの判断）。明るい降着円盤のある天体は円盤の直径
        /// （直径 × <see cref="DiskOuterRadii"/>）、ほかのブラックホールは事象の地平面ではなく見えている黒い影（光が捕まる範囲、地平面の
        /// <see cref="CosmicCatalog.ShadowPerHorizon"/> 倍）、ほかは直径そのものです。
        /// </summary>
        public double DisplayDiameterMeters=>this.RingOuterRadii>0?this.DiameterMeters*this.RingOuterRadii:this.DiskOuterRadii>0?this.DiameterMeters*this.DiskOuterRadii:
            this.Kind==CosmicKind.BlackHole?this.DiameterMeters*CosmicCatalog.ShadowPerHorizon:this.DiameterMeters;
        /// <summary>光を曲げるレンズの境界の球（見た目の半径 × CosmicLayout.BlackHoleLensScale）で描く段か（ブラックホールと中性子星）。</summary>
        public bool Lensing=>this.Kind==CosmicKind.BlackHole||this.Kind==CosmicKind.NeutronStar;
        /// <summary>見た目の半径（メートル）。</summary>
        public double VisualRadiusMeters=>this.RadiusMeters*this.Extent;
        /// <summary>カメラから物体の見た目の面までの距離（メートル）。offset はカメラの位置 − 物体の中心。内側は負です。</summary>
        public double SurfaceDistance(CosmicVector offset)=>offset.Length-this.VisualRadiusMeters;
        public bool IsStar=>this.Kind==CosmicKind.Star;
        /// <summary>
        /// 比較の並びと同じように、再生位置 u で主役になる段か（Row と、次の段の物の内側に置く Nested）。
        /// Nested は陽子 ⊂ 原子核 ⊂ 原子のように、次の段の物の中に置きます（<see cref="CosmicLayout"/>）。
        /// </summary>
        public bool IsRowLike=>this.Phase==CosmicPhase.Row||this.Phase==CosmicPhase.Nested;
        /// <summary>不透明な物体として描く段（ラベルを隠す側になれる）。体積・ブラックホールは隠す側に入れません。</summary>
        public bool IsOpaque=>this.Kind==CosmicKind.Rocky||this.Kind==CosmicKind.GasGiant||this.Kind==CosmicKind.Star||this.Kind==CosmicKind.Everyday||this.Kind==CosmicKind.Micro;
    }

    /// <summary>
    /// 陽子から観測可能な宇宙までの梯子。見た目の直径（<see cref="CosmicEntry.DisplayDiameterMeters"/>。明るい降着円盤のある天体は円盤、
    /// ほかのブラックホールは黒い影）の小さい順に並べます（2026-10-05 のユーザー判断。以前の「隣の段と直径 2〜10 倍」の決まりはやめた。
    /// いて座A* の影はアルデバランとほぼ同じ大きさ。クエーサー型の巨大な円盤は星雲の間に入る: はくちょう座A → キャッツアイ → OJ 287 → 環状 → TON 618 → らせん）。
    /// サッカーボールから中性子星 PSR J0740+6620 へは約 11 万倍、そこから降着中の中性子星 SAX J1808.4−3658（円盤）へ約 48 倍、月へ約 3 倍の跳びです
    /// （2026-10-05・06 のユーザー判断で中性子星を加えた。
    /// それまではサッカーボールから月へ約 1,600 万倍）。小さい側の段は Radial カメラの論理 near を段ごとに小さくして見せます（2026-10-05 のユーザー判断）。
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
        /// <summary>ブラックホールの影の直径 ÷ 事象の地平面の直径（影の半径 √27 GM/c² = (√27/2) Rs、一般相対論のシュバルツシルト時空）。</summary>
        public static readonly double ShadowPerHorizon=Math.Sqrt(27.0)/2.0;
        /// <summary>
        /// クエーサー型のブラックホール（はくちょう座A・OJ 287・TON 618）の明るい降着円盤の外縁（Rs）。影の半径（√27/2 Rs）の約 20 倍
        /// （2026-10-05 のユーザーの判断「降着円盤は巨大な方がかっこいい」）。実際の円盤はさらに外まで広がると考えられていますが、
        /// 明るく見える範囲として表示上この大きさにします。
        /// </summary>
        public const double QuasarDiskOuterRs=50;
        /// <summary>
        /// 降着中の中性子星（SAX J1808.4−3658）の降着円盤の外縁（星の半径の倍数）。実際の円盤は連星の大きさ（約 10 万 km 規模）まで広がるが、
        /// 星が見える範囲として内側だけを描きます（2026-10-06 のユーザーの判断）。
        /// </summary>
        public const double AccretingNeutronStarDiskOuterRadii=50;
        /// <summary>質量 massSolar（太陽質量）のシュバルツシルト半径（メートル）。</summary>
        public static double SchwarzschildRadiusMeters(double massSolar)=>2*SolarGm*massSolar/(SpeedOfLight*SpeedOfLight);

        /// <summary>
        /// 回転する中性子星の扁平率 1 − R_極/R_赤道（AlGendy と Morsink 2014 の近似: R(θ) = R_赤道 (1 + o₂ cos²θ)、
        /// o₂ = Ω̄² (1.030 x − 0.788)、Ω̄² = Ω² R³ / GM、x = GM / (R c²)）。R は赤道半径、Ω は自転の角速度。自転していなければ 0。
        /// </summary>
        public static double NeutronStarOblateness(CosmicEntry entry){
            if(!(entry.SpinPeriodSeconds>0)||!(entry.MassSolar>0)){return 0;}
            double gm=SolarGm*entry.MassSolar,r=entry.RadiusMeters,omega=2*Math.PI/entry.SpinPeriodSeconds;
            double omegaBar2=omega*omega*r*r*r/gm,compactness=gm/(r*SpeedOfLight*SpeedOfLight);
            return -omegaBar2*(1.030*compactness-0.788);
        }
        public const string AnchorId="MilkyWay";
        /// <summary>土星の環: D 環の内縁 66,900 km と A 環の外縁 136,775 km（半径 58,232 km の倍数）、見た目の広がりは F 環 140,180 km まで。</summary>
        /// <summary>海王星の環: ガレ環の内縁 40,900 km からアダムス環 62,930 km まで（体積平均半径 24,622 km の倍数）。見た目の広がりは外縁の少し外。</summary>
        public const double NeptuneRingInnerRadii=40900.0/24622.0,NeptuneRingOuterRadii=62930.0/24622.0,NeptuneExtent=2.62;
        public const double SaturnRingInnerRadii=66900.0/58232.0,SaturnRingOuterRadii=136775.0/58232.0,SaturnExtent=140600.0/58232.0;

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
            const CosmicPhase R=CosmicPhase.Row,M=CosmicPhase.Map,N=CosmicPhase.Nested;
            const CosmicUnit m=CosmicUnit.Meter,ly=CosmicUnit.LightYear,rs=CosmicUnit.SolarRadius,bh=CosmicUnit.SolarMassHorizon;
            return new List<CosmicEntry>{
                // 入れ子（Nested）: 陽子は原子核の模型の中の 1 個、原子核は原子の中心にあります（2026-10-05 のユーザーの判断）。
                new CosmicEntry("Proton","Proton","陽子",CosmicKind.Micro,N,"0.0000000000000016828",m,1,
                    "One of the 26 protons in the iron nucleus: three quarks (two up, one down) bound by gluons. Quarks have no measurable size, so they are drawn as points.",
                    "鉄の原子核の 26 個の陽子の 1 つ。3 個のクォーク（アップ 2 個とダウン 1 個）をグルーオンがつなぎとめる。クォークは大きさが測れないほど小さく、点で描いている。",
                    "CODATA 2018: proton rms charge radius 0.8414 fm"),
                new CosmicEntry("FeNucleus","Iron-56 nucleus","鉄の原子核",CosmicKind.Micro,N,"0.000000000000009182",m,1,
                    "26 protons and 30 neutrons packed together. Nearly all of the atom's mass sits in this speck, about 1/27,000 of the atom across.",
                    "陽子 26 個と中性子 30 個が詰まっている。原子の質量のほとんどがここにあり、大きさは原子の約 2.7 万分の 1。",
                    "Iron-56; nuclear radius r = 1.2 fm x A^(1/3) = 4.59 fm (Krane, Introductory Nuclear Physics); nucleons drawn at the proton charge radius"),
                new CosmicEntry("FeAtom","Iron atom","鉄原子",CosmicKind.Micro,R,"0.000000000252",m,1,
                    "26 electrons in the textbook shell model, drawn as points (an electron has no measurable size). The nucleus is about 1/27,000 of the atom across: almost everything in between is empty.",
                    "教科書の殻のモデルで描いた電子 26 個（電子は大きさが測れないので点で描く）。中心の原子核は原子の約 2.7 万分の 1 で、その間はほとんど空っぽ。",
                    "Iron-56; metallic radius of iron 126 pm (Fe-Fe distance in bcc iron 0.248 nm); nuclear radius about 4.6 fm (r = 1.2 fm x A^(1/3))"){Hollow=true},
                new CosmicEntry("Hemoglobin","Hemoglobin","ヘモグロビン",CosmicKind.Micro,R,"0.0000000064",m,1,
                    "Four protein chains, each holding a heme with one iron atom. The iron binds the oxygen that blood carries.",
                    "4 本のたんぱく質の鎖が、鉄原子を 1 個ずつ持つヘムを抱える。血液が運ぶ酸素は、この鉄にくっつく。",
                    "Human deoxyhemoglobin, PDB 2HHB (Fermi et al. 1984), about 6.4 x 5.5 x 5.0 nm"),
                new CosmicEntry("RedBloodCell","Red blood cell","赤血球",CosmicKind.Micro,R,"0.0000078",m,1,
                    "A biconcave disc packed with about 270 million hemoglobin molecules.",
                    "まん中がくぼんだ円盤。中にヘモグロビンが約 2.7 億個詰まっている。",
                    "Human erythrocyte, diameter about 7.8 um (Evans & Fung 1972); about 270 million hemoglobin molecules per cell"),
                new CosmicEntry("SandGrain","Grain of sand","砂粒",CosmicKind.Everyday,R,"0.0005",m,1,
                    "A grain of medium sand, mostly quartz (SiO2). The silicon in chips is refined from quartz like this.",
                    "中粒の砂の一粒。主成分は石英（SiO2）。チップのシリコンは、こうした石英から精製される。",
                    "ISO 14688-1 (sand 0.063-2 mm; medium sand 0.2-0.63 mm)"),
                new CosmicEntry("GolfBall","Golf ball","ゴルフボール",CosmicKind.Everyday,R,"0.04267",m,1,
                    "Its 300 to 500 dimples cut drag and keep it in the air longer.",
                    "300〜500 個のくぼみ（ディンプル）が空気抵抗を減らし、ボールを遠くまで飛ばす。",
                    "R&A / USGA Rules of Golf, Appendix III (diameter not less than 42.67 mm)"),
                new CosmicEntry("SoccerBall","Soccer ball","サッカーボール",CosmicKind.Everyday,R,"0.22",m,1,
                    "A regulation size-5 match ball, 32 stitched panels.","公式の5号球。32 枚のパネルを縫い合わせたもの。","IFAB Laws of the Game, Law 2 (circumference 68-70 cm)"),
                // 中性子星（2026-10-05 のユーザーの指示: ブラックホールと違って球は見えるが、空間は歪むことを見せる）。半径 12.39 km は X 線のホットスポットの
                // 形（NICER）から求めた推定で幅がある（Miller ほか 2021 は約 13.7 km）。半径はシュバルツシルト半径の約 2.0 倍で光子球（1.5 倍）より外なので、
                // 影にならず表面が見え、光が曲がって約 1.4 倍に大きく見え、裏側の一部も見える。見た目の広がり 3（レンズの境界の球はその 1.5 倍）。
                new CosmicEntry("PSRJ0740","PSR J0740+6620","中性子星 PSR J0740+6620",CosmicKind.NeutronStar,R,"24780",m,3,
                    "A neutron star of about 2 solar masses packed into 25 km. Light bends so strongly that it looks bigger and part of its far side shows.",
                    "太陽の約 2 倍の質量を直径約 25 km に詰めた中性子星。光が強く曲がり、実際より大きく見え、裏側の一部まで見える。",
                    "Fonseca et al. 2021, ApJL 915, L12 (2.08 solar masses); Riley et al. 2021, ApJL 918, L27 (radius 12.39 km); Jacoby et al. 2005 (spin period 2.886 ms)",true)
                    {MassSolar=2.08,SpinPeriodSeconds=0.0028857},
                // 降着中の中性子星（2026-10-06 のユーザーの判断: 降着円盤は、今は降着していない J0740 ではなく降着中の別の中性子星に描く）。
                // 毎秒 401 回転のミリ秒 X 線パルサーで、伴星の褐色矮星からガスが流れ込む。質量・半径は X 線バーストの模型の推定（幅が大きい）。
                // 降着円盤は星の半径の 50 倍まで（内側だけ。見た目の直径は円盤）。
                new CosmicEntry("SAXJ1808","SAX J1808.4-3658","中性子星 SAX J1808.4-3658",CosmicKind.NeutronStar,R,"23600",m,AccretingNeutronStarDiskOuterRadii,
                    "An accreting millisecond pulsar: gas from a brown-dwarf companion falls along the magnetic field onto its poles and spins it up to 401 turns per second.",
                    "降着しているミリ秒パルサー。伴星の褐色矮星から流れ込むガスが磁力線に沿って磁極へ落ち、毎秒 401 回転まで回されている。",
                    "Goodwin et al. 2019, MNRAS 490, 2228 (1.5 solar masses, radius 11.8 km); Wijnands & van der Klis 1998, Nature 394, 344 (401 Hz)",true)
                    {MassSolar=1.5,SpinPeriodSeconds=1.0/401.0,DiskOuterRadii=AccretingNeutronStarDiskOuterRadii},
                new CosmicEntry("Moon","Moon","月",CosmicKind.Rocky,R,"3474800",m,1,
                    "Earth's only natural satellite.","地球のただ一つの衛星。","NASA Moon Fact Sheet (mean radius 1737.4 km)"),
                new CosmicEntry("Earth","Earth","地球",CosmicKind.Rocky,R,"12742000",m,1.02,
                    "Our home planet.","私たちの惑星。","NASA Earth Fact Sheet (volumetric mean radius 6371.0 km)"),
                // 海王星: 自転軸が公転面に対して 28.3° 傾き、ごく淡い塵の環（ガレ・ルヴェリエ・ラッセル・アラゴ・アダムス）を持つ（ボイジャー 2 号、1989）。
                // 見た目の直径は最外縁のアダムス環（62,930 km）。環は実際よりずっと濃く描く（演出、HUD に注記）。
                new CosmicEntry("Neptune","Neptune","海王星",CosmicKind.GasGiant,R,"49244000",m,NeptuneExtent,
                    "An ice giant with the fastest winds in the Solar System. Its rings are faint dust, drawn far denser than they are.",
                    "太陽系で最も速い風が吹く氷の巨大惑星。環は淡い塵で、実際よりずっと濃く描いている。",
                    "NASA Neptune Fact Sheet (volumetric mean radius 24622 km; rings Galle 40900 km to Adams 62930 km, Voyager 2)")
                    {RingInnerRadii=NeptuneRingInnerRadii,RingOuterRadii=NeptuneRingOuterRadii,RingProfile=1},
                new CosmicEntry("Jupiter","Jupiter","木星",CosmicKind.GasGiant,R,"139822000",m,1,
                    "The largest planet. Its bands flow at different speeds.","最大の惑星。帯ごとに違う速さで大気が流れる。","NASA Jupiter Fact Sheet (volumetric mean radius 69911 km)"),
                // 土星: 見た目の直径は A 環の外縁（136,775 km）。見た目の広がりは F 環（140,180 km）まで。カメラは土星の段で A 環のすぐ上に降ります（CosmicShot.RingHover）。
                new CosmicEntry("Saturn","Saturn","土星",CosmicKind.GasGiant,R,"116464000",m,SaturnExtent,
                    "Its rings are countless pieces of water ice, from grains to boulders, in a sheet often only about 10 m thick.",
                    "環は砂粒から岩ほどの大きさの無数の水の氷。厚さは多くの所でわずか 10 m ほど。",
                    "NASA Saturn Fact Sheet (volumetric mean radius 58232 km; rings D 66900 km to A 136775 km, F 140180 km)")
                    {RingInnerRadii=SaturnRingInnerRadii,RingOuterRadii=SaturnRingOuterRadii,RingHover=true},
                new CosmicEntry("Sun","Sun","太陽",CosmicKind.Star,R,"1391400000",m,1.25,
                    "A G-type main-sequence star.","G 型の主系列星。","IAU 2015 nominal solar radius 695700 km"){StarStyle=CosmicStarStyle.BrightRim},
                new CosmicEntry("Pollux","Pollux","ポルックス",CosmicKind.Star,R,"8.8",rs,1.2,
                    "An orange giant in Gemini.","ふたご座の橙色巨星。","Hatzes et al. 2012, A&A 543, A98 (8.8 solar radii)"){StarStyle=CosmicStarStyle.ExtremeUltraviolet},
                new CosmicEntry("Aldebaran","Aldebaran","アルデバラン",CosmicKind.Star,R,"44.13",rs,1.25,
                    "The red eye of Taurus, a K-type giant.","おうし座の赤い目。K 型の巨星。","Richichi & Roccatagliata 2005, A&A 433, 305 (44.13 solar radii)"){StarStyle=CosmicStarStyle.BrightRim},
                new CosmicEntry("SgrA","Sagittarius A*","いて座A*",CosmicKind.BlackHole,R,"4.297e6",bh,10,
                    "The black hole at the center of the Milky Way. Its event horizon is smaller than many giant stars.","天の川銀河の中心のブラックホール。事象の地平面は多くの巨星より小さい。",
                    "GRAVITY Collaboration 2023, A&A 677, L10 (4.297 million solar masses)"),
                new CosmicEntry("Deneb","Deneb","デネブ",CosmicKind.Star,R,"203",rs,1.3,
                    "A white supergiant, one of the most luminous stars visible to the naked eye.","白色超巨星。肉眼で見える最も明るい恒星の一つ。",
                    "Schiller & Przybilla 2008, A&A 479, 849 (203 solar radii; distance uncertain)",true){StarStyle=CosmicStarStyle.BrightRim},
                new CosmicEntry("Betelgeuse","Betelgeuse","ベテルギウス",CosmicKind.Star,R,"764",rs,1.35,
                    "A red supergiant in Orion with a few giant convection cells.","オリオン座の赤色超巨星。表面に巨大な対流セルが数個ある。",
                    "Joyce et al. 2020, ApJ 902, 63 (764 +116/-62 solar radii)",true){StarStyle=CosmicStarStyle.Crumpled},
                new CosmicEntry("Stephenson2-18","Stephenson 2-18","Stephenson 2-18",CosmicKind.Star,R,"2150",rs,1.35,
                    "One of the largest known stars. Its size estimate is very uncertain.","知られている最大級の恒星。大きさの推定は幅が大きい。",
                    "Davies et al. 2007, ApJ 671, 781 (luminosity and temperature; radius about 2150 solar radii)",true){StarStyle=CosmicStarStyle.Crumpled},
                new CosmicEntry("M87","M87*","M87*",CosmicKind.BlackHole,R,"6.5e9",bh,10,
                    "The first black hole whose shadow was imaged (2019).","影が初めて撮影されたブラックホール（2019 年）。","Event Horizon Telescope Collaboration 2019, ApJL 875, L6 (6.5 billion solar masses)"),
                new CosmicEntry("CygnusA","Cygnus A black hole","はくちょう座A のブラックホール",CosmicKind.BlackHole,R,"2.5e9",bh,QuasarDiskOuterRs,
                    "The engine of a powerful radio galaxy.","強力な電波銀河の中心のエンジン。","Tadhunter et al. 2003, MNRAS 342, 861 (2.5 billion solar masses)",true){DiskOuterRadii=QuasarDiskOuterRs},
                new CosmicEntry("CatsEye","Cat's Eye Nebula (core)","キャッツアイ星雲（中心部）",CosmicKind.Nebula,R,"0.4",ly,1,
                    "Shells of gas thrown off by a dying star.","死にゆく星が放ったガスの殻。","ESA/Hubble: core radius about 0.2 light-years"),
                new CosmicEntry("OJ287","OJ 287 primary","OJ 287 主ブラックホール",CosmicKind.BlackHole,R,"1.835e10",bh,QuasarDiskOuterRs,
                    "A blazar where a smaller black hole orbits a giant one.","小さなブラックホールが巨大なものを周回するブレーザー。","Dey et al. 2018, ApJ 866, 11 (18.35 billion solar masses)",true){DiskOuterRadii=QuasarDiskOuterRs},
                new CosmicEntry("Ring","Ring Nebula","環状星雲",CosmicKind.Nebula,R,"1",ly,1,
                    "A planetary nebula seen almost end-on as a ring.","ほぼ正面から環に見える惑星状星雲。","NASA (Hubble/Webb): main ring about one light-year across"),
                new CosmicEntry("TON618","TON 618","TON 618",CosmicKind.BlackHole,R,"6.6e10",bh,QuasarDiskOuterRs,
                    "One of the most massive known black holes, powering an extremely bright quasar.","知られている最も重いブラックホールの一つ。非常に明るいクエーサーを光らせる。",
                    "Shemmer et al. 2004, ApJ 614, 547 (66 billion solar masses; estimates vary)",true){DiskOuterRadii=QuasarDiskOuterRs},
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
