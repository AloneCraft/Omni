using System;
using System.Collections.Generic;
using System.Globalization;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    public enum SolarLanguage{English,Japanese}

    /// <summary>
    /// HUD の文言表（日英）。HUD が画面に出す文字列はすべてこの表の ID を通し、表にない文字列は出しません
    /// （完全性は EditMode テストで検査: 全 ID に日英、{n} の並びが一致、HUD のソースの参照 ID が表にある）。
    /// 言語は <see cref="Resolve"/>: 起動引数・URL クエリ solar-lang=ja|en、無ければ実行環境の言語（Editor は Editor の言語、Player は OS の言語）。日本語のフォントが無い環境では英語にします。
    /// </summary>
    public static class SolarSystemStrings{
        public const string LanguageArgument="solar-lang=";
        private static readonly Dictionary<string,(string en,string ja)> Table=Build();
        public static SolarLanguage Language{get;set;}=SolarLanguage.English;

        public static IReadOnlyCollection<string> Ids=>Table.Keys;
        public static bool Contains(string id)=>Table.ContainsKey(id);
        public static string English(string id)=>Lookup(id).en;
        public static string Japanese(string id)=>Lookup(id).ja;

        public static string Get(string id){
            (string en,string ja)=Lookup(id);
            return Language==SolarLanguage.Japanese?ja:en;
        }

        /// <summary>ボタンのマウスオーバー説明がある文言 ID（ボタンの題が <c>Get(id)</c> と同じなら、<c>tip.&lt;id&gt;</c> が説明）。</summary>
        public static readonly string[] TooltipIds={
            "panel.go","panel.orbitView","panel.systemView","panel.approach","panel.land","panel.close",
            "time.slower","time.pause","time.play","time.faster","time.reverse","time.now",
            "toggle.labels","toggle.orbits","toggle.music","toggle.language","toggle.tech","toggle.measure","toggle.compare","toggle.explorationTour","preset.title",
        };

        /// <summary>ボタンの題（今の言語）から、そのボタンのマウスオーバー説明を返す（無ければ null）。</summary>
        public static string TooltipFor(string title){
            if(string.IsNullOrEmpty(title)){return null;}
            foreach(string id in TooltipIds){
                if(Get(id)==title){return Get("tip."+id);}
            }
            return null;
        }

        public static string Format(string id,params object[] arguments)=>string.Format(CultureInfo.InvariantCulture,Get(id),arguments);

        private static (string en,string ja) Lookup(string id){
            if(!Table.TryGetValue(id,out var entry)){throw new ArgumentException("文言表にない ID です: "+id);}
            return entry;
        }

        /// <summary>天体の表示名。</summary>
        public static string BodyName(SolarBody body)=>Get("body."+body);

        /// <summary>起動時の言語。引数が ja/en ならそれ、無ければ OS の言語が日本語のとき日本語。日本語のフォントが無ければ（引数が ja でも）英語。</summary>
        public static SolarLanguage Resolve(string argument,bool systemIsJapanese,bool japaneseFontAvailable){
            SolarLanguage wanted=systemIsJapanese?SolarLanguage.Japanese:SolarLanguage.English;
            if(string.Equals(argument,"ja",StringComparison.OrdinalIgnoreCase)){wanted=SolarLanguage.Japanese;}
            else if(string.Equals(argument,"en",StringComparison.OrdinalIgnoreCase)){wanted=SolarLanguage.English;}
            return wanted==SolarLanguage.Japanese&&!japaneseFontAvailable?SolarLanguage.English:wanted;
        }

        private static Dictionary<string,(string en,string ja)> Build(){
            var t=new Dictionary<string,(string,string)>();
            void Add(string id,string en,string ja)=>t.Add(id,(en,ja));
            Add("stream.wait","Preparing surface ahead — slowing movement","移動先の地表を生成中：移動速度を調整しています");
            Add("stream.capacity","Surface preparation reached its memory budget","移動先の地表準備がメモリ予算に達しています");
            Add("stream.failed","Surface data could not be prepared","移動先の地表データを準備できませんでした");
            Add("tour.failed","The tour stopped because the surface could not be prepared.","地表の準備を完了できなかったため、ツアーを停止しました。");
            Add("stream.unavailable","Waiting for a valid surface view","地表の視点情報を確認しています");
            // 天体名
            Add("body.Sun","Sun","太陽");Add("body.Mercury","Mercury","水星");Add("body.Venus","Venus","金星");Add("body.Earth","Earth","地球");Add("body.Moon","Moon","月");
            Add("body.Mars","Mars","火星");Add("body.Phobos","Phobos","フォボス");Add("body.Deimos","Deimos","ダイモス");
            Add("body.Jupiter","Jupiter","木星");Add("body.Io","Io","イオ");Add("body.Europa","Europa","エウロパ");Add("body.Ganymede","Ganymede","ガニメデ");Add("body.Callisto","Callisto","カリスト");
            Add("body.Saturn","Saturn","土星");Add("body.Mimas","Mimas","ミマス");Add("body.Enceladus","Enceladus","エンケラドス");Add("body.Tethys","Tethys","テティス");
            Add("body.Dione","Dione","ディオーネ");Add("body.Rhea","Rhea","レア");Add("body.Titan","Titan","タイタン");Add("body.Iapetus","Iapetus","イアペトス");
            Add("body.Uranus","Uranus","天王星");Add("body.Miranda","Miranda","ミランダ");Add("body.Ariel","Ariel","アリエル");Add("body.Umbriel","Umbriel","アンブリエル");
            Add("body.Titania","Titania","タイタニア");Add("body.Oberon","Oberon","オベロン");Add("body.Neptune","Neptune","海王星");Add("body.Triton","Triton","トリトン");
            Add("minor.Proteus","Proteus","プロテウス");Add("minor.Nereid","Nereid","ネレイド");Add("minor.Amalthea","Amalthea","アマルテア");Add("minor.Himalia","Himalia","ヒマリア");
            Add("minor.Eris","Eris","エリス");Add("minor.Haumea","Haumea","ハウメア");Add("minor.Makemake","Makemake","マケマケ");Add("minor.Gonggong","Gonggong","ゴンゴン");
            Add("minor.Quaoar","Quaoar","クワオアー");Add("minor.Orcus","Orcus","オルクス");Add("minor.Sedna","Sedna","セドナ");Add("minor.Arrokoth","Arrokoth","アロコス");
            Add("minor.Vesta","Vesta","ベスタ");Add("minor.Pallas","Pallas","パラス");Add("minor.Hygiea","Hygiea","ヒギエア");Add("minor.Juno","Juno","ジュノー");
            Add("minor.Eros","Eros","エロス");Add("minor.Hektor","Hektor","ヘクトル");
            Add("body.Pluto","Pluto","冥王星");Add("body.Charon","Charon","カロン");Add("body.Ceres","Ceres","ケレス");
            // 名場面
            Add("preset.title","Scenes","名場面");
            Add("preset.Eclipse2027.name","Total solar eclipse 2027","2027年 皆既日食");
            Add("preset.Eclipse2027.text","2 Aug 2027: the Moon's shadow sweeps across Egypt and the Red Sea (1 min per second).","2027年8月2日: 月の影がエジプトと紅海を横切ります（1秒で1分）。");
            Add("preset.LunarEclipse2028.name","Total lunar eclipse 2028","2028年 皆既月食");
            Add("preset.LunarEclipse2028.text","31 Dec 2028: the Moon enters Earth's shadow and glows copper-red from sunlight bent through Earth's atmosphere (1 min per second).","2028年12月31日: 月が地球の影に入り、地球の大気で曲がった太陽光で赤銅色に光ります（1秒で1分）。");
            Add("preset.IoShadow2026.name","Io's shadow on Jupiter","木星に落ちるイオの影");
            Add("preset.IoShadow2026.text","3 Oct 2026: Io's shadow, about 3,600 km across, crosses a planet 143,000 km wide (1 min per second).","2026年10月3日: 幅約3,600 kmのイオの影が、直径14万3千 kmの木星の面を横切ります（1秒で1分）。");
            Add("preset.SaturnRings2017.name","Saturn's rings, 2017","2017年 土星の環");
            Add("preset.SaturnRings2017.text","Oct 2017, rings wide open: the planet's shadow falls on the rings, and the rings' shadow on the southern hemisphere.","2017年10月、環が大きく開いた土星: 本体の影が環に、環の影が南半球に落ちます。");
            Add("preset.RingCrossing2025.name","Rings edge-on, 2025","2025年 環が消える日");
            Add("preset.RingCrossing2025.text","23 Mar 2025: Earth crosses Saturn's ring plane. Seen edge-on, rings over 270,000 km wide but under about a kilometre thick almost vanish.","2025年3月23日: 地球が土星の環の面を横切ります。幅27万 km以上で厚さ約1 km未満の環は、真横から見るとほとんど消えます。");
            Add("preset.Conjunction2020.name","Jupiter-Saturn conjunction 2020","2020年 木星と土星の大接近");
            Add("preset.Conjunction2020.text","22 Dec 2020: seen from Earth, Jupiter and Saturn come within 0.1 degrees, the closest in about 400 years.","2020年12月22日: 地球から見て木星と土星が0.1度まで近づきます。約400年ぶりの近さです。");
            Add("preset.MarsApproach2003.name","Mars at its closest, 2003","2003年 火星大接近");
            Add("preset.MarsApproach2003.text","27 Aug 2003: Mars comes within 55.8 million km of Earth, the closest in nearly 60,000 years.","2003年8月27日: 火星が地球に5580万 kmまで近づきます。約6万年ぶりの近さです。");
            Add("preset.VenusTransit2012.name","Transit of Venus 2012","2012年 金星の太陽面通過");
            Add("preset.VenusTransit2012.text","6 Jun 2012: Venus crosses the Sun's disc as seen from Earth. The next transit is in December 2117 (1 min per second).","2012年6月6日: 地球から見て金星が太陽の面を横切ります。次は2117年12月です（1秒で1分）。");
            Add("preset.JupiterSystem.name","Jupiter and its moons","木星と衛星");
            Add("preset.JupiterSystem.text","Jupiter spins once in 9.9 hours; Io circles it every 1.77 days (10 minutes per second).","木星は9.9時間で自転し、イオは1.77日で公転します（1秒で10分）。");
            Add("preset.SaturnSystem.name","Saturn and its moons","土星と衛星");
            Add("preset.SaturnSystem.text","Saturn, its rings and seven large moons (10 minutes per second).","土星と環、7つの大きな衛星（1秒で10分）。");
            Add("preset.EarthMoonSystem.name","Earth and the Moon","地球と月");
            Add("preset.PullBack.name","Pull back through the Solar System","太陽系を引いて見る");
            Add("preset.PullBack.text","Leave Earth and circle each planet out to Neptune, then rise about 100 au above the Sun: the asteroid belt, the Jupiter trojans and the Kuiper belt in one view (1 hour per second).","地球を出て、海王星まで惑星のまわりを回りながら離れ、太陽の約100天文単位の上空へ上がります。小惑星帯・木星のトロヤ群・カイパーベルトを一望します（1秒で1時間）。");
            Add("preset.AsteroidBelt.name","Asteroid belt and Jupiter's trojans","小惑星帯と木星のトロヤ群");
            Add("preset.AsteroidBelt.text","Look down on the inner Solar System from 11 au above the Sun. The 47,000 brightest asteroids fill the belt between Mars and Jupiter and gather in the two trojan clouds along Jupiter's orbit; the faint lines are their orbits (1 month per second).","太陽の 11 天文単位上空から内側の太陽系を見下ろします。明るい 4.7 万個の小惑星が、火星と木星の間の帯と、木星の軌道上の 2 つのトロヤ群に集まります。薄い線は軌道です（1 秒 = 1 か月）。");
            Add("preset.KuiperBelt.name","Kuiper belt and Pluto","カイパーベルトと冥王星");
            Add("preset.KuiperBelt.text","110 au above the Sun. The 7,000 known trans-Neptunian objects form a belt beyond Neptune; Pluto's orbit is tilted and crosses Neptune's (1 year per second).","太陽の 110 天文単位上空。既知の 7 千個の太陽系外縁天体が海王星の外に帯をつくり、冥王星の軌道は傾いて海王星の軌道と交差します（1 秒 = 1 年）。");
            Add("preset.PlutoSystem.name","Pluto and Charon","冥王星とカロン");
            Add("preset.PlutoSystem.text","Pluto and Charon lock their faces to each other and circle a point 2,100 km above Pluto's surface every 6.39 days. The south of both maps is unimaged and shown as an estimate (1 hour per second).","冥王星とカロンは同じ面を向け合い、冥王星の表面から 2,100 km 上の点のまわりを 6.39 日で回ります。両方の地図の南側は撮影されておらず、推定で描いています（1 秒 = 1 時間）。");
            Add("preset.ApproachMars.name","Descend to the Mars map","火星の地図まで降りる");
            Add("preset.ApproachMars.text","Circle down from the sunlit side until one texel of the OMEGA-derived albedo map covers one screen pixel, then stop: closer would only magnify it (about 16 seconds).","太陽の側から回り込んで降り、OMEGA 由来の反射率地図の 1 テクセルが画面の 1 画素に等しくなる高さで止まります。これより近づくと画像を引き伸ばすだけです（約 16 秒）。");
            Add("preset.ApproachGanymede.name","Descend to Ganymede","ガニメデまで降りる");
            Add("preset.ApproachGanymede.text","Descend until one texel of the Voyager/Galileo mosaic covers one screen pixel and stop there. The stop height follows the texture quality setting (about 16 seconds).","ボイジャーとガリレオのモザイクの 1 テクセルが画面の 1 画素に等しくなる高さまで降りて止まります。止まる高さは画像の品質設定に従います（約 16 秒）。");
            Add("preset.EarthMoonSystem.text","The Moon's orbit at true scale: 384,000 km, about 30 Earth diameters. Earth spins once in 24 s, the Moon circles it in 11 minutes (1 hour per second).","実寸の月の公転: 38万4千 km、地球の直径の約30倍。地球は24秒で1回転、月は11分で1周します（1秒で1時間）。");
            // 計測と大きさ比較
            Add("toggle.texture","Texture: {0}","画像: {0}");
            Add("texture.level0","Full","最高");Add("texture.level1","1/2","1/2");Add("texture.level2","1/4","1/4");Add("texture.level3","1/8","1/8");
            Add("toggle.measure","Measure","計測");Add("toggle.compare","Size","大きさ比較");
            Add("measure.title","Measure","計測");
            Add("measure.pickFirst","Click the first body","1つ目の天体をクリック");Add("measure.pickSecond","Click the second body","2つ目の天体をクリック");
            Add("measure.between","{0}  -  {1}","{0}  -  {1}");
            Add("measure.center","Center to center","中心どうし");Add("measure.surface","Surface to surface","表面どうし");Add("measure.light","Light travel time","光が届く時間");
            Add("measure.exit","Esc: finish","Esc: 終了");
            Add("unit.lightms","{0} ms","{0} ミリ秒");Add("unit.lights","{0} s","{0} 秒");Add("unit.lightmin","{0} min","{0} 分");Add("unit.lighth","{0} h","{0} 時間");Add("unit.lightd","{0} days","{0} 日");
            Add("compare.title","Size comparison","大きさ比べ");Add("compare.exit","Esc: back to the real positions","Esc: 実際の位置へ戻る");
            Add("compare.SunPlanets.name","Sun and planets","太陽と惑星");
            Add("compare.SunPlanets.text","All to true scale in one row (distances are not to scale). The Sun is about 109 times wider than Earth.","すべて実寸で一列に並べています（距離は実際とは違います）。太陽の直径は地球の約109倍です。");
            Add("compare.PlanetsMoon.name","Planets and the Moon, by size","惑星と月（大きさ順）");
            Add("compare.PlanetsMoon.text","Jupiter is about 11 times wider than Earth, and Earth is about 3.7 times wider than the Moon.","木星は地球の約11倍、地球は月の約3.7倍の直径です。");
            Add("compare.Dwarfs.name","Dwarf planets, moons and Mercury","準惑星と衛星・水星");
            Add("compare.Dwarfs.text","Pluto (2,377 km) is about two thirds the width of the Moon, and Charon (1,212 km) is half of Pluto. Ceres (940 km) is the largest object in the asteroid belt.","冥王星（2,377 km）は月の約 2/3 の直径で、カロン（1,212 km）は冥王星の半分です。ケレス（940 km）は小惑星帯で最大の天体です。");
            Add("compare.Moons.name","Large moons, Mercury and Earth","大きな衛星と水星・地球");
            Add("compare.Moons.text","Ganymede (5,268 km) and Titan (5,150 km) are larger than Mercury (4,879 km).","ガニメデ（5,268 km）とタイタン（5,150 km）は水星（4,879 km）より大きい衛星です。");
            // 画面の見出し
            Add("app.title","REAL SCALE","実寸の太陽系");
            Add("app.brand","OMNI/SOLAR SYSTEM","OMNI/SOLAR SYSTEM");
            Add("menu.title","Menu","メニュー");Add("menu.display","Display","表示");Add("menu.explore","Explore","探索");Add("menu.help","Help","ヘルプ");
            Add("menu.controls","Controls","操作");Add("menu.guide","Controls","操作ガイド");Add("menu.about","About this demo","このデモについて");
            Add("guide.select","Select a body\nClick or Space: alternate overview and surface / safe close view.","天体選択\nクリック／Space確定：全体と地表・安全な近景を切替。");
            Add("guide.camera","Camera\nLeft drag: orbit · Wheel: zoom · Right drag: look · WASD/QE: move · Esc: clear.","視点操作\n左ドラッグ：周回／ホイール：ズーム／右ドラッグ：見回し／WASD・QE：移動／Esc：解除。");
            Add("guide.time","Time\nSpace outside UI: pause/play · , and .: slower/faster · /: reverse · Backspace: now.","時間操作\nUI以外のSpace：停止・再生／, と .：遅く・速く／/：逆行／Backspace：現在。");
            Add("guide.display","Display\nH: hide UI · L: labels · O: orbits · M: music · F3: technical information.","表示切替\nH：UI非表示／L：ラベル／O：軌道線／M：音楽／F3：技術情報。");
            Add("app.credit","JPL/IAU  ·  NASA/USGS  ·  ESA/OMEGA: CC BY-NC 3.0 IGO  ·  non-commercial demo","JPL/IAU  ·  NASA/USGS  ·  ESA/OMEGA: CC BY-NC 3.0 IGO  ·  非営利限定デモ");
            // 時間
            Add("time.scale","TIME  {0}","時間  {0}");
            Add("time.slower","<<  Slower","<<  遅く");Add("time.faster","Faster  >>","速く  >>");
            Add("time.pause","Pause","停止");Add("time.play","Play","再生");Add("time.reverse","Reverse","逆行");Add("time.now","Now","現在");
            Add("scale.PAUSED","PAUSED","停止中");Add("scale.1 s/s","1 s/s","1 秒/秒");Add("scale.1 day/h","1 day/h","1 日/時");Add("scale.1 min/s","1 min/s","1 分/秒");Add("scale.10 min/s","10 min/s","10 分/秒");
            Add("scale.1 h/s","1 h/s","1 時間/秒");Add("scale.1 day/s","1 day/s","1 日/秒");Add("scale.1 week/s","1 week/s","1 週/秒");
            Add("scale.1 month/s","1 month/s","1 か月/秒");Add("scale.1 year/s","1 year/s","1 年/秒");
            Add("warn.range","Ephemeris valid 1900-2050: time stopped at the limit","暦の有効範囲は 1900〜2050 年: 端で時間を止めました");
            // 切り替え
            Add("toggle.labels","Labels","ラベル");Add("toggle.orbits","Orbit lines","軌道線");Add("toggle.music","Music","音楽");
            Add("toggle.language","日本語 / English","English / 日本語");Add("toggle.tech","Tech","技術情報");
            Add("setting.language","Language","言語");Add("language.english","English","English");Add("language.japanese","日本語","日本語");
            Add("setting.texture","Image quality","画像品質");
            Add("toggle.explorationTour","8-planet tour","8惑星ツアー");
            Add("tip.toggle.explorationTour","Start the tour and hide the interface. Press a key or click to show it while the tour continues; use Stop tour to end it.","ツアーを開始して画面の操作・説明を隠します。キーまたはクリックで表示を戻してもツアーは続き、停止ボタンで中止できます。");
            Add("tour.stop","Stop tour","ツアー停止");
            // 状態
            // 左の天体ツリー（太陽系 ▸ 惑星 ▸ 衛星）。
            Add("tree.title","Solar System","太陽系");
            Add("tree.inner","Inner planets (rocky)","内惑星（地球型）");
            Add("tree.outer","Outer planets (Jupiter- and Uranus-type)","外惑星（木星型・天王星型）");
            Add("tree.dwarf","Dwarf planets and small bodies","準惑星・小天体");
            Add("tree.noMoons","No moons","衛星なし");
            Add("tree.moonCount","{0}+ moons","衛星 {0} 個以上");
            Add("tree.pointOnly","Drawn as a point, not a sphere","点で表示（球では描きません）");
            Add("note.galilean","Galilean moon","ガリレオ衛星");
            Add("note.galileanLargest","Galilean moon, and the largest moon in the Solar System","ガリレオ衛星。太陽系で最大の衛星");
            Add("note.titan","Thick atmosphere; the second-largest moon in the Solar System","厚い大気を持つ。太陽系で第2の大きさの衛星");
            Add("note.geyser","Subsurface ocean with geysers","内部海・間欠泉を持つ");
            Add("note.retrograde","Retrograde orbit; Neptune's largest moon","逆行軌道。海王星で最大の衛星");
            Add("mode.follow","FOLLOWING  {0}","追従中  {0}");Add("mode.travel","TRAVELLING TO  {0}","移動中  {0}");Add("mode.free","FREE FLIGHT","自由飛行");
            Add("status.nearest","Nearest  {0}  ·  altitude  {1}","最寄り  {0}  ·  高度  {1}");
            Add("status.speed","Speed  {0}/s","速度  {0}/秒");
            Add("status.sunlight","Sunlight on  {0}  ({1} au)","照明の対象  {0}  ({1} au)");
            Add("status.fps","{0} FPS  ·  {1} ms","{0} FPS  ·  {1} ms");
            Add("status.edit","Edit mode  ·  press Play to run","編集中  ·  再生すると動きます");
            // 操作の説明
            Add("help.line","Arrows focus  ·  Space confirm  ·  body button: overview / surface  ·  drag orbit selected body  ·  wheel zoom  ·  right-drag look  ·  WASD/QE flight  ·  Esc clear  ·  H hide UI  ·  F3 tech",
                "矢印 フォーカス  ·  Space 確定  ·  天体ボタン 全体／地表切替  ·  ドラッグ 選択天体の周回  ·  ホイール ズーム  ·  右ドラッグ 見回し  ·  WASD/QE 移動  ·  Esc 解除  ·  H UI非表示  ·  F3 技術情報");
            Add("hint.start","Confirm a body button to alternate overview and surface / safe close view. Drag outside UI to orbit the selected body.","天体ボタンを確定するたびに全体と地表・安全な近景を切替。UI以外の左ドラッグで選択天体を周回。");
            // 情報パネル
            Add("panel.kind.star","Star","恒星");Add("panel.kind.planet","Planet","惑星");Add("panel.kind.moon","Moon","衛星");Add("panel.kind.dwarf","Dwarf planet","準惑星");
            Add("panel.mass","Mass","質量");Add("panel.radius","Mean radius","平均半径");Add("panel.density","Mean density","平均密度");
            Add("panel.gravity","Surface gravity","表面重力");Add("panel.escape","Escape velocity","脱出速度");
            Add("panel.rotation","Rotation period","自転周期");Add("panel.rotation.retrograde","{0} (retrograde)","{0}（逆行）");
            Add("panel.orbit","Orbit","軌道");Add("panel.orbit.line","a {0}  ·  e {1}  ·  i {2}°  ·  period {3}","長半径 {0}  ·  離心率 {1}  ·  傾き {2}°  ·  周期 {3}");
            Add("panel.orbit.plane","Reference plane","基準面");
            Add("plane.ecliptic","J2000 ecliptic (osculating elements)","J2000 黄道（接触要素）");
            // 小天体の層（全衛星・準惑星・小惑星・TNO）。添字は SolarMinorBodyKind。
            Add("panel.kind.minor.0","Moon","衛星");Add("panel.kind.minor.1","Dwarf planet","準惑星");Add("panel.kind.minor.2","Main-belt asteroid","小惑星帯の小惑星");
            Add("panel.kind.minor.3","Jupiter trojan","木星のトロヤ群");Add("panel.kind.minor.4","Trans-Neptunian object","太陽系外縁天体");Add("panel.kind.minor.5","Centaur","ケンタウルス族");
            Add("panel.kind.minor.6","Near-Earth asteroid","地球近傍小惑星");Add("panel.kind.minor.7","Small body","小天体");
            Add("panel.estimated","{0} (estimated)","{0}（推定）");
            Add("panel.magnitude","Absolute magnitude H","絶対等級 H");
            Add("panel.distance.camera","Distance from camera","カメラからの距離");
            Add("model.minorMoon","JPL mean orbital elements (Kepler motion with apsidal and nodal precession)","JPL の平均軌道要素（ケプラー運動、近点と昇交点の歳差つき）");
            Add("model.minorBody","JPL SBDB osculating elements (Kepler motion, no perturbations)","JPL SBDB の接触軌道要素（ケプラー運動、摂動なし）");
            Add("panel.error.minorMoon","Approximate: the orbit's size and plane are right, but small inner moons drift along the orbit within decades","概算: 軌道の大きさと面は正しいが、内側の小さな衛星は数十年で軌道上の位置がずれる");
            Add("panel.error.minorBody","Approximate: grows away from the 2026 epoch (planetary perturbations are not modeled)","概算: 2026 年の元期から離れるほど大きくなる（惑星の摂動を入れていない）");
            Add("panel.distance.sun","Distance from the Sun","太陽からの距離");Add("panel.distance.parent","Distance from {0}","{0} からの距離");
            Add("panel.speed","Speed","速さ");
            Add("panel.model","Ephemeris model","暦のモデル");Add("panel.error","Typical error","典型誤差");
            Add("model.none","Reference body","基準の天体");
            Add("model.standish","JPL approximate positions (Standish, 1800-2050)","JPL 近似暦（Standish、1800〜2050 年）");
            Add("model.moonSeries","Trigonometric series fitted to JPL Horizons","JPL Horizons へ当てた三角級数");
            Add("model.dwarf","Precessing Kepler ellipses fitted to JPL Horizons in 1-year windows (Pluto: system barycenter)","JPL Horizons へ 1 年ごとの窓で当てた歳差つきケプラー楕円（冥王星は系の重心）");
            Add("model.charon","Circular tidally locked orbit about Pluto (Charon always faces Pluto's longitude 0 meridian)","冥王星のまわりの円軌道（同期自転、カロンは冥王星の経度 0° の側にいつもいる）");
            Add("model.satellite","Precessing ellipses fitted to JPL Horizons, with perturbation terms","JPL Horizons へ当てた歳差楕円と摂動項");
            Add("panel.error.angle","{0}″ and {1} km","{0}″・{1} km");Add("panel.error.km","up to {0} km","最大 {0} km");Add("panel.error.none","(none)","（なし）");
            Add("panel.go","Go to","移動");Add("panel.orbitView","Orbit view","軌道の遠景");Add("panel.systemView","System view","惑星系の遠景");Add("panel.close","Close","閉じる");Add("panel.approach","Descend","降りる");Add("panel.land","Land","着陸");
            // ボタンのマウスオーバー説明（tip.<ボタンの題の ID>）
            Add("tip.panel.go","Fly the camera to the selected body.","選んだ天体へカメラを移動します。");
            Add("tip.panel.orbitView","Pull back to see the selected body's orbit (a satellite shows its parent planet).","選んだ天体の軌道が見える遠景へ引きます（衛星は親の惑星の遠景）。");
            Add("tip.panel.systemView","Pull back to see the planet and its moons together.","惑星と衛星がまとめて見える遠景へ引きます。");
            Add("tip.panel.land","Fly down to the ground of the selected body and stand on it (bodies with surface terrain).","選んだ天体の地面まで降りて、地上に立ちます（地形のある天体だけ）。");
            Add("tip.panel.approach","Descend toward the surface of the selected body (only when its surface image is loaded).","選んだ天体の地表へ降ります（地表の画像が読み込まれているときだけ）。");
            Add("tip.panel.close","Close this panel (Esc also clears the selection).","この欄を閉じます（Esc でも選択を解除できます）。");
            Add("tip.time.slower","Slow the flow of time by one step (,).","時間の進みを 1 段遅くします（,）。");
            Add("tip.time.pause","Stop or resume the flow of time (Space).","時間を止める／進めます（Space）。");
            Add("tip.time.play","Stop or resume the flow of time (Space).","時間を止める／進めます（Space）。");
            Add("tip.time.faster","Speed the flow of time up by one step (.).","時間の進みを 1 段速くします（.）。");
            Add("tip.time.reverse","Run time backwards or forwards.","時間を逆行／順行に切り替えます。");
            Add("tip.time.now","Set the date and time to the present (UTC).","日時を現在（UTC）に合わせます。");
            Add("tip.toggle.labels","Show or hide the body labels.","天体のラベルを表示／非表示にします。");
            Add("tip.toggle.orbits","Show or hide the orbit lines.","軌道線を表示／非表示にします。");
            Add("tip.toggle.music","Mute or unmute the music.","音楽を消す／出します。");
            Add("tip.toggle.language","Switch the HUD language between Japanese and English.","HUD の言語を日本語と英語で切り替えます。");
            Add("tip.toggle.tech","Show or hide the technical information (F3).","技術情報を表示／非表示にします（F3）。");
            Add("tip.toggle.measure","Measure the distance between two bodies: click the first, then the second (Esc finishes).","2 つの天体の間の距離を測ります。1 つ目、2 つ目の順にクリックします（Esc で終了）。");
            Add("tip.toggle.compare","Cycle the size comparison between bodies.","天体の大きさ比較を切り替えます。");
            Add("tip.preset.title","Open the list of ready-made scenes (camera, time and display settings in one).","名場面（カメラ・時間・表示をまとめた設定）の一覧を開きます。");
            Add("tip.preset.apply","Jump to this scene.","この名場面へ移ります。");
            Add("tip.toggle.texture","Choose the surface image quality (Full, 1/2, 1/4, 1/8). Lower is faster to load and uses less memory.","地表の画像の品質（最高・1/2・1/4・1/8）を切り替えます。下げると読み込みが速く、メモリも減ります。");
            // 単位
            Add("unit.day","{0} d","{0} 日");Add("unit.kg","{0} kg","{0} kg");Add("unit.density","{0} g/cm³","{0} g/cm³");Add("unit.gravity","{0} m/s²","{0} m/s²");
            Add("unit.kms","{0} km/s","{0} km/s");
            // 技術情報
            Add("tech.title","TECHNICAL","技術情報");
            Add("tech.float32","float32 camera error here  ±{0}","ここでカメラを float32 で持つと誤差  ±{0}");
            Add("tech.logical","Logical resolution  2^-96 m ≈ {0}","Logical の分解能  2^-96 m ≈ {0}");
            Add("tech.sunDistance","Distance from the Sun  {0}","太陽からの距離  {0}");
            Add("tech.brg","BatchRendererGroup  {0}","BatchRendererGroup  {0}");
            Add("tech.frame","Frame  {0} ms","フレーム  {0} ms");
            return t;
        }
    }
}
