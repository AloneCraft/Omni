using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Omni.Verification;
using static System.Math;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

/// <summary>既存の図に、移動中の色変化、到達距離、View Scale の実測を追加する。</summary>
internal static partial class DepthTheoryChart
{
    static readonly string[] MethodColors = { "#85511c", "#8e6384", "#536282", "#a2356e", "#008575", "#0566bb", "#bf501c", "#6144bb" };
    enum Mark { Fixed, Phase, Path }

    sealed record Dot(int Method, bool Brg, Mark Mark, double X, double Y, double? Low, double? High, string Text);
    sealed record Flicker(string Run, bool H2, int Method, bool Brg, string Phase, double Distance, double Gap, double Error,
        double Rate, double FrontRate, double BackRate, int Changed, double Step, double? TravelSteps, string State, string Source);
    sealed record Reach(string Run, int Method, bool Brg, double Gap, string State, double? Pass, double? Fail, int LaterPasses, double? Theory, string Source);
    sealed record ScaleDot(string Run, int Method, bool Brg, bool Phase, double Distance, double Scale, double Low, double High,
        double Theory, string Note, string Source);

    public static void WriteOverlays(string output, IEnumerable<string> files)
    {
        var paths = files.Select(Path.GetFullPath).ToArray();
        string[] Named(string name) => paths.Where(p => Path.GetFileName(p).Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        string[] motions = Named("motion-summary.csv"), distances = Named("distance.csv"),
            scans = paths.Where(p => Path.GetFileName(p).ToLowerInvariant() is "scan.csv" or "phase-scan.csv").ToArray(); // Keep the base chart order.
        if (paths.Length == 0 || motions.Length + distances.Length + scans.Length != paths.Length)
            throw new InvalidDataException("Expected scan.csv, phase-scan.csv, distance.csv or motion-summary.csv.");
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length) throw new InvalidDataException("Duplicate input.");
        string destination = NewFolder(output, paths);
        var devices = paths.Select(p => Regex.Replace(File.ReadLines(Path.Combine(Path.GetDirectoryName(p)!, "device.txt")).First(), " H2=.*$", "")).Distinct().ToArray();
        if (devices.Length != 1) throw new InvalidDataException("Different Unity version or GPU: " + string.Join(" / ", devices));
        bool existed = Directory.Exists(destination);
        Directory.CreateDirectory(destination);
        try { WriteOverlayFiles(destination, motions, distances, scans); }
        catch
        {
            // The existing readers write their report as they validate. The folder was new or empty, so everything in it is ours.
            foreach (string file in Directory.EnumerateFiles(destination)) File.Delete(file);
            foreach (string folder in Directory.EnumerateDirectories(destination)) Directory.Delete(folder, true);
            if (!existed) Directory.Delete(destination);
            throw;
        }
    }

