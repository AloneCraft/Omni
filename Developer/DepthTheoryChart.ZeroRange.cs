using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Verification;
using static System.Math;

namespace Omni.Developer;

/// <summary>保存済みの板間隔探索から、誤表示が0画素だった測定点とその上の範囲を集計する。</summary>
internal static partial class DepthTheoryChart
{
    // The searches stop once the bracket is within 1/256 of its upper side.
    const double FineSpacing = 1d / 256;
    const string FixedSampling = "fixed", PhaseSampling = "phase128";
    // These two runs predate the H2 D32 ray fix. Only the upper-range BRG samples are affected.
    static readonly string[] BeforeRayFix = { "20261221-073215-106", "20261221-074543-784" };

    sealed record ZeroPoint(double Gap, double Error, bool Zero, bool Separated, double Reversed, string Where);
    sealed record ZeroInput(string Path, string Run, bool BrgRequested, Observation Observed, ZeroPoint[] Points, string PhaseIdentity);
    internal sealed record ZeroRange(string State, double? FirstZero, string FirstZeroAt, double? FailBelow, double? FailBelowRate,
        string FailBelowAt, double? LargestFail, double? RangeLow, double? RangeHigh, int RangePoints, int ZeroPoints, int Points,
        double? LargestMeasured, int FailuresAboveZero, int ReversedPoints, int DepthDisagreements, double? EdgeGapRate, double? WidestRatio, bool Coarse);
    sealed record ZeroRow(ZeroInput[] Inputs, double? Step, string SearchState, ZeroRange Range, string Note);

