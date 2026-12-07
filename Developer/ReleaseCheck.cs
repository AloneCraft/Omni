using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static partial class ReleaseCheck
{
    internal static int Run(string project, string[] args, TextWriter? receipt)
    {
        string? tag = args switch
        {
            [] => GetEnvironmentTag(),
            ["--tag", var value] => value,
            [var combined] when combined.StartsWith("--tag=", StringComparison.Ordinal) => combined[6..],
            _ => throw new ArgumentException("release check [--tag vX.Y.Z]")
        };
        try
        {
            string summary = Check(project, tag);
            Console.WriteLine(summary);
            receipt?.WriteLine(summary);
            return 0;
        }
        catch (InvalidDataException error)
        {
            string message = "ERROR: " + error.Message;
            Console.Error.WriteLine(message);
            receipt?.WriteLine(message);
            return 1;
        }
    }

    private static string Check(string project, string? tag)
    {
        string version = ParseTag(tag);
        string unity = ReadUnityVersion(project);
        using var configFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(project, "Packaging", "packages.json")));
        JsonElement config = configFile.RootElement;
        string? minimum = ReadMinimumUnity(config);
        if (VersionKey(minimum, "packages.json minimumUnity").CompareTo(VersionKey(unity, "ProjectVersion.txt")) > 0)
            throw new InvalidDataException($"packages.json minimumUnity {minimum} is newer than ProjectVersion.txt {unity}.");
        foreach (string key in new[] { "core", "samples" })
        {
            string package = config.GetProperty(key).GetProperty("name").GetString() ?? "";
            if (!PackageName().IsMatch(package))
                throw new InvalidDataException($"Invalid package name in packages.json: {package}");
        }
        bool preview = version.Contains('-');
        string? section = ReadChangelog(project, version);
        if (!preview && section == null)
            throw new InvalidDataException($"CHANGELOG.md has no \"## [{version}]\" section for this release.");
        string prerelease = preview ? "true" : "false";
        string? output = Environment.GetEnvironmentVariable("GITHUB_OUTPUT");
        if (!string.IsNullOrEmpty(output))
            File.AppendAllText(output, $"version={version}\nunity={unity}\nprerelease={prerelease}\n", new UTF8Encoding(false));
        string hasChangelog = string.IsNullOrEmpty(section) ? "no" : "yes";
        return $"tag={tag} version={version} unity={unity} minimumUnity={minimum} prerelease={prerelease} changelog={hasChangelog}";
    }

    internal static string ParseTag(string? tag)
    {
        if (string.IsNullOrEmpty(tag))
            throw new InvalidDataException("The Git tag is empty. Pass --tag vX.Y.Z or set GITHUB_REF_NAME.");
        string name = tag.StartsWith("refs/tags/", StringComparison.Ordinal) ? tag[10..] : tag;
        if (!name.StartsWith('v'))
            throw new InvalidDataException($"Tag \"{name}\" does not start with \"v\".");
        string version = name[1..];
        if (!SemanticVersion().IsMatch(version))
            throw new InvalidDataException($"Tag \"{name}\" is not a semantic version (vMAJOR.MINOR.PATCH[-prerelease]).");
        return version;
    }

    internal static string ReadUnityVersion(string project)
    {
        string versionPath = Path.Combine(project, "ProjectSettings", "ProjectVersion.txt");
        if (!File.Exists(versionPath))
            throw new InvalidDataException("ProjectSettings/ProjectVersion.txt was not found.");
        Match editor = ProjectVersion().Match(File.ReadAllText(versionPath));
        if (!editor.Success)
            throw new InvalidDataException("m_EditorVersion was not found in ProjectVersion.txt.");
        return editor.Groups[1].Value;
    }

    internal static string? ReadMinimumUnity(JsonElement config)
    {
        if (!config.TryGetProperty("minimumUnity", out var minimumSetting))
            throw new InvalidDataException("packages.json has no \"minimumUnity\" (the oldest Unity the packages support, e.g. \"6000.6.0f1\").");
        return minimumSetting.ValueKind == JsonValueKind.String ? minimumSetting.GetString() : null;
    }

    internal static string? ReadChangelog(string project, string version)
    {
        string changelog = Path.Combine(project, "CHANGELOG.md");
        Match? section = File.Exists(changelog)
            ? Regex.Match(File.ReadAllText(changelog).ReplaceLineEndings("\n"), $@"^##\s*\[?v?{Regex.Escape(version)}\]?[^\n]*\n(.*?)(?=^##\s|\z)",
                RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant)
            : null;
        return section?.Success == true ? section.Groups[1].Value.Trim() : null;
    }

    private static (BigInteger Major, BigInteger Minor, BigInteger Patch, int Stage, BigInteger Revision) VersionKey(
        string? version, string location)
    {
        Match match = UnityVersion().Match(version ?? "");
        if (!match.Success)
            throw new InvalidDataException($"Unexpected Unity version format in {location}: '{version}'");
        int stage = "abfp".IndexOf(match.Groups[4].Value[0]);
        if (stage < 0) throw new InvalidDataException($"Cannot compare Unity version: {version}");
        BigInteger Number(int index) => BigInteger.Parse(match.Groups[index].Value, CultureInfo.InvariantCulture);
        return (Number(1), Number(2), Number(3), stage, Number(5));
    }

    internal static string? GetEnvironmentTag()
    {
        string? tag = Environment.GetEnvironmentVariable("GITHUB_REF_NAME");
        return string.IsNullOrEmpty(tag) ? Environment.GetEnvironmentVariable("OMNI_TAG") : tag;
    }

    [GeneratedRegex(@"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SemanticVersion();
    [GeneratedRegex(@"m_EditorVersion:\s*(\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectVersion();
    [GeneratedRegex(@"\A([0-9]+)\.([0-9]+)\.([0-9]+)([a-z])([0-9]+)\z", RegexOptions.CultureInvariant)]
    internal static partial Regex UnityVersion();
    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]*(\.[a-z0-9][a-z0-9-]*)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex PackageName();
}
