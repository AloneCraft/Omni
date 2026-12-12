using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Omni.Developer;

internal static class ManualAcceptance
{
    private const string Originals = @"D:\Unity\Omni検証\Omni受け入れテスト\1,読み込みプロジェクト";
    private static readonly string[] Inputs = ["Assets", "Packages", "ProjectSettings"];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private sealed record Editor(string Version, string Executable);
    private sealed record InputProject(string Name, string Path, string Version);
    private sealed record Case(string Unity, string Project, string OriginalVersion, string State, string Detail);

    internal static int Run(string repository, string[] arguments)
    {
        bool planOnly = arguments.Contains("--plan-only");
        string[] positional = arguments.Where(value => value != "--plan-only").ToArray();
        string id = positional.FirstOrDefault() ?? DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        if (positional.Length > 1 || !Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z"))
            throw new ArgumentException("acceptance manual-matrix [<run-id>] [--plan-only]");

        Editor[] editors = Directory.GetDirectories(UrpManufacture.DefaultEditorRoot)
            .Select(path => new Editor(Path.GetFileName(path), Path.Combine(path, "Editor", "Unity.exe")))
            .Where(editor => File.Exists(editor.Executable) && VersionPattern.IsMatch(editor.Version))
            .OrderBy(editor => VersionKey(editor.Version)).ToArray();
        InputProject[] projects = Directory.GetDirectories(Originals).Order(StringComparer.OrdinalIgnoreCase)
            .Where(path => Inputs.Any(folder => Directory.Exists(Path.Combine(path, folder))))
            .Select(path =>
            {
                if (Inputs.Any(folder => !Directory.Exists(Path.Combine(path, folder))))
                    throw new InvalidDataException("Unity プロジェクトの入力が不足しています。" + path);
                return new InputProject(Path.GetFileName(path), path, OriginalVersion(path));
            }).ToArray();
        if (editors.Length == 0 || projects.Length == 0)
            throw new InvalidDataException("Unity Hub のインストール済み Editor と、読み込みプロジェクトが必要です。");

        var cases = (from editor in editors
                     from project in projects
                     let downgrade = VersionKey(editor.Version).CompareTo(VersionKey(project.Version)) < 0
                     select new Case(editor.Version, project.Name, project.Version,
                         downgrade ? "NotApplicable" : "NotRun",
                         downgrade ? "原本より古い Unity Editor" : "")).ToArray();
        if (planOnly)
        {
            Console.WriteLine(JsonSerializer.Serialize(cases, Json));
            return 0;
        }

        string root = Path.Combine(repository, "TestResults", "ManualAcceptance", id);
        Directory.CreateDirectory(root);
        using var runLock = new FileStream(Path.Combine(root, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string plan = Path.Combine(root, "plan.json");
        string expected = JsonSerializer.Serialize(new { editors, projects, cases }, Json);
        if (File.Exists(plan) && File.ReadAllText(plan) != expected)
            throw new InvalidDataException("対象一覧が前回と異なります。新しい実行 ID を使ってください。");
        File.WriteAllText(plan, expected);

        var rows = cases.Select(item => Load(root, item)).ToArray();
        SaveIndex(root, rows);
        Console.WriteLine("結果一覧 " + Path.Combine(root, "index.html"));
        for (int index = 0; index < rows.Length; index++)
        {
            Case item = rows[index];
            if (item.State is not ("NotRun" or "InProgress"))
                continue;
            Console.WriteLine($"[{index + 1}/{rows.Length}] {item.Unity} / {item.Project}");
            Console.WriteLine("Enter で Editor を開く、Q で中断");
            string? choice = Console.ReadLine();
            if (choice == null || choice.Equals("q", StringComparison.OrdinalIgnoreCase))
                break;

            string folder = CaseFolder(root, item);
            string work = Path.Combine(folder, "project");
            string ready = Path.Combine(folder, "project-ready");
            string images = Path.Combine(folder, "captures");
            Directory.CreateDirectory(images);
            if (!File.Exists(ready))
            {
                if (Directory.Exists(work))
                    throw new InvalidOperationException("準備途中のコピーが残っています。新しい実行 ID を使ってください。" + work);
                InputProject source = projects.Single(project => project.Name == item.Project);
                foreach (string input in Inputs)
                    Copy(Path.Combine(source.Path, input), Path.Combine(work, input));
                File.WriteAllText(ready, source.Path);
            }

            rows[index] = item with { State = "InProgress", Detail = "" };
            Save(root, rows, index);
            Console.WriteLine("確認画像を PNG または JPEG で保存するフォルダ " + images);
            Console.WriteLine("Unity で標準表示、Omni 導入後と対数変換後の表示、操作、Console を確認してください。");
            Editor editor = editors.Single(editor => editor.Version == item.Unity);
            var start = new ProcessStartInfo(editor.Executable) { UseShellExecute = false };
            string logName = "Editor-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".log";
            foreach (string argument in new[] { "-projectPath", work, "-logFile", Path.Combine(folder, logName) })
                start.ArgumentList.Add(argument);
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("Unity Editor を起動できません。");
            process.WaitForExit();

            Console.WriteLine($"Editor 終了コード {process.ExitCode}。P 合格 / F 不具合 / U 判定不能 / Q 中断");
            string? state = Console.ReadLine()?.Trim().ToUpperInvariant() switch
            {
                "P" when process.ExitCode == 0 => "Passed",
                "F" => "Failed",
                "U" => "Unavailable",
                _ => null
            };
            if (state == null)
                break;
            Console.WriteLine("確認した工程、症状、シーンなどのメモ");
            string detail = Console.ReadLine() ?? "";
            if (state != "Passed" && string.IsNullOrWhiteSpace(detail))
            {
                Console.WriteLine("失敗または判定不能の理由を入力してください。");
                detail = Console.ReadLine() ?? "";
                if (string.IsNullOrWhiteSpace(detail)) break;
            }
            rows[index] = item with { State = state, Detail = $"Editor 終了コード {process.ExitCode}。{detail}" };
            Save(root, rows, index);
            try { ExportImages(folder, rows[index], images); }
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                rows[index] = rows[index] with { Detail = rows[index].Detail + " WebP 出力エラー。 " + error.Message };
                Save(root, rows, index);
            }
            SaveIndex(root, rows);
        }
        return rows.Any(item => item.State == "Failed") ? 1 :
            rows.Any(item => item.State is "NotRun" or "InProgress" or "Unavailable") ? 2 : 0;
    }

    private static readonly Regex VersionPattern = new(@"\A(\d+)\.(\d+)\.(\d+)([abfp])(\d+)\z");

    private static (int, int, int, int, int) VersionKey(string version)
    {
        Match match = VersionPattern.Match(version);
        if (!match.Success) throw new InvalidDataException("対象 Unity バージョンが不明です。" + version);
        return (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value),
            int.Parse(match.Groups[3].Value), "abfp".IndexOf(match.Groups[4].Value, StringComparison.Ordinal),
            int.Parse(match.Groups[5].Value));
    }

    private static string OriginalVersion(string project)
    {
        string settings = Path.Combine(project, "ProjectSettings", "ProjectVersion.txt");
        if (File.Exists(settings))
            return Regex.Match(File.ReadAllText(settings), @"(?m)^m_EditorVersion:[ \t]*(\S+)").Groups[1].Value;
        string log = Path.Combine(project, "Logs", "Editor.log");
        if (File.Exists(log))
        {
            foreach (string line in File.ReadLines(log))
            {
                Match version = Regex.Match(line, @"Version is '(\S+) \([0-9a-f]+\)");
                if (version.Success) return version.Groups[1].Value;
            }
        }
        throw new InvalidDataException("原本の Unity バージョンを確認できません。" + project);
    }

    private static void Copy(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string path in Directory.EnumerateFileSystemEntries(source))
        {
            FileAttributes attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("コピーにリンクが含まれています。" + path);
            string target = Path.Combine(destination, Path.GetFileName(path));
            if (attributes.HasFlag(FileAttributes.Directory)) Copy(path, target);
            else File.Copy(path, target);
        }
    }