    static void WriteOverlayFiles(string destination, string[] motions, string[] distances, string[] scans)
    {
        var flicker = new List<Flicker>();
        var reach = new List<Reach>();
        if (motions.Length > 0)
        {
            DepthMotionReport.Write(Path.Combine(destination, "motion"), motions);
            flicker = ReadFlicker(Path.Combine(destination, "motion", "motion-comparison.csv"), motions);
        }
        if (distances.Length > 0)
        {
            DepthReachReport.Write(Path.Combine(destination, "reach"), distances);
            reach = ReadReach(Path.Combine(destination, "reach", "reach-comparison.csv"), distances);
        }
        var scales = ReadScales(scans);
        Write(destination, scans);

        using (var csv = new StreamWriter(Path.Combine(destination, "flicker.csv")))
        {
            csv.WriteLine("run,h2Enabled,method,brg,sampling,phase,distanceM,actualGapM,meanError,flipRate,frontFirstFlipRate,backFirstFlipRate,changedSteps,stepM,gapOverStep,travelOverStep,state,source");
            foreach (var p in flicker) Csv(csv, p.Run, p.H2, Methods[p.Method], p.Brg, "path", p.Phase, p.Distance, p.Gap, p.Error, p.Rate, p.FrontRate,
                p.BackRate, p.Changed, p.Step, p.Gap / p.Step, p.TravelSteps, p.State, p.Source);
        }
        using (var csv = new StreamWriter(Path.Combine(destination, "reach-overlay.csv")))
        {
            csv.WriteLine("run,method,brg,sampling,actualGapM,state,passM,failM,laterPassingDistances,theoryFarthestM,passOverTheory,source");
            foreach (var p in reach) Csv(csv, p.Run, Methods[p.Method], p.Brg, FixedSampling, p.Gap, p.State, p.Pass, p.Fail, p.LaterPasses,
                p.Theory, p.Pass / p.Theory, p.Source);
        }
        using (var csv = new StreamWriter(Path.Combine(destination, "view-scale.csv")))
        {
            csv.WriteLine("run,method,brg,sampling,distanceM,viewScale,lowerFailOverDistance,upperPassOverDistance,theoryE25OverDistance,ratioLow,ratioHigh,note,source");
            foreach (var p in scales) Csv(csv, p.Run, Methods[p.Method], p.Brg, p.Phase ? PhaseSampling : FixedSampling, p.Distance, p.Scale,
                p.Low, p.High, p.Theory, p.Low / p.Theory, p.High / p.Theory, p.Note, p.Source);
        }
        string page = Path.Combine(destination, "index.html");
        const string marker = "<script>\nconst data=";
        string html = File.ReadAllText(page), newline = html.Contains("\r\n") ? "\r\n" : "\n", anchor = marker.Replace("\n", newline);
        if (html.Split(anchor).Length != 2) throw new InvalidDataException("Chart template has no unique insertion point.");
        string figures = Flickers(flicker) + Reaches(reach) + Scales(scales);
        // The base chart cannot know that these trajectories were supplied.
        const string missing = "\"camera motion flicker\"", limited = "\"camera motion flicker outside the supplied trajectories\"";
        if (flicker.Count > 0)
        {
            html = html.Replace(missing, limited);
            string summary = Path.Combine(destination, "summary.json");
            File.WriteAllText(summary, File.ReadAllText(summary).Replace(missing, limited));
        }
        File.WriteAllText(page, html.Replace(anchor, figures + anchor), new UTF8Encoding(false));
        Console.WriteLine($"{flicker.Count} motion rows, {reach.Count} reach series, {scales.Count} view-scale brackets: {page}");
    }

    static int MethodOf(string mode, bool h2) => (mode, h2) switch
    {
        ("standard24", _) => 0, ("standard", _) => 1, ("standard16", _) => 6, ("d24", false) => 2, ("d32", false) => 3,
        ("d24", true) => 4, ("d32", true) => 5, ("d16", true) => 7, _ => throw new InvalidDataException(mode)
    };

    static Dictionary<string, string>[] Table(string path)
    {
        var lines = File.ReadAllLines(path);
        var names = lines[0].Split(',');
        return lines.Skip(1).Select(l => names.Zip(l.Split(',')).ToDictionary(p => p.First, p => p.Second)).ToArray();
    }

    static double Num(string text) => double.Parse(text, NumberStyles.Float, Inv);
    static double? Optional(string text) => text.Length == 0 ? null : Num(text);

    static List<Flicker> ReadFlicker(string comparison, string[] sources)
    {
        var byRun = sources.ToDictionary(p => Path.GetFileName(Path.GetDirectoryName(p)!), p => p, StringComparer.OrdinalIgnoreCase);
        var result = new List<Flicker>();
        var shared = new Dictionary<string, string>();
        // Six-format runs already compare frames.jsonl with the encoding. The three-format runs need it here before naming the old law.
        foreach (string path in sources)
            if (!File.ReadLines(Path.Combine(Path.GetDirectoryName(path)!, "device.txt")).First().EndsWith("-six", StringComparison.Ordinal))
                VerifyLegacyFrames(Path.GetDirectoryName(path)!);
        foreach (var row in Table(comparison).OrderBy(r => r["run"], StringComparer.Ordinal))
        {
            bool h2 = bool.Parse(row["h2Enabled"]);
            string mode = row["mode"];
            int method = MethodOf(mode, h2);
            bool standard = method is 0 or 1 or 6;
            double distance = Num(row["distanceM"]), gap = Num(row["actualGapM"]);
            // Standard formats always use Renderer, so paired Renderer/BRG runs repeat the same measurement.
            string key = string.Join(',', new[] { "mode", "phase", "distanceM", "actualGapM" }.Select(k => row[k])),
                value = string.Join(',', new[] { "errorMean", "fbFlipRate", "bfFlipRate", "flipRate", "changedSteps" }.Select(k => row[k]));
            if (standard && !shared.TryAdd(key, value) && shared[key] == value) continue;
            double step = Steps(new DepthDistribution(CameraNear, standard ? 100000 : Limit), distance)[method] ?? double.NaN;
            // A rotation also changes the depth of each pixel, but the record has no single travel for it.
            double? travel = row["phase"] switch { "move" => 127 * (double).021173f, "stop" or "rotateStop" => 0, "rotate" => null, _ => throw new InvalidDataException(row["phase"]) };
            result.Add(new Flicker(row["run"], h2, method, bool.Parse(row["brg"]), row["phase"], distance, gap, Num(row["errorMean"]),
                Num(row["flipRate"]), Num(row["fbFlipRate"]), Num(row["bfFlipRate"]), int.Parse(row["changedSteps"], Inv), step, travel / step,
                method == 6 ? "ClearCodeLimit" : travel == null ? "TravelNotComputed" : row["phase"] == "move" && travel < step ? "LessThanOneStep" : "Measured", byRun[row["run"]]));
        }
        return result.OrderBy(p => p.Phase).ThenBy(p => p.Method).ThenBy(p => p.Gap).ThenBy(p => p.Brg).ToList();
    }

