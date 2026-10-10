using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Asteria 専用のファイル要求ブリッジ。Temp/Asteria/request.txt を読み、response.txt へ結果を書きます（Tools/Invoke-Asteria.ps1）。
    /// 他のデモのブリッジ（Temp/CosmicScale など）とは別のファイルを使い、要求を奪い合いません。
    /// コマンド: status | refresh | test | build | open | play | stop
    ///   view:&lt;緯度&gt;:&lt;経度&gt;:&lt;高度 m&gt;[:&lt;俯角°&gt;[:&lt;方位°&gt;[:&lt;視野角°&gt;]]]  … Play 中のカメラを置きます（俯角 90 = 真下、方位 0 = 北、視野角は省略で惑星が収まる値）。
    ///   shot:&lt;名前&gt;:&lt;緯度&gt;:&lt;経度&gt;:&lt;高度 m&gt;[:...]  … カメラを置き、地表の LOD の収束を待って撮影・検査します。
    ///   名前に「@番号」を付けると、その天体（1 = イシュア、2 = ノクティス）の中心と半径を基準にし、その天体の LOD を待ちます。
    ///   shots  … M2 の遠景の標準ショット（100 万 km → 1,000 km）。
    ///   sun:&lt;高度°&gt;:&lt;方位°&gt;  … 名所の塔から見て主星がその高度・方位（北 0、東 90）にあるよう主星を置きます（Play 中）。sun:reset で Play を始めたときの位置へ戻します。
    ///   sun:day | sun:dusk | sun:night  … 探検の時刻（AsteriaTimeOfDay）を名所の塔で。
    ///   time:&lt;時&gt;:&lt;分&gt;  … デモの日（主星の赤緯 +5°、ブラックホールは反対側の季節）の名所の塔の地方の太陽時にします（Play 中）。主星・ブラックホール・星空が自転の回転で一緒に回る
    ///   （18:00 日没、18:10 にブラックホールの中心が東に昇る、19:30 に中心の高度 約 20°）。status の sun 行に現地時刻（local）と回転（rotation）、blackHole 行に名所の塔から見た高度・方位と光（lux）が出る。
    ///   bh:&lt;f&gt;:&lt;仰角°&gt;[:&lt;フレア&gt;]  … 空のブラックホールのエディントン比 f（例 4.5e-7）・観測者の円盤面からの仰角（−10〜10°）・フレアの強さ（0〜）。
    ///   bh:reset | bh:on | bh:off | bh:&lt;状態名&gt;（dormant quiet reduced operating boosted flare catastrophe）  … 既定へ戻す・表示の切替・運転の状態（設計書 §7）。
    ///   bh と status の応答の irradiance は惑星での全放射（W/m²）、star は主星の放射照度（照明の単位 1 = 198.86 W/m²）との比。
    ///   bh:band | bh:phys | bh:style  … 円盤の色を、可視の帯（偽色。物理の色の全放射輝度と輝度温度を可視の赤〜橙へ写し、円盤全体が帯として見える。既定）、物理（輝度温度のまま。可視は内側の近づく側だけ）、
    ///   演出（最高温度 8,000 K 固定。従来の見え方）にする。status と bh の応答に T_peak（peak）と色の種類（color = band / physical / style）が出る。地面を照らす光は物理のままで、色の種類によらない。
    ///   adapt:on | adapt:off | adapt:&lt;EV&gt;  … 暗さへの目の順応（自動露出。Color Adjustments の Post Exposure）。on = いまの場所の明るさで自動（既定）、off = EV 0（今までの固定の見た目）、
    ///   数値（例 +4、-1）= その EV に固定（撮影での比較用）。切り替えたときは目標へ即座に収束する。adapt だけなら状態の表示。status の adapt 行に、モード・いまの EV・目標・
    ///   順応の照度（sceneLux。カメラに最も近い天体 body の真下の地面の照度を、その地面からの高度 altitude で宇宙の照度へ移したもの）・設定が出る。
    ///   time: sun: view: の直後も即座に収束する。shot: は撮影の直前に即座に収束させる。画素の比較で回帰を確かめる撮影は adapt:off で撮る（昼でも主星が低いと EV が 0 でない）。
    /// </summary>
    [InitializeOnLoad]
    public static class AsteriaAutomation{
        private const string Request="Temp/Asteria/request.txt";
        private const string Response="Temp/Asteria/response.txt";
        /// <summary>テスト結果などを置くフォルダー（プロジェクトの Logs の下、git の対象外）。</summary>
        public const string LogFolder="Logs/Asteria";
        public const int CaptureWidth=1920,CaptureHeight=1080;
        /// <summary>撮影の待機中に使う地表 LOD の更新予算（ミリ秒）。</summary>
        private const double ShotUpdateBudgetMilliseconds=40;
        /// <summary>地表の LOD の収束を待つ上限（秒）。過ぎたら未収束のまま撮り、記録します。</summary>
        private const double ShotDeadlineSeconds=240;
        private static double s_Next;
        private static Job s_Job;
        /// <summary>sun コマンドで動かす前の、主星が真上にある地点（sun:reset で戻す）。</summary>
        private static Vector2? s_DefaultSubsolar;
        private static readonly string[] RelatedTests={
            "Omni.Editor.Tests.OmniProductSceneLayoutTests",
        };

        /// <summary>M2 の遠景の標準ショット（真下を見る。主星の直下点は北緯 5°・西経 40° なので、東経 20° は昼側）。</summary>
        private static readonly string[] StandardShots={
            "far1e6km:10:20:1e9",
            "far1e5km:10:20:1e8",
            "far1e4km:5:10:1e7",
            "far1e3km:1.4:3.1:1e6",
        };

        static AsteriaAutomation(){EditorApplication.update+=Poll;}

        private static void Poll(){
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(s_Job!=null){PollJob();return;}
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();
            File.Delete(Request);
            try{
                if(text=="test"){RunTests();return;}
                if(text=="shots"){BeginShots(StandardShots);return;}
                if(text.StartsWith("shot:",StringComparison.Ordinal)){BeginShots(new[]{text.Substring(5)});return;}
                Write("OK\n"+Execute(text));
            }catch(Exception e){
                Write("ERROR\n"+e);
                Debug.LogException(e);
            }
        }

        private static void Write(string body){
            Directory.CreateDirectory(Path.GetDirectoryName(Response));
            File.WriteAllText(Response,body);
        }

        private static double Number(string text)=>double.Parse(text,NumberStyles.Float,CultureInfo.InvariantCulture);

        internal static string Execute(string text){
            if(text=="status"){return Status();}
            if(text=="refresh"){
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                return "refreshed; compiling="+EditorApplication.isCompiling;
            }
            if(text=="build"){return AsteriaSceneBuilder.Build();}
            if(text=="open"){OpenSceneSingle();return "opened "+AsteriaSceneBuilder.ScenePath;}
            // 空の Scene にして Asteria.unity を閉じます（Scene のファイルを git で戻す前に。開いたまま戻すと「外部で変更」の確認が出て止まる）
            if(text=="close"){
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中は閉じられません。");}
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                return "closed";
            }
            if(text=="play"){OpenSceneSingle();EditorApplication.isPlaying=true;return "entering play";}
            if(text=="stop"){EditorApplication.isPlaying=false;return "exiting play";}
            if(text.StartsWith("view:",StringComparison.Ordinal)){
                Place(Shot.Parse(text));
                // 瞬間移動なので、目の順応を新しい場所の目標へ即座に収束させる（応答の adapt 行が移動後の値になる）
                UnityEngine.Object.FindAnyObjectByType<AsteriaShading>()?.SnapAdaptation();
                return Status();
            }
            if(text.StartsWith("sun:",StringComparison.Ordinal)){return Sun(text.Substring(4));}
            if(text.StartsWith("time:",StringComparison.Ordinal)){return LocalTime(text.Substring(5));}
            if(text=="bh"||text.StartsWith("bh:",StringComparison.Ordinal)){return BlackHole(text.Length>2?text.Substring(3):"");}
            if(text=="adapt"||text.StartsWith("adapt:",StringComparison.Ordinal)){return Adapt(text.Length>5?text.Substring(6):"");}
            throw new ArgumentException("未知のコマンド: "+text);
        }

        /// <summary>空のブラックホールの設定（bh:&lt;f&gt;:&lt;仰角°&gt;[:&lt;フレア&gt;]、bh:reset、bh:on、bh:off、bh:band、bh:phys、bh:style、bh:&lt;状態名&gt;）。撮影は shot:（名所の塔の近くから方位 95°・高度 20° を見る）。</summary>
        private static string BlackHole(string spec){
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null){throw new InvalidOperationException("AsteriaShading がありません。");}
            AsteriaBlackHoleSettings settings=shading.BlackHole;
            if(spec.Length==0){
                // 状態の表示だけ
            }else if(spec=="reset"){
                settings.Enabled=true;
                settings.ElevationDegrees=AsteriaBlackHoleSettings.DefaultElevationDegrees;
                settings.SetState(AsteriaBlackHoleState.Operating);
                settings.FlareStrength=AsteriaBlackHoleSettings.DefaultFlareStrength;
                settings.Exposure=1f;
                settings.PhysicalColor=AsteriaBlackHoleSettings.DefaultPhysicalColor;
                settings.VisibleBand=AsteriaBlackHoleSettings.DefaultVisibleBand;
            }else if(spec=="band"){
                settings.PhysicalColor=true;
                settings.VisibleBand=true;
            }else if(spec=="phys"){
                settings.PhysicalColor=true;
                settings.VisibleBand=false;
            }else if(spec=="style"){
                settings.PhysicalColor=false;
            }else if(spec=="on"){
                settings.Enabled=true;
            }else if(spec=="off"){
                settings.Enabled=false;
            }else if(Enum.TryParse(spec,true,out AsteriaBlackHoleState state)&&!char.IsDigit(spec[0])){
                settings.SetState(state);
            }else{
                string[] p=spec.Split(':');
                if(p.Length<2||p.Length>3){throw new ArgumentException("bh:<f>:<仰角°>[:<フレア>]、bh:reset、bh:on、bh:off、bh:band、bh:phys、bh:style、bh:<状態名> の形式で指定します: "+spec);}
                settings.Enabled=true;
                settings.EddingtonFraction=(float)Number(p[0]);
                settings.ElevationDegrees=(float)Number(p[1]);
                if(p.Length==3){settings.FlareStrength=(float)Number(p[2]);}
            }
            double f=settings.EddingtonFraction;
            string color="style";
            if(settings.EffectiveVisibleBand){color="band";}else if(settings.PhysicalColor){color="physical";}
            HeroSite(shading,out double lat,out double lon);
            Vector3 n=shading.BlackHoleDirection;
            AsteriaCelestial.Horizontal(lat,lon,n.x,n.y,n.z,out double heroElevation,out double heroAzimuth);
            Vector3 light=shading.BlackHoleIrradiance;
            return FormattableString.Invariant($"blackHole enabled={settings.Enabled} ready={shading.BlackHoleReady} f={f:0.###e+0} irradiance={AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(f):0.##}W/m2 star={AsteriaBlackHolePhysics.StarIrradianceRatio(f):0.####} color={color} peak={settings.EffectivePeakTemperature:0}K elevation={settings.ElevationDegrees:0.##} flare={settings.FlareStrength:0.##} exposure={settings.Exposure:0.##} heroElevation={heroElevation:0.0} heroAzimuth={heroAzimuth:0.0} light={light.x:0.#####},{light.y:0.#####},{light.z:0.#####} lightNormalLux={AsteriaBlackHoleLight.Lux(light.x,light.y,light.z):0.#}");
        }

        /// <summary>暗さへの目の順応（adapt:on、adapt:off、adapt:&lt;EV&gt;）。Play 中だけ。切り替えたら目標へ即座に収束させ、状態を返す。</summary>
        private static string Adapt(string spec){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null){throw new InvalidOperationException("AsteriaShading がありません。");}
            AsteriaAdaptationSettings settings=shading.Adaptation;
            if(spec.Length==0){
                // 状態の表示だけ
            }else if(spec=="on"){
                settings.AutoExposure=true;
                settings.UseFixedEv=false;
                shading.MarkAdaptationJump();
            }else if(spec=="off"){
                settings.AutoExposure=false;
                settings.UseFixedEv=false;
                shading.MarkAdaptationJump();
            }else{
                if(!double.TryParse(spec,NumberStyles.Float,CultureInfo.InvariantCulture,out double ev)||double.IsNaN(ev)||double.IsInfinity(ev)){
                    throw new ArgumentException("adapt:on、adapt:off、adapt:<EV>（例 +4）の形式で指定します: "+spec);
                }
                settings.UseFixedEv=true;
                settings.FixedEv=(float)ev;
                shading.MarkAdaptationJump();
            }
            shading.SnapAdaptation();
            return shading.DescribeAdaptation();
        }

        /// <summary>デモの日の名所の塔の地方の太陽時（time:&lt;時&gt;:&lt;分&gt;）。sun:reset で Play を始めたときの位置へ戻せます。</summary>
        private static string LocalTime(string spec){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null){throw new InvalidOperationException("AsteriaShading がありません。");}
            string[] p=spec.Split(':');
            if(p.Length!=2){throw new ArgumentException("time:<時>:<分> の形式で指定します: "+spec);}
            double hours=Number(p[0]),minutes=Number(p[1]);
            if(hours<0||hours>=24||minutes<0||minutes>=60){throw new ArgumentOutOfRangeException(nameof(spec),spec,"時は 0〜23、分は 0〜59 です。");}
            s_DefaultSubsolar??=shading.SubsolarPoint;
            shading.SetLocalTime(hours+minutes/60.0);
            shading.SnapAdaptation();
            return Status();
        }

        /// <summary>名所の塔から見た主星の高度・方位で主星を置きます（reset で元へ）。</summary>
        private static string Sun(string spec){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null){throw new InvalidOperationException("AsteriaShading がありません。");}
            s_DefaultSubsolar??=shading.SubsolarPoint;
            if(spec=="reset"){
                shading.SetSubsolarPoint(s_DefaultSubsolar.Value.x,s_DefaultSubsolar.Value.y);
            }else if(Enum.TryParse(spec,true,out AsteriaTimeOfDay time)&&!char.IsDigit(spec[0])&&spec[0]!='-'){
                HeroSite(shading,out double lat,out double lon);
                shading.SetTimeOfDay(time,lat,lon);
            }else{
                string[] p=spec.Split(':');
                if(p.Length!=2){throw new ArgumentException("sun:<高度°>:<方位°> または sun:reset の形式で指定します: "+spec);}
                HeroSite(shading,out double lat,out double lon);
                shading.SetSunAt(lat,lon,Number(p[0]),Number(p[1]));
            }
            shading.SnapAdaptation();
            return Status();
        }

        /// <summary>主星の高度の基準にする地点（名所の塔の緯度・経度）。</summary>
        private static void HeroSite(AsteriaShading shading,out double latitudeDeg,out double longitudeDeg){
            AsteriaNode hero=shading.World.Node("landmarks","heroTower");
            latitudeDeg=hero.Number("latitudeDeg");
            longitudeDeg=hero.Number("longitudeDeg");
        }

        private static void OpenSceneSingle(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("既に Play 中です。");}
            Scene active=SceneManager.GetActiveScene();
            if(active.path==AsteriaSceneBuilder.ScenePath&&SceneManager.sceneCount==1){return;}
            var dirty=new List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);if(scene.isDirty){dirty.Add(string.IsNullOrEmpty(scene.path)?"(untitled)":scene.path);}}
            if(dirty.Count>0){throw new InvalidOperationException("未保存の Scene があるため Asteria を開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(AsteriaSceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        private static string Status(){
            var b=new StringBuilder();
            b.AppendLine("project="+Path.GetFullPath("."));
            b.AppendLine("playing="+EditorApplication.isPlaying+" compiling="+EditorApplication.isCompiling);
            b.AppendLine("activeScene="+SceneManager.GetActiveScene().path+" loadedScenes="+SceneManager.sceneCount);
            b.AppendLine("time="+DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture));
            if(EditorApplication.isPlaying){
                AsteriaPlanetSurface surface=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                if(surface!=null&&surface.Lod!=null){
                    var d=surface.Diagnostics;
                    b.AppendLine(FormattableString.Invariant($"lod leaves={d.LeafCount} renderers={d.RendererCount} level={d.DeepestLevel}/{d.DesiredLevel} altitude={d.ViewerAltitudeMeters:R} stage={surface.Lod.LastTerrainWorkStage} memoryOk={surface.Lod.SurfaceMemoryWithinBudget}"));
                }else{b.AppendLine("lod=none");}
                b.AppendLine("BRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+" residents="+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount);
                AsteriaCanyon canyon=UnityEngine.Object.FindAnyObjectByType<AsteriaCanyon>();
                if(canyon!=null){b.AppendLine(FormattableString.Invariant($"canyon segments={canyon.SegmentCount} pending={canyon.PendingCount} vertices={canyon.VertexCount} lastBuildMs={canyon.LastBuildMilliseconds:0.0}"));}
                AsteriaLayeredCity layered=UnityEngine.Object.FindAnyObjectByType<AsteriaLayeredCity>();
                if(layered!=null){b.AppendLine(FormattableString.Invariant($"layered tiles={layered.TileCount} pending={layered.PendingCount} vertices={layered.VertexCount} lastBuildMs={layered.LastBuildMilliseconds:0.0}"));}
                AsteriaCity city=UnityEngine.Object.FindAnyObjectByType<AsteriaCity>();
                if(city!=null){b.AppendLine(FormattableString.Invariant($"city blocks={city.BlockCount} buildings={city.BuildingCount} planMs={city.PlanMilliseconds:0} rasterMs={city.RasterMilliseconds:0} region={city.RegionProgress:P0}/{city.RegionMilliseconds:0}ms tiles={city.TileCount} pending={city.PendingCount} vertices={city.VertexCount} lastBuildMs={city.LastBuildMilliseconds:0.0} heroGround={city.HeroGround:0.0}"));}
                AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
                if(shading!=null){
                    HeroSite(shading,out double lat,out double lon);
                    Vector2 subsolar=shading.SubsolarPoint;
                    double local=shading.LocalSolarTime;
                    int localMinutes=(int)Math.Round(local*60.0)%(24*60);
                    b.AppendLine(FormattableString.Invariant($"sun subsolar={subsolar.x:0.###},{subsolar.y:0.###} heroElevation={shading.SunElevationAt(lat,lon):0.0} local={localMinutes/60:00}:{localMinutes%60:00} rotation={shading.SkyRotationDegrees:0.###}"));
                    string bhColor="style";
                    if(shading.BlackHole.EffectiveVisibleBand){bhColor="band";}else if(shading.BlackHole.PhysicalColor){bhColor="physical";}
                    Vector3 n=shading.BlackHoleDirection;
                    AsteriaCelestial.Horizontal(lat,lon,n.x,n.y,n.z,out double bhElevation,out double bhAzimuth);
                    Vector3 light=shading.BlackHoleIrradiance;
                    b.AppendLine(FormattableString.Invariant($"blackHole enabled={shading.BlackHole.Enabled} ready={shading.BlackHoleReady} f={shading.BlackHole.EddingtonFraction:0.###e+0} irradiance={AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(shading.BlackHole.EddingtonFraction):0.##}W/m2 color={bhColor} peak={shading.BlackHole.EffectivePeakTemperature:0}K elevation={shading.BlackHole.ElevationDegrees:0.##} heroElevation={bhElevation:0.0} heroAzimuth={bhAzimuth:0.0} lightNormalLux={AsteriaBlackHoleLight.Lux(light.x,light.y,light.z):0.#}"));
                    b.AppendLine(shading.DescribeAdaptation());
                }
                b.AppendLine("frame="+Time.frameCount+" dt="+Time.unscaledDeltaTime.ToString("0.0000",CultureInfo.InvariantCulture));
            }
            return b.ToString();
        }

        // ─────────────────────────── カメラの配置 ───────────────────────────

        private sealed class Shot{
            public string Label;
            /// <summary>基準の天体（0 = 惑星、1.. = 衛星）。</summary>
            public int Body;
            public double Latitude,Longitude,Altitude,Pitch=90,Heading,Fov=double.NaN;
            /// <summary>Place が求めた基準の天体の半径（m）。</summary>
            public double Radius;

            /// <summary>高度の下限（m、天体の半径より下）。峡谷の中（縁から 5 km 下）も撮れるようにします。</summary>
            private const double MinimumAltitude=10000;

            /// <summary>名前[@天体]:緯度:経度:高度[:俯角[:方位[:視野角]]]</summary>
            public static Shot Parse(string spec){
                string[] p=spec.Split(':');
                if(p.Length<4||p.Length>7){throw new ArgumentException("名前:緯度:経度:高度[:俯角[:方位[:視野角]]] の形式で指定します: "+spec);}
                var s=new Shot{Label=p[0],Latitude=Number(p[1]),Longitude=Number(p[2]),Altitude=Number(p[3])};
                int at=s.Label.IndexOf('@');
                if(at>=0){s.Body=int.Parse(s.Label.Substring(at+1),CultureInfo.InvariantCulture);s.Label=s.Label.Substring(0,at)+"_body"+s.Body;}
                if(p.Length>4){s.Pitch=Number(p[4]);}
                if(p.Length>5){s.Heading=Number(p[5]);}
                if(p.Length>6){s.Fov=Number(p[6]);}
                if(!(s.Altitude>-MinimumAltitude)||Math.Abs(s.Latitude)>90||!(s.Pitch>=-90&&s.Pitch<=90)){throw new ArgumentOutOfRangeException(nameof(spec),spec);}
                return s;
            }
        }

        private static Camera FindCamera(out L.Transform pose){
            Camera camera=Camera.main;
            if(camera==null){throw new InvalidOperationException("Main Camera がありません。");}
            pose=camera.GetComponent<L.Transform>();
            if(pose==null){throw new InvalidOperationException("Main Camera に Logical Transform がありません。");}
            return camera;
        }

        /// <summary>撮影の基準の天体の地表の LOD と、その中心（惑星の中心からの位置、m）と半径（m）。</summary>
        private static Omni.PlanetSurface.PlanetSurfaceLod BodySurface(int body,out double cx,out double cy,out double cz,out double radius){
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null){throw new InvalidOperationException("AsteriaShading がありません。");}
            cx=cy=cz=0;
            if(body==0){
                AsteriaPlanetSurface planet=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                radius=shading.World.PlanetRadius;
                return planet!=null?planet.Lod:null;
            }
            AsteriaMoon[] moons=AsteriaMoon.Read(shading.World);
            if(body<1||body>moons.Length){throw new ArgumentOutOfRangeException(nameof(body),"天体の番号が寸法表にありません: "+body);}
            radius=moons[body-1].Radius;
            foreach(AsteriaMoonSurface moon in UnityEngine.Object.FindObjectsByType<AsteriaMoonSurface>(FindObjectsSortMode.None)){
                if(moon.Body!=body){continue;}
                AsteriaPlanetSurface planet=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                if(planet==null||!AsteriaMath.TryGetWorldPosition(moon.transform,out L.Position3 m)||!AsteriaMath.TryGetWorldPosition(planet.transform,out L.Position3 o)||
                   !AsteriaMath.TryDifference(m,o,out cx,out cy,out cz)){throw new InvalidOperationException("衛星の位置を求められません。");}
                return moon.Lod;
            }
            throw new InvalidOperationException("衛星 "+body+" の AsteriaMoonSurface がありません。");
        }

        /// <summary>撮影の待機中だけ、基準の天体の地表 LOD の更新予算を上げます（null で戻す）。</summary>
        private static void OverrideBudget(int body,double? milliseconds){
            if(body==0){
                AsteriaPlanetSurface planet=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                if(planet!=null){planet.OverrideUpdateBudget(milliseconds);}
                return;
            }
            foreach(AsteriaMoonSurface moon in UnityEngine.Object.FindObjectsByType<AsteriaMoonSurface>(FindObjectsSortMode.None)){
                if(moon.Body==body){moon.OverrideUpdateBudget(milliseconds);}
            }
        }

        /// <summary>
        /// カメラを基準の天体の緯度・経度の上空（天体の半径からの高度）に置きます。俯角 90 で真下（方位の向きを画面の上）、0 で水平。
        /// 天体座標は LogicalWorld の座標と同じ（惑星は原点で回転なし、衛星は回転なし）。位置は倍精度から Logical へ直接変換します。
        /// </summary>
        private static void Place(Shot shot){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            BodySurface(shot.Body,out double cx,out double cy,out double cz,out double radius);
            shot.Radius=radius;
            Camera camera=FindCamera(out L.Transform pose);
            double lat=shot.Latitude*Math.PI/180,lon=shot.Longitude*Math.PI/180;
            AsteriaFrames.BodyFromLatLon(shot.Latitude,shot.Longitude,out double ux,out double uy,out double uz);
            // 天体座標での東（経度の増える向き）と北（緯度の増える向き）。
            double ex=Math.Cos(lon),ey=-Math.Sin(lon),ez=0;
            double nx=-Math.Sin(lat)*Math.Sin(lon),ny=-Math.Sin(lat)*Math.Cos(lon),nz=Math.Cos(lat);
            double h=shot.Heading*Math.PI/180,p=shot.Pitch*Math.PI/180;
            double hx=Math.Cos(h)*nx+Math.Sin(h)*ex,hy=Math.Cos(h)*ny+Math.Sin(h)*ey,hz=Math.Cos(h)*nz+Math.Sin(h)*ez;
            var forward=new Vector3((float)(Math.Cos(p)*hx-Math.Sin(p)*ux),(float)(Math.Cos(p)*hy-Math.Sin(p)*uy),(float)(Math.Cos(p)*hz-Math.Sin(p)*uz));
            var up=new Vector3((float)(Math.Sin(p)*hx+Math.Cos(p)*ux),(float)(Math.Sin(p)*hy+Math.Cos(p)*uy),(float)(Math.Sin(p)*hz+Math.Cos(p)*uz));
            double r=radius+shot.Altitude;
            pose.LocalPosition=AsteriaMath.Vector(cx+ux*r,cy+uy*r,cz+uz*r);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(forward,up));
            pose.SyncUnityTransform();
            double fov=shot.Fov;
            if(double.IsNaN(fov)){
                // 惑星の円盤の直径の 1.25 倍が画面の縦に収まる視野角（0.5〜60°）。
                double angular=2*Math.Asin(Math.Min(1,radius/r))*180/Math.PI;
                fov=Math.Clamp(angular*1.25,0.5,60);
            }
            camera.fieldOfView=(float)fov;
            shot.Fov=fov;
        }

        // ─────────────────────────── 撮影 ───────────────────────────

        private sealed class Job{
            public string Folder;
            public readonly Queue<Shot> Shots=new();
            public Shot Current;
            public double Placed,LeavesSince,ReadySince=-1;
            public int LastLeaves=-1;
            public readonly StringBuilder Report=new();
            public int Passed,Failed;
        }

        private static void BeginShots(string[] specs){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ撮影できます（play を先に実行してください）。");}
            var job=new Job{Folder=LogFolder+"/Shots/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(string spec in specs){job.Shots.Enqueue(Shot.Parse(spec));}
            Directory.CreateDirectory(job.Folder);
            s_Job=job;
        }

        private static void PollJob(){
            Job job=s_Job;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("撮影中に Play が終了しました。");}
                double now=EditorApplication.timeSinceStartup;
                if(job.Current==null){
                    if(job.Shots.Count==0){Finish(job);return;}
                    job.Current=job.Shots.Dequeue();
                    Place(job.Current);
                    OverrideBudget(job.Current.Body,ShotUpdateBudgetMilliseconds);
                    job.Placed=now;job.LeavesSince=now;job.LastLeaves=-1;job.ReadySince=-1;
                    return;
                }
                // 収束の判定（EarthToMoon と同じ）: 必要な階層に達して作業がない、または葉の数が 5 秒変わらない状態が 2 秒続く。
                Omni.PlanetSurface.PlanetSurfaceLod surface=BodySurface(job.Current.Body,out _,out _,out _,out _);
                if(surface==null){throw new InvalidOperationException("天体 "+job.Current.Body+" の地表の LOD がありません。");}
                var d=surface.Diagnostics;
                if(d.LeafCount!=job.LastLeaves){job.LastLeaves=d.LeafCount;job.LeavesSince=now;}
                bool idle=d.DesiredLevel>0&&d.DeepestLevel>=d.DesiredLevel&&surface.LastTerrainWorkStage=="idle";
                // 峡谷・レイヤードシティ・都市の近景の区画と、中央都市区の粗い計画も作り終えるまで待つ
                AsteriaCanyon canyon=UnityEngine.Object.FindAnyObjectByType<AsteriaCanyon>();
                AsteriaLayeredCity layered=UnityEngine.Object.FindAnyObjectByType<AsteriaLayeredCity>();
                AsteriaCity city=UnityEngine.Object.FindAnyObjectByType<AsteriaCity>();
                bool canyonReady=(canyon==null||canyon.PendingCount==0)&&(layered==null||layered.PendingCount==0)&&(city==null||city.PendingCount==0&&city.RegionProgress>=1);
                bool ready=(idle||now-job.LeavesSince>=5)&&canyonReady&&now-job.Placed>=2;
                if(!ready){job.ReadySince=-1;}else if(job.ReadySince<0){job.ReadySince=now;}
                bool expired=now-job.Placed>ShotDeadlineSeconds;
                if(!expired&&(job.ReadySince<0||now-job.ReadySince<2)){return;}
                OverrideBudget(job.Current.Body,null);
                string lod=FormattableString.Invariant($"settled={!expired} waited={now-job.Placed:0}s level={d.DeepestLevel}/{d.DesiredLevel} leaves={d.LeafCount} renderers={d.RendererCount} stage={surface.LastTerrainWorkStage}");
                job.Report.AppendLine(Capture(job,job.Current,lod));
                job.Current=null;
            }catch(Exception e){
                s_Job=null;
                if(EditorApplication.isPlaying&&job.Current!=null){OverrideBudget(job.Current.Body,null);}
                Write("ERROR\n"+job.Report+"\n"+e);Debug.LogException(e);
            }
        }

        private static void Finish(Job job){
            s_Job=null;
            string summary=FormattableString.Invariant($"passed={job.Passed} failed={job.Failed} folder={Path.GetFullPath(job.Folder)}");
            File.WriteAllText(job.Folder+"/summary.txt",summary+"\n"+job.Report);
            Write((job.Failed>0?"ERROR\n":"OK\n")+summary+"\n"+job.Report+Status());
        }

        /// <summary>
        /// 受入ショット: PNG（ポストエフェクトあり）と、黒背景・ポストエフェクトなしの線形値の検査。
        /// 合格条件: NaN/Inf が 0、真下を見るショットでは天体の円盤（投影した半径）の画素の 9 割以上に描画があること（背景だけの画像は不合格）。
        /// 斜めのショットは描画がある画素が 0.5% 以上あることだけを見ます。「描画あり」は背景の黒（0）でないこと（夜の海はほぼ黒でも 0 ではない）。
        /// </summary>
        private static string Capture(Job job,Shot shot,string lod){
            Camera camera=FindCamera(out _);
            // 撮影の位置・時刻での目の順応へ収束させてから描く（時定数の途中の露出を撮らない）
            UnityEngine.Object.FindAnyObjectByType<AsteriaShading>()?.SnapAdaptation();
            string png=RenderPng(camera,job.Folder,shot.Label);
            float[] pixels=RenderLinear(camera);
            double radius=shot.Radius,r=radius+shot.Altitude;
            bool nadir=Math.Abs(shot.Pitch-90)<1e-9;
            double discPixels=Math.Tan(Math.Asin(Math.Min(1,radius/r)))/Math.Tan(shot.Fov*Math.PI/360)*CaptureHeight*0.5;
            int nonFinite=0,lit=0,disc=0,litDisc=0;
            double maxLuminance=0;
            for(int y=0;y<CaptureHeight;y++){
                for(int x=0;x<CaptureWidth;x++){
                    int i=(y*CaptureWidth+x)*3;
                    float cr=pixels[i],cg=pixels[i+1],cb=pixels[i+2];
                    if(!float.IsFinite(cr)||!float.IsFinite(cg)||!float.IsFinite(cb)){nonFinite++;continue;}
                    double luminance=0.2126*cr+0.7152*cg+0.0722*cb;
                    bool on=luminance>1e-7;
                    if(on){lit++;maxLuminance=Math.Max(maxLuminance,luminance);}
                    double dx=x+0.5-CaptureWidth*0.5,dy=y+0.5-CaptureHeight*0.5;
                    // 縁の 2 画素は判定から外します（アンチエイリアスと LOD の粗さ）。
                    if(dx*dx+dy*dy<(discPixels-2)*(discPixels-2)){disc++;if(on){litDisc++;}}
                }
            }
            double total=(double)CaptureWidth*CaptureHeight;
            bool covered=nadir?disc>0&&litDisc>=0.9*disc:lit>=0.005*total;
            bool passed=nonFinite==0&&covered;
            if(passed){job.Passed++;}else{job.Failed++;}
            string line=FormattableString.Invariant($"{shot.Label}: {(passed?"PASS":"FAIL")} nonFinite={nonFinite} lit={lit/total:P1} disc={disc} litDisc={(disc>0?litDisc/(double)disc:0):P1} discRadiusPx={discPixels:0} maxLum={maxLuminance:0.###} fov={shot.Fov:0.###} {lod}");
            File.WriteAllText(job.Folder+"/"+shot.Label+".txt",line+"\npng="+png+"\n");
            return line;
        }

        /// <summary>
        /// Main Camera を 1920x1080 の Half の RenderTexture へポストエフェクトありで描画し、sRGB の 8 bit に直して PNG で保存します（Game View と同じ見え方）。
        /// 8 bit の出力先へ直接描くと URP は HDR を使わず、夜の灯りの明るい点とブルームが消えるためです（記憶 urp-8bit-target-drops-hdr）。
        /// </summary>
        private static string RenderPng(Camera camera,string folder,string label){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="AsteriaCapture"};
            RenderTexture previous=camera.targetTexture;
            try{
                camera.targetTexture=target;camera.Render();
                RenderTexture active=RenderTexture.active;RenderTexture.active=target;
                var linear=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGBAHalf,false,true);
                linear.ReadPixels(new Rect(0,0,CaptureWidth,CaptureHeight),0,0);linear.Apply();
                RenderTexture.active=active;
                Color[] pixels=linear.GetPixels();
                for(int i=0;i<pixels.Length;i++){
                    Color c=pixels[i];
                    pixels[i]=new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b)),1);
                }
                var image=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGB24,false);
                image.SetPixels(pixels);image.Apply();
                Directory.CreateDirectory(folder);
                string path=Path.GetFullPath(folder+"/"+label+".png");
                File.WriteAllBytes(path,image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(linear);
                return path;
            }finally{camera.targetTexture=previous;target.Release();UnityEngine.Object.DestroyImmediate(target);}
        }

        /// <summary>黒背景・ポストエフェクトなしで浮動小数の線形値として描画し、RGB 配列（行は下から上）を返します。</summary>
        private static float[] RenderLinear(Camera camera){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear){name="AsteriaMetrics"};
            RenderTexture previous=camera.targetTexture;CameraClearFlags flags=camera.clearFlags;Color background=camera.backgroundColor;
            var cameraData=camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            bool postProcessing=cameraData!=null&&cameraData.renderPostProcessing;
            try{
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                if(cameraData!=null){cameraData.renderPostProcessing=false;}
                camera.targetTexture=target;camera.Render();
                RenderTexture active=RenderTexture.active;RenderTexture.active=target;
                var image=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGBAFloat,false,true);
                image.ReadPixels(new Rect(0,0,CaptureWidth,CaptureHeight),0,0);image.Apply();
                RenderTexture.active=active;
                NativeArray<float> data=image.GetPixelData<float>(0);
                var rgb=new float[CaptureWidth*CaptureHeight*3];
                for(int i=0;i<CaptureWidth*CaptureHeight;i++){rgb[i*3]=data[i*4];rgb[i*3+1]=data[i*4+1];rgb[i*3+2]=data[i*4+2];}
                UnityEngine.Object.DestroyImmediate(image);
                return rgb;
            }finally{
                camera.clearFlags=flags;camera.backgroundColor=background;camera.targetTexture=previous;
                if(cameraData!=null){cameraData.renderPostProcessing=postProcessing;}
                target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
        }

        // ─────────────────────────── テスト ───────────────────────────

        private static void RunTests(){
            var api=ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks=new TestCallbacks(api);
            api.RegisterCallbacks(callbacks);
            api.Execute(new ExecutionSettings(
                new Filter{testMode=TestMode.EditMode,assemblyNames=new[]{"Omni.Asteria.Tests"}},
                new Filter{testMode=TestMode.EditMode,groupNames=RelatedTests}));
        }

        private sealed class TestCallbacks:ICallbacks{
            private readonly TestRunnerApi m_Api;
            public TestCallbacks(TestRunnerApi api){this.m_Api=api;}
            public void RunStarted(ITestAdaptor testsToRun){}
            public void RunFinished(ITestResultAdaptor result){
                var failures=new StringBuilder();
                var names=new StringBuilder();
                Collect(result,failures,names);
                string summary=FormattableString.Invariant($"passed={result.PassCount}; failed={result.FailCount}; skipped={result.SkipCount}; inconclusive={result.InconclusiveCount}; duration={result.Duration:F1}s");
                string status=result.FailCount>0||result.PassCount==0?"ERROR":"OK";
                Directory.CreateDirectory(LogFolder+"/Tests");
                string body=status+"\n"+summary+"\n"+failures+"\nexecuted:\n"+names;
                File.WriteAllText(LogFolder+"/Tests/last.txt",body);
                TestRunnerApi.SaveResultToFile(result,Path.GetFullPath(LogFolder+"/Tests/last.xml"));
                Write(body);
                this.m_Api.UnregisterCallbacks(this);
                UnityEngine.Object.DestroyImmediate(this.m_Api);
            }
            public void TestStarted(ITestAdaptor test){}
            public void TestFinished(ITestResultAdaptor result){}
            private static void Collect(ITestResultAdaptor result,StringBuilder failures,StringBuilder names){
                if(!result.HasChildren){
                    names.AppendLine(result.TestStatus+" "+result.FullName);
                    if(result.TestStatus==TestStatus.Failed){failures.AppendLine("FAIL "+result.FullName+"\n  "+result.Message);}
                    return;
                }
                foreach(ITestResultAdaptor child in result.Children){Collect(child,failures,names);}
            }
        }
    }
}