    private static string CaseFolder(string root, Case item) => Path.Combine(root, item.Unity, item.Project);

    private static Case Load(string root, Case item)
    {
        string file = Path.Combine(CaseFolder(root, item), "result.json");
        return File.Exists(file) ? JsonSerializer.Deserialize<Case>(File.ReadAllText(file)) ?? item : item;
    }

    private static void Save(string root, Case[] rows, int index)
    {
        Case item = rows[index];
        File.WriteAllText(Path.Combine(CaseFolder(root, item), "result.json"), JsonSerializer.Serialize(item, Json));
        SaveIndex(root, rows);
    }

    private static void ExportImages(string folder, Case item, string images)
    {
        foreach (string image in Directory.GetFiles(images).Order(StringComparer.Ordinal))
        {
            if (Path.GetExtension(image).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg"))
                continue;
            using SKBitmap bitmap = SKBitmap.Decode(image) ?? throw new InvalidDataException("画像を読み取れません。" + image);
            using SKData webp = bitmap.Encode(SKEncodedImageFormat.Webp, 100)
                ?? throw new InvalidDataException("WebP を生成できません。" + image);
            string name = $"{item.State}__{item.Unity}__{item.Project}__{Path.GetFileName(image)}.webp";
            using FileStream output = File.Create(Path.Combine(folder, name));
            webp.SaveTo(output);
        }
    }

    private static void SaveIndex(string root, IEnumerable<Case> rows)
    {
        static string Html(string value) => WebUtility.HtmlEncode(value);
        string Link(string file) =>
            $"""<a href="{string.Join("/", Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString))}">{Html(Path.GetFileName(file))}</a>""";
        var html = new StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><title>Omni 手動受入</title>
            <h1>Omni 手動受入</h1>
            <table border="1"><thead><tr><th>Unity<th>原本<th>判定<th>メモ<th>画像・ログ</thead><tbody>
            """);
        foreach (Case item in rows)
        {
            string folder = CaseFolder(root, item);
            string[] evidence = Directory.Exists(folder)
                ? Directory.GetFiles(folder).Where(path => Path.GetExtension(path) is ".log" or ".webp").Order(StringComparer.Ordinal).ToArray() : [];
            html.AppendLine($"""<tr><td>{Html(item.Unity)}<td>{Html(item.Project)}<td>{Html(item.State)}<td>{Html(item.Detail)}<td>{string.Join("<br>", evidence.Select(Link))}""");
        }
        File.WriteAllText(Path.Combine(root, "index.html"), html.Append("</tbody></table></html>").ToString());
    }
}
