using System;
using System.Collections.Generic;
using System.Globalization;

namespace Omni.CosmicScale{
    /// <summary>
    /// 宇宙イベント図鑑の HUD の文言表（日英）。言語の状態は CosmicScale の <see cref="CosmicStrings"/> と共有します。
    /// 英語は ASCII だけにします（Web 版の組込みフォントで欠ける記号を出さない。テストで検査）。説明文は出典の文章を写さず、自前で書いています。
    /// 映像が強調・仮定であるところは注記（.note）に書きます（DevelopmentDocs/Plans/CosmicEventsDesign.md）。
    /// </summary>
    public static class CosmicEventsStrings{
        private static readonly Dictionary<string,(string en,string ja)> Table=new Dictionary<string,(string,string)>{
            ["ev.brand"]=("O M N I   /   C O S M I C   E V E N T S","O M N I   /   C O S M I C   E V E N T S"),
            ["ev.title"]=("Cosmic Events","宇宙イベント図鑑"),
            ["ev.subtitle"]=("From a millisecond pulsar to a billion-year galaxy collision, in order of timescale.","ミリ秒のパルサーから億年の銀河衝突まで、時間の短い順に。"),
            ["ev.clock"]=("Time: 1 s = {0}","時間: 1秒 = {0}"),
            ["ev.clock.real"]=("Time: real time","時間: 実時間"),
            ["ev.tip.seek"]=("Click or drag along the bar to jump to any scene. When you let go, playback returns to what it was.","バーをクリック・ドラッグして好きな場面へ跳びます。離すと、元の再生の状態に戻ります。"),
            ["ev.elapsed"]=("Elapsed in the event: {0}","イベントの経過: {0}"),
            ["ev.paused"]=("Paused","一時停止中"),
            ["ev.editmode"]=("Edit Mode (not playing)","Edit Mode（再生していない）"),
            ["ev.unit.ms"]=("{0} ms","{0}ミリ秒"),
            ["ev.unit.s"]=("{0} s","{0}秒"),
            ["ev.unit.min"]=("{0} min","{0}分"),
            ["ev.unit.hour"]=("{0} hours","{0}時間"),
            ["ev.unit.hour.one"]=("1 hour","1時間"),
            ["ev.unit.day"]=("{0} days","{0}日"),
            ["ev.unit.day.one"]=("1 day","1日"),
            ["ev.unit.week"]=("{0} weeks","{0}週"),
            ["ev.unit.week.one"]=("1 week","1週"),
            ["ev.unit.month"]=("{0} months","{0}か月"),
            ["ev.unit.month.one"]=("1 month","1か月"),
            ["ev.unit.year"]=("{0} years","{0}年"),
            ["ev.unit.year.one"]=("1 year","1年"),
            ["ev.unit.large"]=("{0} million years","{0}万年"),
            ["ev.unit.huge"]=("{0} billion years","{0}億年"),

            ["ev.pulsar.title"]=("Pulsar (Crab Nebula)","パルサー（かに星雲）"),
            ["ev.pulsar.body"]=("A neutron star about 20 km across, left by the supernova of 1054, spins 30 times a second. Each time the beams from its magnetic poles sweep past Earth like a lighthouse, a pulse of light and radio waves arrives.","1054年の超新星が残した直径約20kmの中性子星が、1秒に30回転しています。磁極から出るビームが灯台のように地球をなでるたびに、光と電波のパルスが届きます。"),
            ["ev.pulsar.note"]=("The beams are drawn brighter and wider than real so they can be seen. Light from the surface is redshifted by gravity (about 24% cooler and dimmer), but the beams come from high above the star and barely change.","ビームの明るさと太さは見やすく強調しています。星の表面の光は重力で赤方偏移して（温度は約24%低く、暗く）描いていますが、ビームは星のずっと上から出るのでほとんど変わりません。"),
            ["ev.pulsar.seek"]=("Pulsar","パルサー"),

            ["ev.bbh.title"]=("Black holes merge","ブラックホールの合体と重力波"),
            ["ev.bbh.body"]=("Black holes of 36 and 29 solar masses collide, and three solar masses turn into ripples of spacetime (gravitational waves) within 0.2 seconds. LIGO caught this merger, 1.3 billion light-years away, in 2015: the first detection ever.","太陽の36倍と29倍のブラックホールが衝突し、太陽3個分の質量が、0.2秒で時空のゆがみの波（重力波）になりました。2015年に LIGO が初めて捉えた、13億光年先の合体です。"),
            ["ev.bbh.note"]=("Merging black holes give off no light and have no disk: the faint disks are drawn so they read as black holes. The gravitational waves are shown, exaggerated, as a rippling grid.","実際には光を出さず、円盤もありません。ブラックホールと分かるよう淡い円盤を描き、重力波は格子のゆがみとして強調しています。"),
            ["ev.bbh.seek"]=("BH merger","BH合体"),

            ["ev.bns.title"]=("Neutron stars merge","中性子星の合体"),
            ["ev.bns.body"]=("In 2017, two neutron stars merged 130 million light-years away. A gamma-ray burst arrived 1.7 seconds after the gravitational waves, and over the following days a fireball rich in heavy elements such as gold and platinum (a kilonova) spread out, turning from blue to red.","2017年、1億3000万光年先で2つの中性子星が合体しました。重力波の1.7秒後にガンマ線バーストが届き、続く数日、金やプラチナなどの重い元素を含む火の玉（キロノバ）が青から赤へ変わりながら広がりました。"),
            ["ev.bns.note"]=("A jet looks far brighter head-on (beaming). We saw this one from the side, so it looked dim. Gravitational waves are drawn, exaggerated, as a rippling grid.","ジェットは正面から見るほど眩しくなります（ビーミング）。この合体は斜めから見たので暗めでした。重力波は格子のゆがみとして強調して描いています。"),
            ["ev.bns.seek"]=("NS merger","中性子星合体"),

            ["ev.nsbh.title"]=("If the partner is a black hole","相手がブラックホールだと"),
            ["ev.nsbh.body"]=("A black hole of 9 solar masses swallowed a neutron star of 1.9 solar masses whole, without tearing it apart (GW200105, 2020). No flash and no kilonova are thought to have followed.","太陽の9倍のブラックホールが、1.9倍の中性子星を引き裂かずに丸呑みしました（2020年の GW200105）。閃光もキロノバも起きなかったと考えられています。"),
            ["ev.nsbh.note"]=("The faint disk is drawn so the black hole reads as one; the gravitational waves are shown, exaggerated, as a rippling grid.","ブラックホールと分かるよう淡い円盤を描き、重力波は格子のゆがみとして強調しています。"),

            ["ev.proxima.planet"]=("Proxima b","プロキシマ b"),
            ["ev.sun.earth"]=("Earth","地球"),
            ["ev.nova.dwarf"]=("White dwarf","白色矮星"),
            ["ev.collision.milkyway"]=("Milky Way","天の川銀河"),
            ["ev.collision.andromeda"]=("Andromeda","アンドロメダ銀河"),
            ["ev.magnetar.title"]=("A magnetar's giant flare","マグネターの巨大フレア"),
            ["ev.magnetar.body"]=("In 2004, the twisted magnetic field of the magnetar SGR 1806-20, 50,000 light-years away, snapped and reconnected. In 0.2 seconds it released as much energy as the Sun gives off in 250,000 years, and it shook Earth's upper atmosphere (the ionosphere).","2004年、5万光年先のマグネター SGR 1806-20 の、ねじれた磁場が一気につなぎ変わりました。0.2秒で太陽の25万年分のエネルギーを出し、地球の上層大気（電離層）まで揺さぶりました。"),
            ["ev.magnetar.note"]=("The field lines (twisting until they snap and reconnect) and the glow of the ionosphere are exaggerated so they can be seen.","磁力線（ねじれをためて切れ、繋ぎ直る）と地球の電離層の光は、見やすく強調して描いています。"),
            ["ev.magnetar.seek"]=("Magnetar","マグネター"),

            ["ev.proxima.title"]=("A flare on Proxima Centauri","プロキシマ・ケンタウリのフレア"),
            ["ev.proxima.body"]=("The nearest star to the Sun (4.2 light-years) is a small red dwarf. In 2019 its ultraviolet light grew 14,000 times brighter within seconds, blasting the close-in planet Proxima b. Small stars can flare far more violently than the Sun.","太陽に最も近い恒星（4.2光年）は、小さな赤色矮星です。2019年には数秒で紫外線が1万4000倍に明るくなり、すぐ外を回る惑星プロキシマ b を照らしました。小さい星ほど激しいフレアを起こします。"),
            ["ev.proxima.note"]=("The planet's size and distance are adjusted so it can be seen.","惑星の大きさと距離は見やすく変えています。"),
            ["ev.proxima.seek"]=("Stellar flare","恒星フレア"),

            ["ev.sun.title"]=("A solar storm","太陽の嵐"),
            ["ev.sun.body"]=("In October 2003, plasma rose from the edge of the Sun and a huge flare (X17) blazed above a sunspot. The cloud of plasma it threw out (a coronal mass ejection) reached Earth in about 19 hours, and auroras appeared far from the poles.","2003年10月、太陽の縁のプラズマが立ち上がり、黒点の上で巨大なフレア（X17）が光りました。噴き出したプラズマの雲（コロナ質量放出）は約19時間で地球に届き、各地でオーロラが見えました。"),
            ["ev.sun.note"]=("A coronal mass ejection usually takes 1 to 3 days. The sizes and the distance of Earth and the Sun are adjusted for viewing. The cloud is drawn in the three parts seen by coronagraphs: a bright front, a dark cavity and a bright core.","ふつうコロナ質量放出は1〜3日で届きます。地球と太陽の大きさと距離は見やすく変えています。雲は、コロナグラフで見える三部構造（明るい前面、暗い空洞、明るい核）で描いています。"),
            ["ev.sun.seek"]=("Solar storm","太陽の嵐"),

            ["ev.nova.title"]=("A nova (RS Ophiuchi)","新星（へびつかい座 RS 星）"),
            ["ev.nova.body"]=("Gas spiraling in from a red giant piles up on a white dwarf until it explodes in a thermonuclear blast. The star survives and erupts again every 15 to 20 years or so (most recently in 2006 and 2021).","赤色巨星から渦を巻いて流れ込んだガスが白色矮星の表面にたまり、核爆発を起こします。星は壊れず、約15〜20年ごとに繰り返し爆発します（最近は2006年と2021年）。"),
            ["ev.nova.note"]=("The white dwarf is drawn larger than real so it can be seen.","白色矮星の大きさは見やすく強調しています。"),
            ["ev.nova.seek"]=("Nova","新星"),

            ["ev.tde.title"]=("A star torn apart (AT2022cmc)","潮汐破壊イベント（AT2022cmc）"),
            ["ev.tde.body"]=("A star that strayed too close to a giant black hole was stretched into a long stream: half of it formed a glowing disk and half flew away. In this case a jet moving at nearly the speed of light pointed at Earth, so it looked bright from 8.5 billion light-years away.","巨大ブラックホールに近づいた星が細長く引き伸ばされ、半分は円盤になって輝き、半分は飛び去りました。この例では光速に近いジェットが地球の方を向き、約85億光年先でも明るく見えました。"),
            ["ev.tde.note"]=("Only about 1 percent of such events launch jets.","ジェットを出す例は約1%です。"),
            ["ev.tde.seek"]=("TDE","潮汐破壊"),

            ["ev.supernova.title"]=("If Betelgeuse went supernova","もしベテルギウスが超新星になったら"),
            ["ev.supernova.body"]=("When the core of Orion's red supergiant collapses, a shock wave blows the star apart. In Earth's night sky it would shine about as bright as a half moon for months.","オリオン座の赤色超巨星の中心が潰れると、衝撃波が星を吹き飛ばします。地球の夜空では、数か月のあいだ半月ほどの明るさに輝くと考えられています。"),
            ["ev.supernova.note"]=("An imagined scene: no one knows when it will explode. The end shows Betelgeuse at its brightest, in Earth's night sky.","仮定の場面です（爆発の時期は不明）。最後は、地球の夜空で最も明るい頃のベテルギウスです。"),
            ["ev.supernova.betelgeuse"]=("Betelgeuse (supernova)","ベテルギウス（超新星）"),
            ["ev.supernova.orion"]=("Orion","オリオン座"),
            ["ev.supernova.seek"]=("Supernova","超新星"),

            ["ev.m87.title"]=("The jet of M87","M87 のジェット"),
            ["ev.m87.body"]=("A 5,000-light-year jet shoots out of the black hole of 6.5 billion solar masses whose shadow was first imaged in 2019. Its bright knots appear to move at about six times the speed of light (apparent superluminal motion).","2019年に初めて影が撮られた太陽の65億倍のブラックホールから、5000光年のジェットが伸びています。光の塊は地球からは光速の約6倍で動いて見えます（見かけの超光速運動）。"),
            ["ev.m87.note"]=("The knots move almost toward us at nearly light speed, so their light arrives compressed in time. Nothing actually exceeds light speed.","塊は光速に近い速さでほぼこちらへ進むので、光の届く時間が縮んで速く見えます。実際に光速を超えてはいません。"),
            ["ev.m87.seek"]=("M87","M87"),
            ["ev.m87.knot"]=("Apparent speed: {0} times light speed","見かけの速さ: 光速の {0} 倍"),

            ["ev.oj287.title"]=("The twin black holes of OJ 287","OJ 287 の二重ブラックホール"),
            ["ev.oj287.body"]=("A smaller black hole circles a giant one about every 12 years and flashes each time it punches through the disk. These outbursts, about every 12 years, have arrived as predicted.","巨大ブラックホールのまわりを小さい方が約12年で回り、円盤を突き抜けるたびに閃光が起きます。約12年ごとの増光は予言どおりに観測されてきました。"),
            ["ev.oj287.note"]=("The orbit and the disk are adjusted for viewing.","軌道と円盤の大きさは見やすく変えています。"),
            ["ev.oj287.seek"]=("OJ 287","OJ 287"),

            ["ev.remnant.title"]=("Supernova remnants","超新星残骸"),
            ["ev.remnant.body"]=("Cassiopeia A, whose explosion was seen about 340 years ago, is still a bright shell. After tens of thousands of years a shell spreads into faint thin threads like the Veil Nebula in Cygnus, and slowly fades into interstellar space.","約340年前に爆発したカシオペア座 A は、まだ明るい殻です。数万年たつと、殻は はくちょう座の網状星雲のように淡く細い糸になって広がり、やがて星間空間に溶けていきます。"),
            ["ev.remnant.note"]=("Shown as one shell growing old; the two are different objects.","1つの殻の年の取り方として描いています（2つは別の天体です）。"),
            ["ev.remnant.seek"]=("Remnant","残骸"),

            ["ev.lifecycle.title"]=("The life of a massive star","重い星の一生"),
            ["ev.lifecycle.body"]=("A star is born in a cold cloud of gas, shines blue-white for a few million years, swells into a red supergiant, and explodes as a supernova. Its core is crushed into a neutron star 20 km across: a pulsar sweeping beams as it spins, or, with a magnetic field about 1000 times stronger, a magnetar.","冷たいガスの雲の中で星が生まれ、数百万年青白く輝いた後、赤色超巨星へ膨らんで超新星爆発を起こします。中心は直径20kmの中性子星に押しつぶされ、回りながらビームを振るパルサーに、磁場がさらに約1000倍強ければマグネターになります。"),
            ["ev.lifecycle.note"]=("Millions of years are greatly shortened. The star (about 20 solar masses) is one example, and a pulsar does not turn into a magnetar: the end shows the two kinds side by side.","数百万年を大きく縮めています。星（太陽の約20倍）は一例です。パルサーがマグネターに変わるのではなく、最後は2種類を並べて見せています。"),
            ["ev.lifecycle.seek"]=("Star life","星の一生"),
            ["ev.lifecycle.protostar"]=("Protostar","原始星"),
            ["ev.lifecycle.star"]=("Massive star","重い星"),
            ["ev.lifecycle.supergiant"]=("Red supergiant","赤色超巨星"),
            ["ev.lifecycle.pulsar"]=("Pulsar","パルサー"),
            ["ev.lifecycle.magnetar"]=("Magnetar","マグネター"),
            ["ev.starburst.title"]=("A starburst (M82)","スターバースト（M82）"),
            ["ev.starburst.body"]=("In the Cigar Galaxy M82, 12 million light-years away, a close pass by its neighbor M81 makes stars form about ten times faster than in the Milky Way. Supernovae go off one after another, and red winds of gas blow out above and below the disk.","1200万光年先の葉巻銀河 M82 では、隣の M81 との接近で星が天の川の約10倍の速さで生まれています。超新星が続けざまに起き、円盤の上下へ赤いガスの風が吹き出します。"),
            ["ev.starburst.note"]=("The winds are drawn brighter than real.","ガスの風の明るさは強調しています。"),
            ["ev.starburst.seek"]=("Starburst","スターバースト"),

            ["ev.collision.title"]=("The Milky Way meets Andromeda","天の川とアンドロメダの衝突"),
            ["ev.collision.body"]=("In about 4.5 billion years our galaxy and Andromeda may swing past each other a few times, trailing tidal tails, and finally settle into one large elliptical galaxy. Stars almost never hit each other.","約45億年後、私たちの銀河とアンドロメダ銀河は何度かすれ違いながら潮汐の尾を引き、やがて1つの大きな楕円銀河になると予想されています。星どうしはほとんどぶつかりません。"),
            ["ev.collision.note"]=("A prediction: recent studies put the chance of a collision at about one half.","将来の予想です。最近の観測では、衝突の確率は約半分という見積もりもあります。"),
            ["ev.collision.seek"]=("Collision","銀河衝突"),
        };

