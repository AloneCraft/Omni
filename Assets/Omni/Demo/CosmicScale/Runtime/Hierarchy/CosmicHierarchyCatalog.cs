using System;
using System.Collections.Generic;

namespace Omni.CosmicScale{
    /// <summary>階層の Scene のノードの描き方。</summary>
    public enum CosmicNodeVisual{
        /// <summary>球の不透明な天体（月・地球）。</summary>
        Planet,
        /// <summary>恒星（太陽）。</summary>
        Star,
        /// <summary>ブラックホール（いて座A*、背景の天体を曲げる）。</summary>
        BlackHole,
        /// <summary>円盤銀河・不規則銀河（体積）。</summary>
        Galaxy,
        /// <summary>銀河群・超銀河団・フィラメント（宇宙の網の体積）。</summary>
        Structure,
        /// <summary>観測可能な宇宙（宇宙の網と CMB 風の殻）。</summary>
        Universe,
        /// <summary>光点とラベルだけ（小さな銀河、銀河団、銀河群）。</summary>
        Marker,
        /// <summary>描く物を持たない入れ子の枠（局所銀河群）。境界の殻と光点で示します。</summary>
        Frame,
    }

    /// <summary>
    /// 階層の1ノード。位置は親からの相対で、<see cref="CosmicHierarchyModel"/> が公式データから求めます。
    /// <see cref="Level"/> は入れ子の段（0 = 月 … 8 = 観測可能な宇宙）、-1 は段の構成員（ラベルを出す天体）です。
    /// 説明文は出典の文章を写さず、自前で書いています。
    /// </summary>
    public sealed class CosmicNode{
        public readonly string Id,ParentId,NameEn,NameJa;
        public readonly int Level;
        public readonly CosmicNodeVisual Visual;
        /// <summary>直径（メートル）。ブラックホールは事象の地平面、構造は見た目の外形の直径。</summary>
        public readonly double Diameter;
        /// <summary>赤経・赤緯（度）と太陽からの距離（メートル）。0 なら <see cref="CosmicHierarchyModel"/> が別の規則で位置を決めます。</summary>
        public readonly double RaDegrees,DecDegrees,DistanceMeters;
        public readonly string Source;
        /// <summary>位置・形・大きさのどれかを推定で補っているか（HUD と設計書で明示する）。</summary>
        public readonly bool Estimated;
        public CosmicNode(string id,string parentId,string nameEn,string nameJa,int level,CosmicNodeVisual visual,double diameter,string source,bool estimated=false,double ra=0,double dec=0,double distance=0){
            this.Id=id;this.ParentId=parentId;this.NameEn=nameEn;this.NameJa=nameJa;this.Level=level;this.Visual=visual;this.Diameter=diameter;this.Source=source;this.Estimated=estimated;
            this.RaDegrees=ra;this.DecDegrees=dec;this.DistanceMeters=distance;
        }
        public double Radius=>this.Diameter*0.5;
        public bool HasSkyPosition=>this.DistanceMeters>0;
        public bool IsOpaque=>this.Visual==CosmicNodeVisual.Planet||this.Visual==CosmicNodeVisual.Star;
    }

    /// <summary>
    /// 入れ子の階層（2026-10-03 のユーザー判断: 月 → 地球 → 太陽 → いて座A*（天の川銀河）→ 局所銀河群 → おとめ座超銀河団 → ラニアケア超銀河団
    /// → うお座・くじら座超銀河団複合体 → 観測可能な宇宙）。各段は上の段の子で、構成員（アンドロメダ銀河など）は段の子として置きます。
    /// 値は公表された観測値（出典は各ノード）。分からない部分は推定で補い、<see cref="CosmicNode.Estimated"/> にします。
    /// </summary>
    public static class CosmicHierarchyCatalog{
        public const double LightYear=CosmicCatalog.LightYearMeters;
        public const double Parsec=3.0856775814913673e16;
        public const double Kiloparsec=Parsec*1e3,Megaparsec=Parsec*1e6;
        /// <summary>太陽と銀河中心の距離 R0（GRAVITY Collaboration 2021, A&amp;A 647, A59）。</summary>
        public const double GalacticCenterDistance=8.275*Kiloparsec;
        /// <summary>太陽の銀河面からの高さ（Bennett &amp; Bovy 2019, MNRAS 482, 1417）。</summary>
        public const double SunHeight=20.8*Parsec;
        /// <summary>いて座A* の銀経・銀緯（Reid &amp; Brunthaler 2004, ApJ 616, 872）。</summary>
        public const double SgrAL=359.94423,SgrAB=-0.04616;
        /// <summary>局所銀河群のゼロ速度面の半径（Karachentsev et al. 2009, MNRAS 393, 1265）。</summary>
        public const double LocalGroupZeroVelocityRadius=0.96*Megaparsec;
        /// <summary>局所銀河群の重心の位置（天の川からアンドロメダへの割合）。質量比の推定に幅があるので推定値です。</summary>
        public const double LocalGroupBarycenterFraction=0.55;
        /// <summary>段の数（月 0 … 観測可能な宇宙 8）。</summary>
        public const int LevelCount=9;