    static void VerifyLegacyFrames(string root)
    {
        string info = File.ReadLines(Path.Combine(root, "device.txt")).First();
        bool h2 = info.Contains(" H2=True ", StringComparison.Ordinal), requested = info.Contains(" BRG=True ", StringComparison.Ordinal);
        if (h2) throw new InvalidDataException("Use a six-format run for H2 motion: " + root);
        var seen = new HashSet<string>();
        foreach (string line in File.ReadLines(Path.Combine(root, "frames.jsonl")))
        {
            using var doc = JsonDocument.Parse(line);
            string mode = doc.RootElement.GetProperty("mode").GetString()!;
            var sample = doc.RootElement.GetProperty("sample");
            float tag = sample.GetProperty("depthMode").GetSingle();
            if (!sample.GetProperty("packet").GetBoolean() || sample.GetProperty("brg").GetBoolean() != (requested && mode != "standard") ||
                mode switch { "d24" => !(tag > 0), "d32" or "standard" => tag != 0, _ => true })
                throw new InvalidDataException("Frames do not use the old logarithmic encoding: " + root);
            seen.Add(mode);
        }
        if (seen.Count != 3) throw new InvalidDataException("Missing motion frames: " + root);
    }

    static List<Reach> ReadReach(string comparison, string[] sources)
    {
        var byRun = sources.ToDictionary(p => Path.GetFileName(Path.GetDirectoryName(p)!), p => p, StringComparer.OrdinalIgnoreCase);
        var result = new List<Reach>();
        var shared = new Dictionary<string, string>();
        foreach (var row in Table(comparison).OrderBy(r => r["run"], StringComparer.Ordinal))
        {
            int method = MethodOf(row["mode"], bool.Parse(row["h2Enabled"]));
            string value = string.Join(',', new[] { "state", "passM", "failM", "laterPassingDistances" }.Select(k => row[k]));
            if (method is 0 or 1 or 6 && !shared.TryAdd(row["mode"] + "," + row["requestedGapM"], value) &&
                shared[row["mode"] + "," + row["requestedGapM"]] == value) continue;
            // Standard positions are rounded to float, so the gap at the accepted distance can differ from the request.
            double gap = Optional(row["passActualGapM"]) ?? Num(row["lastActualGapM"]);
            result.Add(new Reach(row["run"], method, bool.Parse(row["brg"]), gap, row["state"], Optional(row["passM"]), Optional(row["failM"]),
                int.Parse(row["laterPassingDistances"], Inv), gap > 0 ? Farthest(method, gap) : null, byRun[row["run"]]));
        }
        return result.OrderBy(p => p.Method).ThenBy(p => p.Gap).ThenBy(p => p.Brg).ToList();
    }

    static readonly Dictionary<int, (double Gap, double Distance)[]> StandardReach = new();

