using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static partial class UrpProfileRecovery
{
    private const string Converter = "Assets/OmniActiveShaderConverter/Editor/";
    private const string Storage = "ProjectSettings/Omni/UrpProfileActivation~";
    private sealed record Operation(string Relative, string Destination, string After, byte[]? Backup);

    [GeneratedRegex(@"\A(?:Assets/OmniActiveShaderConverter/Editor/(?:.+\.cs|Omni\.ActiveShaderConverter\.asmdef)|Assets/Radial/(?:Packages/|Hlsl/(?:FacePlane/)?Packages/)com\.unity\.render-pipelines\.(?:universal|core)/.+\.(?:shader|shadergraph|hlsl)|Assets/Radial/Hlsl/GraphFunctions/[0-9a-f]{32}\.hlsl)(?:\.meta)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedAsset();

    [GeneratedRegex("[<>:\"\\\\|?*\\x00-\\x1f]|[ .]$|^(?i:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\\.|$)", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidPathPart();

    [GeneratedRegex(@"\A[0-9a-f]{32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex JournalId();

    [GeneratedRegex(@"\A(?:[0-9a-f]{64})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex FileHash();

    internal static int Run(string[] args, TextWriter? receipt)
    {
        (string path, bool plan) = args switch
        {
            ["--project", var value] => (value, false),
            ["--project", var value, "--plan-only"] => (value, true),
            ["--plan-only", "--project", var value] => (value, true),
            _ => throw new ArgumentException("urp recover --project <Unity プロジェクト> [--plan-only]")
        };
        string root = RecordingValidation.ResolvePath(path);
        if (!File.Exists(Path.Combine(root, "ProjectSettings/ProjectVersion.txt")))
            throw new InvalidDataException("Unity プロジェクトのフォルダーを指定してください。");

        using FileStream? editorLock = LockEditor(ProjectPath(root, "Temp/UnityLockfile"));
        string storage = ProjectPath(root, Storage);
        string statePath = ProjectPath(storage, "state.json");
        using var writer = new FileStream(ProjectPath(storage, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        byte[] originalState = File.ReadAllBytes(statePath);
        JsonObject state = Parse(originalState);
        string pending = (string?)state["pendingJournal"] ?? "";
        if (!JournalId().IsMatch(pending)) throw new InvalidDataException("復元が必要な URP プロファイルの記録がありません。");
        string folder = ProjectPath(storage, "journals/" + pending);
        JsonObject journal = Parse(File.ReadAllBytes(ProjectPath(folder, "journal.json")));
        if ((string?)journal["id"] != pending || journal["changes"] is not JsonArray { Count: > 0 } changes)
            throw new InvalidDataException("URP プロファイルの復元記録が無効です。");
        List<Operation> operations = Review(root, folder, changes);

        string[] restore = operations.Where(item => item.Backup != null).Select(item => item.Relative).ToArray();
        string[] remove = operations.Where(item => item.Backup == null).Select(item => item.Relative).ToArray();
        if (!plan)
        {
            if (!File.ReadAllBytes(statePath).AsSpan().SequenceEqual(originalState))
                throw new InvalidDataException("復元記録が更新されました。もう一度最初から実行してください。");
            foreach (Operation operation in operations)
            {
                string current = DigestIfPresent(operation.Destination);
                if (current != operation.After) throw new InvalidDataException($"記録外の変更があります。{operation.Relative}");
                if (operation.Backup == null) File.Delete(operation.Destination);
                else AtomicWrite(operation.Destination, operation.Backup);
            }
            state["reverting"] = true;
            state["phase"] = "offline-restored";
            AtomicWrite(statePath, Encoding.UTF8.GetBytes(state.ToJsonString()));
        }
        string output = JsonSerializer.Serialize(new { project = root, journal = pending, status = plan ? "PlanOnly" : "OfflineRestored", restore, remove });
        Console.WriteLine(output);
        receipt?.WriteLine(output);
        if (!plan) Console.WriteLine("変換器を復元しました。Unity を開き直すと、残りのプロファイル資産を復元して検査します。");
        return 0;
    }

    private static List<Operation> Review(string root, string folder, JsonArray changes)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var operations = new List<Operation>();
        for (int index = 0; index < changes.Count; index++)
        {
            JsonObject change = changes[index]?.AsObject() ?? throw new InvalidDataException("復元対象の記録がありません。");
            string relative = UrpLayers.Text(change, "path");
            string before = (string?)change["before"] ?? "", after = (string?)change["after"] ?? "";
            if (!AllowedAsset().IsMatch(relative) || !seen.Add(relative) || !FileHash().IsMatch(before) || !FileHash().IsMatch(after))
                throw new InvalidDataException($"復元対象の記録が無効です。{relative}");
            string destination = ProjectPath(root, relative);
            string current = DigestIfPresent(destination);
            if (current == before) continue;
            if (current != after) throw new InvalidDataException($"記録外の変更があります。{relative}");
            byte[]? backup = before.Length > 0 ? File.ReadAllBytes(ProjectPath(folder, $"{index}.before")) : null;
            if (backup != null && UrpLayers.Digest(backup) != before) throw new InvalidDataException($"復元用の控えの SHA-256 が一致しません。{relative}");
            if (relative.StartsWith(Converter, StringComparison.Ordinal)) operations.Add(new(relative, destination, after, backup));
        }
        return operations;
    }

    private static FileStream? LockEditor(string path)
    {
        if (!File.Exists(path)) return null;
        try { return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error) { throw new IOException("このプロジェクトを開いている Unity Editor を閉じてから復元してください。", error); }
    }

    private static string ProjectPath(string root, string relative)
    {
        if (relative.Split('/').Any(part => part.Length == 0 || InvalidPathPart().IsMatch(part)))
            throw new InvalidDataException($"復元用のパスが無効です。{relative}");
        string absolute = Path.GetFullPath(relative, root);
        if (!RecordingValidation.PathComparer.Equals(absolute, RecordingValidation.ResolvePath(absolute)))
            throw new InvalidDataException($"リンクを経由するパスは復元できません。{relative}");
        if (Directory.Exists(absolute) && (File.GetAttributes(absolute) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"リンクを経由するパスは復元できません。{relative}");
        return absolute;
    }

    private static JsonObject Parse(byte[] bytes) => JsonNode.Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'))?.AsObject()
        ?? throw new InvalidDataException("復元記録が無効です。");

    private static string DigestIfPresent(string path)
    {
        if (!File.Exists(path)) return "";
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static void AtomicWrite(string path, byte[] content)
    {
        string directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!).FullName;
        string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + "~");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }
    }
}
