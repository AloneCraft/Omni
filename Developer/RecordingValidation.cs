using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Omni.Developer;

internal static partial class RecordingValidation
{
    private static readonly string[] ContractFields =
    [
        "firstTick", "lastTick", "width", "height", "fixedDeltaSeconds", "warmupTicks", "seed",
        "replaySha256", "inputSha256", "unityRevision", "urpSha256", "route"
    ];
    private static readonly uint[] CrcTable = MakeCrcTable();

    internal static int Run(string standard, string radial, TextWriter? receipt)
    {
        object result;
        int status;
        try
        {
            result = Validate(standard, radial);
            status = 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or ArgumentException or OverflowException)
        {
            result = new { status = "Unavailable", reason = error.Message };
            status = 2;
        }
        string output = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
        Console.WriteLine(output);
        receipt?.WriteLine(output);
        return status;
    }

    private static object Validate(string standardPath, string radialPath)
    {
        Lane standard = ReadLane(standardPath, "standard");
        Lane radial = ReadLane(radialPath, "radial");
        Require(JsonNode.DeepEquals(standard.Contract, radial.Contract), "The recording contracts differ.");
        foreach ((Frame left, Frame right) in ReadFrames(standard).Zip(ReadFrames(radial)))
        {
            Require(left.Simulation == right.Simulation && left.Camera == right.Camera,
                $"Simulation state or camera differs at tick {left.Tick}.");
            Require(!PathComparer.Equals(left.Path, right.Path), $"Both lanes refer to the same original at tick {left.Tick}.");
        }
        return new
        {
            status = "Comparable", firstTick = standard.First, lastTick = standard.Last,
            route = standard.Contract["route"]!.GetValue<string>(), coreSha256 = radial.CoreSha, pixelVerdict = "NotRun"
        };
    }

    private sealed record Lane(string Name, string Root, JsonObject Contract, JsonArray Frames, long First, long Last,
        uint Width, uint Height, string? CoreSha);

    private sealed record Frame(long Tick, string Path, string Simulation, string Camera);

    private static Lane ReadLane(string manifest, string name)
    {
        string path = Path.GetFullPath(manifest);
        var lane = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException("Missing recording.");
        Require(Integer(lane, "schemaVersion") == 1, "Unsupported recording schema.");
        Require(Text(lane, "lane") == name, $"Expected {name} recording.");
        Require(Text(lane, "state") == "complete", $"{name} recording is incomplete.");
        JsonObject contract = lane["contract"]?.AsObject() ?? throw new InvalidDataException("Missing recording contract.");
        Require(contract.Count == ContractFields.Length && ContractFields.All(contract.ContainsKey),
            "Recording contract fields differ.");
        long first = Integer(contract, "firstTick");
        long last = Integer(contract, "lastTick");
        long width = Integer(contract, "width");
        long height = Integer(contract, "height");
        long warmup = Integer(contract, "warmupTicks");
        _ = Integer(contract, "seed");
        Require(first >= 0 && first <= last && warmup >= 0, "Invalid tick interval or warmup.");
        Require(width is > 0 and <= uint.MaxValue && height is > 0 and <= uint.MaxValue, "Invalid resolution.");
        Require(contract["fixedDeltaSeconds"] is JsonValue step && step.TryGetValue<double>(out double fixedStep)
            && fixedStep > 0 && double.IsFinite(fixedStep), "Fixed time step must be positive and finite.");
        foreach (string field in new[] { "replaySha256", "inputSha256", "urpSha256" })
            Require(IsHash(Text(contract, field)), $"Invalid {field}.");
        Require(!string.IsNullOrWhiteSpace(Text(contract, "unityRevision")), "Unity revision is missing.");
        Require(Text(contract, "route") is "same-editor-mesh" or "paired-projects", "Unrecognized capture route.");
        string? core = Text(lane, "coreSha256");
        if (name == "radial")
            Require(IsHash(core), "Candidate Core SHA-256 is missing.");
        JsonArray frames = lane["frames"]?.AsArray() ?? throw new InvalidDataException($"{name}: missing or extra frames.");
        Require(last - first == frames.Count - 1L, $"{name}: missing or extra frames in ticks {first}..{last}.");
        return new Lane(name, ResolvePath(Path.GetDirectoryName(path)!), contract, frames, first, last,
            (uint)width, (uint)height, core);
    }