    // Farthest camera distance whose ideal E25 gap (half a step) fits, with the rear plate still inside Far.
    static double? Farthest(int method, double gap)
    {
        if (method is 4 or 5 or 7)
        {
            double d = Min(Limit - gap, gap / (.5 * Relative(CameraNear, method == 4 ? Intervals24 : method == 5 ? Codes : Intervals16)));
            return d >= CameraNear ? d : null;
        }
        bool standard = method is 0 or 1 or 6;
        double far = standard ? 100000 : Limit;
        if (!StandardReach.TryGetValue(method, out var samples))
        {
            var camera = new DepthDistribution(CameraNear, far);
            StandardReach[method] = samples = Enumerable.Range(0, 20001).Select(i => CameraNear * Pow(far / CameraNear, i / 20000d)).Where(d => d < far)
                .Select(d => (Steps(camera, d)[method] * .5 ?? double.NaN, d)).Where(p => p.Item1 > 0).ToArray();
        }
        var valid = samples.Where(p => p.Gap <= gap && gap <= far - p.Distance).ToArray();
        return valid.Length == 0 ? null : valid.Max(p => p.Distance);
    }

    static List<ScaleDot> ReadScales(string[] paths)
    {
        var measured = new List<Observation>();
        var scans = new List<Scan>();
        foreach (string path in paths)
            if (Path.GetFileName(path).Equals("phase-scan.csv", StringComparison.OrdinalIgnoreCase)) ReadPhase(path, measured, scans);
            else Read(path, measured, scans);
        var result = new List<ScaleDot>();
        foreach (var p in measured.Where(p => p is { Metric: "E25", State: "Bracketed", Method: 4 or 5 or 7, ViewScale: not null }))
        {
            // The theory line fixes the rendered Near at 0.1 m. A different camera must not be drawn against it.
            if (Abs(p.NearM!.Value * p.ViewScale!.Value / CameraNear - 1) > 1e-3)
                throw new InvalidDataException("View Scale evidence has another rendered Near: " + p.Source);
            string run = Path.GetFileName(RunRoot(p.Source));
            result.Add(new ScaleDot(run, p.Method, p.Brg, p.Phase, p.Distance, p.ViewScale.Value, p.Low!.Value / p.Distance, p.High!.Value / p.Distance,
                p.Theory!.Value / p.Distance, BeforeRayFix.Contains(run) && p is { Brg: true, Method: 5, Distance: > 3e28 } ? "視線判定の修正前" : "", p.Source));
        }
        return result.OrderBy(p => p.Phase).ThenBy(p => p.Method).ThenBy(p => p.Scale).ThenBy(p => p.Distance).ThenBy(p => p.Brg).ToList();
    }

    static string Flickers(List<Flicker> rows)
    {
        if (rows.Count == 0) return "";
        var page = new StringBuilder("<section><h2>16　カメラ移動中の色変化</h2><p>GPU 観測。△は1本の軌道で測った連続する128地点です。位相を均等に配った128地点の統計（○）とも、固定位置（◇）とも別の測定なので、同じ点として比べられません。白抜きは Renderer、塗りは BRG。測定点の間に線は引きません。</p>");
        page.Append("<p>色変化率は、隣り合う地点で共通する画素のうち赤と青が入れ替わった割合を両方の描画順で平均した値です。常に誤って見える場合も0%になるので、平均誤表示率と合わせて読みます。移動量が理論1刻みに届かない方式の0%は、ちらつかない証拠になりません。回転では深度の変化量を計算していないので、0%の理由を区別できません。</p>");
        foreach (var group in rows.Where(r => r.Phase is "move" or "rotate").GroupBy(r => (r.Phase, r.Distance)).OrderBy(g => g.Key.Phase))
        {
            var valid = group.Where(r => r.State != "ClearCodeLimit").ToArray();
            string name = group.Key.Phase == "move" ? "平行移動" : "回転";
            page.Append(Plot($"{name}　距離 {Show(group.Key.Distance)} m", "横軸は板の間隔 / 理論1刻み（対数）、縦軸は色変化率 %",
                valid.Select(r => new Dot(r.Method, r.Brg, Mark.Path, r.Gap / r.Step, r.Rate * 100, null, null,
                    $"{Methods[r.Method]} {Route(r.Brg)} 間隔 {Show(r.Gap)} m 色変化率 {Show(r.Rate * 100)}% 平均誤表示率 {Show(r.Error * 100)}% {r.Run}")), [], false));
            if (group.Any(r => r.State == "ClearCodeLimit"))
                page.Append("<p>標準 D16 は背景値と衝突するため、点を描いていません。</p>");
        }
        page.Append("<details><summary>移動・回転・停止の一覧</summary><div class=\"scroll\"><table><tr><th>試行<th>方式<th>経路<th>区間<th>間隔 m<th>間隔 / 1刻み<th>移動量 / 1刻み<th>平均誤表示率<th>色変化率<th>手前先<th>奥先<th>変化した区間<th>注意</tr>");
        foreach (var r in rows)
            Row(page, r.Run, Methods[r.Method], Route(r.Brg), r.Phase switch { "move" => "移動", "stop" => "移動後の停止", "rotate" => "回転", _ => "回転後の停止" },
                Show(r.Gap), Show(r.Gap / r.Step), r.Phase == "rotate" ? "未計算" : double.IsNaN(r.Step) ? "—" : Show(r.TravelSteps), Percent(r.Error), Percent(r.Rate), Percent(r.FrontRate),
                Percent(r.BackRate), r.Changed.ToString(Inv), r.State switch { "ClearCodeLimit" => "背景値と衝突", "LessThanOneStep" => "移動量が1刻み未満",
                    "TravelNotComputed" => "深度の変化量は未計算", _ => "" });
        return page.Append("</table></div></details><p><a href=\"flicker.csv\">色変化 CSV</a><a href=\"motion/index.html\">地点別の記録</a></p></section>\n").ToString();
    }

