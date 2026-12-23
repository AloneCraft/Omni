using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Verification;

namespace Omni.Developer;

/// <summary>位相別の測定を再集計し、E25 の探索区間を照合して表示する。</summary>
internal static class DepthPhaseReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string ScanHeader = "mode,brg,iteration,requestedGapM,actualGapM,positions,uniquePackets,uniqueGpuDepths,mean,weighted,median,best,worst,p90,p95,p99,variance,failM,passM,state";
    private const string PointHeader = "mode,brg,iteration,sample,requestedGapM,actualGapM,cameraXM,distanceM,packetX,packetY,packetZ,packetW,frontDepthBits,overlap,frontFirstWrong,backFirstWrong,ordered,ties,reversed,average,lastReceipt";

    private sealed record Row(string Source, Dictionary<string,string> Fields)
    {
        public string this[string key] => Fields[key];
        public double Number(string key, bool allowNaN = false)
        {
            if (!double.TryParse(this[key], NumberStyles.Float, Inv, out var n) ||
                !(double.IsFinite(n) || allowNaN && double.IsNaN(n)))
                throw new InvalidDataException($"{Source}: invalid {key}");
            return n;
        }
        public int Int(string key) => int.TryParse(this[key], NumberStyles.Integer, Inv, out int n)
            ? n : throw new InvalidDataException($"{Source}: invalid {key}");
        public void Verify(string key, double expected)
        {
            double actual = Number(key, double.IsNaN(expected));
            if (double.IsNaN(expected) ? !double.IsNaN(actual) :
                Math.Abs(actual - expected) > 1e-12 * Math.Max(1, Math.Abs(expected)))
                throw new InvalidDataException($"{Source}: {key}={this[key]}, expected {expected.ToString("R", Inv)}");
        }
        public (float,float,float,float) Packet => ((float)Number("packetX"), (float)Number("packetY"),
            (float)Number("packetZ"), (float)Number("packetW"));
    }

    private sealed record Result(string Run, string Device, bool H2, string Mode, bool Brg,
        int Iteration, double Requested, double Actual, DepthPhaseSummary Stats,
        double Fail, double Pass, string State, int DepthKinds, int Packets, double[] Errors,
        DepthPhaseGrid? Grid);

    private static int IdealSurfaceBits(double center, DepthPhaseGrid grid) =>
        IdealSurfaceBits(center, grid, grid.PieceBins);

    private static int IdealSurfaceBits(double center, DepthPhaseGrid grid, int bins)
    {
        double surface = center - .5 * (double).02f * (grid.Distance / 50000d);
        double code = 1056964608d * Math.Log(surface / grid.Near) / Math.Log(grid.Far / grid.Near);
        if (bins!=0)
        {
            double n=DepthDistribution.Piece(grid.Near,bins);
            code=DepthDistribution.Codes*(DepthDistribution.Piece(surface,bins)-n)/
                (DepthDistribution.Piece(grid.Far,bins)-n);
        }
        return 0x3f800000 - (int)Math.Floor(Math.Clamp(code, 0d, 1056964608d) + .5);
    }

    private static Row[] Read(string path, string header)
    {
        using var reader = File.OpenText(path);
        if (reader.ReadLine() != header) throw new InvalidDataException("Unexpected header: " + path);
        string[] names = header.Split(',');
        var rows = new List<Row>();
        while (reader.ReadLine() is string line)
        {
            string[] values = line.Split(',');
            string source = $"{path}:{rows.Count + 2}";
            if (values.Length != names.Length) throw new InvalidDataException("Invalid row: " + source);
            rows.Add(new Row(source, names.Zip(values).ToDictionary(p => p.First, p => p.Second)));
        }
        return rows.ToArray();
    }

    internal sealed record PlatePoint(double Gap, double Error, double Front, double Back, double Ordered,
        double Ties, double Reversed);
    internal record Endpoint(string Mode, bool Brg, DepthPhaseGrid? Grid, double Threshold,
        double? Low, double? High, string State, PlatePoint[]? Points = null);

    internal static List<Endpoint> ReadVerifiedEndpoints(string path)
    {
        var endpoints = new List<Endpoint>();
        Process(Path.GetDirectoryName(Path.GetFullPath(path))!, [path], false, endpoints);
        return endpoints;
    }

    public static void Write(string output, IEnumerable<string> files, bool compare = false)
        => Process(output, files, compare, null);

    private static void Process(string output, IEnumerable<string> files, bool compare, List<Endpoint>? endpoints)
    {
        var paths = files.Select(Path.GetFullPath).ToArray();
        if (paths.Length == 0) throw new ArgumentException("No phase-scan.csv inputs.");
        string destination = Path.GetFullPath(output);
        bool named = Path.GetExtension(destination).ToLowerInvariant() is ".csv" or ".html";
        string csv = named ? Path.ChangeExtension(destination, ".csv") : Path.Combine(destination, "phase-comparison.csv");
        string html = named ? Path.ChangeExtension(destination, ".html") : Path.Combine(destination, "index.html");
        var runs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<Result>();
        var limits = new List<(string Run, string Mode, bool Brg, string State)>();
        var orderRows = new List<string> { "run,h2,mode,brg,iteration,actualGapM,mean,frontFirstWrongRate,backFirstWrongRate,orderedRate,tieRate,reversedRate,depthPredictedMean,disagreeingPositions" };
        var rounding = new List<string> { "run,brg,iteration,sample,distanceM,gapM,predictedTie,measuredTies,overlap,allPixelsMatch" };
        var frontCodes = new List<string> { "run,brg,iteration,sample,cameraXM,centerM,frontSurfaceM,gapM,idealFrontBits,firstPixelBits,deltaBits,ties,overlap" };
        var lawDeltas = new List<(string Run,bool Brg,int Grid,int Bins,long Delta)>();
        var pairCodes = new List<string> { "run,brg,iteration,sample,gapM,idealFront,idealBack,actualFront,actualBack,frontDelta,backDelta,idealSeparation,actualSeparation,pixels" };
        var positions = new Dictionary<(int Triple,string Mode,int Index),(double X,(float,float,float,float) Packet,int Area)>();
        string? device = null;
        double? selectedThreshold = null;
        foreach (string path in paths)
        {
            string root = Path.GetDirectoryName(path)!;
            string run = Path.GetFileName(root);
            if (!Path.GetFileName(path).Equals("phase-scan.csv", StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(run, @"^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$") || !runs.Add(run))
                throw new InvalidDataException("Invalid or duplicate phase run: " + path);
            foreach (string target in new[] {csv, html})
                if (Path.GetDirectoryName(target)!.Equals(root, StringComparison.OrdinalIgnoreCase) &&
                    new[] {"phase-scan.csv", "phase-points.csv", "phase-depth-pairs.csv", "completed.txt", "device.txt"}
                        .Contains(Path.GetFileName(target), StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException("Output overlaps phase evidence.");
            string marker = File.ReadAllText(Path.Combine(root, "completed.txt")).Trim();
            if (!DateTime.TryParseExact(marker, "O", Inv, DateTimeStyles.RoundtripKind, out var end) ||
                end.Kind != DateTimeKind.Utc) throw new InvalidDataException("Incomplete run: " + root);
            string info = File.ReadLines(Path.Combine(root, "device.txt")).First();
            var match = Regex.Match(info, @"^(.+) H2=(True|False) BRG=(True|False) timing=False metric=E25-v2$");
            double threshold = info.EndsWith(" metric=E05-v2-six",StringComparison.Ordinal) ? DepthErrorMetric.Practical :
                info.EndsWith(" metric=E01-v2-six",StringComparison.Ordinal) ? DepthErrorMetric.HighQuality : DepthErrorMetric.Primary;
            selectedThreshold ??= threshold;
            if (threshold != selectedThreshold) throw new InvalidDataException("Mixed phase thresholds");
            bool six = info.EndsWith($" metric={DepthErrorMetric.Name(threshold)}-v2-six", StringComparison.Ordinal);
            if (six)
            {
                if (compare || !info.Contains(" H2=True ")) throw new InvalidDataException("Incompatible phase run");
                match = Regex.Match(info, @"^(.+) H2=(True) BRG=(True|False) timing=False metric=(?:E25|E05|E01)-v2-six$");
            }
            if (!match.Success) throw new InvalidDataException("Unexpected phase configuration: " + info);
            device ??= match.Groups[1].Value;
            if (device != match.Groups[1].Value) throw new InvalidDataException("Different device: " + info);
            bool h2 = bool.Parse(match.Groups[2].Value), requestedBrg = bool.Parse(match.Groups[3].Value);
            Row[] scans = Read(path, ScanHeader), points = Read(Path.Combine(root, "phase-points.csv"), PointHeader);
            string pairPath = Path.Combine(root, "phase-depth-pairs.csv");
            var pairs = File.Exists(pairPath) ? Read(pairPath,"iteration,sample,frontBits,backBits,pixels")
                .GroupBy(row => (row.Int("iteration"),row.Int("sample")))
                .ToDictionary(group => group.Key,group => group.ToArray()) : null;
            var used = new HashSet<Row>();
            DepthPhaseGrid[]? grids;
            if (endpoints != null && !six) throw new InvalidDataException("Chart requires a six-mode phase scan with a recorded distance");
            try { grids = six ? DepthPhaseGrid.ReadRun(root, requestedBrg) : null; }
            catch (Exception e) when (e is FormatException or OverflowException)
            {
                throw new InvalidDataException($"Invalid phase evidence in {run}: {e.Message}", e);
            }
            if (endpoints != null && grids!.Any(g => g is { PieceBins: > 0 }))
                throw new InvalidDataException($"Piecewise phase grid in {run}. Use depth-phase for approximation trials.");
            if (grids != null)
                for (int i = 0; i < grids.Length; i++)
                {
                    var mode = DepthPhaseGrid.Modes[i];
                    if (grids[i]?.State == "Ready") continue;
                    endpoints?.Add(new Endpoint(mode,requestedBrg && !mode.StartsWith("standard",StringComparison.Ordinal),
                        grids[i],threshold,null,null,grids[i]?.State ?? "FormatUnavailable"));
                    limits.Add((run, mode, requestedBrg && !mode.StartsWith("standard", StringComparison.Ordinal),
                        grids[i]?.State ?? "FormatUnavailable"));
                }
            string[] modes = grids == null ? new[] {"standard", "d24", "d32"} :
                grids.Where(g => g?.State == "Ready").Select(g => g.Mode).ToArray();
            if (modes.Length == 0) throw new InvalidDataException("No measurable phase data");
            foreach (string mode in modes)
            {
                var grid = grids?.Single(g => g?.Mode == mode);
                Row[] steps = scans.Where(r => r["mode"] == mode).OrderBy(r => r.Int("iteration")).ToArray();
                if (steps.Length < 2 || steps.Length > 32) throw new InvalidDataException("Invalid steps: " + root);
                var replay = new DepthPhaseReplay(threshold);
                var series = endpoints == null ? null : new List<PlatePoint>();
                for (int step = 0; step < steps.Length; step++)
                {
                    Row s = steps[step];
                    bool brg = requestedBrg && !mode.StartsWith("standard", StringComparison.Ordinal);
                    if (replay.Finished || s.Int("iteration") != step || s["brg"] != brg.ToString())
                        throw new InvalidDataException("Invalid sequence: " + s.Source);
                    Row[] samples = points.Where(p => p["mode"] == mode && p.Int("iteration") == step)
                        .OrderBy(p => p.Int("sample")).ToArray();
                    if (samples.Length != 128) throw new InvalidDataException("Missing points: " + s.Source);
                    var errors = new double[128];
                    var overlaps = new int[128];
                    double frontMean = 0, backMean = 0, separated = 0, tied = 0, inverted = 0;
                    int disagreements = 0;
                    var packets = new HashSet<(float,float,float,float)>();
                    var depths = new HashSet<int>();
                    for (int i = 0; i < samples.Length; i++)
                    {
                        Row p = samples[i];
                        if (!used.Add(p) || p.Int("sample") != i || p["brg"] != s["brg"])
                            throw new InvalidDataException("Invalid point: " + p.Source);
                        p.Verify("requestedGapM", s.Number("requestedGapM"));
                        p.Verify("actualGapM", s.Number("actualGapM"));
                        int area = p.Int("overlap"), a = p.Int("frontFirstWrong"), b = p.Int("backFirstWrong");
                        int ordered = p.Int("ordered"), ties = p.Int("ties"), reversed = p.Int("reversed");
                        if (area < 100 || area > 1280 * 720 || ordered < 0 || ties < 0 || reversed < 0 ||
                            (long)ordered + ties + reversed != area || step == 0 &&
                            (ordered != 0 || reversed != 0 || a != area || b != 0))
                            throw new InvalidDataException("Invalid counts: " + p.Source);
                        errors[i] = DepthErrorMetric.Average(area, a, b);
                        overlaps[i] = area;
                        // Keep measured colour outcomes independent of the single-plate depth prediction.
                        double weight = 1d / area / errors.Length;
                        frontMean += a * weight;
                        backMean += b * weight;
                        separated += ordered * weight;
                        tied += ties * weight;
                        inverted += reversed * weight;
                        if (a != ties + reversed || b != reversed) disagreements++;
                        p.Verify("average", errors[i]);
                        double distance = p.Number("distanceM");
                        if (grid != null)
                        {
                            if (!grid.Matches(i, p.Number("cameraXM"), distance))
                                throw new InvalidDataException("Phase position mismatch: " + p.Source);
                        }
                        else p.Verify("distanceM", 50000d - (float)p.Number("cameraXM"));
                        if (compare && (float)p.Number("cameraXM") != (i-63.5f)*.421173f)
                            throw new InvalidDataException("Unexpected phase position: " + p.Source);
                        if (mode == "d32" && h2 && step > 0)
                        {
                            // Hypothesis for the LargeWorld plate only. Model the first loss
                            // of precision in metres or after conversion to local mesh units.
                            double unit = brg ? (double).02f * ((grid?.Distance ?? 50000d) / 50000d) : 1d;
                            bool predictedTie = (float)(distance / unit) == (float)((distance + p.Number("actualGapM")) / unit);
                            bool matches = predictedTie ? ties == area : ordered == area;
                            rounding.Add(FormattableString.Invariant($"{run},{brg},{step},{i},{distance:R},{p.Number("actualGapM"):R},{predictedTie},{ties},{area},{matches}"));
                        }
                        if (compare)
                        {
                            var key = ((runs.Count-1)/3, mode, i);
                            var value = (p.Number("cameraXM"), p.Packet, area);
                            if (!positions.TryAdd(key,value) && positions[key]!=value)
                                throw new InvalidDataException("Different camera or coverage: " + p.Source);
                        }
                        packets.Add(p.Packet);
                        int frontBits = p.Int("frontDepthBits");
                        depths.Add(frontBits);
                        if (pairs != null && h2 && mode == "d32")
                        {
                            if (!pairs.Remove((step,i),out var group))
                                throw new InvalidDataException("Missing depth pairs: " + p.Source);
                            var seen = new HashSet<(int,int)>();
                            long correct = 0, equal = 0, invertedPixels = 0;
                            foreach (var pair in group)
                            {
                                int f = pair.Int("frontBits"), rear = pair.Int("backBits"), pixels = pair.Int("pixels");
                                if (pixels <= 0 || !seen.Add((f,rear)) ||
                                    f is < 0x00800000 or > 0x3f800000 || rear is < 0x00800000 or > 0x3f800000)
                                    throw new InvalidDataException("Invalid depth pair: " + pair.Source);
                                if (f > rear) correct += pixels;
                                else if (f == rear) equal += pixels;
                                else invertedPixels += pixels;
                                if (grid != null && endpoints == null)
                                {
                                    double gap = p.Number("actualGapM");
                                    int front = IdealSurfaceBits(distance,grid);
                                    int back = IdealSurfaceBits(distance+gap,grid);
                                    pairCodes.Add(FormattableString.Invariant($"{run},{brg},{step},{i},{gap:R},{front},{back},{f},{rear},{f-front},{rear-back},{front-back},{f-rear},{pixels}"));
                                }
                            }
                            if (correct != ordered || equal != ties || invertedPixels != reversed ||
                                !seen.Any(pair => pair.Item1 == frontBits))
                                throw new InvalidDataException("Inconsistent depth pairs: " + p.Source);
                        }
                        if (h2 && mode == "d32" && grid != null)
                        {
                            // Use each control position once, independent of the gap search path.
                            if (step==0)
                                foreach (int bins in new[]{0,8,16})
                                    lawDeltas.Add((run,brg,grid.PieceBins,bins,(long)frontBits-IdealSurfaceBits(distance,grid,bins)));
                            if (endpoints != null) continue;
                            // The first overlapping pixel samples the near face of the scaled unit cube.
                            double surface = distance - .5 * (double).02f * (grid.Distance / 50000d);
                            int ideal = IdealSurfaceBits(distance,grid);
                            frontCodes.Add(FormattableString.Invariant($"{run},{brg},{step},{i},{p.Number("cameraXM"):R},{distance:R},{surface:R},{p.Number("actualGapM"):R},{ideal},{frontBits},{(long)frontBits-ideal},{ties},{area}"));
                        }
                    }
                    var stats = DepthPhaseSummary.Calculate(errors, overlaps);
                    s.Verify("positions", stats.Count);
                    s.Verify("uniquePackets", packets.Count);
                    s.Verify("uniqueGpuDepths", depths.Count);
                    if (packets.Count != 128 || (six ? depths.Contains(0) : depths.Count != 128))
                        throw new InvalidDataException("Invalid packets or GPU depths: " + s.Source);
                    foreach (var (key, value) in new[] {("mean",stats.Mean), ("weighted",stats.Weighted),
                        ("median",stats.Median), ("best",stats.Best), ("worst",stats.Worst), ("p90",stats.P90),
                        ("p95",stats.P95), ("p99",stats.P99), ("variance",stats.Variance)})
                        s.Verify(key, value);
                    double actual = s.Number("actualGapM"), requested = s.Number("requestedGapM");
                    series?.Add(new PlatePoint(actual,stats.Mean,frontMean,backMean,separated,tied,inverted));
                    orderRows.Add(FormattableString.Invariant($"{run},{h2},{mode},{brg},{step},{actual:R},{stats.Mean:R},{frontMean:R},{backMean:R},{separated:R},{tied:R},{inverted:R},{tied * .5 + inverted:R},{disagreements}"));
                    double fail = s.Number("failM"), pass = s.Number("passM",true);
                    string state = s["state"];
                    try
                    {
                        replay.Verify(step,actual,stats.Mean,fail,pass,state,
                            mode.StartsWith("standard",StringComparison.Ordinal),grid?.Distance ?? 50000);
                    }
                    catch (FormatException e) { throw new InvalidDataException($"{s.Source}: {e.Message}", e); }
                    results.Add(new Result(run, device, h2, mode, brg, step, requested, actual, stats,
                        fail, pass, state, depths.Count, packets.Count, errors, grid));
                }
                if (!replay.Finished) throw new InvalidDataException("Unfinished search: " + root);
                var last = results[^1];
                endpoints?.Add(new Endpoint(mode,last.Brg,grid,threshold,last.Fail,last.Pass,last.State,series!.ToArray()));
            }
            if (pairs?.Count > 0 || used.Count != points.Length || scans.Any(s => !modes.Contains(s["mode"])))
                throw new InvalidDataException("Unexpected phase rows: " + root);
            if (grids != null)
            {
                // Each format starts with one attachment check. Clipped geometry has no
                // subsequent draws. Other limits have one four-draw control without a point row.
                var counts = new Dictionary<string,int>();
                var receipts = new Dictionary<string,int[]>();
                int frame = 0;
                foreach (string line in File.ReadLines(Path.Combine(root,"formats.csv")).Skip(1))
                {
                    string mode = line.Split(',')[0];
                    var grid = grids.SingleOrDefault(g => g?.Mode == mode);
                    if (grid == null) continue;
                    int[] ids = grid.State switch
                    {
                        "Ready" => points.Where(p => p["mode"] == mode).OrderBy(p => p.Int("iteration"))
                            .ThenBy(p => p.Int("sample")).Select(p => p.Int("lastReceipt")).ToArray(),
                        "FarClip" => Array.Empty<int>(),
                        _ => new[] { frame + 5 }
                    };
                    counts.Add(mode,ids.Length);
                    receipts.Add(mode,ids);
                    frame += 1 + 4 * ids.Length;
                }
                DepthReachReport.VerifyFrames(root,counts,requestedBrg,receipts);
            }
        }
        if (endpoints != null)
        {
            // Older approximation trials kept both the H2 packet tag and the H2 sampling grid.
            // A disjoint, uniformly closer alternative is a conflict, not proof of which shader ran.
            foreach (var control in lawDeltas.GroupBy(v => v.Run))
            {
                var h2 = control.Where(v => v.Bins == 0).Select(v => Math.Abs(v.Delta)).ToArray();
                if (h2.Length != DepthPhaseGrid.Count)
                    throw new InvalidDataException("Incomplete D32 control positions: " + control.Key);
                foreach (var alternative in control.Where(v => v.Bins != 0).GroupBy(v => v.Bins))
                    if (alternative.Max(v => Math.Abs(v.Delta)) < h2.Min())
                        throw new InvalidDataException($"Ambiguous H2 evidence in {control.Key}: D32 controls fit {alternative.Key} segments more closely. Use depth-phase to inspect the recorded codes.");
            }
            return;
        }
        var effects = compare ? CompareEffects(paths,results) : (Html:"",Csv:new List<string>());
        Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
        if (compare) File.WriteAllLines(Path.ChangeExtension(csv, ".effects.csv"), effects.Csv);
        static string N(double n) => n.ToString("R", Inv);
        var lines = results.Select(r => string.Join(",", new[] {r.Run, r.H2.ToString(), r.Mode, r.Brg.ToString(),
            r.Iteration.ToString(Inv), N(r.Requested), N(r.Actual), r.Stats.Count.ToString(Inv),
            r.Packets.ToString(Inv), r.DepthKinds.ToString(Inv), N(r.Stats.Mean), N(r.Stats.Weighted),
            N(r.Stats.Median), N(r.Stats.Best), N(r.Stats.Worst), N(r.Stats.P90), N(r.Stats.P95),
            N(r.Stats.P99), N(r.Stats.Variance), N(r.Fail), N(r.Pass), r.State,
            N(r.Grid?.Distance ?? 50000d), r.Grid == null ? "" : N(Math.Pow(2,r.Grid.Log2Scale)),
            r.Grid == null ? "" : N(r.Grid.Step), DepthErrorMetric.Name(selectedThreshold!.Value),
            r.Mode.StartsWith('d') ? r.Grid?.PieceBins.ToString(Inv) ?? "" : ""}));
        File.WriteAllLines(csv, lines.Prepend("run,h2,mode,brg,iteration,requestedGapM,actualGapM,positions,uniquePackets,uniqueGpuDepths,mean,weighted,median,best,worst,p90,p95,p99,variance,failM,passM,state,distanceM,viewScale,stepM,metric,gridPieceBins"));
        File.WriteAllLines(Path.ChangeExtension(csv, ".orders.csv"), orderRows);
        File.WriteAllLines(Path.ChangeExtension(csv, ".rounding.csv"),rounding);
        File.WriteAllLines(Path.ChangeExtension(csv, ".front-codes.csv"),frontCodes);
        var fits = lawDeltas.GroupBy(v=>(v.Run,v.Brg,v.Grid,v.Bins)).Select(g=>FormattableString.Invariant(
            $"{g.Key.Run},{g.Key.Brg},{g.Key.Grid},{g.Key.Bins},{g.Count()},{g.Min(v=>v.Delta)},{g.Max(v=>v.Delta)},{g.Average(v=>Math.Abs(v.Delta)):R}"));
        File.WriteAllLines(Path.ChangeExtension(csv, ".laws.csv"),fits.Prepend(
            "run,brg,gridPieceBins,referencePieceBins,positions,minDelta,maxDelta,meanAbsoluteDelta"));
        File.WriteAllLines(Path.ChangeExtension(csv, ".pair-codes.csv"),pairCodes);
        var ratios = Ratios(results).Select(p => FormattableString.Invariant(
            $"{p.A.Run},{p.A.Brg},{p.A.Grid!.Distance:R},{Math.Pow(2,p.A.Grid.Log2Scale):R},{p.A.Mode},{p.B.Mode},{p.Low:R},{p.High:R},{Math.Log2(p.Low):R},{Math.Log2(p.High):R},{p.A.Grid.PieceBins}"));
        File.WriteAllLines(Path.ChangeExtension(csv, ".ratios.csv"),ratios.Prepend(
            "run,brg,distanceM,viewScale,from,to,ratioLow,ratioHigh,bitsLow,bitsHigh,gridPieceBins"));
        File.WriteAllText(html, Render(results, device!, Path.GetFileName(csv), effects.Html, limits, selectedThreshold!.Value), new UTF8Encoding(false));
        Console.WriteLine($"{runs.Count} phase runs verified: {html} {csv}");
    }

    // Each triple is explicitly supplied in historical, H2, H2 with position residual order.
    // The H2 flag alone does not identify which revision of the geometry path was measured.
    static (string Html, List<string> Csv) CompareEffects(string[] paths, List<Result> results)
    {
        if (paths.Length % 3 != 0)
            throw new ArgumentException("Expected legacy, H2 baseline and H2 corrected scans for each path.");
        var lines = new List<string> { "brg,mode,change,fromRun,toRun,fromFailM,fromPassM,toFailM,toPassM,passRatio,passBits,commonGapM,fromMean,toMean,better,equal,worse" };
        var page = new StringBuilder("""
            <h2>深度方式と座標補正の比較</h2>
            <p>倍率は変更前の通過側のすき間を変更後の通過側で割った値。1倍を超えるほど小さなすき間を識別できます。固定位置での改善を保証するものではありません。</p>
            <p>従来 → H2 は写像・投影と符号化を含む方式全体の差です。補正前後は指定された測定順で区別します。D24 は座標補正の対象外です。誤表示率は各方式で共通の最初の正の板間隔について比較しました。</p>
            <p>位置別の帯は左から手前板までの距離が長い順です。青緑は誤表示率が下がった地点、灰は同じ地点、橙は上がった地点です。各地点にカーソルを合わせると値を確認できます。</p>
            <section><table><thead><tr><th>経路</th><th>比較</th><th>通過側のすき間</th><th>倍率</th><th>共通のすき間</th><th>平均誤表示率</th><th>改善 / 同じ / 悪化（地点）</th><th>128地点の変化</th></tr></thead><tbody>
            """);
        static string Mm(double x) => (1000*x).ToString("0.######",Inv) + " mm";
        for (int i=0; i<paths.Length; i+=3)
        {
            var roots = paths.Skip(i).Take(3).Select(p => Path.GetDirectoryName(p)!).ToArray();
            var ids = roots.Select(p => Path.GetFileName(p)).ToArray();
            var metadata = roots.Select(p => File.ReadAllLines(Path.Combine(p,"device.txt")).Skip(1).ToArray()).ToArray();
            if (metadata[0].Length!=3 || metadata.Skip(1).Any(rows => !rows.SequenceEqual(metadata[0])))
                throw new InvalidDataException("Different camera or materials: " + roots[0]);
            var series = ids.Select(id => results.Where(r => r.Run==id).ToArray()).ToArray();
            bool brg = series[0].First(r => r.Mode=="d32").Brg;
            for (int j=0; j<3; j++)
                if (series[j].Any(r => r.H2!=(j!=0) || r.Brg!=(brg && r.Mode!="standard")))
                    throw new InvalidDataException("Unexpected H2 or BRG configuration: " + roots[j]);
            var controls = series.Select(rows => rows.Where(r => r.Mode=="standard").ToArray()).ToArray();
            if (controls.Skip(1).Any(c => c.Length!=controls[0].Length ||
                c.Where((r,n) => r.Actual!=controls[0][n].Actual || !r.Errors.SequenceEqual(controls[0][n].Errors)).Any()))
                throw new InvalidDataException("Different standard control: "+roots[0]);
            foreach (var mode in new[] {"d24","d32"})
            {
                var groups = series.Select(rows => rows.Where(r => r.Mode==mode).ToArray()).ToArray();
                var last = groups.Select(g => g.Last()).ToArray();
                if (last.Any(r => r.State!="Bracketed" || !(r.Fail>0 && r.Fail<r.Pass)))
                    throw new InvalidDataException("E25 unresolved or irregular: "+mode);
                var first = groups.Select(g => g[1]).ToArray();
                if (first.Any(r => r.Actual!=first[0].Actual || r.Actual<=0))
                    throw new InvalidDataException("Different first probe: "+mode);
                foreach (var (a,b,code,label) in new[] {
                    (0,1,"encoding","従来 → H2（補正前）"),
                    (1,2,"geometry",mode=="d32" ? "H2 座標補正前 → 補正後" : "H2 対照再測定"),
                    (0,2,"combined","従来 → 現在の H2") })
                {
                    var x = last[a]; var y = last[b];
                    var u = first[a]; var v = first[b];
                    int better = u.Errors.Zip(v.Errors).Count(p => p.Second<p.First);
                    int worse = u.Errors.Zip(v.Errors).Count(p => p.Second>p.First);
                    int equal = u.Errors.Length-better-worse;
                    double ratio = x.Pass/y.Pass;
                    var strip = new StringBuilder("<svg viewBox='0 0 384 24' role='img' aria-label='地点ごとの変化' style='width:384px'>");
                    for (int n=0; n<u.Errors.Length; n++)
                    {
                        double before = u.Errors[n], after = v.Errors[n];
                        string colour = after<before ? "#087e83" : after>before ? "#c65316" : "#dbe2e8";
                        strip.Append(FormattableString.Invariant($"<rect x='{3*n}' y='0' width='3' height='24' fill='{colour}'><title>地点 {n}　{100*before:0.###}% → {100*after:0.###}%</title></rect>"));
                    }
                    strip.Append("</svg>");
                    lines.Add(FormattableString.Invariant($"{brg},{mode},{code},{x.Run},{y.Run},{x.Fail:R},{x.Pass:R},{y.Fail:R},{y.Pass:R},{ratio:R},{Math.Log2(ratio):R},{u.Actual:R},{u.Stats.Mean:R},{v.Stats.Mean:R},{better},{equal},{worse}"));
                    page.Append(FormattableString.Invariant($"<tr><td>{(brg ? "BRG" : "Renderer")} {mode.ToUpperInvariant()}</td><td>{label}</td><td><a href='#run-{x.Run}-{mode}'>{Mm(x.Pass)}</a> → <a href='#run-{y.Run}-{mode}'>{Mm(y.Pass)}</a></td><td>{ratio:0.###} 倍</td><td>{Mm(u.Actual)}</td><td>{u.Stats.Mean*100:0.###}% → {v.Stats.Mean*100:0.###}%</td><td>{better} / {equal} / {worse}</td><td>{strip}</td></tr>"));
                }
            }
        }
        return (page.Append("</tbody></table></section>").ToString(),lines);
    }

    private static IEnumerable<(Result A,Result B,double Low,double High)> Ratios(List<Result> results)
    {
        foreach (var group in results.Where(r => r.Grid != null && r.H2 && r.State == "Bracketed" &&
                     r.Fail > 0 && !r.Mode.StartsWith("standard",StringComparison.Ordinal))
                 .GroupBy(r => (r.Run,r.Brg,r.Grid!.Distance,r.Grid.Near,r.Grid.Far,r.Grid.Log2Scale)))
        {
            var byMode = group.ToDictionary(r => r.Mode);
            foreach (var (from,to) in new[]{("d16","d24"),("d24","d32"),("d16","d32")})
                if (byMode.TryGetValue(from,out var a) && byMode.TryGetValue(to,out var b))
                    yield return (a,b,a.Fail/b.Pass,a.Pass/b.Fail);
        }
    }

    private static string Render(List<Result> results, string device, string csv, string effects, List<(string Run, string Mode, bool Brg, string State)> limits, double threshold)
    {
        static string M(double n) => double.IsNaN(n) ? "未確定" : n >= 1000 ? (n / 1000).ToString("G7", Inv) + " km" :
            n >= 1 ? n.ToString("G7", Inv) + " m" : (n * 1000).ToString("0.######", Inv) + " mm";
        static string P(double n) => (n * 100).ToString("0.###", Inv) + "%";
        string Plot(double[] errors)
        {
            var points = errors.Select((v, i) => FormattableString.Invariant($"{i * 240d / (errors.Length - 1):0.##},{84 - 80 * v:0.##}"));
            return $"<svg viewBox='0 0 244 88' role='img' aria-label='128地点の誤表示率'><path d='M0 84H240 M0 {(84-80*threshold).ToString("0.##",Inv)}H240 M0 4H240' stroke='#cbd5e1' fill='none'/><polyline points='{string.Join(" ", points)}' stroke='#007c91' stroke-width='1.5' fill='none'/></svg>";
        }
        var page = new StringBuilder($$"""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>LargeWorld 位相別深度測定</title>
            <style>
            body{font:15px/1.65 system-ui,sans-serif;color:#183247;background:#f4f7fa;margin:3vw}
            h1,h2{line-height:1.3}h2{margin-top:2em}a{color:#12678c}section{overflow:auto}
            table{border-collapse:collapse;width:100%;background:white;font-variant-numeric:tabular-nums}
            th,td{padding:.6em .8em;text-align:right;white-space:nowrap;border-bottom:1px solid #d9e3eb}
            th{background:#16394d;color:white}th:first-child,td:first-child{text-align:left}
            small{display:block;color:#526979}svg{display:block;width:240px}details{margin:1em 0}
            </style><main><h1>LargeWorld ｜ 深度の位相別測定</h1>
            <p>各板間隔でカメラ位置を 128 地点変え、手前先・奥先の誤表示率を地点ごとに平均した。{{DepthErrorMetric.Name(threshold)}} は地点平均が {{P(threshold)}} 以下となる境界。失敗端点と通過端点は測定値に基づく。</p>
            <p>端点の平均は各端点における 128 地点の平均。画素加重平均は重複画素数で重み付けする。分位点は各地点を等しく扱う。グラフは左から測定地点、縦軸は下から 0%、{{P(threshold)}}、100%。</p>
            """);
        page.Append($"<p>{WebUtility.HtmlEncode(device)}　<a href='{Uri.EscapeDataString(csv)}'>全探索の CSV</a>　<a href='{Uri.EscapeDataString(Path.ChangeExtension(csv, ".orders.csv"))}'>描画順・正順・同値・逆転の CSV</a>　<a href='{Uri.EscapeDataString(Path.ChangeExtension(csv, ".rounding.csv"))}'>D32 の丸め予測 CSV</a></p>");
        page.Append($"<p><a href='{Uri.EscapeDataString(Path.ChangeExtension(csv, ".front-codes.csv"))}'>D32 手前の板の深度番号 CSV</a>　位置表がある試行で、最初の重複画素の実測番号から板の手前側表面の理論番号を引いた差を示す。正の値は手前側。画素全体の平均ではない。</p>");
        page.Append($"<p><a href='{Uri.EscapeDataString(Path.ChangeExtension(csv, ".pair-codes.csv"))}'>D32 両板の深度番号と画素数 CSV</a>　深度番号の組を保存した試行のみ。番号差は手前から奥を引いた値。0 は同値、負は逆転。</p>");
        page.Append($"<p><a href='{Uri.EscapeDataString(Path.ChangeExtension(csv, ".laws.csv"))}'>D32 の配分別の番号差 CSV</a>　すき間ゼロで各地点の先頭画素を一度ずつ使い、同じ表面位置で H2（0）と8・16分割を照合した。位置を決めた格子と比較用の配分は別々に記録した。配分同士の番号が近い位置では方式を識別できない。</p>");
        if (effects.Length>0)
        {
            page.Append(effects);
            page.Append($"<p><a href='{Uri.EscapeDataString(Path.ChangeExtension(csv, ".effects.csv"))}'>変更別の倍率・同位置比較 CSV</a></p>");
        }
        static string GridLabel(DepthPhaseGrid? grid) => grid is { PieceBins: > 0 } ? $"{grid.PieceBins}分割格子 " : "H2格子 ";
        var groups = results.GroupBy(r => (r.Run, r.H2, r.Mode, r.Brg)).ToArray();
        var pairs = Ratios(results).ToArray();
        if (pairs.Length > 0)
        {
            page.Append($"<h2>対数・近似配分の統計 {DepthErrorMetric.Name(threshold)} と実効ビット差</h2><p>同じ試行・距離・倍率で両方の区間が確定した組を比較します。左のすき間を右のすき間で割り、両端から倍率の範囲を求めました。各方式の128地点は理論刻みに応じて異なります。<a href='{Uri.EscapeDataString(Path.ChangeExtension(csv, ".ratios.csv"))}'>倍率 CSV</a></p>");
            page.Append("<section><table><thead><tr><th>記録番号</th><th>経路</th><th>中心距離</th><th>View Scale</th><th>比較</th><th>倍率</th><th>差 (bit)</th></tr></thead><tbody>");
            foreach (var (a,b,low,high) in pairs)
                page.Append(FormattableString.Invariant($"<tr><td>{a.Run}</td><td>{(a.Brg ? "BRG" : "Renderer")}</td><td>{M(a.Grid!.Distance)}</td><td>{Math.Pow(2,a.Grid.Log2Scale):G6}</td><td>{GridLabel(a.Grid)}{a.Mode.ToUpperInvariant()} → {b.Mode.ToUpperInvariant()}</td><td>{low:F2}～{high:F2}</td><td>{Math.Log2(low):F3}～{Math.Log2(high):F3}</td></tr>"));
            page.Append("</tbody></table></section>");
        }
        page.Append($"<h2>測定別の {DepthErrorMetric.Name(threshold)} 区間</h2><p>同じ描画経路でも実装や測定条件が異なる場合があります。記録番号から詳細に移動できます。入力限界は交差未確定です。格子名はカメラ位置を決めた配分を示します。実行したシェーダーの識別には別途、試験記録との照合が必要です。</p>");
        page.Append($"<section><table><thead><tr><th>記録番号</th><th>経路</th><th>深度</th><th>{P(threshold)} 超</th><th>{P(threshold)} 以下</th><th>状態</th></tr></thead><tbody>");
        foreach (var entry in limits)
        {
            string label = entry.Mode.StartsWith("standard", StringComparison.Ordinal)
                ? "標準 D" + (entry.Mode == "standard" ? "32" : entry.Mode[8..]) : "対数・近似 " + entry.Mode.ToUpperInvariant();
            string reason = entry.State switch { "ClearCodeLimit" => "背景値と同じ番号のため測定不能",
                "FarClip" => "遠クリップ範囲外", _ => entry.State };
            page.Append($"<tr><td>{entry.Run}</td><td>{(entry.Brg ? "BRG" : "Renderer")}</td><td>{label}</td><td>—</td><td>—</td><td>{WebUtility.HtmlEncode(reason)}</td></tr>");
        }
        foreach (var g in groups.OrderBy(g => g.Key.Mode).ThenBy(g => g.Key.Brg).ThenBy(g => g.Key.Run, StringComparer.Ordinal))
        {
            var r = g.OrderBy(row => row.Iteration).Last();
            string name = r.Mode.StartsWith("standard", StringComparison.Ordinal) ? "標準 D" + (r.Mode == "standard" ? "32" : r.Mode[8..]) : (r.H2 ? GridLabel(r.Grid) : "従来 ") + r.Mode.ToUpperInvariant();
            var condition = r.Grid == null ? "50 km" : $"{M(r.Grid.Distance)} ｜ View Scale {Math.Pow(2,r.Grid.Log2Scale).ToString("G6",Inv)}";
            page.Append($"<tr><td><a href='#run-{r.Run}-{r.Mode}'>{r.Run}</a><br>{condition}</td><td>{(r.Brg ? "BRG" : "Renderer")}</td><td>{name}</td><td>{M(r.Fail)}</td><td>{M(r.Pass)}</td><td>{r.State}</td></tr>");
        }
        page.Append("</tbody></table></section>");
        foreach (var group in groups)
        {
            var steps = group.OrderBy(r => r.Iteration).ToArray();
            Result last = steps[^1];
            Result? fail = steps.LastOrDefault(r => r.Actual == last.Fail && r.Stats.Mean > threshold);
            Result? pass = steps.LastOrDefault(r => r.Actual == last.Pass && r.Stats.Mean <= threshold);
            string title = $"{last.Run} ｜ {last.Mode} ｜ {(last.Brg ? "BRG" : "Renderer")} ｜ H2={last.H2}";
            page.Append($"<h2 id='run-{last.Run}-{last.Mode}'>{WebUtility.HtmlEncode(title)}</h2><p>探索状態 {last.State}。失敗端点 {M(last.Fail)}、通過端点 {M(last.Pass)}。");
            page.Append($"端点平均 { (fail == null ? "未確定" : P(fail.Stats.Mean)) } / { (pass == null ? "未確定" : P(pass.Stats.Mean)) }。</p>");
            if (last.Grid is { } grid)
            {
                if (grid.PieceBins!=0 && grid.Mode.StartsWith('d')) page.Append($"<p>仮数 {grid.PieceBins} 分割の線形補間。専用の位相格子を使用。</p>");
                page.Append($"<p>論理距離 {M(grid.Distance)}　View Scale {Math.Pow(2,grid.Log2Scale).ToString("G6",Inv)}　論理 Near {M(grid.Near)}　理論1刻み {M(grid.Step)}　移動幅 {M(grid.Offset[^1]-grid.Offset[0])}　位相分布 {string.Join(" / ",grid.Histogram)}</p>");
            }
            if (last.State == "FloatInputLimit")
                page.Append("<p>標準の入力座標の刻みに到達しました。これより細かい深度限界は未確定です。</p>");
            if (last.State == "NonMonotonic")
                page.Append("<p>非単調な変化を観測しました。この区間は局所的な交差であり、全体の閾値を保証しません。</p>");
            page.Append("<details><summary>全探索の測定値と分布</summary><section><table><thead><tr><th>反復</th><th>実測間隔</th><th>地点平均</th><th>画素加重</th><th>中央値</th><th>最良 / 最悪</th><th>P90 / P95 / P99</th><th>分散</th><th>位相別誤表示</th></tr></thead><tbody>");
            foreach (var r in steps)
                page.Append($"<tr><td>{r.Iteration}<small>{r.State}</small></td><td>{M(r.Actual)}</td><td>{P(r.Stats.Mean)}</td><td>{P(r.Stats.Weighted)}</td><td>{P(r.Stats.Median)}</td><td>{P(r.Stats.Best)} / {P(r.Stats.Worst)}</td><td>{P(r.Stats.P90)} / {P(r.Stats.P95)} / {P(r.Stats.P99)}</td><td>{r.Stats.Variance.ToString("G5", Inv)}</td><td>{Plot(r.Errors)}</td></tr>");
            page.Append("</tbody></table></section></details>");
        }
        return page.Append("</main></html>").ToString();
    }
}