        public static readonly IReadOnlyList<CosmicNode> All=Build();
        public static int Count=>All.Count;
        /// <summary>
        /// 銀河団（団内の光を描き、銀河団の段の場面で名前を出す）。2026-10-05 のユーザー要望「銀河団のスケールでは星だけでなく銀河団も表示」。
        /// </summary>
        public static readonly string[] ClusterIds={"VirgoCluster","Fornax","Norma","Centaurus","Hydra","Coma","Perseus"};
        public static bool IsCluster(string id)=>Array.IndexOf(ClusterIds,id)>=0;
        /// <summary>銀河団を見せる場面（説明の親の段がこの段以上: おとめ座超銀河団 5 から上）。</summary>
        public const int ClusterParentLevel=5;

        public static int IndexOf(string id){for(int i=0;i<All.Count;i++){if(All[i].Id==id){return i;}}return -1;}
        public static CosmicNode Find(string id){int i=IndexOf(id);return i>=0?All[i]:null;}
        public static int ParentIndex(int index){string parent=All[index].ParentId;return parent==null?-1:IndexOf(parent);}
        /// <summary>段 <paramref name="level"/> のノードの添字。</summary>
        public static int LevelNode(int level){for(int i=0;i<All.Count;i++){if(All[i].Level==level){return i;}}return -1;}