    static string Reaches(List<Reach> rows)
    {
        if (rows.Count == 0) return "";
        var drawn = rows.Where(r => r.State is "LocalBracket" or "NonMonotonic").ToArray();
        var gaps = Enumerable.Range(0, 321).Select(i => Pow(10, -6 + i / 40d)).ToArray();
        var lines = rows.Select(r => r.Method).Distinct().Select(m => (m, gaps.Select(g => (g, Farthest(m, g))).ToArray()));
        var page = new StringBuilder("<section><h2>17　E25 到達距離の実測</h2><p>◇は GPU の固定位置の測定です。白抜きは Renderer、塗りは BRG。縦棒は、合格した最後の標本から最初に25%を超えた標本までの探索区間です。破線は理論だけの値で、測定ではありません。測定点の間に線は引きません。</p>");
        page.Append("<p>実測は最初に25%を超えた直前の標本、理論は条件を満たす最も遠い標本です。意味が違うので、差を精度の損失と読めません。128地点の統計（○）による到達距離は未測定です。</p>");
        page.Append(Plot("固定位置", "横軸は板の間隔 m、縦軸は距離 m", drawn.Select(r => new Dot(r.Method, r.Brg, Mark.Fixed, r.Gap, r.Pass!.Value, r.Pass, r.Fail,
            $"{Methods[r.Method]} {Route(r.Brg)} 間隔 {Show(r.Gap)} m 合格 {Show(r.Pass)} m 超過 {Show(r.Fail)} m その後の再合格 {r.LaterPasses} 点 {r.Run}")), lines, true));
        page.Append($"<p>描いた系列 {drawn.Length}、そのうち超過後に再合格がある系列 {drawn.Count(r => r.LaterPasses > 0)}。描いていない系列は ");
        page.Append(string.Join("、", rows.Except(drawn).GroupBy(r => r.State).OrderBy(g => g.Key).Select(g => ReachState(g.Key) + " " + g.Count()))).Append("。</p>");
        page.Append("<details><summary>系列の一覧</summary><div class=\"scroll\"><table><tr><th>試行<th>方式<th>経路<th>間隔 m<th>判定<th>合格 m<th>超過 m<th>再合格の点数<th>理論 m<th>合格 / 理論</tr>");
        foreach (var r in rows)
            Row(page, r.Run, Methods[r.Method], Route(r.Brg), Show(r.Gap), ReachState(r.State), Show(r.Pass), Show(r.Fail), r.LaterPasses.ToString(Inv), Show(r.Theory), Show(r.Pass / r.Theory));
        return page.Append("</table></div></details><p><a href=\"reach-overlay.csv\">到達距離 CSV</a><a href=\"reach/index.html\">間隔別の記録</a></p></section>\n").ToString();

        static string ReachState(string state) => state switch
        {
            "LocalBracket" => "区間確定", "NonMonotonic" => "区間確定・再合格あり", "FarClipMargin" or "FarClip" => "遠クリップまで合格",
            "NoMeasuredPass" => "合格した標本なし", "FloatInputLimit" => "入力座標の限界", "ClearCodeLimit" => "背景値と衝突", _ => state
        };
    }

