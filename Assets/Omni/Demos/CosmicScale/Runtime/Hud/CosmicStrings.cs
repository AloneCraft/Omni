using System;
using System.Collections.Generic;
using System.Globalization;

namespace Omni.CosmicScale{
    public enum CosmicLanguage{English,Japanese}

    /// <summary>
    /// CosmicScale の HUD の文言表（日英）。HUD が画面に出す文字列はこの表と <see cref="CosmicCatalog"/> の名前・説明だけです。
    /// 2026-10-02 のユーザー判断: 既定は実行環境の言語（Editor は Editor の言語、Player は OS の言語）、Windows は OS の日本語フォント、Web（WebGPU）版は英語のみ（Unity の Web プレイヤーは
    /// OS のフォントを読めず、フォントを同梱しないため）。英語の文字列は ASCII だけにします（組込みフォントで欠ける記号を出さない。テストで検査）。
    /// </summary>
    public static class CosmicStrings{
        public const string LanguageArgument="cosmic-lang=";
        private static readonly Dictionary<string,(string en,string ja)> Table=new Dictionary<string,(string,string)>{
            ["app.brand"]=("O M N I   /   C O S M I C   S C A L E","O M N I   /   C O S M I C   S C A L E"),
            ["app.title"]=("From a Proton to the Observable Universe","陽子から観測可能な宇宙まで"),
            ["app.subtitle"]=("One continuous camera move through a single Omni Logical space","ひとつの Omni Logical 空間を、カメラが途切れずに後退します"),
            ["pullback.sand"]=("{0} above the surface. The ground is regolith: grains and ripples from millimetres to centimetres.","月面から{0}。足元はレゴリス（砂）。粒や細かい凹凸は mm〜cm。"),
            ["pullback.craters"]=("{0} above the surface. The balls shrink; dents the size of footprints and small craters come into view.","月面から{0}。ボールが小さくなり、足跡ほどの凹みや小さなクレーターが見えてくる。"),
            ["pullback.mountains"]=("{0} above the surface. Hills and crater walls a few kilometres high. The terrain is real lunar elevation data (LOLA).","月面から{0}。数 km の丘やクレーターの壁。地形は月の実測の標高（LOLA）。"),
            ["pullback.horizon"]=("{0} above the surface. The horizon starts to curve, and the balls can no longer be seen.","月面から{0}。地平線が曲がり始め、ボールはもう見えない。"),
            ["pullback.sphere"]=("{0} above the surface. The Moon is a sphere about 3,475 km across, and the Earth and the stars come into view.","月面から{0}。月は直径約 3,475 km の球。地球や星が見えてくる。"),
            ["caption.row"]=("Sizes are real. Objects are lined up side by side for comparison.","大きさは実寸。比較のために横に並べています。"),
            ["caption.map"]=("From here on, structures are shown at their real positions around the Milky Way.","ここからは天の川銀河を中心に、実際の位置で表示しています。"),
            ["caption.approximate"]=("Shapes are procedural approximations.","形は手続き生成による概略です。"),
            ["caption.uncertain"]=("Size estimate is uncertain.","大きさの推定には幅があります。"),
            // 見えるのは地平面ではなく、その外の影（光が捕まる範囲。半径はシュヴァルツシルト半径の約 2.6 倍）と光る円盤なので、
            // 梯子の大きさ（地平面）より大きく見えます（いて座A* はアルデバランより大きく見える。2026-10-05 のユーザーの判断で説明を足す）。
            ["caption.horizon"]=("Horizon = the boundary light cannot leave. Shadow = where light is captured, about 2.6 times the horizon. The glowing disk reaches farther out.",
                "地平面＝光も出られない境界。影＝光が捕まる範囲（地平面の約 2.6 倍）。光る円盤はさらに外まで広がる。"),
            ["caption.neutron"]=("Unlike a black hole the surface is visible, but light bends: the star looks about {0} times larger and part of the far side shows, and its light is redshifted by gravity. Spin shown slowed (real period {1} ms); the fast spin bulges the equator by about {2}% (true scale). The field lines illustrate the invisible magnetic field.",
                "ブラックホールと違って表面は見えるが、光が曲がる。実際より約 {0} 倍大きく見え、裏側の一部まで見え、光は重力で赤い側へずれる。自転は遅くして表示（実際の周期は {1} ミリ秒）。速い自転で赤道が約 {2}% ふくらむ（実際の大きさ）。磁力線は見えない磁場を図示したもの。"),
            ["caption.pulsar"]=("Radio beams from the magnetic poles sweep around like a lighthouse, and the star flashes each time a beam points at us (a pulse).",
                "磁極から出る電波のビームが自転で灯台のように回り、こちらを向くたびに強く光る（パルス）。"),
            ["caption.accreting"]=("Gas from the companion forms a disk (only the inner part is drawn; the real disk extends much farther). It falls along the field lines onto the magnetic poles, which glow in X-rays.",
                "伴星から流れ込むガスの円盤（内側だけを描いている。実際はさらに外まで広がる）。ガスは磁力線に沿って磁極へ落ち、そこが X 線で光る。"),
            ["caption.disk"]=("The glowing accretion disk is drawn out to about 20 times the shadow: white-hot near the hole, redder farther out. Real disks are thought to extend even farther.",
                "光る降着円盤は影の約 20 倍まで描いている。穴に近いほど白く熱く、外ほど赤い。実際の円盤はさらに外まで広がると考えられている。"),
            ["size.blackhole"]=("horizon {0} / shadow {1}","地平面 {0}・影 {1}"),
            ["size.blackholedisk"]=("horizon {0} / shadow {1} / disk {2}","地平面 {0}・影 {1}・円盤 {2}"),
            ["size.disk"]=("diameter {0} / disk {1}","直径 {0}・円盤 {1}"),
            ["size.ring"]=("diameter {0} / to the rim of the rings {1}","直径 {0}・環の外縁まで {1}"),
            ["label.ratio"]=("x{0} previous","前の{0}倍"),
            ["label.here"]=("You are here","あなたはここ"),
            ["ruler.title"]=("Camera distance","カメラの距離"),
            ["hint.keys"]=("Space pause   <- -> / drag previous/next   Wheel scrub   Home restart   L language   M music   O overview   H hide UI   F3 tech","Space 一時停止   ← → ・ドラッグ 前/次   ホイール 前後   Home 最初から   L 言語   M 音楽   O 俯瞰   H UI非表示   F3 技術情報"),
            ["hint.keys.web"]=("Space pause   <- -> / drag previous/next   Wheel scrub   Home restart   M music   O overview   H hide UI   F3 tech","Space pause   <- -> / drag previous/next   Wheel scrub   Home restart   M music   O overview   H hide UI   F3 tech"),
            ["hint.touch"]=("Swipe previous/next   Tap pause/play","スワイプ 前/次   タップ 一時停止/再生"),
            ["hint.edit"]=("Bar or Inspector: choose the stage   The other controls work in Play","バーか Inspector で段を選ぶ   ほかの操作は Play で"),
            ["state.paused"]=("Paused","一時停止"),
            ["caption.euv"]=("Shown as an impression of how the star would look in extreme ultraviolet light (loops, dark filaments and flares; artistic).",
                "極端紫外線で見た姿のイメージ（ループ・暗いフィラメント・フレア。演出）。"),
            ["state.edit"]=("Edit Mode (not playing)","Edit Mode（再生していない）"),
            ["tech.title"]=("Omni technical overlay","Omni 技術情報"),
            ["caption.guide"]=("Shape reconstructed from an image by {0} ({1})","形は {0} の画像から再構成（{1}）"),
            ["wipe.far"]=("Far plane {0} (Unity {1} m)","far の面 {0}（Unity {1} m）"),
            ["wipe.overview"]=("Top-down view of the space log-compressed around the main camera","主カメラ基準で対数で圧縮した空間を上から見下ろす"),
            ["wipe.meters"]=("{0} m","{0} m"),
            ["caption.dustRings"]=("The rings are drawn about 40 times denser than they are, so they can be seen.","環は見えるよう、実際の約 40 倍の濃さで描いている。"),
            ["preset.above"]=("Above","真上"),
            ["preset.leftNear"]=("Left wing","左の袖"),
            ["preset.leftFar"]=("Left edge","左の果て"),
            ["preset.rightNear"]=("Right wing","右の袖"),
            ["preset.rightFar"]=("Right edge","右の果て"),
            ["preset.inside"]=("Inside","内部"),
            ["cycle.sequential"]=("Cycle","順番"),
            ["cycle.random"]=("Random","ランダム"),
            ["tip.preset.above"]=("Look at the whole scene from directly above.","全体を真上から見ます。"),
            ["tip.preset.leftNear"]=("View from close to the left wing of the scene.","場面の左の袖の近くから見ます。"),
            ["tip.preset.leftFar"]=("View from far out at the left edge of the scene.","場面の左の果ての、遠くから見ます。"),
            ["tip.preset.rightNear"]=("View from close to the right wing of the scene.","場面の右の袖の近くから見ます。"),
            ["tip.preset.rightFar"]=("View from far out at the right edge of the scene.","場面の右の果ての、遠くから見ます。"),
            ["tip.preset.inside"]=("View from inside the scene.","場面の内部から見ます。"),
            ["tip.cycle.sequential"]=("Switch through the viewpoints one after another, automatically.","視点を順番に、自動で切り替えます。"),
            ["tip.cycle.random"]=("Switch through the viewpoints in random order, automatically.","視点をランダムな順で、自動で切り替えます。"),
            ["wipe.fov"]=("View angle {0} deg","画角 {0}°"),
            ["ruler.unity.title"]=("Unity distance","Unity 距離"),
            ["ruler.unity.target"]=("Look-at point ({0})","注視点（{0}）"),
            ["ruler.unity.camera"]=("Main camera","主カメラ"),
            ["tech.distance"]=("Camera distance to subject: {0} m","主役までのカメラ距離: {0} m"),
            ["tech.origin"]=("Camera distance from Logical origin: {0} m","Logical 原点からのカメラ距離: {0} m"),
            ["tech.float"]=("float32 position error at this distance: about {0} m","この距離の float32 の位置誤差: 約 {0} m"),
            ["tech.voice"]=("Narration voice: {0}","ナレーションの声: {0}"),
            ["tech.logical"]=("Logical resolution: 2^-96 m (1.26e-29 m), range +-3.96e28 m","Logical の分解能: 2^-96 m (1.26e-29 m)、範囲 +-3.96e28 m"),
            ["tech.radial"]=("Radial depth: logarithmic, one camera from cm to the edge of the universe","Radial 深度: 対数。1台のカメラで cm から宇宙の果てまで"),
            ["tech.brg"]=("Renderer backend: {0}","描画経路: {0}"),
            ["unit.fm"]=("{0} fm","{0} fm"),
            ["unit.nm"]=("{0} nm","{0} nm"),
            ["unit.um"]=("{0} um","{0} μm"),
            ["unit.mm"]=("{0} mm","{0} mm"),
            ["unit.cm"]=("{0} cm","{0} cm"),
            ["unit.m"]=("{0} m","{0} m"),
            ["unit.km"]=("{0} km","{0} km"),
            ["ratio.man"]=("{0}","{0}万"),
            ["ratio.million"]=("{0} million","{0}"),
            ["unit.sun"]=("{0} x the Sun","太陽の{0}倍"),
            ["unit.au"]=("{0} AU","{0} 天文単位"),
            ["unit.ly"]=("{0} light-years","{0} 光年"),
            ["unit.mly"]=("{0} million light-years","{0} 万光年"),
            ["unit.gly"]=("{0} billion light-years","{0} 億光年"),
        };
        public static CosmicLanguage Language{get;set;}=CosmicLanguage.English;
        public static IReadOnlyCollection<string> Ids=>Table.Keys;
        public static bool Contains(string id)=>Table.ContainsKey(id);
        public static string English(string id)=>Lookup(id).en;
        public static string Japanese(string id)=>Lookup(id).ja;
        public static string Get(string id){(string en,string ja)=Lookup(id);return Language==CosmicLanguage.Japanese?ja:en;}
        public static string Format(string id,params object[] arguments)=>string.Format(CultureInfo.InvariantCulture,Get(id),arguments);
        private static (string en,string ja) Lookup(string id){
            if(!Table.TryGetValue(id,out var entry)){throw new ArgumentException("文言表にない ID です: "+id);}
            return entry;
        }
        public static string Name(CosmicEntry entry)=>Language==CosmicLanguage.Japanese?entry.NameJa:entry.NameEn;
        public static string Fact(CosmicEntry entry)=>Language==CosmicLanguage.Japanese?entry.FactJa:entry.FactEn;
        public static string Name(CosmicMapMarker marker)=>Language==CosmicLanguage.Japanese?marker.NameJa:marker.NameEn;

