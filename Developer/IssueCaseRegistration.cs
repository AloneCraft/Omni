using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Omni.Developer.PackageArchiveChecks;

namespace Omni.Developer;

internal static class IssueCaseRegistration
{
    private const string Scene = "MinimalReproduction.unity";

    internal static int Run(string project, string[] args, TextWriter? log)
    {
        if (args.Length == 0) throw new ArgumentException("Supply a reviewed issue report folder.");
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
        {
            string key = args[i];
            if (key is not ("--issue" or "--fixed-converter" or "--fixed-rule" or "--catalog") ||
                ++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Unknown or incomplete option: " + key);
            options[key] = args[i];
        }
        string RequiredOption(string name) => options.TryGetValue(name, out string? value)
            ? value : throw new ArgumentException("Missing " + name);
        string id = RequiredOption("--issue");
        if (!Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,62}\z")) throw new InvalidDataException("Invalid issue ID");
        string report = Path.GetFullPath(args[0]);
        string catalog = Path.GetFullPath(options.GetValueOrDefault("--catalog", Path.Combine(project, "Tools/SampleProjectAcceptance/IssueCases")));
        string path = Register(report, catalog, id, RequiredOption("--fixed-converter"), RequiredOption("--fixed-rule"));
        Console.WriteLine(path);
        log?.WriteLine(path);
        return 0;
    }

    private static string Register(string report, string catalog, string id, string converter, string rule)
    {
        JsonObject manifest = Read(report, "manifest.json");
        if (ReadNumber(manifest, "level") is not (3 or 4) || Text(manifest["reproduction"]) != "Reproduced")
            throw new InvalidDataException("Only verified Level 3 cases can be registered");
        string reproduction = Path.Combine(report, "reproduction");
        const string ValidationFile = "validation.json";
        byte[] validationBytes = File.ReadAllBytes(Path.Combine(reproduction, ValidationFile));
        JsonObject validation = Parse(validationBytes)?.AsObject() ??
            throw new InvalidDataException("Missing JSON input: " + ValidationFile);
        if (ReadNumber(validation, "schema") != 1 || Text(validation["status"]) != "Reproduced")
            throw new InvalidDataException("Unexpected independent validation status");
        double first = ReadNumber(validation, "first"), repeat = ReadNumber(validation, "repeat"),
            control = ReadNumber(validation, "withoutTargets"), contribution = ReadNumber(validation, "targetContribution"),
            threshold = ReadNumber(validation, "threshold");
        if (new[] { first, repeat, control, contribution, threshold }.Any(number => !double.IsFinite(number) || number < 0 || number > 255))
            throw new InvalidDataException("Invalid pixel measurements");
        if (threshold <= 0 || contribution <= 1 || control >= threshold)
            throw new InvalidDataException("Missing target or negative control");
        if (Math.Min(first, repeat) < threshold) throw new InvalidDataException("Original defect did not recur twice");
        JsonObject roi = validation["roi"]?.AsObject() ?? throw new InvalidDataException("Invalid region");
        int x = ReadInt(roi, "x"), y = ReadInt(roi, "y"), roiWidth = ReadInt(roi, "width"), roiHeight = ReadInt(roi, "height");
        if (x < 0 || y < 0 || roiWidth <= 0 || roiHeight <= 0) throw new InvalidDataException("Invalid region");
        int width = ReadInt(validation, "width"), height = ReadInt(validation, "height");
        if (width is < 1 or > 1920 || height is < 1 or > 1920 || x > width - roiWidth || y > height - roiHeight)
            throw new InvalidDataException("Region outside capture resolution");
        if (Text(validation["pipelineProfile"]) != "DefaultUrp/1")
            throw new InvalidDataException("The reported renderer configuration is required for replay");
        double original = ReadNumber(validation, "originalImageMean");
        if (!double.IsFinite(original) || original < threshold || original > 255)
            throw new InvalidDataException("Original capture does not exhibit the registered symptom");

        byte[] scene = File.ReadAllBytes(Path.Combine(reproduction, Scene));
        string hash = Convert.ToHexStringLower(SHA256.HashData(scene));
        if (Text(validation["sceneSha256"]) != hash) throw new InvalidDataException("Scene differs from validated scene");
        JsonObject environment = Read(report, "environment.json");
        var record = new
        {
            id, sceneSha256 = hash, affectedUrp = Required(environment, "urp"), affectedOmni = Required(environment, "omni"),
            affectedOmniBuild = Required(environment, "omniBuild"), fixedConverter = converter, fixedRule = rule,
            roi = new[] { x, y, roiWidth, roiHeight }, threshold = validation["threshold"],
            resolution = new[] { width, height }, expected = "Fixed", graphicsApi = Required(validation, "graphicsApi"),
            colorSpace = Required(validation, "colorSpace"), pipelineProfile = Required(validation, "pipelineProfile")
        };
        Directory.CreateDirectory(catalog);
        string destination = Path.Combine(catalog, id);
        if (Path.Exists(destination)) throw new IOException("The issue ID is already registered: " + destination);
        string staging = Path.Combine(catalog, "." + id + "." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            File.WriteAllBytes(Path.Combine(staging, Scene), scene);
            File.Copy(Path.Combine(reproduction, Scene + ".meta"), Path.Combine(staging, Scene + ".meta"));
            File.WriteAllBytes(Path.Combine(staging, ValidationFile), validationBytes);
            File.WriteAllText(Path.Combine(staging, "case.json"), JsonSerializer.Serialize(record, new JsonSerializerOptions
            {
                WriteIndented = true, NewLine = Environment.NewLine, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
            Directory.Move(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                foreach (string file in Directory.EnumerateFiles(staging)) File.Delete(file);
                Directory.Delete(staging);
            }
        }
        return destination;
    }

    private static JsonObject Read(string directory, string filename) =>
        Parse(File.ReadAllBytes(Path.Combine(directory, filename)))?.AsObject() ??
        throw new InvalidDataException("Missing JSON input: " + filename);

    private static JsonNode Required(JsonObject data, string name) =>
        data[name] ?? throw new InvalidDataException("Missing issue record field: " + name);

    private static double ReadNumber(JsonObject data, string key) =>
        data[key] is JsonValue value && value.TryGetValue<double>(out double number) ? number : double.NaN;

    private static int ReadInt(JsonObject data, string key) =>
        data[key] is JsonValue value && value.TryGetValue<int>(out int number) ? number : -1;
}