    static string Scales(List<ScaleDot> rows)
    {
        if (rows.Count == 0) return "";
        double low = Min(rows.Min(r => r.Scale), 1) / 4;
        var lines = new[] { 7, 4, 5 }.Select(m => (m, Enumerable.Range(0, 121).Select(i => low * Pow(4 / low, i / 120d))
            .Select(x => (x, (double?)(.5 * Relative(CameraNear / x, m == 4 ? Intervals24 : m == 5 ? Codes : Intervals16)))).ToArray()));
        var page = new StringBuilder("<section><h2>18　View Scale と E25 の実測</h2><p>◇は固定位置、○は位相を均等に配った128地点の統計です。白抜きは Renderer、塗りは BRG。縦棒は E25 の探索区間です。破線は理論だけの値（1刻みの半分 / 距離）で、測定ではありません。描画 Near は 0.1 m で、倍率を変えると論理 Near も変わります。</p>");
        page.Append("<p>固定位置の値は深度番号の境目との位置関係に左右され、傾向の検証には使えません。倍率を変えるとこの位置関係も変わるため、同じ距離どうしの差も倍率だけの効果とは言えません。</p>");
        page.Append(Plot("倍率と相対分解能", "横軸は View Scale、縦軸は E25 の板間隔 / 距離", rows.Select(r => new Dot(r.Method, r.Brg, r.Phase ? Mark.Phase : Mark.Fixed, r.Scale,
            Sqrt(r.Low * r.High), r.Low, r.High, $"{Methods[r.Method]} {Route(r.Brg)} {(r.Phase ? "128地点" : "固定位置")} 距離 {Show(r.Distance)} m 倍率 {Show(r.Scale)} E25/距離 {Show(r.Low)} ～ {Show(r.High)} {r.Note} {r.Run}")), lines, true));
        foreach (bool phase in new[] { false, true })
        {
            var set = rows.Where(r => r.Phase == phase).ToArray();
            string name = phase ? "128地点の統計" : "固定位置";
            if (set.Length == 0) { page.Append($"<p>{name}　実測なし</p>"); continue; }
            page.Append($"<details><summary>{name}　{set.Length} 区間、実測 / 理論 {Show(set.Min(r => r.Low / r.Theory))} ～ {Show(set.Max(r => r.High / r.Theory))}</summary><div class=\"scroll\"><table><tr><th>試行<th>方式<th>経路<th>倍率<th>距離 m<th>E25 下限 / 距離<th>E25 上限 / 距離<th>理論<th>実測 / 理論<th>注意</tr>");
            foreach (var r in set)
                Row(page, r.Run, Methods[r.Method], Route(r.Brg), Show(r.Scale), Show(r.Distance), Show(r.Low), Show(r.High), Show(r.Theory), Show(r.Low / r.Theory) + " ～ " + Show(r.High / r.Theory), r.Note);
            page.Append("</table></div></details>");
        }
        return page.Append("<p><a href=\"view-scale.csv\">倍率の実測 CSV</a></p></section>\n").ToString();
    }

    static string Route(bool brg) => brg ? "BRG" : "Renderer";
    static string Show(double? n) => n?.ToString("G5", Inv) ?? "—";
    static string Percent(double n) => (n * 100).ToString("G4", Inv) + "%";
    static void Row(StringBuilder page, params string[] cells) => page.Append("<tr>").AppendJoin("", cells.Select(c => "<td>" + WebUtility.HtmlEncode(c))).Append("</tr>\n");