        /// <summary>起動時の言語。引数が ja/en ならそれ、無ければ OS の言語が日本語のとき日本語。日本語を表示できない環境（Web、フォント無し）は英語。</summary>
        public static CosmicLanguage Resolve(string argument,bool systemIsJapanese,bool japaneseAvailable){
            if(!japaneseAvailable){return CosmicLanguage.English;}
            if(string.Equals(argument,"ja",StringComparison.OrdinalIgnoreCase)){return CosmicLanguage.Japanese;}
            if(string.Equals(argument,"en",StringComparison.OrdinalIgnoreCase)){return CosmicLanguage.English;}
            return systemIsJapanese?CosmicLanguage.Japanese:CosmicLanguage.English;
        }

        /// <summary>
        /// 直径の表示。小さい物は nm・μm・mm、身の回りの物は cm・m、惑星は km、恒星・ブラックホールは太陽の何倍、太陽系より大きく1光年未満は天文単位、それより大きいものは光年。
        /// 日本語の大きな数は万・億で区切ります（10万光年、930億光年）。
        /// </summary>
        /// <summary>ブラックホールの大きさ: 事象の地平面の直径と、見えている黒い影の直径（地平面の CosmicCatalog.ShadowPerHorizon 倍）。</summary>
        public static string BlackHoleSize(double horizonDiameterMeters)=>
            Format("size.blackhole",Size(horizonDiameterMeters),Size(horizonDiameterMeters*CosmicCatalog.ShadowPerHorizon));

