using System.Globalization;
using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;

namespace Omni.Developer;

internal static partial class NebulaStars
{
    private const string SourcePath = "Assets/Developer/DemoAuthoring/CosmicScale/GuideSources/Gaia";
    private static readonly string[] GaiaColumns = ["gaia", "gaia_id", "gaia_g", "gaia_r"];
    private sealed record Field(string Id, double Ra, double Dec, double ViewWidth, double ViewHeight, double North,
        int Width, int Height, (double Ra, double Dec, double Depth)? Key = null, (double Parsecs, double Width, string Source)? Distance = null)
    {
        internal double Scale => ViewWidth * 60 / Width;
        internal Complex Project(double ra, double dec)
        {
            double east = (ra - Ra) * Math.Cos(Dec * Math.PI / 180) * 60;
            double north = (dec - Dec) * 60;
            double angle = North * Math.PI / 180;
            double up = north * Math.Cos(angle) - east * Math.Sin(angle);
            double left = east * Math.Cos(angle) + north * Math.Sin(angle);
            return new Complex(Width / 2.0 - left / ViewWidth * Width, Height / 2.0 - up / ViewHeight * Height);
        }
    }

    private static readonly Field[] Fields =
    [
        new("Ring", Ra(18, 53, 35.21), Dec(1, 33, 1, 44.13), 2.10, 2.10, 11.7, 1280, 1280,
            (Ra(18, 53, 35.08), Dec(1, 33, 1, 45), 0), (790, .15, "Gaia の中心星（約 790 pc）")),
        new("Crab", Ra(5, 34, 32.53), Dec(1, 22, 0, 54.87), 6.41, 6.41, 0, 1280, 1280,
            (Ra(5, 34, 31.94), Dec(1, 22, 0, 52.2), 0), (2000, .25, "Trimble 1973 ほか（約 2 kpc、不確か）")),
        new("CatsEye", Ra(17, 58, 33.26), Dec(1, 66, 37, 58.15), 1.17, 1.17, 144.6, 1280, 1280,
            (Ra(17, 58, 33.42), Dec(1, 66, 37, 59.5), 0), (1300, .25, "Gaia の中心星（約 1.3 kpc。Reed ほか 1999 の 1.0 ± 0.27 kpc より遠い）")),
        new("Helix", Ra(22, 29, 38.61), Dec(-1, 20, 50, 14), 37.51, 37.51, 0, 1280, 1280,
            (Ra(22, 29, 38.55), Dec(-1, 20, 50, 13.6), 0), (200, .10, "Gaia の中心星（約 200 pc）")),
        new("Orion", Ra(5, 35, 9.73), Dec(-1, 5, 24, 50.32), 30.03, 30.03, 0, 1280, 1280,
            (Ra(5, 35, 16.46), Dec(-1, 5, 23, 22.8), .1), (390, .10, "Kounkel ほか 2017（VLBA、ONC）")),
        new("Tarantula", Ra(5, 38, 42.61), Dec(-1, 69, 6, 3.89), 13.43, 13.70, -134.7, 1280, 1305,
            (Ra(5, 38, 42.39), Dec(-1, 69, 6, 2.9), 0)),
        new("Eagle", Ra(18, 18, 48.01), Dec(-1, 13, 49, 11.83), 32.08, 32.08, 0, 1280, 1280,
            Distance: (1700, .15, "Kuhn ほか 2019（Gaia DR2、NGC 6611）"))
    ];

    private sealed record Star(Complex Position, double Flux, bool Saturated);
    private sealed record Gaia(string Id, Complex Position, double Magnitude, double? MedianDistance, double? LowDistance, double? HighDistance);

