using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Omni.Developer;

internal static class GaiaFetch
{
    private static readonly Uri Tap = new("https://gea.esac.esa.int/tap-server/tap/async");
    private const string PingQuery = "SELECT TOP 1 source_id FROM gaiadr3.gaia_source WHERE source_id = 2093614698924563712";
    private const string FieldsQuery = "SELECT g.source_id, g.ra, g.dec, g.phot_g_mean_mag, g.bp_rp, g.parallax, g.parallax_error, " +
        "d.r_med_geo, d.r_lo_geo, d.r_hi_geo FROM gaiadr3.gaia_source AS g " +
        "LEFT OUTER JOIN external.gaiaedr3_distance AS d ON g.source_id = d.source_id WHERE ";
    private static readonly Dictionary<string, Field> Fields = new(StringComparer.Ordinal)
    {
        ["Eagle"] = new(Ra(18, 18, 48.01), Dec(-1, 13, 49, 11.83), 32.08, 32.08),
        ["Orion"] = new(Ra(5, 35, 9.73), Dec(-1, 5, 24, 50.32), 30.03, 30.03),
        ["Ring"] = new(Ra(18, 53, 35.21), Dec(1, 33, 1, 44.13), 2.10, 2.10),
        ["Crab"] = new(Ra(5, 34, 32.53), Dec(1, 22, 0, 54.87), 6.41, 6.41),
        ["CatsEye"] = new(Ra(17, 58, 33.26), Dec(1, 66, 37, 58.15), 1.17, 1.17),
        ["Helix"] = new(Ra(22, 29, 38.61), Dec(-1, 20, 50, 14.0), 37.51, 37.51),
        ["Tarantula"] = new(Ra(5, 38, 42.61), Dec(-1, 69, 6, 3.89), 13.43, 13.70, 19.0)
    };

    private sealed record Field(double RightAscension, double Declination, double Width, double Height, double MagnitudeLimit = 21.0)
    {
        internal double Radius => double.Hypot(Width / 2, Height / 2) / 60 * 1.02;
        internal string Where => FormattableString.Invariant(
            $"1 = CONTAINS(POINT('ICRS', g.ra, g.dec), CIRCLE('ICRS', {RightAscension:F6}, {Declination:F6}, {Radius:F5})) AND g.phot_g_mean_mag < {MagnitudeLimit:F1}");
    }

    internal static int Run(string project, string[] args, TextWriter? log)
    {
        string mode = args.FirstOrDefault() ?? "ping";
        if (mode is not ("ping" or "count" or "fetch")) throw new ArgumentException("materials gaia [ping|count|fetch] [星雲名...] [--out <folder>]");
        var names = new List<string>();
        string output = Path.Combine(project, "Assets/Developer/DemoAuthoring/CosmicScale/GuideSources/Gaia");
        for (int i = 1; i < args.Length; i++)
        {
            string name = args[i];
            if (mode == "fetch" && name == "--out" && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                output = Path.GetFullPath(args[++i]);
            else if (mode != "ping" && Fields.ContainsKey(name)) names.Add(name);
            else throw new ArgumentException($"Unknown Gaia field or option: {name}");
        }
        if (names.Count == 0) names.AddRange(Fields.Keys);
        try { Fetch(mode, names, output, log).GetAwaiter().GetResult(); }
        catch (HttpRequestException error) { throw new IOException("Gaia Archive: " + error.Message, error); }
        catch (OperationCanceledException error) { throw new IOException("Gaia Archive の通信がタイムアウトしました。", error); }
        return 0;
    }

    private static async Task Fetch(string mode, List<string> names, string output, TextWriter? log)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        if (mode == "ping")
        {
            Write(Encoding.UTF8.GetString(await Query(http, PingQuery, TimeSpan.FromMinutes(5))).Trim(), log);
            return;
        }
        long total = 0;
        foreach (string name in names)
        {
            Field field = Fields[name];
            string query = mode == "count" ? "SELECT COUNT(*) FROM gaiadr3.gaia_source AS g WHERE " + field.Where : FieldsQuery + field.Where;
            byte[] data = await Query(http, query, TimeSpan.FromMinutes(30));
            if (mode == "count")
            {
                string? cell = Encoding.UTF8.GetString(data).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (!long.TryParse(cell, NumberStyles.None, CultureInfo.InvariantCulture, out long count))
                    throw new InvalidDataException($"Gaia Archive の行数を読み取れませんでした。{name}");
                total = checked(total + count);
                Write(FormattableString.Invariant($"{name,-10} r={field.Radius:F4} deg rows={count}"), log);
            }
            else
            {
                if (!data.AsSpan().StartsWith("source_id,"u8) && !data.AsSpan().StartsWith("\"source_id\","u8))
                    throw new InvalidDataException($"Gaia Archive の星一覧の CSV を読み取れませんでした。{name}");
                Directory.CreateDirectory(output);
                Save(Path.Combine(output, $"gaia_{name}.csv"), data);
                Write(FormattableString.Invariant($"{name,-10} bytes={data.Length} rows={data.AsSpan().Count((byte)'\n') - 1}"), log);
            }
        }
        if (mode == "count") Write(FormattableString.Invariant($"total rows {total}"), log);
    }

    private static async Task<byte[]> Query(HttpClient http, string query, TimeSpan pollTimeout)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["REQUEST"] = "doQuery", ["LANG"] = "ADQL", ["FORMAT"] = "csv", ["PHASE"] = "RUN", ["QUERY"] = query
        });
        using var submission = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var response = await http.PostAsync(Tap, form, submission.Token);
        response.EnsureSuccessStatusCode();
        Uri? job = response.RequestMessage?.RequestUri;
        if (job == null || job.Scheme != Tap.Scheme || job.Authority != Tap.Authority ||
            !job.AbsolutePath.TrimEnd('/').StartsWith(Tap.AbsolutePath + '/', StringComparison.Ordinal))
            throw new InvalidDataException("Gaia Archive did not return a TAP job URL.");
        string jobPath = job.GetLeftPart(UriPartial.Path).TrimEnd('/');
        var timer = Stopwatch.StartNew();
        while (true)
        {
            using var poll = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            string phase = (await http.GetStringAsync(jobPath + "/phase", poll.Token)).Trim();
            if (phase == "COMPLETED") break;
            if (phase is "ERROR" or "ABORTED")
            {
                string details = await http.GetStringAsync(jobPath, poll.Token);
                throw new InvalidDataException(phase + ": " + details[..Math.Min(details.Length, 800)]);
            }
            if (timer.Elapsed >= pollTimeout) throw new IOException("Gaia Archive timed out in phase " + phase);
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
        using var result = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        return await http.GetByteArrayAsync(jobPath + "/results/result", result.Token);
    }

    private static void Save(string path, byte[] data)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temporary, data); File.Move(temporary, path, overwrite: true); }
        finally { File.Delete(temporary); }
    }

    private static double Ra(int hours, int minutes, double seconds) => (hours + minutes / 60d + seconds / 3600d) * 15;
    private static double Dec(int sign, int degrees, int minutes, double seconds) => sign * (degrees + minutes / 60d + seconds / 3600d);
    private static void Write(string value, TextWriter? log) { Console.WriteLine(value); log?.WriteLine(value); }
}