        /// <summary>ブラックホールの地平面・影・明るい降着円盤の大きさ（直径、地平面の直径から。円盤の外縁は Rs の倍数）。</summary>
        public static string BlackHoleDiskSize(double horizonDiameterMeters,double diskOuterRs)=>
            Format("size.blackholedisk",Size(horizonDiameterMeters),Size(horizonDiameterMeters*CosmicCatalog.ShadowPerHorizon),Size(horizonDiameterMeters*diskOuterRs));

        /// <summary>
        /// 段の大きさの表示（ブラックホールは地平面と影、明るい降着円盤があれば円盤も。円盤のある中性子星は直径と円盤。環のある惑星は直径と環の外縁まで。
        /// ほかは直径）。「前の何倍」は見た目の直径（円盤・環の外縁）の比なので、その大きさをここに並べて表示する（2026-10-08 のユーザーの指摘）。
        /// </summary>
        public static string EntrySize(CosmicEntry entry){
            double diameter=entry.NominalDiameterMeters;
            if(entry.Kind==CosmicKind.BlackHole){return entry.HasBrightDisk?BlackHoleDiskSize(diameter,entry.DiskOuterRadii):BlackHoleSize(diameter);}
            if(entry.HasRings){return Format("size.ring",Size(diameter),Size(diameter*entry.RingOuterRadii));}
            return entry.HasBrightDisk?Format("size.disk",Size(diameter),Size(diameter*entry.DiskOuterRadii)):Size(diameter);
        }

