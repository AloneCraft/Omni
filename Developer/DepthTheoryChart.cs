using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Omni.Verification;
using PlatePoint = Omni.Developer.DepthPhaseReport.PlatePoint;
using static System.Math;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

internal static partial class DepthTheoryChart
{
    // Precision.cs: raw / 2^96, signed 192 bits. Scalar.MaxValue rounds to 2^95 in binary64.
    static readonly double Quantum = ScaleB(1, -96);
    static readonly double CameraNear = (double).1f;
    static readonly string[] Methods = { "標準透視 D24", "標準透視 D32", "従来対数 D24", "従来対数 D32", "H2 D24", "H2 D32", "標準透視 D16", "H2 D16" };
    const int Intervals16 = 65534;
    static readonly double[] Levels = { DepthErrorMetric.Primary, DepthErrorMetric.Practical, DepthErrorMetric.HighQuality };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    const string Header = "mode,brg,distanceM,requestedGapM,actualGapM,overlap,ordered,ties,reversed,frontFirstWrong,backFirstWrong,orderedRate,loM,hiM,state";

    sealed record Curve(double Near, double Distance, double?[] Steps);
    sealed record Observation(string Source, string Metric, string Mode, bool Brg, int Method, double Distance,
        double? Low, double? High, string State, double? Theory, double? RatioLow, double? RatioHigh, string Shader, double? ViewScale = null,
        bool Phase = false, double? NearM = null, double? FarM = null);
    sealed record Gain(string Source, bool Brg, double Distance, double MinBits, double MaxBits, bool Phase,
        string Device, string Shader, double? ViewScale, double? NearM, double? FarM);
    sealed record GainBounds(double[] Average, double[] Minimum, double[] Maximum, double[] LargestShortfall);
    static readonly double TheoreticalBits = Log2((double)Codes / Intervals24);

    // Average replicates before computing the summary. Repeating the same distance
    // must not give it more influence than another distance in the same configuration.
    static GainBounds Bounds(IEnumerable<Gain> samples)
    {
        var byDistance = samples.GroupBy(g => g.Distance).Select(d => (
            Low: d.Average(g => g.MinBits), High: d.Average(g => g.MaxBits))).ToArray();
        double low = byDistance.Min(p => p.Low), high = byDistance.Min(p => p.High);
        return new GainBounds(
            [byDistance.Average(p => p.Low), byDistance.Average(p => p.High)],
            [low, high], [byDistance.Max(p => p.Low), byDistance.Max(p => p.High)],
            [Max(0, TheoreticalBits - high), Max(0, TheoreticalBits - low)]);
    }
    sealed record Boundary(int Bits, int Exponent, int Side, double Distance, double InputLossCodes,
        double ArithmeticErrorCodes, double QuantizedErrorCodes, double ScalarStepCodes);
    sealed record ScaleSample(double Near, double ViewScale, double Relative24, double Relative32, double Relative16);
    sealed record Scan(string Source, int Method, string Metric, bool Brg, double Distance, PlatePoint[] Points, bool Phase = false);

