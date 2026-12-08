using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Omni.Developer;

internal static class ReleaseManifest
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true, NewLine = "\n"
    };

    internal static int Run(string project, string[] arguments, TextWriter? log)
    {
        string root = project, output = "dist";
        string? tag = ReleaseCheck.GetEnvironmentTag();
        var archives = new List<string>();
        for (int i = 0; i < arguments.Length; i++)
        {
            string option = arguments[i];
            if (option is not ("--root" or "--out" or "--version" or "--tag" or "--archive"))
                throw new ArgumentException($"Unknown release manifest option: {option}");
            if (++i == arguments.Length || arguments[i].Length == 0 || arguments[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Missing value for {option}");
            string value = arguments[i];
            switch (option)
            {
                case "--root": root = Path.GetFullPath(value); break;
                case "--out": output = value; break;
                case "--version": tag = "v" + value; break;
                case "--tag": tag = value; break;
                case "--archive": archives.Add(value); break;
            }
        }
        if (archives.Count == 0) throw new ArgumentException("Supply at least one --archive for the release manifest.");

        string version = ReleaseCheck.ParseTag(tag);
        string unity = ReleaseCheck.ReadUnityVersion(root);
        if (!ReleaseCheck.UnityVersion().IsMatch(unity))
            throw new InvalidDataException($"Unexpected Unity version format in ProjectVersion.txt: '{unity}'");
        var filenames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<Archive>();
        foreach (string archive in archives)
        {
            string filename = Path.GetFileName(archive);
            if (string.IsNullOrEmpty(filename) || filename.IndexOfAny(['\r', '\n']) >= 0 || !filenames.Add(filename))
                throw new InvalidDataException($"Duplicate or invalid release archive filename: {filename}");
            using var input = File.OpenRead(archive);
            files.Add(new Archive(filename, input.Length, Convert.ToHexStringLower(SHA256.HashData(input))));
        }

        string manifest = JsonSerializer.Serialize(new { version, unity, files }, Json) + "\n";
        string sums = string.Concat(files.Select(file => $"{file.sha256}  {file.name}\n"));
        Directory.CreateDirectory(output);
        string manifestPath = Path.GetFullPath(Path.Combine(output, "release-manifest.json"));
        string sumsPath = Path.GetFullPath(Path.Combine(output, "SHA256SUMS.txt"));
        string pendingManifest = manifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string pendingSums = sumsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pendingManifest, manifest);
            File.WriteAllText(pendingSums, sums);
            File.Move(pendingSums, sumsPath, overwrite: true);
            File.Move(pendingManifest, manifestPath, overwrite: true);
        }
        finally
        {
            File.Delete(pendingManifest);
            File.Delete(pendingSums);
        }
        Console.WriteLine(manifestPath);
        log?.WriteLine(manifestPath);
        return 0;
    }

    private sealed record Archive(string name, long bytes, string sha256);
}