        /// <summary>
        /// 中性子星の説明（見かけの半径 ÷ 半径、実際の自転の周期 ミリ秒、扁平率 %）。値は天体ごと（CosmicShot.NeutronStarApparentRadius、
        /// CosmicCatalog.NeutronStarOblateness）。
        /// </summary>
        public static string NeutronStarCaption(CosmicEntry entry)=>Format("caption.neutron",
            CosmicShot.NeutronStarApparentRadius(entry).ToString("0.0",CultureInfo.InvariantCulture),
            (entry.SpinPeriodSeconds*1000).ToString("0.0",CultureInfo.InvariantCulture),
            Math.Max(1,Math.Round(CosmicCatalog.NeutronStarOblateness(entry)*100)).ToString("0",CultureInfo.InvariantCulture));

        public static string Size(double meters){
            const double km=1000,sun=1391400000,au=149597870700;
            double ly=CosmicCatalog.LightYearMeters;
            if(meters<0.9e-12){return Format("unit.fm",Significant(meters*1e15));}
            if(meters<0.9e-6){return Format("unit.nm",Significant(meters*1e9));}
            if(meters<1e-4){return Format("unit.um",Significant(meters*1e6));}
            if(meters<1e-2){return Format("unit.mm",Significant(meters*1e3));}
            if(meters<1){return Format("unit.cm",Significant(meters*100));}
            if(meters<km){return Format("unit.m",Significant(meters));}
            if(meters<2e9){return Format("unit.km",Group(meters/km));}
            if(meters<1e13){return Format("unit.sun",Significant(meters/sun));}
            if(meters<0.05*ly){return Format("unit.au",Significant(meters/au));}
            double years=meters/ly;
            if(Language==CosmicLanguage.Japanese){
                if(years>=1e8){return Format("unit.gly",Significant(years/1e8));}
                if(years>=1e4){return Format("unit.mly",Significant(years/1e4));}
                return Format("unit.ly",Significant(years));
            }
            if(years>=1e9){return Format("unit.gly",Significant(years/1e9));}
            if(years>=1e6){return Format("unit.mly",Significant(years/1e6));}
            return Format("unit.ly",Significant(years));
        }

