using System.Diagnostics;
using System.Text;

namespace Omni.Developer;

/// <summary>Unity と端末で開発コマンドの引数・結果・ログの扱いを共有します。</summary>
internal static class Program
{
    private const string Usage = """
        Omni Developer
        urp generate [--unity <適用先の完全版>] [--editor-root <dir>] [--package-root <dir>] [--low-memory] [--reuse-variant <dir> --reuse-sha256 <SHA-256>]
        urp plan [--candidate <dir>] [--replace] [--editor-root <dir>]
        urp apply [--candidate <dir>] [--replace] [--editor-root <dir>]
        acceptance <OmniRelease|UnityUpgrade> --config <json> --run-id <id> --sha256 <hash> [--preflight|--full|--qualify-converter]
        acceptance summarize <run-folder>
        acceptance catalog <sync|verify|self-test|record manifest.json|compact-1216>
        acceptance manual-matrix [<run-id>] [--plan-only]
        acceptance register-issue <report> --issue <id> --fixed-converter <build> --fixed-rule <rule> [--catalog <dir>]
        recording validate <standard/recording.json> <radial/recording.json>
        release check [--tag vX.Y.Z]
        release receipt make <archive.tgz> --manifest <export.json> --output <receipt.json>
        release receipt verify <receipt.json> <archive.tgz> [--release]
        release validate-demo-sample --core <core.tgz> --sample <sample.tgz> --version <version>
        release build <all|core|timeline|samples|experimental> [--version <version>|--tag <tag>] [--out <dir>] [--epoch <seconds>] [--moon-packs <dir>]
        release build <demo|demo-unitypackage> [--version <version>|--tag <tag>] [--out <dir>] [--core-tgz <file>] [--experimental-tgz <file>] [--moon-packs <dir>]
        release build demo-samples [--version <version>|--tag <tag>] [--out <dir>] --core-tgz <file> --core-sha256 <hash>
        release manifest [--version <version>|--tag <tag>] [--root <dir>] [--out <dir>] --archive <file> [--archive <file> ...]
        materials gaia [ping|count|fetch] [星雲名...] [--out <folder>]
        materials nebula-stars <guides-folder> [--gaia <folder>] [--report <json>]
        release notes [--tag vX.Y.Z] [--root <dir>] [--dist <dir>] [--repo owner/name] [--out <file>] [--unity-validation <result>]
        release prepare-validation <core|packages|demo> --out <新規フォルダー> [--dist <dir>] [--version <version>|--tag <tag>] [--urp-template <tgz>] [--unity <完全版> --urp <完全版>]
        manager-evidence snapshot <isolated-project> <snapshot.json>
        manager-evidence assemble <observations.json> <manager-ui.json>
        manager-evidence select-logarithmic <fixtures.json> <case> <editor-pid> <native-input.json>
        depth-h2 <出力フォルダー> [D09の結果フォルダー]
        depth-webp <matched または旧 convdecal> <出力フォルダー> <撮影名>
        depth-webp-index <出力.html> [--verify-sources] <6方式の出力フォルダー> [追加フォルダー...]
        depth-gpu-lag <gpu-lag.csv>
        depth-timing <出力.csv> <timing.csv> [追加の timing.csv ...]
        coordinate-updates <出力.csv> <Unity試験.xml> [追加の試験.xml ...]
        world-cache-timing <出力.csv> <Unity試験.xml> [追加の試験.xml ...]
        gpu-slot-motion <D32Lab> <新規出力先> <試行名> ...
        cpu-resident-transfers <D32Lab> <新規出力先> <試行名> ...
        gpu-gap-replay <D32Lab> <新規出力先> <CPU試行> <GPU試行>
        job-gap-replay <D32Lab> <新規出力先> <CPU試行> <Job試行>
        cpu-relative-study <D32Lab> <新規出力先> <試行名> ...
        cpu-relative-workers <D32Lab> <新規出力先> <試行名> ...
        cpu-relative-order <D32Lab> <新規出力先> <試行名> ...
        gpu-slot-study <D32Lab> <新規出力先> <位相CPU> <位相同期> <位相範囲> <CPU1> <同期> <範囲1> <範囲2> <CPU2>
        coordinate-study <試行一覧.csv> <D32Lab> <新しい出力フォルダー>
        depth-timing <出力.csv> <timing.csv> --visibility-log <同じ測定の Unity ログ>
        depth-anchor-overlay
        depth-anchor-check <出力先> <現行の測定フォルダー> <現行ログ> <試作の測定フォルダー> <試作ログ>
        depth-linear-study <出力先>
        depth-stage-study <出力先>
        depth-knot-study <出力先>
        depth-knot-overlay
        depth-knot-gpu <計測フォルダー>
        depth-knot-summary <比較結果フォルダー> [--legacy <通常の計時フォルダー> <BRGの計時フォルダー>]
        depth-knot-compare <出力先> <基準位相> <候補位相> <基準計時> <候補計時>
        depth-knot-repeat <出力先> <基準1> <候補1> <候補2> <基準2>
        depth-effects <出力フォルダー> <従来/phase-scan.csv> <H2補正前/phase-scan.csv> <H2補正後/phase-scan.csv> [追加の3記録 ...]
        depth-phase <出力フォルダー> <phase-scan.csv> [追加の phase-scan.csv ...]
        depth-phase-grid <距離m> <標準Near> <標準Far> <H2Near> <H2Far> <log2ViewScale> [8|16]
        depth-reach <出力フォルダー> <distance.csv> [追加の distance.csv ...]
        depth-motion <出力フォルダー> <motion-summary.csv> [追加の motion-summary.csv ...]
        depth-chart <出力フォルダー> [scan.csv または phase-scan.csv ...]
        depth-chart-overlay <新規出力フォルダー> <scan.csv・phase-scan.csv・distance.csv・motion-summary.csv ...>
        depth-zero-range <新規出力フォルダー> <scan.csv または phase-scan.csv ...>
        depth-check-page <板間隔のLargeWorldProduct> <距離探索のLargeWorldProduct> <二枚板のHTML>
        depth-export-page-samples <板間隔のLargeWorldProduct> <距離探索のLargeWorldProduct> <二枚板のHTML> <新規JSON>
        depth-rescore <出力フォルダー> <scan.csv> [追加の scan.csv ...]
        depth-webgpu <WebProbe の Build/WebGPU> <新規証跡フォルダー>
        depth-webgpu-brg <WebLarge の BRG ビルド> <新規証跡フォルダー>
        depth-webgpu-brg-time <WebLarge の BRG 計時ビルド> <新規証跡フォルダー> [--passes]
        depth-webgpu-time <WebLarge> <新規証跡フォルダー>
        depth-webgpu-time-report <probe.log> <出力フォルダー>
        depth-webgpu-phase <WebLarge の probe.log> <standard|standard24|standard16|d16|d24|d32>
        depth-webgpu-reach <WebLarge の probe.log> <standard|h2>
        depth-webgpu-reach-chart <出力先> <標準の probe.log> <H2 の probe.log> [H2 BRG の probe.log]
        depth-webgpu-images <WebLarge の probe.log> <出力フォルダー>
        depth-study <出力フォルダー> [D09の結果フォルダー]
        depth-plates <D10の結果フォルダー>
        depth-wide <出力フォルダー> <Rendererの結果> <BRGの結果>
        depth-compare <集計済みD10> <標準D09> <追加D09>
        depth-fixture prepare <新規プロジェクトフォルダー> [--revision <Git のリビジョン>]
        acceptance prepare-inspection <版別サンプルフォルダー> <シーン台帳.csv> <新規の出力フォルダー>
        acceptance inject-inspection <サンプル名> <シーン台帳.csv> <既存のUnityプロジェクト>
        acceptance export-inspection <版別サンプルフォルダー> <シーン台帳.csv> <新規の配布フォルダー>
        tools inventory --scope <リポジトリからの相対フォルダー> [--scope <dir>] [--observe-processes]
        acceptance apply-outline-sample-fix <隔離したサンプルプロジェクト>
        urp recover --project <Unity プロジェクト> [--plan-only]
        各コマンドに --log <path> を指定すると実行ログを保存します。
        """;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0 || args is ["--help"] or ["help"])
        {
            Console.WriteLine(Usage);
            return 0;
        }

        try
        {
            var arguments = args.ToList();
            string? log = TakeLogPath(arguments);
            using var receipt = log == null ? null : new StreamWriter(
                new FileStream(log, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
            { AutoFlush = true };
            try
            {
                int result;
                if (arguments is ["depth-webgpu", var webBuild, var webEvidence])
                    result = H2WebBrowser.Run(webBuild, webEvidence);
                else if (arguments is ["depth-webgpu-brg", var brgBuild, var brgEvidence])
                    result = H2WebBrowser.Run(brgBuild,brgEvidence,brg:true);
                else if (arguments is ["depth-webgpu-brg-time", var brgTimedBuild, var brgTimedEvidence, .. var options] && options is [] or ["--passes"])
                    result = H2WebBrowser.Run(brgTimedBuild,brgTimedEvidence,timing:true,brg:true,passes:options.Count!=0);
                else if (arguments is ["depth-webgpu-time", var timedBuild, var timedEvidence])
                    result = H2WebBrowser.Run(timedBuild,timedEvidence,true);
                else if (arguments is ["depth-webgpu-time-report", var timeLog, var timeOutput])
                {
                    WebCameraTiming.Write(timeLog,timeOutput);
                    result=0;
                }
                else if (arguments is ["depth-webgpu-reach-chart", var webReachOutput, var standardLog, var h2Log, .. var extraReach] && extraReach.Count<=1)
                {
                    DepthReachReport.WriteWeb(webReachOutput,standardLog,h2Log,extraReach.SingleOrDefault());
                    result=0;
                }
                else if (arguments is ["depth-webgpu-reach", var reachLog, var reachGroup])
                {
                    var reachText=File.ReadAllText(reachLog);
                    result=H2WebBrowser.Verify(reachText) && H2WebBrowser.VerifyLargeWorld(reachText) &&
                        H2WebBrowser.VerifyReach(reachText,reachGroup) ? 0 : 1;
                }
                else if (arguments is ["depth-webgpu-phase", var phaseLog, var phaseMode])
                {
                    var phaseText=File.ReadAllText(phaseLog);
                    result=H2WebBrowser.Verify(phaseText) && H2WebBrowser.VerifyLargeWorld(phaseText) &&
                        H2WebBrowser.VerifyPhase(phaseText,phaseMode) ? 0 : 1;
                }
                else if (arguments is ["depth-webgpu-images", var webLog, var webImages])
                {
                    DepthWebp.WebLargeWorld(File.ReadAllText(webLog),webImages);
                    result=0;
                }
                else if (arguments is ["depth-effects",var effectsOutput,_,_,_, ..])
                {
                    DepthPhaseReport.Write(effectsOutput,arguments.Skip(2),compare:true);
                    result=0;
                }
                else if (arguments is ["depth-phase-grid",_,_,_,_,_,_] or ["depth-phase-grid",_,_,_,_,_,_,"8" or "16"])
                {
                    double ReadValue(int i) => double.Parse(arguments[i], System.Globalization.CultureInfo.InvariantCulture);
                    int bins=arguments.Count==8?(int)ReadValue(7):0;
                    Console.WriteLine(bins==0?Omni.Verification.DepthPhaseGrid.Header:Omni.Verification.DepthPhaseGrid.PieceHeader);
                    foreach (var mode in Omni.Verification.DepthPhaseGrid.Modes)
                    {
                        bool standard = mode.StartsWith("standard", StringComparison.Ordinal);
                        var grid = new Omni.Verification.DepthPhaseGrid(mode, ReadValue(1),
                            ReadValue(standard ? 2 : 4), ReadValue(standard ? 3 : 5), standard ? 0 : ReadValue(6),bins);
                        Console.WriteLine(Omni.Verification.DepthPhaseGrid.Parse(grid.Record()).Record());
                    }
                    result = 0;
                }
                else if (arguments is ["depth-phase",var phaseOutput,_, ..])
                {
                    DepthPhaseReport.Write(phaseOutput, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-reach",var reachOutput,_, ..])
                {
                    DepthReachReport.Write(reachOutput, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-motion",var motionOutput,_, ..])
                {
                    DepthMotionReport.Write(motionOutput, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-export-page-samples",var scanRoot,var reachRoot,var currentPage,var samplesFile])
                {
                    DepthTheoryChart.VerifyPlatePage(scanRoot, reachRoot, currentPage, samplesFile);
                    result=0;
                }
                else if (arguments is ["depth-check-page",var evidenceRoot,var reachEvidenceRoot,var platePage])
                {
                    DepthTheoryChart.VerifyPlatePage(evidenceRoot, reachEvidenceRoot, platePage);
                    result=0;
                }
                else if (arguments is ["depth-chart",var chart, ..])
                {
                    DepthTheoryChart.Write(chart, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-chart-overlay",var overlay,_, ..])
                {
                    DepthTheoryChart.WriteOverlays(overlay, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-zero-range",var zeroRange,_, ..])
                {
                    DepthTheoryChart.WriteZeroRange(zeroRange, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-rescore",var scores,_, ..])
                {
                    DepthRescore.Write(scores, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-gpu-lag",var lagFile])
                {
                    DepthTiming.Latency(lagFile);
                    result=0;
                }
                else if (arguments is ["depth-knot-repeat",var repeatedRoot,var firstA,var firstB,var nextB,var nextA])
                {
                    DepthKnotComparison.Repeat(repeatedRoot,firstA,firstB,nextB,nextA);
                    result=0;
                }
                else if (arguments is ["depth-knot-compare",var comparisonRoot,var phaseA,var phaseD,var timeA,var timeD])
                {
                    DepthKnotComparison.Write(comparisonRoot,phaseA,phaseD,timeA,timeD);
                    result=0;
                }
                else if (arguments is ["depth-knot-summary",var knotReports])
                {
                    DepthKnotComparison.Summary(knotReports);
                    result=0;
                }
                else if (arguments is ["depth-knot-summary",var joinedRoot,"--legacy",var legacyRenderer,var legacyBrg])
                {
                    DepthKnotComparison.Summary(joinedRoot,legacyRenderer,legacyBrg);
                    result=0;
                }
                else if (arguments is ["depth-knot-gpu",var gpuStudyRoot])
                {
                    DepthKnotGpuReport.Write(gpuStudyRoot);
                    result=0;
                }
                else if (arguments is ["depth-knot-overlay"])
                {
                    DepthKnotOverlay.Generate();
                    result=0;
                }
                else if (arguments is ["depth-knot-study",var knotOutput])
                {
                    DepthKnotStudy.Write(knotOutput);
                    result=0;
                }
                else if (arguments is ["depth-stage-study",var stageOutput])
                {
                    DepthStageStudy.Write(stageOutput);
                    result=0;
                }
                else if (arguments is ["depth-linear-study",var linearOutput])
                {
                    DepthLinearStudy.Write(linearOutput);
                    result=0;
                }
                else if (arguments is ["depth-anchor-check",var anchorOut,var anchorBase,var baseLog,var anchorTrial,var trialLog])
                {
                    DepthAnchorProbe.CheckReplay(anchorOut,anchorBase,baseLog,anchorTrial,trialLog);
                    result=0;
                }
                else if (arguments is ["coordinate-study",var runList,var labRoot,var coordinateFolder])
                {
                    CoordinateStudy.Write(runList,labRoot,coordinateFolder);
                    result=0;
                }
                else if (arguments is ["cpu-relative-study",var cpuLab,var cpuFolder,_, ..])
                {
                    GpuSlotStudyReport.CpuStudy(cpuLab,cpuFolder,arguments.Skip(3).ToArray());
                    result=0;
                }
                else if (arguments is ["job-gap-replay",var jobLab,var jobFolder,var jobCpu,var jobTrial])
                {
                    GpuSlotStudyReport.GapReplay(jobLab,jobFolder,jobCpu,jobTrial,true);
                    result=0;
                }
                else if (arguments is ["gpu-gap-replay",var gapLab,var gapFolder,var gapCpu,var gapGpu])
                {
                    GpuSlotStudyReport.GapReplay(gapLab,gapFolder,gapCpu,gapGpu);
                    result=0;
                }
                else if (arguments is ["cpu-relative-order",var orderLab,var orderFolder,_, ..])
                {
                    RelativeWorkerReport.WriteResidentOrder(orderLab,orderFolder,arguments.Skip(3).ToArray());
                    result=0;
                }
                else if (arguments is ["cpu-relative-workers",var workerLab,var workerFolder,_, ..])
                {
                    RelativeWorkerReport.Write(workerLab,workerFolder,arguments.Skip(3).ToArray());
                    result=0;
                }
                else if (arguments is ["cpu-resident-transfers",var residentLab,var residentFolder,_, ..])
                {
                    GpuSlotStudyReport.ResidentTransfers(residentLab,residentFolder,arguments.Skip(3).ToArray());
                    result=0;
                }
                else if (arguments is ["gpu-slot-motion",var motionLab,var motionFolder,_, ..])
                {
                    GpuSlotStudyReport.Motion(motionLab,motionFolder,arguments.Skip(3).ToArray());
                    result=0;
                }
                else if (arguments is ["gpu-slot-study",var slotLab,var slotReport, ..])
                {
                    GpuSlotStudyReport.Write(slotLab,slotReport,arguments.Skip(3).ToArray());
                    result=0;
                }
                else if (arguments is ["world-cache-timing",var cacheReport,_, ..])
                {
                    WorldCacheTiming.Write(cacheReport,arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["coordinate-updates",var coordinateReport,_, ..])
                {
                    CoordinateUpdateReport.Write(coordinateReport, arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-anchor-overlay"])
                {
                    DepthAnchorProbe.Generate();
                    result=0;
                }
                else if (arguments is ["depth-timing",var visibilityReport,var timingInput,"--visibility-log",var visibilityLog])
                {
                    DepthTiming.Write(visibilityReport,[timingInput],visibilityLog);
                    result=0;
                }
                else if (arguments is ["depth-timing",var timingReport,_, ..])
                {
                    DepthTiming.Write(timingReport,arguments.Skip(2));
                    result=0;
                }
                else if (arguments is ["depth-webp-index",var indexFile,_, ..])
                {
                    bool verifySources=arguments[2]=="--verify-sources";
                    DepthWebp.WriteIndex(indexFile,arguments.Skip(verifySources?3:2),verifySources);
                    result=0;
                }
                else if (arguments is ["depth-webp",var captureRoot,var webpRoot,var captureName])
                {
                    DepthWebp.Run(captureRoot,webpRoot,captureName);
                    result=0;
                }
                else if (arguments is ["depth-h2",var h2Folder, ..] && arguments.Count<=3)
                {
                    System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
                    DistributionStudy.CommonH2(h2Folder,arguments.ElementAtOrDefault(2));
                    result=0;
                }
                else if (arguments is ["depth-study", var studyFolder, ..] && arguments.Count<=3)
                    result = DepthStudy.Run(studyFolder, arguments.ElementAtOrDefault(2));
                else if (arguments is ["depth-compare", var bench, var baseline, var secants])
                {
                    System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
                    DistributionStudy.Compare(bench,baseline,secants);
                    result=0;
                }
                else if (arguments is ["depth-wide",var dest,var meshRun,var brgRun])
                {
                    System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
                    DistributionStudy.WidePhase(dest,meshRun,brgRun);
                    result=0;
                }
                else if (arguments is ["depth-plates", var plateFolder])
                {
                    System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
                    DistributionStudy.Benchmark(plateFolder);
                    result=0;
                }
                else if (arguments is ["recording", "validate", var standard, var radial])
                    result = RecordingValidation.Run(standard, radial, receipt);
                else if (arguments is ["urp", "recover", ..])
                    result = UrpProfileRecovery.Run(arguments.Skip(2).ToArray(), receipt);
                else
                {
                    string project = FindProject(requireUnity: arguments.FirstOrDefault() != "release");
                    int? nativeResult = arguments switch
                    {
                        ["urp", "plan" or "apply", ..] => UrpDistribution.Run(project, arguments[1], arguments.Skip(2), receipt),
                        ["urp", "generate", ..] => UrpManufacture.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["urp-worker", var run] => UrpManufacture.Worker(project, run),
                        ["release", "check", ..] => ReleaseCheck.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["release", "notes", ..] => ReleaseNotes.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["release", "receipt", ..] => ReleaseReceipt.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["release", "validate-demo-sample", ..] => DemoSampleValidation.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["release", "build", ..] => CompanionPackageBuild.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["release", "manifest", ..] => ReleaseManifest.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["materials", "gaia", ..] => GaiaFetch.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["materials", "nebula-stars", ..] => NebulaStars.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["release", "prepare-validation", ..] => PackageValidationProject.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["manager-evidence", "snapshot", var isolated, var output] => ManagerEvidence.Snapshot(isolated, output),
                        ["manager-evidence", "assemble", var observations, var output] =>
                            ManagerEvidence.Assemble(project, observations, output),
                        ["manager-evidence", "select-logarithmic", var fixtures, var managerCase, var pid, var output] =>
                            ManagerEvidenceInput.SelectLogarithmic(fixtures, managerCase, pid, output),
                        ["depth-fixture", "prepare", ..] => DepthFixture.Prepare(project, arguments.Skip(2).ToArray(), receipt),
                        ["acceptance", "prepare-inspection", var corpus, var ledger, var output] =>
                            SampleInspection.Prepare(project, corpus, ledger, output),
                        ["acceptance", "inject-inspection", var sample, var ledger, var destination] =>
                            SampleInspection.Inject(project, sample, ledger, destination),
                        ["acceptance", "export-inspection", var corpus, var ledger, var output] =>
                            SampleInspection.Export(project, corpus, ledger, output),
                        ["tools", "inventory", ..] => VerificationToolInventory.Run(project, arguments.Skip(2).ToArray(), receipt),
                        ["acceptance", "apply-outline-sample-fix", var sample] => OutlineSampleFix.Run(sample, receipt),
                        ["acceptance", "summarize", var folder] => AcceptanceSummary.Run(folder, receipt),
                        ["acceptance", "catalog", ..] => VisualCatalog.Run(project, arguments.Skip(2).ToArray()),
                        ["acceptance", "manual-matrix", ..] => ManualAcceptance.Run(project, arguments.Skip(2).ToArray()),
                        ["acceptance", "register-issue", ..] => IssueCaseRegistration.Run(project, arguments.Skip(2).ToArray(), receipt),
                        _ => null
                    };
                    if (nativeResult.HasValue)
                        result = nativeResult.Value;
                    else
                    {
                        var command = Resolve(arguments);
                        result = await RunPython(project, command.Script, command.Arguments, receipt);
                    }
                }
                receipt?.WriteLine($"Exit code: {result}");
                return result;
            }
            catch (Exception error) when (IsCommandError(error))
            {
                receipt?.WriteLine(error.Message);
                receipt?.WriteLine("Exit code: 2");
                throw;
            }
        }
        catch (Exception error) when (IsCommandError(error))
        {
            Console.Error.WriteLine(error.Message);
            return 2;
        }
    }

    private static bool IsCommandError(Exception error) => error is IOException or InvalidDataException
        or UnauthorizedAccessException or InvalidOperationException or ArgumentException
        or System.Text.Json.JsonException or System.ComponentModel.Win32Exception;

    private static (string Script, string[] Arguments) Resolve(List<string> args)
    {
        if (args.Count >= 2 && args[0] == "acceptance" && args[1] is "OmniRelease" or "UnityUpgrade")
        {
            if (args.Any(option => option.StartsWith("--direct", StringComparison.Ordinal) ||
                option.StartsWith("--worker", StringComparison.Ordinal)))
                throw new ArgumentException("受入は隔離ハーネスを通してください。");
            return ("accept.py", args.Skip(1).ToArray());
        }
        throw new ArgumentException(Usage);
    }

    private static string? TakeLogPath(List<string> args)
    {
        int index = args.IndexOf("--log");
        if (index < 0)
            return null;
        if (index + 1 == args.Count || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException("--log に出力ファイルを指定してください。");
        string path = Path.GetFullPath(args[index + 1]);
        args.RemoveRange(index, 2);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private static string FindProject(bool requireUnity)
    {
        for (DirectoryInfo? root = new(Environment.CurrentDirectory); root != null; root = root.Parent)
        {
            string marker = requireUnity ? "ProjectSettings/ProjectVersion.txt" : "Packaging/packages.json";
            if (File.Exists(Path.Combine(root.FullName, marker)) &&
                File.Exists(Path.Combine(root.FullName, "Developer", "Omni.Developer.Cli.csproj")))
                return root.FullName;
        }
        throw new InvalidOperationException("Omni の開発プロジェクト内で実行してください。");
    }

    private static async Task<int> RunPython(string project, string script, string[] arguments, StreamWriter? receipt)
    {
        string? python = Environment.GetEnvironmentVariable("OMNI_URP_PYTHON");
        if (string.IsNullOrWhiteSpace(python))
            python = OperatingSystem.IsWindows()
                ? (File.Exists(@"C:\Python314\python.exe") ? @"C:\Python314\python.exe" : "python.exe")
                : "python3";

        // 既存の正規ハーネスが隔離・排他・取消を担う。引数はシェルを経由させない。
        var start = new ProcessStartInfo(python)
        {
            WorkingDirectory = project,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        start.ArgumentList.Add("-B");
        start.ArgumentList.Add(Path.Combine(project, "Tools", "SampleProjectAcceptance", script));
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("開発コマンドを起動できませんでした。");
        var logLock = new object();
        async Task Relay(StreamReader reader, TextWriter writer)
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                lock (logLock)
                {
                    writer.WriteLine(line);
                    receipt?.WriteLine(line);
                }
            }
        }
        await Task.WhenAll(Relay(process.StandardOutput, Console.Out),
            Relay(process.StandardError, Console.Error), process.WaitForExitAsync());
        return process.ExitCode;
    }
}