    public static void Write(string output, IEnumerable<string> files)
    {
        var paths = files.Select(Path.GetFullPath).ToArray();
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
            throw new InvalidDataException("Duplicate scan file.");
        var measured = new List<Observation>();
        var scans = new List<Scan>();
        foreach (string path in paths)
            if (Path.GetFileName(path).Equals("phase-scan.csv", StringComparison.OrdinalIgnoreCase))
                ReadPhase(path, measured, scans);
            else Read(path, measured, scans);
        foreach (string grid in paths.Select(p=>Directory.GetParent(p)?.Parent)
                     .Where(d=>d?.Name=="grid").Select(d=>d!.FullName).Distinct(StringComparer.OrdinalIgnoreCase))
            VerifyGridFrames(grid);
        var curves = new[] { Quantum, CameraNear }.SelectMany(Curves).ToArray();
        var sceneCamera = new DepthDistribution(CameraNear, 100000);
        var sceneCurves = curves.Where(r => r.Near == CameraNear).Select(row =>
        {
            var values = (double?[])row.Steps.Clone();
            var standard = row.Distance < sceneCamera.L ? Steps(sceneCamera, row.Distance) : null;
            foreach (int i in new[] { 0, 1, 6 }) values[i] = standard?[i];
            return new Curve(row.Near, row.Distance, values);
        }).ToArray();
        var boundary = Boundaries().ToArray();
        var scales = Enumerable.Range(-96, 190).Select(e => ScaleB(1, e)).Append(CameraNear).Order()
            .Select(n => new ScaleSample(n, CameraNear / n, Relative(n, Intervals24), Relative(n, Codes), Relative(n, Intervals16))).ToArray();
        var devices = paths.ToDictionary(path => path, path =>
            File.ReadLines(Path.Combine(Path.GetDirectoryName(path)!, "device.txt")).First().Split(" H2=", 2)[0]);
        // Compare only brackets from one run. Standard rendering always uses Renderer.
        var comparisons = (from a in measured where a.Metric == "E25" && a.State == "Bracketed"
                           from b in measured where b.Source == a.Source && b.Metric == a.Metric &&
                               b.Distance == a.Distance && b.State == "Bracketed" &&
                               ((a.Method, b.Method) switch
                               {
                                   (7, 4 or 5) or (4, 5) => a.Brg == b.Brg && a.NearM == b.NearM &&
                                       a.FarM == b.FarM && a.ViewScale == b.ViewScale && a.Shader == b.Shader,
                                   (6, 0 or 1) or (0, 1) => !a.Brg && !b.Brg,
                                   (6, 7) or (0, 4) or (1, 5) => !a.Brg,
                                   _ => false
                               })
                           select new { a.Source, a.Distance, a.Phase, fromMethod = a.Method, toMethod = b.Method,
                               fromBrg = a.Brg, toBrg = b.Brg, minRatio = a.Low!.Value / b.High!.Value,
                               maxRatio = a.High!.Value / b.Low!.Value, a.Shader, a.ViewScale, a.NearM, a.FarM }).ToArray();
        var gains = comparisons.Where(p => p.fromMethod == 4 && p.toMethod == 5)
            .Select(p => new Gain(p.Source, p.fromBrg, p.Distance, Log2(p.minRatio), Log2(p.maxRatio), p.Phase,
                devices[p.Source], p.Shader, p.ViewScale, p.NearM, p.FarM)).ToArray();
        var gainGroups = gains.GroupBy(g => new
            {
                g.Phase, g.Brg, g.Device, g.Shader, g.ViewScale, g.NearM, g.FarM,
                // Never pool traces whose camera or shading conditions cannot be identified.
                Isolated = g.ViewScale == null || g.NearM == null || g.FarM == null || g.Shader == "Unknown" ||
                    string.IsNullOrWhiteSpace(g.Device) ? g.Source : null
            })
            .Select(g => new
            {
                g.Key.Phase, g.Key.Brg, g.Key.Device, g.Key.Shader, g.Key.ViewScale, g.Key.NearM, g.Key.FarM,
                g.Key.Isolated, samples = g.Count(), distances = g.Select(p => p.Distance).Distinct().Order().ToArray(),
                bounds = Bounds(g)
            }).OrderByDescending(g => g.Phase).ThenByDescending(g => g.ViewScale).ThenBy(g => g.Brg).ToArray();
        var summary = new
        {
            quantumM = Quantum, farM = Limit, nearM = CameraNear, intervals16 = Intervals16, intervals24 = Intervals24, intervals32 = Codes,
            theoreticalBits = TheoreticalBits, methods = Methods,
            levels = Levels.Select(t => new { name = DepthErrorMetric.Name(t), factor = 1 - 2 * t }),
            measured, gains, comparisons, gainGroups,
            gainBounds = gainGroups.Length == 1 ? gainGroups[0].bounds : null,
            unmeasured = new[] { "GPU stage attribution", "camera motion flicker", "phase-resolved gain" }
        };
        string[] names = { "theory.csv", "scene-theory.csv", "measured.csv", "comparisons.csv", "gain-groups.csv", "boundary.csv", "scale.csv", "summary.json", "index.html" };
        if (names.Any(n => paths.Contains(Path.GetFullPath(Path.Combine(output, n)), StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("Output would overwrite a scan.");
        Directory.CreateDirectory(output);
        string FileName(string name) => Path.Combine(output, name);
        foreach (bool scene in new[] { false, true })
        using (var csv = new StreamWriter(FileName(scene ? "scene-theory.csv" : "theory.csv")))
        {
            csv.WriteLine("nearM,farM,distanceM,method,stepM,relativeStep,localBits,E25m,E05m,E01m,legacyOverH2,D24OverD32,D16OverD24,D16OverD32");
            foreach (var row in scene ? sceneCurves : curves)
            for (int i = 0; i < Methods.Length; i++)
            {
                double? step = row.Steps[i];
                Csv(csv, row.Near, scene && i is 0 or 1 or 6 ? sceneCamera.L : Limit, row.Distance, Methods[i], step, step / row.Distance,
                    step.HasValue ? Log2(row.Distance / step.Value) : null, step * (1 - 2 * Levels[0]),
                    step * (1 - 2 * Levels[1]), step * (1 - 2 * Levels[2]),
                    i is 4 or 5 ? row.Steps[i - 2] / step : null, i is 1 or 3 or 5 ? row.Steps[i - 1] / step : null,
                    i is 0 or 4 ? row.Steps[i == 0 ? 6 : 7] / step : null,
                    i is 1 or 5 ? row.Steps[i == 1 ? 6 : 7] / step : null);
            }
        }
        using (var csv = new StreamWriter(FileName("measured.csv")))
        {
            csv.WriteLine("source,metric,mode,brg,method,distanceM,lowerFailM,upperPassM,state,modelM,ratioLow,ratioHigh,shader,viewScale,sampling,nearM,farM");
            foreach (var p in measured) Csv(csv, p.Source, p.Metric, p.Mode, p.Brg, p.Method < 0 ? "Unknown" : Methods[p.Method],
                p.Distance, p.Low, p.High, p.State, p.Theory, p.RatioLow, p.RatioHigh, p.Shader, p.ViewScale, p.Phase ? "phase128" : "fixed",p.NearM,p.FarM);
        }
        using (var csv = new StreamWriter(FileName("comparisons.csv")))
        {
            csv.WriteLine("source,distanceM,fromMethod,toMethod,fromBrg,toBrg,minRatio,maxRatio,minBits,maxBits,sampling");
            foreach (var c in comparisons) Csv(csv, c.Source, c.Distance, Methods[c.fromMethod], Methods[c.toMethod],
                c.fromBrg, c.toBrg, c.minRatio, c.maxRatio, Log2(c.minRatio), Log2(c.maxRatio), c.Phase ? "phase128" : "fixed");
        }
        using (var csv = new StreamWriter(FileName("gain-groups.csv")))
        {
            csv.WriteLine("sampling,brg,device,shader,viewScale,nearM,farM,isolatedSource,samples,distanceCount,distancesM,theoryBits,meanLow,meanHigh,minLow,minHigh,maxLow,maxHigh,largestShortfallLow,largestShortfallHigh");
            foreach (var g in gainGroups)
                Csv(csv, g.Phase ? "phase128" : "fixed", g.Brg, g.Device, g.Shader, g.ViewScale, g.NearM, g.FarM,
                    g.Isolated, g.samples, g.distances.Length, string.Join(" ",g.distances.Select(d => d.ToString("R",Inv))),
                    TheoreticalBits, g.bounds.Average[0], g.bounds.Average[1], g.bounds.Minimum[0], g.bounds.Minimum[1],
                    g.bounds.Maximum[0], g.bounds.Maximum[1], g.bounds.LargestShortfall[0], g.bounds.LargestShortfall[1]);
        }
        using (var csv = new StreamWriter(FileName("boundary.csv")))
        {
            csv.WriteLine("bits,exponent,side,distanceM,floatInputLossCodes,arithmeticErrorCodes,quantizedErrorCodes,scalarStepCodes");
            foreach (var p in boundary) Csv(csv, p.Bits, p.Exponent, p.Side, p.Distance, p.InputLossCodes,
                p.ArithmeticErrorCodes, p.QuantizedErrorCodes, p.ScalarStepCodes);
        }
        using (var csv = new StreamWriter(FileName("scale.csv")))
        {
            csv.WriteLine("nearM,viewScale,relative24,relative32,relative16");
            foreach (var p in scales) Csv(csv, p.Near, p.ViewScale, p.Relative24, p.Relative32, p.Relative16);
        }
        File.WriteAllText(FileName("summary.json"), JsonSerializer.Serialize(summary, new JsonSerializerOptions(Json) { WriteIndented = true }));
        var data = JsonSerializer.Serialize(new { summary, curves, sceneCurves, boundary, scales, scans }, Json);
        File.WriteAllText(FileName("index.html"), Html.Replace("__DATA__", data));
    }

    static void Csv(StreamWriter csv, params object?[] cells) => csv.WriteLine(string.Join(',', cells.Select(c => c switch
    {
        null => "", double x => x.ToString("R", Inv), string s => "\"" + s.Replace("\"", "\"\"") + "\"",
        _ => Convert.ToString(c, Inv)!
    })));

    static double Relative(double n, int k) => double.ExpM1(Log(Limit / n) / k);

    static IEnumerable<Curve> Curves(double n)
    {
        var model = new DepthDistribution(n, Limit);
        var samples = Enumerable.Range(0, 1537).Select(i => n * Pow(Limit / n, i / 1536d))
            .Concat(Samples()).Concat(new[] { n, Limit, 50000d, CameraNear })
            .Where(d => d >= n && d <= Limit).Distinct().Order();
        return samples.Select(d => new Curve(n, d, Steps(model, d)));
    }

    static double?[] Steps(DepthDistribution model, double d)
    {
        // Reversed-Z perspective. A zero depth code is the background. Values below the
        // normal D32 range are intentionally left blank to avoid assuming subnormal support.
        double n = model.N, f = model.L, raw = (n / d) * ((f - d) / (f - n));
        double? Standard(int maximum)
        {
            double code = Round(raw * maximum);
            double r = maximum > 0 ? code / maximum : (float)raw;
            double next = maximum > 0 ? (code - 1) / maximum : float.BitDecrement((float)r);
            if (next <= 0 || maximum == 0 && next < ScaleB(1, -126)) return null;
            double a = n / (1 - n / f), b = n / (f - n);
            return a * (r - next) / ((r + b) * (next + b));
        }
        // D09 center ray. Legacy D24 stores mapped z linearly; D32 stores A/z - B.
        double z = model.Z(d);
        double dz24 = (model.Far - model.Near) / 16777215;
        float mapped = (float)(model.A / z - model.B);
        double next32 = float.BitDecrement(mapped);
        double dz32 = model.A * (mapped - next32) / ((mapped + model.B) * (next32 + model.B));
        double? old24 = z < model.Far ? (d + 1 / model.Scale) * double.ExpM1(Log(2) * dz24) : null;
        double? old32 = next32 > 0 ? Pow(2, model.A / (mapped + model.B)) / model.Scale * double.ExpM1(Log(2) * dz32) : null;
        return new double?[] { Standard(16777215), Standard(0), old24, old32, d * Relative(n, Intervals24), d * Relative(n, Codes), Standard(65535), d * Relative(n, Intervals16) };
    }

    // At 2^e ± 2^(e-26) the full-span index can be referenced without subtracting large logarithms.
    // Split anchors, binary32 residual and fourth-order polynomial follow FillH2Table / OmniH2Index.
    static IEnumerable<Boundary> Boundaries()
    {
        foreach (int k in new[] { Intervals16, Intervals24, Codes })
        for (int e = -96; e <= 95; e++)
        for (int side = -1; side <= 1; side++)
        {
            double delta = side * ScaleB(1, -26), d = ScaleB(1 + delta, e);
            if (d < Quantum || d > Limit) continue;
            decimal t = side / 67108864m;
            const decimal ln2 = .6931471805599453094172321215m;
            decimal reference = (e + 96 + (t - t*t/2 + t*t*t/3) / ln2) * k / 191m;
            float high = (float)d, low = (float)(d - high);
            int exponent = ILogB(high);
            float m = ScaleBf(high, -exponent);
            int bin = (int)((m - 1) * 256);
            float origin = 1f + bin / 256f;
            double density = k / Log(Limit / Quantum);
            double a = (exponent * Log(2) - Log(Quantum)) * density;
            double b = Log(origin) * density;
            float fraction = (float)(a - Floor(a)) + (float)(b - Floor(b));
            float x = ((m - origin) + ScaleBf(low, -exponent)) / origin;
            float ln = x * (1f + x * (-.5f + x * (1f / 3f - x * .25f)));
            float residual = fraction + (float)density * ln;
            int anchor = (int)(Floor(a) + Floor(b));
            int index = Clamp(anchor + (int)MathF.Floor(residual + .5f), 0, k);
            yield return new Boundary(k == Codes ? 32 : k == Intervals16 ? 16 : 24, e, side, d,
                (double)((exponent + 96m) * k / 191m - reference),
                residual - (double)(reference - anchor), (double)(index - reference), Quantum / (d * Relative(Quantum, k)));
        }
        static float ScaleBf(float n, int power) => MathF.ScaleB(n, power);
    }

    static void VerifyGridFrames(string grid)
    {
        string root = Directory.GetParent(grid)!.FullName;
        string info = File.ReadLines(Path.Combine(root,"device.txt")).First();
        if (!info.EndsWith(" metric=E25-v2-six",StringComparison.Ordinal)) return;
        bool brg = info.Contains(" BRG=True ",StringComparison.Ordinal);
        var formats = DepthReachReport.ReadFormats(root,brg);
        var counts = formats.Where(p=>p.Value=="Matched").ToDictionary(p=>p.Key,_=>new List<int>());
        // A chart can select one distance, but the frame stream covers the complete run.
        foreach (string dir in Directory.GetDirectories(grid).OrderBy(d=>double.Parse(Path.GetFileName(d),Inv)))
        {
            var rows = File.ReadLines(Path.Combine(dir,"scan.csv")).Skip(1)
                .GroupBy(s=>s.Split(',')[0]).ToDictionary(g=>g.Key,g=>g.Count());
            foreach (var (mode,series) in counts)
            {
                int n = rows.GetValueOrDefault(mode);
                // An insufficient-coverage observation still consumed four readbacks.
                if (File.Exists(Path.Combine(dir,mode+"-coverage.txt"))) n++;
                if (n>0) series.Add(n);
                else if (!File.Exists(Path.Combine(dir,mode+".txt")))
                    throw new InvalidDataException($"Missing frame batch for {mode} in {dir}");
            }
        }
        foreach (var (mode,series) in counts)
            if (series.Count==0 && mode.StartsWith("standard",StringComparison.Ordinal))
                series.Add(0); // Far-only runs verify the standard attachment once at the authored distance.
        DepthReachReport.VerifyBatches(root,counts.ToDictionary(p=>p.Key,p=>p.Value.ToArray()),brg);
    }

    static void ReadPhase(string path, List<Observation> measured, List<Scan> scans)
    {
        var endpoints = DepthPhaseReport.ReadVerifiedEndpoints(path);
        string info = File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "device.txt"));
        double center = endpoints.First(e=>e.Grid!=null).Grid!.Distance;
        foreach (var e in endpoints)
        {
            int method = e.Mode switch
            {
                "standard24" => 0, "standard" => 1, "d24" => 4, "d32" => 5,
                "standard16" => 6, "d16" => 7, _ => throw new InvalidDataException(e.Mode)
            };
            double? theory = e.Grid is { State: "Ready" } g ? g.Step * (1-2*e.Threshold) : null;
            if (e.Points != null)
                scans.Add(new Scan(path,method,DepthErrorMetric.Name(e.Threshold),e.Brg,e.Grid!.Distance,
                    e.Points.OrderBy(p=>p.Gap).ToArray(),true));
            measured.Add(new Observation(path,DepthErrorMetric.Name(e.Threshold),e.Mode,e.Brg,method,
                e.Grid?.Distance ?? center,e.Low,e.High,e.State,theory,e.Low/theory,e.High/theory,
                ShaderName(info,e.Mode),e.Grid == null ? null : Pow(2,e.Grid.Log2Scale),true,e.Grid?.Near,e.Grid?.Far));
        }
    }

    static void Read(string path, List<Observation> measured, List<Scan> scans)
    {
        string folder = Path.GetDirectoryName(path)!;
        string info = File.ReadAllText(Path.Combine(folder, "device.txt"));
        string metric = Regex.Match(info, @"\bmetric=(E25|E05|E01)-v2\b").Groups[1].Value;
        if (metric.Length == 0) throw new InvalidDataException($"Expected a metric-v2 scan: {path}");
        double threshold = Levels.Single(t => DepthErrorMetric.Name(t) == metric);
        string requested = Regex.Match(info, @"\bH2=(True|False)\b").Groups[1].Value;
        string frames = Path.Combine(folder, "frames.jsonl");
        if (metric != "E25") frames = Path.Combine(folder, "..", "frames.jsonl");
        bool grid = Directory.GetParent(folder)?.Name == "grid";
        if (grid)
            frames = Path.Combine(folder, "..", "..", "frames.jsonl");
        bool six = info.Contains($"metric={metric}-v2-six", StringComparison.Ordinal);
        bool requestedBrg = info.Contains(" BRG=True ", StringComparison.Ordinal);
        var formats = six ? DepthReachReport.ReadFormats(Path.GetDirectoryName(Path.GetFullPath(frames))!, requestedBrg) : null;
        double gridDistance = 0;
        if (grid && six)
        {
            string root = Path.GetDirectoryName(Path.GetFullPath(frames))!;
            if (!double.TryParse(Path.GetFileName(folder),NumberStyles.Float,Inv,out gridDistance) ||
                !double.IsFinite(gridDistance) || gridDistance<=0 ||
                !DateTime.TryParseExact(File.ReadAllText(Path.Combine(root,"completed.txt")).Trim(),
                    "O",Inv,DateTimeStyles.RoundtripKind,out var finished) || finished.Kind!=DateTimeKind.Utc ||
                File.ReadLines(Path.Combine(root,"device.txt")).First()!=File.ReadLines(Path.Combine(folder,"device.txt")).First())
                throw new InvalidDataException("Incomplete or inconsistent grid run: "+path);
        }
        var modes = new Dictionary<(string Mode, bool Brg), HashSet<float>>();
        if (File.Exists(frames))
        foreach (string frame in File.ReadLines(frames))
        {
            using var doc = JsonDocument.Parse(frame);
            string name = doc.RootElement.GetProperty("mode").GetString()!;
            var sample = doc.RootElement.GetProperty("sample");
            var cameraKey = (name, sample.GetProperty("brg").GetBoolean());
            if (!modes.TryGetValue(cameraKey, out var values)) modes[cameraKey] = values = new HashSet<float>();
            values.Add(sample.GetProperty("packet").GetBoolean() ? sample.GetProperty("depthMode").GetSingle() : float.NaN);
        }
        using var file = File.OpenText(path);
        if (file.ReadLine() != Header) throw new InvalidDataException(path);
        var groups = new Dictionary<(string Mode, bool Brg, double Distance), List<(PlatePoint Point, string State)>>();
        while (file.ReadLine() is { } line)
        {
            var c = line.Split(',');
            if (c.Length != 15) throw new InvalidDataException(path);
            int Count(int i) => int.Parse(c[i], NumberStyles.None, Inv);
            double gap = double.Parse(c[4], Inv), distance = double.Parse(c[2], Inv);
            int n = Count(5), ordered = Count(6), ties = Count(7), reversed = Count(8);
            if (!double.IsFinite(gap) || gap < 0 || !double.IsFinite(distance) || distance <= 0 ||
                (long)ordered + ties + reversed != n) throw new InvalidDataException(path);
            int front=Count(9), back=Count(10);
            var point = new PlatePoint(gap, DepthErrorMetric.Average(n, front, back), (double)front/n, (double)back/n,
                (double)ordered/n, (double)ties/n, (double)reversed/n);
            var key = (c[0], bool.Parse(c[1]), distance);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new();
            list.Add((point, c[14]));
        }
        var coverage = new HashSet<string>();
        if (grid && formats != null)
        {
            foreach (var (mode,status) in formats)
            {
                bool standard = mode.StartsWith("standard",StringComparison.Ordinal);
                double distance = standard ? (double)(float)gridDistance : gridDistance;
                bool brg = requestedBrg && !standard;
                string clip = Path.Combine(folder,mode+".txt");
                string missing = Path.Combine(folder,mode+"-coverage.txt");
                bool sampled = groups.ContainsKey((mode,brg,distance));
                string? reason = status=="Matched" ? null : status;
                if (File.Exists(clip))
                {
                    if (reason!=null || !standard || gridDistance<100000 || sampled || File.ReadAllText(clip).Trim()!="FarClip")
                        throw new InvalidDataException("Unexpected clipping record: "+clip);
                    reason="FarClip";
                }
                if (File.Exists(missing))
                {
                    var marker = Regex.Match(File.ReadAllText(missing),@"^InsufficientCoverage d=(\S+) gap=(\S+) overlap=(\d+) range=");
                    if (reason!=null || !marker.Success || double.Parse(marker.Groups[1].Value,Inv)!=distance ||
                        int.Parse(marker.Groups[3].Value,Inv)>=100)
                        throw new InvalidDataException("Invalid coverage record: "+missing);
                    reason="InsufficientCoverage";
                    coverage.Add(mode);
                }
                if (sampled) continue;
                if (reason==null) throw new InvalidDataException($"Missing {mode} observation or reason: {path}");
                int method = mode switch { "standard16"=>6, "standard24"=>0, "standard"=>1,
                    "d16"=>7, "d24"=>4, "d32"=>5, _=>-1 };
                // A clipped or unsupported sample was never placed on the float Transform.
                measured.Add(new Observation(path,metric,mode,brg,method,
                    reason=="InsufficientCoverage" ? distance : gridDistance,null,null,reason,null,null,null,
                    reason=="InsufficientCoverage" ? ShaderName(info,mode) : "—"));
            }
        }
        else if (groups.Count == 0) throw new InvalidDataException("Empty scan: " + path);
        foreach (var (key, list) in groups)
        {
            if (grid && six && key.Distance!=(key.Mode.StartsWith("standard",StringComparison.Ordinal)
                ? (double)(float)gridDistance : gridDistance))
                throw new InvalidDataException("Wrong grid distance: "+path);
            int method = -1;
            if (modes.TryGetValue((key.Mode, key.Brg), out var seen) && seen.Count == 1)
            {
                float tag = seen.Single();
                method = (key.Mode, requested, tag) switch
                {
                    ("standard16", _, 0) => 6, ("standard24", _, 0) => 0, ("d16", "True", -3) => 7,
                    ("standard", _, 0) => 1, ("d24", "True", -1) => 4, ("d32", "True", -2) => 5,
                    ("d24", "False", > 0) => 2, ("d32", "False", 0) => 3, _ => -1
                };
            }
            // A packet tag alone cannot prove the requested attachment survived URP selection.
            if (formats != null && (requested != "True" || method < 0 ||
                !formats.TryGetValue(key.Mode, out var status) || status != "Matched" ||
                key.Brg != (requestedBrg && !key.Mode.StartsWith("standard", StringComparison.Ordinal))))
                throw new InvalidDataException($"Unverified six-mode scan: {key.Mode} in {path}");
            if (!six && key.Mode is "standard16" or "standard24" or "d16")
                throw new InvalidDataException($"Missing six-mode evidence: {path}");
            var sorted = list.Select(p => p.Point).OrderBy(p => p.Gap).ToArray();
            scans.Add(new Scan(path, method, metric, key.Brg, key.Distance, sorted));
            double? lo = sorted.LastOrDefault(p => p.Error > threshold)?.Gap;
            double? hi = sorted.FirstOrDefault(p => p.Error <= threshold)?.Gap;
            string state = list.Last().State;
            if (state is "ClearCodeLimit" or "EarlyClearMismatch")
            {
                if (key.Mode!="standard16") throw new InvalidDataException("Unexpected clear code: "+path);
                lo = hi = null;
            }
            else if (sorted.Zip(sorted.Skip(1)).Any(p => p.First.Error < p.Second.Error ||
                p.First.Gap == p.Second.Gap && p.First.Error != p.Second.Error) || state.Contains("NonMonotonic"))
                state = "NonMonotonic";
            else if (list.First().State != "Control" || sorted[0].Gap != 0 || sorted[0].Error != .5 ||
                lo == null || hi == null || lo >= hi || state != "FloatInputLimit" &&
                (state != "Bracketed" || lo <= 0 || hi - lo > hi / 256)) state = "Incomplete";
            if (coverage.Contains(key.Mode)) state="InsufficientCoverage";
            if (state is not ("Bracketed" or "FloatInputLimit")) lo = hi = null;
            // LargeWorldProductStudy uses the authored 0.1 m near, standard far 100 km,
            // and RadialCamera.Reset (identity view scale with Scalar.MaxValue far).
            double? model = null, viewScale = null, nearM = null, farM = null;
            if (method >= 0 && key.Distance >= CameraNear && key.Distance <= Limit &&
                info.Contains("near=0.1 far=100000", StringComparison.Ordinal))
            {
                var measuredNear = Regex.Matches(info, $@"(?m)^{Regex.Escape(key.Mode)} distance=(\S+) log2Near=(\S+) log2Scale=(\S+)")
                    .Where(m => double.Parse(m.Groups[1].Value, Inv) == key.Distance)
                    .Select(m => (Near: double.Parse(m.Groups[2].Value, Inv), Scale: double.Parse(m.Groups[3].Value, Inv)))
                    .Distinct().SingleOrDefault();
                bool standard = method is 0 or 1 or 6;
                if (!standard && measuredNear != default) viewScale = Pow(2, measuredNear.Scale);
                double near = !standard && measuredNear.Scale != 0
                    ? Pow(2, measuredNear.Near - measuredNear.Scale) : CameraNear;
                var camera = new DepthDistribution(near, standard ? 100000 : Limit);
                nearM = near;
                farM = camera.L;
                if (key.Distance <= camera.L) model = Steps(camera, key.Distance)[method] * (1 - 2 * threshold);
            }
            measured.Add(new Observation(path, metric, key.Mode, key.Brg, method, key.Distance,
                lo, hi, state, model, lo / model, hi / model,
                ShaderName(info,key.Mode), viewScale, false, nearM, farM));
        }
    }

    static string ShaderName(string info,string mode) =>
        Regex.IsMatch(info,$@"(?m)^{mode} emissionID=True\s*$") ? "Lit + Emission" :
        Regex.IsMatch(info,$@"(?m)^{mode} shader=.*?/Unlit\s*$") ? "Unlit" :
        Regex.IsMatch(info,$@"(?m)^{mode} .*?/Lit ") ? "Lit" : "Unknown";

    const string Html = """
<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Omni 深度分解能</title>
<style>
body{margin:0 auto;max-width:1240px;padding:36px 4vw;background:#f1f4f6;color:#15293b;font:15px/1.7 system-ui,sans-serif}
h1{font-size:clamp(24px,4vw,45px);margin:6px 0}h2{font-size:19px;margin:0}p{margin:6px 0;color:#496174}
header{border-top:4px solid #137565;padding-top:18px}small{letter-spacing:.1em;color:#146356}
section,nav{background:white;padding:20px;border-radius:10px;margin:16px 0;box-shadow:0 2px 6px #1325310b}
nav{position:sticky;top:0;z-index:2;border:1px solid #d3dddf;padding:12px}label{display:inline-block;margin-right:12px;font-size:14px}
select{padding:5px;color:inherit}svg{width:100%;display:block;min-width:480px}article{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,530px),1fr));gap:14px}
#gainGroups{width:100%}#gainGroups :is(th,td){padding:6px 8px}#gainPlots section{box-shadow:none;background:#f7fafb;padding:16px}
#gainPlots p{font-size:13px}summary{cursor:pointer;font-weight:600}details{margin-top:10px}
article section{margin:0;min-width:0} .scroll{overflow:auto} table{border-collapse:collapse;white-space:nowrap;font-variant-numeric:tabular-nums;font-size:13px}
th,td{padding:5px 12px;border-bottom:1px solid #dae2e9;text-align:right}th{color:#385368}
a{color:#146356;margin-right:18px}output{display:block;min-height:1.6em;font:12px/1.5 monospace;color:#274857}
</style>
<header><small>OMNI　/　DEPTH STUDY</small><h1>論理距離と深度分解能</h1>
<p id="intro"></p><p>理論曲線は中心視線上の隣接符号間隔です。横軸は常用対数、ビット差の縦軸は等間隔です。実測の探索区間は Renderer を距離目盛の左、BRG を右に寄せています。カーソルで各区間の距離と範囲を確認できます。</p>
<a href="theory.csv">理論 CSV</a><a href="measured.csv">実測 CSV</a><a href="boundary.csv">指数境界 CSV</a><a href="scale.csv">倍率 CSV</a><a href="summary.json">集計 JSON</a></header>
<nav><label>論理 Near <select id="profile"><option value="1">LargeWorld　0.1 m（標準 Far 100 km）</option><option value="2">共通 Far　0.1 m</option><option value="0">Scalar 全域　2⁻⁹⁶ m</option></select></label><label>実測 <select id="sampling"><option value="phase">128地点の統計</option><option value="fixed">固定位置</option></select></label><label>描画経路 <select id="backend"><option value="all">両方</option><option value="renderer">Renderer</option><option value="brg">BRG</option></select></label><span id="toggles"></span></nav>
<section><h2>H2 の実測改善幅　D24 → D32</h2><p id="bits"></p>
<a href="gain-groups.csv">条件別の改善幅 CSV</a><span id="device"></span><div class="scroll"><table id="gainGroups"></table></div>
<p>同じ設定で距離ごとに試行を平均し、測定した各距離を同じ重みで集計します。最大の不足は理論上の差を下回る幅です。上下限は探索の幅を表します。測定していない距離には適用できません。</p>
<article id="gainPlots"></article>
<details><summary>試行別の区間と理論値との差</summary><div class="scroll"><table id="pairs"></table></div>
<p>同じ試行・距離・描画経路で両方の E25 が確定した場合に限り、log₂（D24 下限 / D32 上限）から log₂（D24 上限 / D32 下限）までを表示します。理論値との差は実測から理論を引いた値です。</p></details></section>
<section><details><summary>実測 E25 の比較</summary><p>同一試行・同一距離で両方の探索区間が確定した組だけを表示します。倍率は左の方式のすき間を右の方式で割った値です。1 倍を超えると右の方式で小さいすき間を識別できます。標準と H2 は投影と Far が異なります。</p>
<a href="comparisons.csv">実測倍率 CSV</a><div class="scroll"><table id="comparisons"></table></div></details></section>
<p><a href="scene-theory.csv">LargeWorld 条件の理論値 CSV</a>標準 D16 は 50 km で背景値に丸められます。D16 の曲線は理論値です。GPU 実測は下表で記録ごとに確認してください。</p>
<article id="plots"></article>
<section><h2>GPU 観測とモデルの照合</h2><p>距離・板間隔は m。固定位置と128地点の平均は上部の実測欄で切り替えます。理論 E25 は位相が一様な場合の値で、固定位置での差をそのまま精度向上と解釈できません。View Scale は記録した log₂ 値から復元しました。区間が確定した行だけを実効ビット差に使用します。重複不足は単板の色を識別できた重なりが100画素未満で、深度同値とは区別します。Lit + Emission は識別用に発光色を加えた切り分け試験です。</p>
<p id="states"></p><div class="scroll"><table id="results"></table></div></section>
<section><h2>読み方と限界</h2>
<p>Logical Scalar は符号付き192ビット、小数部96ビット。原点からの正の視線方向を対象に、上限 2⁹⁵ − 2⁻⁹⁶ m は倍精度で 2⁹⁵ m に丸めています。端点の H2 間隔は等比局所式の値です。Scalar の刻みより小さい値は同一座標で表現できません。</p>
<p>標準は逆 Z 透視。全域比較では共通 Far、標準の実測照合は 100 km。背景と D32 非正規化数の領域は空欄です。従来の対数は D09 中心視線モデルで D24 が写像後の線形、D32 が写像後の透視。投影条件の異なる実シーンとの比較は参考値です。</p>
<p>H2 の数学的理想値は d × expm1(ln(Far/Near) / K)。理想の板間隔は量子化位相一様・逆転なしの場合に限り、1刻みの E25 が50%、E05 が90%、E01 が98%。実測から1刻みを逆算していません。</p>
<p>CPU 模擬は2のべき乗と前後の相対差 2⁻²⁶ を調べます。高精度参照は decimal の近傍級数、演算は指数表・仮数表と単精度の残差式です。GPU の座標変換、頂点、補間、面交点、保存、読み戻し、復元の個別誤差は未測定です。コード空間の広さから実効精度を断定できません。</p>
</section>
<script>
const data=__DATA__,s=data.summary,$=id=>document.getElementById(id),fmt=x=>x==null?'—':Number(x.toPrecision(5)).toString();
const colors=['#85511c','#8e6384','#536282','#a2356e','#008575','#0566bb','#bf501c','#6144bb'], names=s.methods;
$('intro').textContent='H2 理論の区間数　D16 '+s.intervals16.toLocaleString()+'　/　D24 '+s.intervals24.toLocaleString()+'　/　D32 '+s.intervals32.toLocaleString()+'　　D24 → D32 の差 '+fmt(s.theoreticalBits)+' bit';
const span=a=>a[0]===a[1]?fmt(a[0]):a.map(fmt).join(' ～ ');
if(!s.measured.some(p=>p.phase)) $('sampling').value='fixed';
for(const opt of $('sampling').options) opt.disabled=!s.measured.some(p=>p.phase===(opt.value==='phase'));
function renderMeasurements(){
 for(const id of ['pairs','gainGroups','comparisons','results']) $(id).replaceChildren();
 const phase=$('sampling').value==='phase', route=$('backend').value;
 const selected=p=>p.phase===phase&&(route==='all'||(p.brg??p.toBrg)===(route==='brg'));
 const gains=s.gains.filter(selected);
 $('bits').textContent=gains.length?gains.length+' 組　／　'+(phase?'各形式の128地点で求めた E25 を比較します。形式ごとに測定位置が異なります。':'固定位置での比較です。量子化の位相に強く依存するので、統計的な精度差には使えません。'):'両方式の有効な E25 区間が揃っていません。';
 if(gains.some(g=>g.source.includes('20261221-102010-606')))
   $('bits').textContent+=' 論理上限の約 80% では D32 の視線判定を修正した BRG の統計を使用しています。';
 if(gains.some(g=>g.source.includes('20261221-073215-106')&&g.distance>3e28))
   $('bits').textContent+=' 論理上限の約 80% での BRG の固定位置は D32 の視線判定を修正する前の測定です。';
function table(id,heads,rows){let t=$(id);[heads,...rows].forEach((r,i)=>{let tr=t.insertRow();r.forEach(x=>{let c=document.createElement(i?'td':'th');c.textContent=x;tr.append(c)})})}
function run(p){return p.source.split(/[\\/]/).slice(p.source.includes('grid')?-4:-3,-1).join('/')}
const backend=b=>b?'BRG':'Renderer';
$('gainPlots').replaceChildren();
if($('m4').checked&&$('m5').checked)for(const scale of new Set(gains.map(g=>g.viewScale))){
 const bars=gains.filter(g=>g.viewScale===scale).map(g=>({i:5,brg:g.brg,x:g.distance,a:g.minBits,b:g.maxBits,
   label:backend(g.brg)+'　'+run(g),color:g.brg?'#923770':'#0566bb'}));
 plot('View Scale　'+fmt(scale),'横軸は距離 m、縦軸は改善幅 bit。青は Renderer、紫は BRG。破線は理論差 '+fmt(s.theoreticalBits)+' bit。',[],false,bars,s.theoreticalBits,'gainPlots');
}
table('comparisons',['試行','距離 m','左の方式','右の方式','倍率の範囲','差 bit'],s.comparisons.filter(selected).map(p=>[run(p),fmt(p.distance),names[p.fromMethod]+' '+backend(p.fromBrg),names[p.toMethod]+' '+backend(p.toBrg),span([p.minRatio,p.maxRatio]),span([Math.log2(p.minRatio),Math.log2(p.maxRatio)])]));
const groups=s.gainGroups.filter(selected), devices=[...new Set(groups.map(g=>g.device))];
$('device').textContent=devices.length===1?devices[0]:'';
table('gainGroups',['経路','View Scale','距離数','平均 bit','最小 bit','最大 bit','最大の不足 bit','試行数','Near m','Far m','シェーダー',...(devices.length>1?['環境']:[])],groups.map(g=>[
 backend(g.brg),fmt(g.viewScale),g.distances.length,span(g.bounds.average),span(g.bounds.minimum),span(g.bounds.maximum),span(g.bounds.largestShortfall),g.samples,fmt(g.nearM),fmt(g.farM),g.shader,...(devices.length>1?[g.device]:[])]));
table('pairs',['試行','経路','View Scale','距離 m','改善 bit','理論値との差 bit','シェーダー','環境'],gains.map(p=>[run(p),backend(p.brg),fmt(p.viewScale),fmt(p.distance),span([p.minBits,p.maxBits]),span([p.minBits-s.theoreticalBits,p.maxBits-s.theoreticalBits]),p.shader,p.device]));
const states={Bracketed:'区間確定',FarClip:'遠クリップ範囲外',InsufficientCoverage:'色で識別できた重複不足',ClearCodeLimit:'背景値と衝突',EarlyClearMismatch:'理想の丸め境界より早い背景衝突',FloatInputLimit:'入力精度の限界',Incomplete:'探索未完了',NonMonotonic:'非単調',UnsupportedRenderFormat:'形式非対応',RendererSubstitution:'Renderer で形式変更',TargetSubstitution:'描画先で形式変更',TargetCreationFailed:'描画先の作成失敗',MissingDepthPass:'深度パスなし',AttachmentSubstitution:'実際の深度形式が異なる',UnexpectedEncoding:'符号化が異なる'};
const counts=new Map();
for(const p of s.measured.filter(selected)) counts.set(p.state,(counts.get(p.state)||0)+1);
$('states').textContent=[...counts].map(([key,count])=>(states[key]||key)+' '+count+'件').join('　');
table('results',['試行','経路','シェーダー','方式','距離','Near','Far','View Scale','指標','下限','上限','理論','実測 / 理論','判定'],s.measured.filter(selected).map(p=>[run(p),p.brg?'BRG':'Renderer',p.shader,names[p.method]||p.mode+' 不明',fmt(p.distance),fmt(p.nearM),fmt(p.farM),fmt(p.viewScale),p.metric,fmt(p.low),fmt(p.high),fmt(p.theory),p.ratioLow==null?'—':span([p.ratioLow,p.ratioHigh]),states[p.state]||p.state]));
 return s.measured.filter(selected);
}
names.forEach((n,i)=>{$('toggles').insertAdjacentHTML('beforeend','<label style="color:'+colors[i]+'"><input type=checkbox checked id="m'+i+'">'+n+'</label>')});
function plot(title,note,lines,log=true,bands=[],guide=null,container='plots'){
 let box=document.createElement('section');$(container).append(box);box.innerHTML='<h2>'+title+'</h2><p>'+note+'</p>';
 const L=x=>Math.log10(x),Y=y=>log?L(y):y, valid=([x,y])=>x>0&&Number.isFinite(y)&&(!log||y>0);
 lines=lines.filter(r=>$('m'+r.i).checked);bands=bands.filter(r=>r.i>=0&&$('m'+r.i).checked&&valid([r.x,r.a])&&valid([r.x,r.b]));
 let points=lines.flatMap(l=>l.p.filter(valid)).concat(bands.flatMap(r=>[[r.x,r.a],[r.x,r.b]]));
 if(!points.length){box.innerHTML+='<p>該当するデータなし</p>';return}
 if(guide!=null)points.push([points[0][0],guide]);
 let xs=points.map(p=>L(p[0])),ys=points.map(p=>Y(p[1])),x0=Math.min(...xs),x1=Math.max(...xs),y0=Math.min(...ys),y1=Math.max(...ys);
 if(x0===x1){x0-=.2;x1+=.2}if(y0===y1){y0-=.1;y1+=.1}
 let dy=(y1-y0)*.06;y0-=dy;y1+=dy;
 let X=x=>72+482*(L(x)-x0)/(x1-x0),Z=y=>209-190*(Y(y)-y0)/(y1-y0);
 let svg='<svg viewBox="0 0 590 249" font-size="11" fill="#516678">';
 for(let j=0;j<=5;j++){
 let y=209-38*j,x=72+482*j/5,v=y0+(y1-y0)*j/5,w=x0+(x1-x0)*j/5;
 svg+='<path d="M72 '+y+'H554M'+x+' 19V209" stroke="#e3e8ee"/><text x="66" y="'+(y+4)+'" text-anchor="end">'+(log?(10**v).toExponential(1):Number(v.toPrecision(4)))+'</text><text x="'+x+'" y="229" text-anchor="middle">'+(10**w).toExponential(1)+'</text>'}
 for(let r of lines){let d='',pen=false;for(let p of r.p){if(!valid(p)){pen=false;continue}d+=(pen?'L':'M')+X(p[0]).toFixed(2)+' '+Z(p[1]).toFixed(2);pen=true}
 svg+='<path d="'+d+'" stroke="'+colors[r.i]+'" stroke-width="1.7" fill="none" '+(r.dash?'stroke-dasharray="4 3"':'')+'/>'}
 if(guide!=null)svg+='<path d="M72 '+Z(guide)+'H554" stroke="#59717d" stroke-dasharray="4 3"/>';
 const anchor=r=>X(r.x)+(r.brg?3:-3);
 bands.forEach(r=>{let x=anchor(r),z=Z(r.b),h=Z(r.a)-z;svg+='<rect x="'+(x-2.5)+'" y="'+(z-.8)+'" width="5" height="'+(h+1.6)+'" fill="'+(r.color||colors[r.i])+'" stroke="#122638" stroke-width=".6"><title>'+names[r.i]+' '+(r.brg?'BRG':'Renderer')+' '+span([r.a,r.b])+'</title></rect>'});
 box.innerHTML+='<div class="scroll">'+svg+'</svg></div><output></output>';
 box.querySelector('svg').onpointermove=e=>{let a=e.currentTarget.getBoundingClientRect(),x=(e.clientX-a.left)*590/a.width,y=(e.clientY-a.top)*249/a.height,best=Infinity,hint='';
 for(let r of lines)for(let p of r.p)if(valid(p)){let d=(X(p[0])-x)**2+(Z(p[1])-y)**2;if(d<best){best=d;hint=(r.label||names[r.i])+'　x '+fmt(p[0])+'　y '+fmt(p[1])}}
 let nearestBand=Infinity;
 for(let r of bands){
   const d=(anchor(r)-x)**2+Math.max(0,Z(r.b)-y,y-Z(r.a))**2;
   if(d<nearestBand&&d<Math.max(best,64)){nearestBand=d;hint=(r.label||names[r.i]+' '+(r.brg?'BRG':'Renderer'))+'　距離 '+fmt(r.x)+' m　範囲 '+span([r.a,r.b])}
 }
 box.querySelector('output').textContent=hint};
}
function draw(){
 $('plots').replaceChildren();let scene=$('profile').value==='1', rows=scene?data.sceneCurves:data.curves.filter(r=>r.near===($('profile').value==='2'?s.nearM:s.quantumM));
 const all=[6,0,1,2,3,7,4,5], curves=(fn,ids=all)=>ids.map(i=>({i,p:rows.map(r=>[r.distance,r.steps[i]==null?null:fn(r.steps[i],r,i)])}));
 const selected=renderMeasurements();
 const matchingProfile=p=>p.nearM===s.nearM&&p.farM===([0,1,6].includes(p.method)?100000:s.farM);
 const bands=(name,ratio=false)=>selected.filter(p=>(ratio||matchingProfile(p))&&p.metric===name&&p.state==='Bracketed').map(p=>({i:p.method,brg:p.brg,x:p.distance,a:ratio?p.ratioLow:p.low,b:ratio?p.ratioHigh:p.high}));
 plot('01　絶対深度分解能','理論　距離 m × 1刻み m',curves(v=>v));
 plot('02　相対深度分解能','理論　距離 m × 1刻み / 距離',curves((v,r)=>v/r.distance));
 plot('03　局所ビット数','理論　距離 m × log₂（距離 / 1刻み）',curves((v,r)=>Math.log2(r.distance/v)),false);
 s.levels.forEach((l,j)=>plot('0'+(4+j)+'　'+l.name+' 板間隔','理論　距離 m × 板間隔 m'+(scene?'　帯は Near・Far が一致する GPU 実測':'　全域モデル'),curves(v=>v*l.factor),true,scene?bands(l.name):[]));
 plot('07　E25 到達距離','理論　固定間隔 m × 奥の板まで Far 内に収まる最遠の標本距離 m',all.map(i=>{
   const far=scene&&[0,1,6].includes(i)?100000:s.farM;
   const candidates=rows.filter(r=>r.steps[i]>0&&r.distance<far).map(r=>[r.steps[i]*.5,r.distance]).sort((a,b)=>a[0]-b[0]);
   const p=[];let best=0;
   for(const [gap,d] of candidates){
     if(gap>far-best){
       best=0;
       for(const [g,x] of candidates){if(g>gap)break;if(gap<=far-x)best=Math.max(best,x)}
     }else if(gap<=far-d)best=Math.max(best,d);
     if(best){
       if(p.length&&p[p.length-1][0]===gap)p[p.length-1][1]=best;
       else p.push([gap,best]);
     }
   }
   return {i,p};
 }));
 plot('08　従来対数からの改善','理論　距離 m × 従来 / H2',curves((v,r,i)=>r.steps[i-2]/v,[4,5]));
 plot('09　D32 の改善倍率','理論　距離 m × D24 / D32',curves((v,r,i)=>r.steps[i-1]/v,[1,3,5]));
 plot('10　E25 の乖離','GPU 観測　距離 m × 実測 / 各試行のモデル。上部の理論曲線の選択には依存しません。破線は理論値との一致',[],true,bands('E25',true),1);
 const boundary=(key,dash)=>[7,4,5].map(i=>({i,dash,p:data.boundary.filter(b=>b.bits===(i===7?16:i===4?24:32)&&b.side===1).map(b=>[b.distance,b[key]])}));
 plot('11　指数境界の符号誤差','CPU 模擬・全域　境界直後の距離 m × 誤差。実線は丸め後、破線は単精度入力だけの損失',boundary('quantizedErrorCodes',false).concat(boundary('inputLossCodes',true)),false);
 plot('12　View Scale','理論　描画 Near 0.1 m 固定、倍率 × 相対分解能。論理 Near が変化', [7,4,5].map(i=>({i,p:data.scales.map(b=>[b.viewScale,i===7?b.relative16:i===4?b.relative24:b.relative32])})));
 plot('13　D16 と D24 の倍率','理論　距離 m × D16 / D24',curves((v,r,i)=>r.steps[i===0?6:7]/v,[0,4]));
 plot('14　D16 と D32 の倍率','理論　距離 m × D16 / D32',curves((v,r,i)=>r.steps[i===1?6:7]/v,[1,5]));
 const sources=new Set(selected.map(p=>p.source));
 plot('15　深度同値率と逆転率','GPU 観測　E25 探索の板間隔 m × 画素率。実線は同値、破線は逆転。間隔0を除く',data.scans.filter(a=>sources.has(a.source)&&a.method>=0&&a.metric==='E25'&&($('backend').value==='all'||a.brg===($('backend').value==='brg'))).flatMap(a=>['ties','reversed'].map(k=>({i:a.method,dash:k==='reversed',label:names[a.method]+' '+(a.brg?'BRG':'Renderer')+' '+k+' '+fmt(a.distance)+' m',p:a.points.map(p=>[p.gap,p[k]])}))),false);
}
document.querySelector('nav').onchange=draw;draw();
</script></html>
""";
}
