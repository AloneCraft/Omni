using System;
using System.Collections.Generic;
using System.Globalization;

namespace Omni.CosmicScale{
    /// <summary>
    /// 階層の Scene の HUD の文言表（日英）。言語の状態・単位の表記・技術情報は CosmicScale の <see cref="CosmicStrings"/> と共有します。
    /// 英語は ASCII だけにします（Web 版は組込みフォントで欠ける記号を出さない。テストで検査）。説明文は出典の文章を写さず、自前で書いています。
    /// </summary>
    public static class CosmicHierarchyStrings{
        private static readonly Dictionary<string,(string en,string ja)> Table=new Dictionary<string,(string,string)>{
            ["hier.brand"]=("O M N I   /   C O S M I C   H I E R A R C H Y","O M N I   /   C O S M I C   H I E R A R C H Y"),
            ["hier.title"]=("Nested in the Universe","宇宙の入れ子"),
            ["hier.subtitle"]=("Every level is part of the next. One Omni Logical space from the Moon to the edge of the observable universe.","どの段も上の段の一部。月から観測可能な宇宙の果てまで、ひとつの Omni Logical 空間です。"),
            ["hier.tree"]=("Nested levels","入れ子の階層"),
            ["hier.time"]=("Time: 1 s = {0}","時間: 1秒 = {0}"),
            ["hier.unit.hour"]=("{0} hours","{0}時間"),
            ["hier.unit.day"]=("{0} days","{0}日"),
            ["hier.unit.year"]=("{0} years","{0}年"),
            ["hier.unit.myr"]=("{0} million years","{0}万年"),
            ["hier.unit.hour.one"]=("{0} hour","{0}時間"),
            ["hier.unit.day.one"]=("{0} day","{0}日"),
            ["hier.unit.year.one"]=("{0} year","{0}年"),
            ["hier.note.estimated"]=("Positions or shapes are partly estimated.","位置・形の一部は推定です。"),
            ["hier.note.static"]=("Galaxies and larger structures are placed at their observed positions; their motions are not animated.","銀河より大きな構造は観測された位置に置いています（運動は描いていません）。"),
            ["hier.note.lens"]=("The black hole bends the light of the objects behind it.","ブラックホールが後ろの天体の光を曲げています。"),
            ["hier.note.approximate"]=("Shapes are procedural approximations.","形は手続き生成による概略です。"),
            ["hier.label.sun.direction"]=("Sun (true direction)","太陽（実際の方向）"),
            ["hier.hint"]=("Drag rotate   Space pause   <- -> previous/next   Wheel scrub   Home restart   L language   M music   O wipe   H hide UI   F3 tech   R light-speed view",
                "ドラッグ 回転   Space 一時停止   ← → 前/次   ホイール 前後   Home 最初から   L 言語   M 音楽   O ワイプ   H UI非表示   F3 技術情報   R 光速の見え方"),
            ["hier.hint.web"]=("Drag rotate   Space pause   <- -> previous/next   Wheel scrub   Home restart   M music   O wipe   H hide UI   F3 tech   R light-speed view",
                "Drag rotate   Space pause   <- -> previous/next   Wheel scrub   Home restart   M music   O wipe   H hide UI   F3 tech"),
            ["hier.key.moon.title"]=("The Moon","月"),
            ["hier.key.moon.body"]=("3,475 km across. It is lit by the Sun from where the Sun really is at this moment.","直径 3,475 km。いまの瞬間の実際の太陽の向きで照らしています。"),
            ["hier.key.earth.title"]=("The Moon around the Earth","地球のまわりを回る月"),
            ["hier.key.earth.body"]=("The Moon circles the Earth every 27.3 days, about 384,400 km away.","月は約 38万4,400 km 離れて、27.3日で地球のまわりを回ります。"),
            ["hier.key.saturn.title"]=("Saturn and its rings","土星とその環"),
            ["hier.key.saturn.body"]=("Saturn orbits the Sun at about 9.5 AU (1.4 billion km) every 29.5 years. Its rings, 280,000 km across but often only about 10 m thick, are countless pieces of water ice.","土星は太陽から約 9.5 au（14億 km）の所を 29.5 年で回ります。環は差し渡し 28万 km もあるのに、厚さは多くの所でわずか 10 m ほど。砂粒から岩ほどの無数の水の氷です。"),
            ["hier.key.sun.title"]=("The Earth around the Sun","太陽のまわりを回る地球"),
            ["hier.key.sun.body"]=("The Earth circles the Sun once a year at 150 million km (1 AU). The Moon's orbit is too small to see from here.","地球は 1億5,000万 km（1天文単位）離れて、1年で太陽のまわりを回ります。ここからは月の軌道は小さすぎて見えません。"),
            ["hier.key.galaxy.title"]=("The Sun around the center of the Milky Way","天の川銀河の中心のまわりを回る太陽"),
            ["hier.key.galaxy.body"]=("The Sun circles Sagittarius A*, the black hole at the center of our galaxy 27,000 light-years away, once every 230 million years.","太陽は 2万7,000光年離れた銀河の中心のブラックホール、いて座A* のまわりを約 2億3,000万年で回ります。"),
            ["hier.key.lens.title"]=("The Sun seen through Sagittarius A*","いて座A* 越しに見る太陽"),
            ["hier.key.lens.body"]=("From the far side of the black hole, the light of the Sun 27,000 light-years away is bent by gravity into a ring (an Einstein ring).","ブラックホールの向こう側から見ると、2万7,000光年先の太陽の光が重力で曲げられ、光の輪（アインシュタインリング）になります。"),
            ["hier.key.lens2.title"]=("Moving the viewpoint","視点を動かす"),
            ["hier.key.lens2.body"]=("As the view moves, the ring breaks into arcs and the images of the Sun and the Milky Way slide around the black hole.","視点を動かすと輪は弧に分かれ、太陽と天の川の像がブラックホールのまわりをすべるように動きます。"),
            ["hier.key.galaxy2.title"]=("The Milky Way","天の川銀河"),
            ["hier.key.galaxy2.body"]=("About 100,000 light-years across, with the Large and Small Magellanic Clouds as companions.","直径約 10万光年。大マゼラン雲と小マゼラン雲を伴っています。"),
            ["hier.key.group.title"]=("The Milky Way in the Local Group","局所銀河群の中の天の川銀河"),
            ["hier.key.group.body"]=("The Milky Way and the Andromeda Galaxy, 2.55 million light-years apart, are the two largest of the dozens of galaxies in the Local Group.","天の川銀河と 255万光年先のアンドロメダ銀河は、数十個の銀河からなる局所銀河群の二大銀河です。"),
            ["hier.key.virgo.title"]=("The Local Group in the Virgo Supercluster","おとめ座超銀河団の中の局所銀河群"),
            ["hier.key.virgo.body"]=("The Local Group lies near the edge of the Virgo Supercluster, 54 million light-years from the Virgo Cluster at its heart.","局所銀河群は、中心のおとめ座銀河団から 5,400万光年離れた、おとめ座超銀河団の端の近くにあります。"),
            ["hier.key.laniakea.title"]=("The Virgo Supercluster in Laniakea","ラニアケア超銀河団の中のおとめ座超銀河団"),
            ["hier.key.laniakea.body"]=("Laniakea, about 520 million light-years across, is the basin of galaxy flows that contains the Virgo Supercluster. Its center lies near the Great Attractor.","ラニアケア超銀河団（直径約 5億2,000万光年）は、おとめ座超銀河団を含む銀河の流れの集まりです。中心はグレートアトラクターの近くです。"),
            ["hier.key.filament.title"]=("Laniakea in a filament","フィラメントの中のラニアケア"),
            ["hier.key.filament.body"]=("The Pisces-Cetus Supercluster Complex is a filament of superclusters about 1 billion light-years long. Pulling out of Laniakea, we pass through it. Its axis and width are estimates.","うお座・くじら座超銀河団複合体は、長さ約 10億光年の超銀河団のフィラメントです。ラニアケアから引いていく途中で、その中を通り抜けます。軸と幅は推定です。"),
            ["hier.key.inmw.title"]=("Among the stars of the Milky Way","天の川銀河の星々の中"),
            ["hier.key.inmw.body"]=("The bright stars around the Sun, from the Yale Bright Star Catalogue. The nearest, Alpha Centauri, is 4.4 light-years away.","太陽のまわりの明るい星々（エール輝星カタログ）。最も近いアルファ・ケンタウリは 4.4 光年先です。"),
            ["hier.key.leavemw.title"]=("Leaving the disk","円盤の外へ"),
            ["hier.key.leavemw.body"]=("Rising out of the Milky Way's disk, about 1,000 light-years thick. Stars beyond the catalogue follow a model of the galaxy (estimated).","厚さ約 1,000 光年の天の川銀河の円盤から上へ出ます。カタログより遠い星は銀河のモデルで置いています（推定）。"),
            ["hier.key.inlg.title"]=("Inside the Local Group","局所銀河群の中"),
            ["hier.key.inlg.body"]=("Between the Milky Way and Andromeda. Each point is a galaxy at its measured position.","天の川銀河とアンドロメダ銀河のあいだ。点の一つひとつが、測られた位置の銀河です。"),
            ["hier.key.invirgo.title"]=("Inside the Virgo Supercluster","おとめ座超銀河団の中"),
            ["hier.key.invirgo.body"]=("Galaxies of the 2MASS Redshift Survey, placed at the distance given by their redshift.","2MASS 赤方偏移サーベイの銀河を、赤方偏移から求めた距離に置いています。"),
            ["hier.key.inlaniakea.title"]=("Inside Laniakea","ラニアケアの中"),
            ["hier.key.inlaniakea.body"]=("Tens of thousands of measured galaxies trace the walls and filaments around us.","数万の実測の銀河が、私たちのまわりの壁やフィラメントをなぞります。"),
            ["hier.key.inuniverse.title"]=("Inside the observable universe","観測可能な宇宙の中"),
            ["hier.key.inuniverse.body"]=("The cosmic web extends in every direction, out to the edge that light has had time to reach.","宇宙の網は、光が届く時間のあった果てまで、あらゆる方向に広がります。"),
            ["hier.key.back.filament.title"]=("Back toward home","ふたたび私たちの方へ"),
            ["hier.key.back.filament.body"]=("Now in reverse: from the edge of the observable universe toward one particular black hole.","ここからは逆向きに、観測可能な宇宙の果てから、ひとつのブラックホールへ向かいます。"),
            ["hier.key.back.laniakea.title"]=("Into Laniakea","ラニアケアへ"),
            ["hier.key.back.laniakea.body"]=("Entering our supercluster from outside.","外から私たちの超銀河団へ入ります。"),
            ["hier.key.back.virgo.title"]=("Into the Virgo Supercluster","おとめ座超銀河団へ"),
            ["hier.key.back.virgo.body"]=("Toward its edge, where the Local Group lies.","局所銀河群のある、その端の方へ。"),
            ["hier.key.back.group.title"]=("Into the Local Group","局所銀河群へ"),
            ["hier.key.back.group.body"]=("The Milky Way and Andromeda ahead.","前方に天の川銀河とアンドロメダ銀河。"),
            ["hier.key.back.galaxy.title"]=("Into the Milky Way","天の川銀河へ"),
            ["hier.key.back.galaxy.body"]=("Diving toward the center, 27,000 light-years from the Sun.","太陽から 2万7,000 光年の中心へ降りていきます。"),
            ["hier.key.back.center.title"]=("The galactic center","銀河の中心"),
            ["hier.key.back.center.body"]=("Old stars of the bulge crowd around Sagittarius A*.","バルジの古い星々が いて座A* を取り巻きます。"),
            ["hier.key.back.hole.title"]=("Sagittarius A*","いて座A*"),
            ["hier.key.back.hole.body"]=("A black hole of 4.3 million solar masses. Its event horizon is about 25 million km across.","太陽の 430 万倍の質量のブラックホール。事象の地平面の直径は約 2,500 万 km です。"),
            ["hier.plunge.title"]=("Falling into Sagittarius A*","いて座A* へ落ちる"),
            ["hier.plunge.body"]=("Free fall into a non-rotating black hole of 4.3 million solar masses. Light from the disk and the sky is bent, doubled and mirrored; after the event horizon the sky shrinks behind us.","太陽の 430 万倍の質量の、回転しないブラックホールへの自由落下。円盤と空の光は曲げられ、二重になり、鏡像になります。事象の地平面を越えると、空は後ろへ縮んでいきます。"),
            ["hier.plunge.radius"]=("{0} Rs from the center ({1} million km)","中心から {0} Rs（{1} 万 km）"),
            ["hier.plunge.speed"]=("Falling at {0}% of the speed of light (seen by a hovering observer)","落下の速さ: 光速の {0}%（その場に静止した観測者から見て）"),
            ["hier.plunge.horizon"]=("Event horizon in {0} s of the camera's own time","事象の地平面まで、カメラの時間で {0} 秒"),
            ["hier.plunge.inside"]=("Inside the event horizon: every path leads to the center. {0} s left before tidal forces tear the camera apart.","事象の地平面の内側: どの道も中心へ向かいます。潮汐力でカメラが壊れるまで あと {0} 秒。"),
            ["hier.plunge.note"]=("Ray traced in Schwarzschild spacetime for a freely falling camera. Time runs faster outside the horizon and in real time inside.","自由落下するカメラから見た光を、シュバルツシルト時空で追跡しています。地平面の外は時間を速め、内側は実時間です。"),
            ["hier.flyby.star.o"]=("O-type main-sequence star","O型の主系列星"),
            ["hier.flyby.star.b"]=("B-type main-sequence star","B型の主系列星"),
            ["hier.flyby.star.a"]=("A-type main-sequence star","A型の主系列星"),
            ["hier.flyby.star.f"]=("F-type main-sequence star","F型の主系列星"),
            ["hier.flyby.star.g"]=("G-type main-sequence star (like the Sun)","G型の主系列星（太陽と同じ型）"),
            ["hier.flyby.star.k"]=("K-type main-sequence star","K型の主系列星"),
            ["hier.flyby.star.m"]=("Red dwarf (M type)","M型の赤色矮星"),
            ["hier.flyby.star.kgiant"]=("K-type red giant","K型の赤色巨星"),
            ["hier.flyby.star.mgiant"]=("M-type red giant","M型の赤色巨星"),
            ["hier.flyby.star.bsupergiant"]=("Blue supergiant","青色超巨星"),
            ["hier.flyby.star.rsupergiant"]=("Red supergiant","赤色超巨星"),
            ["hier.flyby.star.wd"]=("White dwarf","白色矮星"),
            ["hier.flyby.nebula.ring"]=("Planetary nebula (ring)","惑星状星雲（環状）"),
            ["hier.flyby.nebula.bipolar"]=("Planetary nebula (bipolar)","惑星状星雲（双極）"),
            ["hier.flyby.nebula.helix"]=("Planetary nebula","惑星状星雲"),
            ["hier.flyby.nebula.remnant"]=("Supernova remnant","超新星残骸"),
            ["hier.flyby.nebula.hii"]=("Emission nebula (H II region)","散光星雲（HII 領域）"),
            ["hier.flyby.nebula.pillars"]=("Star-forming region","星形成領域"),
            ["hier.flyby.galaxy.spiral"]=("Spiral galaxy","渦巻銀河"),
            ["hier.flyby.galaxy.irregular"]=("Irregular galaxy","不規則銀河"),
            ["hier.flyby.galaxy.dwarf"]=("Dwarf irregular galaxy","矮小不規則銀河"),
            ["hier.flyby.galaxy.elliptical"]=("Elliptical galaxy","楕円銀河"),
            ["hier.flyby.galaxy.dwarfelliptical"]=("Dwarf elliptical galaxy","矮小楕円銀河"),
            ["hier.flyby.label"]=("{0} (placed by probability) - closest {1}","{0}（確率で置いた天体）・最接近 {1}"),
            ["hier.flyby.label.star"]=("{0} (placed by probability, disk enlarged) - closest {1}","{0}（確率で置いた天体・円盤は拡大）・最接近 {1}"),
            ["hier.note.flyby"]=("Stars, nebulae and galaxies passing close by are placed by probability from real number densities and change with each playback. Star disks are enlarged.","近くを通る恒星・星雲・銀河は、実際の数密度から確率で置いたもので、再生のたびに変わります。恒星の円盤は拡大して描いています。"),
            ["hier.note.clusters"]=("Galaxies are drawn 4 times larger than their estimated size; the soft glow of each cluster stands for its hot gas and intracluster light (exaggerated).","銀河の形は推定の大きさの 4 倍に拡大し、銀河団の淡い光は団内の高温ガスと星の光を表したものです（強調した表現）。"),
            ["hier.note.catalog"]=("Stars: Yale Bright Star Catalogue (some distances estimated). Galaxies: 2MASS Redshift Survey. The faint Milky Way light is computed from the density model (estimated).","恒星: エール輝星カタログ（一部の距離は推定）。銀河: 2MASS 赤方偏移サーベイ。天の川の淡い光は密度のモデルから計算（推定）。"),
            ["hier.rel.line"]=("Near light speed: drawn at {0} c (actual gamma = {1}) - time passed outside: {2}","光速に近い旅: 光速の {0} 倍（実際は γ = {1}）・外で過ぎた時間 {2}"),
            ["hier.seek.moon"]=("Moon","月"),["hier.seek.earth"]=("Earth","地球"),["hier.seek.saturn"]=("Saturn","土星"),["hier.seek.sun"]=("Sun","太陽"),["hier.seek.milkyway"]=("Milky Way","天の川"),
            ["hier.seek.lens"]=("Lensing","重力レンズ"),["hier.seek.group"]=("Local Group","局所銀河群"),["hier.seek.virgo"]=("Virgo","おとめ座"),
            ["hier.seek.laniakea"]=("Laniakea","ラニアケア"),["hier.seek.complex"]=("Complex","複合体"),["hier.seek.universe"]=("Universe","宇宙"),
            ["hier.seek.return"]=("Return","復路"),["hier.seek.plunge"]=("Plunge","突入"),
            ["hier.rel.note"]=("Light gathers ahead and turns blue and bright; behind, it spreads out, reddens and dims. The speed (at most 0.9 c) and the brightness change are compressed so that the view stays visible, and strong blueshift is emphasized in violet (thermal starlight would stop at bluish white); the time outside follows physics.","光は進む向きへ集まって青く明るくなり、後ろでは広がって赤く暗くなります。見えなくならないよう、速さ（光速の 0.9 倍以下）と明るさの変化は縮め、強い青方偏移は紫で強調しています（星の熱放射は物理では青白どまり）。外の時間は物理どおりです。"),
            ["hier.dur.second"]=("{0} s","{0} 秒"),
            ["hier.dur.minute"]=("{0} min {1} s","{0} 分 {1} 秒"),
            ["hier.dur.day"]=("{0} days","{0} 日"),
            ["hier.dur.year"]=("{0} years","{0} 年"),
            ["hier.dur.large"]=("{0} million years","{0} 万年"),
            ["hier.dur.huge"]=("{0} billion years","{0} 億年"),
            ["hier.key.universe.title"]=("The Observable Universe","観測可能な宇宙"),
            ["hier.key.universe.body"]=("Everything whose light could have reached us: 93 billion light-years across. Its center is the observer: us.","光が私たちに届きうる範囲のすべて。直径 930億光年。その中心は観測者、つまり私たちです。"),
        };
        public static IReadOnlyCollection<string> Ids=>Table.Keys;
        public static string English(string id)=>Lookup(id).en;
        public static string Japanese(string id)=>Lookup(id).ja;
        public static string Get(string id){(string en,string ja)=Lookup(id);return CosmicStrings.Language==CosmicLanguage.Japanese?ja:en;}
        public static string Format(string id,params object[] arguments)=>string.Format(CultureInfo.InvariantCulture,Get(id),arguments);
        private static (string en,string ja) Lookup(string id){
            if(!Table.TryGetValue(id,out var entry)){throw new ArgumentException("文言表にない ID です: "+id);}
            return entry;
        }
        public static string Name(CosmicNode node)=>CosmicStrings.Language==CosmicLanguage.Japanese?node.NameJa:node.NameEn;