        /// <summary>前の段に対する直径の比。大きな比（サッカーボールから月への約 1,600 万倍）は、日本語は万、英語は million で区切ります。</summary>
        public static string Ratio(double ratio){
            string text;
            if(ratio<10){text=ratio.ToString("0.0",CultureInfo.InvariantCulture);}
            else if(ratio<1e4){text=Group(ratio);}
            else if(Language==CosmicLanguage.Japanese){text=Format("ratio.man",Significant(ratio/1e4));}
            else if(ratio<1e6){text=Group(ratio);}
            else{text=Format("ratio.million",Significant(ratio/1e6));}
            return Format("label.ratio",text);
        }

        /// <summary>3 桁の有効数字（整数部が大きければ桁区切り）。</summary>
        public static string Significant(double value){
            if(value>=1000){return Group(value);}
            if(value>=100){return value.ToString("0",CultureInfo.InvariantCulture);}
            if(value>=10){return value.ToString("0.#",CultureInfo.InvariantCulture);}
            // 1 未満（原子の 0.235 nm など）は 3 桁まで。
            return value.ToString(value<1?"0.###":"0.##",CultureInfo.InvariantCulture);
        }
        public static string Group(double value)=>Math.Round(value).ToString("#,0",CultureInfo.InvariantCulture);
    }
}