    internal static int Run(string project, string[] args, TextWriter? log)
    {
        if (args.Length == 0) throw new ArgumentException("Supply the Guides folder.");
        string guides = Path.GetFullPath(args[0]), gaiaRoot = Path.Combine(project, SourcePath);
        string? report = null;
        for (int i = 1; i < args.Length; i++)
        {
            string option = args[i];
            if (option is not ("--gaia" or "--report") || ++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Unknown or incomplete option: " + option);
            if (option == "--gaia") gaiaRoot = Path.GetFullPath(args[i]);
            else report = Path.GetFullPath(args[i]);
        }
        if (!Directory.Exists(guides)) throw new DirectoryNotFoundException(guides);
        var observations = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            string path = Path.Combine(guides, field.Id + "Stars.csv");
            if (!File.Exists(path)) { Log("skip " + field.Id); continue; }
            var (headers, rows) = ReadCsv(path);
            if (rows.Count == 0) headers = [];
            var stars = rows.Select(row => new Star(new Complex(Number(row, "x"), Number(row, "y")),
                Number(row, "r") + Number(row, "g") + Number(row, "b"), row.GetValueOrDefault("saturated") == "1")).ToArray();
            string source = Path.Combine(gaiaRoot, "gaia_" + field.Id + ".csv");
            bool hasGaia = File.Exists(source);
            if (!hasGaia && field.Key == null) { Log("skip " + field.Id); continue; }
            Gaia[] gaia = hasGaia ? ReadGaia(field, source) : [];
            var (transform, rms, pairs) = Register(stars, gaia);
            if (field.Key is { } key)
            {
                if (!headers.Contains("z")) headers = [.. headers, "z"];
                foreach (var row in rows) row["z"] = "";
                Complex point = field.Project(key.Ra, key.Dec);
                if (hasGaia) point = transform.Apply(point);
                double radius = hasGaia ? Math.Max(10, 1.5 / field.Scale) : 30;
                int nearest = Enumerable.Range(0, stars.Length).Where(i => Complex.Abs(stars[i].Position - point) <= radius)
                    .OrderByDescending(i => stars[i].Flux).FirstOrDefault(-1);
                if (nearest >= 0) rows[nearest]["z"] = key.Depth.ToString("G", CultureInfo.InvariantCulture);
            }
            if (hasGaia)
            {
                headers = [.. headers.Where(name => !GaiaColumns.Contains(name)), .. GaiaColumns];
                observations[field.Id] = Assign(field, rows, stars, gaia, transform, rms, pairs);
                Log(field.Id + " " + JsonSerializer.Serialize(observations[field.Id], Json));
            }
            else Log("skip Gaia " + field.Id);
            WriteOutput(path, writer =>
            {
                writer.WriteLine(string.Join(',', headers.Select(Quote)));
                foreach (var row in rows)
                    writer.WriteLine(string.Join(',', headers.Select(column => Quote(row.GetValueOrDefault(column, "")))));
            });
        }
        if (report != null) WriteOutput(report, writer => writer.Write(JsonSerializer.Serialize(observations, Json)));
        return 0;

        void Log(string text) { Console.WriteLine(text); log?.WriteLine(text); }
    }

