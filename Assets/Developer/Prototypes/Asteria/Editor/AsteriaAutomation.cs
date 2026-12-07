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
    /// 要求の 1 行目が「request-id=&lt;番号&gt;」なら、応答の 1 行目に同じ行を付けて返します（後から届いた前の要求の応答を、今の結果と取り違えないため）。
    /// 番号の無い古い形式の要求には、今までどおり番号なしで返します。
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
        private const string RequestIdHeader="request-id=";
        private static double s_Next;
        private static Job s_Job;
        /// <summary>いま受け付けた要求の番号（古い形式の要求なら null）。後で応答を書く処理は、始めたときにこの値を控えます。</summary>
        private static string s_RequestId;
        internal static string CurrentRequestId=>s_RequestId;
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
            string raw=File.ReadAllText(Request);
            File.Delete(Request);
            string text;
            try{text=ParseRequest(raw,out s_RequestId);}
            catch(FormatException e){s_RequestId=null;Write("ERROR\n"+e.Message);Debug.LogException(e);return;}
            try{
                if(text=="test"){RunTests();return;}
                if(text=="test-actor-config"){RunSelectedTests(new[]{
                    "Omni.Asteria.Tests.AsteriaStreetActorConfigurationTests.ValidatedEnabledConfigurationSurvivesSerialization",
                    "Omni.Asteria.Tests.AsteriaStreetActorConfigurationTests.DiagnosticConfigurationDoesNotPromoteSavedFacing",
                    "Omni.Asteria.Tests.AsteriaStreetActorConfigurationTests.ReconnectingAssetsInvalidatesSavedFacingAndEnableRequest",
                    "Omni.Asteria.Tests.AsteriaStreetActorConfigurationTests.InvalidFacingLeavesPreviouslyValidatedConfigurationIntact"});return;}
                if(text=="test-kit-budget"){RunSelectedTests(new[]{"Omni.Asteria.Tests.AsteriaKitAssetTests.TierScopeAppliesTheBudgetAndRestoresEverything"});return;}
                if(text=="shots"){BeginShots(StandardShots);return;}
                if(text.StartsWith("shot:",StringComparison.Ordinal)){BeginShots(new[]{text.Substring(5)});return;}
                if(text.StartsWith("snap:",StringComparison.Ordinal)){BeginShots(new[]{text.Substring(5)+":0:0:0:0"},true);return;}
                if(text.StartsWith("story:",StringComparison.Ordinal)){Write("OK\n"+Story(text.Substring(6)));return;}
                if(text.StartsWith("narration:",StringComparison.Ordinal)){Write("OK\n"+Narrate(text.Substring(10)));return;}
                if(text.StartsWith("ship:",StringComparison.Ordinal)){Write("OK\n"+PlaceBesideShip(text.Substring(5)));return;}
                if(text.StartsWith("ringdetail:",StringComparison.Ordinal)){Write("OK\n"+RingDetail(text.Substring(11)));return;}
                if(text.StartsWith("citydetail:",StringComparison.Ordinal)){Write("OK\n"+CityDetail(text.Substring(11)));return;}
                if(text.StartsWith("kitshell:",StringComparison.Ordinal)){Write("OK\n"+KitShell(text.Substring(9)));return;}
                if(text.StartsWith("kitnear:",StringComparison.Ordinal)){Write("OK\n"+KitNear(text.Substring(8)));return;}
                if(text.StartsWith("kitinstances:",StringComparison.Ordinal)){Write("OK\n"+KitInstances(text.Substring(13)));return;}
                if(text.StartsWith("street:",StringComparison.Ordinal)){Write("OK\n"+Street(text.Substring(7)));return;}
                if(text.StartsWith("streetview:",StringComparison.Ordinal)){Write("OK\n"+StreetView(text.Substring(11)));return;}
                if(text.StartsWith("streetprobe:",StringComparison.Ordinal)){AsteriaStreetProbe.Start(text.Substring(12));return;}
                if(text.StartsWith("gameview:",StringComparison.Ordinal)){Write("OK\n"+GameViewSize(text.Substring(9)));return;}
                if(text.StartsWith("walkway:",StringComparison.Ordinal)){
                    AsteriaFreeCamera freeWalk=UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>();
                    if(!EditorApplication.isPlaying||freeWalk==null||freeWalk.Model==null){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
                    if(!freeWalk.GoToWalkway(int.Parse(text.Substring(8),CultureInfo.InvariantCulture))){throw new ArgumentException("その空中通路はありません: "+text);}
                    Write("OK\n"+FlyStatus(freeWalk.Model));return;
                }
                if(text.StartsWith("fly:",StringComparison.Ordinal)){Write("OK\n"+Fly(text.Substring(4)));return;}
                if(text.StartsWith("walk:",StringComparison.Ordinal)){Write("OK\n"+Walk(text.Substring(5)));return;}
                if(text.StartsWith("descent:",StringComparison.Ordinal)){BeginShots(DescentShots(text.Substring(8)));return;}
                Write("OK\n"+Execute(text));
            }catch(Exception e){
                Write("ERROR\n"+e);
                Debug.LogException(e);
            }
        }

        private static string BenchPath=>Path.Combine(Path.GetDirectoryName(Response),"..","..","Logs","Asteria","street-bench.txt");
        private static int benchFrames;
        private static readonly List<double> benchCpu=new List<double>(),benchGpu=new List<double>();
        private static readonly FrameTiming[] benchTiming=new FrameTiming[1];
        private static double benchLast;

        /// <summary>
        /// 通りの描画時間の計測（street:bench:&lt;フレーム数&gt;）。FrameTimingManager の CPU・GPU のフレーム時間を、
        /// 先頭 30 フレームを捨てて平均・p95・最大にし、Logs/Asteria/street-bench.txt に書く（光源の数は street:lights:&lt;n&gt;）。
        /// </summary>
        private static void StartBench(int frames){
            if(frames<10){throw new ArgumentException("bench のフレーム数は 10 以上です。");}
            benchFrames=frames+30;benchCpu.Clear();benchGpu.Clear();benchLast=EditorApplication.timeSinceStartup;
            EditorApplication.update-=BenchUpdate;EditorApplication.update+=BenchUpdate;
        }

        private static void BenchUpdate(){
            FrameTimingManager.CaptureFrameTimings();
            if(FrameTimingManager.GetLatestTimings(1,benchTiming)>0){
                benchCpu.Add(benchTiming[0].cpuFrameTime);benchGpu.Add(benchTiming[0].gpuFrameTime);
            }
            if(benchCpu.Count<benchFrames){return;}
            EditorApplication.update-=BenchUpdate;
            string Summary(List<double> all){
                List<double> v=all.GetRange(30,all.Count-30);v.Sort();
                double mean=0;foreach(double x in v){mean+=x;}mean/=v.Count;
                return FormattableString.Invariant($"mean={mean:0.00} p95={v[(int)(v.Count*0.95)]:0.00} max={v[v.Count-1]:0.00}");
            }
            AsteriaStreet street=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            AsteriaLineLightSectorTable table=AsteriaLineLights.Table;
            string text=FormattableString.Invariant($"street bench frames={benchCpu.Count-30} shown={(street!=null&&street.Shown)} tier={(street!=null?street.Tier:-1)} triangles={(street!=null?street.TriangleCount:0)} lights={AsteriaLineLights.Uploaded} limit={AsteriaLineLights.Limit} mode={(AsteriaLineLights.ReferenceAllLights?"all":"sectors")} sectorMean={(table!=null?table.MeanCount:0f):0.#} sectorMax={(table!=null?table.MaxCandidates:0)} cap={(table!=null?table.Capacity:0)} merge={AsteriaLineLights.MergeCollinear} dropped={AsteriaLineLights.Dropped} ssr={(street!=null&&street.Ssr.Enabled)} steps={(street!=null?street.Ssr.Steps:0)} debug={(street!=null?street.Ssr.DebugMode:0)} wet={(street!=null&&street.Ssr.WetVariation)} gpuMs {Summary(benchGpu)} cpuMs {Summary(benchCpu)} screen={Screen.width}x{Screen.height}\r\n");
            Directory.CreateDirectory(Path.GetDirectoryName(BenchPath));
            File.AppendAllText(BenchPath,text);
        }

        // 線光源の有無を細かく入れ替えて GPU 時間を比べる（street:benchlights:<フレーム数>）。ブロック（24 フレーム）ごとに A（光源 0 = 基準）と B（今の設定の光源の数）を替え、
        // 切り替えの直後の 8 フレームは捨てる（benchab と同じ。機材の揺らぎを同じ時間帯の A/B の比較で打ち消す）。計測の後は光源の数の上限を元へ戻す。
        private static int lightsAbFrames,lightsAbCount,lightsAbLimitWas;
        private static bool lightsAbRunning;
        private static readonly List<double> lightsA=new List<double>(),lightsB=new List<double>();

        private static void StartBenchLights(int frames){
            if(frames<96){throw new ArgumentException("benchlights のフレーム数は 96 以上です。");}
            if(lightsAbRunning){AsteriaLineLights.Limit=lightsAbLimitWas;}
            lightsAbLimitWas=AsteriaLineLights.Limit;lightsAbRunning=true;
            lightsAbFrames=frames;lightsAbCount=0;lightsA.Clear();lightsB.Clear();
            EditorApplication.update-=BenchLightsUpdate;EditorApplication.update+=BenchLightsUpdate;
        }

        private static void BenchLightsUpdate(){
            try{BenchLightsStep();}
            catch(Exception e){
                EditorApplication.update-=BenchLightsUpdate;
                if(lightsAbRunning){AsteriaLineLights.Limit=lightsAbLimitWas;lightsAbRunning=false;}
                Debug.LogException(e);
            }
        }

        private static void BenchLightsStep(){
            if(!EditorApplication.isPlaying){EditorApplication.update-=BenchLightsUpdate;AsteriaLineLights.Limit=lightsAbLimitWas;lightsAbRunning=false;return;}
            const int Block=24,Skip=8;
            int block=lightsAbCount/Block,offset=lightsAbCount%Block;
            bool useB=(block&1)==1;
            if(offset==0){AsteriaLineLights.Limit=useB?lightsAbLimitWas:0;}
            FrameTimingManager.CaptureFrameTimings();
            if(FrameTimingManager.GetLatestTimings(1,benchTiming)>0&&offset>=Skip){(useB?lightsB:lightsA).Add(benchTiming[0].gpuFrameTime);}
            lightsAbCount++;
            if(lightsAbCount<lightsAbFrames){return;}
            EditorApplication.update-=BenchLightsUpdate;
            AsteriaLineLights.Limit=lightsAbLimitWas;lightsAbRunning=false;
            string Stat(List<double> v){
                if(v.Count==0){return "n=0";}
                var sorted=new List<double>(v);sorted.Sort();
                double mean=0;foreach(double x in sorted){mean+=x;}mean/=sorted.Count;
                return FormattableString.Invariant($"n={sorted.Count} mean={mean:0.00} p50={sorted[sorted.Count/2]:0.00} p95={sorted[(int)(sorted.Count*0.95)]:0.00}");
            }
            double meanA=0,meanB=0;foreach(double x in lightsA){meanA+=x;}foreach(double x in lightsB){meanB+=x;}
            if(lightsA.Count>0){meanA/=lightsA.Count;}if(lightsB.Count>0){meanB/=lightsB.Count;}
            AsteriaLineLightSectorTable table=AsteriaLineLights.Table;
            AsteriaStreet street=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            string text=FormattableString.Invariant($"street benchlights frames={lightsAbFrames} lights={(table!=null?table.LightCount:0)} tier={(street!=null?street.Tier:-1)} {(street!=null?street.DescribeRanges():"")} mode={(AsteriaLineLights.ReferenceAllLights?"all":"sectors")} merge={AsteriaLineLights.MergeCollinear} merged={(table!=null?table.MergedCount:0)} sectorLength={AsteriaLineLights.SectorLength:0.##} cap={(table!=null?table.Capacity:0)}{(AsteriaLineLights.SectorCapacity==0?"(auto)":"")} sectorMean={(table!=null?table.MeanCount:0f):0.#} sectorMax={(table!=null?table.MaxCandidates:0)} dropped={AsteriaLineLights.Dropped} A=lights0 [{Stat(lightsA)}] B [{Stat(lightsB)}] B-A mean={meanB-meanA:0.00}ms ssr={(street!=null&&street.Ssr.Enabled)} gate={(street!=null?street.DepthGate.Mode.ToString():"-")} gateRecorded={AsteriaStreetDepthGate.RecordedCount} gateSkip='{AsteriaStreetDepthGate.LastSkip}' screen={Screen.width}x{Screen.height}\r\n");
            Directory.CreateDirectory(Path.GetDirectoryName(BenchPath));
            File.AppendAllText(BenchPath,text);
        }

        // 床の反射の有無を細かく入れ替えて GPU 時間を比べる（street:benchab:<フレーム数>[:<段数>]）。ブロック（24 フレーム）ごとに設定 A（SSR 無し、段数を付けたときは段数 1）と B（SSR 有り、既定の段数、付けたときはその段数）を替え、
        // 切り替えの直後の 8 フレーム（FrameTimingManager の遅れ）は捨てる。長い計測の間の機材の揺らぎ（数 ms）を、同じ時間帯の A/B の比較で打ち消すため。
        private static int abFrames,abCount,abSteps,abStepsWas;
        private static bool abRunning,abEnabledWas;
        private static AsteriaStreet abStreet;
        private static readonly List<double> abA=new List<double>(),abB=new List<double>();

        private static void StartBenchAb(int frames,int steps){
            if(frames<96){throw new ArgumentException("benchab のフレーム数は 96 以上です。");}
            // 計測中にもう一度始めたときは、先に前の計測が書き換えた状態を戻す（戻さないと、書き換え済みの値を「元の値」として覚える）
            RestoreBenchAb();
            abStreet=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            if(abStreet!=null){abEnabledWas=abStreet.Ssr.Enabled;abStepsWas=abStreet.Ssr.Steps;abRunning=true;}
            abFrames=frames;abCount=0;abSteps=steps;abA.Clear();abB.Clear();
            EditorApplication.update-=BenchAbUpdate;EditorApplication.update+=BenchAbUpdate;
        }

        /// <summary>benchab が書き換えた SSR の有効・段数を、計測の前の値へ戻す（完了・中断・失敗のどれでも。計測後の状態が最後のブロックの偶奇で決まらないように）。</summary>
        private static void RestoreBenchAb(){
            if(!abRunning){return;}
            abRunning=false;
            if(abStreet!=null){abStreet.Ssr.Enabled=abEnabledWas;abStreet.Ssr.Steps=abStepsWas;}
        }

        private static void BenchAbUpdate(){
            try{BenchAbStep();}
            catch(Exception e){
                EditorApplication.update-=BenchAbUpdate;
                RestoreBenchAb();
                Debug.LogException(e);
            }
        }

        private static void BenchAbStep(){
            if(abStreet==null||!EditorApplication.isPlaying){EditorApplication.update-=BenchAbUpdate;RestoreBenchAb();return;}
            const int Block=24,Skip=8;
            int block=abCount/Block,offset=abCount%Block;
            bool useB=(block&1)==1;
            AsteriaStreetSsr ssr=abStreet.Ssr;
            if(offset==0){
                if(abSteps>0){ssr.Enabled=true;ssr.Steps=useB?abSteps:1;}else{ssr.Enabled=useB;}
            }
            FrameTimingManager.CaptureFrameTimings();
            if(FrameTimingManager.GetLatestTimings(1,benchTiming)>0&&offset>=Skip){(useB?abB:abA).Add(benchTiming[0].gpuFrameTime);}
            abCount++;
            if(abCount<abFrames){return;}
            EditorApplication.update-=BenchAbUpdate;
            RestoreBenchAb();
            string Stat(List<double> v){
                if(v.Count==0){return "n=0";}
                var sorted=new List<double>(v);sorted.Sort();
                double mean=0;foreach(double x in sorted){mean+=x;}mean/=sorted.Count;
                return FormattableString.Invariant($"n={sorted.Count} mean={mean:0.00} p50={sorted[sorted.Count/2]:0.00} p95={sorted[(int)(sorted.Count*0.95)]:0.00}");
            }
            double meanA=0,meanB=0;foreach(double x in abA){meanA+=x;}foreach(double x in abB){meanB+=x;}
            if(abA.Count>0){meanA/=abA.Count;}if(abB.Count>0){meanB/=abB.Count;}
            string text=FormattableString.Invariant($"street benchab frames={abFrames} A={(abSteps>0?"ssr steps=1":"ssr off")} [{Stat(abA)}] B={(abSteps>0?"ssr steps="+abSteps:"ssr on steps="+abStepsWas)} [{Stat(abB)}] B-A mean={meanB-meanA:0.00}ms debug={abStreet.Ssr.DebugMode} wet={abStreet.Ssr.WetVariation} screen={Screen.width}x{Screen.height}\r\n");
            Directory.CreateDirectory(Path.GetDirectoryName(BenchPath));
            File.AppendAllText(BenchPath,text);
        }

        /// <summary>いま受け付けた要求への応答を書きます。</summary>
        internal static void Write(string body)=>Write(body,s_RequestId);

        /// <summary>番号 <paramref name="requestId"/> の要求への応答を書きます（null なら古い形式で番号を付けない）。</summary>
        internal static void Write(string body,string requestId){
            Directory.CreateDirectory(Path.GetDirectoryName(Response));
            File.WriteAllText(Response,FormatResponse(requestId,body));
        }

        /// <summary>
        /// 要求のファイルの中身から、コマンドと要求の番号を取り出します。1 行目が「request-id=&lt;番号&gt;」なら番号を返し、
        /// 2 行目以降をコマンドにします。番号の行が無い古い形式なら、番号は null で、全体がコマンドです。
        /// 番号が空・長すぎる・英数字と - 以外を含むときは FormatException。
        /// </summary>
        internal static string ParseRequest(string raw,out string requestId){
            requestId=null;
            string text=(raw??"").Trim();
            if(!text.StartsWith(RequestIdHeader,StringComparison.Ordinal)){return text;}
            int newline=text.IndexOf('\n');
            string id=(newline<0?text.Substring(RequestIdHeader.Length):text.Substring(RequestIdHeader.Length,newline-RequestIdHeader.Length)).Trim();
            bool valid=id.Length>0&&id.Length<=64;
            foreach(char c in id){if(!(c=='-'||c>='0'&&c<='9'||c>='a'&&c<='z'||c>='A'&&c<='Z')){valid=false;}}
            if(!valid){throw new FormatException("要求の番号の行が不正です: "+id);}
            requestId=id;
            return newline<0?"":text.Substring(newline+1).Trim();
        }

        /// <summary>応答の本文に、要求の番号の行を先頭に付けます（番号が null なら本文のまま）。</summary>
        internal static string FormatResponse(string requestId,string body)=>requestId==null?body:RequestIdHeader+requestId+"\n"+body;

        private static double Number(string text)=>double.Parse(text,NumberStyles.Float,CultureInfo.InvariantCulture);

        internal static string Execute(string text){
            if(text=="status"){return Status();}
            if(text.StartsWith("actor-lifecycle:",StringComparison.Ordinal)){return AsteriaActorLifecycleProbe.Command(text.Substring("actor-lifecycle:".Length));}
            if(text=="probeactors"){return AsteriaActorImportProbe.Run();}
            if(text=="buildactorassets"){AsteriaStreetActorAssetBuilder.BuildActorAssets();return AsteriaStreetActorAssetBuilder.Describe();}
            if(text=="upgradeactorscenelighting"){AsteriaStreetActorAssetBuilder.UpgradeActorSceneLightingInPlace();return AsteriaStreetActorAssetBuilder.Describe();}
            if(text=="prepareactorradial"){AsteriaStreetActorAssetBuilder.PrepareRadialMaterialVariants();return AsteriaStreetActorAssetBuilder.Describe();}
            if(text=="actor-axis-probe"){return AsteriaStreetActorAxisProbe.Run();}
            if(text=="actor-gpu-matrix-probe"){return AsteriaSkinGpuMatrixProbe.Run();}
            if(text=="actor-gpu-matrix-draw-probe"){return AsteriaSkinGpuMatrixDrawProbe.Run();}
            if(text=="actor-gpu-vertex-raster-clone-probe"){return AsteriaGpuVertexCloneProbe.Run();}
            if(text=="actorassetsstatus"){return AsteriaStreetActorAssetBuilder.Describe();}
            if(text=="persist-validated-actors"){return AsteriaActorPersistence.Run();}
            if(text=="wireactorassets"){
                if(SceneManager.sceneCount!=1||SceneManager.GetActiveScene().path!=AsteriaSceneBuilder.ScenePath)throw new InvalidOperationException("Sole Asteria scene required.");
                var streets=UnityEngine.Object.FindObjectsByType<AsteriaStreet>(FindObjectsInactive.Include);
                if(streets.Length!=1)throw new InvalidOperationException("Exactly one AsteriaStreet required.");
                AsteriaSceneBuilder.ConfigureStreetActors(streets[0]);
                if(!EditorApplication.isPlaying)EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                return streets[0].DescribeActors();
            }
            if(text=="refresh"){
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                return "refreshed; compiling="+EditorApplication.isCompiling;
            }
            if(text=="build"){return AsteriaSceneBuilder.Build();}
            // 物語の Timeline のアセット(ショットの並びの正本)を用意し、開いている Asteria.unity の監督クラスへ結んで保存する(Scene の全体は作り直さない)。
            if(text=="story-timeline"){return AsteriaStoryTimelineAuthoring.BindOpenScene();}
            // テクスチャを入れ替えた後の材質の更新（キットのカタログと材質、移民船の材質。メッシュは焼き直さない）
            if(text=="kitcatalog"){
                AsteriaKitCatalog catalog=AsteriaKitCatalogBuilder.BuildMaster();
                return "kit material="+AssetDatabase.GetAssetPath(catalog.Material)+" color="+catalog.Material.GetVector("_AsteriaStructureColor")+" normal="+(catalog.Material.GetTexture("_ShipNormalMap")?.name??"none");
            }
            if(text=="shipmaterials"){
                AsteriaShipBaker.UpdateMaterials();
                var b=new StringBuilder();
                foreach(string name in AsteriaShipBaker.MaterialNames){
                    Material material=AssetDatabase.LoadAssetAtPath<Material>(AsteriaShipBaker.MaterialPath(name));
                    b.AppendLine(name+" normal="+(material.GetTexture("_ShipNormalMap")?.name??"none"));
                }
                return b.ToString();
            }
            if(text=="open"){OpenSceneSingle();return "opened "+AsteriaSceneBuilder.ScenePath;}
            // 空の Scene にして Asteria.unity を閉じます（Scene のファイルを git で戻す前に。開いたまま戻すと「外部で変更」の確認が出て止まる）
            if(text=="close"){
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中は閉じられません。");}
                Close(DirtyScenePaths(),()=>EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single));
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
            List<string> dirty=DirtyScenePaths();
            if(dirty.Count>0){throw new InvalidOperationException("未保存の Scene があるため Asteria を開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(AsteriaSceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        /// <summary>
        /// close: 未保存の Scene（<paramref name="dirtyScenes"/>）があれば断り、無ければ <paramref name="openEmptyScene"/> で空の Scene にします。
        /// 空の Scene にすると開いている Scene の変更は確認なしに捨てられるので、open と同じく未保存の変更を黙って消しません。
        /// </summary>
        internal static void Close(IReadOnlyList<string> dirtyScenes,Action openEmptyScene){
            if(dirtyScenes.Count>0){throw new InvalidOperationException("未保存の Scene があるため閉じません（保存するか元に戻してから close してください）: "+string.Join(", ",dirtyScenes));}
            openEmptyScene();
        }

        private static List<string> DirtyScenePaths(){
            var dirty=new List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);if(scene.isDirty){dirty.Add(string.IsNullOrEmpty(scene.path)?"(untitled)":scene.path);}}
            return dirty;
        }

        /// <summary>地形が落ち着いた状態が続くべき秒数(撮影の収束の判定)。</summary>
        private const double ShotStableSeconds=2;

        private static string Status(){
            var b=new StringBuilder();
            b.AppendLine("project="+Path.GetFullPath("."));
            b.AppendLine("playing="+EditorApplication.isPlaying+" compiling="+EditorApplication.isCompiling);
            b.AppendLine("activeScene="+SceneManager.GetActiveScene().path+" loadedScenes="+SceneManager.sceneCount);
            b.AppendLine("time="+DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture));
            if(EditorApplication.isPlaying){
                AsteriaPlanetSurface surface=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                if(surface!=null&&surface.Terrain!=null){
                    var d=surface.Diagnostics;
                    b.AppendLine(FormattableString.Invariant($"vg cells={d.DrawnCells} level={d.DeepestLevel} notReady={d.NotReadyCells} inFlight={d.CellsInFlight} settled={d.IsSettled}"));
                    var geometry=surface.Terrain;
                    b.AppendLine(FormattableString.Invariant($"vg geometry selected={geometry.SelectedCount} drawn={geometry.DrawnCount} pending={geometry.PendingGeneration} error={geometry.DrawError??"-"} source={(geometry.Source!=null)} published={geometry.PublishedGroupCount} complete={geometry.CompleteGroupCount} cameras={Camera.allCamerasCount}"));
                    var streaming=geometry.StreamingStatistics;
                    if(streaming!=null){b.AppendLine(FormattableString.Invariant($"vg streaming queued={streaming.Queued} loading={streaming.Loading} uploading={streaming.Uploading} resident={streaming.Resident} failed={streaming.Failed} error={streaming.LastError??"-"} selectMs={geometry.LastSelectMilliseconds:0.0} publishMs={geometry.LastPublicationMilliseconds:0.0} wait={(geometry.Source as global::VirtualGeometry.World.PlanetMeshGeometrySource)?.ConnectionWaitReason??"-"}"));}
                }else{b.AppendLine("vg=none");}
                b.AppendLine("BRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+" residents="+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount);
                AsteriaCanyon canyon=UnityEngine.Object.FindAnyObjectByType<AsteriaCanyon>();
                if(canyon!=null){b.AppendLine(FormattableString.Invariant($"canyon segments={canyon.SegmentCount} pending={canyon.PendingCount} vertices={canyon.VertexCount} lastBuildMs={canyon.LastBuildMilliseconds:0.0}"));}
                AsteriaLayeredCity layered=UnityEngine.Object.FindAnyObjectByType<AsteriaLayeredCity>();
                AsteriaSwarm swarmStatus=UnityEngine.Object.FindAnyObjectByType<AsteriaSwarm>();
                if(swarmStatus!=null&&swarmStatus.Model!=null){
                    int hero=swarmStatus.Model.LargestBrokenIndex();
                    string heroText="none";
                    Camera swarmCamera=Camera.main;
                    AsteriaShading swarmShading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
                    if(hero>=0&&swarmCamera!=null&&swarmShading!=null&&swarmStatus.TryGetCollectorPosition(hero,out double hx,out double hy,out double hz)&&
                       AsteriaMath.TryGetWorldPosition(swarmCamera.transform,out L.Position3 swarmEye)&&AsteriaMath.TryGetWorldPosition(swarmShading.transform,out L.Position3 swarmCenter)&&AsteriaMath.TryDifference(swarmEye,swarmCenter,out double ex,out double ey,out double ez)){
                        heroText=FormattableString.Invariant($"index={hero} size={swarmStatus.Model.Collectors[hero].FlatToFlat:0}m distance={Math.Sqrt((hx-ex)*(hx-ex)+(hy-ey)*(hy-ey)+(hz-ez)*(hz-ez)):0}m");
                    }
                    b.AppendLine(FormattableString.Invariant($"swarm collectors={swarmStatus.CollectorCount} active={swarmStatus.ActiveCount} triangles={swarmStatus.TriangleCount} hero {heroText}"));
                }
                AsteriaLander landerStatus=UnityEngine.Object.FindAnyObjectByType<AsteriaLander>();
                if(landerStatus!=null){b.AppendLine(FormattableString.Invariant($"lander visible={landerStatus.Visible} heat={landerStatus.Heat:0.##} thrust={landerStatus.Thrust:0.##} triangles={landerStatus.TriangleCount}"));}
                AsteriaRelay relayStatus=UnityEngine.Object.FindAnyObjectByType<AsteriaRelay>();
                if(relayStatus!=null){b.AppendLine(FormattableString.Invariant($"relay registered={relayStatus.Registered} beamLength={relayStatus.BeamLength:0}m plate={relayStatus.PlateSize:0}m"));}
                AsteriaColonyShip shipStatus=UnityEngine.Object.FindAnyObjectByType<AsteriaColonyShip>();
                if(shipStatus!=null){b.AppendLine(FormattableString.Invariant($"ship level={shipStatus.CurrentLevel} pixels={shipStatus.LastPixels:0.#} triangles={shipStatus.TriangleCount}"));}
                AsteriaRingDetail ringDetailStatus=UnityEngine.Object.FindAnyObjectByType<AsteriaRingDetail>();
                if(ringDetailStatus!=null){b.AppendLine(RingDetailStatus(ringDetailStatus));}
                AsteriaGroundScatter scatterStatus=UnityEngine.Object.FindAnyObjectByType<AsteriaGroundScatter>();
                if(scatterStatus!=null){b.AppendLine(FormattableString.Invariant($"scatter range={scatterStatus.BuildRange:0}m tiles={scatterStatus.TileCount} pending={scatterStatus.PendingCount} vertices={scatterStatus.VertexCount} lastBuildMs={scatterStatus.LastBuildMilliseconds:0.0}"));}
                if(layered!=null){b.AppendLine(FormattableString.Invariant($"layered tiles={layered.TileCount} pending={layered.PendingCount} vertices={layered.VertexCount} lastBuildMs={layered.LastBuildMilliseconds:0.0}"));}
                AsteriaCity city=UnityEngine.Object.FindAnyObjectByType<AsteriaCity>();
                if(city!=null){b.AppendLine(CityDetailStatus(city));b.AppendLine(KitShellStatus(city));b.AppendLine(KitNearStatus(city));}
                b.AppendLine(KitInstancesStatus());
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
            /// <summary>名前が ground_ で始まるショットは、高度を惑星の基準半径ではなく地面（高さ源の値。惑星だけ）からの高さとして扱う（地面の近くの撮影用）。</summary>
            public bool AboveGround;
            /// <summary>true なら、カメラを動かさず今の姿勢のまま撮る（snap:&lt;名前&gt;。自由カメラで動かしたあとの確認用）。</summary>
            public bool InPlace;

            /// <summary>高度の下限（m、天体の半径より下）。峡谷の中（縁から 5 km 下）も撮れるようにします。</summary>
            private const double MinimumAltitude=10000;

            /// <summary>名前[@天体]:緯度:経度:高度[:俯角[:方位[:視野角]]]</summary>
            public static Shot Parse(string spec){
                string[] p=spec.Split(':');
                if(p.Length<4||p.Length>7){throw new ArgumentException("名前:緯度:経度:高度[:俯角[:方位[:視野角]]] の形式で指定します: "+spec);}
                var s=new Shot{Label=p[0],Latitude=Number(p[1]),Longitude=Number(p[2]),Altitude=Number(p[3])};
                s.AboveGround=s.Label.StartsWith("ground_",StringComparison.Ordinal);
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

        /// <summary>撮影の基準の天体の地形（VG）の診断値と、その中心（惑星の中心からの位置、m）と半径（m）。</summary>
        private static AsteriaTerrainDiagnostics BodySurface(int body,out double cx,out double cy,out double cz,out double radius){
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            if(shading==null){throw new InvalidOperationException("AsteriaShading がありません。");}
            cx=cy=cz=0;
            if(body==0){
                AsteriaPlanetSurface planet=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                radius=shading.World.PlanetRadius;
                return planet!=null?planet.Diagnostics:default;
            }
            AsteriaMoon[] moons=AsteriaMoon.Read(shading.World);
            if(body<1||body>moons.Length){throw new ArgumentOutOfRangeException(nameof(body),"天体の番号が寸法表にありません: "+body);}
            radius=moons[body-1].Radius;
            foreach(AsteriaMoonSurface moon in UnityEngine.Object.FindObjectsByType<AsteriaMoonSurface>()){
                if(moon.Body!=body){continue;}
                AsteriaPlanetSurface planet=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                if(planet==null||!AsteriaMath.TryGetWorldPosition(moon.transform,out L.Position3 m)||!AsteriaMath.TryGetWorldPosition(planet.transform,out L.Position3 o)||
                   !AsteriaMath.TryDifference(m,o,out cx,out cy,out cz)){throw new InvalidOperationException("衛星の位置を求められません。");}
                return moon.Diagnostics;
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
            foreach(AsteriaMoonSurface moon in UnityEngine.Object.FindObjectsByType<AsteriaMoonSurface>()){
                if(moon.Body==body){moon.OverrideUpdateBudget(milliseconds);}
            }
        }

        /// <summary>
        /// カメラを基準の天体の緯度・経度の上空（天体の半径からの高度）に置きます。俯角 90 で真下（方位の向きを画面の上）、0 で水平。
        /// 天体座標は LogicalWorld の座標と同じ（惑星は原点で回転なし、衛星は回転なし）。位置は倍精度から Logical へ直接変換します。
        /// </summary>
        /// <summary>
        /// 名前が ruin_ で始まるショット: 指定の緯度・経度の近くで最も近い遺跡（AsteriaGroundScatterModel.Ruin）を探し、
        /// その 25 m 手前（指定の方位の反対側。地面からの高さは ground_ と同じ）に置き換えて、指定の方位（遺跡の方）を見る。
        /// </summary>
        private static void PlaceBesideNearestRuin(Shot shot,double radius){
            AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            AsteriaPlanetSurface planetSurface=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
            if(shading==null||planetSurface==null){throw new InvalidOperationException("AsteriaShading / AsteriaPlanetSurface がありません。");}
            var model=new AsteriaGroundScatterModel(shading.World,shading.Layout,planetSurface.HeightSource);
            AsteriaFrames.BodyFromLatLon(shot.Latitude,shot.Longitude,out double bx,out double by,out double bz);
            AsteriaGroundScatterModel.FromKey(AsteriaGroundScatterModel.KeyAt(bx,by,bz),out int face,out int cx,out int cy);
            long best=-1;double bestDistance=double.MaxValue;
            for(int dx=-40;dx<=40;dx++){
                for(int dy=-40;dy<=40;dy++){
                    int ix=cx+dx,iy=cy+dy;
                    if(ix<0||iy<0||ix>=AsteriaGroundScatterModel.TilesPerFace||iy>=AsteriaGroundScatterModel.TilesPerFace){continue;}
                    double d=dx*dx+dy*dy;
                    if(d>=bestDistance){continue;}
                    long key=AsteriaGroundScatterModel.Key(face,ix,iy);
                    if(model.Ruin(key).Count>0){best=key;bestDistance=d;}
                }
            }
            if(best<0){throw new InvalidOperationException("指定の位置の近く（約 3 km 四方）に遺跡の区画がありません。");}
            AsteriaGroundScatterModel.Center(best,out double ux,out double uy,out double uz);
            double siteLatitude=Math.Asin(Math.Clamp(uz,-1,1)),siteLongitude=Math.Atan2(ux,uy);
            // 指定の方位の反対側へ 25 m 下がって、遺跡の方（指定の方位）を見る
            double heading=shot.Heading*Math.PI/180;
            shot.Latitude=(siteLatitude-25*Math.Cos(heading)/radius)*180/Math.PI;
            shot.Longitude=(siteLongitude-25*Math.Sin(heading)/(radius*Math.Max(Math.Cos(siteLatitude),1e-6)))*180/Math.PI;
            shot.AboveGround=true;
        }

        /// <summary>カメラを動かさずに撮る準備: 基準の天体の半径と、いまの視野角・高さを記録する。</summary>
        private static void PlaceInPlace(Shot shot){
            BodySurface(shot.Body,out _,out _,out _,out double radius);
            shot.Radius=radius;
            Camera camera=FindCamera(out _);
            shot.Fov=camera.fieldOfView;
            shot.Pitch=0;
            shot.Altitude=0;
        }

        private static void Place(Shot shot){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            BodySurface(shot.Body,out double cx,out double cy,out double cz,out double radius);
            shot.Radius=radius;
            if(shot.Label.StartsWith("ruin_",StringComparison.Ordinal)){PlaceBesideNearestRuin(shot,radius);}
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
            double ground=0;
            if(shot.AboveGround&&shot.Body==0){
                AsteriaPlanetSurface planetSurface=UnityEngine.Object.FindAnyObjectByType<AsteriaPlanetSurface>();
                if(planetSurface==null){throw new InvalidOperationException("AsteriaPlanetSurface がありません。");}
                ground=planetSurface.HeightSource.SampleHeightMeters(ux,uy,uz,0);
                shot.Altitude+=ground;
            }
            double r=radius+shot.Altitude;
            pose.LocalPosition=AsteriaMath.Vector(cx+ux*r,cy+uy*r,cz+uz*r);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(forward,up));
            pose.SyncUnityTransform();
            UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>()?.Release();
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
            /// <summary>撮影を頼んだ要求の番号（応答に付けます）。</summary>
            public string RequestId;
        }

        /// <summary>地面の高さ（m）と、そのときの俯角（度）。軌道から地面まで、遠景が画面の下の天体の円盤を見る向きから、地平線を見る向きへ移す。</summary>
        private static readonly (double Height,double Pitch)[] DescentSteps={
            (1e8,90),(1e7,90),(1e6,90),(1e5,80),(2e4,60),(5e3,45),(1e3,35),(300,28),(100,22),(30,18),(10,15),(3,12),(1.7,10)};

        /// <summary>
        /// 遠景から着陸までの連続の撮影（descent:&lt;緯度&gt;:&lt;経度&gt;）。同じ地点の上を、地面からの高さを DescentSteps の順に下げて撮る
        /// （名前は ground_descent_番号_高さ。VO の表現の継ぎ目を、遠景から地面まで 1 つの流れで見る）。
        /// </summary>
        private static string[] DescentShots(string arguments){
            string[] p=arguments.Split(':');
            if(p.Length!=2){throw new ArgumentException("descent:<緯度>:<経度> の形式で指定します: "+arguments);}
            var specs=new string[DescentSteps.Length];
            for(int i=0;i<specs.Length;i++){
                (double height,double pitch)=DescentSteps[i];
                specs[i]=FormattableString.Invariant($"ground_descent_{i:00}_{height:G3}:{p[0]}:{p[1]}:{height:R}:{pitch:R}:0:70");
            }
            return specs;
        }

        /// <summary>
        /// 自由カメラの操作（fly:&lt;前&gt;:&lt;右&gt;:&lt;上&gt;:&lt;秒&gt;[:&lt;方位の変化°&gt;:&lt;仰角の変化°&gt;[:&lt;速さの倍率&gt;]]）。キー入力と同じ経路（AsteriaFreeCamera.Drive）を 1/30 秒刻みで秒数分進める。
        /// 前・右・上は -1〜1。方位・仰角の変化は秒数全体で与える角度（度）。応答は進めたあとの地面からの高さと下限。
        /// </summary>
        private static string Fly(string arguments){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaFreeCamera free=UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>();
            if(free==null||free.Model==null){throw new InvalidOperationException("AsteriaFreeCamera がありません。");}
            string[] p=arguments.Split(':');
            if(p.Length<4||p.Length>7){throw new ArgumentException("fly:<前>:<右>:<上>:<秒>[:<方位°>:<仰角°>[:<倍率>]] の形式で指定します: "+arguments);}
            double[] v=Array.ConvertAll(p,Number);
            double seconds=Math.Clamp(v[3],0,3600);
            int steps=Math.Max(1,(int)Math.Ceiling(seconds*30));
            double dt=seconds/steps;
            double yaw=(p.Length>4?v[4]:0)*Math.PI/180,pitch=(p.Length>5?v[5]:0)*Math.PI/180,boost=p.Length>6?v[6]:1;
            for(int i=0;i<steps;i++){
                var look=new Vector2((float)(yaw/steps),(float)(pitch/steps));
                if(!free.Drive(new Vector3((float)v[1],(float)v[2],(float)v[0]),look,boost,dt)){throw new InvalidOperationException("カメラの位置を求められません。");}
            }
            return FlyStatus(free.Model);
        }

        /// <summary>
        /// 移民船のそばへカメラを置く（ship:&lt;距離 m&gt;:&lt;方位°&gt;:&lt;仰角°&gt;[:&lt;視野角°&gt;]）。船の局所座標（機首 +Z、上 +Y、右 +X）で、方位は +Z から +X へ測る。
        /// 船の中心を見る。置いたあとの撮影は snap:&lt;名前&gt;。
        /// </summary>
        private static string PlaceBesideShip(string arguments){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaColonyShip ship=UnityEngine.Object.FindAnyObjectByType<AsteriaColonyShip>();
            if(ship==null){throw new InvalidOperationException("AsteriaColonyShip がありません。AsteriaShipBaker と build を実行してください。");}
            string[] p=arguments.Split(':');
            if(p.Length<3||p.Length>4){throw new ArgumentException("ship:<距離 m>:<方位°>:<仰角°>[:<視野角°>] の形式で指定します: "+arguments);}
            double distance=Number(p[0]),azimuth=Number(p[1])*Math.PI/180,elevation=Number(p[2])*Math.PI/180;
            Camera camera=FindCamera(out L.Transform pose);
            Transform shipTransform=ship.transform;
            if(!AsteriaMath.TryGetWorldPosition(shipTransform,out L.Position3 shipPosition)){throw new InvalidOperationException("船の位置を求められません。");}
            // 船の局所の向き（Unity の回転）で、船から見たカメラの位置を求める
            var offset=new Vector3((float)(Math.Cos(elevation)*Math.Sin(azimuth)),(float)Math.Sin(elevation),(float)(Math.Cos(elevation)*Math.Cos(azimuth)));
            Vector3 world=shipTransform.rotation*offset;
            double x=world.x*distance,y=world.y*distance,z=world.z*distance;
            AsteriaMath.TryGetWorldPosition(shipTransform.parent,out L.Position3 parentPosition);
            AsteriaMath.TryDifference(shipPosition,parentPosition,out double px,out double py,out double pz);
            pose.LocalPosition=AsteriaMath.Vector(px+x,py+y,pz+z);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(-world,shipTransform.rotation*Vector3.up));
            pose.SyncUnityTransform();
            if(p.Length==4){camera.fieldOfView=(float)Number(p[3]);}
            UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>()?.Release();
            return FormattableString.Invariant($"ship distance={distance:0.#}m level={ship.CurrentLevel} pixels={ship.LastPixels:0.#} triangles={ship.TriangleCount}");
        }

        /// <summary>
        /// リングの詳細の操作（ringdetail:on / off = 詳細の有効・無効、ringdetail:status = 状態、
        /// ringdetail:&lt;距離 m&gt;:&lt;方位°&gt;:&lt;仰角°&gt;[:&lt;視野角°&gt;] = 試験の中央の区画のそばへカメラを置き、区画を見る）。Play 中だけ。
        /// 区画の局所座標は X = 接線、Y = リングの面の法線、Z = 外向き。方位は +Z から +X へ、仰角は面から法線の側へ測る。置いたあとの撮影は snap:&lt;名前&gt;。
        /// </summary>
        private static string RingDetail(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaRingDetail detail=UnityEngine.Object.FindAnyObjectByType<AsteriaRingDetail>();
            if(detail==null){throw new InvalidOperationException("AsteriaRingDetail がありません。build を実行してください。");}
            if(argument=="on"||argument=="off"){detail.DetailEnabled=argument=="on";detail.ResetFrameStatistics();}
            else if(argument=="reset"){detail.ResetFrameStatistics();}
            else if(argument!="status"){
                string[] p=argument.Split(':');
                if(p.Length<3||p.Length>4){throw new ArgumentException("ringdetail:<距離 m>:<方位°>:<仰角°>[:<視野角°>] の形式で指定します: "+argument);}
                double distance=Number(p[0]),azimuth=Number(p[1])*Math.PI/180,elevation=Number(p[2])*Math.PI/180;
                if(!detail.TryGetTileFrame(AsteriaRingDetail.TrialBays.Length/2,out AsteriaRingPiece frame)){throw new InvalidOperationException("リングの詳細の区画がありません。");}
                Camera camera=FindCamera(out L.Transform pose);
                var forward=new Vector3((float)frame.RadialX,(float)frame.RadialY,(float)frame.RadialZ);
                var up=new Vector3((float)frame.NormalX,(float)frame.NormalY,(float)frame.NormalZ);
                Quaternion tile=Quaternion.LookRotation(forward,up);
                var offset=new Vector3((float)(Math.Cos(elevation)*Math.Sin(azimuth)),(float)Math.Sin(elevation),(float)(Math.Cos(elevation)*Math.Cos(azimuth)));
                Vector3 world=tile*offset;
                if(!AsteriaMath.TryGetWorldPosition(detail.transform,out L.Position3 origin)||!AsteriaMath.TryGetWorldPosition(detail.transform.parent,out L.Position3 parentPosition)||
                   !AsteriaMath.TryDifference(origin,parentPosition,out double ox,out double oy,out double oz)){throw new InvalidOperationException("リングの詳細の位置を求められません。");}
                pose.LocalPosition=AsteriaMath.Vector(ox+frame.X+world.x*distance,oy+frame.Y+world.y*distance,oz+frame.Z+world.z*distance);
                pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(-world,tile*Vector3.up));
                pose.SyncUnityTransform();
                if(p.Length==4){camera.fieldOfView=(float)Number(p[3]);}
                UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>()?.Release();
                detail.ResetFrameStatistics();
            }
            return RingDetailStatus(detail);
        }

        /// <summary>都市の詳細の操作（citydetail:on / off = 有効・無効、citydetail:status = 状態）。Play 中だけ。カメラは view: や walkway: で置く（名所の塔のある区画が試験の区画）。</summary>
        private static string CityDetail(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaCity city=UnityEngine.Object.FindAnyObjectByType<AsteriaCity>();
            if(city==null){throw new InvalidOperationException("AsteriaCity がありません。build を実行してください。");}
            if(argument=="on"||argument=="off"){city.DetailEnabled=argument=="on";}
            else if(argument!="status"){
                string[] p=argument.Split(':');
                if(p.Length<3||p.Length>4){throw new ArgumentException("citydetail:on / off / status、または citydetail:<距離 m>:<方位°>:<仰角°>[:<視野角°>] です: "+argument);}
                double distance=Number(p[0]),azimuth=Number(p[1])*Math.PI/180,elevation=Number(p[2])*Math.PI/180;
                if(!city.TryGetDetailFrame(out AsteriaLocalFrame frame)){throw new InvalidOperationException("都市の詳細の区画がありません。");}
                Camera camera=FindCamera(out L.Transform pose);
                // 区画の局所座標（X 東・Y 上・Z 北）。方位は北から東へ、仰角は水平から上へ。区画の中心の地面から 25 m 上の点を見る
                Quaternion tile=frame.Rotation;
                Vector3 up=tile*Vector3.up;
                var offset=new Vector3((float)(Math.Cos(elevation)*Math.Sin(azimuth)),(float)Math.Sin(elevation),(float)(Math.Cos(elevation)*Math.Cos(azimuth)));
                Vector3 world=tile*offset;
                Vector3 target=up*25f;
                if(!AsteriaMath.TryGetWorldPosition(city.transform,out L.Position3 origin)||!AsteriaMath.TryGetWorldPosition(city.transform.parent,out L.Position3 parentPosition)||
                   !AsteriaMath.TryDifference(origin,parentPosition,out double ox,out double oy,out double oz)){throw new InvalidOperationException("都市の位置を求められません。");}
                pose.LocalPosition=AsteriaMath.Vector(ox+frame.X+target.x+world.x*distance,oy+frame.Y+target.y+world.y*distance,oz+frame.Z+target.z+world.z*distance);
                pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(-world,up));
                pose.SyncUnityTransform();
                if(p.Length==4){camera.fieldOfView=(float)Number(p[3]);}
                UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>()?.Release();
            }
            return CityDetailStatus(city);
        }

        /// <summary>キットの外装の操作（kitshell:on / off = 有効・無効、kitshell:status = 状態）。Play 中だけ。カメラは citydetail:<距離>:<方位>:<仰角> で置く（同じ区画）。</summary>
        private static string KitShell(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaCity city=UnityEngine.Object.FindAnyObjectByType<AsteriaCity>();
            if(city==null){throw new InvalidOperationException("AsteriaCity がありません。build を実行してください。");}
            if(argument=="on"||argument=="off"){city.ShellEnabled=argument=="on";}
            else if(argument=="diag"){return KitShellStatus(city)+"\n"+city.ShellDiagnostics();}
            else if(argument!="status"){throw new ArgumentException("kitshell:on / off / status / diag です: "+argument);}
            return KitShellStatus(city);
        }

        /// <summary>キットの instance（リングの中間の段・スパイアの副塔）の操作（kitinstances:on / off = 有効・無効、kitinstances:status = 状態）。Play 中だけ。</summary>
        /// <summary>
        /// 夜の通り（DevelopmentDocs/Plans/AsteriaNightStreet.md）。street:on（名所の塔の Site の原点 O に置いて線光源を有効にする）、street:off、street:status、
        /// street:tier:&lt;auto|0..2&gt;（段の強制）、street:prefetch:on|off（次の段の先読み）、street:descent:&lt;秒&gt;[:up]（昇降台の経路 901.7 m → 1.7 m（up は逆）を自動で動かして毎フレーム記録）、
        /// street:record:&lt;秒&gt;（カメラは動かさず、通りの段・時間を毎フレーム記録。物語の D2 と組み合わせる）。
        /// </summary>
        private static string Street(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaStreet street=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            if(street==null){throw new InvalidOperationException("AsteriaStreet がありません。build で Scene を作り直してください。");}
            if(argument=="on"){street.Show();}
            else if(argument=="off"){street.Hide();}
            else if(argument=="actors:on"){street.ShowActors();}
            else if(argument=="actors:off"){street.HideActors();}
            else if(argument.StartsWith("actors:configure:",StringComparison.Ordinal)){
                string[] facing=argument.Substring("actors:configure:".Length).Split(':');
                if(facing.Length!=2){throw new ArgumentException("street:actors:configure:<androidYawDeg>:<mechYawDeg> です。");}
                street.ConfigureActors(street.ActorAssets,Quaternion.Euler(0,(float)Number(facing[0]),0),Quaternion.Euler(0,(float)Number(facing[1]),0));
            }
            else if(argument.StartsWith("actors:play:",StringComparison.Ordinal)){
                string[] play=argument.Substring("actors:play:".Length).Split(':');
                if(play.Length!=2||!Enum.TryParse(play[1],true,out AsteriaStreetActorMotion motion))throw new ArgumentException("street:actors:play:<actorId>:<Idle|WalkInPlace> です。");
                if(!street.PlayActor(play[0],motion))throw new ArgumentException("actor ID が見つかりません: "+play[0]);
            }
            else if(argument=="tier:auto"){street.ForcedTier=-1;}
            else if(argument.StartsWith("tier:",StringComparison.Ordinal)){street.ForcedTier=Mathf.Clamp((int)Number(argument.Substring(5)),0,AsteriaStreetLayout.TierCount-1);}
            else if(argument=="prefetch:on"||argument=="prefetch:off"){street.Prefetch=argument=="prefetch:on";}
            else if(argument.StartsWith("descent:",StringComparison.Ordinal)){string[] d=argument.Substring(8).Split(':');return AsteriaStreetDescent.StartDescent(street,Number(d[0]),d.Length>1&&d[1]=="up");}
            else if(argument.StartsWith("record:",StringComparison.Ordinal)){return AsteriaStreetDescent.StartRecord(street,Number(argument.Substring(7)));}
            else if(argument=="atmosphere:off"||argument=="atmosphere:on"){AsteriaAtmosphere atmosphere=UnityEngine.Object.FindAnyObjectByType<AsteriaAtmosphere>();if(atmosphere==null){throw new InvalidOperationException("AsteriaAtmosphere がありません。");}atmosphere.enabled=argument=="atmosphere:on";}
            else if(argument=="post:off"||argument=="post:on"){Camera postCamera=FindCamera(out _);postCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>().renderPostProcessing=argument=="post:on";}
            else if(argument.StartsWith("debug:",StringComparison.Ordinal)){AsteriaLineLights.DebugMode=(int)Number(argument.Substring(6));}
            else if(argument=="ssr:on"||argument=="ssr:off"){street.Ssr.Enabled=argument=="ssr:on";}
            else if(argument.StartsWith("ssr:debug:",StringComparison.Ordinal)){street.Ssr.DebugMode=(int)Number(argument.Substring(10));}
            else if(argument.StartsWith("ssr:steps:",StringComparison.Ordinal)){street.Ssr.Steps=Mathf.Clamp((int)Number(argument.Substring(10)),1,256);}
            else if(argument.StartsWith("ssr:distance:",StringComparison.Ordinal)){street.Ssr.MaxDistance=(float)Number(argument.Substring(13));}
            else if(argument.StartsWith("ssr:thickness:",StringComparison.Ordinal)){street.Ssr.Thickness=(float)Number(argument.Substring(14));}
            else if(argument.StartsWith("ssr:tolerance:",StringComparison.Ordinal)){street.Ssr.FloorTolerance=(float)Number(argument.Substring(14));}
            else if(argument=="wet:on"||argument=="wet:off"){street.Ssr.WetVariation=argument=="wet:on";}
            // 線光源の深度の門（DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の深度の門」）: on = 隠れる fragment の線光源を飛ばす（既定）、off = 全部を計算、inverse = 計測専用（見える fragment を飛ばす）
            else if(argument=="gate:on"){street.DepthGate.Mode=AsteriaStreetDepthGate.GateMode.On;}
            else if(argument=="gate:off"){street.DepthGate.Mode=AsteriaStreetDepthGate.GateMode.Off;}
            else if(argument=="gate:inverse"){street.DepthGate.Mode=AsteriaStreetDepthGate.GateMode.Inverse;}
            else if(argument.StartsWith("dump:",StringComparison.Ordinal)){return StreetDump(argument.Substring(5));}
            else if(argument.StartsWith("fov:",StringComparison.Ordinal)){s_StreetFov=Mathf.Clamp((float)Number(argument.Substring(4)),10f,120f);}
            else if(argument=="lights:all"){AsteriaLineLights.Limit=int.MaxValue;}
            else if(argument.StartsWith("lights:",StringComparison.Ordinal)){AsteriaLineLights.Limit=(int)Number(argument.Substring(7));}
            // 区画の一覧（DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の区画の一覧」）: sector:on = 区画の一覧（既定）、sector:all = 全光源を回す検証の参照、長さ（m）と区画あたりの上限
            else if(argument=="sector:on"||argument=="sector:all"){AsteriaLineLights.ReferenceAllLights=argument=="sector:all";}
            else if(argument.StartsWith("sector:length:",StringComparison.Ordinal)){AsteriaLineLights.SectorLength=(float)Number(argument.Substring(14));}
            else if(argument=="sector:cap:auto"){AsteriaLineLights.SectorCapacity=AsteriaLineLightSectors.AutoCapacity;}
            else if(argument.StartsWith("sector:cap:",StringComparison.Ordinal)){AsteriaLineLights.SectorCapacity=(int)Number(argument.Substring(11));}
            // 同じ直線上で続く同じ光源の線分を区画ごとに 1 本へまとめる（既定は on。DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の届く距離と区画のまとめ」）
            else if(argument=="merge:on"||argument=="merge:off"){AsteriaLineLights.MergeCollinear=argument=="merge:on";}
            // 計測用: 種類ごとの線光源の届く距離の上書き（range:<種類>:<m>。0 = 設計の値）。置いているときは片付けるので、次の命令で street:on（光源を作り直す）
            else if(argument.StartsWith("range:",StringComparison.Ordinal)){
                string[] r=argument.Substring(6).Split(':');
                if(r.Length!=2||!AsteriaLineLightRanges.TryParse(r[0],out AsteriaLineLightKind kind)){throw new ArgumentException("range:<guide|dash|edge|pipe|catwalk|mover|structure>:<m> の形式です: "+argument);}
                street.SetKindRange(kind,(float)Number(r[1]));
                if(street.Shown){street.Hide();return "street hidden; run street:on to rebuild with "+street.DescribeRanges();}
            }
            else if(argument.StartsWith("benchlights:",StringComparison.Ordinal)){StartBenchLights((int)Number(argument.Substring(12)));return "benchlights started frames="+argument.Substring(12)+" -> "+BenchPath;}
            else if(argument.StartsWith("bench:",StringComparison.Ordinal)){StartBench((int)Number(argument.Substring(6)));return "bench started frames="+argument.Substring(6)+" -> "+BenchPath;}
            else if(argument.StartsWith("benchab:",StringComparison.Ordinal)){string[] ab=argument.Substring(8).Split(':');StartBenchAb((int)Number(ab[0]),ab.Length>1?(int)Number(ab[1]):0);return "benchab started frames="+ab[0]+" -> "+BenchPath;}
            else if(argument!="status"&&argument!="actors:status"){throw new ArgumentException("street:on|off|status|actors:configure:<androidYawDeg>:<mechYawDeg>|actors:on|off|status|actors:play:<actorId>:<Idle|WalkInPlace>|tier:<auto|0..2>|prefetch:on|off|descent:<秒>[:up]|record:<秒>|ssr:...|wet:on|off|gate:on|off|inverse の形式で指定します: "+argument);}
            if(argument=="actors:status")return street.DescribeActors();
            return FormattableString.Invariant($"street shown={street.Shown} origin=heroTowerSite(0,{street.OriginSiteY:0.####},{street.OriginSiteZ:0.##})m lights={street.LightCount} uploaded={AsteriaLineLights.Uploaded} dropped={AsteriaLineLights.Dropped} residents={Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount} screen={Screen.width}x{Screen.height} fov={(Camera.main!=null?Camera.main.fieldOfView:0f):0.##}\n")+street.Describe()+street.DescribeRanges()+"\n"+AsteriaLineLights.Describe()+"\n"+street.Ssr.Status()+"\n"+street.DepthGate.Status();
        }

        /// <summary>
        /// 通りの局所座標（X = 東、Y = 上、Z = 北）でカメラを置く（streetview:&lt;x&gt;:&lt;y&gt;:&lt;z&gt;:&lt;方位°（北 = 0、東 = 90）&gt;:&lt;俯角°（下向き正）&gt;）。視野角は 60°。
        /// </summary>
        private static string StreetView(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaStreet street=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            if(street==null||!street.Shown){throw new InvalidOperationException("通りが置かれていません（street:on を先に実行してください）。");}
            string[] p=argument.Split(':');
            if(p.Length!=5){throw new ArgumentException("streetview:<x>:<y>:<z>:<方位°>:<俯角°> の形式で指定します: "+argument);}
            var local=new Vector3((float)Number(p[0]),(float)Number(p[1]),(float)Number(p[2]));
            float heading=(float)Number(p[3]),pitch=(float)Number(p[4]);
            Camera camera=FindCamera(out L.Transform pose);
            street.LocalToBody(local,out double x,out double y,out double z);
            pose.LocalPosition=AsteriaMath.Vector(x,y,z);
            // 通りの局所の向き: 方位 = +Z（北）から +X（東）へ、俯角 = 下向きが正
            Quaternion look=street.Rotation*Quaternion.Euler(pitch,heading,0f);
            pose.LocalRotation=AsteriaMath.Rotation(look);
            pose.SyncUnityTransform();
            UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>()?.Release();
            camera.fieldOfView=s_StreetFov;
            return Street("status");
        }

        private static int s_GameViewOriginalIndex=-1;
        /// <summary>
        /// 検証用（street:dump:&lt;名前&gt;）。いまの Game の見え方を、黒背景・ポストエフェクトなしの浮動小数の線形値（RGB の float32、行は下から上、1920x1080）で Logs/Asteria/Shots/&lt;名前&gt;.f32 へ書く。
        /// 8 bit の PNG は 1 を超える発光（導線の帯）が飽和するので、SSR の有無で画素の値が一致するかの比較などはこちらで行う。
        /// </summary>
        private static string StreetDump(string name){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            Camera camera=FindCamera(out _);
            UnityEngine.Object.FindAnyObjectByType<AsteriaShading>()?.SnapAdaptation();
            AsteriaViewScale.ScreenHeightOverride=CaptureHeight;
            float[] rgb;
            try{rgb=RenderLinear(camera);}finally{AsteriaViewScale.ScreenHeightOverride=0;}
            string path=Path.GetFullPath(LogFolder+"/Shots/"+name+".f32");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var bytes=new byte[rgb.Length*sizeof(float)];
            Buffer.BlockCopy(rgb,0,bytes,0,bytes.Length);
            File.WriteAllBytes(path,bytes);
            return FormattableString.Invariant($"dump {CaptureWidth}x{CaptureHeight} float32 rgb -> {path}");
        }

        /// <summary>streetview の垂直の視野角（度。street:fov:&lt;度&gt;。Blender の目標画 cam_street は lens 22 mm = 約 49°）。</summary>
        private static float s_StreetFov=60f;

        /// <summary>
        /// Game View の解像度（gameview:1080p = 1920x1080 の固定、gameview:restore = 元の選択へ、gameview:status）。GPU 時間を 1080p で測るため（CosmicScale の FloatGameView と同じ内部 API をリフレクションで呼ぶ検証専用の操作）。
        /// </summary>
        private static string GameViewSize(string mode){
            System.Reflection.Assembly editor=typeof(EditorWindow).Assembly;
            Type gameViewType=editor.GetType("UnityEditor.GameView",true);
            UnityEngine.Object[] views=Resources.FindObjectsOfTypeAll(gameViewType);
            if(views.Length==0){throw new InvalidOperationException("Game View がありません。");}
            var window=(EditorWindow)views[0];
            const System.Reflection.BindingFlags Any=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
            System.Reflection.PropertyInfo selected=gameViewType.GetProperty("selectedSizeIndex",Any);
            int current=selected!=null?(int)selected.GetValue(window):-1;
            if(mode=="status"){return FormattableString.Invariant($"gameview selectedSizeIndex={current} original={s_GameViewOriginalIndex} screen={Screen.width}x{Screen.height}");}
            int index;
            if(mode=="restore"){
                index=s_GameViewOriginalIndex>=0?s_GameViewOriginalIndex:0;
            }else if(mode=="1080p"){
                Type sizesType=editor.GetType("UnityEditor.GameViewSizes",true);
                object sizes=typeof(ScriptableSingleton<>).MakeGenericType(sizesType).GetProperty("instance").GetValue(null);
                object groupType=sizesType.GetProperty("currentGroupType").GetValue(sizes);
                object group=sizesType.GetMethod("GetGroup").Invoke(sizes,new[]{groupType});
                Type sizeType=editor.GetType("UnityEditor.GameViewSize",true);
                Type kindType=editor.GetType("UnityEditor.GameViewSizeType",true);
                const string Name="Asteria 1080p";
                index=-1;
                int count=(int)group.GetType().GetMethod("GetTotalCount").Invoke(group,null);
                for(int i=0;i<count;i++){
                    object size=group.GetType().GetMethod("GetGameViewSize").Invoke(group,new object[]{i});
                    if((string)sizeType.GetProperty("baseText").GetValue(size)==Name){index=i;break;}
                }
                if(index<0){
                    object created=Activator.CreateInstance(sizeType,Enum.ToObject(kindType,1),1920,1080,Name);
                    group.GetType().GetMethod("AddCustomSize").Invoke(group,new[]{created});
                    index=(int)group.GetType().GetMethod("GetTotalCount").Invoke(group,null)-1;
                }
                if(s_GameViewOriginalIndex<0&&current!=index){s_GameViewOriginalIndex=current;}
            }else{throw new ArgumentException("gameview:1080p|restore|status です: "+mode);}
            gameViewType.GetMethod("SizeSelectionCallback",Any).Invoke(window,new object[]{index,null});
            if(mode=="restore"){s_GameViewOriginalIndex=-1;}
            return FormattableString.Invariant($"gameview size index={index} (was {current}); screen={Screen.width}x{Screen.height} (次のフレームで更新)");
        }

        private static string KitInstances(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaRingDetail ring=UnityEngine.Object.FindAnyObjectByType<AsteriaRingDetail>();
            AsteriaLandmarks landmarks=UnityEngine.Object.FindAnyObjectByType<AsteriaLandmarks>();
            if(ring==null&&landmarks==null){throw new InvalidOperationException("AsteriaRingDetail も AsteriaLandmarks もありません。build を実行してください。");}
            if(argument=="on"||argument=="off"){
                if(ring!=null){ring.KitEnabled=argument=="on";}
                if(landmarks!=null){landmarks.KitSecondaries=argument=="on";}
            }
            else if(argument!="status"){throw new ArgumentException("kitinstances:on / off / status です: "+argument);}
            return KitInstancesStatus();
        }

        private static string KitInstancesStatus(){
            AsteriaRingDetail ring=UnityEngine.Object.FindAnyObjectByType<AsteriaRingDetail>();
            AsteriaLandmarks landmarks=UnityEngine.Object.FindAnyObjectByType<AsteriaLandmarks>();
            string r=ring==null?"ring=none":FormattableString.Invariant($"ring kitAvailable={ring.KitAvailable} kitEnabled={ring.KitEnabled} tier={ring.KitTier} kitShown={ring.KitShownCount} kitTriangles={ring.KitTriangleCount} detailShown={ring.ShownCount} detailTriangles={ring.TriangleCount} pixels={ring.NearestPixels:0.#} (kitEnter={AsteriaRingDetail.KitEnterPixels:0} detailEnter={AsteriaRingDetail.EnterPixels:0})");
            string l=landmarks==null?"landmarks=none":FormattableString.Invariant($"spire-secondaries kitAvailable={landmarks.KitAvailable} useKit={landmarks.KitSecondaries} tier={landmarks.KitTier} kitVertices={landmarks.KitVertexCount} kitTriangles={landmarks.KitTriangleCount}");
            return "kitinstances "+r+" | "+l;
        }

        /// <summary>キットの近景の細部（出っ張り・フィン）の操作（kitnear:on / off = 有効・無効、kitnear:status = 状態）。Play 中だけ。</summary>
        private static string KitNear(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaCity city=UnityEngine.Object.FindAnyObjectByType<AsteriaCity>();
            if(city==null){throw new InvalidOperationException("AsteriaCity がありません。build を実行してください。");}
            if(argument=="on"||argument=="off"){city.NearEnabled=argument=="on";}
            else if(argument!="status"){throw new ArgumentException("kitnear:on / off / status です: "+argument);}
            return KitNearStatus(city);
        }

        private static string KitNearStatus(AsteriaCity city)=>FormattableString.Invariant(
            $"kitnear enabled={city.NearEnabled} shown={city.NearShown} triangles={city.NearTriangles} rebuilds={city.NearRebuilds} maxCallMs={city.NearMaxCallMilliseconds:0.0} (radius={AsteriaCity.NearRadius:0} halfWindow={AsteriaCity.NearHalfWindow:0} rebuild={AsteriaCity.NearRebuildDistance:0}) shellShown={city.ShellShown}");

        private static string KitShellStatus(AsteriaCity city)=>FormattableString.Invariant(
            $"kitshell enabled={city.ShellEnabled} available={city.ShellAvailable} tier={city.ShellTier} tiles={city.ShellTileCount} shown={city.ShellShown} triangles={city.ShellTriangles} lastBuildMs={city.ShellLastBuildMilliseconds:0.0} (enter={AsteriaCity.ShellEnterPixels:0}) baseTiles={city.TileCount}");

        private static string CityDetailStatus(AsteriaCity city)=>FormattableString.Invariant(
            $"citydetail enabled={city.DetailEnabled} shown={city.DetailShown} triangles={city.DetailTriangles} buildMs(last/total/calls)={city.DetailBuildMilliseconds:0.0}/{city.DetailTotalBuildMilliseconds:0.0}/{city.DetailPrepareCalls} pixels={city.DetailPixels:0} (enter={AsteriaCity.DetailEnterPixels:0}) nearGate={city.NearGate} baseTiles={city.TileCount}");

        private static string RingDetailStatus(AsteriaRingDetail detail){
            var f=detail.FrameStatistics();
            return FormattableString.Invariant(
                $"ringdetail enabled={detail.DetailEnabled} tiles={detail.TileCount} shown={detail.ShownCount} triangles={detail.TriangleCount} resident={detail.ResidentBytes}B buildMs={detail.LastBuildMilliseconds:0.0} pixels={detail.NearestPixels:0.#} (enter={AsteriaRingDetail.EnterPixels:0}) frames={f.Count} mean={f.Mean:0.00}ms p95={f.P95:0.00}ms p99={f.P99:0.00}ms max={f.Max:0.00}ms");
        }

        /// <summary>
        /// 語りの操作（narration:&lt;秒&gt; = その物語の時刻から流す、narration:off = 止める、narration:status = 状態）。Play 中だけ。
        /// </summary>
        private static string Narrate(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaNarration narration=UnityEngine.Object.FindAnyObjectByType<AsteriaNarration>();
            if(narration==null){throw new InvalidOperationException("AsteriaNarration がありません。build を実行してください。");}
            if(argument=="off"){narration.Stop();}
            else if(argument!="status"&&!narration.PlayFrom(Number(argument))){throw new InvalidOperationException("声の manifest を読めていません。");}
            return FormattableString.Invariant($"narration playing={narration.Playing} audio={narration.IsAudioPlaying} clock={narration.ClockSeconds:0.##}s lines={narration.LineCount} duration={narration.Duration:0.#}s missingClips={narration.MissingClips} id={narration.CurrentId} subtitle={narration.CurrentSubtitle}");
        }

        /// <summary>
        /// 物語の進行の操作（story:&lt;秒&gt; = その時刻のカメラの姿勢を置く（声は鳴らさない。撮影の確認用）、story:play:&lt;秒&gt; = その時刻から語りと一緒に始める、
        /// story:off = 止める、story:restore = D2 が残した通り・昇降台・主星・歩行を D2 の前へ戻す、story:status = 状態）。Play 中だけ。
        /// </summary>
        private static string Story(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaStoryDirector story=UnityEngine.Object.FindAnyObjectByType<AsteriaStoryDirector>();
            if(story==null){throw new InvalidOperationException("AsteriaStoryDirector がありません。build を実行してください。");}
            if(argument=="off"){story.Stop();}
            else if(argument=="restore"){story.RestoreStage();}
            else if(argument.StartsWith("play:",StringComparison.Ordinal)){
                if(!story.PlayFrom(Number(argument.Substring(5)))){throw new InvalidOperationException("物語を始められません（声の manifest か参照が不足）。");}
            }
            else if(argument.StartsWith("frames:",StringComparison.Ordinal)){StartStoryFrames(Number(argument.Substring(7)));return "story frames started seconds="+argument.Substring(7)+" -> "+StoryFramesPath;}
            else if(argument!="status"){story.ApplyAt(Number(argument));}
            Camera storyCamera=Camera.main;
            AsteriaShading storyShading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
            string pose="";
            if(storyCamera!=null&&storyShading!=null&&AsteriaMath.TryGetWorldPosition(storyCamera.transform,out L.Position3 storyEye)&&AsteriaMath.TryGetWorldPosition(storyShading.transform,out L.Position3 storyCenter)&&AsteriaMath.TryDifference(storyEye,storyCenter,out double qx,out double qy,out double qz)){
                Vector3 f=storyCamera.transform.forward;
                pose=FormattableString.Invariant($" camera=({qx:0},{qy:0},{qz:0}) forward=({f.x:0.####},{f.y:0.####},{f.z:0.####}) fov={storyCamera.fieldOfView:0.###}");
            }
            // 舞台（D2 が残す通り・昇降台・主星）の状態。story:off の後に残る値と、story:restore の後に戻る値を見る
            AsteriaStreet stageStreet=UnityEngine.Object.FindAnyObjectByType<AsteriaStreet>();
            AsteriaLandmarks stageLandmarks=UnityEngine.Object.FindAnyObjectByType<AsteriaLandmarks>();
            AsteriaFreeCamera stageFree=UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>();
            string stage=FormattableString.Invariant($" stage street={(stageStreet!=null&&stageStreet.Shown)} elevator={(stageLandmarks!=null?stageLandmarks.ElevatorHeight:double.NaN):0.##}m top={(stageLandmarks!=null?stageLandmarks.ElevatorTopHeight:double.NaN):0.##}m subsolar=({(storyShading!=null?storyShading.SubsolarPoint.x:float.NaN):0.###},{(storyShading!=null?storyShading.SubsolarPoint.y:float.NaN):0.###}) walking={(stageFree!=null&&stageFree.Walking)}");
            return FormattableString.Invariant($"story active={story.Active} ended={story.Ended} shot={story.CurrentShotName}")+stage+pose;
        }

        private static string FlyStatus(AsteriaFreeCameraModel m){
            double r=Math.Sqrt(m.X*m.X+m.Y*m.Y+m.Z*m.Z);
            string text=FormattableString.Invariant($"fly height={m.HeightAboveGround:0.###}m floor={m.FloorHeight(m.X/r,m.Y/r,m.Z/r):0.###}m speed={m.Speed(m.HeightAboveGround):0.###}m/s yaw={m.Yaw*180/Math.PI:0.#} pitch={m.Pitch*180/Math.PI:0.#}");
            if(m.Walking){text+=FormattableString.Invariant($" walking=True s={m.WalkS:0.####} x={m.WalkX:0.####} heightAboveFloor={m.HeightAboveFloor:0.######}m");}
            return text;
        }

        /// <summary>
        /// 夜の通りの自由歩行（walk:on = 通りの原点 s = 0・x = 0 に北向きで立つ、walk:off = 飛行へ戻る、walk:status、walk:&lt;s&gt;:&lt;x&gt;:&lt;方位°&gt; = 通りの局所 s・x に立つ）。
        /// 入ったあとの移動は fly:（キー入力と同じ AsteriaFreeCamera.Drive の経路。歩行の範囲と障害物の制限を受ける）。Play 中だけ。
        /// </summary>
        private static string Walk(string argument){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            AsteriaFreeCamera free=UnityEngine.Object.FindAnyObjectByType<AsteriaFreeCamera>();
            if(free==null||free.Model==null){throw new InvalidOperationException("AsteriaFreeCamera がありません。");}
            if(argument=="on"){
                if(!free.EnterWalk(0,0,0)){throw new InvalidOperationException("歩行に入れません: "+free.LastWalkRefusal);}
            }
            else if(argument=="off"){free.ExitWalk();}
            else if(argument!="status"){
                string[] p=argument.Split(':');
                if(p.Length!=3){throw new ArgumentException("walk:<s>:<x>:<方位°> の形式で指定します: "+argument);}
                if(!free.EnterWalk(Number(p[0]),Number(p[1]),Number(p[2])*Math.PI/180)){throw new InvalidOperationException("歩行に入れません: "+free.LastWalkRefusal);}
            }
            AsteriaFreeCameraModel m=free.Model;
            return FormattableString.Invariant($"walk walking={m.Walking} scale={free.SpeedScale:0.###} ")+FlyStatus(m);
        }

        // ───────────────────────── 物語のフレーム時間の記録（story:frames:<秒>） ─────────────────────────

        private static string StoryFramesPath=>Path.GetFullPath(Path.Combine(LogFolder,"story-frames.txt"));
        private static double s_StoryFramesUntil;
        private static int s_StoryFramesLast;
        private static StringBuilder s_StoryFramesCsv;
        private static readonly List<double> s_StoryFrameMs=new(),s_StoryCpuMs=new(),s_StoryGpuMs=new();
        private static readonly List<(double Height,double Ms)> s_StoryFrameHeights=new();
        private static int s_StoryFramesMissed;
        private static string s_StoryFramesCsvPath;

        /// <summary>
        /// Play 中の seconds 秒（実時間）の間、フレームごとに物語の時計・目の高さ（通りの床から）・昇降台の高さ・フレーム時間（Time.unscaledDeltaTime）と
        /// FrameTimingManager の CPU・GPU の時間を Logs/Asteria/story-frames-&lt;時刻&gt;.csv に書き、要約（平均・p95・p99・最大・33.3 ms 超の数、高さの帯ごとの最大）を
        /// Logs/Asteria/story-frames.txt に足す。Editor の値は Player の目安（Editor の描画と更新を含む）。
        /// </summary>
        private static void StartStoryFrames(double seconds){
            if(!(seconds>0)||seconds>600){throw new ArgumentException("story:frames の秒は 0〜600 です。");}
            s_StoryFramesUntil=EditorApplication.timeSinceStartup+seconds;
            s_StoryFramesLast=Time.frameCount;
            s_StoryFrameMs.Clear();s_StoryCpuMs.Clear();s_StoryGpuMs.Clear();s_StoryFrameHeights.Clear();s_StoryFramesMissed=0;
            s_StoryFramesCsv=new StringBuilder("frame,clock,shot,eyeAboveFloor,elevator,dtMs,cpuMs,gpuMs\n");
            s_StoryFramesCsvPath=Path.GetFullPath(Path.Combine(LogFolder,"story-frames-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+".csv"));
            EditorApplication.update-=StoryFramesUpdate;EditorApplication.update+=StoryFramesUpdate;
        }

        private static void StoryFramesUpdate(){
            if(!EditorApplication.isPlaying){EditorApplication.update-=StoryFramesUpdate;return;}
            int frame=Time.frameCount;
            if(frame!=s_StoryFramesLast){
                if(frame-s_StoryFramesLast>1){s_StoryFramesMissed+=frame-s_StoryFramesLast-1;}
                s_StoryFramesLast=frame;
                FrameTimingManager.CaptureFrameTimings();
                double cpu=double.NaN,gpu=double.NaN;
                if(FrameTimingManager.GetLatestTimings(1,benchTiming)>0){cpu=benchTiming[0].cpuFrameTime;gpu=benchTiming[0].gpuFrameTime;}
                double dt=Time.unscaledDeltaTime*1000.0;
                AsteriaStoryDirector story=UnityEngine.Object.FindAnyObjectByType<AsteriaStoryDirector>();
                AsteriaNarration narration=UnityEngine.Object.FindAnyObjectByType<AsteriaNarration>();
                AsteriaLandmarks landmarks=UnityEngine.Object.FindAnyObjectByType<AsteriaLandmarks>();
                double eye=double.NaN;
                Camera camera=Camera.main;
                AsteriaShading shading=UnityEngine.Object.FindAnyObjectByType<AsteriaShading>();
                if(camera!=null&&shading!=null&&landmarks!=null&&landmarks.StreetFrame.IsValid&&AsteriaMath.TryGetWorldPosition(camera.transform,out L.Position3 e)&&
                   AsteriaMath.TryGetWorldPosition(shading.PlanetTransform,out L.Position3 c)&&AsteriaMath.TryDifference(e,c,out double ex,out double ey,out double ez)){
                    landmarks.StreetFrame.ToLocal(ex,ey,ez,out _,out eye,out _);
                }
                s_StoryFrameMs.Add(dt);
                if(!double.IsNaN(cpu)){s_StoryCpuMs.Add(cpu);}
                if(!double.IsNaN(gpu)){s_StoryGpuMs.Add(gpu);}
                s_StoryFrameHeights.Add((eye,dt));
                s_StoryFramesCsv.Append(FormattableString.Invariant($"{frame},{(narration!=null?narration.ClockSeconds:double.NaN):0.###},{(story!=null?story.CurrentShotName.Split(' ')[0]:"")},{eye:0.###},{(landmarks!=null?landmarks.ElevatorHeight:double.NaN):0.###},{dt:0.###},{cpu:0.###},{gpu:0.###}\n"));
            }
            if(EditorApplication.timeSinceStartup<s_StoryFramesUntil){return;}
            EditorApplication.update-=StoryFramesUpdate;
            static string Summary(List<double> all){
                if(all.Count==0){return "n=0";}
                var v=new List<double>(all);v.Sort();
                double mean=0;foreach(double x in v){mean+=x;}mean/=v.Count;
                int over=0;foreach(double x in v){if(x>33.3){over++;}}
                return FormattableString.Invariant($"n={v.Count} mean={mean:0.00} p95={v[(int)(v.Count*0.95)]:0.00} p99={v[Math.Min(v.Count-1,(int)(v.Count*0.99))]:0.00} max={v[v.Count-1]:0.00} over33={over}");
            }
            // 高さの帯（通りの床からの目の高さ）ごとのフレーム時間の最大
            double[] bands={0,10,60,120,300,600,1000};
            var bandText=new StringBuilder();
            for(int b=0;b+1<bands.Length;b++){
                double max=0;int n=0;
                foreach((double h,double ms) in s_StoryFrameHeights){if(h>=bands[b]&&h<bands[b+1]){max=Math.Max(max,ms);n++;}}
                bandText.Append(FormattableString.Invariant($" [{bands[b]:0}-{bands[b+1]:0}m n={n} max={max:0.0}]"));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(StoryFramesPath));
            File.WriteAllText(s_StoryFramesCsvPath,s_StoryFramesCsv.ToString());
            File.AppendAllText(StoryFramesPath,FormattableString.Invariant($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} story frames missed={s_StoryFramesMissed} dtMs {Summary(s_StoryFrameMs)} cpuMs {Summary(s_StoryCpuMs)} gpuMs {Summary(s_StoryGpuMs)} bandsMaxDtMs{bandText} screen={Screen.width}x{Screen.height} csv={s_StoryFramesCsvPath}\r\n"));
        }

        private static void BeginShots(string[] specs,bool inPlace=false){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ撮影できます（play を先に実行してください）。");}
            AsteriaViewScale.ScreenHeightOverride=CaptureHeight;
            var job=new Job{Folder=LogFolder+"/Shots/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture),RequestId=s_RequestId};
            foreach(string spec in specs){Shot shot=Shot.Parse(spec);shot.InPlace=inPlace;job.Shots.Enqueue(shot);}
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
                    if(job.Current.InPlace){PlaceInPlace(job.Current);}else{Place(job.Current);}
                    OverrideBudget(job.Current.Body,ShotUpdateBudgetMilliseconds);
                    job.Placed=now;job.LeavesSince=now;job.LastLeaves=-1;job.ReadySince=-1;
                    return;
                }
                // 収束の判定（EarthToMoon と同じ）: 必要な階層に達して作業がない、または葉の数が 5 秒変わらない状態が 2 秒続く。
                AsteriaTerrainDiagnostics d=BodySurface(job.Current.Body,out _,out _,out _,out _);
                // 地形(VG)は選ばれた Cell がすべて描けて、作っている Cell が無い状態が 5 秒続けば収束とみなす。
                if(d.DrawnCells!=job.LastLeaves){job.LastLeaves=d.DrawnCells;job.LeavesSince=now;}
                // カメラを動かさない撮影（snap）で、地表の Cell が 1 つも描かれていない（惑星から遠い。移民船の撮影など）ときは、作る物が無いので落ち着いているとみなす
            bool nothingToWaitFor=job.Current.InPlace&&d.DrawnCells==0&&d.NotReadyCells==0&&d.CellsInFlight==0;
                bool idle=(d.IsSettled||nothingToWaitFor)&&now-job.LeavesSince>=ShotStableSeconds;
                // 峡谷・レイヤードシティ・都市の近景の区画と、中央都市区の粗い計画も作り終えるまで待つ
                AsteriaCanyon canyon=UnityEngine.Object.FindAnyObjectByType<AsteriaCanyon>();
                AsteriaLayeredCity layered=UnityEngine.Object.FindAnyObjectByType<AsteriaLayeredCity>();
                AsteriaCity city=UnityEngine.Object.FindAnyObjectByType<AsteriaCity>();
                AsteriaGroundScatter scatter=UnityEngine.Object.FindAnyObjectByType<AsteriaGroundScatter>();
                bool canyonReady=(scatter==null||scatter.PendingCount==0)&&(canyon==null||canyon.PendingCount==0)&&(layered==null||layered.PendingCount==0)&&(city==null||city.PendingCount==0&&city.RegionProgress>=1);
                bool ready=idle&&canyonReady&&now-job.Placed>=2;
                if(!ready){job.ReadySince=-1;}else if(job.ReadySince<0){job.ReadySince=now;}
                bool expired=now-job.Placed>ShotDeadlineSeconds;
                if(!expired&&(job.ReadySince<0||now-job.ReadySince<2)){return;}
                OverrideBudget(job.Current.Body,null);
                string lod=FormattableString.Invariant($"settled={!expired} waited={now-job.Placed:0}s level={d.DeepestLevel} cells={d.DrawnCells} notReady={d.NotReadyCells}");
                job.Report.AppendLine(Capture(job,job.Current,lod));
                job.Current=null;
            }catch(Exception e){
                s_Job=null;
                AsteriaViewScale.ScreenHeightOverride=0;
                if(EditorApplication.isPlaying&&job.Current!=null){OverrideBudget(job.Current.Body,null);}
                Write("ERROR\n"+job.Report+"\n"+e,job.RequestId);Debug.LogException(e);
            }
        }

        private static void Finish(Job job){
            s_Job=null;
            AsteriaViewScale.ScreenHeightOverride=0;
            string summary=FormattableString.Invariant($"passed={job.Passed} failed={job.Failed} folder={Path.GetFullPath(job.Folder)}");
            File.WriteAllText(job.Folder+"/summary.txt",summary+"\n"+job.Report);
            Write((job.Failed>0?"ERROR\n":"OK\n")+summary+"\n"+job.Report+Status(),job.RequestId);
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

        /// <summary>失敗箇所の明示コマンドだけを実行し、通常testの全体フィルターは維持します。</summary>
        private static void RunSelectedTests(string[] expectedNames){
            var api=ScriptableObject.CreateInstance<TestRunnerApi>();
            api.RegisterCallbacks(new TestCallbacks(api,expectedNames));
            api.Execute(new ExecutionSettings(new Filter{testMode=TestMode.EditMode,
                assemblyNames=new[]{"Omni.Asteria.Tests"},testNames=expectedNames}));
        }

        private sealed class TestCallbacks:ICallbacks{
            private readonly TestRunnerApi m_Api;
            private readonly string[] m_ExpectedNames;
            // テストは非同期に終わり、その間に次の要求が来ることがあるので、頼んだ要求の番号を控えて応答に付ける。
            private readonly string m_RequestId;
            public TestCallbacks(TestRunnerApi api,string[] expectedNames=null){this.m_Api=api;this.m_ExpectedNames=expectedNames;this.m_RequestId=s_RequestId;}
            public void RunStarted(ITestAdaptor testsToRun){}
            public void RunFinished(ITestResultAdaptor result){
                var failures=new StringBuilder();
                var names=new StringBuilder();
                Collect(result,failures,names);
                string summary=FormattableString.Invariant($"passed={result.PassCount}; failed={result.FailCount}; skipped={result.SkipCount}; inconclusive={result.InconclusiveCount}; duration={result.Duration:F1}s");
                Directory.CreateDirectory(LogFolder+"/Tests");
                string xmlPath=Path.GetFullPath(LogFolder+"/Tests/last.xml");
                TestRunnerApi.SaveResultToFile(result,xmlPath);
                if(this.m_ExpectedNames!=null){ValidateSelectedXml(xmlPath,this.m_ExpectedNames,failures,names);}
                string status=result.FailCount>0||result.PassCount==0||failures.Length>0?"ERROR":"OK";
                string body=status+"\n"+summary+"\n"+failures+"\nexecuted:\n"+names;
                File.WriteAllText(LogFolder+"/Tests/last.txt",body);
                Write(body,this.m_RequestId);
                this.m_Api.UnregisterCallbacks(this);
                UnityEngine.Object.DestroyImmediate(this.m_Api);
            }
            // 最終XMLに実在するleafの完全修飾名と件数を照合します。0件やSkipを成功扱いしません。
            private static void ValidateSelectedXml(string path,string[] expectedNames,StringBuilder failures,StringBuilder names){
                try{
                    var document=new System.Xml.XmlDocument();document.Load(path);
                    System.Xml.XmlNodeList cases=document.SelectNodes("//test-case");
                    var remaining=new HashSet<string>(expectedNames,StringComparer.Ordinal);
                    names.AppendLine("selected XML cases="+cases.Count+"; expected="+expectedNames.Length);
                    if(cases.Count==0||cases.Count!=expectedNames.Length){failures.AppendLine("FAIL selected XML case count mismatch");}
                    foreach(System.Xml.XmlNode entry in cases){
                        string fullName=entry.Attributes?["fullname"]?.Value;
                        string outcome=entry.Attributes?["result"]?.Value;
                        names.AppendLine("XML "+outcome+" "+fullName);
                        if(fullName==null||!remaining.Remove(fullName)||outcome!="Passed"){
                            failures.AppendLine("FAIL selected XML unexpected, duplicate, or non-passing case: "+fullName);
                        }
                    }
                    foreach(string missing in remaining){failures.AppendLine("FAIL selected XML missing case: "+missing);}
                }catch(Exception exception){failures.AppendLine("FAIL selected XML validation: "+exception.Message);}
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
