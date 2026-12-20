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
                if (arguments is ["recording", "validate", var standard, var radial])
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