        /// <summary>時間の倍率（シミュレーションの秒 / 実時間の秒）の表示。時間・日・年・百万年。</summary>
        public static string Rate(double rate){
            const double hour=3600,day=86400;
            double year=CosmicOrbit.JulianYearSeconds;
            // 倍率は対数で補間するので、ちょうど 1 日でも丸めで僅かに下回ることがあります（「24時間」と出さないための許容）。
            const double tolerance=0.999;
            if(rate<day*tolerance){return Unit("hier.unit.hour",rate/hour);}
            if(rate<year*tolerance){return Unit("hier.unit.day",rate/day);}
            if(rate<1e6*year*tolerance){return Unit("hier.unit.year",rate/year);}
            double millions=rate/year/1e6;
            return Format("hier.time",Format("hier.unit.myr",CosmicStrings.Significant(CosmicStrings.Language==CosmicLanguage.Japanese?millions*100:millions)));
        }
        /// <summary>時間の長さの表示（秒・分・日・年、日本語は万年・億年、英語は百万年・十億年）。</summary>
        public static string Duration(double seconds){
            double year=CosmicOrbit.JulianYearSeconds;
            bool ja=CosmicStrings.Language==CosmicLanguage.Japanese;
            if(seconds<60){return Format("hier.dur.second",seconds.ToString("0",CultureInfo.InvariantCulture));}
            if(seconds<3600){int s=(int)seconds;return Format("hier.dur.minute",(s/60).ToString(CultureInfo.InvariantCulture),(s%60).ToString(CultureInfo.InvariantCulture));}
            if(seconds<year){return Format("hier.dur.day",CosmicStrings.Significant(seconds/86400));}
            double years=seconds/year;
            if(years<(ja?1e4:1e6)){return Format("hier.dur.year",CosmicStrings.Significant(years));}
            if(years<(ja?1e8:1e9)){return Format("hier.dur.large",CosmicStrings.Significant(years/(ja?1e4:1e6)));}
            return Format("hier.dur.huge",CosmicStrings.Significant(years/(ja?1e8:1e9)));
        }

        /// <summary>大きな数の表示（1000 未満は小数、以上は「1.2x10^15」）。</summary>
        public static string Scientific(double value){
            if(!(value<1e300)){return "inf";}
            if(value<1000){return value.ToString(value<10?"0.00":"0.0",CultureInfo.InvariantCulture);}
            int exponent=(int)Math.Floor(Math.Log10(value));
            return (value/Math.Pow(10,exponent)).ToString("0.0",CultureInfo.InvariantCulture)+"x10^"+exponent.ToString(CultureInfo.InvariantCulture);
        }

        private static string Unit(string id,double value){
            string text=CosmicStrings.Significant(value);
            return Format("hier.time",Format(text=="1"?id+".one":id,text));
        }
    }
}