    private static IEnumerable<Frame> ReadFrames(Lane lane)
    {
        var seen = new HashSet<string>(PathComparer);
        for (int index = 0; index < lane.Frames.Count; index++)
        {
            long tick = lane.First + index;
            JsonObject frame = lane.Frames[index]?.AsObject() ?? throw new InvalidDataException($"Missing frame at tick {tick}.");
            Require(TryInteger(frame, "tick", out long actual) && actual == tick,
                $"{lane.Name}: missing, duplicate or out-of-order tick {tick}.");
            string? simulation = Text(frame, "simulationSha256");
            string? camera = Text(frame, "cameraSha256");
            Require(IsHash(simulation) && IsHash(camera), $"{lane.Name}: missing synchronization evidence at tick {tick}.");
            string? relative = Text(frame, "png");
            Require(!string.IsNullOrWhiteSpace(relative) && !Path.IsPathRooted(relative) &&
                relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase),
                $"{lane.Name}: invalid original image path at tick {tick}.");
            string path = ResolvePath(Path.Combine(lane.Root, relative!));
            Require(IsStrictChild(lane.Root, path) && seen.Add(path),
                $"{lane.Name}: image escapes recording or is reused at tick {tick}.");
            byte[] image = File.ReadAllBytes(path);
            Require(ValidPng(image, lane.Width, lane.Height),
                $"{lane.Name}: invalid PNG or resolution mismatch at tick {tick}.");
            Require(Convert.ToHexStringLower(SHA256.HashData(image)) == Text(frame, "pngSha256"),
                $"{lane.Name}: original PNG hash differs at tick {tick}.");
            yield return new Frame(tick, path, simulation!, camera!);
        }
    }

    private static bool ValidPng(ReadOnlySpan<byte> bytes, uint width, uint height)
    {
        ReadOnlySpan<byte> header = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        if (bytes.Length < 45 || !bytes.StartsWith(header) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]) != width ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]) != height)
            return false;
        bool hasImageData = false;
        for (int offset = 8; bytes.Length - offset >= 12;)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
            if (length > bytes.Length - offset - 12)
                return false;
            int end = offset + 8 + (int)length;
            ReadOnlySpan<byte> kind = bytes.Slice(offset + 4, 4);
            uint crc = uint.MaxValue;
            foreach (byte item in bytes[(offset + 4)..end])
                crc = CrcTable[(crc ^ item) & 255] ^ (crc >> 8);
            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(bytes[end..]))
                return false;
            if (kind.SequenceEqual("IEND"u8))
                return length == 0 && hasImageData && end + 4 == bytes.Length;
            if (length > 0 && kind.SequenceEqual("IDAT"u8))
                hasImageData = true;
            offset = end + 4;
        }
        return false;
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint value = 0; value < table.Length; value++)
        {
            uint crc = value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            table[value] = crc;
        }
        return table;
    }

    internal static string ResolvePath(string path)
    {
        string absolute = Path.GetFullPath(path);
        string root = Path.GetPathRoot(absolute)!;
        string resolved = root;
        foreach (string part in absolute[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            string next = Path.Combine(resolved, part);
            resolved = next;
            try
            {
                FileAttributes attributes = File.GetAttributes(next);
                if ((attributes & FileAttributes.ReparsePoint) == 0) continue;
                FileSystemInfo info = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(next) : new FileInfo(next);
                resolved = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? next;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return Path.TrimEndingDirectorySeparator(resolved);
    }

    internal static string FileSha(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static bool IsStrictChild(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        return relative is not ("." or "..") && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string? Text(JsonObject value, string key) =>
        value[key] is JsonValue item && item.TryGetValue<string>(out string? text) ? text : null;

    private static bool TryInteger(JsonObject value, string key, out long number)
    {
        number = 0;
        return value[key] is JsonValue item && item.TryGetValue<long>(out number);
    }

    private static long Integer(JsonObject value, string key) =>
        TryInteger(value, key, out long number) ? number : throw new InvalidDataException($"{key} must be an integer.");

    internal static bool IsHash(string? value) => value != null && ShaPattern().IsMatch(value);

    [GeneratedRegex(@"\A[a-f0-9]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShaPattern();

    internal static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }
}