        private static List<CosmicNode> Build(){
            const CosmicNodeVisual planet=CosmicNodeVisual.Planet,star=CosmicNodeVisual.Star,hole=CosmicNodeVisual.BlackHole,galaxy=CosmicNodeVisual.Galaxy,
                structure=CosmicNodeVisual.Structure,universe=CosmicNodeVisual.Universe,marker=CosmicNodeVisual.Marker,frame=CosmicNodeVisual.Frame;
            const double ly=LightYear,kpc=Kiloparsec,mpc=Megaparsec;
            const string mc="McConnachie 2012, AJ 144, 4 (Local Group distances)";
            return new List<CosmicNode>{
                new CosmicNode("ObservableUniverse",null,"Observable Universe","観測可能な宇宙",8,universe,93e9*ly,"Planck 2018 cosmology (comoving radius about 46.5 billion light-years)"),
                new CosmicNode("PiscesCetus","ObservableUniverse","Pisces-Cetus Supercluster Complex","うお座・くじら座超銀河団複合体",7,structure,1.0e9*ly,
                    "Tully 1987, ApJ 323, 1 (about 1 billion by 150 million light-years; axis and width estimated)",true),
                new CosmicNode("PiscesCetusSC","PiscesCetus","Pisces-Cetus Supercluster","うお座・くじら座超銀河団",-1,marker,100*mpc,
                    "Tully 1986, ApJ 303, 25 (near the south galactic pole, redshift about 0.06; position estimated)",true),
                new CosmicNode("Laniakea","PiscesCetus","Laniakea Supercluster","ラニアケア超銀河団",6,structure,160*mpc,
                    "Tully et al. 2014, Nature 513, 71 (about 160 Mpc; centre placed at the Great Attractor, shape approximate)",true),
                new CosmicNode("Norma","Laniakea","Norma Cluster (Great Attractor)","じょうぎ座銀河団（グレートアトラクター）",-1,marker,4*mpc,"Woudt et al. 2008, MNRAS 383, 445 (Abell 3627, central galaxy ESO 137-G006)",false,243.766,-60.907,68*mpc),
                new CosmicNode("Centaurus","Laniakea","Centaurus Cluster","ケンタウルス座銀河団",-1,marker,3*mpc,"Abell 3526 (distance about 42 Mpc)",false,192.20,-41.31,42*mpc),
                new CosmicNode("Hydra","Laniakea","Hydra Cluster","うみへび座銀河団",-1,marker,3*mpc,"Abell 1060 (distance about 50 Mpc)",false,159.18,-27.53,50*mpc),
                new CosmicNode("Fornax","Laniakea","Fornax Cluster","ろ座銀河団",-1,marker,2*mpc,"Blakeslee et al. 2009, ApJ 694, 556 (20 Mpc)",false,54.62,-35.45,20*mpc),
                new CosmicNode("VirgoSC","Laniakea","Virgo Supercluster (Local Supercluster)","おとめ座超銀河団（局所超銀河団）",5,structure,33*mpc*1.15,
                    "de Vaucouleurs 1953; diameter about 33 Mpc around the Virgo Cluster (shape approximate)",true),
                new CosmicNode("VirgoCluster","VirgoSC","Virgo Cluster","おとめ座銀河団",-1,marker,2.2*mpc,"Mei et al. 2007, ApJ 655, 144 (16.5 Mpc; position of M87)",false,187.70593,12.39112,16.5*mpc),
                new CosmicNode("LeoI","VirgoSC","Leo I Group","しし座 I 銀河群",-1,marker,1*mpc,"M96 group (10.7 Mpc)",false,161.69058,11.81994,10.7*mpc),
                new CosmicNode("M81Group","VirgoSC","M81 Group","M81 銀河群",-1,marker,1*mpc,"Karachentsev et al. 2002 (3.6 Mpc)",false,148.88822,69.06529,3.6*mpc),
                new CosmicNode("CenAGroup","VirgoSC","Centaurus A Group","ケンタウルス座A 銀河群",-1,marker,1*mpc,"Harris et al. 2010 (3.8 Mpc)",false,201.36506,-43.01911,3.8*mpc),
                new CosmicNode("Sculptor","VirgoSC","Sculptor Group","ちょうこくしつ座銀河群",-1,marker,1*mpc,"NGC 253 (3.5 Mpc)",false,11.88806,-25.28822,3.5*mpc),
                new CosmicNode("LocalGroup","VirgoSC","Local Group","局所銀河群",4,frame,2*LocalGroupZeroVelocityRadius,
                    "Karachentsev et al. 2009 (zero-velocity radius 0.96 Mpc); barycentre estimated between the Milky Way and Andromeda",true),
                new CosmicNode("M31","LocalGroup","Andromeda Galaxy (M31)","アンドロメダ銀河（M31）",-1,galaxy,152000*ly,mc+"; NASA (152,000 light-years)",false,10.68471,41.26875,783*kpc),
                new CosmicNode("M33","M31","Triangulum Galaxy (M33)","さんかく座銀河（M33）",-1,galaxy,60000*ly,mc,false,23.46208,30.66028,809*kpc),
                new CosmicNode("M32","M31","M32","M32",-1,marker,6500*ly,mc,false,10.67429,40.86528,785*kpc),
                new CosmicNode("NGC205","M31","NGC 205 (M110)","NGC 205（M110）",-1,marker,17000*ly,mc,false,10.09208,41.68528,824*kpc),
                new CosmicNode("NGC6822","LocalGroup","Barnard's Galaxy (NGC 6822)","バーナード銀河（NGC 6822）",-1,marker,7000*ly,mc,false,296.23583,-14.78917,459*kpc),
                new CosmicNode("IC1613","LocalGroup","IC 1613","IC 1613",-1,marker,10000*ly,mc,false,16.19917,2.11778,755*kpc),
                new CosmicNode("WLM","LocalGroup","Wolf-Lundmark-Melotte (WLM)","WLM 銀河",-1,marker,8000*ly,mc,false,0.49250,-15.46083,933*kpc),
                new CosmicNode("MilkyWay","LocalGroup","Milky Way","天の川銀河",3,galaxy,100000*ly,"NASA (about 100,000 light-years); centre = Sagittarius A*"),
                new CosmicNode("SgrA","MilkyWay","Sagittarius A*","いて座A*",-1,hole,4.297e6*CosmicCatalog.HorizonDiameterPerSolarMass,"GRAVITY Collaboration 2023, A&A 677, L10 (4.297 million solar masses)"),
                new CosmicNode("LMC","MilkyWay","Large Magellanic Cloud","大マゼラン雲",-1,galaxy,14000*ly,mc+"; NASA (14,000 light-years)",false,80.89375,-69.75611,51*kpc),
                new CosmicNode("SMC","MilkyWay","Small Magellanic Cloud","小マゼラン雲",-1,galaxy,7000*ly,mc+"; NASA (7,000 light-years)",false,13.18667,-72.82861,64*kpc),
                new CosmicNode("Sun","MilkyWay","Sun","太陽",2,star,1391400000,"IAU 2015 nominal solar radius; R0 = 8.275 kpc (GRAVITY 2021); orbit about 230 million years (NASA)"),
                new CosmicNode("Earth","Sun","Earth","地球",1,planet,12742000,"NASA Earth Fact Sheet; JPL approximate Keplerian elements (Standish)"),
                new CosmicNode("Moon","Earth","Moon","月",0,planet,3474800,"NASA Moon Fact Sheet; mean orbital elements (Meeus)"),
                // 土星（2026-10-07 のユーザー指示「CosmicScale の土星の環を CosmicHierarchy にも」）。入れ子の段には入れず（段 -1）、地球と太陽の場面の間に寄る場面を置きます。
                new CosmicNode("Saturn","Sun","Saturn","土星",-1,planet,116464000,"NASA Saturn Fact Sheet; JPL approximate Keplerian elements (Standish); IAU WGCCRE 2015 pole"),
                // ラニアケアの外の大きな銀河団（どの段の構成員でもないので、観測可能な宇宙の直下に置きます）。距離は視線速度 ÷ H0（67.4）。
                new CosmicNode("Coma","ObservableUniverse","Coma Cluster","かみのけ座銀河団",-1,marker,4.6*mpc,
                    "Abell 1656; NGC 4874; cz about 6,925 km/s (Struble & Rood 1999); r200 about 2.3 Mpc (Kubo et al. 2007)",false,194.8988,27.9593,103*mpc),
                new CosmicNode("Perseus","ObservableUniverse","Perseus Cluster","ペルセウス座銀河団",-1,marker,3.6*mpc,
                    "Abell 426; NGC 1275; cz about 5,366 km/s (Struble & Rood 1999); r200 about 1.8 Mpc",false,49.9507,41.5117,80*mpc),
            };
        }
    }
}