    private static object Assign(Field field, List<Dictionary<string, string>> rows, Star[] stars, Gaia[] gaia,
        Transform transform, double rms, int pairs)
    {
        double radius = Math.Max(Math.Max(3, .6 / field.Scale), double.IsNaN(rms) ? 0 : Math.Min(6, 2 * rms));
        var placed = gaia.Select(star => transform.Apply(star.Position)).ToArray();
        var (zero, spread) = MagnitudeZero(stars, gaia, placed, Math.Min(radius, double.IsNaN(rms) ? 3 : Math.Max(3, 2 * rms)));
        int[] matches = Match(stars, gaia, placed, radius, zero);
        double chance = new Complex[] { new(40, 0), new(0, 40), new(-40, 0), new(0, -40) }.Average(offset =>
            Match(stars, gaia, placed.Select(point => point + offset).ToArray(), radius, zero).Count(index => index >= 0));
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            Gaia? star = matches[i] < 0 ? null : gaia[matches[i]];
            string kind = Classify(field, star);
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
            rows[i]["gaia"] = kind;
            rows[i]["gaia_id"] = star?.Id ?? "";
            rows[i]["gaia_g"] = star?.Magnitude.ToString("F3", CultureInfo.InvariantCulture) ?? "";
            rows[i]["gaia_r"] = star?.MedianDistance?.ToString("F0", CultureInfo.InvariantCulture) ?? "";
        }
        var info = new Dictionary<string, object?>
        {
            ["stars"] = rows.Count, ["gaia_in_frame"] = gaia.Length, ["registration_pairs"] = pairs,
            ["rms_px"] = double.IsFinite(rms) ? Math.Round(rms, 2) : null,
            ["scale"] = Math.Round(Complex.Abs(transform.Scale), 4), ["rotation_deg"] = Math.Round(transform.Scale.Phase * 180 / Math.PI, 3),
            ["shift_px"] = new[] { Math.Round(transform.Shift.Real, 1), Math.Round(transform.Shift.Imaginary, 1) },
            ["polynomial"] = transform.Polynomial != null, ["match_radius_px"] = Math.Round(radius, 2),
            ["mag_zero"] = zero.HasValue ? Math.Round(zero.Value, 2) : null, ["mag_spread"] = spread.HasValue ? Math.Round(spread.Value, 2) : null,
            ["matched"] = matches.Count(index => index >= 0), ["chance_matches"] = Math.Round(chance), ["counts"] = counts,
            ["key_stars"] = rows.Where(row => !string.IsNullOrEmpty(row.GetValueOrDefault("z")))
                .Select(row => new { x = row["x"], y = row["y"], gaia = row["gaia"], gaia_g = row["gaia_g"], gaia_r = row["gaia_r"] }).ToArray()
        };
        if (field.Distance is { } distance)
        {
            info["distance_pc"] = distance.Parsecs; info["width"] = distance.Width; info["source"] = distance.Source;
        }
        return info;
    }

    private static string Classify(Field field, Gaia? star)
    {
        if (field.Id == "Tarantula") return "member";
        if (star == null) return "unmatched";
        if (star.LowDistance == null || star.HighDistance == null) return "nodistance";
        var distance = field.Distance!.Value;
        if (star.HighDistance < distance.Parsecs * (1 - distance.Width)) return "foreground";
        if (star.LowDistance > distance.Parsecs * (1 + distance.Width)) return "background";
        return "member";
    }

    private static Gaia[] ReadGaia(Field field, string path) =>
        ReadCsv(path).Rows.Select(row =>
        {
            double magnitude = OptionalNumber(row, "phot_g_mean_mag") ?? 99;
            return new Gaia(row["source_id"], field.Project(Number(row, "ra"), Number(row, "dec")), magnitude == 0 ? 99 : magnitude,
                OptionalNumber(row, "r_med_geo"), OptionalNumber(row, "r_lo_geo"), OptionalNumber(row, "r_hi_geo"));
        }).Where(star => star.Position.Real >= -20 && star.Position.Real <= field.Width + 20 &&
            star.Position.Imaginary >= -20 && star.Position.Imaginary <= field.Height + 20).ToArray();

    private static (string[] Headers, List<Dictionary<string, string>> Rows) ReadCsv(string path)
    {
        using var parser = new TextFieldParser(path) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        string[] headers = parser.ReadFields() ?? [];
        var rows = new List<Dictionary<string, string>>();
        while (parser.ReadFields() is { } fields)
        {
            if (fields.Length != headers.Length) throw new InvalidDataException($"Invalid CSV row in {path}.");
            rows.Add(headers.Zip(fields).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.Ordinal));
        }
        return (headers, rows);
    }

    private static void WriteOutput(string path, Action<StreamWriter> write)
    {
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new StreamWriter(pending) { NewLine = "\n" }) write(writer);
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    private static double? OptionalNumber(Dictionary<string, string> row, string key) =>
        double.TryParse(row.GetValueOrDefault(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : null;
    private static double Number(Dictionary<string, string> row, string key) =>
        OptionalNumber(row, key) ?? throw new InvalidDataException("Missing numeric star column: " + key);
    private static double Ra(int hours, int minutes, double seconds) => (hours + minutes / 60.0 + seconds / 3600) * 15;
    private static double Dec(int sign, int degrees, int minutes, double seconds) => sign * (degrees + minutes / 60.0 + seconds / 3600);
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, IndentSize = 1, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
