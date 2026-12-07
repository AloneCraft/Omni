using System.Text;
using System.Text.Json;
using static Omni.Developer.ReleaseCheck;

namespace Omni.Developer;

internal static class ReleaseNotes
{
    internal static int Run(string defaultProject, string[] args, TextWriter? receipt)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string[] option = args[i].Split('=', 2);
            if (option[0] is not ("--tag" or "--root" or "--dist" or "--repo" or "--out" or "--unity-validation") ||
                (option.Length == 1 && (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))))
                throw new ArgumentException("Invalid release notes option: " + args[i]);
            options[option[0]] = option.Length == 2 ? option[1] : args[++i];
        }
        try
        {
            string project = options.GetValueOrDefault("--root", defaultProject);
            string tag = options.GetValueOrDefault("--tag") ?? GetEnvironmentTag() ?? "";
            string version = ParseTag(tag);
            using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(project, "Packaging", "packages.json")));
            JsonElement package = config.RootElement;
            string? repository = options.GetValueOrDefault("--repo") ?? Environment.GetEnvironmentVariable("GITHUB_REPOSITORY");
            if (string.IsNullOrEmpty(repository)) repository = package.GetProperty("repository").GetString();
            if (string.IsNullOrEmpty(repository))
                throw new InvalidDataException("The repository (owner/name) is unknown.");
            string unity = ReadUnityVersion(project);
            string? minimum = ReadMinimumUnity(package);
            if (!UnityVersion().IsMatch(unity) || minimum == null || !UnityVersion().IsMatch(minimum))
                throw new InvalidDataException("Unexpected Unity version format in release inputs.");
            string dist = options.GetValueOrDefault("--dist", "dist");
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(dist, "release-manifest.json")));
            string changes = ReadChangelog(project, version) is { Length: > 0 } section ? section : "See the commit history for this release.";
            string Name(string group) => package.GetProperty(group).GetProperty("name").GetString()!;
            var lines = new List<string>
            {
                $"# Omni v{version}", "", "## Changes", "", changes, "", "## Packages", "",
                "| File | What it is |", "| --- | --- |",
                $"| `Omni-{version}.tgz` | **Omni Core** (`{Name("core")}`). Install this with the Unity Package Manager. |",
                $"| `Omni.Experimental-{version}.tgz` | **Omni Experimental** (`{Name("experimental")}`). **Not formally supported.** Experimental building blocks and demos that show the logarithmic rendering; APIs may change. Requires Omni Core {version}. |",
                $"| `Omni.Timeline-{version}.tgz` | Optional high-precision tracks and clips for Unity Timeline. Requires matching Omni Core. |",
                $"| `Omni-Demos-{version}.unitypackage` | Large scenes for an existing project. Install matching Core, Timeline and Experimental plus Cinemachine first. |",
                $"| `Omni.Samples-{version}.tgz` | **Omni Samples** (`{Name("samples")}`). Requires Omni Core {version}. Import the samples from the Samples tab. |",
                $"| `Omni.Demo-{version}.zip` | **Demo project**: a Unity {unity} project with the EarthToMoon, SolarSystem and CosmicScale demos. |",
                "", "## Installation", "",
                $"1. Download `Omni-{version}.tgz` from the assets below.",
                $"2. In Unity {minimum} or later, open `Window > Package Management > Package Manager`.",
                $"3. Click `+` > `Add package from tarball...` and select `Omni-{version}.tgz`.",
                $"4. Select Omni and import Quick Start from its Samples tab. For Timeline tracks, add `Omni.Timeline-{version}.tgz`.",
                $"5. (Optional, unsupported) Install `Omni.Experimental-{version}.tgz` after Omni Core, then import its demos from the Samples tab.",
                $"6. (Optional) Unzip `Omni.Demo-{version}.zip` and open the folder with Unity {unity}.", "",
                "Unity Package Manager cannot install a tarball from an `https` URL, so download the file first.", ""
            };
            string? validation = options.GetValueOrDefault("--unity-validation");
            if (validation == "skipped")
                lines.AddRange(["## Validation", "", "> The Unity validation in CI was **skipped** for this release because the Unity license secrets are not configured. " +
                    $"The packages were checked structurally in CI (`Packaging/validate_packages.py`) and were installed and compiled in Unity {unity} on the maintainer machine before release.", ""]);
            else if (validation == "success")
                lines.AddRange(["## Validation", "", $"Installed with the Unity Package Manager, compiled and checked in Unity {unity} in CI (core, samples and demo project).", ""]);
            var assets = manifest.RootElement.GetProperty("files").EnumerateArray().ToArray();
            lines.AddRange(["## Checksums (SHA-256)", "", "```"]);
            foreach (JsonElement asset in assets)
                lines.Add($"{asset.GetProperty("sha256").GetString()}  {asset.GetProperty("name").GetString()}");
            lines.AddRange(["```", "", "## Direct links", ""]);
            string downloadTag = tag.StartsWith('v') ? tag : "v" + version;
            foreach (JsonElement asset in assets)
                lines.Add($"- https://github.com/{repository}/releases/download/{downloadTag}/{asset.GetProperty("name").GetString()}");
            string output = options.GetValueOrDefault("--out", "release-notes.md");
            File.WriteAllText(output, string.Join('\n', lines) + "\n", new UTF8Encoding(false));
            Console.WriteLine("Wrote " + output);
            receipt?.WriteLine("Wrote " + output);
            return 0;
        }
        catch (InvalidDataException error)
        {
            Console.Error.WriteLine("ERROR: " + error.Message);
            receipt?.WriteLine("ERROR: " + error.Message);
            return 1;
        }
    }
}
