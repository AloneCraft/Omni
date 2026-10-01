using System;
using System.Collections.Generic;
using System.Globalization;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    public enum SolarLanguage{English,Japanese}

    /// <summary>
    /// HUD の文言表（日英）。HUD が画面に出す文字列はすべてこの表の ID を通し、表にない文字列は出しません
    /// （完全性は EditMode テストで検査: 全 ID に日英、{n} の並びが一致、HUD のソースの参照 ID が表にある）。
    /// 言語は <see cref="Resolve"/>: 起動引数・URL クエリ solar-lang=ja|en、無ければ OS の言語。日本語のフォントが無い環境では英語にします。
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
            // 天体名
            Add("body.Sun","Sun","太陽");Add("body.Mercury","Mercury","水星");Add("body.Venus","Venus","金星");Add("body.Earth","Earth","地球");Add("body.Moon","Moon","月");
            Add("body.Mars","Mars","火星");Add("body.Phobos","Phobos","フォボス");Add("body.Deimos","Deimos","ダイモス");
            Add("body.Jupiter","Jupiter","木星");Add("body.Io","Io","イオ");Add("body.Europa","Europa","エウロパ");Add("body.Ganymede","Ganymede","ガニメデ");Add("body.Callisto","Callisto","カリスト");
            Add("body.Saturn","Saturn","土星");Add("body.Mimas","Mimas","ミマス");Add("body.Enceladus","Enceladus","エンケラドス");Add("body.Tethys","Tethys","テティス");
            Add("body.Dione","Dione","ディオーネ");Add("body.Rhea","Rhea","レア");Add("body.Titan","Titan","タイタン");Add("body.Iapetus","Iapetus","イアペトス");
            Add("body.Uranus","Uranus","天王星");Add("body.Miranda","Miranda","ミランダ");Add("body.Ariel","Ariel","アリエル");Add("body.Umbriel","Umbriel","アンブリエル");
            Add("body.Titania","Titania","タイタニア");Add("body.Oberon","Oberon","オベロン");Add("body.Neptune","Neptune","海王星");Add("body.Triton","Triton","トリトン");
            // 画面の見出し
            Add("app.title","REAL SCALE","実寸の太陽系");
            Add("app.credit","JPL ephemeris  ·  IAU rotation  ·  NASA imagery","JPL 暦  ·  IAU 自転  ·  NASA 画像");
            // 時間
            Add("time.scale","TIME  {0}","時間  {0}");
            Add("time.slower","<<  Slower","<<  遅く");Add("time.faster","Faster  >>","速く  >>");
            Add("time.pause","Pause","停止");Add("time.play","Play","再生");Add("time.reverse","Reverse","逆行");Add("time.now","Now","現在");
            Add("scale.PAUSED","PAUSED","停止中");Add("scale.1 s/s","1 s/s","1 秒/秒");Add("scale.1 day/h","1 day/h","1 日/時");Add("scale.1 min/s","1 min/s","1 分/秒");
            Add("scale.1 h/s","1 h/s","1 時間/秒");Add("scale.1 day/s","1 day/s","1 日/秒");Add("scale.1 week/s","1 week/s","1 週/秒");
            Add("scale.1 month/s","1 month/s","1 か月/秒");Add("scale.1 year/s","1 year/s","1 年/秒");
            Add("warn.range","Ephemeris valid 1900-2050: time stopped at the limit","暦の有効範囲は 1900〜2050 年: 端で時間を止めました");
            // 切り替え
            Add("toggle.labels","Labels","ラベル");Add("toggle.orbits","Orbit lines","軌道線");Add("toggle.music","Music","音楽");
            Add("toggle.language","日本語 / English","English / 日本語");Add("toggle.tech","Tech","技術情報");
            // 状態
            Add("row.satellites","Moons of {0}","{0} の衛星");
            Add("mode.follow","FOLLOWING  {0}","追従中  {0}");Add("mode.travel","TRAVELLING TO  {0}","移動中  {0}");Add("mode.free","FREE FLIGHT","自由飛行");
            Add("status.nearest","Nearest  {0}  ·  altitude  {1}","最寄り  {0}  ·  高度  {1}");
            Add("status.speed","Speed  {0}/s","速度  {0}/秒");
            Add("status.sunlight","Sunlight on  {0}  ({1} au)","照明の対象  {0}  ({1} au)");
            Add("status.fps","{0} FPS  ·  {1} ms","{0} FPS  ·  {1} ms");
            // 操作の説明
            Add("help.line","Click select  ·  drag orbit  ·  wheel zoom  ·  right-drag look  ·  WASD/QE free flight  ·  F go  ·  Tab satellites  ·  Home Sun  ·  Esc clear  ·  H hide UI  ·  F3 tech  ·  , . time  ·  Space pause",
                "クリック 選択  ·  ドラッグ 周回  ·  ホイール ズーム  ·  右ドラッグ 見回し  ·  WASD/QE 自由飛行  ·  F 移動  ·  Tab 衛星  ·  Home 太陽  ·  Esc 解除  ·  H UI非表示  ·  F3 技術情報  ·  , . 時間  ·  Space 停止");
            Add("hint.start","Click a planet or moon to select it. Drag to orbit, wheel to zoom.","惑星や衛星をクリックで選択。ドラッグで周回、ホイールでズーム。");
            // 情報パネル
            Add("panel.kind.star","Star","恒星");Add("panel.kind.planet","Planet","惑星");Add("panel.kind.moon","Moon","衛星");
            Add("panel.mass","Mass","質量");Add("panel.radius","Mean radius","平均半径");Add("panel.density","Mean density","平均密度");
            Add("panel.gravity","Surface gravity","表面重力");Add("panel.escape","Escape velocity","脱出速度");
            Add("panel.rotation","Rotation period","自転周期");Add("panel.rotation.retrograde","{0} (retrograde)","{0}（逆行）");
            Add("panel.orbit","Orbit","軌道");Add("panel.orbit.line","a {0}  ·  e {1}  ·  i {2}°  ·  period {3}","長半径 {0}  ·  離心率 {1}  ·  傾き {2}°  ·  周期 {3}");
            Add("panel.orbit.plane","Reference plane","基準面");
            Add("plane.ecliptic","J2000 ecliptic (osculating elements)","J2000 黄道（接触要素）");
            Add("panel.distance.sun","Distance from the Sun","太陽からの距離");Add("panel.distance.parent","Distance from {0}","{0} からの距離");
            Add("panel.speed","Speed","速さ");
            Add("panel.model","Ephemeris model","暦のモデル");Add("panel.error","Typical error","典型誤差");
            Add("model.none","Reference body","基準の天体");
            Add("model.standish","JPL approximate positions (Standish, 1800-2050)","JPL 近似暦（Standish、1800〜2050 年）");
            Add("model.moonSeries","Trigonometric series fitted to JPL Horizons","JPL Horizons へ当てた三角級数");
            Add("model.satellite","Precessing ellipses fitted to JPL Horizons, with perturbation terms","JPL Horizons へ当てた歳差楕円と摂動項");
            Add("panel.error.angle","{0}″ and {1} km","{0}″・{1} km");Add("panel.error.km","up to {0} km","最大 {0} km");Add("panel.error.none","(none)","（なし）");
            Add("panel.go","Go to","移動");Add("panel.orbitView","Orbit view","軌道の遠景");Add("panel.systemView","System view","惑星系の遠景");Add("panel.close","Close","閉じる");
            // 単位
            Add("unit.day","{0} d","{0} 日");Add("unit.kg","{0} kg","{0} kg");Add("unit.density","{0} g/cm³","{0} g/cm³");Add("unit.gravity","{0} m/s²","{0} m/s²");
            Add("unit.kms","{0} km/s","{0} km/s");
            // 技術情報
            Add("tech.title","TECHNICAL","技術情報");
            Add("tech.float32","float32 camera error here  ±{0}","ここでカメラを float32 で持つと誤差  ±{0}");
            Add("tech.logical","Logical resolution  2^-32 m ≈ {0}","Logical の分解能  2^-32 m ≈ {0}");
            Add("tech.sunDistance","Distance from the Sun  {0}","太陽からの距離  {0}");
            Add("tech.brg","BatchRendererGroup  {0}","BatchRendererGroup  {0}");
            Add("tech.frame","Frame  {0} ms","フレーム  {0} ms");
            return t;
        }
    }
}