    // Observations are separate marks. Only theory may be drawn as a line.
    static string Plot(string title, string axes, IEnumerable<Dot> observed, IEnumerable<(int Method, (double X, double? Y)[] Points)> theory, bool log)
    {
        var dots = observed.ToArray();
        if (dots.Length == 0) return $"<h3>{title}</h3><p>描ける実測なし</p>";
        double V(double y) => log ? Log10(y) : y;
        double left = dots.Min(p => Log10(p.X)), right = dots.Max(p => Log10(p.X));
        double bottom = log ? dots.Min(p => V(p.Low ?? p.Y)) : 0, top = log ? dots.Max(p => V(p.High ?? p.Y)) : Max(1, dots.Max(p => p.Y));
        double mx = Max(.2, (right - left) * .07), my = Max(log ? .2 : 1, (top - bottom) * .06);
        left -= mx; right += mx; top += my;
        if (log) bottom -= my;
        double X(double x) => 80 + 640 * (Log10(x) - left) / (right - left);
        double Y(double y) => 330 - 300 * (V(y) - bottom) / (top - bottom);
        string N(double n) => n.ToString("F2", Inv);
        var svg = new StringBuilder($"<h3>{WebUtility.HtmlEncode(title)}</h3><p>{WebUtility.HtmlEncode(axes)}</p><div class=\"scroll\"><svg viewBox=\"0 0 740 365\" font-size=\"11\" fill=\"#516678\" role=\"img\" aria-label=\"{WebUtility.HtmlEncode(title)}\">");
        for (int i = 0; i <= 5; i++)
        {
            double x = 80 + 128 * i, y = 330 - 60 * i, value = bottom + (top - bottom) * i / 5;
            svg.Append($"<path d=\"M80 {N(y)}H720M{N(x)} 30V330\" stroke=\"#e3e8ee\"/><text x=\"74\" y=\"{N(y + 4)}\" text-anchor=\"end\">{(log ? Pow(10, value).ToString("0.0e+0", Inv) : value.ToString("0.#", Inv))}</text><text x=\"{N(x)}\" y=\"348\" text-anchor=\"middle\">{Pow(10, left + (right - left) * i / 5).ToString("0.0e+0", Inv)}</text>");
        }
        foreach (var (method, points) in theory)
        {
            var path = new StringBuilder();
            bool pen = false;
            foreach (var (x, y) in points)
            {
                bool inside = y is > 0 && Log10(x) >= left && Log10(x) <= right && V(y.Value) >= bottom && V(y.Value) <= top;
                if (inside) path.Append(pen ? 'L' : 'M').Append(N(X(x))).Append(' ').Append(N(Y(y!.Value)));
                pen = inside;
            }
            svg.Append($"<path class=\"theory\" d=\"{path}\" stroke=\"{MethodColors[method]}\" stroke-dasharray=\"4 4\" stroke-opacity=\".6\" fill=\"none\"/>");
        }
        var placed = new List<(double X, double Y)>();
        foreach (var p in dots)
        {
            double x = X(p.X), y = Y(p.Y), exact = x;
            // Shift only colliding marks. The tooltip and CSV retain the exact value.
            for (int i = 1; placed.Any(q => Abs(q.X - x) < 7 && Abs(q.Y - y) < 7); i++)
                x = exact + (i + 1) / 2 * (i % 2 == 0 ? -7 : 7);
            placed.Add((x, y));
            string color = MethodColors[p.Method], fill = p.Brg ? color : "white";
            svg.Append($"<g class=\"{p.Mark.ToString().ToLowerInvariant()}\" stroke=\"{color}\" fill=\"{fill}\" stroke-width=\"1.5\"><title>{WebUtility.HtmlEncode(p.Text)}</title>");
            if (p is { Low: { } low, High: { } high }) svg.Append($"<path d=\"M{N(x)} {N(Y(low))}V{N(Y(high))}\" stroke-width=\"2\"/>");
            svg.Append(p.Mark switch
            {
                Mark.Phase => $"<circle cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"4.5\"/>",
                Mark.Fixed => $"<path d=\"M{N(x)} {N(y - 5.5)}l5.5 5.5-5.5 5.5-5.5-5.5z\"/>",
                _ => $"<path d=\"M{N(x)} {N(y - 5.5)}l5.5 9.5h-11z\"/>"
            }).Append("</g>");
        }
        svg.Append("</svg></div><p>");
        foreach (int method in dots.Select(p => p.Method).Distinct().Order())
            svg.Append($"<span style=\"color:{MethodColors[method]};margin-right:16px\">■ {Methods[method]}</span>");
        return svg.Append("</p><p>重なる記号は左右へずらしています。正確な値は一覧と CSV にあります。</p>").ToString();
    }
}
