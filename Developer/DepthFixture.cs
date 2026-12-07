using System.Diagnostics;
using System.Formats.Tar;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Omni.Developer;

internal static class DepthFixture
{
    private const string Fixture = "Assets/Developer/Verification/Integration/DepthAcceptance";
    private const string Mimas = "Assets/Omni/Demos/SolarSystem/Meshes/Mimas.asset";
    private const string Contract = Fixture + "/Runtime/RadialDepthContract.shader";
    private const string Picker = "Assets/Omni/Core/Editor/Sharders/RadialGpuPicker.shader";
    private const string Plane = "Assets/Developer/Prototypes/VirtualGeometry/Shaders/RadialScaledPlane.shader";
    private const string Manifest = "Packages/manifest.json";

    internal static int Prepare(string repo, string[] args, TextWriter? receipt)
    {
        (string destination, string revision) = args switch
        {
            [var path] when !path.StartsWith('-') => (path, "HEAD"),
            [var path, "--revision", var version] when !path.StartsWith('-') => (path, version),
            ["--revision", var version, var path] when !path.StartsWith('-') => (path, version),
            _ => throw new ArgumentException("depth-fixture prepare <新規プロジェクトフォルダー> [--revision <Git のリビジョン>]")
        };
        string project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        string parent = Path.GetDirectoryName(project) ?? throw new ArgumentException("新規フォルダーを指定してください。");
        if (Path.Exists(project)) throw new IOException($"指定先は既に存在します。{project}");
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
        string tree = GitText(repo, ["rev-parse", "--verify", "--end-of-options", revision + "^{tree}"]).Trim();
        string[] roots = ["Assets/Omni/Core/Runtime/Sharders", "Assets/Omni/Core/Editor/Sharders",
            "Assets/Omni/Demos/SolarSystem/Shaders", "Assets/Omni/Demos/CosmicScale/Shaders/Common"];
        IEnumerable<string> shaders = GitText(repo, ["ls-tree", "-rz", "--name-only", tree, "--", .. roots]).Split('\0')
            .Where(path => path.EndsWith(".hlsl", StringComparison.Ordinal) || path.EndsWith("/SolarBodyLit.shader", StringComparison.Ordinal));
        string temporary = Path.Combine(parent, ".omni-depth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            Archive(repo, tree, [.. shaders, Mimas, Picker, Plane, Fixture, "ProjectSettings/ProjectVersion.txt", Manifest], temporary);
            FilterManifest(temporary);
            File.Move(Path.Combine(temporary, Mimas), Path.Combine(temporary, "Assets/Mimas.asset"));
            File.Move(Path.Combine(temporary, Contract), Path.Combine(temporary, "Assets/RadialDepthContract.shader"));
            File.Move(Path.Combine(temporary, Contract + ".meta"), Path.Combine(temporary, "Assets/RadialDepthContract.shader.meta"));
            string picker = Path.Combine(temporary, Picker);
            string text = File.ReadAllText(picker).ReplaceLineEndings(Environment.NewLine)
                .Replace("../../Runtime/Sharders/", "Assets/Omni/Core/Runtime/Sharders/", StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(temporary, "Assets/DepthPicker.shader"), text);
            File.Delete(picker);
            File.WriteAllText(Path.Combine(temporary, "depth-acceptance-project.txt"), tree + Environment.NewLine);
            Directory.Move(temporary, project);
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
        Console.WriteLine(project);
        receipt?.WriteLine(project);
        return 0;
    }

    private static void FilterManifest(string project)
    {
        string path = Path.Combine(project, Manifest);
        var dependencies = JsonNode.Parse(File.ReadAllText(path))?["dependencies"]?.AsObject()
            ?? throw new InvalidDataException("Packages/manifest.json has no dependencies.");
        var unity = new JsonObject(dependencies.Where(entry => entry.Key.StartsWith("com.unity.modules.", StringComparison.Ordinal)
            || entry.Key == "com.unity.render-pipelines.universal").Select(entry => KeyValuePair.Create(entry.Key, entry.Value?.DeepClone())));
        File.WriteAllText(path, new JsonObject { ["dependencies"] = unity }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Archive(string repo, string revision, string[] inputs, string folder)
    {
        using var process = Git(repo, ["archive", revision, "--", .. inputs]);
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            using var tar = new TarReader(process.StandardOutput.BaseStream, leaveOpen: true);
            while (tar.GetNextEntry() is { } entry)
            {
                if (entry.EntryType == TarEntryType.GlobalExtendedAttributes) continue;
                string path = Path.GetFullPath(entry.Name, folder);
                string relative = Path.GetRelativePath(folder, path);
                bool escapes = relative is "." or ".." || Path.IsPathRooted(relative) ||
                    relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                if (escapes) throw new InvalidDataException($"Git archive path escapes fixture: {entry.Name}");
                if (entry.EntryType == TarEntryType.Directory) Directory.CreateDirectory(path);
                else if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    entry.DataStream?.CopyTo(target);
                }
                else throw new InvalidDataException($"Unexpected Git archive entry: {entry.Name} ({entry.EntryType})");
            }
            process.WaitForExit();
            CheckGit(process, error.GetAwaiter().GetResult());
        }
        finally { if (!process.HasExited) { process.Kill(); process.WaitForExit(); } }
    }

    private static string GitText(string repo, string[] arguments)
    {
        using var process = Git(repo, arguments);
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        CheckGit(process, error.GetAwaiter().GetResult());
        return output;
    }

    private static Process Git(string repo, string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new IOException("Git を起動できません。");
    }

    private static void CheckGit(Process process, string error)
    {
        if (process.ExitCode != 0) throw new IOException($"Git failed ({process.ExitCode}). {error.Trim()}");
    }
}
