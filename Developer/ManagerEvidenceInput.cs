using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static class ManagerEvidenceInput
{
    private const string ManagerTitle = "Omni Manager";
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint RootWindow = 2;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static int SelectLogarithmic(string fixturesPath, string caseName, string processId, string outputPath)
    {
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("Manager の OS 入力には Windows が必要です。");
        if (caseName is not ("zero" or "multiple" or "unsupported") ||
            !int.TryParse(processId, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || pid <= 0)
            throw new ArgumentException("検証ケース名と Editor のプロセス ID を指定してください。");

        var fixtures = JsonNode.Parse(File.ReadAllText(fixturesPath))?.AsObject()
            ?? throw new InvalidDataException("検証プロジェクトの記録を読み込めません。");
        string project = Path.GetFullPath(fixtures["cases"]?[caseName]?["project"]?.GetValue<string>()
            ?? throw new InvalidDataException("指定した検証ケースが記録にありません。"));
        string editor = Path.GetFullPath(fixtures["editor"]?.GetValue<string>()
            ?? throw new InvalidDataException("指定した Editor が記録にありません。"));
        string archive = Path.GetFullPath(fixtures["candidateArchive"]?.GetValue<string>()
            ?? throw new InvalidDataException("指定した配布候補が記録にありません。"));
        string coreSha = fixtures["candidateSha256"]?.GetValue<string>() ?? "";
        if (RecordingValidation.FileSha(archive) != coreSha)
            throw new InvalidDataException("検証ケースの Core SHA-256 が現在の配布物と一致しません。");

        using var process = Process.GetProcessById(pid);
        DateTime started = process.StartTime.ToUniversalTime();
        if (!RecordingValidation.PathComparer.Equals(process.MainModule?.FileName, editor) ||
            !RecordingValidation.PathComparer.Equals(ProjectPath(pid), project))
            throw new InvalidOperationException("起動済み Editor が指定された検証コピーと一致しません。");

        string output = Path.GetFullPath(outputPath);
        if (RecordingValidation.PathComparer.Equals(project, output) || RecordingValidation.IsStrictChild(project, output))
            throw new ArgumentException("入力記録の出力先は検証プロジェクトの外を指定してください。");
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var actions = new List<InputAction>();
        string status = "Unavailable";
        string? failure = null;
        nint previousDpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (previousDpi == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            nint manager = FindManager(pid);
            Rect bounds = Bounds(manager);
            uint dpi = GetDpiForWindow(manager);
            if (dpi == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            // The Manager header keeps this row fixed. Its popup opens below
            // the left edge of the field in both notification layouts.
            Point field = Offset(bounds, dpi, 170, 205);
            Point secondRow = Offset(bounds, dpi, 222, 249);
            if (OwnerPid(GetForegroundWindow()) != pid)
                SetForegroundWindow(manager);
            RequireForeground(process, started);
            nint menu = MenuAt(pid, manager, secondRow, dpi);
            if (menu == 0)
            {
                Click(process, started, manager, field, "切り替え先", actions);
                for (int attempt = 0; attempt < 30 && menu == 0; attempt++)
                {
                    Thread.Sleep(25);
                    RequireForeground(process, started);
                    menu = MenuAt(pid, manager, secondRow, dpi);
                }
            }
            if (menu == 0)
                throw new InvalidOperationException("Manager の描画方式メニューを同じ Editor 内に確認できません。");

            Click(process, started, menu, secondRow, "対数レンダリング", actions);
            status = "SelectionSent";
            return 0;
        }
        catch (InvalidOperationException error)
        {
            failure = error.Message;
            throw;
        }
        catch (Win32Exception error)
        {
            failure = error.Message;
            throw;
        }
        finally
        {
            if (previousDpi != 0)
                SetThreadDpiAwarenessContext(previousDpi);
            JsonSerializer.Serialize(stream, new
            {
                status, failure, inputRoute = "OS", source = "Windows SendInput",
                project, editor, pid, started, caseName, coreSha, actions,
            }, Json);
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? ProjectPath(int pid)
    {
        using var search = new ManagementObjectSearcher(
            $"SELECT CommandLine FROM Win32_Process WHERE ProcessId={pid.ToString(CultureInfo.InvariantCulture)}");
        using var matches = search.Get();
        foreach (ManagementObject match in matches)
        {
            using (match)
            {
                string commandLine = match["CommandLine"] as string ?? "";
                Match option = Regex.Match(commandLine, """(?:^|\s)-projectpath\s+(?:"([^"]+)"|(\S+))""",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (option.Success)
                    return Path.GetFullPath(option.Groups[1].Success ? option.Groups[1].Value : option.Groups[2].Value);
            }
        }
        return null;
    }

    private static nint FindManager(int pid)
    {
        var matches = new List<nint>();
        if (!EnumWindows((window, _) =>
        {
            if (OwnerPid(window) == pid && IsWindowVisible(window) && Title(window) == ManagerTitle)
                matches.Add(window);
            return true;
        }, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return matches.Count == 1 ? matches[0]
            : throw new InvalidOperationException($"Editor に表示された Omni Manager が一つ必要です。件数 {matches.Count}");
    }

    private static nint MenuAt(int pid, nint manager, Point point, uint dpi)
    {
        nint hit = GetAncestor(WindowFromPoint(point), RootWindow);
        if (hit == 0 || hit == manager || OwnerPid(hit) != pid || !IsWindowVisible(hit) || Title(hit).Length != 0)
            return 0;
        Rect bounds = Bounds(hit);
        int width = bounds.Right - bounds.Left;
        int height = bounds.Bottom - bounds.Top;
        return width >= Scale(120, dpi) && width <= Scale(260, dpi) &&
            height >= Scale(40, dpi) && height <= Scale(75, dpi) ? hit : 0;
    }

    private static void Click(Process process, DateTime started, nint window, Point point, string control, List<InputAction> actions)
    {
        RequireForeground(process, started);
        if (GetAncestor(WindowFromPoint(point), RootWindow) != window)
            throw new InvalidOperationException($"操作位置が検証用 Editor の {control} に属していません。");
        if (!SetCursorPos(point.X, point.Y))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        RequireForeground(process, started);
        if (!GetCursorPos(out Point actual))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (actual != point || GetAncestor(WindowFromPoint(actual), RootWindow) != window)
            throw new InvalidOperationException($"操作の直前に {control} のウィンドウが変わりました。");

        Input[] input = [new(MouseLeftDown), new(MouseLeftUp)];
        uint sent = SendInput((uint)input.Length, input, Marshal.SizeOf<Input>());
        if (sent != input.Length)
        {
            if (sent == 1)
                SendInput(1, [new Input(MouseLeftUp)], Marshal.SizeOf<Input>());
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows のマウス入力を送信できません。");
        }
        actions.Add(new InputAction(control, DateTimeOffset.UtcNow, point.X, point.Y, window.ToInt64(), sent));
    }

    private static void RequireForeground(Process process, DateTime started)
    {
        if (process.HasExited || process.StartTime.ToUniversalTime() != started ||
            OwnerPid(GetForegroundWindow()) != process.Id)
            throw new InvalidOperationException("検証用 Editor を操作中のウィンドウとして確認できません。");
    }

    private static uint OwnerPid(nint window)
    {
        GetWindowThreadProcessId(window, out uint pid);
        return pid;
    }

    private static string Title(nint window)
    {
        var text = new StringBuilder(128);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    private static Rect Bounds(nint window) => GetWindowRect(window, out Rect bounds) ? bounds :
        throw new Win32Exception(Marshal.GetLastWin32Error());

    private static Point Offset(Rect rect, uint dpi, int x, int y) =>
        new(rect.Left + Scale(x, dpi), rect.Top + Scale(y, dpi));

    private static int Scale(int value, uint dpi) => checked((int)Math.Round(value * dpi / 96.0));

    private sealed record InputAction(string Control, DateTimeOffset At, int X, int Y, long Window, uint SentInputCount);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Point(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Input(uint flags)
    {
        public readonly uint Type = 0;
        public readonly MouseInput Mouse = new(flags);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MouseInput(uint flags)
    {
        public readonly int X = 0, Y = 0;
        public readonly uint Data = 0, Flags = flags, Time = 0;
        public readonly nuint ExtraInfo = 0;
    }

    private delegate bool EnumWindowCallback(nint window, nint parameter);

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetThreadDpiAwarenessContext(nint value);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumWindows(EnumWindowCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int length);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] input, int size);
}