    public static void WriteZeroRange(string output, IEnumerable<string> files)
    {
        var paths = files.Select(Path.GetFullPath).ToArray();
        if (paths.Length == 0) throw new ArgumentException("No scan inputs.");
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
            throw new InvalidDataException("Duplicate scan file.");
        string destination = NewFolder(output, paths);
        var before = paths.ToDictionary(p => p, FileHash);
        var inputs = new List<ZeroInput>();
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? device = null;
        foreach (string path in paths)
        {
            bool phase = Path.GetFileName(path).Equals("phase-scan.csv", StringComparison.OrdinalIgnoreCase);
            if (!phase && !Path.GetFileName(path).Equals("scan.csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected scan.csv or phase-scan.csv: " + path);
            string root = RunRoot(path);
            if (!DateTime.TryParseExact(File.ReadAllText(Path.Combine(root, "completed.txt")).Trim(), "O", Inv,
                    DateTimeStyles.RoundtripKind, out var end) || end.Kind != DateTimeKind.Utc)
                throw new InvalidDataException("Incomplete run: " + root);
            string info = File.ReadLines(Path.Combine(Path.GetDirectoryName(path)!, "device.txt")).First();
            var header = Regex.Match(info, @"^(.+) H2=True BRG=(True|False) timing=False metric=(?:E25|E05|E01)-v2-six$");
            if (!header.Success) throw new InvalidDataException("Expected a six-format H2 run: " + info);
            device ??= header.Groups[1].Value;
            if (device != header.Groups[1].Value) throw new InvalidDataException("Different Unity version or GPU: " + info);
            bool brg = bool.Parse(header.Groups[2].Value);
            var measured = new List<Observation>();
            var scans = new List<Scan>();
            if (phase) ReadPhase(path, measured, scans);
            else
            {
                Read(path, measured, scans);
                VerifySearch(path);
                if (roots.Add(root)) VerifyFixedFrames(root, brg);
            }
            var lines = GapLines(path);
            foreach (var observed in measured)
            {
                var scan = scans.SingleOrDefault(s => s.Method == observed.Method && s.Brg == observed.Brg && s.Distance == observed.Distance);
                // Gap zero is the control: one draw order is always wrong by construction.
                var points = scan == null ? [] : scan.Points.Where(p => p.Gap > 0).Select(p => new ZeroPoint(p.Gap, p.Error,
                    p.Front == 0 && p.Back == 0, p.Ties == 0 && p.Reversed == 0, p.Reversed, Path.GetFileName(root) + " " +
                    Path.GetRelativePath(root, path).Replace('\\', '/') + ":" + lines[(observed.Mode, p.Gap)])).ToArray();
                inputs.Add(new ZeroInput(path, Path.GetFileName(root), brg, observed, points,
                    phase ? PhaseIdentity(root, observed.Mode) : ""));
            }
        }
        var rows = inputs.GroupBy(i => (i.Observed.Phase, i.Observed.Distance, i.Observed.ViewScale, i.BrgRequested, i.Observed.Brg,
                i.Observed.Method, i.Observed.NearM, i.Observed.FarM, i.Observed.Shader))
            .Select(g => Summarize(g.ToArray())).OrderBy(r => r.Inputs[0].Observed.Distance)
            .ThenByDescending(r => r.Inputs[0].Observed.ViewScale ?? 1).ThenBy(r => r.Inputs[0].BrgRequested)
            .ThenBy(r => Array.IndexOf(new[] { 6, 0, 1, 7, 4, 5 }, r.Inputs[0].Observed.Method)).ToArray();
        if (paths.Any(p => FileHash(p) != before[p])) throw new InvalidDataException("An input changed while it was read.");
        Directory.CreateDirectory(destination);
        // Never put both sampling methods in one table.
        foreach (bool phase in new[] { false, true })
            WriteZeroCsv(Path.Combine(destination, phase ? "zero-phase128.csv" : "zero-fixed.csv"),
                rows.Where(r => r.Inputs[0].Observed.Phase == phase));
        using (var csv = new StreamWriter(Path.Combine(destination, "sources.csv")))
        {
            csv.WriteLine("source,sha256");
            foreach (string path in paths) Csv(csv, path, before[path]);
        }
        File.WriteAllText(Path.Combine(destination, "index.html"), ZeroPage(rows, device!), new UTF8Encoding(false));
        Console.WriteLine($"{paths.Length} scans, {rows.Length} conditions: {string.Join(", ", rows.GroupBy(r => r.Range.State).OrderBy(g => g.Key).Select(g => g.Key + " " + g.Count()))}: {destination}");
    }

    static string NewFolder(string output, string[] paths)
    {
        string destination = Path.GetFullPath(output);
        if (File.Exists(destination) || Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
            throw new InvalidDataException("Output must be a new or empty folder: " + destination);
        string child = Path.TrimEndingDirectorySeparator(destination) + Path.DirectorySeparatorChar;
        if (paths.Any(p => child.StartsWith(RunRoot(p) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Output is inside a measurement: " + destination);
        return destination;
    }

    static string RunRoot(string path)
    {
        var folder = Directory.GetParent(path)!;
        if (folder.Parent?.Name == "grid") return folder.Parent.Parent!.FullName;
        return folder.Name is "E05" or "E01" ? folder.Parent!.FullName : folder.FullName;
    }

    static string FileHash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    static void VerifyFixedFrames(string root, bool brg)
    {
        string grid = Path.Combine(root, "grid");
        if (Directory.Exists(grid))
        {
            VerifyGridFrames(grid);
            return;
        }
        var batches = new Dictionary<string, List<int>>();
        foreach (string file in new[] { "scan.csv", "E05/scan.csv", "E01/scan.csv" }.Select(f => Path.Combine(root, f)).Where(File.Exists))
            foreach (var mode in File.ReadLines(file).Skip(1).GroupBy(l => l.Split(',')[0]))
            {
                if (!batches.TryGetValue(mode.Key, out var counts)) batches[mode.Key] = counts = new();
                counts.Add(mode.Count());
            }
        DepthReachReport.VerifyBatches(root, batches.ToDictionary(p => p.Key, p => p.Value.ToArray()), brg);
    }

    // Read validates pixel totals. Replay the recorded bounds as well, so an edited wrong-pixel count cannot create a 0% point.
    static void VerifySearch(string path)
    {
        string metric = Regex.Match(File.ReadLines(Path.Combine(Path.GetDirectoryName(path)!, "device.txt")).First(), "metric=(E25|E05|E01)-v2").Groups[1].Value;
        double threshold = Levels.Single(t => DepthErrorMetric.Name(t) == metric);
        var bounds = new Dictionary<string, (double Low, double High)>();
        int number = 1;
        foreach (string line in File.ReadLines(path).Skip(1))
        {
            number++;
            var c = line.Split(',');
            double gap = double.Parse(c[4], Inv);
            int overlap = int.Parse(c[5], Inv), front = int.Parse(c[9], Inv), back = int.Parse(c[10], Inv);
            var (low, high) = bounds.GetValueOrDefault(c[0], (0, double.NaN));
            if (c[14] is not ("ClearCodeLimit" or "EarlyClearMismatch"))
            {
                if (DepthErrorMetric.Average(overlap, front, back) <= threshold) high = gap;
                else low = gap;
            }
            if (!low.Equals(double.Parse(c[12], Inv)) || !high.Equals(double.Parse(c[13], Inv)) ||
                Abs(double.Parse(c[11], Inv) - double.Parse(c[6], Inv) / overlap) > 1e-12)
                throw new InvalidDataException($"Inconsistent search bounds or rates: {path}:{number}");
            bounds[c[0]] = (low, high);
        }
    }

    static Dictionary<(string Mode, double Gap), int> GapLines(string path)
    {
        var lines = new Dictionary<(string, double), int>();
        int number = 1;
        foreach (string line in File.ReadLines(path).Skip(1))
        {
            number++;
            var c = line.Split(',');
            lines.TryAdd((c[0], double.Parse(c[4], Inv)), number);
        }
        return lines;
    }

    // Different thresholds may share a population only when all 128 camera inputs agree.
    static string PhaseIdentity(string root, string mode)
    {
        var text = new StringBuilder(FileHash(Path.Combine(root, "phase-grid.csv")));
        foreach (string line in File.ReadLines(Path.Combine(root, "phase-points.csv")).Skip(1))
        {
            var c = line.Split(',');
            if (c[0] == mode && c[2] == "0") text.Append('\n').AppendJoin(',', c[3..4].Concat(c[6..12]));
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    static ZeroRow Summarize(ZeroInput[] inputs)
    {
        var first = inputs[0].Observed;
        string context = $"{first.Mode} {first.Distance:R} m {(inputs[0].BrgRequested ? "BRG" : "Renderer")}";
        if (inputs.GroupBy(i => i.Observed.Metric).Any(g => g.Count() > 1))
            throw new InvalidDataException("Repeated criterion for one condition: " + context);
        if (first.Phase ? inputs.Select(i => i.PhaseIdentity).Distinct().Count() != 1 : inputs.Select(i => i.Run).Distinct().Count() != 1)
            throw new InvalidDataException("Different runs or camera positions cannot be combined: " + context);
        var merged = new SortedDictionary<double, ZeroPoint>();
        foreach (var point in inputs.SelectMany(i => i.Points))
            if (!merged.TryAdd(point.Gap, point) && (merged[point.Gap].Error != point.Error || merged[point.Gap].Reversed != point.Reversed))
                throw new InvalidDataException($"Conflicting results at {point.Gap:R} m: {merged[point.Gap].Where} / {point.Where}");
        string states = string.Join(" ", inputs.Select(i => i.Observed.Metric + "=" + i.Observed.State));
        string? unavailable = inputs.Select(i => i.Observed.State).FirstOrDefault(s =>
            s is not ("Bracketed" or "FloatInputLimit" or "NonMonotonic" or "Incomplete"));
        var range = Range(merged.Values.ToArray(), unavailable, inputs.All(i => i.Observed.State == "FloatInputLimit"));
        double? step = first.Theory / (1 - 2 * Levels.Single(t => DepthErrorMetric.Name(t) == first.Metric));
        string note = range.State switch
        {
            "Range" => range.Coarse
                ? $"測定点の間隔が粗い（隣との比は最大 {range.WidestRatio!.Value.ToString("G4", Inv)} 倍、下端の直下は {(range.EdgeGapRate!.Value * 100).ToString("G3", Inv)}%）。範囲は測定点の間では未確認"
                : "離散した測定点での結果。範囲は測定点の間では未確認",
            "SinglePoint" => "0%は1点だけ。範囲は未確認",
            "InputLimit" => "入力座標で表せる最小のすき間ですでに0%。これより小さい境界は測定不能",
            "NoLowerFailure" => "測定した最小のすき間ですでに0%。下端は未測定で、範囲は測定点の間では未確認",
            "NoZeroPoint" => "測定したすき間に0%の点なし。これより大きいすき間は未測定",
            _ => "測定不能"
        };
        if (inputs.Any(i => BeforeRayFix.Contains(i.Run)) && first.Brg && first.Method == 5 && first.Distance > 3e28)
            note += "。視線判定の修正前の記録";
        // Colours decide the result. The saved depths are an independent observation.
        if (range.DepthDisagreements > 0) note += $"。色と保存深度の判定が違う測定点 {range.DepthDisagreements} 件";
        return new ZeroRow(inputs, step, states, range, note);
    }

    /// <summary>誤表示が残った最大の測定点より上だけを0%の範囲とし、測定点の間は補わない。</summary>
    static ZeroRange Range(ZeroPoint[] points, string? unavailable, bool inputLimit)
    {
        if (unavailable != null)
            return new ZeroRange(unavailable, null, "", null, null, "", null, null, null, 0, 0, points.Length,
                points.LastOrDefault()?.Gap, 0, 0, 0, null, null, false);
        var zero = Array.Find(points, p => p.Zero);
        var below = zero == null ? null : points.LastOrDefault(p => p.Gap < zero.Gap);
        var fail = points.LastOrDefault(p => !p.Zero);
        var above = points.Where(p => fail == null || p.Gap > fail.Gap).ToArray();
        double? edge = above.Length == 0 || fail == null ? null : (above[0].Gap - fail.Gap) / above[0].Gap;
        double? widest = above.Length < 2 ? null : above.Zip(above.Skip(1)).Max(p => p.Second.Gap / p.First.Gap);
        string state = above.Length == 0 ? "NoZeroPoint" : inputLimit && fail == null ? "InputLimit" :
            above.Length == 1 ? "SinglePoint" : fail == null ? "NoLowerFailure" : "Range";
        return new ZeroRange(state, zero?.Gap, zero?.Where ?? "", below?.Gap, below?.Error, below?.Where ?? "", fail?.Gap,
            above.FirstOrDefault()?.Gap, above.LastOrDefault()?.Gap, above.Length, points.Count(p => p.Zero), points.Length,
            points.LastOrDefault()?.Gap, zero == null ? 0 : points.Count(p => !p.Zero && p.Gap > zero.Gap),
            points.Count(p => p.Reversed > 0), points.Count(p => p.Zero != p.Separated), edge, widest, edge > FineSpacing || widest > 1 + FineSpacing);
    }

    static void WriteZeroCsv(string path, IEnumerable<ZeroRow> rows)
    {
        using var csv = new StreamWriter(path);
        csv.WriteLine("sampling,distanceM,viewScale,brgRequested,brg,method,state,firstZeroGapM,failBelowGapM,failBelowMeanError,largestFailGapM,rangeLowM,rangeHighM,rangePoints,zeroPoints,points,largestMeasuredGapM,failuresAboveFirstZero,reversedPoints,depthDisagreements,edgeGapRate,widestAdjacentRatio,coarse,stepM,firstZeroOverStep,rangeHighOverStep,shader,nearM,farM,searchStates,firstZeroAt,failBelowAt,note,sources");
        foreach (var r in rows)
        {
            var o = r.Inputs[0].Observed;
            var z = r.Range;
            Csv(csv, o.Phase ? PhaseSampling : FixedSampling, o.Distance, o.ViewScale, r.Inputs[0].BrgRequested, o.Brg, Methods[o.Method],
                z.State, z.FirstZero, z.FailBelow, z.FailBelowRate, z.LargestFail, z.RangeLow, z.RangeHigh, z.RangePoints, z.ZeroPoints, z.Points,
                z.LargestMeasured, z.FailuresAboveZero, z.ReversedPoints, z.DepthDisagreements, z.EdgeGapRate, z.WidestRatio, z.Coarse, r.Step, z.FirstZero / r.Step,
                z.RangeHigh / r.Step, o.Shader, o.NearM, o.FarM, r.SearchState, z.FirstZeroAt, z.FailBelowAt, r.Note,
                string.Join(" | ", r.Inputs.Select(i => i.Path)));
        }
    }

    static string ZeroPage(ZeroRow[] rows, string device)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        static string F(double? n) => n?.ToString("G6", Inv) ?? "—";
        var page = new StringBuilder("""
<!doctype html><html lang="ja"><meta charset="utf-8"><title>誤表示0%の測定範囲</title>
<style>body{margin:32px auto;max-width:1500px;padding:0 24px;font:15px/1.7 system-ui,sans-serif;color:#15293b}
.scroll{overflow:auto}table{border-collapse:collapse;font-size:13px;font-variant-numeric:tabular-nums}
th,td{padding:5px 10px;border-bottom:1px solid #dae2e9;text-align:right;white-space:nowrap}td:last-child{text-align:left}</style>
<h1>誤表示0%の測定範囲</h1>
<p>両方の描画順で誤表示が0画素だった測定点を0%とします。範囲は、誤表示が残った最大の測定点より大きいすき間だけを数えます。測定点の間と、最大の測定点より大きいすき間は未確認です。長さの単位は m です。</p>
""");
        page.Append("<p>").Append(E(device)).Append("</p>");
        foreach (bool phase in new[] { false, true })
        {
            var set = rows.Where(r => r.Inputs[0].Observed.Phase == phase).ToArray();
            page.Append(phase ? "<h2>128地点の統計</h2><p>128地点すべてで0画素のときだけ0%とします。固定位置の結果とは比べられません。</p>"
                : "<h2>固定位置</h2><p>1つの位置の結果です。深度番号の境目との位置関係に左右されるため、精度の統計には使えません。</p>");
            if (set.Length == 0)
            {
                page.Append("<p>入力なし</p>");
                continue;
            }
            page.Append("<div class=\"scroll\"><table><tr><th>距離<th>倍率<th>H2の経路<th>方式<th>判定<th>0%の最小<th>直下の誤表示点<th>その誤表示率<th>0%が続いた最大<th>0%の点数 / 測定点<th>最大の測定点<th>理論1刻み<th>注意</tr>");
            foreach (var r in set)
            {
                var o = r.Inputs[0].Observed;
                var z = r.Range;
                string state = z.State switch
                {
                    "Range" => "範囲あり", "SinglePoint" => "1点のみ", "NoZeroPoint" => "0%は未測定", "InputLimit" => "入力座標の限界",
                    "NoLowerFailure" => "下端は未測定", "FarClip" => "遠クリップ", "ClearCodeLimit" => "背景値と衝突", _ => z.State
                };
                page.Append("<tr>");
                foreach (string cell in new[] { F(o.Distance), F(o.ViewScale), r.Inputs[0].BrgRequested ? "BRG" : "Renderer",
                    Methods[o.Method] + (r.Inputs[0].BrgRequested && !o.Brg ? "（Renderer）" : ""), state,
                    z.State == "InputLimit" ? F(z.FirstZero) + " 以下" : F(z.FirstZero), F(z.FailBelow),
                    z.FailBelowRate is { } rate ? (rate * 100).ToString("G4", Inv) + "%" : "—", F(z.RangeHigh),
                    z.ZeroPoints + " / " + z.Points, F(z.LargestMeasured), F(r.Step), r.Note })
                    page.Append("<td>").Append(E(cell));
                page.Append("</tr>\n");
            }
            page.Append("</table></div>");
        }
        return page.Append("<p><a href=\"zero-fixed.csv\">固定位置 CSV</a>　<a href=\"zero-phase128.csv\">128地点 CSV</a>　<a href=\"sources.csv\">元データ</a></p></html>\n").ToString();
    }
}