        public static IReadOnlyCollection<string> Ids=>Table.Keys;
        public static bool Has(string id)=>Table.ContainsKey(id);
        public static string English(string id)=>Lookup(id).en;
        public static string Japanese(string id)=>Lookup(id).ja;
        public static string Get(string id){(string en,string ja)=Lookup(id);return CosmicStrings.Language==CosmicLanguage.Japanese?ja:en;}
        public static string Format(string id,params object[] arguments)=>string.Format(CultureInfo.InvariantCulture,Get(id),arguments);
        private static (string en,string ja) Lookup(string id){
            if(!Table.TryGetValue(id,out var entry)){throw new ArgumentException("文言表にない ID です: "+id);}
            return entry;
        }

        /// <summary>時計の倍率（1 実秒あたりのイベントの秒）の表示。ちょうど 1 なら「実時間」。</summary>
        public static string Clock(double rate){
            if(Math.Abs(rate-1)<1e-3){return Get("ev.clock.real");}
            return Format("ev.clock",Amount(rate));
        }

        /// <summary>イベントの経過時間の表示。</summary>
        public static string Elapsed(double seconds)=>Format("ev.elapsed",Amount(seconds));

        /// <summary>時間の量（ミリ秒・秒・分・時間・日・週・か月・年、日本語は万年・億年、英語は百万年・十億年）。</summary>
        public static string Amount(double seconds){
            const double minute=60,hour=3600,day=86400,week=7*day;
            const double year=CosmicOrbit.JulianYearSeconds,month=year/12;
            // 倍率は対数で補間するので、ちょうど 1 日でも丸めで僅かに下回ることがある（「24時間」と出さないための許容）。
            const double tolerance=0.999;
            bool ja=CosmicStrings.Language==CosmicLanguage.Japanese;
            if(seconds<tolerance){return Format("ev.unit.ms",CosmicStrings.Significant(seconds*1000));}
            if(seconds<minute*tolerance){return Format("ev.unit.s",CosmicStrings.Significant(seconds));}
            if(seconds<hour*tolerance){return Format("ev.unit.min",CosmicStrings.Significant(seconds/minute));}
            if(seconds<day*tolerance){return Unit("ev.unit.hour",seconds/hour);}
            if(seconds<week*tolerance){return Unit("ev.unit.day",seconds/day);}
            if(seconds<month*tolerance){return Unit("ev.unit.week",seconds/week);}
            if(seconds<year*tolerance){return Unit("ev.unit.month",seconds/month);}
            double years=seconds/year;
            if(years<(ja?1e4:1e6)*tolerance){return Unit("ev.unit.year",years);}
            if(years<(ja?1e8:1e9)*tolerance){return Format("ev.unit.large",CosmicStrings.Significant(years/(ja?1e4:1e6)));}
            return Format("ev.unit.huge",CosmicStrings.Significant(years/(ja?1e8:1e9)));
        }

        private static string Unit(string id,double value){
            string text=CosmicStrings.Significant(value);
            return text=="1"?Get(id+".one"):Format(id,text);
        }
    }
}
