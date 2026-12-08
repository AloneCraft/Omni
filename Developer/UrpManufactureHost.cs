using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Omni.Developer.UrpLayers;

namespace Omni.Developer;

internal sealed class UrpManufactureHost
{
    private readonly string project, run, bgo, state, mailbox, guard, python;
    internal string WorkRoot { get; }

    internal UrpManufactureHost(string project, string run)
    {
        this.project = project;
        this.run = run;
        bgo = HostPath("OMNI_URP_BGO", @"F:\OmniAcceptanceHost\AcceptedBackgroundOps\BackgroundOps.exe");
        state = HostPath("BGO_STATE", @"F:\CodexBackgroundOps");
        guard = HostPath("OMNI_URP_MEMORY_GUARD", @"G:\AI\Skills\MachineMemoryGuard\MemoryGuard.py");
        string? configuredPython = Environment.GetEnvironmentVariable("OMNI_URP_PYTHON");
        python = string.IsNullOrWhiteSpace(configuredPython)
            ? (File.Exists(@"C:\Python314\python.exe") ? @"C:\Python314\python.exe" : "python.exe")
            : configuredPython;
        string? configured = Environment.GetEnvironmentVariable("OMNI_URP_BGO_MAILBOX");
        string settings = Path.Combine(project, "UserSettings", "OmniUrpQualification.json");
        if (string.IsNullOrWhiteSpace(configured) && File.Exists(settings))
            configured = Text(Read(settings), "mailbox");
        Require(!string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured), "登録済みの隔離実行受付フォルダーを指定してください。");
        mailbox = RecordingValidation.ResolvePath(configured!);
        Require(!RecordingValidation.PathComparer.Equals(mailbox, state), "共有状態と別の登録済み受付フォルダーを指定してください。");
        // Some Package Manager extraction paths still use the Windows 260-character limit.
        string temp = HostPath("OMNI_URP_TEMP", @"D:\CodexTemp");
        WorkRoot = Path.Combine(temp, "urp-" + Path.GetFileName(run)[..12]);
    }

    private static string HostPath(string variable, string fallback)
    {
        string? configured = Environment.GetEnvironmentVariable(variable);
        return RecordingValidation.ResolvePath(string.IsNullOrWhiteSpace(configured) ? fallback : configured);
    }
    internal static JsonObject Read(string path) => Parse(File.ReadAllText(path));
    private static JsonObject Parse(string text) => JsonNode.Parse(text.TrimStart('\uFEFF'))?.AsObject()
        ?? throw new InvalidDataException("JSON オブジェクトがありません。");

    internal JsonObject BrokerStatus()
    {
        var response = Tool(bgo, ["status", "--mailbox", mailbox]);
        var status = Parse(response.Output);
        Require(response.ExitCode == 0 && Flag(status, "ok") && Flag(status, "registryHealthy"),
            $"隔離実行サービスの受付先を確認できません。{mailbox}\n{status["error"]}");
        Require(status["isolatedRenderProtocol"]?.GetValue<int>() == 1,
            "隔離実行サービスの描画用アダプターが利用できません。Unity は起動していません。");
        return status;
    }

    internal string WorkerJob()
    {
        string operation = "omni-accept-" + Path.GetFileName(run);
        JsonObject[] matches = BrokerStatus()["tasks"]!.AsArray().OfType<JsonObject>()
            .Where(task => (string?)task["operation"] == operation && (string?)task["status"] == "Running" &&
                task["childPid"]?.GetValue<int>() == Environment.ProcessId).ToArray();
        Require(matches.Length == 1, "隔離サービスで現在のワーカーを一意に確認できません。");
        JsonObject worker = matches[0];
        int gpuLeases = worker["resources"]!.AsArray().OfType<JsonObject>().Count(resource =>
            Text(resource, "id").EndsWith("/GPU:PRIMARY", StringComparison.OrdinalIgnoreCase) &&
            Text(resource, "mode").Equals("X", StringComparison.OrdinalIgnoreCase));
        int workLeases = worker["resources"]!.AsArray().OfType<JsonObject>().Count(resource =>
            Text(resource, "id").EndsWith("/build-dir:" + WorkRoot, StringComparison.OrdinalIgnoreCase) &&
            Text(resource, "mode").Equals("X", StringComparison.OrdinalIgnoreCase));
        int sourceLeases = worker["resources"]!.AsArray().OfType<JsonObject>().Count(resource =>
            Text(resource, "id").EndsWith("/workspace:" + project, StringComparison.OrdinalIgnoreCase) &&
            Text(resource, "mode").Equals("S", StringComparison.OrdinalIgnoreCase));
        Require(Text(worker, "method") == "isolated-desktop" && Flag(worker, "isolationGuardHeld") && gpuLeases == 1 && workLeases == 1 && sourceLeases == 1,
            "隔離デスクトップ、専用 GPU、作業フォルダー、読み取り元の利用権を確認できません。");
        string job = Text(worker, "jobName");
        Require(Regex.IsMatch(job, @"\AGlobal\\BgoJob-[a-fA-F0-9]{32}\z"), "隔離ジョブの識別名が無効です。");
        return job;
    }

    internal int RunWorker()
    {
        _ = BrokerStatus();
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Developer CLI を再起動できません。");
        string[] command = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [typeof(UrpManufactureHost).Assembly.Location, "urp-worker", run] : ["urp-worker", run];
        var resources = new[]
        {
            new { id = "workspace:" + project, mode = "S" }, new { id = "build-dir:" + run, mode = "X" },
            new { id = "build-dir:" + WorkRoot, mode = "X" },
            new { id = "cpu:heavy", mode = "X" }, new { id = "gpu:primary", mode = "X" }
        };
        string spec = Path.Combine(run, "broker-spec.json");
        File.WriteAllBytes(spec, JsonBytes(new
        {
            policyVersion = "1", agent = "omni-acceptance", application = "Omni Developer",
            operation = "omni-accept-" + Path.GetFileName(run), classification = "C", method = "isolated-desktop",
            requiresUserInput = false, mayActivateWindow = true, memoryPressureCancel = true,
            executable, arguments = command, workingDirectory = project, resources, waitTimeoutSeconds = 43200, runTimeoutSeconds = 43200
        }));
        var process = Tool(bgo, ["run", "--spec", spec, "--mailbox", mailbox]);
        var reply = Parse(process.Output);
        JsonNode? task = reply["task"];
        int? workerExit = (int?)task?["exitCode"];
        string[] fields = ["id", "status", "reason", "submittedAt", "startedAt", "endedAt", "artifactDirectory"];
        var record = new JsonObject
        {
            ["exitCode"] = process.ExitCode, ["workerExitCode"] = workerExit, ["error"] = reply["error"]?.DeepClone(),
            ["task"] = new JsonObject(fields.Select(name => KeyValuePair.Create(name, task?[name]?.DeepClone())))
        };
        File.WriteAllBytes(Path.Combine(run, "broker-result.json"), JsonBytes(record));
        Require(File.Exists(Path.Combine(run, "generation.json")),
            $"同梱候補の生成が完了しませんでした。{reply["error"]} {task?["reason"]}\n{run}");
        return process.ExitCode == 1 && workerExit == 2 ? 2 : process.ExitCode;
    }

    internal sealed class MemoryLease : IDisposable
    {
        private readonly UrpManufactureHost host;
        private readonly string token;
        private readonly CancellationTokenSource stop = new();
        private readonly Task refresh;
        private Exception? failure;

        internal MemoryLease(UrpManufactureHost host)
        {
            this.host = host;
            token = Text(host.Guard("--activity-start"), "token");
            refresh = Task.Run(async () =>
            {
                try
                {
                    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
                    while (await timer.WaitForNextTickAsync(stop.Token))
                        Require(Flag(host.Guard("--activity-refresh", token), "refreshed"), "MemoryGuard の作業登録を更新できません。");
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                catch (Exception error) { Volatile.Write(ref failure, error); }
            });
        }

        internal void Check()
        {
            if (Volatile.Read(ref failure) is { } error)
                throw new InvalidOperationException("MemoryGuard の作業登録を維持できませんでした。", error);
            JsonObject status = host.Guard("--status");
            double used = status["currentUsedPercent"]?.GetValue<double>() ?? 100;
            Require(double.IsFinite(used) && used >= 0 && used < 80 && Flag(status, "healthy") &&
                status["lastStatus"] is JsonObject last && Flag(last, "codingActive"),
                "MemoryGuard must be healthy and codingActive with memory below 80%");
        }

        public void Dispose()
        {
            stop.Cancel();
            try
            {
                refresh.GetAwaiter().GetResult();
                _ = host.Guard("--activity-end", token);
            }
            finally { stop.Dispose(); }
        }
    }

    private JsonObject Guard(params string[] args)
    {
        var result = Tool(python, ["-B", guard, .. args]);
        Require(result.ExitCode == 0, "MemoryGuard: " + result.Error.Trim());
        return Parse(result.Output);
    }

    private static bool Flag(JsonObject obj, string key) => obj[key]?.GetValue<bool>() == true;

    internal (int ExitCode, string Output, string Error) Tool(string executable, IEnumerable<string> args)
    {
        var start = StartInfo(executable, args, project, run);
        start.Environment["BGO_STATE"] = state;
        start.Environment["BGO_TRANSPORT"] = "file";
        start.Environment.Remove("BGO_MAILBOX");
        using var process = Process.Start(start) ?? throw new IOException("起動できません: " + executable);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
    }

    internal static ProcessStartInfo StartInfo(string executable, IEnumerable<string> args, string cwd, string temp)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["TEMP"] = temp;
        start.Environment["TMP"] = temp;
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (string argument in args) start.ArgumentList.Add(argument);
        return start;
    }
}
