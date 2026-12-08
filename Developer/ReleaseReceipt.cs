using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Omni.Developer;

internal static class ReleaseReceipt
{
    private static readonly string[] SourcePaths = ["Assets/Omni/Core", "Assets/Omni/Samples/QuickStart",
        "Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs", "Packaging/packages.json"];
    private const string Attestation = ".attestation.p7m";
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static int Run(string project, string[] args, TextWriter? log)
    {
        if (TryReadMakeOptions(args, out string archive, out string manifest, out string output))
        {
            if (Path.Exists(output)) throw new IOException("Receipt already exists: " + output);
            JsonObject receipt = Make(project, archive, manifest);
            using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(stream, receipt, new JsonSerializerOptions(Json) { WriteIndented = true });
            Print(new JsonObject(new[] { "packageSha256", "commit", "signed", "sourceClean" }
                .Select(key => KeyValuePair.Create(key, receipt[key]?.DeepClone()))), log);
            return 0;
        }
        if (args.Length is 3 or 4 && args[0] == "verify")
        {
            string[] inputs = args.Skip(1).Where(value => value != "--release").ToArray();
            if (inputs.Length == 2 && inputs.All(value => !value.StartsWith("--", StringComparison.Ordinal)))
            {
                var problems = Verify(ReadObject(inputs[0]), inputs[1], args.Length == 4);
                Print(new { ok = problems.Count == 0, problems }, log);
                return problems.Count == 0 ? 0 : 1;
            }
        }
        throw new ArgumentException("release receipt make <archive.tgz> --manifest <export.json> --output <receipt.json>\n" +
            "release receipt verify <receipt.json> <archive.tgz> [--release]");
    }

    private static bool TryReadMakeOptions(string[] args, out string archive, out string manifest, out string output)
    {
        archive = manifest = output = "";
        if (args.Length == 0 || args[0] != "make") return false;
        for (int index = 1; index < args.Length; index++)
        {
            string token = args[index];
            string[] option = token.Split('=', 2);
            if (option[0] is "--manifest" or "--output")
            {
                string value = option.Length == 2 ? option[1] : ++index < args.Length ? args[index] : "";
                if (value.Length == 0 || value.StartsWith("--", StringComparison.Ordinal)) return false;
                if (option[0] == "--manifest") manifest = value;
                else output = value;
            }
            else if (archive.Length == 0 && !token.StartsWith('-')) archive = token;
            else return false;
        }
        return archive.Length != 0 && manifest.Length != 0 && output.Length != 0;
    }

    private static JsonObject Make(string project, string path, string manifest)
    {
        byte[] manifestBytes = File.ReadAllBytes(manifest);
        JsonObject exported = Parse(Encoding.UTF8.GetString(manifestBytes).TrimStart('\uFEFF'));
        using FileStream archive = File.OpenRead(path);
        string digest = Hash(archive);
        if (Text(exported, "packageSha256") != digest) throw new InvalidDataException("Export manifest does not describe this archive");
        bool signed = Flag(exported, "signed");
        var (package, problem) = Inspect(archive, signed);
        if (problem != null) throw new InvalidDataException(problem);
        string[] dirty = Git(project, ["status", "--porcelain", "--", .. SourcePaths]).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r')).ToArray();
        var receipt = new JsonObject
        {
            ["receiptVersion"] = 1, ["archive"] = Path.GetFileName(path), ["packageSha256"] = digest, ["bytes"] = archive.Length,
            ["version"] = package["version"]?.DeepClone(), ["packageRevision"] = (package["repository"] as JsonObject)?["revision"]?.DeepClone(),
            ["signed"] = signed, ["signingOrganizationId"] = exported["signingOrganizationId"]?.DeepClone(),
            ["unsignedPackageSha256"] = exported["unsignedPackageSha256"]?.DeepClone(), ["unityVersion"] = exported["unityVersion"]?.DeepClone(),
            ["commit"] = Git(project, ["rev-parse", "HEAD"]).Trim(), ["sourcePaths"] = JsonSerializer.SerializeToNode(SourcePaths),
            ["sourceClean"] = dirty.Length == 0, ["dirtySources"] = JsonSerializer.SerializeToNode(dirty.Take(50)),
            ["manifestSha256"] = Convert.ToHexStringLower(SHA256.HashData(manifestBytes))
        };
        return receipt;
    }

    private static List<string> Verify(JsonObject receipt, string path, bool release)
    {
        using FileStream archive = File.OpenRead(path);
        var problems = new List<string>();
        if (Hash(archive) != Text(receipt, "packageSha256")) problems.Add("Archive SHA-256 differs from the receipt");
        if (!release) return problems;
        if (!Flag(receipt, "signed")) problems.Add("Archive is not signed");
        if (!Flag(receipt, "sourceClean")) problems.Add("Core sources had uncommitted changes at export");
        string? revision = Text(receipt, "packageRevision");
        if (string.IsNullOrEmpty(revision) || revision != Text(receipt, "commit"))
            problems.Add("package.json revision does not match the recorded commit");
        try
        {
            var (package, problem) = Inspect(archive, checkAttestation: true);
            if (problem != null) problems.Add(problem);
            string? embedded = package["repository"] is JsonObject repository ? Text(repository, "revision") : null;
            if (string.IsNullOrEmpty(embedded) || embedded != revision)
                problems.Add("Archive package.json revision does not match the receipt");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
        {
            problems.Add("Cannot read archive package.json: " + error.Message);
        }
        return problems;
    }

    private static (JsonObject Package, string? Problem) Inspect(FileStream archive, bool checkAttestation)
    {
        archive.Position = 0;
        using var gzip = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true);
        using var tar = new TarReader(gzip);
        JsonObject? package = null;
        int signatures = 0;
        string? problem = null;
        while (tar.GetNextEntry() is { } entry)
        {
            bool regular = entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile;
            if (entry.Name == "package/package.json")
            {
                if (!regular || entry.DataStream == null) throw new InvalidDataException("Archive package.json is not a regular file");
                using var reader = new StreamReader(entry.DataStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
                package = Parse(reader.ReadToEnd());
            }
            if (!checkAttestation || entry.Name.Split('/')[^1] != Attestation) continue;
            signatures++;
            string name = entry.Name.StartsWith("./", StringComparison.Ordinal) ? entry.Name[2..] : entry.Name;
            if (name != Attestation && name != "package/" + Attestation) problem = $"Archive {Attestation} is outside the package root";
            else if (!regular || entry.Length == 0) problem = $"Archive {Attestation} must be a nonempty regular file";
        }
        if (checkAttestation && signatures != 1) problem = $"Archive must contain exactly one {Attestation} (found {signatures})";
        return (package ?? throw new InvalidDataException("Archive package.json is missing"), problem);
    }

    private static string Git(string project, string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = project, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Git を起動できません。");
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException($"git {arguments[0]} failed ({process.ExitCode}).");
        return output.Trim();
    }

    private static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
    private static bool Flag(JsonObject value, string key) => value[key] is JsonValue node && node.TryGetValue<bool>(out bool flag) && flag;
    private static string? Text(JsonObject value, string key) => value[key] is JsonValue node && node.TryGetValue<string>(out string? text) ? text : null;
    private static JsonObject ReadObject(string path) => Parse(File.ReadAllText(path));
    private static JsonObject Parse(string text) => JsonNode.Parse(text)?.AsObject() ?? throw new InvalidDataException("JSON object missing");
    private static void Print<T>(T value, TextWriter? log)
    {
        string output = JsonSerializer.Serialize(value, Json);
        Console.WriteLine(output);
        log?.WriteLine(output);
    }
}
